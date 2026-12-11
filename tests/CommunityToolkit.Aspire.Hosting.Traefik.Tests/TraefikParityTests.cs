// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable ASPIREPIPELINES003

using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Publishing;
using Microsoft.Extensions.DependencyInjection;
using YamlDotNet.Serialization;

using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.Traefik.Tests;

/// <summary>
/// Checks that the run-mode file provider configuration and the publish-time Docker labels describe the same routers,
/// services, and middlewares. They are written by separate renderers (<c>TraefikDynamicConfiguration</c> and
/// <c>TraefikDockerLabels</c>), so a setting that only one of them writes would make <c>aspire run</c> and the deployment
/// behave differently.
/// </summary>
/// <remarks>
/// Both are flattened to lowercase dotted keys under <c>http</c>, which is how the Docker provider reads labels:
/// <c>routers.api.rule</c>, <c>services.api.loadbalancer.passhostheader</c>, <c>middlewares.headers.headers.customrequestheaders.x-test</c>.
/// Only the parts that differ by design are left out: the backend address (a URL in the file, a port in the labels).
/// </remarks>
public class TraefikParityTests(ITestOutputHelper testOutputHelper)
{
    public static TheoryData<string> Scenarios => [nameof(ConfigureRouting), nameof(ConfigureMiddlewares), nameof(ConfigureLoadBalancer)];

    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task RunAndPublishWriteTheSameHttpConfiguration(string scenario)
    {
        var run = await GetRunConfigurationAsync(scenario);
        var publish = GetPublishConfiguration(scenario);

        Assert.NotEmpty(run);
        Assert.Equal(run, publish);
    }

