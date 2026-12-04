using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace CommunityToolkit.Aspire.VLLM.Tests;

public class AddVLLMClientTests
{
    private const string ConnectionName = "vllm";
    private const string Endpoint = "http://localhost:8000";
    private const string Model = "Qwen/Qwen3-0.6B";
    private const string EmbeddingModel = "Qwen/Qwen3-Embedding-0.6B";

    [Fact]
    public void AddChatClientRegistersResolvableChatClient()
    {
        var builder = CreateBuilder();
        builder.AddVLLMClient(ConnectionName, s => s.Model = Model).AddChatClient();

        using var host = builder.Build();

        Assert.NotNull(host.Services.GetRequiredService<IChatClient>());
    }

    [Fact]
    public void AddChatClientAppendsV1AndUsesServedModel()
    {
        var builder = CreateBuilder();
        builder.AddVLLMClient(ConnectionName, s =>
        {
            s.Model = Model;
            s.DisableTracing = true;
        }).AddChatClient();

        using var host = builder.Build();
        var metadata = host.Services.GetRequiredService<IChatClient>().GetService<ChatClientMetadata>();

        Assert.NotNull(metadata);
        Assert.Equal($"{Endpoint}/v1", metadata.ProviderUri!.AbsoluteUri.TrimEnd('/'));
        Assert.Equal(Model, metadata.DefaultModelId);
    }

    [Fact]
    public void AddChatClientModelIdOverridesSettings()
    {
        var builder = CreateBuilder(connectionString: $"{Endpoint};Model=from-connection");
        builder.AddVLLMClient(ConnectionName, s =>
        {
            s.Model = "from-settings";
            s.DisableTracing = true;
        }).AddChatClient("from-argument");

        using var host = builder.Build();
        var metadata = host.Services.GetRequiredService<IChatClient>().GetService<ChatClientMetadata>();

        Assert.Equal("from-argument", metadata?.DefaultModelId);
    }

    [Fact]
    public void AddChatClientWithoutModelThrowsOnResolve()
    {
        var builder = CreateBuilder();
        builder.AddVLLMClient(ConnectionName).AddChatClient();

        using var host = builder.Build();

        var exception = Assert.Throws<InvalidOperationException>(() => host.Services.GetRequiredService<IChatClient>());
        Assert.Contains("Model", exception.Message);
        Assert.Contains("connection string", exception.Message);
    }

    [Fact]
    public void AddChatClientWithoutApiKeyUsesPlaceholder()
    {
        var builder = CreateBuilder();
        var clientBuilder = builder.AddVLLMClient(ConnectionName, s => s.Model = Model);
        clientBuilder.AddChatClient();

        using var host = builder.Build();

        Assert.Null(clientBuilder.Settings.Key);
        Assert.Null(Record.Exception(() => host.Services.GetRequiredService<IChatClient>()));
    }

    [Fact]
    public void AddVLLMClientResolvesEndpointFromConnectionString()
    {
        var builder = CreateBuilder();
        var clientBuilder = builder.AddVLLMClient(ConnectionName);

        Assert.Equal(new Uri(Endpoint), clientBuilder.Settings.Endpoint);
        Assert.Equal(ConnectionName, clientBuilder.ConnectionName);
        Assert.Null(clientBuilder.ServiceKey);
    }

    [Fact]
    public void AddChatClientUsesModelFromConnectionString()
    {
        var builder = CreateBuilder(connectionString: $"{Endpoint};Model={Model}");
        builder.AddVLLMClient(ConnectionName, s => s.DisableTracing = true).AddChatClient();

        using var host = builder.Build();
        var metadata = host.Services.GetRequiredService<IChatClient>().GetService<ChatClientMetadata>();

        Assert.Equal(Model, metadata?.DefaultModelId);
    }

    [Fact]
    public void AddKeyedChatClientUsesModelFromConnectionString()
    {
        var builder = CreateBuilder(connectionString: $"{Endpoint};Model={Model}");
        builder.AddKeyedVLLMClient("chat", ConnectionName, s => s.DisableTracing = true).AddKeyedChatClient();

        using var host = builder.Build();
        var metadata = host.Services.GetRequiredKeyedService<IChatClient>("chat").GetService<ChatClientMetadata>();

        Assert.Equal(Model, metadata?.DefaultModelId);
    }

