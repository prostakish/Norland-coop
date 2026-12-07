using System.Text.Json.Nodes;
using Norland.ModLoader.Diagnostics;

namespace Norland.ModLoader.Patching;

public static class PatchApplier
{
    public static bool Apply(JsonNode root, PatchDocument document, string label, DiagnosticBag diagnostics)
    {
        for (int i = 0; i < document.Ops.Count; i++)
        {
            PatchOperation operation = document.Ops[i];
            string where = $"{label} op #{i + 1} ({operation.Op} {operation.Path})";

            try
            {
                ApplyOperation(root, operation);
            }
            catch (PatchException ex)
            {
                diagnostics.Error("PATCH_FAILED", $"{where}: {ex.Message}");
                return false;
            }
            catch (FormatException ex)
            {
                diagnostics.Error("PATCH_FAILED", $"{where}: {ex.Message}");
                return false;
            }
        }

        return true;
    }

    private static void ApplyOperation(JsonNode root, PatchOperation operation)
    {
        string[] tokens = JsonPointer.Parse(operation.Path);

        switch (operation.Op.ToLowerInvariant())
        {
            case "add":
                Add(root, tokens, operation.Value);
                break;

            case "replace":
                Replace(root, tokens, operation.Value);
                break;

            case "remove":
                Remove(root, tokens);
                break;

            case "test":
                Test(root, tokens, operation.Value);
                break;

            case "merge":
                Merge(root, tokens, operation.Value);
                break;

            default:
                throw new PatchException($"Unknown operation '{operation.Op}'.");
        }
    }

    private static void Add(JsonNode root, IReadOnlyList<string> tokens, JsonNode? value)
    {
        if (tokens.Count == 0)
        {
            throw new PatchException("Cannot add at the document root.");
        }

        JsonNode? parent = JsonPointer.Resolve(root, tokens, tokens.Count - 1);
        string last = tokens[^1];

        switch (parent)
        {
            case JsonObject obj:
                obj[last] = value?.DeepClone();
                break;

            case JsonArray array:
                if (!JsonPointer.TryGetIndex(last, array.Count, allowEnd: true, out int index))
                {
                    throw new PatchException($"Array index '{last}' is out of range.");
                }

                array.Insert(index, value?.DeepClone());
                break;

            default:
                throw new PatchException("Parent path does not exist.");
        }
    }

    private static void Replace(JsonNode root, IReadOnlyList<string> tokens, JsonNode? value)
    {
        if (tokens.Count == 0)
        {
            throw new PatchException("Root replacement is not supported, replace the whole file instead.");
        }

        JsonNode? parent = JsonPointer.Resolve(root, tokens, tokens.Count - 1);
        string last = tokens[^1];

        switch (parent)
        {
            case JsonObject obj:
                if (!obj.ContainsKey(last))
                {
                    throw new PatchException($"Path '{string.Join("/", tokens)}' does not exist.");
                }

                obj[last] = value?.DeepClone();
                break;

            case JsonArray array:
                if (!JsonPointer.TryGetIndex(last, array.Count, allowEnd: false, out int index))
                {
                    throw new PatchException($"Array index '{last}' is out of range.");
                }

                array[index] = value?.DeepClone();
                break;

            default:
                throw new PatchException("Parent path does not exist.");
        }
    }

    private static void Remove(JsonNode root, IReadOnlyList<string> tokens)
    {
        if (tokens.Count == 0)
        {
            throw new PatchException("Cannot remove the document root.");
        }

        JsonNode? parent = JsonPointer.Resolve(root, tokens, tokens.Count - 1);
        string last = tokens[^1];

        switch (parent)
        {
            case JsonObject obj:
                if (!obj.Remove(last))
                {
                    throw new PatchException($"Path '{string.Join("/", tokens)}' does not exist.");
                }

                break;

            case JsonArray array:
                if (!JsonPointer.TryGetIndex(last, array.Count, allowEnd: false, out int index))
                {
                    throw new PatchException($"Array index '{last}' is out of range.");
                }

                array.RemoveAt(index);
                break;

            default:
                throw new PatchException("Parent path does not exist.");
        }
    }

    private static void Test(JsonNode root, IReadOnlyList<string> tokens, JsonNode? value)
    {
        JsonNode? actual = JsonPointer.Resolve(root, tokens, tokens.Count);

        if (!JsonNode.DeepEquals(actual, value))
        {
            throw new PatchException(
                $"Test failed at '{string.Join("/", tokens)}': value does not match.");
        }
    }

    private static void Merge(JsonNode root, IReadOnlyList<string> tokens, JsonNode? value)
    {
        if (tokens.Count == 0)
        {
            throw new PatchException("Root merge is not supported, replace the whole file instead.");
        }

        JsonNode? target = JsonPointer.Resolve(root, tokens, tokens.Count);

        if (target is JsonObject targetObject && value is JsonObject patchObject)
        {
            MergeObjects(targetObject, patchObject);
            return;
        }

        Replace(root, tokens, value);
    }

    private static void MergeObjects(JsonObject target, JsonObject patch)
    {
        foreach (var pair in patch)
        {
            if (target[pair.Key] is JsonObject existing && pair.Value is JsonObject nested)
            {
                MergeObjects(existing, nested);
            }
            else
            {
                target[pair.Key] = pair.Value?.DeepClone();
            }
        }
    }
}
