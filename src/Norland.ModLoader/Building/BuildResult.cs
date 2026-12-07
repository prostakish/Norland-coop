using Norland.ModLoader.Model;

namespace Norland.ModLoader.Building;

public sealed class BuildOptions
{
    public required string GameDirectory { get; init; }

    public required string ModsDirectory { get; init; }

    public required string OutputDirectory { get; init; }

    public string? ConfigPath { get; init; }

    public string? GameVersion { get; init; }

    public bool StrictGameVersion { get; init; }
}

public sealed class ChangedFile
{
    public required string Path { get; init; }

    public required IReadOnlyList<string> Mods { get; init; }

    public int PatchCount { get; init; }
}

public sealed class BuildResult
{
    public string? GameVersion { get; set; }

    public List<ModInfo> LoadOrder { get; } = new();

    public List<ChangedFile> ChangedFiles { get; } = new();
}
