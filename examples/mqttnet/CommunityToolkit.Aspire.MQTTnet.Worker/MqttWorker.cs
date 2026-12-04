using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MQTTnet;
using System.Text;

/// <summary>
/// Demonstrates an MQTT publish/subscribe round trip using the injected client and connection options.
/// </summary>
internal sealed class MqttWorker(IMqttClient client, MqttClientOptions options, ILogger<MqttWorker> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var topic = $"aspire/mqttnet/example/{Guid.NewGuid():N}";
        const string payload = "Hello from an Aspire MQTTnet worker!";

        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        client.ApplicationMessageReceivedAsync += args =>
        {
            if (args.ApplicationMessage.Topic == topic)
            {
                received.TrySetResult(Encoding.UTF8.GetString(args.ApplicationMessage.Payload));
            }

            return Task.CompletedTask;
        };

        try
        {
            var result = await client.ConnectAsync(options, stoppingToken);

            if (result.ResultCode != MqttClientConnectResultCode.Success)
            {
                throw new InvalidOperationException($"MQTT connection rejected: {result.ResultCode}.");
            }

            var subscription = new MqttClientSubscribeOptionsBuilder()
                .WithTopicFilter(topic)
                .Build();

            await client.SubscribeAsync(subscription, stoppingToken);

            var message = new MqttApplicationMessageBuilder()
                .WithTopic(topic)
                .WithPayload(payload)
                .Build();

            await client.PublishAsync(message, stoppingToken);
            logger.LogInformation("Published MQTT message to {Topic}", topic);

            var receivedPayload = await received.Task.WaitAsync(TimeSpan.FromSeconds(30), stoppingToken);

            if (receivedPayload != payload)
            {
                throw new InvalidOperationException("The MQTT round trip returned an unexpected payload.");
            }

            logger.LogInformation("Received MQTT message on {Topic}: {Payload}", topic, receivedPayload);

            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown.
        }
        finally
        {
            if (client.IsConnected)
            {
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await client.DisconnectAsync(new MqttClientDisconnectOptions(), timeout.Token);
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "MQTT disconnect failed during shutdown.");
                }
            }
        }
    }
}
