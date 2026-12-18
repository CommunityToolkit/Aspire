// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Eventing;
using Aspire.Hosting.Lifecycle;
using Aspire.Hosting.Utils;
using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.Dapr.Tests;

public class DaprTests
{
    [Fact]
    public async Task DaprPortEnvironmentVariablesAreDeferredUntilEndpointsAreAllocated()
    {
        using var builder = TestDistributedApplicationBuilder.Create();

        builder.AddDapr(options => options.DaprPath = "dapr");
        builder.AddContainer("name", "image").WithDaprSidecar();

        await using var app = await builder.BuildAsync(TestContext.Current.CancellationToken);

        var lifecycleHook = Assert.Single(app.Services.GetServices<IDistributedApplicationEventingSubscriber>()
            .OfType<DaprDistributedApplicationLifecycleHook>());
        await lifecycleHook.SubscribeAsync(builder.Eventing, builder.ExecutionContext, TestContext.Current.CancellationToken);

        var model = app.Services.GetRequiredService<DistributedApplicationModel>();
        await builder.Eventing.PublishAsync(
            new BeforeStartEvent(app.Services, model),
            TestContext.Current.CancellationToken);

        var resource = Assert.Single(model.Resources.OfType<ContainerResource>());
        var daprCli = Assert.Single(model.Resources.OfType<ExecutableResource>());
        Assert.True(daprCli.TryGetEndpoints(out var endpoints));

        var http = daprCli.GetEndpoint("http");
        var grpc = daprCli.GetEndpoint("grpc");
        Assert.False(http.IsAllocated);
        Assert.False(grpc.IsAllocated);

        var environment = new Dictionary<string, object>();
        var callback = Assert.Single(resource.Annotations.OfType<EnvironmentCallbackAnnotation>());
        await callback.Callback(new EnvironmentCallbackContext(builder.ExecutionContext, environment));

        var httpPort = Assert.IsAssignableFrom<IValueProvider>(environment["DAPR_HTTP_PORT"]);
        var grpcPort = Assert.IsAssignableFrom<IValueProvider>(environment["DAPR_GRPC_PORT"]);

        var ports = new Dictionary<string, (int HostPort, string TargetPort)>
        {
            ["http"] = (3500, "35000"),
            ["grpc"] = (50001, "50002"),
            ["metrics"] = (9090, "9091")
        };

        foreach (var endpoint in endpoints)
        {
            var (hostPort, targetPort) = ports[endpoint.Name];
            endpoint.AllocatedEndpoint = new(endpoint, "localhost", hostPort, targetPortExpression: targetPort);
        }

        Assert.Equal("3500", await httpPort.GetValueAsync(TestContext.Current.CancellationToken));
        Assert.Equal("50001", await grpcPort.GetValueAsync(TestContext.Current.CancellationToken));
        Assert.Equal("35000", await http.Property(EndpointProperty.TargetPort).GetValueAsync(TestContext.Current.CancellationToken));
        Assert.Equal("50002", await grpc.Property(EndpointProperty.TargetPort).GetValueAsync(TestContext.Current.CancellationToken));
    }

    [Fact(Skip = "Unblocking first round of work on Aspire 13")]
    public async Task WithDaprSideCarAddsAnnotationAndSidecarResource()
    {
        using var builder = TestDistributedApplicationBuilder.Create();

        builder.AddDapr(o =>
        {
            // Fake path to avoid throwing
            o.DaprPath = "dapr";
        });

        builder.AddContainer("name", "image")
            .WithEndpoint("http", e =>
            {
                e.Port = 8000;
                e.AllocatedEndpoint = new(e, "localhost", 80);
            })
            .WithDaprSidecar();

        using var app = builder.Build();

        await app.StartAsync();

        var model = app.Services.GetRequiredService<DistributedApplicationModel>();

        Assert.Equal(3, model.Resources.Count);
        var container = Assert.Single(model.Resources.OfType<ContainerResource>());
        var sidecarResource = Assert.Single(model.Resources.OfType<IDaprSidecarResource>());
        var sideCarCli = Assert.Single(model.Resources.OfType<ExecutableResource>());

        Assert.True(sideCarCli.TryGetEndpoints(out var endpoints));

        var ports = new Dictionary<string, int>
        {
            ["http"] = 3500,
            ["grpc"] = 50001,
            ["metrics"] = 9090
        };

        foreach (var e in endpoints)
        {
            e.AllocatedEndpoint = new(e, "localhost", ports[e.Name], targetPortExpression: $$$"""{{- portForServing "{{{e.Name}}}" -}}""");
        }

        var config = await container.GetEnvironmentVariablesAsync(DistributedApplicationOperation.Run);
        var sidecarArgs = await sideCarCli.GetArgumentListAsync();

        Assert.Equal("3500", config["DAPR_HTTP_PORT"]);
        Assert.Equal("50001", config["DAPR_GRPC_PORT"]);

        Assert.Equal("http://host.docker.internal:3500", config["DAPR_HTTP_ENDPOINT"]);
        Assert.Equal("http://host.docker.internal:50001", config["DAPR_GRPC_ENDPOINT"]);

        var expectedArgs = new[]
        {
            "run",
            "--app-id",
            "name",
            "--app-port",
            "80",
            "--dapr-grpc-port",
            "{{- portForServing \"grpc\" -}}",
            "--dapr-http-port",
            "{{- portForServing \"http\" -}}",
            "--metrics-port",
            "{{- portForServing \"metrics\" -}}",
            "--app-channel-address",
            "localhost",
            "--app-protocol",
            "http"
        };

        Assert.Equal(expectedArgs, sidecarArgs);
        Assert.NotNull(container.Annotations.OfType<DaprSidecarAnnotation>());
    }

