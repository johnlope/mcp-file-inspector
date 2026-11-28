using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace McpTestConsole.Commands;

public class McpToolsProcess : IProcess
{
    public async Task ExecuteAsync(string[] args,CancellationToken cancellationToken)
    {
        Console.WriteLine("=== Iniciando cliente de prueba MCP (stdio) ===");

        // Ruta al ensamblado del servidor MCP resuelta dinámicamente
        var serverDllPath = typeof(McpFileInspector.Services.FileService).Assembly.Location;

        // Configurar el transporte Stdio
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = "dotnet",
            Arguments = [serverDllPath],
            InheritEnvironmentVariables = true
        });

        // Inicializar el cliente usando McpClient.CreateAsync
        await using var mcpClient = await McpClient.CreateAsync(transport);

        Console.WriteLine("\n[1] Conexión establecida exitosamente con el servidor MCP.");

        // 1. Descubrir las herramientas expuestas por tu MCP
        var tools = await mcpClient.ListToolsAsync();
        Console.WriteLine($"\n[2] Herramientas detectadas en el servidor ({tools.Count}):");
        foreach (var tool in tools)
        {
            Console.WriteLine($"   - {tool.Name}: {tool.Description}");
        }

        // 2. Probar la herramienta 'ListFiles'
        Console.WriteLine("\n[3] Probando ejecución directa de la herramienta 'ListFiles'...");

        try
        {
            var result = await mcpClient.CallToolAsync("list_files", new Dictionary<string, object?>
            {
                ["repositoryName"] = "GHT-Reviews" // Directorio de prueba actual
            }, cancellationToken: CancellationToken.None);

            foreach (var content in result.Content)
            {
                var text = result.Content
                    .OfType<TextContentBlock>()
                        .FirstOrDefault()?.Text;
                Console.WriteLine($"Resultado:\n{text}");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error al ejecutar la herramienta: {ex.Message}");
        }

        Console.WriteLine("\n[4] Consola de pruebas finalizada.");
    }
}
