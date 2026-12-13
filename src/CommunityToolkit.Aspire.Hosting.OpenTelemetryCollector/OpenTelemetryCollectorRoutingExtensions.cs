using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Logging;

#pragma warning disable ASPIREEXPORT009 // This export intentionally keeps the public polyglot name without duplicating OpenTelemetryCollector.

namespace Aspire.Hosting;

/// <summary>
/// Provides extension methods for routing resource telemetry through an OpenTelemetry Collector.
/// </summary>
public static class OpenTelemetryCollectorRoutingExtensions
{
    /// <summary>
    /// Routes telemetry for the resource through the specified OpenTelemetry Collector.
    /// </summary>
    /// <typeparam name="T">The type of the resource being configured.</typeparam>
    /// <param name="builder">The resource builder.</param>
    /// <param name="collectorBuilder">The OpenTelemetry Collector resource builder.</param>
    /// <returns>A reference to the resource builder.</returns>
    [AspireExport("withOpenTelemetryCollectorRouting")]
    public static IResourceBuilder<T> WithOpenTelemetryCollectorRouting<T>(
        this IResourceBuilder<T> builder,
        IResourceBuilder<OpenTelemetryCollectorResource> collectorBuilder)
        where T : IResourceWithEnvironment
    {
        builder.WithEnvironment(callback =>
        {
            var otlpProtocol = callback.EnvironmentVariables.GetValueOrDefault("OTEL_EXPORTER_OTLP_PROTOCOL", "grpc");
            // OTLP protocol values are "grpc", "http/protobuf" or "http/json", while the collector endpoints are named "grpc" and "http".
            var endpointName = otlpProtocol.ToString()?.StartsWith("http", StringComparison.OrdinalIgnoreCase) == true
                ? OpenTelemetryCollectorResource.HttpEndpointName
                : OpenTelemetryCollectorResource.GrpcEndpointName;
            var endpoint = collectorBuilder.Resource.GetEndpoint(endpointName);
            // Log the endpoint name, not endpoint.Url: in publish mode no endpoint is allocated and reading Url throws.
            callback.Logger.LogDebug("Forwarding Telemetry for {name} to the {endpoint} endpoint of collector {collector}", builder.Resource.Name, endpointName, collectorBuilder.Resource.Name);

            if (!callback.EnvironmentVariables.TryAdd("OTEL_EXPORTER_OTLP_ENDPOINT", endpoint))
            {
                callback.EnvironmentVariables["OTEL_EXPORTER_OTLP_ENDPOINT"] = endpoint;
            }
        });
        builder.WithAnnotation(new WaitAnnotation(collectorBuilder.Resource, WaitType.WaitUntilHealthy));

        return builder;
    }
}

#pragma warning restore ASPIREEXPORT009
