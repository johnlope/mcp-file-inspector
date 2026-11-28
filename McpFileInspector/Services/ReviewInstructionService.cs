using System.Security.Cryptography;
using System.Text;
using McpFileInspector.Configurations;

namespace McpFileInspector.Services;

public sealed record InstructionSourceDocument(string Content, string ETag, string? VersionId, DateTimeOffset LastModified);
public sealed record ReviewInstructionDocument(string Id, string Content, string ContentHash, string ETag,
    string? VersionId, DateTimeOffset LastModified);
public sealed record ReviewInstructions(string Language, IReadOnlyList<ReviewInstructionDocument> Documents);

public interface IInstructionDocumentSource
{
    Task<InstructionSourceDocument> ReadAsync(string relativeBlobPath, CancellationToken cancellationToken);
}

public sealed class InstructionReadException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>Only approved document IDs are exposed. First successful contents are pinned for this process/review.</summary>
public sealed class ReviewInstructionService(IInstructionDocumentSource source, InstructionStorageOptions options, QueryBudget budget)
{
    private static readonly IReadOnlyDictionary<string, string> Catalog = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["general"] = "copilot-instructions.md",
        ["csharp"] = "instructions/code-review-csharp-instructions.md",
        ["vbnet"] = "instructions/code-review-vbnet-instructions.md",
        ["sql"] = "instructions/code-review-sql-instructions.md"
    };
    private readonly SemaphoreSlim gate = new(1);
    private readonly Dictionary<string, ReviewInstructionDocument> cache = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<string> ListIds() => Catalog.Keys.ToArray();

    public async Task<ReviewInstructions> GetAsync(string language, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(language);
        language = language.ToLowerInvariant();
        if (!Catalog.ContainsKey(language)) throw new ArgumentException("Instruction ID must be general, csharp, vbnet or sql.");
        budget.Begin(cancellationToken);

        using var deadline = budget.CreateDeadline(cancellationToken);
        await gate.WaitAsync(deadline.Token);

        try
        {
            var documents = new List<ReviewInstructionDocument>();

            foreach (var id in language == "general" ? new[] { "general" } : new[] { "general", language })
            {
                if (!cache.TryGetValue(id, out var document))
                {
                    var received = await source.ReadAsync(Catalog[id], deadline.Token);
                    if (string.IsNullOrWhiteSpace(received.Content))
                        throw new InstructionReadException("INSTRUCTIONS_EMPTY", "A required instruction document is empty.");
                    if (Encoding.UTF8.GetByteCount(received.Content) > options.MaxDocumentBytes)
                        throw new InstructionReadException("INSTRUCTIONS_TOO_LARGE", "A required instruction document exceeds the configured limit.");

                    document = new(id, received.Content,
                        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(received.Content))).ToLowerInvariant(),
                        received.ETag, received.VersionId, received.LastModified);
                    cache.Add(id, document);
                }

                documents.Add(document);
            }

            budget.Check(deadline.Token);
            // Mandatory rules must be returned completely or fail; no partial instruction bundles.
            if (!budget.TryConsume(documents.Sum(d => (long)Encoding.UTF8.GetByteCount(d.Content))))
                throw new QueryLimitException("BYTE_LIMIT", "The complete required instructions do not fit within the remaining session budget.");

            foreach (var document in documents) budget.Record("Instructions", document.Id + "@" + document.ContentHash);

            return new(language, documents);
        }
        finally { gate.Release(); }
    }
}
