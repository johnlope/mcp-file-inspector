using System.Security.Cryptography;
using System.Text;
using McpFileInspector.Configurations;
using McpFileInspector.Model;
using McpFileInspector.Services;
using McpFileInspector.Tests.Fixtures;

namespace McpFileInspector.Tests;

public class GitReviewTests
{
    [Fact]
    public async Task ReadsPinnedCommitsRegardlessOfHeadAndDirtyFilesWithLiteralEvidence()
    {
        using var fixture = new GitReviewFixture();
        var (git, budget) = fixture.Create();
        var before = fixture.Git("status", "--porcelain");
        var target = await git.ReadAsync("TestRepo", "src/sample.cs");
        var original = await git.ReadAsync("TestRepo", "src/sample.cs", "base");
        var fragment = await git.ReadAsync("TestRepo", "src/sample.cs", startLine: 2, endLine: 3);

        Assert.Equal(GitReviewFixture.Updated, target.Content);
        Assert.Equal(GitReviewFixture.Original, original.Content);
        Assert.Equal("    int Count = 2;\n\n", fragment.Content);
        Assert.Equal(new LineRange(2, 3), fragment.Lines);
        Assert.Equal(fixture.TargetCommit, fragment.Commit);
        Assert.Equal(fixture.Git("rev-parse", fixture.TargetCommit + ":src/sample.cs").Trim(), fragment.BlobId);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fragment.Content))).ToLowerInvariant(), fragment.ContentHash);
        Assert.Equal("GitCommit", fragment.Source);
        Assert.Contains(fixture.TargetCommit, budget.Summary().Queries.Last().FilePath);
        Assert.Equal(before, fixture.Git("status", "--porcelain"));
        Assert.Equal(fixture.BaseCommit, fixture.Git("rev-parse", "HEAD").Trim());
    }

    [Fact]
    public async Task ListsChangesAndReadsDeletedHistoricalFilesWithoutWorktreeDependency()
    {
        using var fixture = new GitReviewFixture();
        var git = fixture.Create().Git;
        var changes = await git.ChangesAsync("TestRepo");
        Assert.Contains(changes.Files, f => f.Path == "deleted.sql" && f.Status == "D");
        Assert.Contains(changes.Files, f => f.Path == "added.vb" && f.Status == "A");
        Assert.Contains(changes.Files, f => f.Path == "src/sample.cs" && f.Status == "M");
        Assert.Equal("SELECT 1;\n", (await git.ReadAsync("TestRepo", "deleted.sql", "base")).Content);
        Assert.Contains("-SELECT 1;", (await git.DiffAsync("TestRepo", "deleted.sql")).Content);
        Assert.Contains("+    int Count = 2;", (await git.DiffAsync("TestRepo", "src/sample.cs")).Content);
        Assert.False(changes.Truncated);
    }

    [Fact]
    public async Task FiltersHistoricalTreesAndDirectReadsUsingSamePolicy()
    {
        using var fixture = new GitReviewFixture();
        var git = fixture.Create().Git;
        var files = await git.ListAsync("TestRepo");
        Assert.DoesNotContain(files.Files, f => f.Path.Contains("appsettings") || f.Path.StartsWith("bin/"));
        Assert.Single((await git.ListAsync("TestRepo", searchPattern: "*.vb")).Files);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => git.ReadAsync("TestRepo", "appsettings.json"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => git.DiffAsync("TestRepo", "bin/hidden.cs"));
        await Assert.ThrowsAsync<ArgumentException>(() => git.ReadAsync("TestRepo", "src/sample.cs", "HEAD"));
    }

    [Theory]
    [InlineData("../sample.cs")]
    [InlineData("C:/secret.cs")]
    [InlineData("/src/sample.cs")]
    [InlineData("src/sample.cs:secret")]
    public async Task RejectsPathsOutsideScope(string path)
    {
        using var fixture = new GitReviewFixture();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => fixture.Create().Git.ReadAsync("TestRepo", path));
    }

    [Fact]
    public async Task ReturnsExplicitFileCountAndByteLimitsAndSupportsLateLineRanges()
    {
        using var fixture = new GitReviewFixture();
        fixture.Files.CodeContextOptions.MaxFilesToList = 1;
        var list = await fixture.Create().Git.ListAsync("TestRepo");
        Assert.True(list.Truncated);
        Assert.Equal("FILE_COUNT_LIMIT", list.LimitReason);
        Assert.Single(list.Files);

        fixture.Files.CodeContextOptions.MaxFileSize = 20;
        var git = fixture.Create().Git;
        var partial = await git.ReadAsync("TestRepo", "large.cs");
        Assert.Equal(20, Encoding.UTF8.GetByteCount(partial.Content));
        Assert.True(partial.Truncated);
        Assert.Equal("FILE_SIZE_LIMIT", partial.LimitReason);
        var late = await git.ReadAsync("TestRepo", "large.cs", startLine: 2, endLine: 2);
        Assert.Equal("    late line\n", late.Content);
        Assert.False(late.Truncated);

        fixture.Files.CodeContextOptions.MaxBytes = 3;
        partial = await fixture.Create().Git.ReadAsync("TestRepo", "src/sample.cs");
        Assert.True(partial.Truncated);
        Assert.Equal("BYTE_LIMIT", partial.LimitReason);
    }

    [Fact]
    public async Task MissingCommitsAndFilesAndCancellationReturnStructuredErrors()
    {
        using var fixture = new GitReviewFixture();
        var badSession = new ReviewSession(new(Guid.NewGuid(), [fixture.Session.Repositories.Values.Single() with { TargetCommit = new string('f', 40) }]));
        var broken = new GitReviewTools(fixture.Create(badSession).Git);
        var error = await broken.ReadFileAtCommit("TestRepo", "src/sample.cs");
        Assert.Equal("GIT_READ_ERROR", error.Error!.Code);
        Assert.DoesNotContain(fixture.Files.Root, error.Error.Message);

        var tools = new GitReviewTools(fixture.Create().Git);
        Assert.Equal("FILE_NOT_FOUND", (await tools.ReadFileAtCommit("TestRepo", "absent.cs")).Error!.Code);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Equal("CANCELLED", (await tools.ListFilesAtCommit("TestRepo", cancellationToken: cancelled.Token)).Error!.Code);
    }

    [Fact]
    public async Task RejectsSubdirectoryAsRepositoryRoot()
    {
        using var fixture = new GitReviewFixture();
        var session = new ReviewSession(new(Guid.NewGuid(), [fixture.Session.Repositories.Values.Single() with
        { LocalPath = Path.Combine(fixture.Files.Root, "src") }]));
        Assert.Equal("ACCESS_DENIED", (await new GitReviewTools(fixture.Create(session).Git).ListFilesAtCommit("TestRepo")).Error!.Code);
    }

    [Fact]
    public async Task SearchesPinnedRelatedCodeAndDeclaresPartialCoverage()
    {
        using var fixture = new GitReviewFixture();
        var git = fixture.Create().Git;
        var found = await git.SearchAsync("TestRepo", "Count", "sample.cs");
        var match = Assert.Single(found.Matches);
        Assert.Equal(fixture.TargetCommit, found.Commit);
        Assert.Equal("    int Count = 2;", match.Content);
        Assert.Equal(2, match.Line);
        Assert.Equal("GitCommit", match.Source);
        Assert.False(found.Truncated);
        found = await git.SearchAsync("TestRepo", "Count\\s*=\\s*1", "sample.cs", "base", SearchMode.Regex);
        Assert.Single(found.Matches);
        fixture.Files.CodeContextOptions.MaxFileSize = 10;
        found = await fixture.Create().Git.SearchAsync("TestRepo", "Count", "sample.cs");
        Assert.True(found.Truncated);
        Assert.Equal("FILE_SIZE_LIMIT", found.LimitReason);
    }

    [Fact]
    public async Task GitSymbolicLinksSubmodulesAndBinaryContentCannotBecomeCodeEvidence()
    {
        using var fixture = new GitReviewFixture();
        fixture.Files.Write("link-target.txt", "../outside.cs");
        var linkBlob = fixture.Git("hash-object", "-w", "link-target.txt").Trim();
        fixture.Git("update-index", "--add", "--cacheinfo", "120000", linkBlob, "link.cs");
        fixture.Git("update-index", "--add", "--cacheinfo", "160000", fixture.BaseCommit, "module.cs");
        fixture.Files.Write("binary.cs", "before\0after");
        fixture.Git("add", "binary.cs");
        fixture.Git("commit", "-qm", "unsupported objects");
        var session = new ReviewSession(new(Guid.NewGuid(), [fixture.Session.Repositories.Values.Single() with
        { TargetCommit = fixture.Git("rev-parse", "HEAD").Trim() }]));
        var git = fixture.Create(session).Git;
        var tools = new GitReviewTools(git);
        var list = await git.ListAsync("TestRepo");
        Assert.DoesNotContain(list.Files, f => f.Path is "link.cs" or "module.cs");
        var changes = await git.ChangesAsync("TestRepo");
        Assert.DoesNotContain(changes.Files, f => f.Path is "link.cs" or "module.cs");
        Assert.Equal("UNSUPPORTED_CONTENT", (await tools.ReadFileAtCommit("TestRepo", "link.cs")).Error!.Code);
        Assert.Equal("UNSUPPORTED_CONTENT", (await tools.ReadFileAtCommit("TestRepo", "module.cs")).Error!.Code);
        Assert.Equal("UNSUPPORTED_CONTENT", (await tools.ReadFileAtCommit("TestRepo", "binary.cs")).Error!.Code);
        Assert.Equal("UNSUPPORTED_CONTENT", (await tools.GetFileDiff("TestRepo", "link.cs")).Error!.Code);
    }
}
