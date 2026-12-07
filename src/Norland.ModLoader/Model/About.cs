namespace Norland.ModLoader.Model;

public sealed class About
{
    public string? Name { get; set; }

    public string? Author { get; set; }

    public string? Version { get; set; }

    public string? GameVersion { get; set; }

    public string? Description { get; set; }

    public List<string> Dependencies { get; set; } = new();

    public List<string> LoadAfter { get; set; } = new();

    public List<string> LoadBefore { get; set; } = new();

    public List<string> IncompatibleWith { get; set; } = new();
}
