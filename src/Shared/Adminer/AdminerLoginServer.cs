using System.Text.Json.Serialization;
using Aspire.Hosting.ApplicationModel;

internal class AdminerLoginServer
{
    [JsonPropertyName("server")]
    public string? Server { get; set; }

    [JsonPropertyName("username")]
    public string? UserName { get; set; }

    [JsonPropertyName("password")]
    public string? Password { get; set; }

    [JsonPropertyName("driver")]
    public string? Driver { get; set; }

    /// <summary>
    /// Resolves the <c>host:port</c> address of a database endpoint as seen by the Adminer container.
    /// </summary>
    /// <param name="endpoint">The database endpoint to resolve.</param>
    /// <param name="context">The environment callback context of the Adminer container.</param>
    /// <returns>The address Adminer uses to reach the database.</returns>
    internal static async Task<string> GetServerAddressAsync(EndpointReference endpoint, EnvironmentCallbackContext context)
    {
        var valueProviderContext = new ValueProviderContext
        {
            Caller = context.Resource,
            ExecutionContext = context.ExecutionContext
        };

        var address = await endpoint.Property(EndpointProperty.HostAndPort)
            .GetValueAsync(valueProviderContext, context.CancellationToken)
            .ConfigureAwait(false);

        return address!;
    }
}
