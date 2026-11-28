using System;
using McpFileInspector.Model;

namespace McpFileInspector.Services;

public interface IFileService
{
    FileListResult GetFilteredFiles(string requestedPath, CancellationToken cancellationToken = default);
    FileListResult SearchFiles(string repositoryRoot, string searchPattern, CancellationToken cancellationToken = default);
    Task<ContentSearchResult> SearchContentAsync(string repositoryRoot, string searchPattern, string searchTerm, SearchMode mode = SearchMode.Text, CancellationToken cancellationToken = default);
    Task<SearchResult> ReadFileAsync(string fullPath, CancellationToken cancellationToken);
    Task<SearchResult> ReadFileAsync(string fullPath, int? startLine = null, int? endLine = null, CancellationToken cancellationToken = default);
    Task<FileOutlineResult> GetFileOutlineAsync(string fullPath, CancellationToken cancellationToken = default);
    SessionSummary GetSessionSummary();
}
