using McpTestConsole.Commands;

class Program
{
    static async Task Main(string[] args)
    {
        var mcpTools = new McpToolsProcess();
        var reviewManifest = new ReviewManifestProcess();
        var agent = new AgentProcess();

        var dispatcher = new ProcessDispatcher(mcpTools, reviewManifest, agent);
        await dispatcher.ExecuteAsync(["e4256d9e571a89dd43ab499fb05b97db8b756b1a", "8294c74bbc1a12841eea355814799ff004515083"]);
       
    }
}