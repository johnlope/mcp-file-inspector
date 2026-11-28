using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;
using McpFileInspector.Configurations;
using McpFileInspector.Model;

namespace McpFileInspector.Services;

public partial class FileService(CodeContextOptions limits, QueryBudget budget, IPathValidator paths) : IFileService
{
    public FileListResult GetFilteredFiles(string requestedPath, CancellationToken cancellationToken = default) =>
        SearchFiles(requestedPath, "*", cancellationToken);

    public FileListResult SearchFiles(string repositoryRoot, string searchPattern, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(searchPattern);
        var root = paths.ValidateAbsolutePath(repositoryRoot);

        budget.Begin(cancellationToken);

        var found = FindFiles(root, searchPattern, cancellationToken);
        var accepted = new List<string>();
        var truncated = found.Truncated;
        var reason = found.LimitReason;

        foreach (var file in found.Files)
        {
            var relative = paths.GetRelativePath(file);
            var stored = budget.TakeContent(relative, limits.MaxFileSize);

            if (stored.Truncated)
            {
                truncated = true;
                reason = stored.LimitReason;
                break;
            }

            accepted.Add(relative);
        }

        budget.Record("SearchFiles", paths.GetRelativePath(root));

        return new(accepted, truncated, reason);
    }

    public Task<SearchResult> ReadFileAsync(string fullPath, CancellationToken cancellationToken) =>
        ReadFileAsync(fullPath, null, null, cancellationToken);

    public async Task<SearchResult> ReadFileAsync(string fullPath, int? startLine = null, int? endLine = null,
        CancellationToken cancellationToken = default)
    {
        if (startLine is < 1 || endLine is < 1 || (startLine ?? 1) > (endLine ?? int.MaxValue))
            throw new ArgumentException("Invalid line range.");

        var path = paths.ValidateAbsolutePath(fullPath);

        budget.Begin(cancellationToken);

        using var deadline = budget.CreateDeadline(cancellationToken);
        var result = await ReadCoreAsync(path, startLine ?? 1, endLine, deadline.Token);

        budget.Record("ReadFile", result.File!, result.Lines?.Start, result.Lines?.End);

        return result;
    }

    public async Task<ContentSearchResult> SearchContentAsync(string repositoryRoot, string searchPattern, string searchTerm,
        SearchMode mode = SearchMode.Text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(searchTerm) || searchTerm.Length is < 2 or > 200 || !Enum.IsDefined(mode))
            throw new ArgumentException("Search requires a valid mode and text between 2 and 200 characters.");

