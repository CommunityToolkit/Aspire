using Aspire.Hosting;
using Aspire.Hosting.Utils;
using CommunityToolkit.Aspire.Hosting.RavenDB;
using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.RavenDB.Tests;

public class AddRavenDBTests
{
    [Fact]
    public void AddRavenServerResource()
    {
        var appBuilder = DistributedApplication.CreateBuilder();
        appBuilder.AddRavenDB("ravenServer");
        using var app = appBuilder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var serverResource = Assert.Single(appModel.Resources.OfType<RavenDBServerResource>());
        Assert.Equal("ravenServer", serverResource.Name);
        var image = Assert.Single(serverResource.Annotations.OfType<ContainerImageAnnotation>());
        Assert.Equal("docker.io", image.Registry);
        Assert.Equal("ravendb/ravendb", image.Image);
        Assert.Equal(RavenDBContainerImageTags.Tag, image.Tag);
    }

    [Fact]
    public void AddRavenServerAndDatabaseResource()
    {
        var appBuilder = DistributedApplication.CreateBuilder();
        appBuilder.AddRavenDB("ravenServer").AddDatabase(name: "ravenDatabase", databaseName: "TestDatabase");
        using var app = appBuilder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var serverResource = Assert.Single(appModel.Resources.OfType<RavenDBServerResource>());
        var databaseResource = Assert.Single(appModel.Resources.OfType<RavenDBDatabaseResource>());

        Assert.Equal("ravenServer", serverResource.Name);
        Assert.Equal("ravenDatabase", databaseResource.Name);
        Assert.Equal("TestDatabase", databaseResource.DatabaseName);
        Assert.True(serverResource.Databases.TryGetValue("ravenDatabase", out var databaseName));
        Assert.Equal("TestDatabase", databaseName);
    }

    [Fact]
    public void VerifyNonDefaultImageTag()
    {
        var tag = "windows-latest-lts";

        var builder = DistributedApplication.CreateBuilder();
        builder.AddRavenDB("raven").WithImageTag(tag);

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var resource = Assert.Single(appModel.Resources.OfType<RavenDBServerResource>());

        Assert.True(resource.TryGetAnnotationsOfType<ContainerImageAnnotation>(out var annotations));
        var annotation = Assert.Single(annotations);
        Assert.NotNull(annotation.Tag);
        Assert.Equal(tag, annotation.Tag);
    }

    [Fact]
    public void VerifyDefaultPorts()
    {
        var builder = DistributedApplication.CreateBuilder();
        builder.AddRavenDB("raven");

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var resource = Assert.Single(appModel.Resources.OfType<RavenDBServerResource>());

        var endpoint = Assert.Single(resource.Annotations.OfType<EndpointAnnotation>(), x => x.Name == resource.PrimaryEndpoint.EndpointName);
        var tcpEndpoint = Assert.Single(resource.Annotations.OfType<EndpointAnnotation>(), x => x.Name == resource.TcpEndpoint.EndpointName);

        Assert.Equal(8080, endpoint.TargetPort);
        Assert.Equal(38888, tcpEndpoint.TargetPort);
    }

    [Fact]
    public void SpecifiedDataVolumeNameIsUsed()
    {
        var builder = DistributedApplication.CreateBuilder();
        _ = builder.AddRavenDB("raven").WithDataVolume("data");

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var resource = Assert.Single(appModel.Resources.OfType<RavenDBServerResource>());

        Assert.True(resource.TryGetAnnotationsOfType<ContainerMountAnnotation>(out var annotations));

        var annotation = Assert.Single(annotations);

        Assert.Equal("data", annotation.Source);
    }

