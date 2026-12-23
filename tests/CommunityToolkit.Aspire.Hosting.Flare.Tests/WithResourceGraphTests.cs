// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Aspire.Hosting;
using Aspire.Hosting.Utils;
using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.Flare.Tests;

public class WithResourceGraphTests
{
    private static IResourceBuilder<FlareResource> CreateFlare(IDistributedApplicationBuilder builder) =>
        builder.AddFlare("flare", builder.AddClickHouse("clickhouse"), builder.AddRedis("redis"));

    [Fact]
    public void WithoutResourceGraphNoProxyIsAdded()
    {
        using var builder = TestDistributedApplicationBuilder.Create();

        CreateFlare(builder);

        Assert.DoesNotContain(builder.Resources, resource => resource.Name == "flare-docker-proxy");
    }

    [Fact]
    public async Task WithResourceGraphAddsAReadOnlyDockerProxy()
    {
        using var builder = TestDistributedApplicationBuilder.Create();

        CreateFlare(builder).WithResourceGraph();

        var proxy = Assert.Single(builder.Resources.OfType<ContainerResource>(), resource => resource.Name == "flare-docker-proxy");
        var image = Assert.Single(proxy.Annotations.OfType<ContainerImageAnnotation>());
        Assert.Equal(FlareDockerProxyContainerImageTags.Registry, image.Registry);
        Assert.Equal(FlareDockerProxyContainerImageTags.Image, image.Image);
        Assert.Equal(FlareDockerProxyContainerImageTags.Tag, image.Tag);

        // The SP_* settings below are wollomatic/socket-proxy's; another proxy image would ignore them.
        Assert.Equal("wollomatic/socket-proxy", image.Image);

        var mount = Assert.Single(proxy.Annotations.OfType<ContainerMountAnnotation>());
        Assert.Equal("/var/run/docker.sock", mount.Source);
        Assert.Equal("/var/run/docker.sock", mount.Target);
        Assert.Equal(ContainerMountType.BindMount, mount.Type);
        Assert.True(mount.IsReadOnly);

        // The socket only admits root and the host's docker group.
        var args = await GetRuntimeArgsAsync(proxy);
        Assert.Equal(["--user", "0:0"], args);
    }

    [Fact]
    public async Task WithResourceGraphOnlyLetsTheApiConnectToTheProxy()
    {
        using var builder = TestDistributedApplicationBuilder.Create();

        CreateFlare(builder).WithResourceGraph();

        var proxy = Assert.Single(builder.Resources.OfType<ContainerResource>(), resource => resource.Name == "flare-docker-proxy");
        var config = await proxy.GetEnvironmentVariablesAsync(DistributedApplicationOperation.Publish);

        Assert.Equal("flare-api", config["SP_ALLOWFROM"]);
        Assert.Equal("0.0.0.0", config["SP_LISTENIP"]);

        // Only GET is allowlisted, so every other method is refused.
        Assert.DoesNotContain(config.Keys, key => key.StartsWith("SP_ALLOW_", StringComparison.Ordinal) && key != "SP_ALLOW_GET");
    }

    [Theory]
    [InlineData("/containers/json", true)]
    [InlineData("/v1.47/containers/json", true)]
    [InlineData("/containers/0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef/json", true)]
    [InlineData("/v1.47/containers/0123456789ab/json", true)]
    [InlineData("/containers/0123456789ab/archive", false)]
    [InlineData("/containers/0123456789ab/export", false)]
    [InlineData("/containers/0123456789ab/logs", false)]
    [InlineData("/containers/0123456789ab/json/../archive", false)]
    [InlineData("/containers/my-container/json", false)]
    [InlineData("/images/json", false)]
    [InlineData("/info", false)]
    public async Task WithResourceGraphAllowsOnlyListingAndInspectingContainers(string path, bool allowed)
    {
        using var builder = TestDistributedApplicationBuilder.Create();

        CreateFlare(builder).WithResourceGraph();

        var proxy = Assert.Single(builder.Resources.OfType<ContainerResource>(), resource => resource.Name == "flare-docker-proxy");
        var config = await proxy.GetEnvironmentVariablesAsync(DistributedApplicationOperation.Publish);

        // The proxy anchors the pattern at both ends.
        var pattern = new System.Text.RegularExpressions.Regex($"^{config["SP_ALLOW_GET"]}$");
        Assert.Equal(allowed, pattern.IsMatch(path));
    }

    [Fact]
    public async Task WithResourceGraphPointsTheApiAtTheProxy()
    {
        using var builder = TestDistributedApplicationBuilder.Create();

        var flare = CreateFlare(builder).WithResourceGraph();

        var config = await flare.Resource.Api.GetEnvironmentVariablesAsync(DistributedApplicationOperation.Publish);

        Assert.Equal("{flare-docker-proxy.bindings.http.url}", config["DockerResources__ProxyUrl"]);
        Assert.False(config.ContainsKey("KubernetesResources__Enabled"));
    }

