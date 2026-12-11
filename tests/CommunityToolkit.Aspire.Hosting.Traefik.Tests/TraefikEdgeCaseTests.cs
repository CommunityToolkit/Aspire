// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable ASPIREPIPELINES003

using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Publishing;
using Microsoft.Extensions.DependencyInjection;

using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.Traefik.Tests;

/// <summary>
/// Covers combinations of settings whose order or naming used to break the generated configuration.
/// </summary>
public class TraefikEdgeCaseTests(ITestOutputHelper testOutputHelper)
{
    [Fact]
    public void PublishedTraefikUrlUsesHttpsPortWhenLetsEncryptIsConfiguredAfterIt()
    {
        using var workspace = TemporaryWorkspace.Create(testOutputHelper);
        var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish, workspace.Path);
        builder.Services.AddSingleton<IResourceContainerImageManager, MockImageBuilder>();

        builder.AddDockerComposeEnvironment("compose")
            .WithDashboard(enabled: false);

        var traefik = builder.AddTraefik("traefik")
            .WithHostHttpsPort(8443);

        var api = builder.AddContainer("api", "myregistry/api")
            .WithHttpEndpoint(targetPort: 8080)
            .WithTraefikRoute(traefik, "api.example.com");

        // `web` is still the default entry point here, on the standard port 80.
        api.WithEnvironment("PUBLIC_URL", api.GetTraefikUrl());
        traefik.WithLetsEncrypt("admin@example.com");

        using var app = builder.Build();
        app.Run();

