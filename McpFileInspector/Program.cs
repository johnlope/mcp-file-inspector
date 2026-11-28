using McpFileInspector.Configurations;
using McpFileInspector.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

// Configure all logs to go to stderr (stdout is used for the MCP protocol messages).
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

// Add the MCP services: the transport to use (stdio) and the tools to register.
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<RepositoryTools>()
    .WithTools<GitReviewTools>()
    .WithTools<ReviewInstructionTools>()
    .WithTools<ReviewSessionTools>();

// Configuración cargada fuertemente tipada desde builder.Configuration
var codeContextOptions = builder.Configuration
    .GetSection(CodeContextOptions.SectionName)
    .Get<CodeContextOptions>() ?? new CodeContextOptions();

var mcpConfig = builder.Configuration
    .GetSection(McpConfiguration.SectionName)
    .Get<McpConfiguration>() ?? new McpConfiguration();

var session = ReviewSession.Load(builder.Configuration["session-file"] ?? Environment.GetEnvironmentVariable("MCP_REVIEW_SESSION_FILE"));

if (codeContextOptions.MaxCalls <= 0 || codeContextOptions.MaxSeconds <= 0 || codeContextOptions.MaxBytes <= 0 ||
    codeContextOptions.MaxFileSize <= 0 || codeContextOptions.MaxFilesToList <= 0)
    throw new ArgumentException("All review read limits must be positive.");

builder.Services.AddSingleton(codeContextOptions);
builder.Services.AddSingleton(mcpConfig);
builder.Services.AddSingleton(session);
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddSingleton<FileReadPolicy>();
builder.Services.AddSingleton<QueryBudget>();
builder.Services.AddSingleton<IPathValidator, PathValidator>();
builder.Services.AddSingleton<IFileService, FileService>();
builder.Services.AddSingleton<GitReviewService>();
builder.Services.AddSingleton(builder.Configuration.GetSection(InstructionStorageOptions.SectionName)
    .Get<InstructionStorageOptions>() ?? new InstructionStorageOptions());
builder.Services.AddSingleton<IInstructionDocumentSource, AzureInstructionDocumentSource>();
builder.Services.AddSingleton<ReviewInstructionService>();

await builder.Build().RunAsync();