    [Fact]
    public void AddKeyedChatClientModelIdOverridesSettingsAndConnectionString()
    {
        var builder = CreateBuilder(connectionString: $"{Endpoint};Model=from-connection");
        builder.AddKeyedVLLMClient("chat", ConnectionName, s =>
        {
            s.Model = "from-settings";
            s.DisableTracing = true;
        }).AddKeyedChatClient("from-argument");

        using var host = builder.Build();
        var metadata = host.Services.GetRequiredKeyedService<IChatClient>("chat").GetService<ChatClientMetadata>();

        Assert.Equal("from-argument", metadata?.DefaultModelId);
    }

    [Fact]
    public void ConfiguredModelOverridesConnectionStringForDefaultAndKeyedClients()
    {
        var builder = CreateBuilder(new Dictionary<string, string?>
        {
            ["Aspire:VLLM:Model"] = "shared-model",
            [$"Aspire:VLLM:{ConnectionName}:Model"] = "connection-model",
        }, connectionString: $"{Endpoint};Model=from-connection-string");

        var defaultClient = builder.AddVLLMClient(ConnectionName);
        var keyedClient = builder.AddKeyedVLLMClient("chat", ConnectionName);

        Assert.Equal("connection-model", defaultClient.Settings.Model);
        Assert.Equal("connection-model", keyedClient.Settings.Model);
    }

    [Fact]
    public void AddVLLMClientBindsSettingsFromConfiguration()
    {
        var builder = CreateBuilder(new Dictionary<string, string?>
        {
            ["Aspire:VLLM:DisableTracing"] = "true",
            [$"Aspire:VLLM:{ConnectionName}:Model"] = Model,
            [$"Aspire:VLLM:{ConnectionName}:Key"] = "from-config",
        }, connectionString: $"{Endpoint};Model=from-connection");

        var clientBuilder = builder.AddVLLMClient(ConnectionName);

        Assert.Equal(Model, clientBuilder.Settings.Model);
        Assert.Equal("from-config", clientBuilder.Settings.Key);
        Assert.True(clientBuilder.Settings.DisableTracing);
        Assert.True(clientBuilder.DisableTracing);
    }

