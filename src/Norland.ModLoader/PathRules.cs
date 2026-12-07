namespace Norland.ModLoader;

public static class PathRules
{
    public static string Normalize(string path)
    {
        return path.Replace('\\', '/');
    }

    public static bool IsSafeRelative(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path))
        {
            return false;
        }

        foreach (string part in path.Split('/', '\\'))
        {
            if (part.Length == 0 || part == "." || part == "..")
            {
                return false;
            }
        }

        return true;
    }

    public static string ToFullPath(string root, string relative)
    {
        return Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    public static bool IsInside(string path, string parent)
    {
        string childFull = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar)
                           + Path.DirectorySeparatorChar;
        string parentFull = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar)
                            + Path.DirectorySeparatorChar;

        return childFull.StartsWith(parentFull, StringComparison.OrdinalIgnoreCase);
    }
}
