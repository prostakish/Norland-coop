using System.Text.RegularExpressions;

namespace Norland.ModLoader.Validation;

internal static class VersionPattern
{
    public static bool Matches(string pattern, string gameVersion)
    {
        pattern = pattern.Trim();
        gameVersion = gameVersion.Trim();

        if (pattern.Length == 0 || pattern == "*")
        {
            return true;
        }

        if (pattern.Contains('*'))
        {
            string regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$";
            return Regex.IsMatch(gameVersion, regex, RegexOptions.IgnoreCase);
        }

        if (string.Equals(pattern, gameVersion, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return gameVersion.StartsWith(pattern + ".", StringComparison.OrdinalIgnoreCase);
    }
}
