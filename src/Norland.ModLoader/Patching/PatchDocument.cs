using System.Text.Json.Nodes;

namespace Norland.ModLoader.Patching;

public sealed class PatchDocument
{
    public string? File { get; set; }

    public List<PatchOperation> Ops { get; set; } = new();
}

public sealed class PatchOperation
{
    public string Op { get; set; } = "";

    public string Path { get; set; } = "";

    public JsonNode? Value { get; set; }
}

public sealed class PatchException : Exception
{
    public PatchException(string message) : base(message)
    {
    }
}
