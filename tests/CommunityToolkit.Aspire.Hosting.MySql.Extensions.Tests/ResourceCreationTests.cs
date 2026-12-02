using Aspire.Hosting;
using System.Text.Json;
using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.MySql.Extensions.Tests;

public class ResourceCreationTests
{
    [Fact]
    public async Task WithAdminerAddsAnnotations()
    {
        var builder = DistributedApplication.CreateBuilder();

        var mysqlResourceBuilder = builder.AddMySql("mysql")
            .WithAdminer();

        var mysqlResource = mysqlResourceBuilder.Resource;

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var adminerResource = appModel.Resources.OfType<AdminerContainerResource>().SingleOrDefault();

        Assert.NotNull(adminerResource);

        Assert.Equal("mysql-adminer", adminerResource.Name);

        UpdateResourceEndpoint(mysqlResource);

        var envs = await adminerResource.GetEnvironmentVariablesAsync();

        Assert.NotEmpty(envs);

        var servers = new Dictionary<string, AdminerLoginServer>
        {
            {
                "mysql",
                new AdminerLoginServer
                {
                    Driver = "server",
                    Server = $"{mysqlResource.Name}.dev.internal:{mysqlResource.PrimaryEndpoint.TargetPort}",
                    Password = await mysqlResource.PasswordParameter.GetValueAsync(default),
                    UserName = "root"
                }
            },
        };

        var envValue = JsonSerializer.Serialize(servers);
        var item = Assert.Single(envs);
        Assert.Equal("ADMINER_SERVERS", item.Key);
        Assert.Equal(envValue, item.Value);
    }

    [Fact]
    public void MultipleWithAdminerCallsAddsOneAdminerResource()
    {
        var builder = DistributedApplication.CreateBuilder();
        builder.AddMySql("mysql1").WithAdminer();
        builder.AddMySql("mysql2").WithAdminer();

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var adminerContainer = appModel.Resources.OfType<AdminerContainerResource>().SingleOrDefault();
        Assert.NotNull(adminerContainer);

        Assert.Equal("mysql1-adminer", adminerContainer.Name);
    }

    [Fact]
    public void WithAdminerShouldChangeAdminerHostPort()
    {
        var builder = DistributedApplication.CreateBuilder();
        var mysqlResourceBuilder = builder.AddMySql("mysql")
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
        var mysqlResourceBuilder = builder.AddMySql("mysql")
            .WithAdminer(c => c.WithImageTag("manualTag"));
        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var adminerContainer = appModel.Resources.OfType<AdminerContainerResource>().SingleOrDefault();
        Assert.NotNull(adminerContainer);

        var containerImageAnnotation = adminerContainer.Annotations.OfType<ContainerImageAnnotation>().Single();
        Assert.Equal("manualTag", containerImageAnnotation.Tag);
    }

    [Fact]
    public async Task WithAdminerAddsAnnotationsForMultipleMySqlResource()
    {
        var builder = DistributedApplication.CreateBuilder();

        var mysqlResourceBuilder1 = builder.AddMySql("mysql1")
            .WithAdminer();

        var mysqlResource1 = mysqlResourceBuilder1.Resource;

        var mysqlResourceBuilder2 = builder.AddMySql("mysql2")
            .WithAdminer();

        var mysqlResource2 = mysqlResourceBuilder2.Resource;

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var adminerContainer = appModel.Resources.OfType<AdminerContainerResource>().SingleOrDefault();

        Assert.NotNull(adminerContainer);

        Assert.Equal("mysql1-adminer", adminerContainer.Name);

        UpdateResourceEndpoint(mysqlResource1);
        UpdateResourceEndpoint(mysqlResource2);

        var envs = await adminerContainer.GetEnvironmentVariablesAsync();

        Assert.NotEmpty(envs);

        var servers = new Dictionary<string, AdminerLoginServer>
        {
            {
                "mysql1",
                new AdminerLoginServer
                {
                    Driver = "server",
                    Server = $"{mysqlResource1.Name}.dev.internal:{mysqlResource1.PrimaryEndpoint.TargetPort}",
                    Password = await mysqlResource1.PasswordParameter.GetValueAsync(default),
                    UserName = "root"
                }
            },
            {
                "mysql2",
                new AdminerLoginServer
                {
                    Driver = "server",
                    Server = $"{mysqlResource2.Name}.dev.internal:{mysqlResource2.PrimaryEndpoint.TargetPort}",
                    Password = await mysqlResource2.PasswordParameter.GetValueAsync(default),
                    UserName = "root"
                }
            }
        };

        var envValue = JsonSerializer.Serialize(servers);
        var item = Assert.Single(envs);
        Assert.Equal("ADMINER_SERVERS", item.Key);
        Assert.Equal(envValue, item.Value);
    }

