using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using MQTTnet;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace CommunityToolkit.Aspire.MQTTnet.Tests;

public sealed class MQTTnetHealthCheckTests
{
    [Fact]
    public async Task HealthCheck_ReturnsUnhealthyWhenBrokerIsUnavailable()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        // Reserve a local port without listening, so no other server can accept the connection.
        socket.ExclusiveAddressUse = true;
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));

        var port = ((IPEndPoint)socket.LocalEndPoint!).Port;

        using var host = CreateHost(port, useTls: false);
        var entry = await CheckHealthAsync(host, timeout.Token);

        Assert.Equal(HealthStatus.Unhealthy, entry.Status);
        Assert.Contains("is unavailable", entry.Description);
        Assert.False(host.Services.GetRequiredService<IMqttClient>().IsConnected);
    }

    [Fact]
    public async Task HealthCheck_ReturnsUnhealthyWhenAuthenticationFails()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var cancellationToken = timeout.Token;

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        using var host = CreateHost(GetPort(listener), useTls: false, settings =>
        {
            settings.Username = "test-user";
            settings.Password = "invalid-password";
        });

        var check = CheckHealthAsync(host, cancellationToken);

        try
        {
            using var connection = await listener.AcceptTcpClientAsync(cancellationToken);
            using var stream = connection.GetStream();

            var packet = await ReadPacketAsync(stream, cancellationToken);

            Assert.Equal(0x10, packet.Header);
            Assert.Contains("test-user", System.Text.Encoding.UTF8.GetString(packet.Payload));
            Assert.Contains("invalid-password", System.Text.Encoding.UTF8.GetString(packet.Payload));

            // MQTT 5 CONNACK: Bad User Name or Password (0x86), no properties.
            await stream.WriteAsync(new byte[] { 0x20, 0x03, 0x00, 0x86, 0x00 }, cancellationToken);

            var entry = await check.WaitAsync(cancellationToken);

            Assert.Equal(HealthStatus.Unhealthy, entry.Status);
            Assert.Contains("BadUserNameOrPassword", entry.Description);
        }
        finally
        {
            // Finish the outstanding check before disposing the host, even if the test peer fails.
            await timeout.CancelAsync();

            try
            {
                await check;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
        }
    }

    [Fact]
    public async Task HealthCheck_RespectsConfiguredTimeout()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var cancellationToken = timeout.Token;

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        using var host = CreateHost(GetPort(listener), useTls: false, settings =>
        {
            settings.HealthCheckTimeout = TimeSpan.FromSeconds(3);
        });

        var check = CheckHealthAsync(host, cancellationToken);

        try
        {
            using var connection = await listener.AcceptTcpClientAsync(cancellationToken);
            using var stream = connection.GetStream();

            var packet = await ReadPacketAsync(stream, cancellationToken);
            Assert.Equal(0x10, packet.Header);

            // Keep the TCP connection open but never acknowledge the MQTT CONNECT.
            var entry = await check.WaitAsync(cancellationToken);

            Assert.Equal(HealthStatus.Unhealthy, entry.Status);
            Assert.IsAssignableFrom<OperationCanceledException>(entry.Exception);
            Assert.False(timeout.IsCancellationRequested);
        }
        finally
        {
            // Finish the outstanding check before disposing the host, even if the test peer fails.
            await timeout.CancelAsync();

            try
            {
                await check;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
        }
    }

    [Fact]
    public async Task HealthCheck_CanConnectUsingTls()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var cancellationToken = timeout.Token;

        using var certificate = CreateCertificate();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        using var host = CreateHost(GetPort(listener), useTls: true, settings =>
        {
            // Trust only the certificate generated for this test, without changing machine trust.
            settings.ConfigureClientOptions = options => options.WithTlsOptions(tls =>
            {
                tls.WithCertificateValidationHandler(args => args.Certificate?.GetCertHashString() == certificate.GetCertHashString());
            });
        });

        var check = CheckHealthAsync(host, cancellationToken);

        try
        {
            using var connection = await listener.AcceptTcpClientAsync(cancellationToken);
            using var stream = new SslStream(connection.GetStream());

            await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate
            }, cancellationToken);

            Assert.True(stream.IsEncrypted);

            var connect = await ReadPacketAsync(stream, cancellationToken);
            Assert.Equal(0x10, connect.Header);

            // MQTT 5 CONNACK: Success, no session present and no properties.
            await stream.WriteAsync(new byte[] { 0x20, 0x03, 0x00, 0x00, 0x00 }, cancellationToken);

            var disconnect = await ReadPacketAsync(stream, cancellationToken);
            Assert.Equal(0xE0, disconnect.Header);

            var entry = await check.WaitAsync(cancellationToken);

            Assert.Equal(HealthStatus.Healthy, entry.Status);
            Assert.False(host.Services.GetRequiredService<IMqttClient>().IsConnected);
        }
        finally
        {
            // Finish the outstanding check before disposing the host, even if the test peer fails.
            await timeout.CancelAsync();

            try
            {
                await check;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
        }
    }

    /// <summary>
    /// Registers an MQTT client targeting the test's local endpoint using MQTT 5.
    /// </summary>
    private static IHost CreateHost(int port, bool useTls, Action<MQTTnetClientSettings>? configureSettings = null)
    {
        var builder = Host.CreateApplicationBuilder();
        var scheme = useTls ? "mqtts" : "mqtt";

        builder.AddMQTTnetClient("mqtt", settings =>
        {
            settings.Endpoint = new Uri($"{scheme}://127.0.0.1:{port}");
            settings.HealthCheckTimeout = TimeSpan.FromSeconds(10);
            configureSettings?.Invoke(settings);
        });

        return builder.Build();
    }

    /// <summary>
    /// Runs the registered connectivity probe through the standard health check service.
    /// </summary>
    private static async Task<HealthReportEntry> CheckHealthAsync(IHost host, CancellationToken cancellationToken)
    {
        var service = host.Services.GetRequiredService<HealthCheckService>();
        var report = await service.CheckHealthAsync(registration => registration.Name == "MQTTnet", cancellationToken);

        return report.Entries["MQTTnet"];
    }

    /// <summary>
    /// Returns the port assigned by the operating system to the active listener.
    /// </summary>
    private static int GetPort(TcpListener listener)
    {
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>
    /// Reads a complete MQTT packet, including its variable-length remaining length field.
    /// The local test peer only needs to handle small CONNECT and DISCONNECT packets.
    /// </summary>
    private static async Task<(byte Header, byte[] Payload)> ReadPacketAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[1];
        await stream.ReadExactlyAsync(buffer, cancellationToken);

        var header = buffer[0];
        var length = 0;

        for (var shift = 0; shift < 28; shift += 7)
        {
            await stream.ReadExactlyAsync(buffer, cancellationToken);
            length |= (buffer[0] & 0x7F) << shift;

            if ((buffer[0] & 0x80) == 0)
            {
                Assert.InRange(length, 0, 65536);

                var payload = new byte[length];
                await stream.ReadExactlyAsync(payload, cancellationToken);

                return (header, payload);
            }
        }

        throw new InvalidDataException("Invalid MQTT remaining length.");
    }

    /// <summary>
    /// Creates a temporary server certificate for the loopback TLS endpoint.
    /// </summary>
    private static X509Certificate2 CreateCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();

        names.AddIpAddress(IPAddress.Loopback);

        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));

        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));

        // Schannel requires a non-ephemeral private key for server authentication.
        var keyStorageFlags = OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.EphemeralKeySet;

        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pkcs12), null, keyStorageFlags);
    }
}
