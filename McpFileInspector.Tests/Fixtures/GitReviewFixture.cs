using System.Diagnostics;
using McpFileInspector.Configurations;
using McpFileInspector.Services;

namespace McpFileInspector.Tests.Fixtures;

public sealed class GitReviewFixture : IDisposable
{
    public ConfigurationFixture Files { get; } = new();
    public string BaseCommit { get; }
    public string TargetCommit { get; }
    public ReviewSession Session { get; }
    public const string Original = "// base\n    int Count = 1;\n";
    public const string Updated = "// target\n    int Count = 2;\n\n    // español\n";

    public GitReviewFixture()
    {
        Git("init", "-q");
        Git("config", "user.name", "MCP fixture");
        Git("config", "user.email", "mcp@example.invalid");
        Git("config", "core.autocrlf", "false");
        Files.Write("src/sample.cs", Original);
        Files.Write("deleted.sql", "SELECT 1;\n");
        Files.Write("appsettings.json", "{\"private\":true}");
        Files.Write("bin/hidden.cs", "hidden");
        Git("add", ".");
        Git("commit", "-qm", "base");
        BaseCommit = Git("rev-parse", "HEAD").Trim();

        Files.Write("src/sample.cs", Updated);
        File.Delete(Path.Combine(Files.Root, "deleted.sql"));
        Files.Write("added.vb", "Public Class Added\nEnd Class\n");
        Files.Write("large.cs", new string('x', 200000) + "\n    late line\n");
        Git("add", "-A");
        Git("commit", "-qm", "target");
        TargetCommit = Git("rev-parse", "HEAD").Trim();

        // Dirty files and a different HEAD must never change review evidence.
        Git("checkout", "--detach", "-q", BaseCommit);
        Files.Write("src/sample.cs", "dirty worktree");
        Session = new(new(Guid.NewGuid(), [new(Guid.NewGuid(), "TestRepo", Files.Root, BaseCommit, TargetCommit)]));
    }

    public (GitReviewService Git, QueryBudget Budget) Create(ReviewSession? session = null)
    {
        session ??= Session;
        var policy = new FileReadPolicy(Files.McpConfiguration);
        var budget = new QueryBudget(Files.CodeContextOptions, TimeProvider.System, session);
        return (new(session, new PathValidator(session, policy), policy, Files.CodeContextOptions, budget), budget);
    }

    public string Git(params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = Files.Root, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(15000)) { process.Kill(true); throw new TimeoutException("Git fixture timeout."); }
        if (process.ExitCode != 0) throw new InvalidOperationException(error.GetAwaiter().GetResult());
        return output.GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        // Git marks loose objects read-only on Windows. This is only our generated temporary fixture.
        var root = Path.GetFullPath(Files.Root);
        if (!root.StartsWith(Path.Combine(Path.GetTempPath(), "McpInspectorTests-"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Unexpected fixture cleanup target.");

        foreach (var file in Directory.EnumerateFiles(root, "*", new EnumerationOptions
        { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);

        Files.Dispose();
    }
}
