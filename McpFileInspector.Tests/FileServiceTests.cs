using System.Text;
using McpFileInspector.Model;
using McpFileInspector.Services;
using McpFileInspector.Tests.Fixtures;

namespace McpFileInspector.Tests;

public class FileServiceTests
{
    [Fact]
    public void ListsOnlyAllowedRelativePaths()
    {
        using var fixture = new ConfigurationFixture();
        fixture.Write("src/Keep.cs", "class Keep {}");
        fixture.Write("bin/Skip.cs", "class Skip {}");
        fixture.Write("appsettings.json", "{}");
        var result = fixture.Create().Files.GetFilteredFiles(fixture.Root);
        Assert.Equal(["src/Keep.cs"], result.Files);
        Assert.False(result.Truncated);
    }

    [Fact]
    public void FileCountLimitIsExplicit()
    {
        using var fixture = new ConfigurationFixture();
        fixture.CodeContextOptions.MaxFilesToList = 1;
        fixture.Write("a.cs", "a");
        fixture.Write("b.cs", "b");
        var result = fixture.Create().Files.GetFilteredFiles(fixture.Root);
        Assert.Single(result.Files);
        Assert.True(result.Truncated);
        Assert.Equal("FILE_COUNT_LIMIT", result.LimitReason);
    }

    [Fact]
    public async Task ReadsLiteralContentWithIndentationAndLineRange()
    {
        using var fixture = new ConfigurationFixture();
        var path = fixture.Write("test.cs", "first\n    literal code\nthird\n");
        var result = await fixture.Create().Files.ReadFileAsync(path, 2, 2);
        Assert.Equal("    literal code\n", result.Content);
        Assert.Equal(new LineRange(2, 2), result.Lines);
        Assert.Equal("WorkingTree", result.Source);
        Assert.Equal(64, result.ContentHash!.Length);
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task ReadsLaterRangeWithoutReturningEntireLargeFile()
    {
        using var fixture = new ConfigurationFixture();
        fixture.CodeContextOptions.MaxFileSize = 100;
        var path = fixture.Write("large.cs", string.Join('\n', Enumerable.Range(1, 10000).Select(i => $"    line {i}")));
        var result = await fixture.Create().Files.ReadFileAsync(path, 9999, 10000);
        Assert.Equal("    line 9999\n    line 10000", result.Content);
        Assert.Equal(new LineRange(9999, 10000), result.Lines);
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task ByteLimitCountsUtf8AndDoesNotSplitCharacters()
    {
        using var fixture = new ConfigurationFixture();
        fixture.CodeContextOptions.MaxBytes = 5;
        var path = fixture.Write("text.cs", "á😀z");
        var (files, budget) = fixture.Create();
        var result = await files.ReadFileAsync(path);
        Assert.Equal("á", result.Content);
        Assert.True(result.Truncated);
        Assert.Equal("BYTE_LIMIT", result.LimitReason);
        Assert.Equal(Encoding.UTF8.GetByteCount(result.Content!), budget.Summary().TotalBytesRead);
    }

    [Fact]
    public async Task PerFileLimitDoesNotPolluteCodeWithStatusMessages()
    {
        using var fixture = new ConfigurationFixture();
        fixture.CodeContextOptions.MaxFileSize = 4;
        var path = fixture.Write("text.cs", "abcdef");
        var result = await fixture.Create().Files.ReadFileAsync(path);
        Assert.Equal("abcd", result.Content);
        Assert.True(result.Truncated);
        Assert.Equal("FILE_SIZE_LIMIT", result.LimitReason);
        Assert.DoesNotContain("truncated", result.Content!);
    }

    [Fact]
    public async Task CallLimitsAreIsolatedBySession()
    {
        using var first = new ConfigurationFixture();
        using var second = new ConfigurationFixture();
        first.CodeContextOptions.MaxCalls = 1;
        var path = first.Write("a.cs", "a");
        var files = first.Create().Files;
        await files.ReadFileAsync(path);
        var denied = await Assert.ThrowsAsync<QueryLimitException>(() => files.ReadFileAsync(path));
        Assert.Equal("CALL_LIMIT", denied.Code);
        Assert.Equal("b", (await second.Create().Files.ReadFileAsync(second.Write("b.cs", "b"))).Content);
    }

    [Fact]
    public async Task ConcurrentReadsDoNotExceedByteBudget()
    {
        using var fixture = new ConfigurationFixture();
        fixture.CodeContextOptions.MaxBytes = 10;
        var path = fixture.Write("a.cs", "12345678");
        var (files, budget) = fixture.Create();
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => files.ReadFileAsync(path)));
        Assert.Equal(10, results.Sum(r => Encoding.UTF8.GetByteCount(r.Content!)));
        Assert.Equal(10, budget.Summary().TotalBytesRead);
    }

    [Fact]
    public async Task CancellationIsNotAnEmptySuccessfulRead()
    {
        using var fixture = new ConfigurationFixture();
        var path = fixture.Write("a.cs", "code");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Create().Files.ReadFileAsync(path, cancellation.Token));
    }

    [Fact]
    public async Task SearchReturnsMatchingLinesAndDoesNotReadExcludedFiles()
    {
        using var fixture = new ConfigurationFixture();
        fixture.Write("a.cs", "first\n    needle\n");
        fixture.Write("bin/a.cs", "needle");
        var result = await fixture.Create().Files.SearchContentAsync(fixture.Root, "*.cs", "needle");
        var match = Assert.Single(result.Matches);
        Assert.Equal("    needle", match.Content);
        Assert.Equal(2, match.Line);
        Assert.False(result.Truncated);
    }

    [Theory]
    [InlineData("a.cs", "public class Order { public void Save() {} }", "Order")]
    [InlineData("a.sql", "CREATE PROCEDURE [dbo].[SaveInvoice] AS SELECT 1", "dbo.SaveInvoice")]
    [InlineData("a.vb", "Public Function Calculate() As Integer", "Calculate")]
    public async Task ExtractsOutlineWithoutChangingLineNumbers(string name, string code, string symbol)
    {
        using var fixture = new ConfigurationFixture();
        var result = await fixture.Create().Files.GetFileOutlineAsync(fixture.Write(name, code));
        Assert.Contains(result.Symbols, item => item.Name == symbol && item.Line == 1);
    }

    [Fact]
    public async Task RejectsInvalidAndUnavailableRanges()
    {
        using var fixture = new ConfigurationFixture();
        var path = fixture.Write("a.cs", "one\n");
        var files = fixture.Create().Files;
        await Assert.ThrowsAsync<ArgumentException>(() => files.ReadFileAsync(path, 0, 1));
        await Assert.ThrowsAsync<ArgumentException>(() => files.ReadFileAsync(path, 2, 1));
        await Assert.ThrowsAsync<ArgumentException>(() => files.ReadFileAsync(path, 9, 10));
    }
}
