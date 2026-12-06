using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MQTTnet;

namespace CommunityToolkit.Aspire.MQTTnet.Tests;

public sealed class MQTTnetClientTests
{
    [Fact]
    public void AddClient_RegistersDisconnectedSingletonAndOptions()
    {
        var builder = CreateBuilder("mqtt://localhost:1883");
        builder.AddMQTTnetClient("mqtt");

        using var host = builder.Build();

        var client = host.Services.GetRequiredService<IMqttClient>();
        var options = host.Services.GetRequiredService<MqttClientOptions>();

        Assert.Same(client, host.Services.GetRequiredService<IMqttClient>());
        Assert.Same(options, host.Services.GetRequiredService<MqttClientOptions>());
        Assert.False(client.IsConnected);
    }

    [Fact]
    public void AddKeyedClients_RegistersIndependentSingletons()
    {
        var builder = CreateBuilder("mqtt://localhost:1883");

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:first"] = "mqtt://localhost:1884",
            ["ConnectionStrings:second"] = "mqtt://localhost:2883"
        });

        builder.AddMQTTnetClient("mqtt");
        builder.AddKeyedMQTTnetClient("first");
        builder.AddKeyedMQTTnetClient("second");

        using var host = builder.Build();

        var first = host.Services.GetRequiredKeyedService<IMqttClient>("first");
        var second = host.Services.GetRequiredKeyedService<IMqttClient>("second");
        var firstOptions = host.Services.GetRequiredKeyedService<MqttClientOptions>("first");
        var secondOptions = host.Services.GetRequiredKeyedService<MqttClientOptions>("second");

        Assert.NotSame(first, second);
        Assert.NotSame(first, host.Services.GetRequiredService<IMqttClient>());
        Assert.Same(first, host.Services.GetRequiredKeyedService<IMqttClient>("first"));
        Assert.Same(firstOptions, host.Services.GetRequiredKeyedService<MqttClientOptions>("first"));
        Assert.NotSame(firstOptions, secondOptions);
        Assert.Equal(1884, GetPort(firstOptions));
        Assert.Equal(2883, GetPort(secondOptions));
    }

    [Fact]
    public void AddClient_AppliesConfigurationInOrder()
    {
        var builder = CreateBuilder("mqtt://localhost:2883");

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Aspire:MQTTnet:Client:ClientId"] = "global",
            ["Aspire:MQTTnet:Client:Endpoint"] = "mqtt://localhost:1883",
            ["Aspire:MQTTnet:Client:DisableHealthChecks"] = "true",
            ["Aspire:MQTTnet:Client:mqtt:ClientId"] = "named",
            ["Aspire:MQTTnet:Client:mqtt:Endpoint"] = "mqtt://localhost:1884"
        });

        builder.AddMQTTnetClient("mqtt", settings =>
        {
            Assert.Equal("named", settings.ClientId);
            Assert.Equal(2883, settings.Endpoint!.Port);
            Assert.True(settings.DisableHealthChecks);
            settings.ClientId = "callback";
            settings.Endpoint = new Uri("mqtt://localhost:3883");
        });

        using var host = builder.Build();

        var options = host.Services.GetRequiredService<MqttClientOptions>();

        Assert.Equal("callback", options.ClientId);
        Assert.Equal(3883, GetPort(options));
    }

    [Fact]
    public void AddClient_AcceptsEndpointFromConfigurationWithoutConnectionString()
    {
        var builder = Host.CreateApplicationBuilder();

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Aspire:MQTTnet:Client:mqtt:Endpoint"] = "mqtt://localhost:2883"
        });

        builder.AddMQTTnetClient("mqtt");

        using var host = builder.Build();

        Assert.Equal(2883, GetPort(host.Services.GetRequiredService<MqttClientOptions>()));
    }

    [Theory]
    [InlineData("mqtt://localhost", 1883, false)]
    [InlineData("mqtts://localhost", 8883, true)]
    [InlineData("mqtt://localhost:2883", 2883, false)]
    [InlineData("mqtts://localhost:9883", 9883, true)]
    public void AddClient_UsesExpectedTransport(string endpoint, int port, bool useTls)
    {
        var builder = CreateBuilder(endpoint);
        builder.AddMQTTnetClient("mqtt");

        using var host = builder.Build();

        var options = host.Services.GetRequiredService<MqttClientOptions>();
        var tcp = Assert.IsType<MqttClientTcpOptions>(options.ChannelOptions);

        Assert.Equal(port, GetPort(options));
        Assert.Equal(useTls, tcp.TlsOptions?.UseTls == true);
    }

    [Theory]
    [InlineData("http://localhost:1883")]
    [InlineData("mqtt://user:password@localhost:1883")]
    [InlineData("mqtt://localhost:1883/path")]
    [InlineData("mqtt://localhost:1883?key=value")]
    [InlineData("mqtt://localhost:1883#fragment")]
    [InlineData("mqtt://localhost:0")]
    [InlineData("not a URI")]
    public void AddClient_RejectsInvalidEndpoint(string endpoint)
    {
        var builder = CreateBuilder(endpoint);

        Assert.Throws<InvalidOperationException>(() => builder.AddMQTTnetClient("mqtt"));
    }

    [Theory]
    [InlineData("http://localhost")]
    [InlineData("not a URI")]
    public void AddClient_AllowsExplicitEndpointOverride(string endpoint)
    {
        var builder = CreateBuilder(endpoint);

        builder.AddMQTTnetClient("mqtt", settings => settings.Endpoint = new Uri("mqtts://localhost:8883"));

        using var host = builder.Build();

        Assert.Equal(8883, GetPort(host.Services.GetRequiredService<MqttClientOptions>()));
    }

    [Fact]
    public void AddClient_RequiresAnEndpoint()
    {
        var builder = Host.CreateApplicationBuilder();

        Assert.Throws<InvalidOperationException>(() => builder.AddMQTTnetClient("mqtt"));
    }

    [Fact]
    public void AddClient_RejectsTlsDowngrade()
    {
        var builder = CreateBuilder("mqtts://localhost");

        Assert.Throws<InvalidOperationException>(() => builder.AddMQTTnetClient("mqtt", settings =>
        {
            settings.ConfigureClientOptions = options => options.WithTlsOptions(tls => tls.UseTls(false));
        }));
    }

    [Fact]
    public void HealthProbe_DoesNotInheritApplicationSession()
    {
        var settings = new MQTTnetClientSettings
        {
            Endpoint = new Uri("mqtts://localhost"),
            ConfigureClientOptions = options =>
            {
                options.WithClientId("application-client")
                    .WithCleanStart(false)
                    .WithSessionExpiryInterval(3600)
                    .WithWillTopic("devices/status")
                    .WithWillPayload("offline")
                    .WithWillRetain();
            }
        };

        var application = MQTTnetClientOptionsFactory.Create(settings, "mqtt", healthProbe: false);
        var firstProbe = MQTTnetClientOptionsFactory.Create(settings, "mqtt", healthProbe: true);
        var secondProbe = MQTTnetClientOptionsFactory.Create(settings, "mqtt", healthProbe: true);

        Assert.Equal("application-client", application.ClientId);
        Assert.False(application.CleanSession);
        Assert.Equal(3600u, application.SessionExpiryInterval);
        Assert.Equal("devices/status", application.WillTopic);

        Assert.NotEqual(application.ClientId, firstProbe.ClientId);
        Assert.NotEqual(firstProbe.ClientId, secondProbe.ClientId);
        Assert.True(firstProbe.CleanSession);
        Assert.Equal(0u, firstProbe.SessionExpiryInterval);
        Assert.Null(firstProbe.WillTopic);
        Assert.Null(firstProbe.WillPayload);
        Assert.False(firstProbe.WillRetain);
        Assert.True(Assert.IsType<MqttClientTcpOptions>(firstProbe.ChannelOptions).TlsOptions.UseTls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AddClient_RejectsDuplicateRegistration(bool keyed)
    {
        var builder = CreateBuilder("mqtt://localhost");

        if (keyed)
        {
            builder.AddKeyedMQTTnetClient("mqtt");
            Assert.Throws<InvalidOperationException>(() => builder.AddKeyedMQTTnetClient("mqtt"));
        }
        else
        {
            builder.AddMQTTnetClient("mqtt");
            Assert.Throws<InvalidOperationException>(() => builder.AddMQTTnetClient("mqtt"));
        }
    }

    [Theory]
    [InlineData("mqtt", "MQTT")]
    [InlineData("MQTT", "mqtt")]
    public void AddKeyedClients_AssignsUniqueHealthCheckNames(string firstKey, string secondKey)
    {
        var builder = CreateBuilder("mqtt://localhost");

        builder.AddKeyedMQTTnetClient(firstKey);
        builder.AddKeyedMQTTnetClient(secondKey);

        using var host = builder.Build();

        Assert.NotSame(host.Services.GetRequiredKeyedService<IMqttClient>(firstKey), host.Services.GetRequiredKeyedService<IMqttClient>(secondKey));
        Assert.NotSame(host.Services.GetRequiredKeyedService<MqttClientOptions>(firstKey), host.Services.GetRequiredKeyedService<MqttClientOptions>(secondKey));

        var registrations = host.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;

        Assert.Equal(2, registrations.Count);
        Assert.Contains(registrations, registration => registration.Name == $"MQTTnet_{firstKey}");
        Assert.Contains(registrations, registration => registration.Name == $"MQTTnet_{secondKey}_2");
        Assert.NotNull(host.Services.GetRequiredService<HealthCheckService>());
    }

    [Theory]
    [InlineData(false, "MQTTnet_MQTT_3", "MQTTnet_mqtt_2")]
    [InlineData(true, "MQTTnet_MQTT_2", "MQTTnet_mqtt_2_2")]
    public void AddKeyedClients_ResolvesOccupiedHealthCheckSuffixes(bool registerSuffixLast, string expectedSecondName, string expectedSuffixName)
    {
        var builder = CreateBuilder("mqtt://localhost");
        builder.AddKeyedMQTTnetClient("mqtt");

        if (!registerSuffixLast)
        {
            builder.AddKeyedMQTTnetClient("mqtt_2", settings => settings.Endpoint = new Uri("mqtt://localhost:2883"));
        }

        builder.AddKeyedMQTTnetClient("MQTT");

        if (registerSuffixLast)
        {
            builder.AddKeyedMQTTnetClient("mqtt_2", settings => settings.Endpoint = new Uri("mqtt://localhost:2883"));
        }

        using var host = builder.Build();

        var registrations = host.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;

        Assert.Equal(3, registrations.Count);
        Assert.Contains(registrations, registration => registration.Name == "MQTTnet_mqtt");
        Assert.Contains(registrations, registration => registration.Name == expectedSecondName);
        Assert.Contains(registrations, registration => registration.Name == expectedSuffixName);
        Assert.NotNull(host.Services.GetRequiredService<HealthCheckService>());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AddKeyedClients_AllowsCaseSensitiveKeysWhenHealthChecksDoNotConflict(bool disableFirstHealthCheck, bool disableSecondHealthCheck)
    {
        var builder = CreateBuilder("mqtt://localhost");

        builder.AddKeyedMQTTnetClient("mqtt", settings => settings.DisableHealthChecks = disableFirstHealthCheck);
        builder.AddKeyedMQTTnetClient("MQTT", settings => settings.DisableHealthChecks = disableSecondHealthCheck);

        using var host = builder.Build();

        Assert.NotSame(host.Services.GetRequiredKeyedService<IMqttClient>("mqtt"), host.Services.GetRequiredKeyedService<IMqttClient>("MQTT"));
        Assert.NotSame(host.Services.GetRequiredKeyedService<MqttClientOptions>("mqtt"), host.Services.GetRequiredKeyedService<MqttClientOptions>("MQTT"));

        var registrations = host.Services.GetService<IOptions<HealthCheckServiceOptions>>()?.Value.Registrations;
        var expectedCount = disableFirstHealthCheck && disableSecondHealthCheck ? 0 : 1;

        Assert.Equal(expectedCount, registrations?.Count ?? 0);

        if (expectedCount == 1)
        {
            var expectedName = disableFirstHealthCheck ? "MQTTnet_MQTT" : "MQTTnet_mqtt";

            Assert.Equal(expectedName, Assert.Single(registrations!).Name);
            Assert.NotNull(host.Services.GetRequiredService<HealthCheckService>());
        }
    }

    [Fact]
    public void HealthCheck_RegistersSeparateNamesAndConfiguredTimeout()
    {
        var builder = CreateBuilder("mqtt://localhost");
        builder.AddMQTTnetClient("mqtt");
        builder.AddKeyedMQTTnetClient("mqtt", settings => settings.HealthCheckTimeout = TimeSpan.FromSeconds(3));

        using var host = builder.Build();

        var registrations = host.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;

        var unkeyed = Assert.Single(registrations, registration => registration.Name == "MQTTnet");
        var keyed = Assert.Single(registrations, registration => registration.Name == "MQTTnet_mqtt");

        Assert.Equal(TimeSpan.FromSeconds(5), unkeyed.Timeout);
        Assert.Equal(TimeSpan.FromSeconds(3), keyed.Timeout);
    }

    [Fact]
    public void HealthCheck_CanBeDisabled()
    {
        var builder = CreateBuilder("mqtt://localhost");
        builder.AddMQTTnetClient("mqtt", settings => settings.DisableHealthChecks = true);

        using var host = builder.Build();

        var registrations = host.Services.GetService<IOptions<HealthCheckServiceOptions>>()?.Value.Registrations;

        if (registrations is not null)
        {
            Assert.DoesNotContain(registrations, registration => registration.Name == "MQTTnet");
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void HealthCheck_RejectsNonPositiveTimeout(int seconds)
    {
        var builder = CreateBuilder("mqtt://localhost");

        Assert.Throws<InvalidOperationException>(() => builder.AddMQTTnetClient("mqtt", settings =>
        {
            settings.HealthCheckTimeout = TimeSpan.FromSeconds(seconds);
        }));
    }

    /// <summary>
    /// Creates a host builder configured with the named MQTT connection.
    /// </summary>
    private static HostApplicationBuilder CreateBuilder(string endpoint)
    {
        var builder = Host.CreateApplicationBuilder();

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:mqtt"] = endpoint
        });

        return builder;
    }

    /// <summary>
    /// Reads the configured TCP port from the MQTTnet options.
    /// </summary>
    private static int GetPort(MqttClientOptions options)
    {
        var tcp = Assert.IsType<MqttClientTcpOptions>(options.ChannelOptions);
        return Assert.IsType<DnsEndPoint>(tcp.RemoteEndpoint).Port;
    }
}
