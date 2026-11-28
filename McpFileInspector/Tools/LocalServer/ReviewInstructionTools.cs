using System.ComponentModel;
using McpFileInspector.Model;
using McpFileInspector.Services;
using ModelContextProtocol.Server;

public sealed class ReviewInstructionTools(ReviewInstructionService instructions)
{
    [McpServerTool, Description("Lists approved instruction IDs. No arbitrary blob, URL, account or filesystem path is accepted.")]
    public McpToolResponse<IReadOnlyList<string>> ListReviewInstructions() => McpResponse.Success(ReviewInstructionService.ListIds());

    [McpServerTool, Description("Loads complete private review instructions: general plus csharp, vbnet or sql. First successful document versions are pinned for this review and include SHA256, ETag and version metadata. Fails rather than returning incomplete rules.")]
    public async Task<McpToolResponse<ReviewInstructions>> GetReviewInstructions(string language,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return McpResponse.Success(await instructions.GetAsync(language, cancellationToken));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return McpResponse.Fail<ReviewInstructions>("TIME_LIMIT", "The review read deadline was reached.");
        }
        catch (Exception error)
        {
            return McpResponse.Fail<ReviewInstructions>(error);
        }
    }
}
