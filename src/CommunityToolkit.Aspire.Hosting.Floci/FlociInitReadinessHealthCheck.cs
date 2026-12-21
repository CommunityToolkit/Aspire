using System.Net;
using System.Text.Json;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CommunityToolkit.Aspire.Hosting.Floci;

/// <summary>
/// Readiness check for Floci images that serve <c>GET /_floci/init</c> but not <c>/ready</c>
/// (floci-aws, floci-gcp): healthy once the body reports <c>completed.ready == true</c>.
/// </summary>
/// <remarks>
/// <c>/_floci/init</c> answers <c>200</c> before startup finishes, so the status code alone
/// cannot gate on readiness — the JSON has to be read.
/// </remarks>
internal sealed class FlociInitReadinessHealthCheck(FlociContainerResource resource) : IHealthCheck
{
    private const string HealthyDescription = "Floci init complete";

    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(5) };

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var endpoint = resource.Annotations.OfType<EndpointAnnotation>().FirstOrDefault(a => a.Name == resource.EndpointName);

        if (endpoint?.AllocatedEndpoint is not { } allocated)
        {
            return HealthCheckResult.Unhealthy("Floci endpoint not yet allocated");
        }

        var uri = new Uri(new Uri(allocated.UriString), "/_floci/init");
        try
        {
            using HttpResponseMessage response = await Client.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return Evaluate((int)response.StatusCode, body);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Connection refused (port not listening yet) and the 5s timeout land here.
            return HealthCheckResult.Unhealthy($"Floci /_floci/init request failed: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Maps a <c>GET /_floci/init</c> response to a health result.
    /// Separated from the HTTP call so tests can feed it bodies directly.
    /// </summary>
    internal static HealthCheckResult Evaluate(int statusCode, string body)
    {
        if (statusCode != (int)HttpStatusCode.OK)
        {
            return HealthCheckResult.Unhealthy($"Floci /_floci/init returned HTTP {statusCode}");
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("completed", out JsonElement completed)
                && completed.ValueKind == JsonValueKind.Object
                && completed.TryGetProperty("ready", out JsonElement ready)
                && ready.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return ready.GetBoolean()
                    ? HealthCheckResult.Healthy(HealthyDescription)
                    : HealthCheckResult.Unhealthy(
                        $"Floci init not complete ({string.Join(", ", completed.EnumerateObject().Select(p => $"{p.Name}={p.Value.GetRawText()}"))})");
            }
        }
        catch (JsonException) { }

        return HealthCheckResult.Unhealthy($"Floci /_floci/init returned an unexpected body: {Snippet(body)}");
    }

    private static string Snippet(string body) => body.Length <= 200 ? body : $"{body[..200]}…";
}
