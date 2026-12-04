using Aspire.Hosting;
using System.Text.Json;
using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.SqlServer.Extensions.Tests;

public class ResourceCreationTests
{
    [Fact]
    public async Task WithDbGateAddsAnnotations()
    {
        var builder = DistributedApplication.CreateBuilder();

        var sqlserverResourceBuilder = builder.AddSqlServer("sqlserver")
            .WithDbGate();

        var sqlserverResource = sqlserverResourceBuilder.Resource;

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var dbGateResource = appModel.Resources.OfType<DbGateContainerResource>().SingleOrDefault();

        Assert.NotNull(dbGateResource);

        Assert.Equal("dbgate", dbGateResource.Name);

        UpdateResourceEndpoint(sqlserverResource);

        var envs = await dbGateResource.GetEnvironmentVariablesAsync();

        Assert.NotEmpty(envs);

        var CONNECTIONS = envs["CONNECTIONS"];
        envs.Remove("CONNECTIONS");

        Assert.Equal("sqlserver", CONNECTIONS);

        Assert.Collection(envs,
            item =>
            {
                Assert.Equal("LABEL_sqlserver", item.Key);
                Assert.Equal(sqlserverResource.Name, item.Value);
            },
            item =>
            {
                Assert.Equal("SERVER_sqlserver", item.Key);
                Assert.Equal($"{sqlserverResource.Name}.dev.internal", item.Value);
            },
            item =>
            {
                Assert.Equal("USER_sqlserver", item.Key);
                Assert.Equal("sa", item.Value);
            },
            async item =>
            {
                Assert.Equal("PASSWORD_sqlserver", item.Key);
                Assert.Equal(await sqlserverResource.PasswordParameter.GetValueAsync(default), item.Value);
            },
            item =>
            {
                Assert.Equal("PORT_sqlserver", item.Key);
                Assert.Equal(sqlserverResource.PrimaryEndpoint.TargetPort.ToString(), item.Value);
            },
            item =>
            {
                Assert.Equal("ENGINE_sqlserver", item.Key);
                Assert.Equal("mssql@dbgate-plugin-mssql", item.Value);
            });
    }

    [Fact]
    public void MultipleWithDbGateCallsAddsOneDbGateResource()
    {
        var builder = DistributedApplication.CreateBuilder();
        builder.AddSqlServer("sqlserver1").WithDbGate();
        builder.AddSqlServer("sqlserver2").WithDbGate();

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
        var sqlserverResourceBuilder = builder.AddSqlServer("sqlserver")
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
        var sqlserverResourceBuilder = builder.AddSqlServer("sqlserver")
            .WithDbGate(c => c.WithImageTag("manualTag"));
        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var dbGateResource = appModel.Resources.OfType<DbGateContainerResource>().SingleOrDefault();
        Assert.NotNull(dbGateResource);

        var containerImageAnnotation = dbGateResource.Annotations.OfType<ContainerImageAnnotation>().Single();
        Assert.Equal("manualTag", containerImageAnnotation.Tag);
    }

