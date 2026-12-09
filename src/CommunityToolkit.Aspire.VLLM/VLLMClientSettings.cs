using System.Data.Common;

namespace CommunityToolkit.Aspire.VLLM;

/// <summary>
/// Provides the client configuration settings for connecting to a vLLM OpenAI-compatible inference server.
/// </summary>
public sealed class VLLMClientSettings
{
    /// <summary>
    /// A non-secret placeholder required by the OpenAI client when vLLM authentication is not configured.
    /// </summary>
    internal const string PlaceholderApiKey = "not-used";

    /// <summary>
    /// Gets or sets the base endpoint of the vLLM server, for example <c>http://localhost:8000</c>.
    /// The <c>/v1</c> OpenAI base path is appended automatically.
    /// </summary>
    public Uri? Endpoint { get; set; }

    /// <summary>
    /// Gets or sets the API key. This is only required when the vLLM server was started with <c>--api-key</c>.
    /// </summary>
    public string? Key { get; set; }

    /// <summary>
    /// Gets or sets the served model name to use for chat and embedding requests.
    /// </summary>
    /// <remarks>A configured value takes precedence over the model in the connection string.</remarks>
    public string? Model { get; set; }

    /// <summary>
    /// Gets or sets a boolean value that indicates whether the vLLM health check is disabled or not.
    /// </summary>
    /// <value>
    /// The default value is <see langword="false"/>.
    /// </value>
    public bool DisableHealthChecks { get; set; }

    /// <summary>
    /// Gets or sets a integer value that indicates the vLLM health check timeout in milliseconds.
    /// </summary>
    public int? HealthCheckTimeout { get; set; }

    /// <summary>
    /// Gets or sets the timeout for each request to the vLLM server.
    /// </summary>
    /// <remarks>
    /// When <see langword="null"/>, the OpenAI client default of 100 seconds is used. Self-hosted models can take longer than that
    /// to answer, for example on CPU, for long generations, or while a server scaled to zero is starting.
    /// </remarks>
    public TimeSpan? NetworkTimeout { get; set; }

    /// <summary>
    /// Gets or sets a boolean value that indicates whether the OpenTelemetry tracing is disabled or not.
    /// </summary>
    /// <value>
    /// The default value is <see langword="false"/>.
    /// </value>
    public bool DisableTracing { get; set; }

    /// <summary>
    /// Gets or sets a boolean value that indicates whether prompts and responses are included in telemetry.
    /// </summary>
    /// <value>
    /// The default value is <see langword="false"/>.
    /// </value>
    public bool EnableSensitiveTelemetryData { get; set; }

    /// <summary>
    /// Applies a base HTTP URI or the endpoint, key, and model values from a connection string.
    /// </summary>
    /// <remarks>An existing configured model is not replaced.</remarks>
    /// <param name="connectionString">The connection string, or <see langword="null"/> to leave the settings unchanged.</param>
    internal void ParseConnectionString(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        if (Uri.TryCreate(connectionString, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            Endpoint = uri;
            return;
        }

        var connectionBuilder = new DbConnectionStringBuilder { ConnectionString = connectionString };

        if (connectionBuilder.TryGetValue("Endpoint", out var endpoint)
            && Uri.TryCreate(endpoint?.ToString(), UriKind.Absolute, out var endpointUri))
        {
            Endpoint = endpointUri;
        }

        if (connectionBuilder.TryGetValue("Key", out var key) && key?.ToString() is { Length: > 0 } keyValue)
        {
            Key = keyValue;
        }

        if (Model is null && connectionBuilder.TryGetValue("Model", out var model) && model?.ToString() is { Length: > 0 } modelValue)
        {
            Model = modelValue;
        }
    }
}
