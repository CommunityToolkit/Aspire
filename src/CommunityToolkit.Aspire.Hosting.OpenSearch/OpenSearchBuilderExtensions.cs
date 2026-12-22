using Aspire.Hosting.ApplicationModel;
using CommunityToolkit.Aspire.Hosting.OpenSearch;

namespace Aspire.Hosting;

/// <summary>
/// Provides extension methods for adding OpenSearch resources to the application model.
/// </summary>
public static class OpenSearchBuilderExtensions
{
    private const int OpenSearchPort = 9200;
    private const string DataDirectory = "/usr/share/opensearch/data";

    /// <summary>
    /// Adds a single-node OpenSearch container resource to the application model.
    /// The default image is <inheritdoc cref="OpenSearchContainerImageTags.Image"/> and the tag is <inheritdoc cref="OpenSearchContainerImageTags.Tag"/>.
    /// </summary>
    /// <param name="builder">The <see cref="IDistributedApplicationBuilder"/>.</param>
    /// <param name="name">The name of the resource. This name will be used as the connection string name when referenced in a dependency.</param>
    /// <param name="port">The host port to bind the underlying container to.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>
    /// The container runs as a single node over plain HTTP with the security plugin disabled, which suits local development only.
    /// The JVM heap is capped at 512 MB; change it with <c>WithEnvironment("OPENSEARCH_JAVA_OPTS", ...)</c>.
    /// <example>
    /// Add an OpenSearch container to the application model and reference it in a .NET project.
    /// <code lang="csharp">
    /// var builder = DistributedApplication.CreateBuilder(args);
    ///
    /// var opensearch = builder.AddOpenSearch("opensearch");
    /// var api = builder.AddProject&lt;Projects.Api&gt;("api")
    ///   .WithReference(opensearch);
    ///
    /// builder.Build().Run();
    /// </code>
    /// </example>
    /// </remarks>
    [AspireExport]
    public static IResourceBuilder<OpenSearchResource> AddOpenSearch(
        this IDistributedApplicationBuilder builder,
        [ResourceName] string name,
        int? port = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(name);

        var opensearch = new OpenSearchResource(name);

        return builder.AddResource(opensearch)
            .WithImage(OpenSearchContainerImageTags.Image, OpenSearchContainerImageTags.Tag)
            .WithImageRegistry(OpenSearchContainerImageTags.Registry)
            .WithHttpEndpoint(targetPort: OpenSearchPort, port: port, name: OpenSearchResource.PrimaryEndpointName)
            .WithEnvironment("discovery.type", "single-node")
            .WithEnvironment("DISABLE_SECURITY_PLUGIN", "true")
            .WithEnvironment("DISABLE_INSTALL_DEMO_CONFIG", "true")
            .WithEnvironment("OPENSEARCH_JAVA_OPTS", "-Xms512m -Xmx512m")
            .WithHttpHealthCheck("/_cluster/health?wait_for_status=yellow&timeout=1s", endpointName: OpenSearchResource.PrimaryEndpointName)
            .WithIconName("DatabaseSearch");
    }

    /// <summary>
    /// Configures the host port that the OpenSearch resource is exposed on instead of using randomly assigned port.
    /// </summary>
    /// <param name="builder">The resource builder for OpenSearch.</param>
    /// <param name="port">The port to bind on the host. If <see langword="null"/> is used random port will be assigned.</param>
    /// <returns>The resource builder for OpenSearch.</returns>
    [AspireExport]
    public static IResourceBuilder<OpenSearchResource> WithHostPort(this IResourceBuilder<OpenSearchResource> builder, int? port)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.WithEndpoint(OpenSearchResource.PrimaryEndpointName, endpoint => endpoint.Port = port);
    }

    /// <summary>
    /// Adds a named volume for the data folder to an OpenSearch container resource.
    /// </summary>
    /// <param name="builder">The resource builder.</param>
    /// <param name="name">The name of the volume. Defaults to an auto-generated name based on the application and resource names.</param>
    /// <returns>The <see cref="IResourceBuilder{T}"/>.</returns>
    [AspireExport]
    public static IResourceBuilder<OpenSearchResource> WithDataVolume(this IResourceBuilder<OpenSearchResource> builder, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.WithVolume(name ?? VolumeNameGenerator.Generate(builder, "data"), DataDirectory);
    }

    /// <summary>
    /// Adds a bind mount for the data folder to an OpenSearch container resource.
    /// </summary>
    /// <param name="builder">The resource builder.</param>
    /// <param name="source">The source directory on the host to mount into the container.</param>
    /// <returns>The <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>
    /// OpenSearch runs as user 1000 inside the container, so on Linux the host folder must be writable by that user.
    /// </remarks>
    [AspireExport]
    public static IResourceBuilder<OpenSearchResource> WithDataBindMount(this IResourceBuilder<OpenSearchResource> builder, string source)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(source);

        return builder.WithBindMount(source, DataDirectory);
    }
}
