using McpFileInspector.Configurations;
using McpFileInspector.Services;

namespace McpFileInspector.Tests.Fixtures;

public sealed class ConfigurationFixture : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "McpInspectorTests-" + Guid.NewGuid().ToString("N"));
    public CodeContextOptions CodeContextOptions { get; } = new();
    public McpConfiguration McpConfiguration { get; } = new()
    {
        AllowedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".cs", ".vb", ".sql", ".js", ".json" },
        ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", ".git" },
        ExcludedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".min.js" },
        ExcludedFiles = new(StringComparer.OrdinalIgnoreCase) { "appsettings.json", "*.generated.cs" }
    };
    public ReviewSession Session { get; }

    public ConfigurationFixture()
    {
        Directory.CreateDirectory(Root);
        Session = new(new ReviewSessionDefinition(Guid.NewGuid(),
            [new(Guid.NewGuid(), "TestRepo", Root, new string('a', 40), new string('b', 40))]));
    }

    public string Write(string relativePath, string content)
    {
        var path = Path.GetFullPath(Path.Combine(Root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    public PathValidator Paths() => new(Session, new FileReadPolicy(McpConfiguration));

    public (FileService Files, QueryBudget Budget) Create(TimeProvider? clock = null)
    {
        var budget = new QueryBudget(CodeContextOptions, clock ?? TimeProvider.System, Session);
        return (new(CodeContextOptions, budget, Paths()), budget);
    }

    public void Dispose()
    {
        var fullPath = Path.GetFullPath(Root);
        if (!fullPath.StartsWith(Path.Combine(Path.GetTempPath(), "McpInspectorTests-"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Unexpected fixture cleanup target.");

        Directory.Delete(fullPath, recursive: true);
    }
}
