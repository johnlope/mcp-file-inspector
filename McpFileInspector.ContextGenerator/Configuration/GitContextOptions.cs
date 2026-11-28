using System;

namespace McpFileInspector.ContextGenerator.Configuration;

public class GitContextOptions
{
    public const string SectionName = "GitContext";
    public int ContextLines { get; init; }

    public string? WorkingDirectory { get; init; }
}
