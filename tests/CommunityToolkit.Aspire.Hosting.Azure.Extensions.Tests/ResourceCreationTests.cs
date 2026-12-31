using Aspire.Hosting;
using Aspire.Hosting.Azure;
using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.Azure.Extensions.Tests;

public class ResourceCreationTests
{
    [Fact]
    public async Task WithAzureStorageExplorerAddsAnnotations()
    {
        var builder = DistributedApplication.CreateBuilder();

        var azureStorageResourceBuilder = builder.AddAzureStorage("storage")
                .RunAsEmulator(azurite =>
                {
                    azurite
                        .WithBlobPort(27000)
                        .WithQueuePort(27001)
                        .WithTablePort(27002);
                });
        var blobsResourceBuilder = azureStorageResourceBuilder.AddBlobs("blobs").WithAzureStorageExplorer();

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var azureStorageExplorerResource = appModel.Resources.OfType<AzureStorageExplorerResource>().SingleOrDefault();

        Assert.NotNull(azureStorageExplorerResource);

        Assert.Equal("blobs-explorer", azureStorageExplorerResource.Name);

        var blobEndpoint = azureStorageResourceBuilder.Resource.GetEndpoint("blob").EndpointAnnotation;
        var ae = new AllocatedEndpoint(blobEndpoint, "storage.dev.internal", 10000, EndpointBindingMode.SingleAddress, null, KnownNetworkIdentifiers.DefaultAspireContainerNetwork);
        blobEndpoint.AllAllocatedEndpoints.AddOrUpdateAllocatedEndpoint(KnownNetworkIdentifiers.DefaultAspireContainerNetwork, ae);

        var envs = await azureStorageExplorerResource.GetEnvironmentVariablesAsync();

        Assert.NotEmpty(envs);

        Assert.Collection(envs,
            item =>
            {
                Assert.Equal("AZURE_STORAGE_CONNECTIONSTRING", item.Key);
                Assert.Equal("DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;BlobEndpoint=http://storage.dev.internal:10000/devstoreaccount1;", item.Value);
            },
            item =>
            {
                Assert.Equal("AZURITE", item.Key);
                Assert.Equal("true", item.Value);
            });
    }

    [Fact]
    public void MultipleWithAzureStorageExplorerCallsAddsOneAzureStorageExplorerResourceForEachResource()
    {
        var builder = DistributedApplication.CreateBuilder();
        
        var azureStorageResourceBuilder = builder.AddAzureStorage("storage")
            .RunAsEmulator(azurite =>
            {
                azurite
                    .WithBlobPort(27000)
                    .WithQueuePort(27001)
                    .WithTablePort(27002);
            });
        var blobsResourceBuilder = azureStorageResourceBuilder.AddBlobs("blobs").WithAzureStorageExplorer();
        var queuesResourceBuilder = azureStorageResourceBuilder.AddBlobs("queues").WithAzureStorageExplorer();
        var tablesResourceBuilder = azureStorageResourceBuilder.AddBlobs("tables").WithAzureStorageExplorer();

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var azureStorageExplorerResources = appModel.Resources.OfType<AzureStorageExplorerResource>().ToList();
        
        Assert.Equal(3, azureStorageExplorerResources.Count);
        Assert.Equal("blobs-explorer", azureStorageExplorerResources[0].Name);
        Assert.Equal("queues-explorer", azureStorageExplorerResources[1].Name);
        Assert.Equal("tables-explorer", azureStorageExplorerResources[2].Name);
    }

    [Fact]
    public void WithAzureStorageExplorerShouldChangeAzureStorageExplorerHostPort()
    {
        var builder = DistributedApplication.CreateBuilder();
        
        var azureStorageResourceBuilder = builder.AddAzureStorage("storage")
            .RunAsEmulator(azurite =>
            {
                azurite
                    .WithBlobPort(27000)
                    .WithQueuePort(27001)
                    .WithTablePort(27002);
            });
        var blobsResourceBuilder = azureStorageResourceBuilder
            .AddBlobs("blobs")
            .WithAzureStorageExplorer(c => c.WithHostPort(8068));

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var azureStorageExplorerResource = appModel.Resources.OfType<AzureStorageExplorerResource>().SingleOrDefault();
        Assert.NotNull(azureStorageExplorerResource);

        var primaryEndpoint = azureStorageExplorerResource.Annotations.OfType<EndpointAnnotation>().Single();
        Assert.Equal(8068, primaryEndpoint.Port);
    }

