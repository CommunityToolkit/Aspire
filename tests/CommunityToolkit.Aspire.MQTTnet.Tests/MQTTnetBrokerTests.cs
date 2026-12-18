using System.Text;
using Aspire.Components.Common.Tests;
using CommunityToolkit.Aspire.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using MQTTnet;

namespace CommunityToolkit.Aspire.MQTTnet.Tests;

[RequiresDocker]
public sealed class MQTTnetBrokerTests(AspireIntegrationTestFixture<Projects.CommunityToolkit_Aspire_Hosting_Mosquitto_AppHost> fixture)
    : IClassFixture<AspireIntegrationTestFixture<Projects.CommunityToolkit_Aspire_Hosting_Mosquitto_AppHost>>
{
    [Fact]
    public async Task HealthCheck_UsesSettingsCapturedDuringRegistration()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var cancellationToken = timeout.Token;

        await fixture.ResourceNotificationService.WaitForResourceHealthyAsync("mqtt").WaitAsync(cancellationToken);

        var model = fixture.App.Services.GetRequiredService<DistributedApplicationModel>();
        var broker = Assert.Single(model.Resources.OfType<MosquittoServerResource>());
        var connectionString = await broker.ConnectionStringExpression.GetValueAsync(cancellationToken);

        Assert.NotNull(connectionString);

        var builder = Host.CreateApplicationBuilder();
        MQTTnetClientSettings? capturedSettings = null;

        builder.AddMQTTnetClient("mqtt", settings =>
        {
            settings.Endpoint = new Uri(connectionString);
            capturedSettings = settings;
        });

        Assert.NotNull(capturedSettings);

        // These changes must not invalidate the already registered broker connectivity probe.
        capturedSettings.Endpoint = new Uri("http://localhost");
        capturedSettings.ConfigureClientOptions = _ => throw new InvalidOperationException("The original settings must not be reused.");

        using var host = builder.Build();

        var healthChecks = host.Services.GetRequiredService<HealthCheckService>();
        var report = await healthChecks.CheckHealthAsync(cancellationToken: cancellationToken);

        Assert.Equal(HealthStatus.Healthy, report.Entries["MQTTnet"].Status);
    }

    [Fact]
    public async Task ClientAndHealthProbe_CanConnectWithoutReplacingApplicationSession()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var cancellationToken = timeout.Token;

        await fixture.ResourceNotificationService.WaitForResourceHealthyAsync("mqtt").WaitAsync(cancellationToken);

        var model = fixture.App.Services.GetRequiredService<DistributedApplicationModel>();
        var broker = Assert.Single(model.Resources.OfType<MosquittoServerResource>());
        var connectionString = await broker.ConnectionStringExpression.GetValueAsync(cancellationToken);

        Assert.NotNull(connectionString);

        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:mqtt"] = connectionString
        });

        builder.AddMQTTnetClient("mqtt", settings => settings.ClientId = $"application-{Guid.NewGuid():N}");

        using var host = builder.Build();

        var client = host.Services.GetRequiredService<IMqttClient>();
        var options = host.Services.GetRequiredService<MqttClientOptions>();
        var healthChecks = host.Services.GetRequiredService<HealthCheckService>();

        var connectResult = await client.ConnectAsync(options, cancellationToken);
        Assert.Equal(MqttClientConnectResultCode.Success, connectResult.ResultCode);

        try
        {
            var report = await healthChecks.CheckHealthAsync(registration => registration.Name == "MQTTnet", cancellationToken);

            Assert.Equal(HealthStatus.Healthy, report.Entries["MQTTnet"].Status);
            Assert.True(client.IsConnected);

            var topic = $"aspire/mqttnet/tests/{Guid.NewGuid():N}";
            const string payload = "mqttnet-health-check";
            var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            client.ApplicationMessageReceivedAsync += args =>
            {
                if (args.ApplicationMessage.Topic == topic)
                {
                    received.TrySetResult(Encoding.UTF8.GetString(args.ApplicationMessage.Payload));
                }

                return Task.CompletedTask;
            };

            var subscription = new MqttClientSubscribeOptionsBuilder().WithTopicFilter(topic).Build();
            await client.SubscribeAsync(subscription, cancellationToken);

            var message = new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload).Build();
            await client.PublishAsync(message, cancellationToken);

            Assert.Equal(payload, await received.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken));
        }
        finally
        {
            if (client.IsConnected)
            {
                await client.DisconnectAsync(new MqttClientDisconnectOptions(), cancellationToken);
            }
        }
    }
}
