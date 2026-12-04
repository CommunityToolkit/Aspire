using CommunityToolkit.Aspire.VLLM;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Extension methods for registering an <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/> backed by a vLLM server.
/// </summary>
public static class AspireVLLMEmbeddingGeneratorExtensions
{
    /// <summary>
    /// Registers a singleton <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/> that targets the vLLM OpenAI-compatible embeddings API.
    /// </summary>
    /// <param name="builder">An <see cref="AspireVLLMClientBuilder" />.</param>
    /// <param name="modelId">The served embedding model name to use. Defaults to <see cref="VLLMClientSettings.Model"/>.</param>
    /// <returns>An <see cref="EmbeddingGeneratorBuilder{TInput, TEmbedding}"/> that can be used to build a pipeline around the inner generator.</returns>
    /// <remarks>The vLLM server must serve an embedding (pooling) model.</remarks>
    /// <exception cref="InvalidOperationException">Thrown when the embedding generator is resolved and no model name was provided.</exception>
    public static EmbeddingGeneratorBuilder<string, Embedding<float>> AddEmbeddingGenerator(this AspireVLLMClientBuilder builder, string? modelId = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddTelemetrySource();

        return builder.HostBuilder.Services.AddEmbeddingGenerator(
            services => CreateInnerEmbeddingGenerator(services, builder, modelId, nameof(AddEmbeddingGenerator)));
    }

    /// <summary>
    /// Registers a keyed singleton <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/> that targets the vLLM OpenAI-compatible embeddings API,
    /// using the service key of the <paramref name="builder"/>.
    /// </summary>
    /// <param name="builder">An <see cref="AspireVLLMClientBuilder" /> created by <c>AddKeyedVLLMClient</c>.</param>
    /// <param name="modelId">The served embedding model name to use. Defaults to <see cref="VLLMClientSettings.Model"/>.</param>
    /// <returns>An <see cref="EmbeddingGeneratorBuilder{TInput, TEmbedding}"/> that can be used to build a pipeline around the inner generator.</returns>
    /// <remarks>The vLLM server must serve an embedding (pooling) model.</remarks>
    /// <exception cref="InvalidOperationException">Thrown when the builder was not created with a service key.</exception>
    public static EmbeddingGeneratorBuilder<string, Embedding<float>> AddKeyedEmbeddingGenerator(this AspireVLLMClientBuilder builder, string? modelId = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (builder.ServiceKey is null)
        {
            throw new InvalidOperationException(
                $"{nameof(AddKeyedEmbeddingGenerator)} requires a keyed vLLM client. Register the client with {nameof(AspireVLLMExtensions.AddKeyedVLLMClient)}.");
        }

        builder.AddTelemetrySource();

        return builder.HostBuilder.Services.AddKeyedEmbeddingGenerator(
            builder.ServiceKey,
            services => CreateInnerEmbeddingGenerator(services, builder, modelId, nameof(AddKeyedEmbeddingGenerator)));
    }

    /// <summary>
    /// Creates the OpenAI-compatible embedding generator and wraps it in a telemetry generator if tracing is enabled.
    /// This doesn't use <c>UseOpenTelemetry()</c> so that the telemetry generator stays innermost in the pipeline.
    /// </summary>
    private static IEmbeddingGenerator<string, Embedding<float>> CreateInnerEmbeddingGenerator(
        IServiceProvider services, AspireVLLMClientBuilder builder, string? modelId, string methodName)
    {
        var model = builder.ResolveModel(modelId, methodName);

        var generator = builder.CreateOpenAIClient()
            .GetEmbeddingClient(model)
            .AsIEmbeddingGenerator();

        if (builder.DisableTracing)
        {
            return generator;
        }

        var loggerFactory = services.GetService<ILoggerFactory>();
        return new OpenTelemetryEmbeddingGenerator<string, Embedding<float>>(
            generator,
            loggerFactory?.CreateLogger(typeof(OpenTelemetryEmbeddingGenerator<string, Embedding<float>>)),
            AspireVLLMClientBuilder.MeaiTelemetrySourceName)
        {
            EnableSensitiveData = builder.Settings.EnableSensitiveTelemetryData,
        };
    }
}
