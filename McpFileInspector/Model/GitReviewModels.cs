namespace McpFileInspector.Model;

public sealed record GitFileContent(Guid RepositoryId, string Commit, string BlobId, string Path,
    string Content, LineRange? Lines, string ContentHash, bool Truncated, string? LimitReason,
    string Source = "GitCommit");

public sealed record GitFileEntry(string Path, string BlobId);

public sealed record GitFileList(Guid RepositoryId, string Commit, IReadOnlyList<GitFileEntry> Files,
    bool Truncated, string? LimitReason);

public sealed record GitChangedFile(string Path, string Status);

public sealed record GitChangeList(Guid RepositoryId, string BaseCommit, string TargetCommit,
    IReadOnlyList<GitChangedFile> Files, bool Truncated, string? LimitReason);

public sealed record GitFileDiff(Guid RepositoryId, string BaseCommit, string TargetCommit, string Path,
    string Content, string ContentHash, bool Truncated, string? LimitReason, string Source = "GitDiff");

public sealed record GitContentSearch(Guid RepositoryId, string Commit, IReadOnlyList<SearchResult> Matches,
    bool Truncated, string? LimitReason);
