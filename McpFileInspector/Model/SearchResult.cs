using System.Text.Json.Serialization;

namespace McpFileInspector.Model;

public class SearchResult
{
    [JsonPropertyName("file"), 
    JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? File { get; init; }
    [JsonPropertyName("line")]
    public int Line { get; init; }
    [JsonPropertyName("content"), 
    JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Content { get; init; }

    [JsonPropertyName("lines"),
    JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LineRange? Lines { get; init; }

    [JsonPropertyName("truncated")] public bool Truncated { get; init; }
    [JsonPropertyName("limitReason")] public string? LimitReason { get; init; }
    [JsonPropertyName("source")] public string Source { get; init; } = "WorkingTree";
    [JsonPropertyName("contentHash")] public string? ContentHash { get; init; }
}

public sealed record LineRange([property: JsonPropertyName("start")] int Start, [property: JsonPropertyName("end")] int End);

public sealed record FileListResult([property: JsonPropertyName("files")] IReadOnlyList<string> Files,
    [property: JsonPropertyName("truncated")] bool Truncated = false,
    [property: JsonPropertyName("limitReason")] string? LimitReason = null);

public sealed record ContentSearchResult([property: JsonPropertyName("matches")] IReadOnlyList<SearchResult> Matches,
    [property: JsonPropertyName("truncated")] bool Truncated = false,
    [property: JsonPropertyName("limitReason")] string? LimitReason = null);
