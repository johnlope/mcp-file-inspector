using System;

namespace McpTestConsole.Commands;

public interface IProcess
{
    Task ExecuteAsync(string[] args, CancellationToken cancellationToken);
}
