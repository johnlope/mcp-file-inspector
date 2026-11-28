using System.Text;
using System.Text.Json;
using McpFileInspector.ContextGenerator.Abstractions;
using McpFileInspector.ContextGenerator.Configuration;
using McpFileInspector.ContextGenerator.Models;
using McpFileInspector.ContextGenerator.Services;

namespace McpTestConsole.Commands;

public class ReviewManifestProcess : IProcess
{
    public async Task ExecuteAsync(string[] args, CancellationToken cancellationToken)
    {
        if (args.Length != 2)
            throw new ArgumentException("Se requieren dos commits.");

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
        ContextBuilder contextBuilder = new(gitService, filterService);

        var manifest = await contextBuilder.BuildReviewManifestAsync(args[0], args[1], ReviewSpecialty.Database, cancellationToken);

        Console.WriteLine("Review Manifest Database:");
        await WriteJsonToFileAsync(JsonSerializer.Serialize(manifest), @"C:\Temp\manifest.db.json");

        manifest = await contextBuilder.BuildReviewManifestAsync(args[0], args[1], ReviewSpecialty.UI, cancellationToken);

        Console.WriteLine("Review Manifest UI:");
        await WriteJsonToFileAsync(JsonSerializer.Serialize(manifest), @"C:\Temp\manifest.ui.json");

        manifest = await contextBuilder.BuildReviewManifestAsync(args[0], args[1], ReviewSpecialty.Backend, cancellationToken);

        Console.WriteLine("Review Manifest Backend:");
        await WriteJsonToFileAsync(JsonSerializer.Serialize(manifest), @"C:\Temp\manifest.backend.json");
    }

    public static async Task WriteJsonToFileAsync(string json, string filePath)
    {
        var directory = Path.GetDirectoryName(filePath);

        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        await File.WriteAllTextAsync(
            filePath,
            json,
            Encoding.UTF8);
    }
}