    [Fact]
    public async Task WithDbGateAddsAnnotationsForMultipleSqlServerResource()
    {
        var builder = DistributedApplication.CreateBuilder();

        var sqlserverResourceBuilder1 = builder.AddSqlServer("sqlserver1")
            .WithDbGate();

        var sqlserverResource1 = sqlserverResourceBuilder1.Resource;

        var sqlserverResourceBuilder2 = builder.AddSqlServer("sqlserver2")
            .WithDbGate();

        var sqlserverResource2 = sqlserverResourceBuilder2.Resource;

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var dbGateResource = appModel.Resources.OfType<DbGateContainerResource>().SingleOrDefault();

        Assert.NotNull(dbGateResource);

        Assert.Equal("dbgate", dbGateResource.Name);

        UpdateResourceEndpoint(sqlserverResource1);
        UpdateResourceEndpoint(sqlserverResource2);

        var envs = await dbGateResource.GetEnvironmentVariablesAsync();

        Assert.NotEmpty(envs);

        var CONNECTIONS = envs["CONNECTIONS"];
        envs.Remove("CONNECTIONS");

        Assert.Equal("sqlserver1,sqlserver2", CONNECTIONS);

        Assert.Collection(envs,
            item =>
            {
                Assert.Equal("LABEL_sqlserver1", item.Key);
                Assert.Equal(sqlserverResource1.Name, item.Value);
            },
            item =>
            {
                Assert.Equal("SERVER_sqlserver1", item.Key);
                Assert.Equal($"{sqlserverResource1.Name}.dev.internal", item.Value);
            },
            item =>
            {
                Assert.Equal("USER_sqlserver1", item.Key);
                Assert.Equal("sa", item.Value);
            },
            async item =>
            {
                Assert.Equal("PASSWORD_sqlserver1", item.Key);
                Assert.Equal(await sqlserverResource1.PasswordParameter.GetValueAsync(default), item.Value);
            },
            item =>
            {
                Assert.Equal("PORT_sqlserver1", item.Key);
                Assert.Equal(sqlserverResource1.PrimaryEndpoint.TargetPort.ToString(), item.Value);
            },
            item =>
            {
                Assert.Equal("ENGINE_sqlserver1", item.Key);
                Assert.Equal("mssql@dbgate-plugin-mssql", item.Value);
            },
            item =>
            {
                Assert.Equal("LABEL_sqlserver2", item.Key);
                Assert.Equal(sqlserverResource2.Name, item.Value);
            },
            item =>
            {
                Assert.Equal("SERVER_sqlserver2", item.Key);
                Assert.Equal($"{sqlserverResource2.Name}.dev.internal", item.Value);
            },
            item =>
            {
                Assert.Equal("USER_sqlserver2", item.Key);
                Assert.Equal("sa", item.Value);
            },
            async item =>
            {
                Assert.Equal("PASSWORD_sqlserver2", item.Key);
                Assert.Equal(await sqlserverResource2.PasswordParameter.GetValueAsync(default), item.Value);
            },
            item =>
            {
                Assert.Equal("PORT_sqlserver2", item.Key);
                Assert.Equal(sqlserverResource2.PrimaryEndpoint.TargetPort.ToString(), item.Value);
            },
            item =>
            {
                Assert.Equal("ENGINE_sqlserver2", item.Key);
                Assert.Equal("mssql@dbgate-plugin-mssql", item.Value);
            });
    }

    [Fact]
    public async Task WithAdminerAddsAnnotations()
    {
        var builder = DistributedApplication.CreateBuilder();

        var sqlServerResourceBuilder = builder.AddSqlServer("sqlserver")
            .WithAdminer();

        var sqlserverResource = sqlServerResourceBuilder.Resource;

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var adminerResource = appModel.Resources.OfType<AdminerContainerResource>().SingleOrDefault();

        Assert.NotNull(adminerResource);

        Assert.Equal("sqlserver-adminer", adminerResource.Name);

        UpdateResourceEndpoint(sqlserverResource);

        var envs = await adminerResource.GetEnvironmentVariablesAsync();

        Assert.NotEmpty(envs);

        var servers = new Dictionary<string, AdminerLoginServer>
        {
            {
                "sqlserver",
                new AdminerLoginServer
                {
                    Driver = "mssql",
                    Server = $"{sqlserverResource.Name}.dev.internal:{sqlserverResource.PrimaryEndpoint.TargetPort}",
                    Password = await sqlserverResource.PasswordParameter.GetValueAsync(default),
                    UserName = "sa"
                }
            },
        };

        var envValue = JsonSerializer.Serialize(servers);
        var item = Assert.Single(envs);
        Assert.Equal("ADMINER_SERVERS", item.Key);
        Assert.Equal(envValue, item.Value);
    }

    [Fact]
    public void MultipleWithAdminerCallsAddsOneDbGateResource()
    {
        var builder = DistributedApplication.CreateBuilder();
        builder.AddSqlServer("sqlserver1").WithAdminer();
        builder.AddSqlServer("sqlserver2").WithAdminer();

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var adminerContainer = appModel.Resources.OfType<AdminerContainerResource>().SingleOrDefault();
        Assert.NotNull(adminerContainer);

        Assert.Equal("sqlserver1-adminer", adminerContainer.Name);
    }

    [Fact]
    public void WithAdminerShouldChangeAdminerHostPort()
    {
        var builder = DistributedApplication.CreateBuilder();
        var sqlserverResourceBuilder = builder.AddSqlServer("sqlserver")
            .WithAdminer(c => c.WithHostPort(8068));

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var adminerContainer = appModel.Resources.OfType<AdminerContainerResource>().SingleOrDefault();
        Assert.NotNull(adminerContainer);

        var primaryEndpoint = adminerContainer.Annotations.OfType<EndpointAnnotation>().Single();
        Assert.Equal(8068, primaryEndpoint.Port);
    }

    [Fact]
    public void WithAdminerShouldChangeAdminerContainerImageTag()
    {
        var builder = DistributedApplication.CreateBuilder();
        var sqlserverResourceBuilder = builder.AddSqlServer("sqlserver")
            .WithAdminer(c => c.WithImageTag("manualTag"));
        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var adminerContainer = appModel.Resources.OfType<AdminerContainerResource>().SingleOrDefault();
        Assert.NotNull(adminerContainer);

        var containerImageAnnotation = adminerContainer.Annotations.OfType<ContainerImageAnnotation>().Single();
        Assert.Equal("manualTag", containerImageAnnotation.Tag);
    }

