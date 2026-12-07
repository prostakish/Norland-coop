namespace Norland.ModLoader.Applying;

public sealed class ApplyResult
{
    public required string BackupDirectory { get; init; }

    public required IReadOnlyList<string> Files { get; init; }
}

public sealed class ApplyState
{
    public string? GameVersion { get; set; }

    public string? BuildDirectory { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public List<BackupEntry> Files { get; set; } = new();
}

public sealed class BackupEntry
{
    public string Path { get; set; } = "";

    public bool Existed { get; set; }
}

public sealed class BuildManifest
{
    public string? GameVersion { get; set; }

    public List<ManifestFile> Files { get; set; } = new();
}

public sealed class ManifestFile
{
    public string Path { get; set; } = "";
}
