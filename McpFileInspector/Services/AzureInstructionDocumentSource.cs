using System.Text;
using Azure;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using McpFileInspector.Configurations;

namespace McpFileInspector.Services;

public sealed class AzureInstructionDocumentSource(InstructionStorageOptions options) : IInstructionDocumentSource
{
    private readonly SemaphoreSlim clientGate = new(1);
    private BlobContainerClient? container;

    public async Task<InstructionSourceDocument> ReadAsync(string relativeBlobPath, CancellationToken cancellationToken)
    {
        try
        {
            var client = await GetContainerAsync(cancellationToken);
            var blob = client.GetBlobClient(options.Prefix.TrimEnd('/') + "/" + relativeBlobPath);
            var properties = (await blob.GetPropertiesAsync(cancellationToken: cancellationToken)).Value;
            if (properties.ContentLength > options.MaxDocumentBytes)
                throw new InstructionReadException("INSTRUCTIONS_TOO_LARGE", "A required instruction document exceeds the configured limit.");

            var download = (await blob.DownloadStreamingAsync(new BlobDownloadOptions
            {
                Conditions = new BlobRequestConditions { IfMatch = properties.ETag }
            }, cancellationToken)).Value;

            await using var stream = download.Content;
            using var content = new MemoryStream();
            var buffer = new byte[8192];

            while (await stream.ReadAsync(buffer, cancellationToken) is var count && count != 0)
            {
                if (content.Length + count > options.MaxDocumentBytes)
                    throw new InstructionReadException("INSTRUCTIONS_TOO_LARGE", "A required instruction document exceeds the configured limit.");

                content.Write(buffer, 0, count);
            }

            var text = new UTF8Encoding(false, true).GetString(content.ToArray()).TrimStart('\uFEFF');

            return new(text, properties.ETag.ToString(), properties.VersionId, properties.LastModified);
        }
        catch (OperationCanceledException) { throw; }
        catch (InstructionReadException) { throw; }
        catch (RequestFailedException error) when (error.Status == 404)
        { throw new InstructionReadException("INSTRUCTIONS_NOT_FOUND", "A required private instruction document was not found."); }
        catch (RequestFailedException error) when (error.Status == 412)
        { throw new InstructionReadException("INSTRUCTIONS_CHANGED", "An instruction document changed during download. Retry before starting the review."); }
        catch (Exception)
        { throw new InstructionReadException("INSTRUCTIONS_UNAVAILABLE", "Private instructions could not be loaded. Verify Azure identity, Key Vault secret and Storage access."); }
    }

    private async Task<BlobContainerClient> GetContainerAsync(CancellationToken token)
    {
        await clientGate.WaitAsync(token);

        try
        {
            if (container is not null) return container;
            if (!Uri.TryCreate(options.KeyVaultUri, UriKind.Absolute, out var vault) || vault.Scheme != "https" ||
                options.MaxDocumentBytes <= 0 || string.IsNullOrWhiteSpace(options.ConnectionStringSecretName) ||
                string.IsNullOrWhiteSpace(options.ContainerName) || string.IsNullOrWhiteSpace(options.Prefix))
                throw new InstructionReadException("INSTRUCTIONS_CONFIGURATION", "Configure the private instruction storage location and positive document limit.");

            var secrets = new SecretClient(vault, new DefaultAzureCredential());
            var secret = await secrets.GetSecretAsync(options.ConnectionStringSecretName, cancellationToken: token);

            container = new BlobServiceClient(secret.Value.Value).GetBlobContainerClient(options.ContainerName);

            return container;
        }
        finally { clientGate.Release(); }
    }
}
