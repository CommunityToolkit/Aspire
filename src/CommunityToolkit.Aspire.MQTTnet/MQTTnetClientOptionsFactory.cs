using MQTTnet;

namespace CommunityToolkit.Aspire.MQTTnet;

/// <summary>
/// Builds MQTTnet connection options from the integration settings.
/// </summary>
internal static class MQTTnetClientOptionsFactory
{
    /// <summary>
    /// Builds options for an application client or an isolated, short-lived health probe.
    /// </summary>
    internal static MqttClientOptions Create(MQTTnetClientSettings settings, string connectionName, bool healthProbe)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var endpoint = settings.Endpoint;

        if (endpoint is null)
        {
            throw new InvalidOperationException($"MQTT connection '{connectionName}' requires a valid endpoint. Configure 'ConnectionStrings:{connectionName}' or MQTTnetClientSettings.Endpoint.");
        }

        var validEndpoint = endpoint is
        {
            IsAbsoluteUri: true,
            Scheme: "mqtt" or "mqtts",
            Host.Length: > 0,
            AbsolutePath: "/",
            Query: "",
            Fragment: "",
            UserInfo: ""
        } && endpoint.Port != 0;

        if (!validEndpoint)
        {
            throw new InvalidOperationException($"MQTT connection '{connectionName}' requires an absolute mqtt:// or mqtts:// broker URI without a path, query, fragment, or embedded credentials.");
        }

        var useTls = endpoint.Scheme == "mqtts";
        var port = endpoint.Port;

        if (port == -1)
        {
            port = useTls ? 8883 : 1883;
        }

        var builder = new MqttClientOptionsBuilder().WithTcpServer(endpoint.IdnHost, port);

        if (useTls)
        {
            builder.WithTlsOptions(tls => tls.UseTls());
        }

        if (!string.IsNullOrEmpty(settings.ClientId))
        {
            builder.WithClientId(settings.ClientId);
        }

        if (settings.Username is not null)
        {
            builder.WithCredentials(settings.Username, settings.Password);
        }
        else if (settings.Password is not null)
        {
            throw new InvalidOperationException($"MQTT connection '{connectionName}' requires a username when a password is configured.");
        }

        settings.ConfigureClientOptions?.Invoke(builder);

        var options = builder.Build();

        if (options.ChannelOptions is not MqttClientTcpOptions tcpOptions)
        {
            throw new InvalidOperationException($"MQTT connection '{connectionName}' requires a TCP transport.");
        }

        if (useTls && tcpOptions.TlsOptions?.UseTls != true)
        {
            throw new InvalidOperationException($"MQTT connection '{connectionName}' requires TLS when using mqtts://.");
        }

        if (healthProbe)
        {
            ConfigureHealthProbe(options);
        }

        return options;
    }

    /// <summary>
    /// Prevents a connectivity probe from replacing the application's session, persisting a new
    /// session on the broker, or publishing an application Last Will on an unexpected disconnect.
    /// </summary>
    private static void ConfigureHealthProbe(MqttClientOptions options)
    {
        options.ClientId = Guid.NewGuid().ToString("N");
        options.CleanSession = true;
        options.SessionExpiryInterval = 0;

        options.WillTopic = null;
        options.WillPayload = null;
        options.WillRetain = false;
        options.WillQualityOfServiceLevel = default;
        options.WillDelayInterval = 0;
        options.WillMessageExpiryInterval = 0;
        options.WillPayloadFormatIndicator = default;
        options.WillContentType = null;
        options.WillCorrelationData = null;
        options.WillResponseTopic = null;
        options.WillUserProperties = null;
    }
}