    [Theory(Skip = "Unblocking first round of work on Aspire 13")]
    [InlineData("https", "https", 555, "https", "localhost", 555)]
    [InlineData(null, null, null, "http", "localhost", 8000)]
    [InlineData("https", null, null, "https", "localhost", 8001)]
    [InlineData(null, "https", null, "https", "localhost", 8001)]
    [InlineData(null, null, 555, "http", "localhost", 555)]
    [InlineData("https", "http", null, "https", "localhost", 8000)]
    public async Task WithDaprSideCarAddsAnnotationBasedOnTheSidecarAppOptions(string? schema, string? endPoint, int? port, string expectedSchema, string expectedChannelAddress, int expectedPort)
    {
        using var builder = TestDistributedApplicationBuilder.Create();

        builder.AddDapr(o =>
        {
            // Fake path to avoid throwing
            o.DaprPath = "dapr";
        });

        var containerResource = builder.AddContainer("name", "image")
            .WithEndpoint("http", e =>
            {
                e.Port = 8000;
                e.UriScheme = "http";
                e.AllocatedEndpoint = new(e, "localhost", 8000);
            })
            .WithEndpoint("https", e =>
            {
                e.Port = 8001;
                e.UriScheme = "https";
                e.AllocatedEndpoint = new(e, "localhost", 8001);
            });
        if (schema is null && endPoint is null && port is null)
        {
            containerResource.WithDaprSidecar();
        }
        else
        {
            containerResource.WithDaprSidecar(new DaprSidecarOptions()
            {
                AppProtocol = schema,
                AppEndpoint = endPoint,
                AppPort = port
            });
        }
        using var app = builder.Build();
        await app.StartAsync();

        var model = app.Services.GetRequiredService<DistributedApplicationModel>();

        Assert.Equal(3, model.Resources.Count);
        var container = Assert.Single(model.Resources.OfType<ContainerResource>());
        var sidecarResource = Assert.Single(model.Resources.OfType<IDaprSidecarResource>());
        var sideCarCli = Assert.Single(model.Resources.OfType<ExecutableResource>());

        Assert.True(sideCarCli.TryGetEndpoints(out var endpoints));

        var ports = new Dictionary<string, int>
        {
            ["http"] = 3500,
            ["grpc"] = 50001,
            ["metrics"] = 9090
        };

        foreach (var e in endpoints)
        {
            e.AllocatedEndpoint = new(e, "localhost", ports[e.Name], targetPortExpression: $$$"""{{- portForServing "{{{e.Name}}}" -}}""");
        }

        var config = await container.GetEnvironmentVariablesAsync(DistributedApplicationOperation.Run);
        var sidecarArgs = await sideCarCli.GetArgumentListAsync();

        Assert.Equal("http://host.docker.internal:3500", config["DAPR_HTTP_ENDPOINT"]);
        Assert.Equal("http://host.docker.internal:50001", config["DAPR_GRPC_ENDPOINT"]);

        // because the order of the parameters is changing, we are just checking if the important ones here.
        var commandline = string.Join(" ", sidecarArgs);
        Assert.Contains($"--app-port {expectedPort}", commandline);
        Assert.Contains($"--app-channel-address {expectedChannelAddress}", commandline);
        Assert.Contains($"--app-protocol {expectedSchema}", commandline);
        Assert.NotNull(container.Annotations.OfType<DaprSidecarAnnotation>());
    }
}
