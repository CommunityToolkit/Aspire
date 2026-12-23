namespace Aspire.Hosting.ApplicationModel;

/// <summary>
/// A run-only child resource that seeds blobs into a Floci Azure Storage container.
/// </summary>
/// <remarks>
/// The resource has no connection string. Consumers reference the parent
/// <see cref="FlociAzureStorageResource"/> and wait for this resource to finish.
/// The parent is linked with a parent relationship annotation so the seed keeps its
/// own lifecycle state while remaining nested under storage in the dashboard.
/// </remarks>
/// <param name="name">The Aspire resource name.</param>
/// <param name="containerName">The physical blob container name.</param>
/// <param name="source">The resolved source directory.</param>
/// <param name="parent">The parent Floci Azure Storage resource.</param>
[AspireExport(ExposeProperties = true)]
public class FlociAzureBlobSeedResource(
    string name,
    string containerName,
    string source,
    FlociAzureStorageResource parent) : Resource(name)
{
    /// <summary>
    /// Gets the parent Floci Azure Storage resource.
    /// </summary>
    public FlociAzureStorageResource Parent { get; } = parent ?? throw new ArgumentNullException(nameof(parent));

    /// <summary>
    /// Gets the physical blob container name.
    /// </summary>
    public string ContainerName { get; } = containerName ?? throw new ArgumentNullException(nameof(containerName));

    /// <summary>
    /// Gets the resolved source directory.
    /// </summary>
    public string Source { get; } = source ?? throw new ArgumentNullException(nameof(source));
}
