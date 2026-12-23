// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Aspire.Hosting;
using Aspire.Hosting.Utils;
using YamlDotNet.RepresentationModel;

namespace CommunityToolkit.Aspire.Hosting.Flare.Tests;

// Runs the Docker Compose and Kubernetes publishers and checks what WithResourceGraph adds to their output.
public sealed class WithResourceGraphPublishTests : IDisposable
{
    private readonly string _outputPath = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "aspire-flare-tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_outputPath, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ComposeOutputLabelsTheGraphAndIsolatesTheProxy(bool environmentAddedLater)
    {
        using var builder = CreatePublishBuilder();
        if (!environmentAddedLater)
        {
            builder.AddDockerComposeEnvironment("compose");
        }

        builder.AddFlare("flare", builder.AddClickHouse("clickhouse"), builder.AddRedis("redis")).WithResourceGraph();

        if (environmentAddedLater)
        {
            builder.AddDockerComposeEnvironment("compose");
        }

        Publish(builder);

        var compose = LoadYaml(Path.Combine(_outputPath, "docker-compose.yaml"));
        var services = (YamlMappingNode)compose["services"];

        (string Service, string Role, string? Relationships)[] expected =
        [
            ("flare", "ingest", "clickhouse:Reference,redis:Reference"),
            ("flare-api", "api", "clickhouse:Reference,redis:Reference"),
            ("flare-alert-worker", "alert-worker", "clickhouse:Reference,redis:Reference"),
            ("flare-dashboard", "dashboard", "api:Reference"),
            ("clickhouse", "clickhouse", null),
            ("redis", "redis", null),
        ];

        foreach (var (service, role, relationships) in expected)
        {
            var labels = (YamlMappingNode)((YamlMappingNode)services[service])["labels"];
            Assert.Equal("true", Scalar(labels, "flare.resource"));
            Assert.Equal(role, Scalar(labels, "flare.role"));
            Assert.Equal(relationships, Scalar(labels, "flare.relationships"));
        }

        // The proxy is on its own internal network, which only the query API also joins.
        var proxy = (YamlMappingNode)services["flare-docker-proxy"];
        Assert.Equal(["flare-docker-proxy"], Sequence(proxy, "networks"));
        Assert.Equal("0:0", Scalar(proxy, "user"));
        Assert.Contains("flare-docker-proxy", Sequence((YamlMappingNode)services["flare-api"], "networks"));

        var otherServices = services.Children.Keys.Select(key => ((YamlScalarNode)key).Value!)
            .Where(name => name is not ("flare-api" or "flare-docker-proxy"));
        foreach (var name in otherServices)
        {
            Assert.DoesNotContain("flare-docker-proxy", Sequence((YamlMappingNode)services[name], "networks"));
        }

        var network = (YamlMappingNode)((YamlMappingNode)compose["networks"])["flare-docker-proxy"];
        Assert.Equal("true", Scalar(network, "internal"));
    }

    [Theory]
    [InlineData("flare")]
    [InlineData("Flare")]
    public void KubernetesOutputAddsRbacAndLeavesOutTheProxy(string name)
    {
        using var builder = CreatePublishBuilder();

        builder.AddFlare(name, builder.AddClickHouse("clickhouse"), builder.AddRedis("redis")).WithResourceGraph();

        // Added after WithResourceGraph on purpose: the environment still has to count.
        builder.AddKubernetesEnvironment("k8s");

        Publish(builder);

        var templates = Directory.GetFiles(Path.Combine(_outputPath, "templates"), "*.yaml", SearchOption.AllDirectories);
        Assert.DoesNotContain(templates, path => path.Contains("docker-proxy", StringComparison.OrdinalIgnoreCase));

        // Kubernetes object names must be lowercase, whatever the Aspire resource name is.
        var objectName = $"{name.ToLowerInvariant()}-resource-graph";
        var rbac = string.Join("\n", templates.Where(path => Path.GetFileName(path).StartsWith(objectName, StringComparison.Ordinal)).Select(File.ReadAllText));
        Assert.Contains("kind: \"ServiceAccount\"", rbac);
        Assert.Contains("kind: \"Role\"", rbac);
        Assert.Contains("kind: \"RoleBinding\"", rbac);
        Assert.Contains($"name: \"{objectName}\"", rbac);
        Assert.DoesNotContain(name + "-resource-graph", rbac.Replace(objectName, string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);

        var apiDeployment = File.ReadAllText(Assert.Single(templates, path =>
            Path.GetFileName(path) == "deployment.yaml" && Path.GetFileName(Path.GetDirectoryName(path))!.Equals($"{name}-api", StringComparison.OrdinalIgnoreCase)));
        Assert.Contains($"serviceAccountName: \"{objectName}\"", apiDeployment);
        Assert.Contains("flare.role: \"api\"", apiDeployment);
        Assert.Contains("flare.relationships: \"clickhouse:Reference,redis:Reference\"", apiDeployment);

        var apiConfig = File.ReadAllText(Assert.Single(templates, path =>
            Path.GetFileName(path) == "config.yaml" && Path.GetFileName(Path.GetDirectoryName(path))!.Equals($"{name}-api", StringComparison.OrdinalIgnoreCase)));
        Assert.Contains("KubernetesResources__Enabled", apiConfig);
        Assert.DoesNotContain("DockerResources__ProxyUrl", apiConfig);
    }

    private IDistributedApplicationTestingBuilder CreatePublishBuilder() =>
        TestDistributedApplicationBuilder.Create("AppHost:Operation=publish", $"Pipeline:OutputPath={_outputPath}", "Pipeline:Step=publish");

    private static void Publish(IDistributedApplicationTestingBuilder builder)
    {
        using var app = builder.Build();
        app.Run();
    }

    private static YamlMappingNode LoadYaml(string path)
    {
        var stream = new YamlStream();
        using var reader = new StreamReader(path);
        stream.Load(reader);
        return (YamlMappingNode)stream.Documents[0].RootNode;
    }

    private static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var value) ? ((YamlScalarNode)value).Value : null;

    private static List<string> Sequence(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var value)
            ? ((YamlSequenceNode)value).Children.Select(item => ((YamlScalarNode)item).Value!).ToList()
            : [];
}
