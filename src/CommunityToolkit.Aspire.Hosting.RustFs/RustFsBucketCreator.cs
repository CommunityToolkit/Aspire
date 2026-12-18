using Microsoft.Extensions.Logging;

namespace CommunityToolkit.Aspire.Hosting.RustFs;

/// <summary>
/// Creates a RustFS bucket through the S3 API, retrying while RustFS reports that it is not ready.
/// </summary>
internal static class RustFsBucketCreator
{
    // RustFS can answer 503 "Service not ready" for a short time after its health endpoints report healthy.
    internal const int MaxCreateBucketAttempts = 10;
    private static readonly TimeSpan s_initialRetryDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan s_maxRetryDelay = TimeSpan.FromSeconds(2);

    internal static async Task CreateBucketAsync(
        HttpClient httpClient,
        Uri endpointUri,
        string bucketName,
        string accessKey,
        string secretKey,
        string signingRegion,
        ILogger logger,
        CancellationToken cancellationToken,
        TimeSpan? initialRetryDelay = null)
    {
        var hostHeader = endpointUri.IsDefaultPort
            ? endpointUri.Host
            : $"{endpointUri.Host}:{endpointUri.Port}";

        var delay = initialRetryDelay ?? s_initialRetryDelay;

        for (var attempt = 1; ; attempt++)
        {
            // Sign every attempt: the signature covers the request timestamp.
            var headers = RustFsS3Signer.SignPutBucket(
                hostHeader: hostHeader,
                bucketName: bucketName,
                accessKey: accessKey,
                secretKey: secretKey,
                region: signingRegion,
                timestamp: DateTimeOffset.UtcNow);

            using var request = new HttpRequestMessage(HttpMethod.Put, new Uri(endpointUri, Uri.EscapeDataString(bucketName)));
            foreach (var (key, value) in headers)
            {
                request.Headers.TryAddWithoutValidation(key, value);
            }

            using var response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                logger.LogInformation("Created RustFs bucket '{Bucket}'", bucketName);
                return;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.Conflict ||
                body.Contains("BucketAlreadyOwnedByYou", StringComparison.Ordinal) ||
                body.Contains("BucketAlreadyExists", StringComparison.Ordinal))
            {
                logger.LogInformation("RustFs bucket '{Bucket}' already exists", bucketName);
                return;
            }

            if (response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable && attempt < MaxCreateBucketAttempts)
            {
                logger.LogDebug(
                    "RustFs is not ready to create bucket '{Bucket}' (attempt {Attempt} of {MaxAttempts}); retrying in {Delay}",
                    bucketName, attempt, MaxCreateBucketAttempts, delay);
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, s_maxRetryDelay.Ticks));
                continue;
            }

            throw new InvalidOperationException(
                $"Failed to create RustFs bucket '{bucketName}': HTTP {(int)response.StatusCode} {response.ReasonPhrase} — {body}");
        }
    }
}
