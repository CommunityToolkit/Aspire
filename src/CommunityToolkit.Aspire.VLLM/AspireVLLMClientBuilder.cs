using CommunityToolkit.Aspire.VLLM;
using Microsoft.Extensions.DependencyInjection;
using OpenAI;
using OpenTelemetry;
using System.ClientModel;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// A builder for adding Microsoft.Extensions.AI clients that target a vLLM server.
/// </summary>
public sealed class AspireVLLMClientBuilder
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AspireVLLMClientBuilder"/> class.
    /// </summary>
    /// <param name="hostBuilder">The application builder on which clients are registered.</param>
    /// <param name="connectionName">The name of the vLLM connection.</param>
    /// <param name="serviceKey">The key for keyed registrations, or <see langword="null"/> for unkeyed registrations.</param>
    /// <param name="settings">The resolved client settings.</param>
    internal AspireVLLMClientBuilder(IHostApplicationBuilder hostBuilder, string connectionName, object? serviceKey, VLLMClientSettings settings)
    {
        HostBuilder = hostBuilder;
        ConnectionName = connectionName;
        ServiceKey = serviceKey;
        Settings = settings;
    }

    /// <summary>
    /// Gets the <see cref="IHostApplicationBuilder"/> with which services are being registered.
    /// </summary>
    public IHostApplicationBuilder HostBuilder { get; }

    /// <summary>
    /// Gets the name of the connection used to resolve the vLLM endpoint.
    /// </summary>
    public string ConnectionName { get; }

    /// <summary>
    /// Gets the service key used for keyed registrations, or <see langword="null"/> for unkeyed registrations.
    /// </summary>
    public object? ServiceKey { get; }

    /// <summary>
    /// Gets the resolved settings for the vLLM client.
    /// </summary>
    public VLLMClientSettings Settings { get; }

    /// <summary>
    /// Gets a flag indicating whether OpenTelemetry tracing is disabled.
    /// </summary>
    public bool DisableTracing => Settings.DisableTracing;

    /// <summary>
    /// The OpenTelemetry source name used by Microsoft.Extensions.AI telemetry clients.
    /// </summary>
    internal const string MeaiTelemetrySourceName = "Experimental.Microsoft.Extensions.AI";

    /// <summary>
    /// Resolves the served model name from <paramref name="modelId"/> or <see cref="VLLMClientSettings.Model"/>.
    /// </summary>
    /// <param name="modelId">The model name passed to the registration method, if any.</param>
    /// <param name="methodName">The registration method name, used in the error message.</param>
    /// <returns>The served model name.</returns>
    /// <exception cref="InvalidOperationException">Thrown when no model name is configured.</exception>
    internal string ResolveModel(string? modelId, string methodName) =>
        modelId ?? Settings.Model
            ?? throw new InvalidOperationException(
                $"A vLLM served model name is required. Provide it with {methodName}(modelId), {nameof(VLLMClientSettings)}.{nameof(VLLMClientSettings.Model)}, " +
                $"the '{AspireVLLMExtensions.DefaultConfigSectionName}:{ConnectionName}:Model' configuration value, or the 'Model' connection string value.");

    /// <summary>
    /// Creates an <see cref="OpenAIClient"/> for the vLLM <c>/v1</c> endpoint, using a placeholder API key when none is configured
    /// and applying <see cref="VLLMClientSettings.NetworkTimeout"/> when set.
    /// </summary>
    /// <returns>An OpenAI client that targets the vLLM server.</returns>
    internal OpenAIClient CreateOpenAIClient()
    {
        var apiKey = string.IsNullOrEmpty(Settings.Key) ? VLLMClientSettings.PlaceholderApiKey : Settings.Key;
        var endpoint = new Uri($"{Settings.Endpoint!.AbsoluteUri.TrimEnd('/')}/v1");

        var options = new OpenAIClientOptions { Endpoint = endpoint };
        if (Settings.NetworkTimeout is { } networkTimeout)
        {
            options.NetworkTimeout = networkTimeout;
        }

        return new OpenAIClient(new ApiKeyCredential(apiKey), options);
    }

    /// <summary>
    /// Adds the Microsoft.Extensions.AI tracing source unless tracing is disabled.
    /// </summary>
    internal void AddTelemetrySource()
    {
        if (DisableTracing)
        {
            return;
        }

        HostBuilder.Services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddSource(MeaiTelemetrySourceName));
    }
}
