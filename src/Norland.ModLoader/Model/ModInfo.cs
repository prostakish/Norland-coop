namespace Norland.ModLoader.Model;

public sealed class ModInfo
{
    public ModInfo(string id, string rootPath, About about)
    {
        Id = id;
        RootPath = rootPath;
        About = about;
    }

    public string Id { get; }

    public string RootPath { get; }

    public About About { get; }

    public string DisplayName => string.IsNullOrWhiteSpace(About.Name) ? Id : About.Name!;

    public string Version => string.IsNullOrWhiteSpace(About.Version) ? "0.0.0" : About.Version!;

    public string DataDirectory => Path.Combine(RootPath, "Data");

    public string PatchesDirectory => Path.Combine(RootPath, "Patches");

    public bool HasAssemblies => Directory.Exists(Path.Combine(RootPath, "Assemblies"));
}
