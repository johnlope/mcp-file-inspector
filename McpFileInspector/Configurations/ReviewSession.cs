using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace McpFileInspector.Configurations;

public sealed record ReviewRepository(Guid RepositoryId, string Name, string LocalPath, string BaseCommit, string TargetCommit);

public sealed record ReviewSessionDefinition(Guid ReviewRequestId, IReadOnlyList<ReviewRepository> Repositories);

/// <summary>Immutable authority supplied by the host before the stdio server starts, never by an agent tool.</summary>
public sealed class ReviewSession
{
    public Guid ReviewRequestId { get; }
    public IReadOnlyDictionary<string, ReviewRepository> Repositories { get; }

    public ReviewSession(ReviewSessionDefinition definition)
    {
        if (definition.ReviewRequestId == Guid.Empty || definition.Repositories is null || definition.Repositories.Count == 0)
            throw new ArgumentException("A review ID and at least one repository are required.");

        var repositories = new Dictionary<string, ReviewRepository>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<Guid>();

        foreach (var repository in definition.Repositories)
        {
            if (repository is null || repository.RepositoryId == Guid.Empty || !ids.Add(repository.RepositoryId) ||
                string.IsNullOrWhiteSpace(repository.Name) || string.IsNullOrWhiteSpace(repository.LocalPath) ||
                !Path.IsPathFullyQualified(repository.LocalPath) || !Directory.Exists(repository.LocalPath) ||
                !IsCommit(repository.BaseCommit) || !IsCommit(repository.TargetCommit))
                throw new ArgumentException("Each repository requires a unique ID, name, absolute local path and full base/target SHA.");

            if (!repositories.TryAdd(repository.Name, repository with { LocalPath = Path.GetFullPath(repository.LocalPath) }))
                throw new ArgumentException("Repository names must be unique within the review.");
        }

        ReviewRequestId = definition.ReviewRequestId;
        Repositories = new ReadOnlyDictionary<string, ReviewRepository>(repositories);
    }

    public static ReviewSession Load(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("The host must provide --session-file <review-session.json> or MCP_REVIEW_SESSION_FILE.");

        var definition = JsonSerializer.Deserialize<ReviewSessionDefinition>(File.ReadAllText(filePath),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new ArgumentException("The review session file is empty or invalid.");

        return new ReviewSession(definition);
    }

    private static bool IsCommit(string? sha) => sha is not null && Regex.IsMatch(sha, @"\A(?:[0-9a-fA-F]{40}|[0-9a-fA-F]{64})\z");
}
