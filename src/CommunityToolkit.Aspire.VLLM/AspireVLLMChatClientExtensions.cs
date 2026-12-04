using CommunityToolkit.Aspire.VLLM;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Extension methods for registering an <see cref="IChatClient"/> backed by a vLLM server.
/// </summary>
public static class AspireVLLMChatClientExtensions
{
    /// <summary>
    /// Registers a singleton <see cref="IChatClient"/> that targets the vLLM OpenAI-compatible API.
    /// </summary>
    /// <param name="builder">An <see cref="AspireVLLMClientBuilder" />.</param>
    /// <param name="modelId">The served model name to use. Defaults to <see cref="VLLMClientSettings.Model"/>.</param>
    /// <returns>A <see cref="ChatClientBuilder"/> that can be used to build a pipeline around the inner <see cref="IChatClient"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the chat client is resolved and no model name was provided.</exception>
    public static ChatClientBuilder AddChatClient(this AspireVLLMClientBuilder builder, string? modelId = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddTelemetrySource();

        return builder.HostBuilder.Services.AddChatClient(
            services => CreateInnerChatClient(services, builder, modelId));
    }

    /// <summary>
    /// Registers a keyed singleton <see cref="IChatClient"/> that targets the vLLM OpenAI-compatible API,
    /// using the service key of the <paramref name="builder"/>.
    /// </summary>
    /// <param name="builder">An <see cref="AspireVLLMClientBuilder" /> created by <c>AddKeyedVLLMClient</c>.</param>
    /// <param name="modelId">The served model name to use. Defaults to <see cref="VLLMClientSettings.Model"/>.</param>
    /// <returns>A <see cref="ChatClientBuilder"/> that can be used to build a pipeline around the inner <see cref="IChatClient"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the builder was not created with a service key.</exception>
    public static ChatClientBuilder AddKeyedChatClient(this AspireVLLMClientBuilder builder, string? modelId = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (builder.ServiceKey is null)
        {
            throw new InvalidOperationException(
                $"{nameof(AddKeyedChatClient)} requires a keyed vLLM client. Register the client with {nameof(AspireVLLMExtensions.AddKeyedVLLMClient)}.");
        }

        builder.AddTelemetrySource();

        return builder.HostBuilder.Services.AddKeyedChatClient(
            builder.ServiceKey,
            services => CreateInnerChatClient(services, builder, modelId));
    }

    /// <summary>
    /// Creates the OpenAI-compatible chat client and wraps it in a telemetry client if tracing is enabled.
    /// This doesn't use <c>UseOpenTelemetry()</c> so that the telemetry client stays innermost in the pipeline.
    /// </summary>
    private static IChatClient CreateInnerChatClient(IServiceProvider services, AspireVLLMClientBuilder builder, string? modelId)
    {
        var model = builder.ResolveModel(modelId, nameof(AddChatClient));

        IChatClient chatClient = builder.CreateOpenAIClient()
            .GetChatClient(model)
            .AsIChatClient();

        if (builder.DisableTracing)
        {
            return chatClient;
        }

        var loggerFactory = services.GetService<ILoggerFactory>();
        return new OpenTelemetryChatClient(chatClient, loggerFactory?.CreateLogger(typeof(OpenTelemetryChatClient)), AspireVLLMClientBuilder.MeaiTelemetrySourceName)
        {
            EnableSensitiveData = builder.Settings.EnableSensitiveTelemetryData,
        };
    }
}
