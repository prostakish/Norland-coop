using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Norland.ModLoader.Diagnostics;
using Norland.ModLoader.Game;
using Norland.ModLoader.Loading;
using Norland.ModLoader.Model;
using Norland.ModLoader.Ordering;
using Norland.ModLoader.Patching;
using Norland.ModLoader.Validation;

namespace Norland.ModLoader.Building;

public sealed class ContentBuilder
{
    private readonly BuildOptions _options;
    private readonly DiagnosticBag _diagnostics;
    private readonly Dictionary<string, FileEntry> _files = new(StringComparer.OrdinalIgnoreCase);

    public ContentBuilder(BuildOptions options, DiagnosticBag diagnostics)
    {
        _options = options;
        _diagnostics = diagnostics;
    }

    public BuildResult? Build()
    {
        string game = Path.GetFullPath(_options.GameDirectory);
        if (!Directory.Exists(game))
        {
            _diagnostics.Error("GAME_DIR_MISSING", $"Game directory not found: {game}");
            return null;
        }

        string mods = Path.GetFullPath(_options.ModsDirectory);
        IReadOnlyList<ModInfo> installed = ModDiscovery.Discover(mods, _diagnostics);

        var byId = new Dictionary<string, ModInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (ModInfo mod in installed)
        {
            byId.TryAdd(mod.Id, mod);
        }

        string configPath = _options.ConfigPath ?? Path.Combine(mods, "mods_config.json");
        ModConfig? config = ModConfigReader.Read(configPath, _diagnostics);
        if (config is null)
        {
            return null;
        }

        string? version = _options.GameVersion ?? GameInfo.ReadVersion(game);
        if (version is null)
        {
            _diagnostics.Warning(
                "GAME_VERSION_UNKNOWN",
                "Could not read the game version from Norland.exe, version checks are skipped.");
        }

        List<ModInfo> order = LoadOrder.Resolve(config.ActiveMods, byId, _diagnostics);
        ModValidator.Validate(order, installed, version, _options.StrictGameVersion, _diagnostics);

        if (_diagnostics.HasErrors)
        {
            return null;
        }

        foreach (ModInfo mod in order)
        {
            ApplyData(mod);
            ApplyPatches(mod, game);
        }

        if (_diagnostics.HasErrors)
        {
            return null;
        }

        var result = new BuildResult { GameVersion = version };
        result.LoadOrder.AddRange(order);

        foreach (FileEntry entry in _files.Values
                     .Where(e => e.Touched)
                     .OrderBy(e => e.RelativePath, StringComparer.OrdinalIgnoreCase))
        {
            result.ChangedFiles.Add(new ChangedFile
            {
                Path = entry.RelativePath,
                Mods = entry.Mods.ToArray(),
                PatchCount = entry.PatchCount,
            });
        }

        WriteOutput(result, game, mods);
        return result;
    }

    private void ApplyData(ModInfo mod)
    {
        if (!Directory.Exists(mod.DataDirectory))
        {
            return;
        }

        foreach (string file in Directory.EnumerateFiles(mod.DataDirectory, "*", SearchOption.AllDirectories))
        {
            string relative = PathRules.Normalize(Path.GetRelativePath(mod.DataDirectory, file));

            if (!PathRules.IsSafeRelative(relative))
            {
                _diagnostics.Error("PATH_INVALID", $"'{mod.Id}': invalid path '{relative}'.");
                continue;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(file);
                var entry = new FileEntry(relative) { Bytes = bytes };

                if (IsJson(relative))
                {
                    entry.Node = JsonFiles.ParseNode(Encoding.UTF8.GetString(bytes));
                }

                _files[relative] = entry;
                entry.Mods.Add(mod.Id);
            }
            catch (JsonException ex)
            {
                _diagnostics.Error("DATA_INVALID", $"'{mod.Id}': '{relative}' is not valid JSON: {ex.Message}");
            }
            catch (IOException ex)
            {
                _diagnostics.Error("DATA_READ", $"'{mod.Id}': cannot read '{relative}': {ex.Message}");
            }
        }
    }

    private void ApplyPatches(ModInfo mod, string game)
    {
        if (!Directory.Exists(mod.PatchesDirectory))
        {
            return;
        }

        IEnumerable<string> files = Directory
            .EnumerateFiles(mod.PatchesDirectory, "*.patch.json")
            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);

