using System;
using System.Diagnostics;

namespace McpFileInspector.ContextGenerator.Services;

public class GitProcessRunner
{
    private readonly string workingDirectory;

    public GitProcessRunner(string workingDirectory)
    {
        this.workingDirectory = workingDirectory;
    }

    /// <summary>Stream a read-only command without buffering the entire object or echoing Git stderr.</summary>
    public GitReadProcess OpenRead(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        // A parent Git process must not redirect a review session to its own repository/index.
        foreach (var name in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_COMMON_DIR", "GIT_INDEX_FILE", "GIT_OBJECT_DIRECTORY", "GIT_ALTERNATE_OBJECT_DIRECTORIES" })
            start.Environment.Remove(name);

        return new GitReadProcess(start);
    }

    public async Task<string> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
    {
        Action<ProcessStartInfo> configureArguments = startInfo =>
        {
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }
        };

        return await ExecuteAsync(configureArguments, string.Join(' ', arguments), cancellationToken);
    }

    public async Task<string> ExecuteAsync(Action<ProcessStartInfo> configureArguments, string displayArguments, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new System.Text.UTF8Encoding(false),
            StandardErrorEncoding = new System.Text.UTF8Encoding(false),
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        configureArguments(startInfo);

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = await process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {displayArguments} failed: {error}");
        }

        return output;
    }

    public async Task<string> ExecuteAsync(string arguments, CancellationToken cancellationToken = default)
    {
        Action<ProcessStartInfo> configureArguments = startInfo =>
        {
            startInfo.Arguments = arguments;
        };

        return await ExecuteAsync(configureArguments, string.Join(' ', arguments), cancellationToken);
    }
}
