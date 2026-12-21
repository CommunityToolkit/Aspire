using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Lifecycle;
using CommunityToolkit.Aspire.Hosting.Floci;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Aspire.Hosting;

public static partial class FlociHostingExtension
{
    /// <summary>
    /// Adds a Floci Azure emulator container resource to the <see cref="IDistributedApplicationBuilder"/>.
    /// </summary>
    /// <ats-summary>Adds a Floci Azure emulator container resource</ats-summary>
    /// <param name="builder">The <see cref="IDistributedApplicationBuilder"/> to which the Floci resource will be added.</param>
    /// <param name="name">The name of the Floci container resource.</param>
    /// <param name="port">Optional. The host port to bind for the Azure endpoint.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{FlociAzureContainerResource}"/> for further resource configuration.</returns>
    [AspireExport]
    public static IResourceBuilder<FlociAzureContainerResource> AddFlociAzure(
        this IDistributedApplicationBuilder builder,
        [ResourceName] string name,
        int? port = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(name);

        FlociAzureContainerResource resource = new(name);

        var flociBuilder = builder.AddResource(resource)
            .WithImage(FlociAzureContainerImageTags.Image)
            .WithImageTag(FlociAzureContainerImageTags.Tag)
            .WithImageRegistry(FlociAzureContainerImageTags.Registry)
            .WithHttpEndpoint(
                targetPort: FlociAzureContainerResource.EndpointPort,
                port: port,
                name: resource.EndpointName)
            .WithEnvironment(FlociAzureContainerResource.HostnameEnvVar, name)
            .WithEnvironment(resource.StorageModeEnvVar, "memory")
            .WithHttpHealthCheck(
                path: "/_floci/health",
                statusCode: 200,
                endpointName: resource.EndpointName);

        ConfigureTlsCore(builder, flociBuilder);

        return flociBuilder;
    }

