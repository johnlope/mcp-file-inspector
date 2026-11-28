using System;

namespace McpTestConsole.Commands;

public class ProcessDispatcher(
    McpToolsProcess mcpTools,
    ReviewManifestProcess reviewManifest,
    AgentProcess agent)
{
    public async Task ExecuteAsync(string[] args)
    {
        Console.WriteLine("Seleccione un proceso:");
        Console.WriteLine("1. MCP tools test");
        Console.WriteLine("2. Generate Review Manifest");
        Console.WriteLine("3. Test Agent Process with MCP tool");
        Console.WriteLine("4. Review Backend Process");

        var option = Console.ReadLine();

        switch (option)
        {
            case "1":
                await mcpTools.ExecuteAsync(args, CancellationToken.None);
                break;

            case "2":
                await reviewManifest.ExecuteAsync(args, CancellationToken.None);
                break;
            case "3":
                await agent.ExecuteAsync(args, CancellationToken.None);
                break;
            case "4":
                await new ReviewBackendProcess().ExecuteAsync(args, CancellationToken.None);
                break;

            default:
                Console.WriteLine("Opción no válida.");
                break;
        }
    }
}
