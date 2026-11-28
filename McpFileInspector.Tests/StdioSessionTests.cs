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