    [Fact]
    public void AddVLLMClientBindsNetworkTimeoutFromConfiguration()
    {
        var builder = CreateBuilder(new Dictionary<string, string?>
        {
            [$"Aspire:VLLM:{ConnectionName}:NetworkTimeout"] = "00:05:00",
        });

        var clientBuilder = builder.AddVLLMClient(ConnectionName);

        Assert.Equal(TimeSpan.FromMinutes(5), clientBuilder.Settings.NetworkTimeout);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NetworkTimeoutAppliesToChatAndEmbeddingRequests(bool embeddings)
    {
        // A server that accepts connections but never responds. Without the setting, each attempt waits 100 seconds.
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var accepted = new List<System.Net.Sockets.TcpClient>();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try { accepted.Add(await listener.AcceptTcpClientAsync()); }
                catch { return; }
            }
        }, TestContext.Current.CancellationToken);

        var builder = CreateBuilder(connectionString: $"http://127.0.0.1:{port}");
        var clientBuilder = builder.AddVLLMClient(ConnectionName, s =>
        {
            s.Model = Model;
            s.DisableTracing = true;
            s.NetworkTimeout = TimeSpan.FromMilliseconds(200);
        });
        if (embeddings)
        {
            clientBuilder.AddEmbeddingGenerator();
        }
        else
        {
            clientBuilder.AddChatClient();
        }

        using var host = builder.Build();
        Func<Task> request = embeddings
            ? () => host.Services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>().GenerateAsync(["hi"], cancellationToken: TestContext.Current.CancellationToken)
            : () => host.Services.GetRequiredService<IChatClient>().GetResponseAsync("hi", cancellationToken: TestContext.Current.CancellationToken);

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var exception = await Assert.ThrowsAnyAsync<Exception>(request);
        stopwatch.Stop();

        Assert.Contains("timeout", exception.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(60), $"Request took {stopwatch.Elapsed}.");

        listener.Stop();
        accepted.ForEach(c => c.Dispose());
    }

    [Fact]
    public void AddVLLMClientConfigureCallbackOverridesConfiguration()
    {
        var builder = CreateBuilder(new Dictionary<string, string?>
        {
            [$"Aspire:VLLM:{ConnectionName}:Model"] = "from-config",
        }, connectionString: $"{Endpoint};Model=from-connection");

        var clientBuilder = builder.AddVLLMClient(ConnectionName, s => s.Model = "from-callback");

        Assert.Equal("from-callback", clientBuilder.Settings.Model);
    }

    [Fact]
    public void AddVLLMClientMissingEndpointThrows()
    {
        var builder = CreateBuilder(connectionString: null);

        var exception = Assert.Throws<InvalidOperationException>(() => builder.AddVLLMClient(ConnectionName));

        Assert.Contains(ConnectionName, exception.Message);
    }

    [Fact]
    public void AddVLLMClientRegistersHealthCheckByDefault()
    {
        var builder = CreateBuilder();
        builder.AddVLLMClient(ConnectionName, s => s.HealthCheckTimeout = 1500);

        using var host = builder.Build();

        var registration = Assert.Single(GetHealthCheckRegistrations(host), r => r.Name == "VLLM");
        Assert.Equal(TimeSpan.FromMilliseconds(1500), registration.Timeout);
    }

    [Fact]
    public void AddVLLMClientDisableHealthChecksSkipsRegistration()
    {
        var builder = CreateBuilder();
        builder.AddVLLMClient(ConnectionName, s => s.DisableHealthChecks = true);

        using var host = builder.Build();

        Assert.DoesNotContain(GetHealthCheckRegistrations(host), r => r.Name == "VLLM");
    }

    [Fact]
    public void AddKeyedVLLMClientRegistersKeyedChatClientAndHealthCheck()
    {
        var builder = CreateBuilder();
        builder.AddKeyedVLLMClient(ConnectionName, s => s.Model = Model).AddKeyedChatClient();

        using var host = builder.Build();

        Assert.NotNull(host.Services.GetRequiredKeyedService<IChatClient>(ConnectionName));
        Assert.Null(host.Services.GetService<IChatClient>());
        Assert.Contains(GetHealthCheckRegistrations(host), r => r.Name == $"VLLM_{ConnectionName}");
    }

    [Fact]
    public void AddKeyedVLLMClientWithServiceKeyUsesServiceKey()
    {
        var builder = CreateBuilder();
        var clientBuilder = builder.AddKeyedVLLMClient("chat", ConnectionName, s => s.Model = Model);
        clientBuilder.AddKeyedChatClient();

        using var host = builder.Build();

        Assert.Equal("chat", clientBuilder.ServiceKey);
        Assert.NotNull(host.Services.GetRequiredKeyedService<IChatClient>("chat"));
    }

    [Fact]
    public async Task KeyedVLLMClientsWithSameConnectionNameRegisterIndependentHealthChecks()
    {
        var builder = CreateBuilder();
        builder.AddKeyedVLLMClient("first", ConnectionName, s => s.Endpoint = new Uri("http://first"));
        builder.AddKeyedVLLMClient("second", ConnectionName, s => s.Endpoint = new Uri("http://second"));
        ConfigureHealthCheckHandler(builder);

        using var host = builder.Build();

        var report = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, report.Entries.Count);
        Assert.Equal(HealthStatus.Healthy, report.Entries["VLLM_first"].Status);
        Assert.Equal(HealthStatus.Unhealthy, report.Entries["VLLM_second"].Status);
    }

    [Theory]
    [InlineData("same", "SAME")]
    [InlineData("1", 1)]
    public async Task DistinctServiceKeysWithCollidingNamesHaveIndependentHealthChecks(object firstKey, object secondKey)
    {
        var builder = CreateBuilder();
        builder.AddKeyedVLLMClient(firstKey, ConnectionName, s => s.Endpoint = new Uri("http://first"));
        builder.AddKeyedVLLMClient(secondKey, ConnectionName, s => s.Endpoint = new Uri("http://second"));
        builder.AddKeyedVLLMClient(firstKey, ConnectionName, s => s.Endpoint = new Uri("http://first"));
        ConfigureHealthCheckHandler(builder);

        using var host = builder.Build();

        var report = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, report.Entries.Count);
        Assert.Single(report.Entries.Values, entry => entry.Status == HealthStatus.Healthy);
        Assert.Single(report.Entries.Values, entry => entry.Status == HealthStatus.Unhealthy);
    }

    [Fact]
    public async Task ServiceKeyMatchingGeneratedSuffixHasIndependentHealthCheck()
    {
        var builder = CreateBuilder();
        builder.AddKeyedVLLMClient("first", ConnectionName, s => s.Endpoint = new Uri("http://first"));
        builder.AddKeyedVLLMClient("FIRST", ConnectionName, s => s.Endpoint = new Uri("http://second"));
        builder.AddKeyedVLLMClient("FIRST_2", ConnectionName, s => s.Endpoint = new Uri("http://third"));
        ConfigureHealthCheckHandler(builder);

        using var host = builder.Build();

        var report = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);
        Assert.Equal(3, report.Entries.Count);
        Assert.Equal(2, report.Entries.Values.Count(entry => entry.Status == HealthStatus.Healthy));
        Assert.Single(report.Entries.Values, entry => entry.Status == HealthStatus.Unhealthy);
    }

    [Fact]
    public void AddKeyedChatClientOnNonKeyedClientThrows()
    {
        var builder = CreateBuilder();
        var clientBuilder = builder.AddVLLMClient(ConnectionName, s => s.Model = Model);

        Assert.Throws<InvalidOperationException>(() => clientBuilder.AddKeyedChatClient());
    }

    [Fact]
    public void AddEmbeddingGeneratorAppendsV1AndUsesServedModel()
    {
        var builder = CreateBuilder(connectionString: $"{Endpoint};Model={EmbeddingModel}");
        builder.AddVLLMClient(ConnectionName).AddEmbeddingGenerator();

        using var host = builder.Build();
        var generator = host.Services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();
        var metadata = generator.GetService<EmbeddingGeneratorMetadata>();

        Assert.NotNull(generator.GetService<OpenTelemetryEmbeddingGenerator<string, Embedding<float>>>());
        Assert.NotNull(metadata);
        Assert.Equal($"{Endpoint}/v1", metadata.ProviderUri!.AbsoluteUri.TrimEnd('/'));
        Assert.Equal(EmbeddingModel, metadata.DefaultModelId);
    }

    [Fact]
    public void AddEmbeddingGeneratorModelIdOverridesSettings()
    {
        var builder = CreateBuilder(connectionString: $"{Endpoint};Model=from-connection");
        builder.AddVLLMClient(ConnectionName, s =>
        {
            s.Model = "from-settings";
            s.DisableTracing = true;
        }).AddEmbeddingGenerator("from-argument");

        using var host = builder.Build();
        var generator = host.Services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();

        Assert.Null(generator.GetService<OpenTelemetryEmbeddingGenerator<string, Embedding<float>>>());
        Assert.Equal("from-argument", generator.GetService<EmbeddingGeneratorMetadata>()?.DefaultModelId);
    }

    [Fact]
    public void AddEmbeddingGeneratorWithoutModelThrowsOnResolve()
    {
        var builder = CreateBuilder();
        builder.AddVLLMClient(ConnectionName).AddEmbeddingGenerator();

        using var host = builder.Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => host.Services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>());
        Assert.Contains("AddEmbeddingGenerator(modelId)", exception.Message);
    }

    [Fact]
    public void AddKeyedEmbeddingGeneratorRegistersKeyedGenerator()
    {
        var builder = CreateBuilder(connectionString: $"{Endpoint};Model={EmbeddingModel}");
        builder.AddKeyedVLLMClient("embeddings", ConnectionName).AddKeyedEmbeddingGenerator();

        using var host = builder.Build();
        var generator = host.Services.GetRequiredKeyedService<IEmbeddingGenerator<string, Embedding<float>>>("embeddings");

        Assert.Equal(EmbeddingModel, generator.GetService<EmbeddingGeneratorMetadata>()?.DefaultModelId);
        Assert.Null(host.Services.GetService<IEmbeddingGenerator<string, Embedding<float>>>());
    }

    [Fact]
    public void AddKeyedEmbeddingGeneratorOnNonKeyedClientThrows()
    {
        var builder = CreateBuilder();
        var clientBuilder = builder.AddVLLMClient(ConnectionName, s => s.Model = EmbeddingModel);

        Assert.Throws<InvalidOperationException>(() => clientBuilder.AddKeyedEmbeddingGenerator());
    }

    [Fact]
    public void ChatClientAndEmbeddingGeneratorCanUseDifferentConnections()
    {
        var builder = CreateBuilder(new Dictionary<string, string?>
        {
            ["ConnectionStrings:embeddings"] = $"Endpoint=http://localhost:8001;Model={EmbeddingModel}",
        }, connectionString: $"{Endpoint};Model={Model}");
        builder.AddKeyedVLLMClient(ConnectionName).AddChatClient();
        builder.AddKeyedVLLMClient("embeddings").AddEmbeddingGenerator();

        using var host = builder.Build();

        Assert.Equal(Model, host.Services.GetRequiredService<IChatClient>().GetService<ChatClientMetadata>()?.DefaultModelId);
        var metadata = host.Services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>().GetService<EmbeddingGeneratorMetadata>();
        Assert.Equal(EmbeddingModel, metadata?.DefaultModelId);
        Assert.Equal("http://localhost:8001/v1", metadata?.ProviderUri?.AbsoluteUri.TrimEnd('/'));

        var healthChecks = host.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;
        Assert.Equal(2, healthChecks.Count);
    }

    [Fact]
    public async Task AddEmbeddingGeneratorCallsVLLMEmbeddingsEndpoint()
    {
        using var server = new StubEmbeddingsServer();
        var builder = CreateBuilder(connectionString: $"{server.Endpoint};Model={EmbeddingModel}");
        builder.AddVLLMClient(ConnectionName, s => s.DisableTracing = true).AddEmbeddingGenerator();

        using var host = builder.Build();
        var generator = host.Services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();

        var embeddings = await generator.GenerateAsync(["hello"], cancellationToken: TestContext.Current.CancellationToken);

        var embedding = Assert.Single(embeddings);
        Assert.Equal([0.25f, -0.5f, 1f], embedding.Vector.ToArray());
        var request = await server.Request;
        Assert.Equal("/v1/embeddings", request.Path);
        Assert.Equal($"Bearer {VLLMClientSettings.PlaceholderApiKey}", request.Authorization);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal(EmbeddingModel, body.RootElement.GetProperty("model").GetString());
    }

    private static HostApplicationBuilder CreateBuilder(
        Dictionary<string, string?>? config = null,
        string? connectionString = Endpoint)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());

        var values = new Dictionary<string, string?>(config ?? []);
        if (connectionString is not null)
        {
            values[$"ConnectionStrings:{ConnectionName}"] = $"Endpoint={connectionString}";
        }

        builder.Configuration.AddInMemoryCollection(values);
        return builder;
    }

    private static ICollection<HealthCheckRegistration> GetHealthCheckRegistrations(IHost host) =>
        host.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;

    private static void ConfigureHealthCheckHandler(HostApplicationBuilder builder) =>
        builder.Services.AddHttpClient($"{ConnectionName}_vllm_healthcheck")
            .ConfigurePrimaryHttpMessageHandler(() => new HealthCheckHandler());

    private sealed record CapturedRequest(string Path, string? Authorization, string Body);

    private sealed class StubEmbeddingsServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly TaskCompletionSource<CapturedRequest> _request = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public StubEmbeddingsServer()
        {
            var port = GetFreePort();
            Endpoint = $"http://localhost:{port}";
            _listener.Prefixes.Add($"{Endpoint}/");
            _listener.Start();
            _ = HandleAsync();
        }

        public string Endpoint { get; }

        public Task<CapturedRequest> Request => _request.Task;

        public void Dispose() => _listener.Close();

        private async Task HandleAsync()
        {
            try
            {
                var context = await _listener.GetContextAsync();
                using var reader = new StreamReader(context.Request.InputStream);
                var body = await reader.ReadToEndAsync();
                _request.TrySetResult(new(context.Request.Url!.AbsolutePath, context.Request.Headers["Authorization"], body));

                var response = Encoding.UTF8.GetBytes(
                    $$$"""{"object":"list","data":[{"object":"embedding","index":0,"embedding":[0.25,-0.5,1.0]}],"model":"{{{EmbeddingModel}}}","usage":{"prompt_tokens":1,"total_tokens":1}}""");
                context.Response.ContentType = "application/json";
                context.Response.ContentLength64 = response.Length;
                await context.Response.OutputStream.WriteAsync(response);
                context.Response.Close();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                _request.TrySetException(ex);
            }
        }

        private static int GetFreePort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
    }

    private sealed class HealthCheckHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var statusCode = request.RequestUri?.AbsoluteUri switch
            {
                "http://first/health" => HttpStatusCode.OK,
                "http://second/health" => HttpStatusCode.ServiceUnavailable,
                "http://third/health" => HttpStatusCode.OK,
                _ => throw new InvalidOperationException($"Unexpected health check URI: {request.RequestUri}"),
            };

            return Task.FromResult(new HttpResponseMessage(statusCode));
        }
    }
}
