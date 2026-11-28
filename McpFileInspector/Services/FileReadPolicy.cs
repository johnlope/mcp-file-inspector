using System.IO.Enumeration;
using McpFileInspector.Configurations;

namespace McpFileInspector.Services;

public sealed class FileReadPolicy(McpConfiguration options)
{
    private readonly HashSet<string> extensions = new(options.AllowedExtensions, StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> directories = new(options.ExcludedDirectories, StringComparer.OrdinalIgnoreCase);
    private readonly string[] excludedSuffixes = options.ExcludedExtensions.ToArray();
    private readonly string[] excludedFiles = options.ExcludedFiles.ToArray();

    public bool Allows(string relativePath, bool isDirectory)
    {
        var segments = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (segments.Length == 0) return isDirectory;

        if (segments.Any(segment => segment == "..")) return false;

        var directorySegments = isDirectory ? segments : segments[..^1];
        if (directorySegments.Any(directories.Contains)) return false;
        if (isDirectory) return true;

        var file = segments.LastOrDefault() ?? "";

        return extensions.Contains(Path.GetExtension(file)) &&
            !excludedSuffixes.Any(suffix => file.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) &&
            !excludedFiles.Any(pattern => FileSystemName.MatchesSimpleExpression(pattern, file, ignoreCase: true));
    }
}
