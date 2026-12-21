using Aspire.Hosting.ApplicationModel;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;

namespace CommunityToolkit.Aspire.Hosting.Floci;

internal static class FlociBlobSeedUploader
{
    internal const string DefaultContentType = "application/octet-stream";

    internal static async Task<FlociBlobSeedResult> SeedAsync(
        FlociAzureBlobSeedResource seed,
        string connectionString,
        bool overwrite,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        BlobServiceClient service = new(connectionString);
        BlobContainerClient container = service.GetBlobContainerClient(seed.ContainerName);
        await container.CreateIfNotExistsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        IReadOnlyList<FlociBlobSeedFile> files = FlociBlobSeedFiles.Enumerate(seed.Source);
        int uploaded = 0;
        int skipped = 0;

        foreach (FlociBlobSeedFile file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BlobClient blob = container.GetBlobClient(file.BlobName);
            bool wrote = await UploadFileAsync(blob, file, overwrite, cancellationToken).ConfigureAwait(false);
            if (wrote)
            {
                uploaded++;
                logger.LogInformation("Seeded blob '{BlobName}' into container '{ContainerName}'.", file.BlobName, seed.ContainerName);
            }
            else
            {
                skipped++;
                logger.LogInformation("Skipped existing blob '{BlobName}' in container '{ContainerName}'.", file.BlobName, seed.ContainerName);
            }
        }

        logger.LogInformation(
            "Blob seed '{ResourceName}' finished for container '{ContainerName}': {UploadedCount} uploaded, {SkippedCount} skipped, {FileCount} source files.",
            seed.Name,
            seed.ContainerName,
            uploaded,
            skipped,
            files.Count);

        return new FlociBlobSeedResult(uploaded, skipped, files.Count);
    }

    private static async Task<bool> UploadFileAsync(
        BlobClient blob,
        FlociBlobSeedFile file,
        bool overwrite,
        CancellationToken cancellationToken)
    {
        await using FileStream stream = new(
            file.FullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        BlobUploadOptions options = new()
        {
            HttpHeaders = new BlobHttpHeaders
            {
                ContentType = DefaultContentType
            }
        };

        if (!overwrite)
        {
            options.Conditions = new BlobRequestConditions
            {
                IfNoneMatch = ETag.All
            };
        }

        try
        {
            await blob.UploadAsync(stream, options, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (RequestFailedException ex) when (!overwrite && IsExistingBlob(ex))
        {
            return false;
        }
    }

    private static bool IsExistingBlob(RequestFailedException exception) =>
        exception.Status is 409 or 412 &&
        (string.Equals(exception.ErrorCode, BlobErrorCode.BlobAlreadyExists.ToString(), StringComparison.OrdinalIgnoreCase) ||
         string.Equals(exception.ErrorCode, BlobErrorCode.ConditionNotMet.ToString(), StringComparison.OrdinalIgnoreCase) ||
         exception.Status == 412);
}

internal readonly record struct FlociBlobSeedResult(int Uploaded, int Skipped, int FileCount);
