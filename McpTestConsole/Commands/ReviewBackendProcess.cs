using System.Text.Json;
using McpFileInspector.ContextGenerator.Abstractions;
using McpFileInspector.ContextGenerator.Configuration;
using McpFileInspector.ContextGenerator.Models;
using McpFileInspector.ContextGenerator.Services;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;
using Azure.AI.Projects;
using Azure.AI.Projects.OpenAI; // <-- Aquí vive GetProjectResponsesClient y ProjectResponsesClient
using Azure.Identity;
using Microsoft.Extensions.AI;
using OpenAI.Responses;
using System.ClientModel.Primitives;
using Azure.AI.OpenAI;
using OpenAI.Chat;



namespace McpTestConsole.Commands;

public class ReviewBackendProcess : IProcess
{
    private readonly ContextBuilder contextBuilder;

    public ReviewBackendProcess()
    {
        GitContextOptions gitContextOptions = new GitContextOptions
        {
            ContextLines = 60,
            WorkingDirectory = @"C:\GHT\CodeReview\.mirror"
        };

        ContextGeneratorOptions contextGeneratorOptions = new ContextGeneratorOptions
        {
            ExludedFilesPath = @"C:\Personal\mcp-file-inspector\Templates\exclude.txt"
        };

        IGitService gitService = new GitCliService(gitContextOptions);
        IFilterService filterService = new FilterService(contextGeneratorOptions);
        contextBuilder = new(gitService, filterService);
    }

    public async Task ExecuteAsync(string[] args, CancellationToken cancellationToken)
    {
        Console.WriteLine("Review Manifest Backend:");
        var manifest = await contextBuilder!.BuildReviewManifestAsync(args[0], args[1], ReviewSpecialty.Backend, cancellationToken);
        string contextManifest = JsonSerializer.Serialize(manifest);
        await ExecuteAIAgentAsync(contextManifest, "Backend y arquitectura limpia", "backend-instructions", cancellationToken);
    }

    public async Task ExecuteAIAgentAsync(string context, string specialty, string instructions, CancellationToken cancellationToken)
    {
        // Ruta al ensamblado del servidor MCP resuelta dinámicamente
        var serverDllPath = typeof(McpFileInspector.Services.FileService).Assembly.Location;

        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = "dotnet",
            Arguments = [serverDllPath],
            InheritEnvironmentVariables = true
        });

        // Inicializar el cliente usando McpClient.CreateAsync
        await using var mcpClient = await McpClient.CreateAsync(transport);
        var tools = await mcpClient.ListToolsAsync();

        // MCP Tools
        IList<AITool> aiTools = tools
            .Cast<AITool>()
            .ToList();

        var apiKey = Environment.GetEnvironmentVariable("AZURE_OPENAI_API_KEY")
            ?? throw new InvalidOperationException("Configure AZURE_OPENAI_API_KEY for this local experiment.");

        const string endpoint = "https://c3-foundry.services.ai.azure.com/api/projects/review-processing";
        const string agentName = "CodeReview-Backend";

#pragma warning disable OPENAI001

       

        ClientConnection connection = projectClient.GetConnection(typeof(AzureOpenAIClient).FullName!);
        //ResponsesClient responsesClient = projectClient.GetOpenAIClient();

        AzureOpenAIClient azureOpenAIClient = new AzureOpenAIClient(new Uri(endpoint), new DefaultAzureCredential());
        ChatClient chatClient = azureOpenAIClient.GetChatClient(deploymentName: modelDeploymentNam
        

                IChatClient chatClient = responsesClient
                    .AsIChatClient(defaultModelId: agentName)
                    .AsBuilder()
                    .UseFunctionInvocation()
                    .Build();


        List<ChatMessage> messages =
        [
            new(ChatRole.User,
        $"Especialidad: {specialty}\n" +
        "Regla obligatoria: El nombre del repositorio a consultar siempre es 'GHT-WF'.\n\n" +
        "Analiza el siguiente manifiesto de cambios utilizando:\n" +
        "1. Las instrucciones de revisión Backend disponibles en los archivos de referencia.\n" +
        "2. El contrato JSON definido para la salida.\n" +
        "Identifica errores funcionales, problemas de arquitectura, riesgos de concurrencia y problemas de integridad.\n" +
        "Consulta los archivos de referencia mediante la herramienta MCP disponible cuando sea necesario.\n" +
        "Devuelve exclusivamente el resultado en formato JSON, respetando estrictamente el contrato definido.\n" +
        "No inventes hallazgos ni reportes problemas sin evidencia suficiente.\n\n" +
        $"Manifiesto de cambios:\n{context}")
        ];

        // 4. Ejecutar el agente con tus herramientas MCP y salida en JSON
        var response = await chatClient.GetResponseAsync(
            messages,
            new ChatOptions
            {
                Tools = aiTools,
                ResponseFormat = ChatResponseFormat.Json
            }
        );

        Console.WriteLine(response.Text);

    }
}
