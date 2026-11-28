using System.Text.Json;
using McpFileInspector.Configurations;
using McpFileInspector.Services;
using McpFileInspector.Tests.Fixtures;

namespace McpFileInspector.Tests;

public class ReviewSessionTests
{
    [Fact]
    public void StartupRequiresHostContext()
    {
        Assert.Throws<ArgumentException>(() => ReviewSession.Load(null));
        Assert.Throws<ArgumentException>(() => new ReviewSession(new(Guid.Empty, [])));
    }

    [Fact]
    public void RejectsRelativeRootsInvalidShaAndDuplicateNames()
    {
        using var fixture = new ConfigurationFixture();
        var repository = fixture.Session.Repositories.Values.Single();
        Assert.Throws<ArgumentException>(() => new ReviewSession(new(Guid.NewGuid(), [repository with { LocalPath = "relative" }])));
        Assert.Throws<ArgumentException>(() => new ReviewSession(new(Guid.NewGuid(), [repository with { TargetCommit = "HEAD" }])));
        Assert.Throws<ArgumentException>(() => new ReviewSession(new(Guid.NewGuid(), [repository, repository with { RepositoryId = Guid.NewGuid() }])));
    }

    [Fact]
    public void CopiesAndFreezesHostDefinition()
    {
        using var fixture = new ConfigurationFixture();
        var repositories = fixture.Session.Repositories.Values.ToList();
        var session = new ReviewSession(new(Guid.NewGuid(), repositories));
        repositories.Clear();
        Assert.Single(session.Repositories);
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, ReviewRepository>)session.Repositories).Clear());
    }

    [Fact]
    public void AgentContextDoesNotExposeLocalPathsOrMutationTools()
    {
        using var fixture = new ConfigurationFixture();
        var tools = new ReviewSessionTools(fixture.Session, fixture.Create().Budget);
        var payload = JsonSerializer.Serialize(tools.GetReviewContext());
        Assert.Contains(fixture.Session.ReviewRequestId.ToString(), payload);
        Assert.DoesNotContain("LocalPath", payload);
        Assert.DoesNotContain(fixture.Root, payload);
        Assert.Contains("GitCommit", tools.GetReviewContext().Results!.ReadMode);
    }

    [Fact]
    public async Task TimeLimitStartsOnFirstReadAndDoesNotResetOnNextCall()
    {
        using var fixture = new ConfigurationFixture();
        var clock = new TestClock();
        var files = fixture.Create(clock).Files;
        var path = fixture.Write("a.cs", "content");
        clock.Advance(120);
        await files.ReadFileAsync(path);
        clock.Advance(61);
        var denied = await Assert.ThrowsAsync<QueryLimitException>(() => files.ReadFileAsync(path));
        Assert.Equal("TIME_LIMIT", denied.Code);
    }

    [Fact]
    public async Task ToolsReturnStructuredDenialsAndCancellation()
    {
        using var fixture = new ConfigurationFixture();
        fixture.Write("a.cs", "content");
        fixture.Write("appsettings.json", "not readable");
        var tools = new RepositoryTools(fixture.Paths(), fixture.Create().Files);
        var denied = await tools.ReadFile("TestRepo", "appsettings.json");
        Assert.False(denied.Success);
        Assert.Equal("ACCESS_DENIED", denied.Error!.Code);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var result = await tools.ReadFile("TestRepo", "a.cs", cancellationToken: cancelled.Token);
        Assert.False(result.Success);
        Assert.Equal("CANCELLED", result.Error!.Code);
    }

    private sealed class TestClock : TimeProvider
    {
        private long timestamp;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => timestamp;
        public void Advance(int seconds) => timestamp += seconds;
    }
}