    [Fact]
    public async Task WithResourceGraphLabelsEveryContainerInTheGraph()
    {
        using var builder = TestDistributedApplicationBuilder.Create();
        var clickhouse = builder.AddClickHouse("clickhouse");
        var redis = builder.AddRedis("redis");

        var flare = builder.AddFlare("flare", clickhouse, redis).WithResourceGraph();

        (ContainerResource Resource, string Role, string? Relationships)[] expected =
        [
            (flare.Resource, "ingest", "clickhouse:Reference,redis:Reference"),
            (flare.Resource.Api, "api", "clickhouse:Reference,redis:Reference"),
            (flare.Resource.AlertWorker, "alert-worker", "clickhouse:Reference,redis:Reference"),
            (flare.Resource.Dashboard, "dashboard", "api:Reference"),
            (clickhouse.Resource, "clickhouse", null),
            (redis.Resource, "redis", null),
        ];

        foreach (var (resource, role, relationships) in expected)
        {
            var args = await GetRuntimeArgsAsync(resource);

            Assert.Contains("flare.resource=true", args);
            Assert.Contains($"flare.role={role}", args);
            if (relationships is null)
            {
                Assert.DoesNotContain(args, arg => arg.StartsWith("flare.relationships=", StringComparison.Ordinal));
            }
            else
            {
                Assert.Contains($"flare.relationships={relationships}", args);
            }
        }
    }

    [Fact]
    public async Task WithResourceGraphUsesKubernetesWhenPublishingToKubernetes()
    {
        using var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish);
        builder.AddKubernetesEnvironment("k8s");

        var flare = CreateFlare(builder).WithResourceGraph();

        var config = await flare.Resource.Api.GetEnvironmentVariablesAsync(DistributedApplicationOperation.Publish);

        Assert.Equal("true", config["KubernetesResources__Enabled"]);
        Assert.False(config.ContainsKey("DockerResources__ProxyUrl"));
    }

    [Fact]
    public async Task WithResourceGraphSeesAKubernetesEnvironmentAddedLater()
    {
        using var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish);

        var flare = CreateFlare(builder).WithResourceGraph();
        builder.AddKubernetesEnvironment("k8s");

        var config = await flare.Resource.Api.GetEnvironmentVariablesAsync(DistributedApplicationOperation.Publish);

        Assert.Equal("true", config["KubernetesResources__Enabled"]);
    }

    [Fact]
    public async Task WithResourceGraphUsesDockerLocallyEvenWithAKubernetesEnvironment()
    {
        using var builder = TestDistributedApplicationBuilder.Create();
        builder.AddKubernetesEnvironment("k8s");

        var flare = CreateFlare(builder).WithResourceGraph();

        var config = await flare.Resource.Api.GetEnvironmentVariablesAsync(DistributedApplicationOperation.Publish);

        Assert.Equal("{flare-docker-proxy.bindings.http.url}", config["DockerResources__ProxyUrl"]);
        Assert.False(config.ContainsKey("KubernetesResources__Enabled"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithResourceGraphFollowsTheApisComputeEnvironment(bool apiOnKubernetes)
    {
        using var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish);
        var compose = builder.AddDockerComposeEnvironment("compose");
        var k8s = builder.AddKubernetesEnvironment("k8s");

        var flare = CreateFlare(builder).WithResourceGraph();
        var api = builder.CreateResourceBuilder(flare.Resource.Api);
        if (apiOnKubernetes)
        {
            api.WithComputeEnvironment(k8s);
        }
        else
        {
            api.WithComputeEnvironment(compose);
        }

        var config = await flare.Resource.Api.GetEnvironmentVariablesAsync(DistributedApplicationOperation.Publish);

        Assert.Equal(apiOnKubernetes, config.ContainsKey("KubernetesResources__Enabled"));
        Assert.Equal(!apiOnKubernetes, config.ContainsKey("DockerResources__ProxyUrl"));
    }

    [Fact]
    public void WithResourceGraphShouldThrowWhenBuilderIsNull()
    {
        IResourceBuilder<FlareResource> builder = null!;

        var action = () => builder.WithResourceGraph();

        var exception = Assert.Throws<ArgumentNullException>(action);
        Assert.Equal(nameof(builder), exception.ParamName);
    }

    private static async Task<List<string>> GetRuntimeArgsAsync(IResource resource)
    {
        var args = new List<string>();
        foreach (var annotation in resource.Annotations.OfType<ContainerRuntimeArgsCallbackAnnotation>())
        {
            var values = new List<object>();
            await annotation.Callback(new ContainerRuntimeArgsCallbackContext(values));
            args.AddRange(values.Select(value => value.ToString()!));
        }

        return args;
    }
}
