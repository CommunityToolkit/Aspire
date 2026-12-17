// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net.Sockets;
using Aspire.Hosting;
using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.OpenSearch.Tests;

public class AddOpenSearchTests
{
    [Fact]
    public async Task AddOpenSearchContainerWithDefaultsAddsAnnotationMetadata()
    {
        var appBuilder = DistributedApplication.CreateBuilder();

        var opensearch = appBuilder.AddOpenSearch("opensearch");

        using var app = appBuilder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var containerResource = Assert.Single(appModel.Resources.OfType<OpenSearchResource>());
        Assert.Equal("opensearch", containerResource.Name);

        var primaryEndpoint = Assert.Single(containerResource.Annotations.OfType<EndpointAnnotation>());
        Assert.Equal(9200, primaryEndpoint.TargetPort);
        Assert.False(primaryEndpoint.IsExternal);
        Assert.Equal("http", primaryEndpoint.Name);
        Assert.Null(primaryEndpoint.Port);
        Assert.Equal(ProtocolType.Tcp, primaryEndpoint.Protocol);
        Assert.Equal("http", primaryEndpoint.Transport);
        Assert.Equal("http", primaryEndpoint.UriScheme);

        var containerAnnotation = Assert.Single(containerResource.Annotations.OfType<ContainerImageAnnotation>());
        Assert.Equal(OpenSearchContainerImageTags.Tag, containerAnnotation.Tag);
        Assert.Equal(OpenSearchContainerImageTags.Image, containerAnnotation.Image);
        Assert.Equal(OpenSearchContainerImageTags.Registry, containerAnnotation.Registry);

        var config = await opensearch.Resource.GetEnvironmentVariablesAsync();

        Assert.Equal("single-node", config["discovery.type"]);
        Assert.Equal("true", config["DISABLE_SECURITY_PLUGIN"]);
        Assert.Equal("true", config["DISABLE_INSTALL_DEMO_CONFIG"]);
        Assert.Equal("-Xms512m -Xmx512m", config["OPENSEARCH_JAVA_OPTS"]);
    }

    [Fact]
    public void AddOpenSearchUsesProvidedPort()
    {
        var appBuilder = DistributedApplication.CreateBuilder();

        var opensearch = appBuilder.AddOpenSearch("opensearch", port: 19200);

        var endpoint = Assert.Single(opensearch.Resource.Annotations.OfType<EndpointAnnotation>());
        Assert.Equal(19200, endpoint.Port);
    }

    [Fact]
    public void WithHostPortSetsEndpointPort()
    {
        var appBuilder = DistributedApplication.CreateBuilder();

        var opensearch = appBuilder.AddOpenSearch("opensearch").WithHostPort(19201);

        var endpoint = Assert.Single(opensearch.Resource.Annotations.OfType<EndpointAnnotation>());
        Assert.Equal(19201, endpoint.Port);
    }

    [Fact]
    public async Task JavaOptionsCanBeOverridden()
    {
        var appBuilder = DistributedApplication.CreateBuilder();

        var opensearch = appBuilder.AddOpenSearch("opensearch")
            .WithEnvironment("OPENSEARCH_JAVA_OPTS", "-Xms1g -Xmx1g");

        var config = await opensearch.Resource.GetEnvironmentVariablesAsync();
        Assert.Equal("-Xms1g -Xmx1g", config["OPENSEARCH_JAVA_OPTS"]);
    }

    [Fact]
    public async Task OpenSearchCreatesConnectionString()
    {
        var appBuilder = DistributedApplication.CreateBuilder();
        appBuilder
            .AddOpenSearch("opensearch")
            .WithEndpoint("http", e => e.AllocatedEndpoint = new AllocatedEndpoint(e, "localhost", 27020));

        using var app = appBuilder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var connectionStringResource = Assert.Single(appModel.Resources.OfType<OpenSearchResource>()) as IResourceWithConnectionString;
        var connectionString = await connectionStringResource.GetConnectionStringAsync();

        Assert.Equal("http://localhost:27020", connectionString);
        Assert.Equal("http://{opensearch.bindings.http.host}:{opensearch.bindings.http.port}", connectionStringResource.ConnectionStringExpression.ValueExpression);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithDataMountsDataDirectory(bool useVolume)
    {
        var appBuilder = DistributedApplication.CreateBuilder();

        var opensearch = appBuilder.AddOpenSearch("opensearch");

        if (useVolume)
        {
            opensearch.WithDataVolume("opensearch-data");
        }
        else
        {
            opensearch.WithDataBindMount("opensearch-data");
        }

        var mount = Assert.Single(opensearch.Resource.Annotations.OfType<ContainerMountAnnotation>());
        Assert.Equal("/usr/share/opensearch/data", mount.Target);
        Assert.Equal(useVolume ? ContainerMountType.Volume : ContainerMountType.BindMount, mount.Type);
    }

    [Fact]
    public void ResourceExposesConnectionProperties()
    {
        var appBuilder = DistributedApplication.CreateBuilder();

        var opensearch = appBuilder.AddOpenSearch("opensearch");

        var properties = ((IResourceWithConnectionString)opensearch.Resource).GetConnectionProperties().Select(p => p.Key);

        Assert.Equal(["Host", "Port", "Uri"], properties);
    }
}