    [Theory]
    [InlineData("data")]
    [InlineData(null)]
    public void CorrectTargetPathOnVolumeMount(string? volumeName)
    {
        var builder = DistributedApplication.CreateBuilder();
        _ = builder.AddRavenDB("raven").WithDataVolume(volumeName);

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var resource = Assert.Single(appModel.Resources.OfType<RavenDBServerResource>());

        Assert.True(resource.TryGetAnnotationsOfType<ContainerMountAnnotation>(out var annotations));

        var annotation = Assert.Single(annotations);

        Assert.Equal("/var/lib/ravendb/data", annotation.Target);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadOnlyVolumeMount(bool isReadOnly)
    {
        var builder = DistributedApplication.CreateBuilder();
        _ = builder.AddRavenDB("raven").WithDataVolume(isReadOnly: isReadOnly);

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var resource = Assert.Single(appModel.Resources.OfType<RavenDBServerResource>());

        Assert.True(resource.TryGetAnnotationsOfType<ContainerMountAnnotation>(out var annotations));

        var annotation = Assert.Single(annotations);

        Assert.Equal(isReadOnly, annotation.IsReadOnly);
    }

    [Fact]
    public void CanAddRavenServerWithCustomPort()
    {
        var appBuilder = DistributedApplication.CreateBuilder();

        var settings = RavenDBServerSettings.Unsecured();
        settings.Port = 8081;

        appBuilder.AddRavenDB("ravenServer", serverSettings: settings);

        using var app = appBuilder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var serverResource = Assert.Single(appModel.Resources.OfType<RavenDBServerResource>());
        Assert.Equal("ravenServer", serverResource.Name);

        var httpEndpoint = serverResource.Annotations.OfType<EndpointAnnotation>().FirstOrDefault(e => e.Name == "http");
        Assert.Equal(settings.Port, httpEndpoint?.Port);
    }

    [Fact]
    public void CanAddRavenServerWithCustomTcpPort()
    {
        var appBuilder = DistributedApplication.CreateBuilder();

        var settings = RavenDBServerSettings.Unsecured();
        settings.TcpPort = 38889;

        appBuilder.AddRavenDB("ravenServer", serverSettings: settings);

        using var app = appBuilder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var serverResource = Assert.Single(appModel.Resources.OfType<RavenDBServerResource>());
        Assert.Equal("ravenServer", serverResource.Name);

        var tcpEndpoint = serverResource.Annotations.OfType<EndpointAnnotation>().FirstOrDefault(e => e.Name == "tcp");
        Assert.Equal(settings.TcpPort, tcpEndpoint?.Port);
    }

    [Fact]
    public async Task PublicTcpUrlPreservesLocalhostEndpointContext()
    {
        var builder = DistributedApplication.CreateBuilder();
        var raven = builder.AddRavenDB("raven")
            .WithTcpHostPort(40000);

        using var app = builder.Build();
        var endpoint = raven.Resource.TcpEndpoint.EndpointAnnotation;
        endpoint.AllocatedEndpoint = new AllocatedEndpoint(endpoint, "LOCALHOST-HOSTNAME", 40000);
        endpoint.AllAllocatedEndpoints.AddOrUpdateAllocatedEndpoint(
            KnownNetworkIdentifiers.DefaultAspireContainerNetwork,
            new AllocatedEndpoint(
                endpoint,
                "CONTAINER-HOSTNAME",
                endpoint.TargetPort!.Value,
                EndpointBindingMode.SingleAddress,
                networkId: KnownNetworkIdentifiers.DefaultAspireContainerNetwork));

        var environment = new Dictionary<string, object>();
        var callback = Assert.Single(raven.Resource.Annotations.OfType<EnvironmentCallbackAnnotation>());
        await callback.Callback(new EnvironmentCallbackContext(builder.ExecutionContext, environment));
        var publicTcpUrl = Assert.IsAssignableFrom<IValueProvider>(
            environment["RAVEN_PublicServerUrl_Tcp"]);

        var localhostUrl = await publicTcpUrl.GetValueAsync(new ValueProviderContext
        {
            ExecutionContext = builder.ExecutionContext,
            Network = KnownNetworkIdentifiers.LocalhostNetwork
        }, TestContext.Current.CancellationToken);
        var containerUrl = await publicTcpUrl.GetValueAsync(new ValueProviderContext
        {
            ExecutionContext = builder.ExecutionContext,
            Network = KnownNetworkIdentifiers.DefaultAspireContainerNetwork
        }, TestContext.Current.CancellationToken);

        Assert.Equal("tcp://LOCALHOST-HOSTNAME:40000", localhostUrl);
        Assert.Equal("tcp://LOCALHOST-HOSTNAME:40000", containerUrl);
    }

    [Fact]
    public void CanAddRavenServerWithLogVolume()
    {
        var builder = DistributedApplication.CreateBuilder();
        _ = builder.AddRavenDB("raven").WithLogVolume("logs");

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();
        var resource = Assert.Single(appModel.Resources.OfType<RavenDBServerResource>());

        Assert.True(resource.TryGetAnnotationsOfType<ContainerMountAnnotation>(out var annotations));

        var logMount = Assert.Single(annotations, a => a.Target == "/var/log/ravendb/logs");

        Assert.Equal("logs", logMount.Source);
    }

    [Fact]
    public void CanAddRavenServerWithLogBindMount()
    {
        var builder = DistributedApplication.CreateBuilder();
        var hostLogPath = "/host-logs/ravendb";

        _ = builder.AddRavenDB("raven").WithLogBindMount(hostLogPath);

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();
        var resource = Assert.Single(appModel.Resources.OfType<RavenDBServerResource>());

        Assert.True(resource.TryGetAnnotationsOfType<ContainerMountAnnotation>(out var annotations));

        var logMount = Assert.Single(annotations, a => a.Target == "/var/log/ravendb/logs");

        Assert.Equal(hostLogPath, logMount.Source);
        Assert.Equal("/var/log/ravendb/logs", logMount.Target);
    }

    [Theory]
    [InlineData("http://localhost:9534", "ravenDatabase",
        "http://localhost:9534/studio/index.html#databases/documents?&database=ravenDatabase")]
    [InlineData("http://localhost:9534/", "ravenDatabase", // trailing slash trimmed
        "http://localhost:9534/studio/index.html#databases/documents?&database=ravenDatabase")]
    [InlineData("https://my.domain", "My DB", // secured base + name needing escaping
        "https://my.domain/studio/index.html#databases/documents?&database=My%20DB")]
    public void BuildStudioUrl_ComposesExpectedLink(string baseUrl, string databaseName, string expected)
        => Assert.Equal(expected, global::Aspire.Hosting.RavenDBBuilderExtensions.BuildStudioUrl(baseUrl, databaseName));

    [Theory]
    [InlineData("tcp://localhost:9534", false, "http://localhost:9534")] // ForceTcpScheme -> normalized to http
    [InlineData("tcp://localhost:9534", true, "https://localhost:9534")] // ForceTcpScheme + secured -> https
    [InlineData("http://localhost:9534", false, "http://localhost:9534")] // already http -> unchanged
    [InlineData("https://localhost:9534", true, "https://localhost:9534")] // already https -> unchanged
    public void NormalizeToHttpBaseUrl_ForcesBrowserNavigableScheme(string endpointUrl, bool isSecured, string expected)
        => Assert.Equal(expected, global::Aspire.Hosting.RavenDBBuilderExtensions.NormalizeToHttpBaseUrl(endpointUrl, isSecured));
}
