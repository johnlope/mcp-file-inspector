using McpFileInspector.Configurations;
using McpFileInspector.Services;
using McpFileInspector.Tests.Fixtures;

namespace McpFileInspector.Tests;

public class ReviewInstructionTests
{
    private sealed class MemorySource : IInstructionDocumentSource
    {
        public string Content { get; set; } = "# Required rules\n    literal instructions\n";
        public int Calls { get; private set; }
        public List<string> Paths { get; } = [];
        public Exception? Error { get; set; }
        public Task<InstructionSourceDocument> ReadAsync(string path, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Calls++;
            Paths.Add(path);
            if (Error is not null) throw Error;
            return Task.FromResult(new InstructionSourceDocument(Content, "etag-" + Calls, "version-" + Calls, DateTimeOffset.UnixEpoch));
        }
    }

    [Fact]
    public async Task LoadsGeneralAndLanguageRulesAndPinsVersionsAcrossConcurrentCalls()
    {
        using var fixture = new ConfigurationFixture();
        var source = new MemorySource();
        var service = new ReviewInstructionService(source, new(), fixture.Create().Budget);
        var first = await service.GetAsync("CSHARP");
        source.Content = "changed later";
        var later = await Task.WhenAll(service.GetAsync("csharp"), service.GetAsync("sql"));
        Assert.Equal(3, source.Calls);
        Assert.Equal(new[] { "general", "csharp" }, first.Documents.Select(d => d.Id));
        Assert.Equal(first.Documents[0], later[1].Documents[0]);
        Assert.Equal(first.Documents[1], later[0].Documents[1]);
        Assert.Equal("etag-2", first.Documents[1].ETag);
        Assert.Equal("version-2", first.Documents[1].VersionId);
        Assert.Equal(64, first.Documents[1].ContentHash.Length);
        Assert.Equal(new[] { "copilot-instructions.md", "instructions/code-review-csharp-instructions.md",
            "instructions/code-review-sql-instructions.md" }, source.Paths);
    }

    [Theory]
    [InlineData("../secret")]
    [InlineData("https://other/blob.md")]
    [InlineData("ui")]
    public async Task DeniesUnapprovedDocumentIdsWithoutCallingStorage(string id)
    {
        using var fixture = new ConfigurationFixture();
        var source = new MemorySource();
        var tools = new ReviewInstructionTools(new(source, new(), fixture.Create().Budget));
        Assert.Equal("INVALID_ARGUMENT", (await tools.GetReviewInstructions(id)).Error!.Code);
        Assert.Equal(0, source.Calls);
    }

    [Fact]
    public async Task NeverReturnsPartialMandatoryInstructions()
    {
        using var fixture = new ConfigurationFixture();
        fixture.CodeContextOptions.MaxBytes = 10;
        var tools = new ReviewInstructionTools(new(new MemorySource(), new(), fixture.Create().Budget));
        var result = await tools.GetReviewInstructions("csharp");
        Assert.False(result.Success);
        Assert.Null(result.Results);
        Assert.Equal("BYTE_LIMIT", result.Error!.Code);
    }

    [Theory]
    [InlineData("", 100, "INSTRUCTIONS_EMPTY")]
    [InlineData("too long", 2, "INSTRUCTIONS_TOO_LARGE")]
    public async Task RequiredDocumentsCannotBeEmptyOrOversized(string text, int max, string code)
    {
        using var fixture = new ConfigurationFixture();
        var tools = new ReviewInstructionTools(new(new MemorySource { Content = text },
            new InstructionStorageOptions { MaxDocumentBytes = max }, fixture.Create().Budget));
        Assert.Equal(code, (await tools.GetReviewInstructions("general")).Error!.Code);
    }

    [Fact]
    public async Task MissingDocumentsAndCancellationAreExplicit()
    {
        using var fixture = new ConfigurationFixture();
        var source = new MemorySource { Error = new InstructionReadException("INSTRUCTIONS_NOT_FOUND", "Required instruction missing.") };
        var tools = new ReviewInstructionTools(new(source, new(), fixture.Create().Budget));
        Assert.Equal("INSTRUCTIONS_NOT_FOUND", (await tools.GetReviewInstructions("vbnet")).Error!.Code);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Equal("CANCELLED", (await tools.GetReviewInstructions("general", cancelled.Token)).Error!.Code);
    }
}
