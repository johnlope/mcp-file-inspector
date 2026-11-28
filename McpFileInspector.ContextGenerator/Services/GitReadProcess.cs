using System.Diagnostics;

namespace McpFileInspector.ContextGenerator.Services;

public sealed class GitReadException : Exception
{
    public GitReadException() : base("The Git command could not read the requested repository object.") { }
}

public sealed class GitReadProcess : IAsyncDisposable
{
    private readonly Process process;
    private readonly Task stderr;
    public Stream Output => process.StandardOutput.BaseStream;

    internal GitReadProcess(ProcessStartInfo start)
    {
        process = new Process { StartInfo = start };

        try
        {
            process.Start();
            // Git must never inherit or consume the MCP transport's stdin pipe.
            process.StandardInput.Close();
            stderr = DrainErrorsAsync();
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }

    private async Task DrainErrorsAsync()
    {
        var buffer = new char[1024];
        while (await process.StandardError.ReadAsync(buffer.AsMemory()) != 0) { }
    }

    public async Task CompleteAsync(CancellationToken cancellationToken)
    {
        await Output.CopyToAsync(Stream.Null, cancellationToken);

        await process.WaitForExitAsync(cancellationToken);

        await stderr.WaitAsync(cancellationToken);

        if (process.ExitCode != 0) throw new GitReadException();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (process.HasExited) { }

            await process.WaitForExitAsync();
            await stderr;
        }
        finally { process.Dispose(); }
    }
}