        foreach (string file in files)
        {
            PatchDocument? document;

            try
            {
                document = JsonSerializer.Deserialize<PatchDocument>(
                    File.ReadAllText(file),
                    JsonFiles.ReaderOptions);
            }
            catch (JsonException ex)
            {
                _diagnostics.Error(
                    "PATCH_INVALID",
                    $"'{mod.Id}': '{Path.GetFileName(file)}' is not valid JSON: {ex.Message}");
                continue;
            }

            string name = $"{mod.Id}/{Path.GetFileName(file)}";

            if (document is null)
            {
                _diagnostics.Error("PATCH_INVALID", $"{name}: patch is empty.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(document.File))
            {
                _diagnostics.Error("PATCH_INVALID", $"{name}: missing 'file'.");
                continue;
            }

            string relative = PathRules.Normalize(document.File);

            if (!PathRules.IsSafeRelative(relative))
            {
                _diagnostics.Error("PATCH_INVALID", $"{name}: invalid target path '{document.File}'.");
                continue;
            }

            FileEntry? entry = GetOrLoad(relative, game);
            if (entry is null)
            {
                continue;
            }

            if (!entry.IsJson)
            {
                _diagnostics.Error("PATCH_NOT_JSON", $"{name}: '{relative}' is not a JSON file.");
                continue;
            }

            if (!PatchApplier.Apply(entry.Node!, document, name, _diagnostics))
            {
                continue;
            }

            entry.PatchCount++;
            if (!entry.Mods.Contains(mod.Id, StringComparer.OrdinalIgnoreCase))
            {
                entry.Mods.Add(mod.Id);
            }
        }
    }

    private FileEntry? GetOrLoad(string relative, string game)
    {
        if (_files.TryGetValue(relative, out FileEntry? existing))
        {
            return existing;
        }

        string fullPath = PathRules.ToFullPath(game, relative);

        if (!File.Exists(fullPath))
        {
            _diagnostics.Error(
                "PATCH_TARGET_MISSING",
                $"Patch target does not exist in the game: {relative}");
            return null;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(fullPath);
            var entry = new FileEntry(relative) { Bytes = bytes };

            if (IsJson(relative))
            {
                entry.Node = JsonFiles.ParseNode(Encoding.UTF8.GetString(bytes));
            }

            _files[relative] = entry;
            return entry;
        }
        catch (JsonException ex)
        {
            _diagnostics.Error("PATCH_TARGET_INVALID", $"'{relative}' is not valid JSON: {ex.Message}");
            return null;
        }
        catch (IOException ex)
        {
            _diagnostics.Error("PATCH_TARGET_READ", $"Cannot read '{relative}': {ex.Message}");
            return null;
        }
    }

    private void WriteOutput(BuildResult result, string game, string mods)
    {
        string output = Path.GetFullPath(_options.OutputDirectory);

        if (PathRules.IsInside(output, game) || PathRules.IsInside(output, mods))
        {
            _diagnostics.Error(
                "OUTPUT_INVALID",
                "Output directory must be outside the game directory and the mods directory.");
            return;
        }

        if (Directory.Exists(output))
        {
            Directory.Delete(output, recursive: true);
        }

        Directory.CreateDirectory(output);

        foreach (FileEntry entry in _files.Values.Where(e => e.Touched))
        {
            string target = Path.Combine(
                output,
                entry.RelativePath.Replace('/', Path.DirectorySeparatorChar));

            string? directory = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            byte[] data = entry.Node is not null
                ? JsonFiles.Serialize(entry.Node)
                : entry.Bytes ?? Array.Empty<byte>();

            File.WriteAllBytes(target, data);
        }

        WriteManifest(result, output);
    }

    private static void WriteManifest(BuildResult result, string output)
    {
        var loadOrder = new JsonArray();
        foreach (ModInfo mod in result.LoadOrder)
        {
            loadOrder.Add(new JsonObject
            {
                ["id"] = mod.Id,
                ["name"] = mod.DisplayName,
                ["version"] = mod.Version,
            });
        }

        var files = new JsonArray();
        foreach (ChangedFile file in result.ChangedFiles)
        {
            var mods = new JsonArray();
            foreach (string mod in file.Mods)
            {
                mods.Add(mod);
            }

            files.Add(new JsonObject
            {
                ["path"] = file.Path,
                ["mods"] = mods,
                ["patches"] = file.PatchCount,
            });
        }

        var manifest = new JsonObject
        {
            ["gameVersion"] = result.GameVersion,
            ["loadOrder"] = loadOrder,
            ["files"] = files,
        };

        File.WriteAllBytes(
            Path.Combine(output, "manifest.json"),
            JsonFiles.Serialize(manifest));
    }

    private static bool IsJson(string relative)
    {
        return relative.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FileEntry
    {
        public FileEntry(string relativePath)
        {
            RelativePath = relativePath;
        }

        public string RelativePath { get; }

        public byte[]? Bytes { get; set; }

        public JsonNode? Node { get; set; }

        public bool IsJson => Node is not null;

        public List<string> Mods { get; } = new();

        public int PatchCount { get; set; }

        public bool Touched => Mods.Count > 0;
    }
}