    [Fact]
    public async Task WithAdminerAddsAnnotationsForMultipleSqlServerResource()
    {
        var builder = DistributedApplication.CreateBuilder();

        var sqlserverResourceBuilder1 = builder.AddSqlServer("sqlserver1")
            .WithAdminer();

        var sqlserverResource1 = sqlserverResourceBuilder1.Resource;

        var sqlserverResourceBuilder2 = builder.AddSqlServer("sqlserver2")
            .WithDbGate();

        var sqlserverResource2 = sqlserverResourceBuilder2.Resource;

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var adminerContainer = appModel.Resources.OfType<AdminerContainerResource>().SingleOrDefault();

        Assert.NotNull(adminerContainer);

        Assert.Equal("sqlserver1-adminer", adminerContainer.Name);

        UpdateResourceEndpoint(sqlserverResource1);
        UpdateResourceEndpoint(sqlserverResource2);

        var envs = await adminerContainer.GetEnvironmentVariablesAsync();

        Assert.NotEmpty(envs);

        var servers = new Dictionary<string, AdminerLoginServer>
        {
            {
                "sqlserver1",
                new AdminerLoginServer
                {
                    Driver = "mssql",
                    Server = $"{sqlserverResource1.Name}.dev.internal:{sqlserverResource1.PrimaryEndpoint.TargetPort}",
                    Password = await sqlserverResource1.PasswordParameter.GetValueAsync(default),
                    UserName = "sa"
                }
            },
            {
                "sqlserver2",
                new AdminerLoginServer
                {
                    Driver = "mssql",
                    Server = $"{sqlserverResource2.Name}.dev.internal:{sqlserverResource2.PrimaryEndpoint.TargetPort}",
                    Password = await sqlserverResource2.PasswordParameter.GetValueAsync(default),
                    UserName = "sa"
                }
            }
        };

        var envValue = JsonSerializer.Serialize(servers);
        var item = Assert.Single(envs);
        Assert.Equal("ADMINER_SERVERS", item.Key);
        Assert.Equal(envValue, item.Value);
    }

    [Fact]
    public async Task WithDbGateUsesContainerNetworkAddressOfEndpoint()
    {
        var builder = DistributedApplication.CreateBuilder();
        var server = builder.AddSqlServer("sqlserver").WithDbGate();
        AllocateEndpoint(server.Resource, "custom-alias", 11433);

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();
        var dbGateResource = Assert.Single(appModel.Resources.OfType<DbGateContainerResource>());
        var envs = await dbGateResource.GetEnvironmentVariablesAsync();

        Assert.Equal("custom-alias", envs["SERVER_sqlserver"]);
        Assert.Equal("11433", envs["PORT_sqlserver"]);
    }

    [Fact]
    public async Task WithAdminerUsesContainerNetworkAddressOfEndpoint()
    {
        var builder = DistributedApplication.CreateBuilder();
        var server = builder.AddSqlServer("sqlserver").WithAdminer();
        AllocateEndpoint(server.Resource, "custom-alias", 11433);

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();
        var adminerResource = Assert.Single(appModel.Resources.OfType<AdminerContainerResource>());
        var envs = await adminerResource.GetEnvironmentVariablesAsync();

        var servers = JsonSerializer.Deserialize<Dictionary<string, AdminerLoginServer>>(envs["ADMINER_SERVERS"]);
        Assert.NotNull(servers);
        Assert.Equal("custom-alias:11433", servers["sqlserver"].Server);
    }

    [Fact]
    public async Task WithDbxUsesContainerNetworkAddressOfEndpoint()
    {
        var builder = DistributedApplication.CreateBuilder();
        var server = builder.AddSqlServer("sqlserver").WithDbx();
        AllocateEndpoint(server.Resource, "custom-alias", 11433);

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();
        var dbxResource = Assert.Single(appModel.Resources.OfType<DbxContainerResource>());
        var connection = await GetDbxConnectionAsync(dbxResource, app.Services);

        Assert.Equal("custom-alias", connection.GetProperty("host").GetString());
        Assert.Equal(11433, connection.GetProperty("port").GetInt32());
    }

    static void UpdateResourceEndpoint(IResourceWithEndpoints resource)
        => AllocateEndpoint(resource, $"{resource.Name}.dev.internal", resource.GetEndpoint("tcp").EndpointAnnotation.TargetPort!.Value);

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
