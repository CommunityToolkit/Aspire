using Aspire.Hosting;
using System.Text.Json;
using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.MongoDB.Extensions.Tests;

public class ResourceCreationTests
{
    [Fact]
    public async Task WithDbGateAddsAnnotations()
    {
        var builder = DistributedApplication.CreateBuilder();

        var mongodbResourceBuilder = builder.AddMongoDB("mongodb")
            .WithDbGate();

        var mongodbResource = mongodbResourceBuilder.Resource;

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var dbGateResource = appModel.Resources.OfType<DbGateContainerResource>().SingleOrDefault();

        Assert.NotNull(dbGateResource);

        Assert.Equal("dbgate", dbGateResource.Name);

        UpdateResourceEndpoint(mongodbResource);

        var envs = await dbGateResource.GetEnvironmentVariablesAsync();

        Assert.NotEmpty(envs);

        var CONNECTIONS = envs["CONNECTIONS"];
        envs.Remove("CONNECTIONS");

        Assert.Equal("mongodb", CONNECTIONS);

        var expectedUrl = await mongodbResource.ConnectionStringExpression.GetValueAsync(new ValueProviderContext { Caller = dbGateResource }, default);
        Assert.Contains("storage.dev.internal:10000", expectedUrl);

        Assert.Collection(envs,
            item =>
            {
                Assert.Equal("LABEL_mongodb", item.Key);
                Assert.Equal(mongodbResource.Name, item.Value);
            },
            item =>
            {
                Assert.Equal("URL_mongodb", item.Key);
                Assert.Equal(expectedUrl, item.Value);
            },
            item =>
            {
                Assert.Equal("ENGINE_mongodb", item.Key);
                Assert.Equal("mongo@dbgate-plugin-mongo", item.Value);
            });
    }

    [Fact]
    public void MultipleWithDbGateCallsAddsOneDbGateResource()
    {
        var builder = DistributedApplication.CreateBuilder();
        builder.AddMongoDB("mongodb1").WithDbGate();
        builder.AddMongoDB("mongodb2").WithDbGate();

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var dbGateResource = appModel.Resources.OfType<DbGateContainerResource>().SingleOrDefault();
        Assert.NotNull(dbGateResource);

        Assert.Equal("dbgate", dbGateResource.Name);
    }

    [Fact]
    public void WithDbGateShouldChangeDbGateHostPort()
    {
        var builder = DistributedApplication.CreateBuilder();
        var mongodbResourceBuilder = builder.AddMongoDB("mongodb")
            .WithDbGate(c => c.WithHostPort(8068));

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var dbGateResource = appModel.Resources.OfType<DbGateContainerResource>().SingleOrDefault();
        Assert.NotNull(dbGateResource);

        var primaryEndpoint = dbGateResource.Annotations.OfType<EndpointAnnotation>().Single();
        Assert.Equal(8068, primaryEndpoint.Port);
    }

    [Fact]
    public void WithDbGateShouldChangeDbGateContainerImageTag()
    {
        var builder = DistributedApplication.CreateBuilder();
        var mongodbResourceBuilder = builder.AddMongoDB("mongodb")
            .WithDbGate(c => c.WithImageTag("manualTag"));
        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var dbGateResource = appModel.Resources.OfType<DbGateContainerResource>().SingleOrDefault();
        Assert.NotNull(dbGateResource);

        var containerImageAnnotation = dbGateResource.Annotations.OfType<ContainerImageAnnotation>().Single();
        Assert.Equal("manualTag", containerImageAnnotation.Tag);
    }