    [Fact]
    public void WithAzureStorageExplorerShouldChangeAzureStorageExplorerContainerImageTag()
    {
        var builder = DistributedApplication.CreateBuilder();
        
        var azureStorageResourceBuilder = builder.AddAzureStorage("storage")
            .RunAsEmulator(azurite =>
            {
                azurite
                    .WithBlobPort(27000)
                    .WithQueuePort(27001)
                    .WithTablePort(27002);
            });
        var blobsResourceBuilder = azureStorageResourceBuilder
            .AddBlobs("blobs")
            .WithAzureStorageExplorer(c => c.WithImageTag("manualTag"));

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var azureStorageExplorerResource = appModel.Resources.OfType<AzureStorageExplorerResource>().SingleOrDefault();
        Assert.NotNull(azureStorageExplorerResource);

        var containerImageAnnotation = azureStorageExplorerResource.Annotations.OfType<ContainerImageAnnotation>().Single();
        Assert.Equal("manualTag", containerImageAnnotation.Tag);
    }

    [Fact]
    public void WithAzureStorageExplorerUsesDefaultContainerImageTag()
    {
        var builder = DistributedApplication.CreateBuilder();

        var storage = builder.AddAzureStorage("storage").RunAsEmulator();
        storage.AddBlobs("blobs").WithAzureStorageExplorer();

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();
        var resource = Assert.Single(appModel.Resources.OfType<AzureStorageExplorerResource>());
        var image = Assert.Single(resource.Annotations.OfType<ContainerImageAnnotation>());

        Assert.Equal(AzureStorageExplorerContainerImageTags.Tag, image.Tag);
        Assert.Equal("docker.io", image.Registry);
        Assert.Equal("sebagomez/azurestorageexplorer", image.Image);
    }

    [Fact]
    public async Task WithAzureStorageExplorerOnTablesIncludesBlobEndpoint()
    {
        var builder = DistributedApplication.CreateBuilder();

        var storage = builder.AddAzureStorage("storage").RunAsEmulator();
        storage.AddTables("tables").WithAzureStorageExplorer();

        using var app = builder.Build();

        var connectionString = await GetExplorerConnectionStringAsync(app, storage.Resource);

        Assert.Equal("DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;TableEndpoint=http://storage.dev.internal:10002/devstoreaccount1;BlobEndpoint=http://storage.dev.internal:10000/devstoreaccount1;", connectionString);
    }

    [Fact]
    public async Task WithAzureStorageExplorerOnQueuesIncludesBlobEndpoint()
    {
        var builder = DistributedApplication.CreateBuilder();

        var storage = builder.AddAzureStorage("storage").RunAsEmulator();
        storage.AddQueues("queues").WithAzureStorageExplorer();

        using var app = builder.Build();

        var connectionString = await GetExplorerConnectionStringAsync(app, storage.Resource);

        Assert.Equal("DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;QueueEndpoint=http://storage.dev.internal:10001/devstoreaccount1;BlobEndpoint=http://storage.dev.internal:10000/devstoreaccount1;", connectionString);
    }

    private static async Task<string> GetExplorerConnectionStringAsync(DistributedApplication app, AzureStorageResource storage)
    {
        foreach (var (name, port) in new[] { ("blob", 10000), ("queue", 10001), ("table", 10002) })
        {
            var endpoint = storage.GetEndpoint(name).EndpointAnnotation;
            var allocatedEndpoint = new AllocatedEndpoint(endpoint, "storage.dev.internal", port, EndpointBindingMode.SingleAddress, null, KnownNetworkIdentifiers.DefaultAspireContainerNetwork);
            endpoint.AllAllocatedEndpoints.AddOrUpdateAllocatedEndpoint(KnownNetworkIdentifiers.DefaultAspireContainerNetwork, allocatedEndpoint);
        }

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();
        var explorer = Assert.Single(appModel.Resources.OfType<AzureStorageExplorerResource>());
        var envs = await explorer.GetEnvironmentVariablesAsync();

        return envs["AZURE_STORAGE_CONNECTIONSTRING"];
    }
}