    [Fact]
    public async Task WithDbGateAddsAnnotations()
    {
        var builder = DistributedApplication.CreateBuilder();

        var mysqlResourceBuilder = builder.AddMySql("mysql")
            .WithDbGate();

        var mysqlResource = mysqlResourceBuilder.Resource;

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var dbGateResource = appModel.Resources.OfType<DbGateContainerResource>().SingleOrDefault();

        Assert.NotNull(dbGateResource);

        Assert.Equal("dbgate", dbGateResource.Name);

        UpdateResourceEndpoint(mysqlResource);

        var envs = await dbGateResource.GetEnvironmentVariablesAsync();

        Assert.NotEmpty(envs);
        Assert.Collection(envs,
            item =>
            {
                Assert.Equal("LABEL_mysql", item.Key);
                Assert.Equal(mysqlResource.Name, item.Value);
            },
            item =>
            {
                Assert.Equal("SERVER_mysql", item.Key);
                Assert.Equal($"{mysqlResource.Name}.dev.internal", item.Value);
            },
            item =>
            {
                Assert.Equal("USER_mysql", item.Key);
                Assert.Equal("root", item.Value);
            },
            async item =>
            {
                Assert.Equal("PASSWORD_mysql", item.Key);
                Assert.Equal(await mysqlResource.PasswordParameter.GetValueAsync(default), item.Value);
            },
            item =>
            {
                Assert.Equal("PORT_mysql", item.Key);
                Assert.Equal(mysqlResource.PrimaryEndpoint.TargetPort.ToString(), item.Value);
            },
            item =>
            {
                Assert.Equal("ENGINE_mysql", item.Key);
                Assert.Equal("mysql@dbgate-plugin-mysql", item.Value);
            },
            item =>
            {
                Assert.Equal("CONNECTIONS", item.Key);
                Assert.Equal("mysql", item.Value);
            });
    }

    [Fact]
    public void MultipleWithDbGateCallsAddsOneDbGateResource()
    {
        var builder = DistributedApplication.CreateBuilder();
        builder.AddMySql("mysql1").WithDbGate();
        builder.AddMySql("mysql2").WithDbGate();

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
        var mysqlResourceBuilder = builder.AddMySql("mysql")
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
        var mysqlResourceBuilder = builder.AddMySql("mysql")
            .WithDbGate(c => c.WithImageTag("manualTag"));
        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var dbGateResource = appModel.Resources.OfType<DbGateContainerResource>().SingleOrDefault();
        Assert.NotNull(dbGateResource);

        var containerImageAnnotation = dbGateResource.Annotations.OfType<ContainerImageAnnotation>().Single();
        Assert.Equal("manualTag", containerImageAnnotation.Tag);
    }

    [Fact]
    public async Task WithDbGateAddsAnnotationsForMultipleMySqlResource()
    {
        var builder = DistributedApplication.CreateBuilder();

        var mysqlResourceBuilder1 = builder.AddMySql("mysql1")
            .WithDbGate();

        var mysqlResource1 = mysqlResourceBuilder1.Resource;

        var mysqlResourceBuilder2 = builder.AddMySql("mysql2")
            .WithDbGate();

        var mysqlResource2 = mysqlResourceBuilder2.Resource;

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var dbGateResource = appModel.Resources.OfType<DbGateContainerResource>().SingleOrDefault();

        Assert.NotNull(dbGateResource);

        Assert.Equal("dbgate", dbGateResource.Name);

        UpdateResourceEndpoint(mysqlResource1);
        UpdateResourceEndpoint(mysqlResource2);

        var envs = await dbGateResource.GetEnvironmentVariablesAsync();

        Assert.NotEmpty(envs);
        Assert.Collection(envs,
            item =>
            {
                Assert.Equal("LABEL_mysql1", item.Key);
                Assert.Equal(mysqlResource1.Name, item.Value);
            },
            item =>
            {
                Assert.Equal("SERVER_mysql1", item.Key);
                Assert.Equal($"{mysqlResource1.Name}.dev.internal", item.Value);
            },
            item =>
            {
                Assert.Equal("USER_mysql1", item.Key);
                Assert.Equal("root", item.Value);
            },
            async item =>
            {
                Assert.Equal("PASSWORD_mysql1", item.Key);
                Assert.Equal(await mysqlResource1.PasswordParameter.GetValueAsync(default), item.Value);
            },
            item =>
            {
                Assert.Equal("PORT_mysql1", item.Key);
                Assert.Equal(mysqlResource1.PrimaryEndpoint.TargetPort.ToString(), item.Value);
            },
            item =>
            {
                Assert.Equal("ENGINE_mysql1", item.Key);
                Assert.Equal("mysql@dbgate-plugin-mysql", item.Value);
            },
            item =>
            {
                Assert.Equal("CONNECTIONS", item.Key);
                Assert.Equal("mysql1,mysql2", item.Value);
            },
            item =>
            {
                Assert.Equal("LABEL_mysql2", item.Key);
                Assert.Equal(mysqlResource2.Name, item.Value);
            },
            item =>
            {
                Assert.Equal("SERVER_mysql2", item.Key);
                Assert.Equal($"{mysqlResource2.Name}.dev.internal", item.Value);
            },
            item =>
            {
                Assert.Equal("USER_mysql2", item.Key);
                Assert.Equal("root", item.Value);
            },
            async item =>
            {
                Assert.Equal("PASSWORD_mysql2", item.Key);
                Assert.Equal(await mysqlResource2.PasswordParameter.GetValueAsync(default), item.Value);
            },
            item =>
            {
                Assert.Equal("PORT_mysql2", item.Key);
                Assert.Equal(mysqlResource2.PrimaryEndpoint.TargetPort.ToString(), item.Value);
            },
            item =>
            {
                Assert.Equal("ENGINE_mysql2", item.Key);
                Assert.Equal("mysql@dbgate-plugin-mysql", item.Value);
            });
    }

