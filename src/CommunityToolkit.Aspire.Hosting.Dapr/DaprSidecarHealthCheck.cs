// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CommunityToolkit.Aspire.Hosting.Dapr;

/// <summary>
/// Reports the Dapr sidecar as healthy once its <c>/v1.0/healthz</c> endpoint succeeds, which happens after
/// the sidecar has loaded its components and connected to the application.
/// </summary>
internal sealed class DaprSidecarHealthCheck(DaprSidecarResource sidecar) : IHealthCheck
{
    internal const string HealthzPath = "/v1.0/healthz";

    private static readonly HttpClient s_httpClient = new() { Timeout = TimeSpan.FromSeconds(5) };

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (sidecar.CliResource is not { } cli)
        {
            return HealthCheckResult.Unhealthy("The Dapr sidecar has not been created.");
        }

        var endpoint = cli.GetEndpoint("http");

        if (!endpoint.IsAllocated)
        {
            return HealthCheckResult.Unhealthy("The Dapr sidecar HTTP endpoint has not been allocated.");
        }

        try
        {
            using var response = await s_httpClient.GetAsync(new Uri(new Uri(endpoint.Url), HealthzPath), cancellationToken).ConfigureAwait(false);

            return response.IsSuccessStatusCode
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy($"The Dapr sidecar health endpoint returned {(int)response.StatusCode}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("The Dapr sidecar health endpoint is not reachable.", ex);
        }
    }
}