        var compose = File.ReadAllText(Path.Combine(workspace.Path, "docker-compose.yaml"));
        Assert.Contains("PUBLIC_URL: \"https://api.example.com:8443\"", compose);
    }

    [Theory]
    [InlineData(true, null, "https://api.example.com")]
    [InlineData(false, null, "https://api.example.com")]
    [InlineData(true, 8443, "https://api.example.com:8443")]
    [InlineData(false, 8443, "https://api.example.com:8443")]
    public void PublishedTraefikUrlFollowsLetsEncryptCalledBeforeOrAfterIt(bool letsEncryptFirst, int? httpsPort, string expected)
    {
        using var workspace = TemporaryWorkspace.Create(testOutputHelper);
        var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish, workspace.Path);
        builder.Services.AddSingleton<IResourceContainerImageManager, MockImageBuilder>();

        builder.AddDockerComposeEnvironment("compose")
            .WithDashboard(enabled: false);

        // A non-standard HTTP port too, so a URL taken before WithLetsEncrypt has a port for `web` that must not stick.
        var traefik = builder.AddTraefik("traefik")
            .WithHostPort(8080)
            .WithHostHttpsPort(httpsPort);

        if (letsEncryptFirst)
        {
            traefik.WithLetsEncrypt("admin@example.com");
        }

        var api = builder.AddContainer("api", "myregistry/api")
            .WithHttpEndpoint(targetPort: 8080)
            .WithTraefikRoute(traefik, "api.example.com");
        api.WithEnvironment("PUBLIC_URL", api.GetTraefikUrl());

        if (!letsEncryptFirst)
        {
            traefik.WithLetsEncrypt("admin@example.com");
        }

        using var app = builder.Build();
        app.Run();

        var compose = File.ReadAllText(Path.Combine(workspace.Path, "docker-compose.yaml"));
        Assert.Contains($"PUBLIC_URL: \"{expected}\"", compose);
    }

    [Fact]
    public async Task PublishedTraefikUrlTakenBeforeItsPortChangesThrows()
    {
        using var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish);

        var traefik = builder.AddTraefik("traefik")
            .WithLetsEncrypt("admin@example.com");

        var api = builder.AddContainer("api", "myregistry/api")
            .WithHttpEndpoint(targetPort: 8080)
            .WithTraefikRoute(traefik, "api.example.com");
        var url = api.GetTraefikUrl();

        // The Docker Compose publisher writes the port when the URL is built, so a later port can't be followed, and
        // evaluating the URL fails instead of pointing at the wrong port.
        traefik.WithHostHttpsPort(8443);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await url.GetValueAsync(CancellationToken.None));
        Assert.Contains("before calling GetTraefikUrl", exception.Message);
    }

    [Fact]
    public void PublishHttpAndTcpRoutersWhoseVariableNamesWouldMatchKeepBothTargetPorts()
    {
        using var workspace = TemporaryWorkspace.Create(testOutputHelper);
        var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish, workspace.Path);
        builder.Services.AddSingleton<IResourceContainerImageManager, MockImageBuilder>();

        builder.AddDockerComposeEnvironment("compose")
            .WithDashboard(enabled: false);

        var traefik = builder.AddTraefik("traefik")
            .WithEntryPoint("pg", targetPort: 5432);

        // One resource with the HTTP router `tcp-db` and the TCP router `db`: without the protocol in the variable
        // names, both target ports would go through ASPIRE_TRAEFIK_TARGET_PORT_TCP_DB.
        builder.AddContainer("svc", "image")
            .WithHttpEndpoint(targetPort: 8080)
            .WithEndpoint(targetPort: 5432, name: "tcp")
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"web.example.com");
                route.RouterName = "tcp-db";
            })
            .WithTraefikTcpRoute(traefik, route =>
            {
                route.EntryPoint = "pg";
                route.EndpointName = "tcp";
                route.RouterName = "db";
            });

        using var app = builder.Build();
        app.Run();

        var compose = File.ReadAllText(Path.Combine(workspace.Path, "docker-compose.yaml"));
        Assert.Contains("traefik.http.services.tcp-db.loadbalancer.server.port: \"8080\"", compose);
        Assert.Contains("traefik.tcp.services.db.loadbalancer.server.port: \"5432\"", compose);
        Assert.DoesNotContain("ASPIRE_TRAEFIK_TARGET_PORT_", compose);
    }

    [Fact]
    public async Task RunModeAcceptsTheSameEndpointExpressionInTwoMiddlewareOptions()
    {
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var traefik = builder.AddTraefik("traefik");

        var auth = builder.AddContainer("auth", "myregistry/auth")
            .WithHttpEndpoint(targetPort: 9000);

        var url = ReferenceExpression.Create($"{auth.GetEndpoint("http")}/x");
        traefik.AddMiddleware("check", "forwardAuth")
            .WithOption("address", url)
            .WithOption("authResponseHeadersRegex", url);

        using var app = builder.Build();

        EndpointAllocation.Allocate(auth.Resource, "http", hostPort: 50001, containerHost: "auth", containerPort: 9000);

        TraefikRoutingSubscriber.ApplyRoutes(app.Services.GetRequiredService<DistributedApplicationModel>(), isPublishMode: false);

        var env = await EnvironmentVariableEvaluator.GetEnvironmentVariablesAsync(traefik.Resource, DistributedApplicationOperation.Run, app.Services);
        var executionContext = app.Services.GetRequiredService<DistributedApplicationExecutionContext>();
        var yaml = await TraefikDynamicConfiguration.GenerateAsync(traefik.Resource, executionContext, CancellationToken.None);

        Assert.Equal("http://auth:9000/x", env["ASPIRE_TRAEFIK_MIDDLEWARE_CHECK_1"]);
        Assert.Equal("http://auth:9000/x", env["ASPIRE_TRAEFIK_MIDDLEWARE_CHECK_2"]);
        Assert.Contains("address: http://auth:9000/x", yaml);
        Assert.Contains("authResponseHeadersRegex: http://auth:9000/x", yaml);
    }

    [Fact]
    public async Task RunModeHttpAndTcpRoutersWhoseVariableNamesWouldMatchKeepBothBackends()
    {
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var traefik = builder.AddTraefik("traefik")
            .WithEntryPoint("pg", targetPort: 5432);

        // The HTTP router `tcp-db` and the TCP router `db` used to share ASPIRE_TRAEFIK_BACKEND_TCP_DB.
        var web = builder.AddContainer("tcp-db", "image")
            .WithHttpEndpoint(targetPort: 80)
            .WithTraefikRoute(traefik, "web.dev.localhost");

        var db = builder.AddContainer("db", "postgres")
            .WithEndpoint(targetPort: 5432, name: "tcp")
            .WithTraefikTcpRoute(traefik, "pg");

        using var app = builder.Build();

        EndpointAllocation.Allocate(web.Resource, "http", hostPort: 50001, containerHost: "tcp-db", containerPort: 80);
        EndpointAllocation.Allocate(db.Resource, "tcp", hostPort: 50002, containerHost: "db", containerPort: 5432);

        TraefikRoutingSubscriber.ApplyRoutes(app.Services.GetRequiredService<DistributedApplicationModel>(), isPublishMode: false);

        var env = await EnvironmentVariableEvaluator.GetEnvironmentVariablesAsync(traefik.Resource, DistributedApplicationOperation.Run, app.Services);

        Assert.Equal("http://tcp-db:80", env["ASPIRE_TRAEFIK_BACKEND_HTTP_TCP_DB"]);
        Assert.Equal("db:5432", env["ASPIRE_TRAEFIK_BACKEND_TCP_DB"]);
    }

    [Fact]
    public void PublishAcceptsTheSameEndpointExpressionInTwoMiddlewareOptions()
    {
        using var workspace = TemporaryWorkspace.Create(testOutputHelper);
        var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish, workspace.Path);
        builder.Services.AddSingleton<IResourceContainerImageManager, MockImageBuilder>();

        builder.AddDockerComposeEnvironment("compose")
            .WithDashboard(enabled: false);

        var traefik = builder.AddTraefik("traefik");

        var auth = builder.AddContainer("auth", "myregistry/auth")
            .WithHttpEndpoint(targetPort: 9000);

        var url = ReferenceExpression.Create($"{auth.GetEndpoint("http")}/x");
        var check = traefik.AddMiddleware("check", "forwardAuth")
            .WithOption("address", url)
            .WithOption("authResponseHeadersRegex", url);

        builder.AddContainer("api", "myregistry/api")
            .WithHttpEndpoint(targetPort: 8080)
            .WithTraefikRoute(traefik, "api.example.com", check);

        using var app = builder.Build();
        app.Run();

        var compose = File.ReadAllText(Path.Combine(workspace.Path, "docker-compose.yaml"));
        Assert.Contains("traefik.http.middlewares.check.forwardAuth.address: \"http://auth:9000/x\"", compose);
        Assert.Contains("traefik.http.middlewares.check.forwardAuth.authResponseHeadersRegex: \"http://auth:9000/x\"", compose);
        Assert.DoesNotContain("ASPIRE_TRAEFIK_MIDDLEWARE_", compose);
    }

    [Fact]
    public async Task RunModeRouteOnAnEntryPointOfTheExternalTraefikUsesTheManagedOne()
    {
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var traefik = builder.AddTraefik("traefik")
            .PublishAsExternal("proxy", "https")
            .WithExternalEntryPoint("http", isTls: false);

        var api = builder.AddContainer("api", "image")
            .WithHttpEndpoint(targetPort: 8080)
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"api.dev.localhost");
                route.EntryPoint = "http";
            });

        using var app = builder.Build();

        EndpointAllocation.Allocate(api.Resource, "http", hostPort: 50001, containerHost: "api", containerPort: 8080);
        EndpointAllocation.Allocate(traefik.Resource, "web", hostPort: 8000, containerHost: "traefik", containerPort: 80);

        TraefikRoutingSubscriber.ApplyRoutes(app.Services.GetRequiredService<DistributedApplicationModel>(), isPublishMode: false);

        var executionContext = app.Services.GetRequiredService<DistributedApplicationExecutionContext>();
        var yaml = await TraefikDynamicConfiguration.GenerateAsync(traefik.Resource, executionContext, CancellationToken.None);

        Assert.Contains("entryPoints:\n      - web\n", yaml);
        Assert.Equal("http://api.dev.localhost:8000", await api.GetTraefikUrl().GetValueAsync(CancellationToken.None));
    }

    [Fact]
    public void SignInRouteGetsTheCertificateResolverOfTheProtectedRoute()
    {
        using var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish);

        var traefik = builder.AddTraefik("traefik")
            .WithLetsEncrypt("admin@example.com", resolverName: "le")
            .PublishAsExternal("proxy", "websecure");
        var sso = traefik.AddOAuth2ProxyForwardAuth("sso", ReferenceExpression.Create($"https://login.example.com"), "client", builder.AddParameter("client-secret", "secret", secret: true));

        builder.AddContainer("api", "image")
            .WithHttpEndpoint(targetPort: 8080)
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"api.example.com");
                route.CertResolver = "le";
                route.Middlewares.Add(sso.Resource);
            });

        using var app = builder.Build();

        TraefikRoutingSubscriber.ApplyRoutes(app.Services.GetRequiredService<DistributedApplicationModel>(), isPublishMode: true);

        var proxy = builder.Resources.OfType<ContainerResource>().Single(r => r.Name == "sso-proxy");
        var signIn = Assert.Single(proxy.Annotations.OfType<TraefikRouteAnnotation>(), a => a.IsSignInRoute);
        Assert.Equal("le", signIn.Options.CertResolver);
    }

    [Fact]
    public void PublishMapsUdpOnlyToTheHostPortOfTheUdpEntryPoint()
    {
        using var workspace = TemporaryWorkspace.Create(testOutputHelper);
        var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish, workspace.Path);
        builder.Services.AddSingleton<IResourceContainerImageManager, MockImageBuilder>();

        builder.AddDockerComposeEnvironment("compose")
            .WithDashboard(enabled: false);

        builder.AddTraefik("traefik")
            .WithEntryPoint("dns-tcp", 53, port: 5353)
            .WithEntryPoint("dns", 53, port: 5354, scheme: "udp");

        using var app = builder.Build();
        app.Run();

        var compose = File.ReadAllText(Path.Combine(workspace.Path, "docker-compose.yaml"));
        Assert.Contains("- \"5353:53\"\n", compose);
        Assert.Contains("- \"5354:53/udp\"\n", compose);
        Assert.DoesNotContain("5353:53/udp", compose);
        Assert.DoesNotContain("- \"5354:53\"\n", compose);
    }

    [Fact]
    public void MiddlewareOnResourceWithOnlyTcpRoutesThrows()
    {
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var traefik = builder.AddTraefik("traefik")
            .WithEntryPoint("pg", targetPort: 5432);
        var auth = traefik.AddMiddleware("auth", "basicAuth");

        builder.AddContainer("db", "postgres")
            .WithEndpoint(targetPort: 5432, name: "tcp")
            .WithTraefikTcpRoute(traefik, "pg")
            .WithTraefikMiddleware(auth);

        using var app = builder.Build();

        var exception = Assert.Throws<InvalidOperationException>(() => TraefikRoutingSubscriber.ApplyRoutes(app.Services.GetRequiredService<DistributedApplicationModel>(), isPublishMode: false));
        Assert.Equal("Resource 'db' uses the Traefik middleware 'auth' of 'traefik', but has no HTTP route through 'traefik'.", exception.Message);
    }

    [Theory]
    [InlineData("WebSecure")]
    [InlineData("WEB")]
    [InlineData("Traefik")]
    public void WithEntryPointRejectsReservedNamesInAnyCase(string name)
    {
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var traefik = builder.AddTraefik("traefik");

        var exception = Assert.Throws<ArgumentException>(() => traefik.WithEntryPoint(name, 8443));
        Assert.Equal("name", exception.ParamName);
    }

    [Theory]
    [InlineData("web secure", null, "entryPoint")]
    [InlineData("websecure", "lets encrypt", "certResolver")]
    public void PolyglotPublishAsExternalValidatesStringNames(string entryPoint, string? certResolver, string parameterName)
    {
        using var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish);

        var traefik = builder.AddTraefik("traefik");

        var exception = Assert.Throws<ArgumentException>(() => traefik.PublishAsExternalPolyglot("proxy", entryPoint, certResolver));
        Assert.Equal(parameterName, exception.ParamName);
    }

    [Fact]
    public async Task DynamicConfigurationEscapesGoTemplateDelimiters()
    {
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var traefik = builder.AddTraefik("traefik");
        traefik.AddMiddleware("headers", "headers")
            .WithOption("customRequestHeaders.X-Template", "{{ .Foo }}");

        using var app = builder.Build();

        TraefikRoutingSubscriber.ApplyRoutes(app.Services.GetRequiredService<DistributedApplicationModel>(), isPublishMode: false);

        var executionContext = app.Services.GetRequiredService<DistributedApplicationExecutionContext>();
        var yaml = await TraefikDynamicConfiguration.GenerateAsync(traefik.Resource, executionContext, CancellationToken.None);

        Assert.Contains("X-Template: '{{\"{{\"}} .Foo }}'", yaml);
    }

    [Fact]
    public async Task OAuth2ProxyCookieIsSecureWhenEveryProtectedRouteUsesACustomHttpsEntryPoint()
    {
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var traefik = builder.AddTraefik("traefik")
            .WithEntryPoint("secure", 8443, scheme: "https");
        var sso = traefik.AddOAuth2ProxyForwardAuth("sso", ReferenceExpression.Create($"https://login.example.com"), "client", builder.AddParameter("client-secret", "secret", secret: true));

        builder.AddContainer("app", "image")
            .WithHttpEndpoint(targetPort: 8080)
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"secure.dev.localhost");
                route.EntryPoint = "secure";
                route.Middlewares.Add(sso.Resource);
            });

        using var app = builder.Build();

        EndpointAllocation.Allocate(traefik.Resource, "web", hostPort: 8000, containerHost: "traefik", containerPort: 80);
        EndpointAllocation.Allocate(traefik.Resource, "secure", hostPort: 8443, containerHost: "traefik", containerPort: 8443);

        TraefikRoutingSubscriber.ApplyRoutes(app.Services.GetRequiredService<DistributedApplicationModel>(), isPublishMode: false);

        var proxy = builder.Resources.OfType<ContainerResource>().Single(r => r.Name == "sso-proxy");
        var args = await ArgumentEvaluator.GetArgumentListAsync(proxy, app.Services);

        Assert.Contains("--cookie-secure=true", args);
    }
}