    /// <summary>
    /// Configures the host port that the Floci Azure resource is exposed on instead of using randomly assigned port.
    /// </summary>
    /// <param name="builder">The resource builder for Floci Azure.</param>
    /// <param name="port">The port to bind on the host. If <see langword="null"/> is used random port will be assigned.</param>
    /// <returns>The resource builder for Floci Azure.</returns>
    [AspireExport("withHostPortAzure", MethodName = "withHostPort")]
    public static IResourceBuilder<FlociAzureContainerResource> WithHostPort(
        this IResourceBuilder<FlociAzureContainerResource> builder,
        int? port)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.WithEndpoint(builder.Resource.EndpointName, endpoint => endpoint.Port = port);
    }

    /// <summary>
    /// Adds a reference to a Floci Azure emulator resource, injecting the standard
    /// <c>ConnectionStrings__{name}</c> entry plus <c>AZURE_STORAGE_CONNECTION_STRING</c> — a
    /// development storage connection string carrying the <c>Blob</c>, <c>Queue</c> and <c>Table</c>
    /// endpoints so all three Azure Storage SDK clients resolve to the emulator.
    /// </summary>
    /// <ats-summary>Adds a reference to a Floci Azure emulator resource</ats-summary>
    /// <typeparam name="TDestination">The type of the resource receiving the reference.</typeparam>
    /// <param name="builder">The resource builder for the resource receiving the reference.</param>
    /// <param name="floci">The Floci Azure resource to reference.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{TDestination}"/> for further configuration.</returns>
    [AspireExport("withFlociAzureReference")]
    public static IResourceBuilder<TDestination> WithReference<TDestination>(
        this IResourceBuilder<TDestination> builder,
        IResourceBuilder<FlociAzureContainerResource> floci)
        where TDestination : IResourceWithEnvironment
        => WithFlociReferenceCore(builder, floci, static (context, resource, endpoint) =>
        {
            // floci-az serves Blob, Queue and Table from the same port, so all three endpoints
            // share one URL. Omitting Queue/Table would leave those SDK clients falling back to
            // the public core.windows.net endpoints.
            var account = FlociAzureContainerResource.DefaultAccountName;
            var serviceEndpoint = ReferenceExpression.Create($"{endpoint.Url}/{account}");

            context.EnvironmentVariables["AZURE_STORAGE_CONNECTION_STRING"] = ReferenceExpression.Create(
                $"DefaultEndpointsProtocol={resource.Scheme};AccountName={account};AccountKey={FlociAzureContainerResource.DefaultAccountKey};BlobEndpoint={serviceEndpoint};QueueEndpoint={serviceEndpoint};TableEndpoint={serviceEndpoint};");

        });

    /// <summary>
    /// Adds a child resource representing the Service Bus AMQP data plane exposed by the Floci
    /// Azure emulator, enabling the data plane on the emulator (<c>MOCKED=false</c>,
    /// <c>START_ON_BOOT=true</c>).
    /// </summary>
    /// <remarks>
    /// Reference the returned resource with Aspire's standard <c>WithReference</c> API to inject
    /// its Service Bus connection string (e.g. for <c>AddAzureServiceBusClient</c>). The Artemis
    /// sidecar is a separate container floci-az starts via Docker, so the emulator also needs
    /// <see cref="WithDockerSocket(IResourceBuilder{FlociAzureContainerResource}, string)"/>.
    /// When ports are not specified, Docker assigns them as it starts the sidecar, and the integration
    /// allocates the child's proxyless AMQP endpoints from the ports floci-az reports once it is ready.
    /// The resource becomes <c>Running</c> at that point, so dependents can <c>WaitFor</c> it directly.
    /// Requires floci-az 0.16.0 or later. This API is run-only; call it inside an
    /// <c>ExecutionContext.IsRunMode</c> branch when publishing the AppHost.
    /// </remarks>
    /// <ats-summary>Adds a Service Bus child resource to the Floci Azure emulator</ats-summary>
    /// <param name="builder">The Floci Azure resource builder.</param>
    /// <param name="name">The globally unique name of the Service Bus resource (default: <c>servicebus</c>).
    /// Pass a distinct name for each additional emulator.</param>
    /// <param name="amqpPort">Host port for plain AMQP (default: assigned by Docker at startup).</param>
    /// <param name="amqpTlsPort">Host port for AMQPS/TLS (default: assigned by Docker at startup).</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{FlociAzureServiceBusResource}"/> for further configuration.</returns>
    [AspireExport]
    public static IResourceBuilder<FlociAzureServiceBusResource> WithServiceBus(
        this IResourceBuilder<FlociAzureContainerResource> builder,
        [ResourceName] string name = FlociAzureServiceBusResource.DefaultName,
        int? amqpPort = null,
        int? amqpTlsPort = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (builder.ApplicationBuilder.ExecutionContext.IsPublishMode)
        {
            throw new NotSupportedException(
                "Floci Service Bus is only supported in run mode. Call WithServiceBus inside an ExecutionContext.IsRunMode branch and reference a deployable Service Bus resource when publishing.");
        }

        if (amqpPort is not null && amqpPort == amqpTlsPort)
        {
            throw new ArgumentException("AMQP and AMQPS must use different host ports.", nameof(amqpTlsPort));
        }

        FlociAzureServiceBusResource? existing = builder.ApplicationBuilder.Resources
            .OfType<FlociAzureServiceBusResource>()
            .FirstOrDefault(resource => resource.Parent == builder.Resource);
        if (existing is not null)
        {
            if (!string.Equals(name, existing.Name, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Service Bus is already configured on '{builder.Resource.Name}' as '{existing.Name}' and cannot be reconfigured with a different name.");
            }

            int? existingAmqpPort = existing.AmqpEndpoint.EndpointAnnotation.Port;
            int? existingAmqpTlsPort = existing.AmqpTlsEndpoint.EndpointAnnotation.Port;
            if ((amqpPort is not null && amqpPort != existingAmqpPort)
                || (amqpTlsPort is not null && amqpTlsPort != existingAmqpTlsPort))
            {
                throw new InvalidOperationException(
                    $"Service Bus is already configured on '{builder.Resource.Name}' and cannot be reconfigured with different ports.");
            }

            return builder.ApplicationBuilder.CreateResourceBuilder(existing);
        }

        var serviceBus = new FlociAzureServiceBusResource(name, builder.Resource);
        var serviceBusBuilder = builder.ApplicationBuilder
            .AddResource(serviceBus)
            .WithEndpoint(
                port: amqpPort,
                scheme: "sb",
                name: FlociAzureServiceBusResource.AmqpEndpointName,
                isProxied: false)
            .WithEndpoint(
                port: amqpTlsPort,
                scheme: "amqps",
                name: FlociAzureServiceBusResource.AmqpTlsEndpointName,
                isProxied: false)
            .WithParentRelationship(builder)
            .ExcludeFromManifest();

        builder.ApplicationBuilder.Services.TryAddEventingSubscriber<FlociServiceBusEndpointAllocator>();

        builder.WithEnvironment(context =>
        {
            if (context.ExecutionContext.IsPublishMode)
            {
                return;
            }

            context.EnvironmentVariables["FLOCI_AZ_SERVICES_SERVICE_BUS_MOCKED"] = "false";
            context.EnvironmentVariables["FLOCI_AZ_SERVICES_SERVICE_BUS_START_ON_BOOT"] = "true";
            // 0 lets Docker assign the port atomically when floci-az starts the sidecar.
            context.EnvironmentVariables["FLOCI_AZ_SERVICES_SERVICE_BUS_AMQP_PORT"] =
                FlociServiceBusEndpointAllocator.GetFlociPortSetting(serviceBus.AmqpEndpoint.EndpointAnnotation);
            context.EnvironmentVariables["FLOCI_AZ_SERVICES_SERVICE_BUS_AMQP_TLS_PORT"] =
                FlociServiceBusEndpointAllocator.GetFlociPortSetting(serviceBus.AmqpTlsEndpoint.EndpointAnnotation);
        });

        return serviceBusBuilder;
    }

    /// <summary>
    /// Adds a Service Bus connection string reference.
    /// </summary>
    /// <ats-summary>Adds a Floci Azure Service Bus reference</ats-summary>
    /// <typeparam name="TDestination">The type of the resource receiving the reference.</typeparam>
    /// <param name="builder">The resource builder receiving the reference.</param>
    /// <param name="serviceBus">The Service Bus child resource to reference.</param>
    /// <param name="connectionName">The connection string name, defaulting to the child resource name.</param>
    /// <returns>The resource builder receiving the reference.</returns>
    [AspireExport("withFlociAzureServiceBusReference")]
    public static IResourceBuilder<TDestination> WithReference<TDestination>(
        this IResourceBuilder<TDestination> builder,
        IResourceBuilder<FlociAzureServiceBusResource> serviceBus,
        string? connectionName = null)
        where TDestination : IResourceWithEnvironment
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(serviceBus);

        if (builder.ApplicationBuilder.ExecutionContext.IsPublishMode)
        {
            throw new NotSupportedException("Floci Service Bus references are only supported in run mode.");
        }

        if (builder.Resource is ContainerResource container)
        {
            builder.ApplicationBuilder.CreateResourceBuilder(container)
                .WithContainerRuntimeArgs(
                    "--add-host",
                    $"{FlociAzureServiceBusResource.ContainerHost}:host-gateway");
        }

        var endpoint = new EndpointReference(
            serviceBus.Resource.Parent,
            serviceBus.Resource.AmqpEndpoint.EndpointAnnotation);
        return builder.WithEnvironment(
                $"ConnectionStrings__{connectionName ?? serviceBus.Resource.Name}",
                ReferenceExpression.Create(
                    $"Endpoint={endpoint.Property(EndpointProperty.Url)};SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey={FlociAzureServiceBusResource.DefaultSasKey};UseDevelopmentEmulator=true;"))
            .WithRelationship(serviceBus.Resource, "Reference");
    }

    /// <summary>
    /// Adds a child resource representing the Cosmos DB API exposed by the Floci Azure emulator.
    /// </summary>
    /// <remarks>
    /// Reference the returned resource with Aspire's standard <c>WithReference</c> API to inject its
    /// Cosmos DB connection string. floci-az serves the Cosmos SQL/NoSQL API from the parent
    /// resource's endpoint under the <c>{account}-cosmos</c> path.
    /// </remarks>
    /// <ats-summary>Adds a Cosmos DB child resource to the Floci Azure emulator</ats-summary>
    /// <param name="builder">The Floci Azure resource builder.</param>
    /// <param name="name">The name of the Cosmos DB resource (default: <c>cosmos</c>).</param>
    /// <param name="accountName">The Cosmos account name segment (default: <c>devstoreaccount1</c>).</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{FlociAzureCosmosResource}"/> for further configuration.</returns>
    [AspireExport]
    public static IResourceBuilder<FlociAzureCosmosResource> WithCosmos(
        this IResourceBuilder<FlociAzureContainerResource> builder,
        [ResourceName] string name = FlociAzureCosmosResource.DefaultName,
        string? accountName = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var cosmosResource = new FlociAzureCosmosResource(
            name,
            accountName ?? FlociAzureContainerResource.DefaultAccountName,
            builder.Resource);

        return builder.ApplicationBuilder
            .AddResource(cosmosResource)
            .WithParentRelationship(builder);
    }

    /// <summary>
    /// Adds a child resource representing the Blob, Queue and Table Storage APIs exposed by the
    /// Floci Azure emulator.
    /// </summary>
    /// <remarks>
    /// Reference the returned resource with Aspire's standard <c>WithReference</c> API to inject its
    /// storage connection string (e.g. for <c>AddAzureBlobServiceClient</c>). The resource has no
    /// health check of its own; it reports the parent emulator's health, so dependents can
    /// <c>WaitFor</c> it directly.
    /// </remarks>
    /// <ats-summary>Adds a Storage child resource to the Floci Azure emulator</ats-summary>
    /// <param name="builder">The Floci Azure resource builder.</param>
    /// <param name="name">The name of the Storage resource (default: <c>storage</c>).</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{FlociAzureStorageResource}"/> for further configuration.</returns>
    [AspireExport]
    public static IResourceBuilder<FlociAzureStorageResource> WithStorage(
        this IResourceBuilder<FlociAzureContainerResource> builder,
        [ResourceName] string name = FlociAzureStorageResource.DefaultName)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return builder.ApplicationBuilder
            .AddResource(new FlociAzureStorageResource(name, builder.Resource))
            .WithParentRelationship(builder);
    }

    /// <summary>
    /// Adds a run-only child resource that seeds blobs from a local directory into a Floci Azure
    /// Storage container.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <paramref name="name"/> is the Aspire resource name. <paramref name="containerName"/> is the
    /// physical blob container name and defaults to <paramref name="name"/>. The container name must
    /// be 3 to 63 characters, use only lowercase ASCII letters, digits, or hyphens, start and end
    /// with a letter or digit, and must not contain consecutive hyphens.
    /// </para>
    /// <para>
    /// <paramref name="source"/> is resolved against the AppHost directory. In run mode the directory
    /// must exist; an empty directory is allowed. Publish mode skips the local directory check so an
    /// AppHost can be published without the seed files. The seed resource is excluded from the
    /// manifest and does not expose a connection string. Reference the parent storage resource and
    /// wait for this resource with <c>WaitForCompletion</c>. In run mode the seed starts after the
    /// owning Floci Azure emulator becomes ready, uploads missing blobs, and starts again after each
    /// emulator restart. The dashboard command <c>Reseed Blobs</c> creates missing blobs and replaces
    /// same-named blobs without removing destination-only blobs.
    /// </para>
    /// </remarks>
    /// <ats-summary>Adds a blob seed child resource to Floci Azure Storage</ats-summary>
    /// <param name="builder">The Floci Azure Storage resource builder.</param>
    /// <param name="name">The Aspire resource name.</param>
    /// <param name="source">The source directory, resolved against the AppHost directory.</param>
    /// <param name="containerName">
    /// Optional physical blob container name. Defaults to <paramref name="name"/>.
    /// </param>
    /// <returns>A reference to the <see cref="IResourceBuilder{FlociAzureBlobSeedResource}"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> or <paramref name="source"/> is empty, or the container name is invalid.
    /// </exception>
    /// <exception cref="DistributedApplicationException">
    /// The source directory does not exist in run mode.
    /// </exception>
    [AspireExport]
    public static IResourceBuilder<FlociAzureBlobSeedResource> AddBlobSeed(
        this IResourceBuilder<FlociAzureStorageResource> builder,
        [ResourceName] string name,
        string source,
        string? containerName = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);

        if (containerName is not null && string.IsNullOrWhiteSpace(containerName))
        {
            throw new ArgumentException("The blob container name cannot be empty or whitespace.", nameof(containerName));
        }

        string physicalContainerName = containerName ?? name;
        ValidateBlobContainerName(
            physicalContainerName,
            containerName is null ? nameof(name) : nameof(containerName));

        string resolvedSource = Path.GetFullPath(source, builder.ApplicationBuilder.AppHostDirectory);
        if (builder.ApplicationBuilder.ExecutionContext.IsRunMode && !Directory.Exists(resolvedSource))
        {
            throw new DistributedApplicationException(
                $"The blob seed source directory '{source}' was not found at '{resolvedSource}'. Create the directory, or pass a path relative to the AppHost directory.");
        }

        FlociAzureBlobSeedResource seed = new(name, physicalContainerName, resolvedSource, builder.Resource);

        IResourceBuilder<FlociAzureBlobSeedResource> seedBuilder = builder.ApplicationBuilder
            .AddResource(seed)
            .WithParentRelationship(builder)
            .ExcludeFromManifest();

        if (builder.ApplicationBuilder.ExecutionContext.IsRunMode)
        {
            builder.ApplicationBuilder.Services.TryAddSingleton<FlociBlobSeedRunner>();
            builder.ApplicationBuilder.Services.TryAddEventingSubscriber<FlociBlobSeedLifecycle>();
            seedBuilder.WithCommand(
                name: "reseed-blobs",
                displayName: "Reseed Blobs",
                executeCommand: async context =>
                {
                    FlociBlobSeedRunner runner = context.Services.GetRequiredService<FlociBlobSeedRunner>();
                    return await runner.ReseedAsync(seed, context.CancellationToken).ConfigureAwait(false);
                },
                commandOptions: new CommandOptions
                {
                    Description = "Upload the seed directory again, creating missing blobs and replacing blobs with the same names.",
                    ConfirmationMessage = "Reseed blobs from the source directory? Blobs with the same names are replaced. Blobs that exist only in the container are kept."
                });
        }

        return seedBuilder;
    }

    /// <summary>
    /// Validates an Azure blob container name independently of the Aspire resource name.
    /// </summary>
    /// <param name="containerName">The physical container name.</param>
    /// <param name="parameterName">The argument name to report when validation fails.</param>
    internal static void ValidateBlobContainerName(string containerName, string parameterName)
    {
        if (containerName.Length is < 3 or > 63)
        {
            throw new ArgumentException(
                $"The blob container name '{containerName}' must be 3 to 63 characters.",
                parameterName);
        }

        if (!IsAsciiLetterOrDigit(containerName[0]) || !IsAsciiLetterOrDigit(containerName[^1]))
        {
            throw new ArgumentException(
                $"The blob container name '{containerName}' must start and end with a lowercase ASCII letter or digit.",
                parameterName);
        }

        for (int i = 0; i < containerName.Length; i++)
        {
            char current = containerName[i];
            if (current == '-')
            {
                if (i > 0 && containerName[i - 1] == '-')
                {
                    throw new ArgumentException(
                        $"The blob container name '{containerName}' cannot contain consecutive hyphens.",
                        parameterName);
                }

                continue;
            }

            if (!IsAsciiLetterOrDigit(current))
            {
                throw new ArgumentException(
                    $"The blob container name '{containerName}' can contain only lowercase ASCII letters, digits, and hyphens.",
                    parameterName);
            }
        }
    }

    private static bool IsAsciiLetterOrDigit(char value) =>
        value is >= 'a' and <= 'z' or >= '0' and <= '9';

    /// <summary>
    /// Mounts the Docker socket into the Floci Azure container so that Azure Functions and other
    /// container-backed services can launch sibling containers.
    /// Also sets <c>FLOCI_AZ_DOCKER_DOCKER_HOST</c> to <c>unix:///var/run/docker.sock</c> (the
    /// container-side path where the socket is always mounted) so Floci can connect to it.
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/> used to configure the resource.</param>
    /// <param name="socketPath">Optional. Host path to the Docker socket (default: <c>/var/run/docker.sock</c>).
    /// Non-standard paths (e.g. Podman at <c>/run/user/1000/podman/podman.sock</c>) are bind-mounted
    /// to <c>/var/run/docker.sock</c> inside the container.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/> for further configuration.</returns>
    [AspireExport("withDockerSocketAzure", MethodName = "withDockerSocket")]
    public static IResourceBuilder<FlociAzureContainerResource> WithDockerSocket(
        this IResourceBuilder<FlociAzureContainerResource> builder,
        string socketPath = "/var/run/docker.sock")
        => WithDockerSocketCore(builder, socketPath);

    /// <summary>
    /// Configures a named data volume for persistent Floci Azure state.
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/> used to configure the resource.</param>
    /// <param name="name">The name of the volume to mount.</param>
    /// <param name="isReadOnly">Whether the volume should be read-only.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/> for further configuration.</returns>
    [AspireExport("withDataVolumeAzure", MethodName = "withDataVolume")]
    public static IResourceBuilder<FlociAzureContainerResource> WithDataVolume(
        this IResourceBuilder<FlociAzureContainerResource> builder,
        string name,
        bool isReadOnly = false)
        => WithDataVolumeCore(builder, name, isReadOnly);

    /// <summary>
    /// Configures a bind mount for persistent Floci Azure state.
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/> used to configure the resource.</param>
    /// <param name="source">The host path to bind into the container.</param>
    /// <param name="isReadOnly">Whether the bind mount should be read-only.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/> for further configuration.</returns>
    [AspireExport("withDataBindMountAzure", MethodName = "withDataBindMount")]
    public static IResourceBuilder<FlociAzureContainerResource> WithDataBindMount(
        this IResourceBuilder<FlociAzureContainerResource> builder,
        string source,
        bool isReadOnly = false)
        => WithDataBindMountCore(builder, source, isReadOnly);

    /// <summary>
    /// Adds a <a href="https://github.com/floci-io/floci-ui">Floci UI</a> web console container
    /// for browsing the resources hosted by the Floci Azure emulator.
    /// </summary>
    /// <ats-summary>Adds a Floci UI web console container for the Floci Azure resource</ats-summary>
    /// <param name="builder">The Floci Azure resource builder.</param>
    /// <param name="configureContainer">Configuration callback for the Floci UI container resource.</param>
    /// <param name="containerName">Optional. The name of the Floci UI container (default: <c>{floci-name}-ui</c>).</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{FlociAzureContainerResource}"/> for further resource configuration.</returns>
    [AspireExport("withFlociUIAzure", MethodName = "withFlociUI", RunSyncOnBackgroundThread = true)]
    public static IResourceBuilder<FlociAzureContainerResource> WithFlociUI(
        this IResourceBuilder<FlociAzureContainerResource> builder,
        Action<IResourceBuilder<FlociUIContainerResource>>? configureContainer = null,
        string? containerName = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        AddOrConfigureFlociUI(builder, configureContainer, containerName);
        return builder;
    }
}
