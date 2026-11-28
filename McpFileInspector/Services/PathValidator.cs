using McpFileInspector.Configurations;

namespace McpFileInspector.Services;

public class PathValidator : IPathValidator
{
    private readonly IReadOnlyDictionary<string, string> allowedRoots;
    private readonly FileReadPolicy policy;
    private static StringComparison Comparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public PathValidator(ReviewSession session, FileReadPolicy policy)
    {
        this.policy = policy;
        allowedRoots = session.Repositories.ToDictionary(pair => pair.Key,
            pair => ResolvePhysicalPath(pair.Value.LocalPath), StringComparer.OrdinalIgnoreCase);
    }

    public string GetRepositoryRoot(string repositoryName)
    {
        if (string.IsNullOrEmpty(repositoryName))
            throw new ArgumentException("Repository name cannot be null or empty.", nameof(repositoryName));

        if (!allowedRoots.TryGetValue(repositoryName, out var root))
            throw new UnauthorizedAccessException($"Repository not allowed: {repositoryName}");

        return root;
    }

    public string ValidateAndResolvePath(string repositoryName, string relativePath)
    {
        var repositoryRoot = GetRepositoryRoot(repositoryName);

        if (Path.IsPathRooted(relativePath) || relativePath.Contains(':'))
            throw new UnauthorizedAccessException("Only relative repository paths are accepted.");

        var fullPath = Path.GetFullPath(Path.Combine(repositoryRoot, relativePath));

        return Validate(repositoryRoot, fullPath);
    }

    public string ValidateAbsolutePath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var root = FindRoot(fullPath);

        return Validate(root, fullPath);
    }

    public string GetRelativePath(string fullPath) => Path.GetRelativePath(FindRoot(fullPath), fullPath).Replace('\\', '/');

    private string FindRoot(string path) => allowedRoots.Values.OrderByDescending(root => root.Length)
        .FirstOrDefault(root => Contains(root, path))
        ?? throw new UnauthorizedAccessException("Path is outside the repository boundaries.");

    private string Validate(string root, string fullPath)
    {
        if (!Contains(root, fullPath)) throw new UnauthorizedAccessException("Path is outside the repository boundaries.");

        if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
            throw new FileNotFoundException($"Path not found: {fullPath}");

        var isDirectory = Directory.Exists(fullPath);
        var relative = Path.GetRelativePath(root, fullPath);
        if (relative != "." && !policy.Allows(relative, isDirectory))
            throw new UnauthorizedAccessException("The file or directory is excluded by the server read policy.");

        var physical = ResolvePhysicalPath(fullPath);

        if (!Contains(root, physical) || (physical != root && !policy.Allows(Path.GetRelativePath(root, physical), isDirectory)))
            throw new UnauthorizedAccessException("The resolved path is outside the allowed repository or read policy.");

        return physical;
    }

    private static bool Contains(string root, string path) => path.Equals(root, Comparison) ||
        path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar, Comparison);

    private static string ResolvePhysicalPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var root = Path.GetPathRoot(fullPath)!;
        var resolved = root;

        foreach (var segment in fullPath[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            resolved = Path.Combine(resolved, segment);
            FileSystemInfo info = Directory.Exists(resolved) ? new DirectoryInfo(resolved) : new FileInfo(resolved);

            if (!info.Exists) throw new FileNotFoundException("The repository path does not exist.");

            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                resolved = info.ResolveLinkTarget(returnFinalTarget: true)?.FullName
                    ?? throw new UnauthorizedAccessException("The path contains an unresolved link.");
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(resolved));
    }
}
