using System.Text.Json;
using Norland.ModLoader.Diagnostics;
using Norland.ModLoader.Game;

namespace Norland.ModLoader.Applying;

public sealed class ApplyService
{
    public const string BackupFolderName = "_mod_backup";

    private readonly string _gameDirectory;
    private readonly DiagnosticBag _diagnostics;

    public ApplyService(string gameDirectory, DiagnosticBag diagnostics)
    {
        _gameDirectory = Path.GetFullPath(gameDirectory);
        _diagnostics = diagnostics;
    }

    public string BackupDirectory => Path.Combine(_gameDirectory, BackupFolderName);

    public string StatePath => Path.Combine(BackupDirectory, "state.json");

    public ApplyResult? Apply(string buildDirectory)
    {
        buildDirectory = Path.GetFullPath(buildDirectory);

        if (!Directory.Exists(_gameDirectory))
        {
            _diagnostics.Error("GAME_DIR_MISSING", $"Game directory not found: {_gameDirectory}");
            return null;
        }

        if (!Directory.Exists(buildDirectory))
        {
            _diagnostics.Error("BUILD_DIR_MISSING", $"Build directory not found: {buildDirectory}");
            return null;
        }

        if (File.Exists(StatePath))
        {
            _diagnostics.Error(
                "RESTORE_REQUIRED",
                "A previous apply is still active. Run 'restore' before applying again.");
            return null;
        }

        BuildManifest? manifest = ReadManifest(buildDirectory);
        if (manifest is null)
        {
            return null;
        }

        if (manifest.Files.Count == 0)
        {
            _diagnostics.Error("BUILD_EMPTY", "Build contains no files to apply.");
            return null;
        }

        string? gameVersion = GameInfo.ReadVersion(_gameDirectory);

        if (manifest.GameVersion is not null
            && gameVersion is not null
            && !string.Equals(manifest.GameVersion, gameVersion, StringComparison.OrdinalIgnoreCase))
        {
            _diagnostics.Warning(
                "GAME_VERSION",
                $"Build targets '{manifest.GameVersion}', installed game is '{gameVersion}'.");
        }

        var planned = new List<PlannedFile>();

        foreach (ManifestFile file in manifest.Files)
        {
            string relative = PathRules.Normalize(file.Path);

            if (!PathRules.IsSafeRelative(relative))
            {
                _diagnostics.Error("PATH_INVALID", $"Invalid path in manifest: '{file.Path}'.");
                return null;
            }

            string source = PathRules.ToFullPath(buildDirectory, relative);
            if (!File.Exists(source))
            {
                _diagnostics.Error("BUILD_FILE_MISSING", $"Build file is missing: {relative}");
                return null;
            }

            string target = PathRules.ToFullPath(_gameDirectory, relative);
            planned.Add(new PlannedFile(relative, source, target));
        }

        var state = new ApplyState
        {
            GameVersion = gameVersion,
            BuildDirectory = buildDirectory,
            CreatedAt = DateTimeOffset.Now,
        };

        try
        {
            Directory.CreateDirectory(BackupDirectory);

            foreach (PlannedFile file in planned)
            {
                bool existed = File.Exists(file.Target);

                if (existed)
                {
                    string backupPath = PathRules.ToFullPath(
                        Path.Combine(BackupDirectory, "files"),
                        file.Relative);

                    string? directory = Path.GetDirectoryName(backupPath);
                    if (!string.IsNullOrEmpty(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    File.Copy(file.Target, backupPath, overwrite: true);
                }

                state.Files.Add(new BackupEntry { Path = file.Relative, Existed = existed });
            }

            File.WriteAllText(
                StatePath,
                JsonSerializer.Serialize(state, JsonFiles.WriterOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _diagnostics.Error("BACKUP_FAILED", $"Cannot create backup: {ex.Message}");
            return null;
        }

        try
        {
            foreach (PlannedFile file in planned)
            {
                string? directory = Path.GetDirectoryName(file.Target);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.Copy(file.Source, file.Target, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _diagnostics.Error(
                "APPLY_FAILED",
                $"Cannot write game files: {ex.Message}. Run 'restore' to roll back.");
            return null;
        }

        return new ApplyResult
        {
            BackupDirectory = BackupDirectory,
            Files = planned.Select(f => f.Relative).ToArray(),
        };
    }

    public IReadOnlyList<string>? Restore()
    {
        if (!File.Exists(StatePath))
        {
            _diagnostics.Error("NOTHING_TO_RESTORE", "No active apply found.");
            return null;
        }

        ApplyState? state;

        try
        {
            state = JsonSerializer.Deserialize<ApplyState>(
                File.ReadAllText(StatePath),
                JsonFiles.ReaderOptions);
        }
        catch (JsonException ex)
        {
            _diagnostics.Error("STATE_INVALID", $"Backup state is not valid JSON: {ex.Message}");
            return null;
        }

        if (state is null)
        {
            _diagnostics.Error("STATE_INVALID", "Backup state is empty.");
            return null;
        }

        var restored = new List<string>();

        foreach (BackupEntry entry in state.Files)
        {
            string relative = PathRules.Normalize(entry.Path);

            if (!PathRules.IsSafeRelative(relative))
            {
                _diagnostics.Error("STATE_INVALID", $"Invalid path in backup state: '{entry.Path}'.");
                continue;
            }

            string target = PathRules.ToFullPath(_gameDirectory, relative);

            try
            {
                if (entry.Existed)
                {
                    string backupPath = PathRules.ToFullPath(
                        Path.Combine(BackupDirectory, "files"),
                        relative);

                    if (!File.Exists(backupPath))
                    {
                        _diagnostics.Error("BACKUP_FILE_MISSING", $"Backup file is missing: {relative}");
                        continue;
                    }

                    string? directory = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    File.Copy(backupPath, target, overwrite: true);
                }
                else if (File.Exists(target))
                {
                    File.Delete(target);
                }

                restored.Add(relative);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _diagnostics.Error("RESTORE_FAILED", $"Cannot restore '{relative}': {ex.Message}");
            }
        }

        if (_diagnostics.HasErrors)
        {
            return null;
        }

        try
        {
            Directory.Delete(BackupDirectory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _diagnostics.Warning("BACKUP_CLEANUP", $"Cannot delete backup directory: {ex.Message}");
        }

        return restored;
    }

    public ApplyState? ReadState()
    {
        if (!File.Exists(StatePath))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ApplyState>(
                File.ReadAllText(StatePath),
                JsonFiles.ReaderOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private BuildManifest? ReadManifest(string buildDirectory)
    {
        string path = Path.Combine(buildDirectory, "manifest.json");

        if (!File.Exists(path))
        {
            _diagnostics.Error("MANIFEST_MISSING", $"manifest.json not found in {buildDirectory}");
            return null;
        }

        try
        {
            BuildManifest? manifest = JsonSerializer.Deserialize<BuildManifest>(
                File.ReadAllText(path),
                JsonFiles.ReaderOptions);

            if (manifest is null)
            {
                _diagnostics.Error("MANIFEST_INVALID", "manifest.json is empty.");
            }

            return manifest;
        }
        catch (JsonException ex)
        {
            _diagnostics.Error("MANIFEST_INVALID", $"manifest.json is not valid JSON: {ex.Message}");
            return null;
        }
    }

    private sealed record PlannedFile(string Relative, string Source, string Target);
}
