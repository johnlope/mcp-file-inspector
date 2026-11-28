using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;
using McpFileInspector.Configurations;
using McpFileInspector.ContextGenerator.Services;
using McpFileInspector.Model;

namespace McpFileInspector.Services;

/// <summary>Read-only Git access. The host supplies repositories and both immutable revisions.</summary>
public sealed class GitReviewService(ReviewSession session, IPathValidator paths, FileReadPolicy policy,
    CodeContextOptions limits, QueryBudget budget)
{
    private readonly SemaphoreSlim validationGate = new(1);
    private readonly HashSet<string> validated = new(StringComparer.OrdinalIgnoreCase);

    public async Task<GitFileList> ListAsync(string repositoryName, string version = "target",
        string searchPattern = "*", CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(searchPattern);
        budget.Begin(cancellationToken);

        using var deadline = budget.CreateDeadline(cancellationToken);
        var (repository, runner) = await OpenAsync(repositoryName, deadline.Token);
        var commit = ResolveVersion(repository, version);
        var result = await ListCoreAsync(repository, runner, commit, searchPattern, deadline.Token);

        budget.Record("GitList", repository.Name + "@" + commit);

        return result;
    }

    public async Task<GitFileContent> ReadAsync(string repositoryName, string relativePath, string version = "target",
        int? startLine = null, int? endLine = null, CancellationToken cancellationToken = default)
    {
        var path = ValidatePath(relativePath);
        budget.Begin(cancellationToken);

        using var deadline = budget.CreateDeadline(cancellationToken);
        var (repository, runner) = await OpenAsync(repositoryName, deadline.Token);
        var commit = ResolveVersion(repository, version);
        var blob = await FindBlobAsync(runner, commit, path, deadline.Token)
            ?? throw new FileNotFoundException();

        await using var process = Open(runner, ["cat-file", "blob", blob], deadline.Token);
        var content = await LiteralContentReader.ReadAsync(process.Output, path, startLine ?? 1, endLine,
            limits.MaxFileSize, budget, deadline.Token);

        await process.CompleteAsync(deadline.Token);

        budget.Record("GitRead", repository.Name + "@" + commit + "/" + path, content.Lines?.Start, content.Lines?.End);

        return new(repository.RepositoryId, commit, blob, path, content.Content!, content.Lines,
            content.ContentHash!, content.Truncated, content.LimitReason);
    }

    public async Task<GitChangeList> ChangesAsync(string repositoryName, CancellationToken cancellationToken = default)
    {
        budget.Begin(cancellationToken);

        using var deadline = budget.CreateDeadline(cancellationToken);
        var (repository, runner) = await OpenAsync(repositoryName, deadline.Token);
        await using var process = Open(runner, ["diff", "--name-status", "-z", "--no-renames", "--no-ext-diff",
            "--no-textconv", repository.BaseCommit, repository.TargetCommit, "--"], deadline.Token);
        using var reader = new StreamReader(process.Output, Encoding.UTF8);
        var results = new List<GitChangedFile>();
        string? reason = null;

        while (await ReadEntryAsync(reader, deadline.Token) is { } status)
        {
            var path = await ReadEntryAsync(reader, deadline.Token) ?? throw new GitReadException();
            if (!IsAllowedPath(path)) continue;

            // Only regular files are exposed; a symlink/submodule is never executable evidence.
            try
            {
                if (await FindBlobAsync(runner, status == "D" ? repository.BaseCommit : repository.TargetCommit,
                    path, deadline.Token) is null) continue;
            }
            catch (UnsupportedContentException) { continue; }

            if (results.Count >= limits.MaxFilesToList) { reason = "FILE_COUNT_LIMIT"; break; }
            if (!budget.TryConsume(Encoding.UTF8.GetByteCount(path) + status.Length)) { reason = "BYTE_LIMIT"; break; }

            results.Add(new(path, status));
        }

        if (reason is null) await process.CompleteAsync(deadline.Token);

        budget.Record("GitChanges", repository.Name + "@" + repository.BaseCommit + ".." + repository.TargetCommit);

        return new(repository.RepositoryId, repository.BaseCommit, repository.TargetCommit, results, reason is not null, reason);
    }

    public async Task<GitFileDiff> DiffAsync(string repositoryName, string relativePath, int contextLines = 3,
        CancellationToken cancellationToken = default)
    {
        if (contextLines is < 0 or > 50) throw new ArgumentException("Context lines must be between 0 and 50.");
        var path = ValidatePath(relativePath);
        budget.Begin(cancellationToken);

        using var deadline = budget.CreateDeadline(cancellationToken);
        var (repository, runner) = await OpenAsync(repositoryName, deadline.Token);
        var before = await FindBlobAsync(runner, repository.BaseCommit, path, deadline.Token);
        var after = await FindBlobAsync(runner, repository.TargetCommit, path, deadline.Token);
        if (before is null && after is null) throw new FileNotFoundException();

        await using var process = Open(runner, ["diff", "--no-ext-diff", "--no-textconv", "--no-color",
            "--no-renames", "--src-prefix=a/", "--dst-prefix=b/", "--unified=" + contextLines,
            repository.BaseCommit, repository.TargetCommit, "--", path], deadline.Token);
        var result = await LiteralContentReader.ReadAsync(process.Output, path, 1, null, limits.MaxFileSize, budget, deadline.Token);

        await process.CompleteAsync(deadline.Token);

        budget.Record("GitDiff", repository.Name + "@" + repository.BaseCommit + ".." + repository.TargetCommit + "/" + path);

        return new(repository.RepositoryId, repository.BaseCommit, repository.TargetCommit, path,
            result.Content!, result.ContentHash!, result.Truncated, result.LimitReason);
    }

    public async Task<GitContentSearch> SearchAsync(string repositoryName, string content, string searchPattern = "*",
        string version = "target", SearchMode mode = SearchMode.Text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(content) || content.Length is < 2 or > 200 || !Enum.IsDefined(mode))
            throw new ArgumentException("Search requires a valid mode and text between 2 and 200 characters.");
        ArgumentException.ThrowIfNullOrWhiteSpace(searchPattern);
        var regex = mode == SearchMode.Regex
            ? new Regex(content, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)) : null;
        budget.Begin(cancellationToken);

        using var deadline = budget.CreateDeadline(cancellationToken);
        var (repository, runner) = await OpenAsync(repositoryName, deadline.Token);
        var commit = ResolveVersion(repository, version);
        var listing = await ListCoreAsync(repository, runner, commit, searchPattern, deadline.Token);
        var matches = new List<SearchResult>();
        var reason = listing.LimitReason;

        foreach (var file in listing.Files)
        {
            await using var process = Open(runner, ["cat-file", "blob", file.BlobId], deadline.Token);
            SearchResult text;

            try
            {
                text = await LiteralContentReader.ReadAsync(process.Output, file.Path, 1, null, limits.MaxFileSize, budget, deadline.Token);
            }
            catch (UnsupportedContentException) { reason ??= "UNSUPPORTED_CONTENT"; continue; }

            await process.CompleteAsync(deadline.Token);

            using var lines = new StringReader(text.Content!);
            var lineNumber = 0;

            while (lines.ReadLine() is { } line)
            {
                budget.Check(deadline.Token);
                lineNumber++;
                if (!(regex?.IsMatch(line) ?? line.Contains(content, StringComparison.Ordinal))) continue;
                if (matches.Count >= limits.MaxFilesToList) { reason = "MATCH_COUNT_LIMIT"; break; }

                matches.Add(new SearchResult
                {
                    File = file.Path, Content = line, Line = lineNumber, Lines = new(lineNumber, lineNumber),
                    Source = "GitCommit",
                    ContentHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(line))).ToLowerInvariant(),
                    Truncated = text.Truncated && lineNumber == text.Lines?.End,
                    LimitReason = text.Truncated && lineNumber == text.Lines?.End ? text.LimitReason : null
                });
            }

            reason = text.LimitReason ?? reason;
            if (reason is "BYTE_LIMIT" or "MATCH_COUNT_LIMIT") break;
        }

        budget.Record("GitSearch", repository.Name + "@" + commit);

        return new(repository.RepositoryId, commit, matches, reason is not null, reason);
    }

    private async Task<GitFileList> ListCoreAsync(ReviewRepository repository, GitProcessRunner runner, string commit,
        string pattern, CancellationToken cancellationToken)
    {
        await using var process = Open(runner, ["ls-tree", "-r", "-z", "--full-tree", commit, "--"], cancellationToken);
        using var reader = new StreamReader(process.Output, Encoding.UTF8);
        var results = new List<GitFileEntry>();
        string? reason = null;

        while (await ReadEntryAsync(reader, cancellationToken) is { } entry)
        {
            var file = ParseTreeEntry(entry);
            if (file is null || !IsAllowedPath(file.Path) ||
                !FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(file.Path), ignoreCase: true)) continue;

            if (results.Count >= limits.MaxFilesToList) { reason = "FILE_COUNT_LIMIT"; break; }
            if (!budget.TryConsume(Encoding.UTF8.GetByteCount(file.Path) + file.BlobId.Length)) { reason = "BYTE_LIMIT"; break; }

            results.Add(file);
        }

        if (reason is null) await process.CompleteAsync(cancellationToken);

        return new(repository.RepositoryId, commit, results, reason is not null, reason);
    }

    private async Task<(ReviewRepository, GitProcessRunner)> OpenAsync(string name, CancellationToken cancellationToken)
    {
        if (!session.Repositories.TryGetValue(name, out var repository)) throw new ArgumentException("Unknown review repository.");
        var root = paths.GetRepositoryRoot(name);
        var runner = new GitProcessRunner(root);

        await validationGate.WaitAsync(cancellationToken);

        try
        {
            if (!validated.Contains(name))
            {
                var actualRoot = (await ReadSmallAsync(runner, ["rev-parse", "--show-toplevel"], cancellationToken)).Trim();
                if (!Path.GetFullPath(actualRoot).TrimEnd(Path.DirectorySeparatorChar).Equals(
                    Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar), OperatingSystem.IsWindows()
                        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                    throw new UnauthorizedAccessException();

                foreach (var commit in new[] { repository.BaseCommit, repository.TargetCommit })
                {
                    var resolved = (await ReadSmallAsync(runner, ["rev-parse", "--verify", commit + "^{commit}"], cancellationToken)).Trim();
                    if (!resolved.Equals(commit, StringComparison.OrdinalIgnoreCase)) throw new GitReadException();
                }

                validated.Add(name);
            }
        }
        finally { validationGate.Release(); }

        return (repository, runner);
    }

    private static string ResolveVersion(ReviewRepository repository, string version) => version.ToLowerInvariant() switch
    {
        "base" => repository.BaseCommit,
        "target" => repository.TargetCommit,
        _ => throw new ArgumentException("Version must be base or target, as supplied by the review host.")
    };

    private string ValidatePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        path = path.Replace('\\', '/');
        if (Path.IsPathRooted(path) || path.Any(char.IsControl) || path.Contains(':') ||
            path.Split('/').Any(p => p is ".." or "." or "")) throw new UnauthorizedAccessException();
        if (!policy.Allows(path, false)) throw new UnauthorizedAccessException();

        return path;
    }

    private bool IsAllowedPath(string path)
    {
        try { ValidatePath(path); return true; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static async Task<string?> FindBlobAsync(GitProcessRunner runner, string commit, string path, CancellationToken cancellationToken)
    {
        var entry = await ReadSmallAsync(runner, ["ls-tree", "-z", commit, "--", path], cancellationToken);
        if (entry.Length == 0) return null;
        var file = ParseTreeEntry(entry.TrimEnd('\0'));
        if (file is null) throw new UnsupportedContentException();
        if (!file.Path.Equals(path, StringComparison.Ordinal)) throw new UnauthorizedAccessException();

        return file.BlobId;
    }

    private static GitFileEntry? ParseTreeEntry(string entry)
    {
        var tab = entry.IndexOf('\t');
        if (tab < 0) throw new GitReadException();
        var header = entry[..tab].Split(' ');
        if (header.Length != 3) throw new GitReadException();
        if (header[0] is not ("100644" or "100755") || header[1] != "blob") return null;

        return new(entry[(tab + 1)..], header[2]);
    }

    private static GitReadProcess Open(GitProcessRunner runner, IReadOnlyList<string> args, CancellationToken token) =>
        runner.OpenRead(["--no-pager", "--no-optional-locks", "--no-replace-objects", "--literal-pathspecs", "-c", "core.fsmonitor=false", .. args], token);

    private static async Task<string> ReadSmallAsync(GitProcessRunner runner, IReadOnlyList<string> args, CancellationToken token)
    {
        await using var process = Open(runner, args, token);
        using var reader = new StreamReader(process.Output, Encoding.UTF8);
        var buffer = new char[32769];
        var count = await reader.ReadBlockAsync(buffer.AsMemory(), token);
        if (count == buffer.Length) throw new GitReadException();

        await process.CompleteAsync(token);

        return new string(buffer, 0, count);
    }

    private async Task<string?> ReadEntryAsync(StreamReader reader, CancellationToken token)
    {
        var value = new StringBuilder();
        var character = new char[1];

        while (await reader.ReadAsync(character.AsMemory(), token) != 0)
        {
            budget.Check(token);
            if (character[0] == '\0') return value.ToString();
            if (value.Length >= 32768) throw new GitReadException();
            value.Append(character[0]);
        }

        if (value.Length != 0) throw new GitReadException();
        return null;
    }
}
