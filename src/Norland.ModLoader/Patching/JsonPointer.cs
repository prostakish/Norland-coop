using System.Globalization;
using System.Text.Json.Nodes;

namespace Norland.ModLoader.Patching;

public static class JsonPointer
{
    public static string[] Parse(string pointer)
    {
        if (pointer.Length == 0)
        {
            return Array.Empty<string>();
        }

        if (pointer[0] != '/')
        {
            throw new FormatException($"JSON Pointer must start with '/': '{pointer}'.");
        }

        string[] parts = pointer.Split('/');
        var tokens = new string[parts.Length - 1];

        for (int i = 1; i < parts.Length; i++)
        {
            tokens[i - 1] = Unescape(parts[i]);
        }

        return tokens;
    }

    public static JsonNode? Resolve(JsonNode root, IReadOnlyList<string> tokens, int count)
    {
        JsonNode? current = root;

        for (int i = 0; i < count; i++)
        {
            switch (current)
            {
                case JsonObject obj:
                    if (!obj.TryGetPropertyValue(tokens[i], out current))
                    {
                        return null;
                    }

                    break;

                case JsonArray array:
                    if (!TryGetIndex(tokens[i], array.Count, allowEnd: false, out int index))
                    {
                        return null;
                    }

                    current = array[index];
                    break;

                default:
                    return null;
            }
        }

        return current;
    }

    public static bool TryGetIndex(string token, int count, bool allowEnd, out int index)
    {
        index = -1;

        if (token == "-")
        {
            if (!allowEnd)
            {
                return false;
            }

            index = count;
            return true;
        }

        if (!int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
        {
            return false;
        }

        if (parsed < 0 || parsed > count || (!allowEnd && parsed == count))
        {
            return false;
        }

        index = parsed;
        return true;
    }

    private static string Unescape(string token)
    {
        return token.Replace("~1", "/").Replace("~0", "~");
    }
}
