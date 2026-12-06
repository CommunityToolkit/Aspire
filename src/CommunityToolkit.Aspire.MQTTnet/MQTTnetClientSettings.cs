using MQTTnet;

namespace CommunityToolkit.Aspire.MQTTnet;

/// <summary>
/// Provides configuration for an MQTTnet client and its broker connectivity health check.
/// </summary>
public sealed class MQTTnetClientSettings
{
    /// <summary>
    /// Gets or sets the broker endpoint as an absolute mqtt:// or mqtts:// URI.
    /// The endpoint must not contain embedded credentials, a non-root path, a query, or a fragment.
    /// </summary>
    public Uri? Endpoint { get; set; }

    /// <summary>
    /// Gets or sets the application client identifier. MQTTnet generates an identifier when omitted.
    /// </summary>
    public string? ClientId { get; set; }

    /// <summary>
    /// Gets or sets the optional broker username.
    /// </summary>
    public string? Username { get; set; }

    /// <summary>
    /// Gets or sets the optional broker password. Use a secret configuration provider.
    /// </summary>
    public string? Password { get; set; }

    /// <summary>
    /// Gets or sets whether the independent broker connectivity health check is disabled.
    /// </summary>
    public bool DisableHealthChecks { get; set; }

    /// <summary>
    /// Gets or sets the health check timeout. The default is five seconds.
    /// The timeout must be positive when health checks are enabled.
    /// </summary>
    public TimeSpan HealthCheckTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets or sets an optional delegate for configuring advanced MQTTnet options.
    /// </summary>
    /// <remarks>
    /// The delegate is invoked for the application client and for each health probe. It must be
    /// repeatable and safe to invoke concurrently. Probes use unique client identifiers, clean
    /// sessions, zero session expiry, and no Last Will. The mqtts scheme requires TLS.
    /// </remarks>
    public Action<MqttClientOptionsBuilder>? ConfigureClientOptions { get; set; }

    /// <summary>
    /// Captures the configured values so the caller cannot change the retained settings after registration.
    /// The advanced options delegate is shared and must remain repeatable.
    /// </summary>
    internal MQTTnetClientSettings Snapshot()
    {
        return (MQTTnetClientSettings)MemberwiseClone();
    }
}
