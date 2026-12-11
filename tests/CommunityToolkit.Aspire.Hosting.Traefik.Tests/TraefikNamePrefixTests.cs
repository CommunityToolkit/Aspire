// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable ASPIREPIPELINES003

using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Publishing;
using Microsoft.Extensions.DependencyInjection;

using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.Traefik.Tests;

/// <summary>
/// Covers the name prefix of <c>PublishAsExternal</c>, which keeps the names of applications that share an external
/// Traefik apart.
/// </summary>
public class TraefikNamePrefixTests(ITestOutputHelper testOutputHelper)
{
    [Fact]
    public async Task PublishAsExternalWithNamePrefixPrefixesEveryGeneratedName()
    {
        using var workspace = TemporaryWorkspace.Create(testOutputHelper);
        var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish, workspace.Path);
        builder.Services.AddSingleton<IResourceContainerImageManager, MockImageBuilder>();

        builder.AddDockerComposeEnvironment("compose")
            .WithDashboard(enabled: false);

        var traefik = builder.AddTraefik("traefik")
            .WithEntryPoint("pg", targetPort: 5432)
            .PublishAsExternal("proxy", "websecure", "letsencrypt", namePrefix: "shop");

        var pages = builder.AddContainer("pages", "myregistry/pages")
            .WithHttpEndpoint(targetPort: 80)
            .WithTraefikRoute(traefik, "pages.example.com");

        var headers = traefik.AddSecurityHeaders("headers");
        var compress = traefik.AddCompress("compress");
        var chain = traefik.AddChain("defaults", headers, compress);
        var errors = traefik.AddErrorPages("errors", ["500-599"], pages);

        builder.AddContainer("api", "myregistry/api")
            .WithHttpEndpoint(targetPort: 8080)
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"api.example.com");
                route.PathPrefix = "/api";
                route.StripPathPrefix = true;
                route.Middlewares.Add(chain.Resource);
                route.Middlewares.Add(errors.Resource);
            });

        builder.AddContainer("db", "postgres")
            .WithEndpoint(targetPort: 5432, name: "tcp")
            .WithTraefikTcpRoute(traefik, "pg");

        using var app = builder.Build();
        app.Run();

        await Verify(File.ReadAllText(Path.Combine(workspace.Path, "docker-compose.yaml")), "yaml");
    }

    [Fact]
    public async Task NamePrefixDoesNotChangeRunMode()
    {
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var traefik = builder.AddTraefik("traefik")
            .PublishAsExternal("proxy", namePrefix: "shop");

        var api = builder.AddContainer("api", "image")
            .WithHttpEndpoint(targetPort: 8080)
            .WithTraefikRoute(traefik, "api.dev.localhost");

        using var app = builder.Build();

        EndpointAllocation.Allocate(api.Resource, "http", hostPort: 50001, containerHost: "api", containerPort: 8080);

        TraefikRoutingSubscriber.ApplyRoutes(app.Services.GetRequiredService<DistributedApplicationModel>(), isPublishMode: false);

        var executionContext = app.Services.GetRequiredService<DistributedApplicationExecutionContext>();
        var yaml = await TraefikDynamicConfiguration.GenerateAsync(traefik.Resource, executionContext, CancellationToken.None);

        Assert.Contains("\n    api:\n", yaml);
        Assert.DoesNotContain("shop", yaml);
    }

    [Theory]
    [InlineData("shop.v1")]
    [InlineData("-shop")]
    [InlineData("shop app")]
    public void PublishAsExternalRejectsInvalidNamePrefix(string namePrefix)
    {
        using var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish);

        var traefik = builder.AddTraefik("traefik");

        var exception = Assert.Throws<ArgumentException>(() => traefik.PublishAsExternal("proxy", namePrefix: namePrefix));
        Assert.Equal("namePrefix", exception.ParamName);
    }
}
