using System.ComponentModel;
using McpFileInspector.Configurations;
using McpFileInspector.Model;
using McpFileInspector.Services;
using ModelContextProtocol.Server;

public sealed record RepositoryScopeInfo(Guid RepositoryId, string Name, string BaseCommit, string TargetCommit);

public sealed record ReviewScopeInfo(Guid ReviewRequestId, IReadOnlyList<RepositoryScopeInfo> Repositories,
    string ReadMode = "GitCommit (base/target); legacy file tools: WorkingTree");

public sealed class ReviewSessionTools(ReviewSession session, QueryBudget budget)
{
    [McpServerTool]
    [Description("Returns the immutable review scope supplied by the host. Use Git tools with base/target for review evidence. Legacy file tools explicitly read the working tree.")]
    public McpToolResponse<ReviewScopeInfo> GetReviewContext() => McpResponse.Success(new ReviewScopeInfo(
        session.ReviewRequestId, session.Repositories.Values.Select(r => new RepositoryScopeInfo(
            r.RepositoryId, r.Name, r.BaseCommit, r.TargetCommit)).ToArray()));

    [McpServerTool]
    [Description("Returns calls, bytes, elapsed time and relative query locations for this review session.")]
    public McpToolResponse<SessionSummary> GetSessionSummary() => McpResponse.Success(budget.Summary());
}
