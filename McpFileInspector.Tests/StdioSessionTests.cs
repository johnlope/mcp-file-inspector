using System.Text.Json;
using McpFileInspector.Model;
using McpFileInspector.Services;
using McpFileInspector.Tests.Fixtures;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace McpFileInspector.Tests;

public class StdioSessionTests
{
    [Fact]
    public async Task GitEvidenceAndInstructionCatalogAreAvailableThroughRealStdio()
    {
        using var repository = new GitReviewFixture();
        using var hostFiles = new ConfigurationFixture();
        var sessionPath = hostFiles.Write("session.json", JsonSerializer.Serialize(new
        { repository.Session.ReviewRequestId, Repositories = repository.Session.Repositories.Values }));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = "dotnet", Arguments = [typeof(FileService).Assembly.Location, "--session-file", sessionPath],
            WorkingDirectory = hostFiles.Root
        });
        await using var client = await McpClient.CreateAsync(transport, cancellationToken: timeout.Token);
        var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);
        Assert.Contains(tools, t => t.Name == "get_file_diff");
        Assert.DoesNotContain("cancellationToken", tools.Single(t => t.Name == "read_file_at_commit").JsonSchema.ToString());
        var result = await client.CallToolAsync("read_file_at_commit", new Dictionary<string, object?>
        { ["repositoryName"] = "TestRepo", ["relativeFilePath"] = "src/sample.cs", ["startLine"] = 2, ["endLine"] = 2 }, cancellationToken: timeout.Token);
        var json = string.Join("", result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        var response = JsonSerializer.Deserialize<McpToolResponse<GitFileContent>>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.True(response.Success);
        Assert.Equal(repository.TargetCommit, response.Results!.Commit);
        Assert.Equal("    int Count = 2;\n", response.Results.Content);

        var catalog = await client.CallToolAsync("list_review_instructions", new Dictionary<string, object?>(), cancellationToken: timeout.Token);
        var catalogJson = string.Join("", catalog.Content.OfType<TextContentBlock>().Select(b => b.Text));
        Assert.Contains("csharp", catalogJson);
        Assert.DoesNotContain("ConnectionString", catalogJson);
        var denied = await client.CallToolAsync("get_review_instructions", new Dictionary<string, object?>
        { ["language"] = "https://other/blob.md" }, cancellationToken: timeout.Token);
        Assert.Contains("INVALID_ARGUMENT", string.Join("", denied.Content.OfType<TextContentBlock>().Select(b => b.Text)));
    }

    [Fact]
    public async Task ServerReceivesScopeFromHostAndServesToolsWithoutHttpOrModel()
    {
        using var repository = new ConfigurationFixture();
        using var hostFiles = new ConfigurationFixture();
        repository.Write("test.cs", "    literal code\n");
        var sessionPath = hostFiles.Write("session.json", JsonSerializer.Serialize(new
        {
            repository.Session.ReviewRequestId,
            Repositories = repository.Session.Repositories.Values
        }));

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var server = typeof(FileService).Assembly.Location;
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = "dotnet",
            Arguments = [server, "--session-file", sessionPath],
            WorkingDirectory = hostFiles.Root
        });

        await using var client = await McpClient.CreateAsync(transport, cancellationToken: timeout.Token);
        var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);
        Assert.Contains(tools, tool => tool.Name == "read_file");
        Assert.DoesNotContain("cancellationToken", tools.Single(tool => tool.Name == "read_file").JsonSchema.ToString());
        Assert.DoesNotContain(tools, tool => tool.Name.Contains("initialize") || tool.Name.Contains("set_root"));

        var scope = await client.CallToolAsync("get_review_context", new Dictionary<string, object?>(), cancellationToken: timeout.Token);
        var scopeText = string.Join("", scope.Content.OfType<TextContentBlock>().Select(block => block.Text));
        Assert.Contains(repository.Session.ReviewRequestId.ToString(), scopeText);
        Assert.DoesNotContain("localPath", scopeText, StringComparison.OrdinalIgnoreCase);

        var result = await client.CallToolAsync("read_file", new Dictionary<string, object?>
        {
            ["repositoryName"] = "TestRepo", ["relativeFilePath"] = "test.cs", ["startLine"] = 1, ["endLine"] = 1
        }, cancellationToken: timeout.Token);
        var text = string.Join("", result.Content.OfType<TextContentBlock>().Select(block => block.Text));
        var response = JsonSerializer.Deserialize<McpToolResponse<SearchResult>>(text, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.True(response!.Success);
        Assert.Equal("    literal code\n", response.Results!.Content);
        Assert.Equal(new LineRange(1, 1), response.Results.Lines);
        Assert.False(response.Results.Truncated);
    }
}