    [Fact]
    public async Task WithDbGateAddsAnnotationsForMultipleMongoDBResource()
    {
        var builder = DistributedApplication.CreateBuilder();

        var mongodbResourceBuilder1 = builder.AddMongoDB("mongodb1")
            .WithDbGate();

        var mongodbResource1 = mongodbResourceBuilder1.Resource;

        var mongodbResourceBuilder2 = builder.AddMongoDB("mongodb2")
            .WithDbGate();

        var mongodbResource2 = mongodbResourceBuilder2.Resource;

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var dbGateResource = appModel.Resources.OfType<DbGateContainerResource>().SingleOrDefault();

        Assert.NotNull(dbGateResource);

        Assert.Equal("dbgate", dbGateResource.Name);

        UpdateResourceEndpoint(mongodbResource1);
        UpdateResourceEndpoint(mongodbResource2);

        var envs = await dbGateResource.GetEnvironmentVariablesAsync();

        Assert.NotEmpty(envs);

        var CONNECTIONS = envs["CONNECTIONS"];
        envs.Remove("CONNECTIONS");

        Assert.Equal("mongodb1,mongodb2", CONNECTIONS);

        var dbGateContext = new ValueProviderContext { Caller = dbGateResource };
        var expectedUrl1 = await mongodbResource1.ConnectionStringExpression.GetValueAsync(dbGateContext, default);
        var expectedUrl2 = await mongodbResource2.ConnectionStringExpression.GetValueAsync(dbGateContext, default);

        Assert.Collection(envs,
            item =>
            {
                Assert.Equal("LABEL_mongodb1", item.Key);
                Assert.Equal(mongodbResource1.Name, item.Value);
            },
            item =>
            {
                Assert.Equal("URL_mongodb1", item.Key);
                Assert.Equal(expectedUrl1, item.Value);
            },
            item =>
            {
                Assert.Equal("ENGINE_mongodb1", item.Key);
                Assert.Equal("mongo@dbgate-plugin-mongo", item.Value);
            },
            item =>
            {
                Assert.Equal("LABEL_mongodb2", item.Key);
                Assert.Equal(mongodbResource2.Name, item.Value);
            },
            item =>
            {
                Assert.Equal("URL_mongodb2", item.Key);
                Assert.Equal(expectedUrl2, item.Value);
            },
            item =>
            {
                Assert.Equal("ENGINE_mongodb2", item.Key);
                Assert.Equal("mongo@dbgate-plugin-mongo", item.Value);
            });
    }

    [Fact]
    public async Task WithDbxUsesContainerNetworkAddressOfEndpoint()
    {
        var builder = DistributedApplication.CreateBuilder();
        var server = builder.AddMongoDB("mongodb").WithDbx();
        AllocateEndpoint(server.Resource, "custom-alias", 17017);

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();
        var dbxResource = Assert.Single(appModel.Resources.OfType<DbxContainerResource>());
        var connection = await GetDbxConnectionAsync(dbxResource, app.Services);

        Assert.Equal("custom-alias", connection.GetProperty("host").GetString());
        Assert.Equal(17017, connection.GetProperty("port").GetInt32());
    }

    static void UpdateResourceEndpoint(IResourceWithEndpoints resource)
        => AllocateEndpoint(resource, "storage.dev.internal", 10000);

    static void AllocateEndpoint(IResourceWithEndpoints resource, string containerHost, int containerPort)
    {
        var endpoint = resource.GetEndpoint("tcp").EndpointAnnotation;
        endpoint.AllocatedEndpoint = new AllocatedEndpoint(endpoint, "localhost", 50000);
        var ae = new AllocatedEndpoint(endpoint, containerHost, containerPort, EndpointBindingMode.SingleAddress, null, KnownNetworkIdentifiers.DefaultAspireContainerNetwork);
        endpoint.AllAllocatedEndpoints.AddOrUpdateAllocatedEndpoint(KnownNetworkIdentifiers.DefaultAspireContainerNetwork, ae);
    }

    static async Task<JsonElement> GetDbxConnectionAsync(DbxContainerResource dbx, IServiceProvider services)
    {
        await dbx.GetEnvironmentVariablesAsync();

        var annotation = Assert.Single(dbx.Annotations.OfType<ContainerFileSystemCallbackAnnotation>());
        var files = await annotation.Callback(new ContainerFileSystemCallbackContext
        {
            Services = services,
            Model = dbx
        }, TestContext.Current.CancellationToken);
        var file = Assert.IsType<ContainerFile>(Assert.Single(files, file => file.Name == "connections.json"));
        Assert.NotNull(file.Contents);

        using var document = JsonDocument.Parse(file.Contents);
        return Assert.Single(document.RootElement.EnumerateArray()).Clone();
    }
}
