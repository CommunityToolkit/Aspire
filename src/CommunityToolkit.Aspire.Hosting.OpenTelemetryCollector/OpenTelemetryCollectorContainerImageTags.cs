namespace Aspire.Hosting;

/// <summary>
/// The default container image of the OpenTelemetry Collector.
/// </summary>
internal static class OpenTelemetryCollectorContainerImageTags
{
    /// <summary>ghcr.io</summary>
    public const string Registry = "ghcr.io";

    /// <summary>open-telemetry/opentelemetry-collector-releases/opentelemetry-collector-contrib</summary>
    public const string Image = "open-telemetry/opentelemetry-collector-releases/opentelemetry-collector-contrib";

    /// <summary>0.166.0</summary>
    public const string Tag = "0.166.0";
}
