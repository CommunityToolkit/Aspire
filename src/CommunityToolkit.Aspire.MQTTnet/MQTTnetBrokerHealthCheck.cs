using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using MQTTnet;

namespace CommunityToolkit.Aspire.MQTTnet;

/// <summary>
/// Checks whether the broker accepts MQTT connections independently of the application's client.
/// </summary>
internal sealed class MQTTnetBrokerHealthCheck(MQTTnetClientSettings settings, string connectionName, ILogger<MQTTnetBrokerHealthCheck> logger) : IHealthCheck
{
    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            using var client = new MqttClientFactory().CreateMqttClient();

            var options = MQTTnetClientOptionsFactory.Create(settings, connectionName, healthProbe: true);
            var result = await client.ConnectAsync(options, cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            if (result.ResultCode != MqttClientConnectResultCode.Success)
            {
                return HealthCheckResult.Unhealthy($"MQTT broker '{connectionName}' rejected the connection: {result.ResultCode}.");
            }

            try
            {
                await client.DisconnectAsync(new MqttClientDisconnectOptions(), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                cancellationToken.ThrowIfCancellationRequested();
                logger.LogDebug(ex, "MQTT health check for '{ConnectionName}' connected successfully, but graceful disconnect failed.", connectionName);
            }

            cancellationToken.ThrowIfCancellationRequested();

            return HealthCheckResult.Healthy();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // MQTTnet can surface cancellation as a transport or communication exception.
            cancellationToken.ThrowIfCancellationRequested();

            logger.LogDebug(ex, "MQTT broker '{ConnectionName}' health check failed.", connectionName);
            return HealthCheckResult.Unhealthy($"MQTT broker '{connectionName}' is unavailable.");
        }
    }
}
