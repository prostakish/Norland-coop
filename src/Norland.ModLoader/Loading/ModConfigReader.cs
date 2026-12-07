using System.Text.Json;
using Norland.ModLoader.Diagnostics;
using Norland.ModLoader.Model;

namespace Norland.ModLoader.Loading;

public static class ModConfigReader
{
    public static ModConfig? Read(string path, DiagnosticBag diagnostics)
    {
        if (!File.Exists(path))
        {
            diagnostics.Error("CONFIG_MISSING", $"Mod config not found: {path}");
            return null;
        }

        try
        {
            ModConfig? config = JsonSerializer.Deserialize<ModConfig>(
                File.ReadAllText(path),
                JsonFiles.ReaderOptions);

            if (config is null)
            {
                diagnostics.Error("CONFIG_INVALID", $"Mod config is empty: {path}");
                return null;
            }

            return config;
        }
        catch (JsonException ex)
        {
            diagnostics.Error("CONFIG_INVALID", $"Mod config is not valid JSON: {ex.Message}");
            return null;
        }
    }
}
