namespace McpFileInspector.Configurations;

public sealed class InstructionStorageOptions
{
    public const string SectionName = "InstructionStorage";
    public string KeyVaultUri { get; set; } = "https://c3-keyvault.vault.azure.net/";
    public string ConnectionStringSecretName { get; set; } = "Storage--ConnectionString";
    public string ContainerName { get; set; } = "agent-documents";
    public string Prefix { get; set; } = "review-config/copilot-instructions/";
    public int MaxDocumentBytes { get; set; } = 262144;
}