        var regex = mode == SearchMode.Regex
            ? new Regex(searchTerm, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100))
            : null;
        var root = paths.ValidateAbsolutePath(repositoryRoot);

        budget.Begin(cancellationToken);

        using var deadline = budget.CreateDeadline(cancellationToken);
        var found = FindFiles(root, searchPattern, deadline.Token);
        var results = new List<SearchResult>();
        var truncated = found.Truncated;
        var reason = found.LimitReason;

        foreach (var file in found.Files)
        {
            budget.Check(deadline.Token);

            var content = await ReadCoreAsync(file, 1, null, deadline.Token);
            var lineNumber = 0;

            using var reader = new StringReader(content.Content!);

            while (reader.ReadLine() is { } line)
            {
                budget.Check(deadline.Token);
                lineNumber++;

                if (regex?.IsMatch(line) ?? line.Contains(searchTerm, StringComparison.Ordinal))
                    results.Add(new SearchResult { File = content.File, Line = lineNumber, Content = line });
            }

            if (content.Truncated)
            {
                truncated = true;
                reason = content.LimitReason;
                if (reason == "BYTE_LIMIT") break;
            }
        }

        budget.Record("SearchContent", paths.GetRelativePath(root));

        return new(results, truncated, reason);
    }

    public async Task<FileOutlineResult> GetFileOutlineAsync(string fullPath, CancellationToken cancellationToken = default)
    {
        var path = paths.ValidateAbsolutePath(fullPath);

        budget.Begin(cancellationToken);

        using var deadline = budget.CreateDeadline(cancellationToken);
        var content = await ReadCoreAsync(path, 1, null, deadline.Token);
        var symbols = new List<FileSymbol>();
        var lineNumber = 0;

        using var reader = new StringReader(content.Content!);

        while (reader.ReadLine() is { } line)
        {
            budget.Check(deadline.Token);
            lineNumber++;

            var trimmed = line.Trim();
            var symbol = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".cs" => ParseCSharpSymbol(trimmed, lineNumber),
                ".sql" => ParseSqlSymbol(trimmed, lineNumber),
                ".js" or ".ts" => ParseJsTsSymbol(trimmed, lineNumber),
                ".vb" => ParseVisualBasicSymbol(trimmed, lineNumber),
                _ => null
            };

            if (symbol is not null) symbols.Add(symbol);
        }

        budget.Record("GetFileOutline", content.File!, 1, lineNumber);

        return new(content.File!, lineNumber, symbols, content.Truncated, content.LimitReason);
    }

    public SessionSummary GetSessionSummary() => budget.Summary();

    private FileListResult FindFiles(string root, string pattern, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("The requested directory does not exist.");

        var pending = new Stack<string>();
        var files = new List<string>();
        pending.Push(root);

        while (pending.TryPop(out var directory))
        {
            budget.Check(cancellationToken);

            var entries = Directory.EnumerateFileSystemEntries(directory, "*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            }).Order(StringComparer.Ordinal);

            foreach (var entry in entries)
            {
                budget.Check(cancellationToken);

                string accepted;
                try { accepted = paths.ValidateAbsolutePath(entry); }
                catch (UnauthorizedAccessException) { continue; }
                catch (FileNotFoundException) { continue; }

                if (Directory.Exists(accepted))
                {
                    pending.Push(accepted);
                    continue;
                }

                if (!FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(accepted), ignoreCase: true)) continue;

                if (files.Count >= limits.MaxFilesToList)
                    return new(files, true, "FILE_COUNT_LIMIT");

                files.Add(accepted);
            }
        }

        return new(files);
    }

    private async Task<SearchResult> ReadCoreAsync(string file, int first, int? last, CancellationToken cancellationToken)
    {
        var path = paths.ValidateAbsolutePath(file);
        var selected = new StringBuilder();
        var lineNumber = 1;
        var stopped = false;

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 4096, useAsync: true);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[4096];

        while (!stopped)
        {
            budget.Check(cancellationToken);

            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read == 0) break;

            for (var index = 0; index < read; index++)
            {
                var character = buffer[index];

                if (lineNumber >= first && (!last.HasValue || lineNumber <= last))
                    selected.Append(character);

                if (selected.Length > limits.MaxFileSize)
                {
                    stopped = true;
                    break;
                }

                if (character == '\n')
                {
                    lineNumber++;
                    if (last.HasValue && lineNumber > last) { stopped = true; break; }
                }
            }
        }

        var raw = selected.ToString();

        if (raw.Length == 0 && first > 1)
            throw new ArgumentException("The start line is beyond the available file content.");

        var bounded = budget.TakeContent(raw, limits.MaxFileSize);
        var truncated = bounded.Truncated || selected.Length > limits.MaxFileSize;
        var reason = bounded.LimitReason ?? (truncated ? "FILE_SIZE_LIMIT" : null);
        var content = bounded.Content;
        var end = content.Length == 0 ? first : first + content.Count(c => c == '\n') - (content.EndsWith('\n') ? 1 : 0);

        return new SearchResult
        {
            File = paths.GetRelativePath(path),
            Content = content,
            ContentHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant(),
            Lines = content.Length == 0 ? null : new LineRange(first, end),
            Truncated = truncated,
            LimitReason = reason
        };
    }

    private static FileSymbol? ParseVisualBasicSymbol(string line, int number)
    {
        if (line.StartsWith('\'')) return null;

        var match = Regex.Match(line, @"\b(Class|Interface|Module|Sub|Function)\s+([A-Za-z0-9_]+)",
            RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);

        return match.Success ? new(match.Groups[1].Value, match.Groups[2].Value, number, line) : null;
    }
}
