using System.ComponentModel;
using McpFileInspector.Model;
using McpFileInspector.Services;
using ModelContextProtocol.Server;

public sealed class GitReviewTools(GitReviewService git)
{
    [McpServerTool, Description("Lists allowed regular files at the review base or target commit. Never reads the working tree. Check truncation metadata.")]
    public Task<McpToolResponse<GitFileList>> ListFilesAtCommit(string repositoryName, string version = "target",
        string searchPattern = "*", CancellationToken cancellationToken = default) =>
        Invoke(() => git.ListAsync(repositoryName, version, searchPattern, cancellationToken), cancellationToken);

    [McpServerTool, Description("Reads literal code from the review base or target commit with 1-based inclusive lines, blob ID and SHA256 evidence hash. Check truncation metadata.")]
    public Task<McpToolResponse<GitFileContent>> ReadFileAtCommit(string repositoryName, string relativeFilePath,
        string version = "target", int? startLine = null, int? endLine = null, CancellationToken cancellationToken = default) =>
        Invoke(() => git.ReadAsync(repositoryName, relativeFilePath, version, startLine, endLine, cancellationToken), cancellationToken);

    [McpServerTool, Description("Lists allowed files changed between the review's fixed base and target. Renames are delete/add pairs. Results may be partial.")]
    public Task<McpToolResponse<GitChangeList>> ListChangedFiles(string repositoryName, CancellationToken cancellationToken = default) =>
        Invoke(() => git.ChangesAsync(repositoryName, cancellationToken), cancellationToken);

    [McpServerTool, Description("Reads the literal Git diff of an allowed file between the review base and target. No external diff drivers or text conversion. Check truncation metadata.")]
    public Task<McpToolResponse<GitFileDiff>> GetFileDiff(string repositoryName, string relativeFilePath,
        int contextLines = 3, CancellationToken cancellationToken = default) =>
        Invoke(() => git.DiffAsync(repositoryName, relativeFilePath, contextLines, cancellationToken), cancellationToken);

    [McpServerTool, Description("Searches literal code at the fixed review base or target, including related files. Text is case-sensitive; Regex has a match timeout. Coverage is bounded by file, byte, time and result limits. Check truncation metadata.")]
    public Task<McpToolResponse<GitContentSearch>> SearchContentAtCommit(string repositoryName, string content,
        string searchPattern = "*", string version = "target", string mode = "Text", CancellationToken cancellationToken = default) =>
        Invoke(() =>
        {
            if (!Enum.TryParse<SearchMode>(mode, true, out var selected) || !Enum.IsDefined(selected))
                throw new ArgumentException("Invalid search mode.");

            return git.SearchAsync(repositoryName, content, searchPattern, version, selected, cancellationToken);
        }, cancellationToken);

    private static async Task<McpToolResponse<T>> Invoke<T>(Func<Task<T>> action, CancellationToken token)
    {
        try { return McpResponse.Success(await action()); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { return McpResponse.Fail<T>("TIME_LIMIT", "The review read deadline was reached."); }
        catch (Exception error) { return McpResponse.Fail<T>(error); }
    }
}
