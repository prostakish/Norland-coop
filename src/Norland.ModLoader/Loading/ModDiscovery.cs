using System.Text.Json;
using Norland.ModLoader.Diagnostics;
using Norland.ModLoader.Model;

namespace Norland.ModLoader.Loading;

public static class ModDiscovery
{
    public static IReadOnlyList<ModInfo> Discover(string modsDirectory, DiagnosticBag diagnostics)
    {
        var result = new List<ModInfo>();

        if (!Directory.Exists(modsDirectory))
        {
            diagnostics.Error("MODS_DIR_MISSING", $"Mods directory not found: {modsDirectory}");
            return result;
        }

        foreach (string directory in Directory.EnumerateDirectories(modsDirectory)
                     .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            string id = Path.GetFileName(directory);
            string aboutPath = Path.Combine(directory, "About", "About.json");

            if (!File.Exists(aboutPath))
            {
                diagnostics.Warning("ABOUT_MISSING", $"'{id}' has no About/About.json and is ignored.");
                continue;
            }

            About? about;
            try
            {
                about = JsonSerializer.Deserialize<About>(File.ReadAllText(aboutPath), JsonFiles.ReaderOptions);
            }
            catch (JsonException ex)
            {
                diagnostics.Error("ABOUT_INVALID", $"'{id}': About.json is not valid JSON: {ex.Message}");
                continue;
            }

            if (about is null)
            {
                diagnostics.Error("ABOUT_INVALID", $"'{id}': About.json is empty.");
                continue;
            }

            result.Add(new ModInfo(id, Path.GetFullPath(directory), about));
        }

        foreach (var group in result
                     .GroupBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
                     .Where(g => g.Count() > 1))
        {
            diagnostics.Error("MOD_DUPLICATE", $"Duplicate mod id '{group.Key}'.");
        }

        return result;
    }
}
