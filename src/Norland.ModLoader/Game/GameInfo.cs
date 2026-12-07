using System.Diagnostics;

namespace Norland.ModLoader.Game;

public static class GameInfo
{
    public static string? ReadVersion(string gameDirectory)
    {
        string exe = Path.Combine(gameDirectory, "Norland.exe");

        if (!File.Exists(exe))
        {
            return null;
        }

        string? version = FileVersionInfo.GetVersionInfo(exe).FileVersion;
        return string.IsNullOrWhiteSpace(version) ? null : version;
    }
}
