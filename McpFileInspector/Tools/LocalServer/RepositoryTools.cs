using System.ComponentModel;
using McpFileInspector.Model;
using McpFileInspector.Services;
using ModelContextProtocol.Server;

public sealed class RepositoryTools(IPathValidator paths, IFileService files)
{
    [McpServerTool]
    [Description("Lists allowed files in a repository from this review session. Reads the working tree. Check Truncated and LimitReason.")]
    public Task<McpToolResponse<FileListResult>> ListFiles(
        [Description("Repository name from GetReviewContext")] string repositoryName,
        CancellationToken cancellationToken = default) =>
        Invoke(() => Task.FromResult(files.GetFilteredFiles(paths.ValidateAndResolvePath(repositoryName, ""), cancellationToken)), cancellationToken);

    [McpServerTool]
    [Description("Reads literal working-tree file content, optionally by 1-based line range. This does not read a Git commit. Check Truncated and LimitReason before using evidence.")]
    public Task<McpToolResponse<SearchResult>> ReadFile(
        [Description("Repository name from GetReviewContext")] string repositoryName,
        [Description("Relative allowed file path")] string relativeFilePath,
        [Description("Optional 1-based start line")] int? startLine = null,
        [Description("Optional inclusive end line")] int? endLine = null,
        CancellationToken cancellationToken = default) =>
        Invoke(() => files.ReadFileAsync(paths.ValidateAndResolvePath(repositoryName, relativeFilePath),
            startLine, endLine, cancellationToken), cancellationToken);

    [McpServerTool]
    [Description("Finds allowed working-tree files in the current review scope, with explicit truncation metadata.")]
    public Task<McpToolResponse<FileListResult>> SearchFiles(
        [Description("Repository name from GetReviewContext")] string repositoryName,
        [Description("File name or glob, for example *Service.cs")] string searchPattern,
        [Description("Optional relative directory")] string? subDirectory = null,
        CancellationToken cancellationToken = default) =>
        Invoke(() => Task.FromResult(files.SearchFiles(paths.ValidateAndResolvePath(repositoryName, subDirectory ?? ""),
            searchPattern, cancellationToken)), cancellationToken);

    [McpServerTool]
    [Description("Searches literal working-tree content. Text mode is case-sensitive; Regex mode has a bounded match timeout. Results may be partial.")]
    public Task<McpToolResponse<ContentSearchResult>> SearchContentAsync(
        [Description("Repository name from GetReviewContext")] string repositoryName,
        [Description("File name glob")] string searchPattern,
        [Description("Text or regex between 2 and 200 characters")] string content,
        [Description("Text or Regex")] string mode,
        CancellationToken cancellationToken = default) =>
        Invoke(() =>
        {
            if (!Enum.TryParse<SearchMode>(mode, true, out var selected) || !Enum.IsDefined(selected))
                throw new ArgumentException("Invalid search mode.");

            return files.SearchContentAsync(paths.ValidateAndResolvePath(repositoryName, ""), searchPattern,
                content, selected, cancellationToken);
        }, cancellationToken);

    [McpServerTool]
    [Description("Gets classes, methods and procedures from allowed working-tree file content. Supports C#, VB.NET, SQL, JS and TS. Check truncation metadata.")]
    public Task<McpToolResponse<FileOutlineResult>> GetFileOutline(
        [Description("Repository name from GetReviewContext")] string repositoryName,
        [Description("Relative allowed file path")] string relativeFilePath,
        CancellationToken cancellationToken = default) =>
        Invoke(() => files.GetFileOutlineAsync(paths.ValidateAndResolvePath(repositoryName, relativeFilePath),
            cancellationToken), cancellationToken);

    private static async Task<McpToolResponse<T>> Invoke<T>(Func<Task<T>> query, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            return McpResponse.Success(await query());
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return McpResponse.Fail<T>("TIME_LIMIT", "The review read deadline was reached.");
        }
        catch (Exception error)
        {
            return McpResponse.Fail<T>(error);
        }
    }
}
