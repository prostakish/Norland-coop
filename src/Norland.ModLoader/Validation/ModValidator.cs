using Norland.ModLoader.Diagnostics;
using Norland.ModLoader.Model;

namespace Norland.ModLoader.Validation;

public static class ModValidator
{
    public static void Validate(
        IReadOnlyList<ModInfo> activeMods,
        IReadOnlyList<ModInfo> installedMods,
        string? gameVersion,
        bool strictGameVersion,
        DiagnosticBag diagnostics)
    {
        var activeIds = new HashSet<string>(activeMods.Select(m => m.Id), StringComparer.OrdinalIgnoreCase);
        var installedIds = new HashSet<string>(installedMods.Select(m => m.Id), StringComparer.OrdinalIgnoreCase);

        foreach (ModInfo mod in activeMods)
        {
            if (string.IsNullOrWhiteSpace(mod.About.Name))
            {
                diagnostics.Error("ABOUT_NAME", $"'{mod.Id}': About.json has no 'name'.");
            }

            if (string.IsNullOrWhiteSpace(mod.About.Version))
            {
                diagnostics.Error("ABOUT_VERSION", $"'{mod.Id}': About.json has no 'version'.");
            }

            if (string.IsNullOrWhiteSpace(mod.About.Author))
            {
                diagnostics.Warning("ABOUT_AUTHOR", $"'{mod.Id}': About.json has no 'author'.");
            }

            foreach (string dependency in mod.About.Dependencies)
            {
                if (!installedIds.Contains(dependency))
                {
                    diagnostics.Error(
                        "DEP_MISSING",
                        $"'{mod.Id}' requires '{dependency}', which is not installed.");
                }
                else if (!activeIds.Contains(dependency))
                {
                    diagnostics.Error(
                        "DEP_INACTIVE",
                        $"'{mod.Id}' requires '{dependency}', which is installed but not active.");
                }
            }

            foreach (string incompatible in mod.About.IncompatibleWith)
            {
                if (activeIds.Contains(incompatible))
                {
                    diagnostics.Error(
                        "INCOMPATIBLE",
                        $"'{mod.Id}' is incompatible with '{incompatible}'.");
                }
            }

            if (gameVersion is not null && !string.IsNullOrWhiteSpace(mod.About.GameVersion))
            {
                if (!VersionPattern.Matches(mod.About.GameVersion!, gameVersion))
                {
                    string message = $"'{mod.Id}' targets game version '{mod.About.GameVersion}', current is '{gameVersion}'.";

                    if (strictGameVersion)
                    {
                        diagnostics.Error("GAME_VERSION", message);
                    }
                    else
                    {
                        diagnostics.Warning("GAME_VERSION", message);
                    }
                }
            }
        }
    }
}
