using CommunityToolkit.Aspire.MQTTnet;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using MQTTnet;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Extension methods for registering MQTTnet clients using Aspire configuration.
/// </summary>
public static class AspireMQTTnetExtensions
{
    private const string ConfigurationSectionName = "Aspire:MQTTnet:Client";
    private static readonly object _healthCheckNamesKey = new();

    /// <summary>
    /// Registers an MQTT client and its connection options as singletons.
    /// The application is responsible for connecting and managing the MQTT session.
    /// </summary>
    /// <param name="builder">The host builder.</param>
    /// <param name="connectionName">The name of the broker connection string.</param>
    /// <param name="configureSettings">An optional delegate invoked after configuration has been read.</param>
    public static void AddMQTTnetClient(this IHostApplicationBuilder builder, string connectionName, Action<MQTTnetClientSettings>? configureSettings = null)
    {
        AddClient(builder, connectionName, configureSettings, keyed: false);
    }

    /// <summary>
    /// Registers keyed MQTT client and connection options singletons using the connection name as the service key.
    /// The application is responsible for connecting and managing the MQTT session.
    /// </summary>
    /// <param name="builder">The host builder.</param>
    /// <param name="connectionName">The broker connection string name and dependency injection service key.</param>
    /// <param name="configureSettings">An optional delegate invoked after configuration has been read.</param>
    public static void AddKeyedMQTTnetClient(this IHostApplicationBuilder builder, string connectionName, Action<MQTTnetClientSettings>? configureSettings = null)
    {
        AddClient(builder, connectionName, configureSettings, keyed: true);
    }

    /// <summary>
    /// Resolves settings, validates the connection, and registers the client and its optional health check.
    /// </summary>
    private static void AddClient(IHostApplicationBuilder builder, string connectionName, Action<MQTTnetClientSettings>? configureSettings, bool keyed)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionName);

        var alreadyRegistered = builder.Services.Any(descriptor =>
            descriptor.ServiceType == typeof(IMqttClient) &&
            descriptor.IsKeyedService == keyed &&
            (!keyed || Equals(descriptor.ServiceKey, connectionName)));

        if (alreadyRegistered)
        {
            throw new InvalidOperationException(keyed
                ? $"An MQTTnet client with key '{connectionName}' is already registered."
                : "An unkeyed MQTTnet client is already registered.");
        }

        var settings = new MQTTnetClientSettings();
        var configuration = builder.Configuration.GetSection(ConfigurationSectionName);

        configuration.Bind(settings);
        configuration.GetSection(connectionName).Bind(settings);

        var connectionString = builder.Configuration.GetConnectionString(connectionName);
        if (connectionString is not null)
        {
            // Allow the explicit settings callback to replace even an invalid connection string.
            settings.Endpoint = Uri.TryCreate(connectionString, UriKind.Absolute, out var endpoint) ? endpoint : null;
        }

        configureSettings?.Invoke(settings);

        // Retain a private copy for both the application options and subsequent probes.
        settings = settings.Snapshot();

        var options = MQTTnetClientOptionsFactory.Create(settings, connectionName, healthProbe: false);
        var healthChecksEnabled = !settings.DisableHealthChecks;

        if (healthChecksEnabled && settings.HealthCheckTimeout <= TimeSpan.Zero)
        {
            throw new InvalidOperationException($"The health check timeout for MQTTnet connection '{connectionName}' must be positive.");
        }

        if (keyed)
        {
            builder.Services.AddKeyedSingleton(connectionName, (_, _) => options);
            builder.Services.AddKeyedSingleton<IMqttClient>(connectionName, static (_, _) => new MqttClientFactory().CreateMqttClient());
        }
        else
        {
            builder.Services.AddSingleton(options);
            builder.Services.AddSingleton<IMqttClient>(static _ => new MqttClientFactory().CreateMqttClient());
        }

        if (healthChecksEnabled)
        {
            RegisterHealthCheck(builder, connectionName, settings, keyed);
        }
    }

    /// <summary>
    /// Registers an independent broker probe using the captured settings, not the application client's session.
    /// </summary>
    private static void RegisterHealthCheck(IHostApplicationBuilder builder, string connectionName, MQTTnetClientSettings settings, bool keyed)
    {
        var baseName = keyed ? $"MQTTnet_{connectionName}" : "MQTTnet";
        var healthCheckName = GetUniqueHealthCheckName(builder, baseName);

        builder.Services.AddHealthChecks().Add(new HealthCheckRegistration(
            healthCheckName,
            services => new MQTTnetBrokerHealthCheck(settings, connectionName, services.GetRequiredService<ILogger<MQTTnetBrokerHealthCheck>>()),
            failureStatus: HealthStatus.Unhealthy,
            tags: null,
            timeout: settings.HealthCheckTimeout));
    }

    /// <summary>
    /// Reserves a unique health check name without restricting case-sensitive DI keys.
    /// Numeric suffixes resolve collisions between case-insensitive health check names.
    /// </summary>
    private static string GetUniqueHealthCheckName(IHostApplicationBuilder builder, string baseName)
    {
        if (!builder.Properties.TryGetValue(_healthCheckNamesKey, out var value))
        {
            value = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            builder.Properties[_healthCheckNamesKey] = value;
        }

        var names = (HashSet<string>)value;

        var name = baseName;
        var suffix = 2;

        while (!names.Add(name))
        {
            name = $"{baseName}_{suffix++}";
        }

        return name;
    }
}