    private static void Configure(string scenario, IDistributedApplicationBuilder builder, IResourceBuilder<TraefikResource> traefik)
    {
        switch (scenario)
        {
            case nameof(ConfigureRouting):
                ConfigureRouting(builder, traefik);
                break;
            case nameof(ConfigureMiddlewares):
                ConfigureMiddlewares(builder, traefik);
                break;
            case nameof(ConfigureLoadBalancer):
                ConfigureLoadBalancer(builder, traefik);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario));
        }
    }

    private static void ConfigureRouting(IDistributedApplicationBuilder builder, IResourceBuilder<TraefikResource> traefik)
    {
        traefik.WithEntryPoint("alt", targetPort: 8081, scheme: "http");

        builder.AddContainer("api", "myregistry/api")
            .WithHttpEndpoint(targetPort: 8080)
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"api.example.com");
                route.PathPrefix = "/api";
                route.StripPathPrefix = true;
                route.Methods.Add("GET");
                route.Methods.Add("POST");
                route.Headers["X-Tenant"] = "a";
                route.Priority = 10;
            })
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"alt.example.com");
                route.EntryPoint = "alt";
                route.RouterName = "api-alt";
            });
    }

    private static void ConfigureMiddlewares(IDistributedApplicationBuilder builder, IResourceBuilder<TraefikResource> traefik)
    {
        var headers = traefik.AddHeaders("headers", headers =>
        {
            headers.CustomRequestHeaders["X-Test"] = "1";
            headers.FrameDeny = true;
        });
        var compress = traefik.AddCompress("compress");
        var limit = traefik.AddRateLimit("limit", average: 100, burst: 50);
        var chain = traefik.AddChain("defaults", headers, compress);
        var replace = traefik.AddReplacePath("replace", "/v2");

        builder.AddContainer("api", "myregistry/api")
            .WithHttpEndpoint(targetPort: 8080)
            .WithTraefikRoute(traefik, "api.example.com", chain, limit, replace);
    }

    private static void ConfigureLoadBalancer(IDistributedApplicationBuilder builder, IResourceBuilder<TraefikResource> traefik)
    {
        builder.AddContainer("api", "myregistry/api")
            .WithHttpEndpoint(targetPort: 8080)
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"api.example.com");
                route.PassHostHeader = false;
                route.StickySession = new TraefikStickySessionOptions { CookieName = "affinity", Secure = true, SameSite = TraefikSameSiteMode.Lax, MaxAgeSeconds = 60 };
                route.HealthCheck = new TraefikHealthCheckOptions { Path = "/health", IntervalSeconds = 5, TimeoutSeconds = 2, Status = 200 };
            });
    }

    private async Task<SortedDictionary<string, string>> GetRunConfigurationAsync(string scenario)
    {
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var traefik = builder.AddTraefik("traefik");
        Configure(scenario, builder, traefik);

        using var app = builder.Build();

        foreach (var resource in builder.Resources.Where(r => r is not TraefikResource and not TraefikMiddlewareResource))
        {
            foreach (var endpoint in resource.Annotations.OfType<EndpointAnnotation>())
            {
                EndpointAllocation.Allocate(resource, endpoint.Name, hostPort: 50001, containerHost: resource.Name, containerPort: endpoint.TargetPort!.Value);
            }
        }

        TraefikRoutingSubscriber.ApplyRoutes(app.Services.GetRequiredService<DistributedApplicationModel>(), isPublishMode: false);

        var executionContext = app.Services.GetRequiredService<DistributedApplicationExecutionContext>();
        var yaml = await TraefikDynamicConfiguration.GenerateAsync(traefik.Resource, executionContext, CancellationToken.None);

        var document = new DeserializerBuilder().Build().Deserialize<Dictionary<object, object>>(yaml);
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Flatten(document["http"], prefix: null, result);

        // The file names each backend by URL; the labels only pin its port (see TraefikDockerLabels).
        foreach (var key in result.Keys.Where(k => k.Contains(".loadbalancer.servers", StringComparison.Ordinal)).ToList())
        {
            result.Remove(key);
        }

        return result;
    }

    private SortedDictionary<string, string> GetPublishConfiguration(string scenario)
    {
        using var workspace = TemporaryWorkspace.Create(testOutputHelper);
        var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish, workspace.Path);
        builder.Services.AddSingleton<IResourceContainerImageManager, MockImageBuilder>();

        builder.AddDockerComposeEnvironment("compose")
            .WithDashboard(enabled: false);

        var traefik = builder.AddTraefik("traefik");
        Configure(scenario, builder, traefik);

        using var app = builder.Build();
        app.Run();

        var compose = new DeserializerBuilder().Build()
            .Deserialize<Dictionary<object, object>>(File.ReadAllText(Path.Combine(workspace.Path, "docker-compose.yaml")));

        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var service in ((Dictionary<object, object>)compose["services"]).Values.Cast<Dictionary<object, object>>())
        {
            if (!service.TryGetValue("labels", out var labels))
            {
                continue;
            }

            foreach (var (key, value) in (Dictionary<object, object>)labels)
            {
                var name = ((string)key).ToLowerInvariant();
                if (!name.StartsWith("traefik.http.", StringComparison.Ordinal) || name.Contains(".loadbalancer.server.", StringComparison.Ordinal))
                {
                    continue;
                }

                // A middleware defined on several services has the same labels on each.
                result[name["traefik.http.".Length..]] = (string)value;
            }
        }

        // Labels switch the sticky cookie on with a key of its own, which the file expresses by the section.
        foreach (var key in result.Keys.Where(k => k.EndsWith(".loadbalancer.sticky.cookie", StringComparison.Ordinal)).ToList())
        {
            result.Remove(key);
        }

        return result;
    }

    private static void Flatten(object node, string? prefix, IDictionary<string, string> result)
    {
        switch (node)
        {
            case Dictionary<object, object> { Count: 0 }:
                // A middleware without options, such as `compress: {}`, is `=true` in labels.
                result[prefix!] = "true";
                break;
            case Dictionary<object, object> map:
                foreach (var (key, value) in map)
                {
                    var name = ((string)key).ToLowerInvariant();
                    Flatten(value, prefix is null ? name : $"{prefix}.{name}", result);
                }

                break;
            case List<object> list when list.All(item => item is string):
                result[prefix!] = string.Join(",", list.Cast<string>());
                break;
            case List<object> list:
                for (var i = 0; i < list.Count; i++)
                {
                    Flatten(list[i], $"{prefix}[{i}]", result);
                }

                break;
            default:
                result[prefix!] = (string)node;
                break;
        }
    }
}
