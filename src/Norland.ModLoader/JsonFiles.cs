using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Norland.ModLoader;

public static class JsonFiles
{
    public static readonly JsonSerializerOptions ReaderOptions = new()
    {
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        PropertyNameCaseInsensitive = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    public static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public static readonly JsonSerializerOptions WriterOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    public static JsonNode ParseNode(string text)
    {
        JsonNode? node = JsonNode.Parse(text, null, DocumentOptions);
        if (node is null)
        {
            throw new JsonException("Document is empty.");
        }

        return node;
    }

    public static byte[] Serialize(JsonNode node)
    {
        return Encoding.UTF8.GetBytes(node.ToJsonString(WriterOptions));
    }
}