    [Fact]
    public async Task WithDbGateSanitizesResourceNameWithHyphens()
    {
        var builder = DistributedApplication.CreateBuilder();

        var mysqlResourceBuilder = builder.AddMySql("mysql-db")
            .WithDbGate();

        var mysqlResource = mysqlResourceBuilder.Resource;

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var dbGateResource = appModel.Resources.OfType<DbGateContainerResource>().SingleOrDefault();

        Assert.NotNull(dbGateResource);

        Assert.Equal("dbgate", dbGateResource.Name);

        UpdateResourceEndpoint(mysqlResource);

        var envs = await dbGateResource.GetEnvironmentVariablesAsync();

        Assert.NotEmpty(envs);
        Assert.Collection(envs,
            item =>
            {
                // Connection ID should be sanitized (hyphens replaced with underscores)
                Assert.Equal("LABEL_mysql_db", item.Key);
                // But the label value should still be the original resource name
                Assert.Equal(mysqlResource.Name, item.Value);
            },
            item =>
            {
                Assert.Equal("SERVER_mysql_db", item.Key);
                Assert.Equal($"{mysqlResource.Name}.dev.internal", item.Value);
            },
            item =>
            {
                Assert.Equal("USER_mysql_db", item.Key);
                Assert.Equal("root", item.Value);
            },
            async item =>
            {
                Assert.Equal("PASSWORD_mysql_db", item.Key);
                Assert.Equal(await mysqlResource.PasswordParameter.GetValueAsync(default), item.Value);
            },
            item =>
            {
                Assert.Equal("PORT_mysql_db", item.Key);
                Assert.Equal(mysqlResource.PrimaryEndpoint.TargetPort.ToString(), item.Value);
            },
            item =>
            {
                Assert.Equal("ENGINE_mysql_db", item.Key);
                Assert.Equal("mysql@dbgate-plugin-mysql", item.Value);
            },
            item =>
            {
                Assert.Equal("CONNECTIONS", item.Key);
                // Connection ID in the CONNECTIONS value should also be sanitized
                Assert.Equal("mysql_db", item.Value);
            });
    }

    [Fact]
    public async Task WithDbGateUsesContainerNetworkAddressOfEndpoint()
    {
        var builder = DistributedApplication.CreateBuilder();
        var server = builder.AddMySql("mysql").WithDbGate();
        AllocateEndpoint(server.Resource, "custom-alias", 13306);

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();
        var dbGateResource = Assert.Single(appModel.Resources.OfType<DbGateContainerResource>());
        var envs = await dbGateResource.GetEnvironmentVariablesAsync();

        Assert.Equal("custom-alias", envs["SERVER_mysql"]);
        Assert.Equal("13306", envs["PORT_mysql"]);
    }

    [Fact]
    public async Task WithAdminerUsesContainerNetworkAddressOfEndpoint()
    {
        var builder = DistributedApplication.CreateBuilder();
        var server = builder.AddMySql("mysql").WithAdminer();
        AllocateEndpoint(server.Resource, "custom-alias", 13306);

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();
        var adminerResource = Assert.Single(appModel.Resources.OfType<AdminerContainerResource>());
        var envs = await adminerResource.GetEnvironmentVariablesAsync();

        var servers = JsonSerializer.Deserialize<Dictionary<string, AdminerLoginServer>>(envs["ADMINER_SERVERS"]);
        Assert.NotNull(servers);
        Assert.Equal("custom-alias:13306", servers["mysql"].Server);
    }

    [Fact]
    public async Task WithDbxUsesContainerNetworkAddressOfEndpoint()
    {
        var builder = DistributedApplication.CreateBuilder();
        var server = builder.AddMySql("mysql").WithDbx();
        AllocateEndpoint(server.Resource, "custom-alias", 13306);

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();
        var dbxResource = Assert.Single(appModel.Resources.OfType<DbxContainerResource>());
        var connection = await GetDbxConnectionAsync(dbxResource, app.Services);

        Assert.Equal("custom-alias", connection.GetProperty("host").GetString());
        Assert.Equal(13306, connection.GetProperty("port").GetInt32());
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
