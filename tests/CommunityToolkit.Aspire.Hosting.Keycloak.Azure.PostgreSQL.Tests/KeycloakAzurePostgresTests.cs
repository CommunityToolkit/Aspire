using Aspire.Hosting;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Utils;
using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.Keycloak.Azure.PostgreSQL.Tests;

public class KeycloakAzurePostgresTests
{
    [Fact]
    public void WithPostgres_ValidatesArguments()
    {
        using var app = TestDistributedApplicationBuilder.Create();
        var db = app.AddAzurePostgresFlexibleServer("pg").RunAsContainer().AddDatabase("db");
        var kc = app.AddKeycloak("kc");

        Assert.Throws<ArgumentNullException>("builder", () => KeycloakAzurePostgresExtension.WithPostgres(null!, db));
        Assert.Throws<ArgumentNullException>("database", () => kc.WithPostgres((IResourceBuilder<AzurePostgresFlexibleServerDatabaseResource>)null!));
    }

    [Fact]
    public async Task WithPostgres_RunAsContainer_UsesLocalEndpointAndCredentials()
    {
        using var app = TestDistributedApplicationBuilder.Create();
        var db = app.AddAzurePostgresFlexibleServer("pg").RunAsContainer().AddDatabase("db", "kc_db");
        var kc = app.AddKeycloak("kc").WithPostgres(db);

        var env = await kc.Resource.GetEnvironmentVariablesAsync(DistributedApplicationOperation.Publish);

        Assert.Equal("postgres", env["KC_DB"]);
        Assert.Equal("jdbc:postgresql://{pg.bindings.tcp.host}:{pg.bindings.tcp.port}/kc_db", env["KC_DB_URL"]);
        Assert.Equal("postgres", env["KC_DB_USERNAME"]);
        Assert.Equal("{pg-password.value}", env["KC_DB_PASSWORD"]);
        Assert.Equal("false", env["KC_TRANSACTION_XA_ENABLED"]);
        Assert.Contains(kc.Resource.Annotations.OfType<WaitAnnotation>(), wait => wait.Resource == db.Resource);
    }

    [Fact]
    public async Task WithPostgres_Publish_UsesAzureHostTlsAndServerCredentials()
    {
        using var app = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish);
        var username = app.AddParameter("pg-user");
        var password = app.AddParameter("pg-pass", secret: true);
        var db = app.AddAzurePostgresFlexibleServer("pg")
            .WithPasswordAuthentication(username, password)
            .RunAsContainer()
            .AddDatabase("db", "kc_db");
        var kc = app.AddKeycloak("kc").WithPostgres(db, xaEnabled: true);

        var env = await kc.Resource.GetEnvironmentVariablesAsync(DistributedApplicationOperation.Publish);

        Assert.Equal("jdbc:postgresql://{pg.outputs.hostName}:5432/kc_db?sslmode=require", env["KC_DB_URL"]);
        Assert.Equal("{pg-user.value}", env["KC_DB_USERNAME"]);
        Assert.Equal("{pg-pass.value}", env["KC_DB_PASSWORD"]);
        Assert.Equal("true", env["KC_TRANSACTION_XA_ENABLED"]);
    }

    [Fact]
    public async Task WithPostgres_ExplicitCredentials_OverrideServerCredentials()
    {
        using var app = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish);
        var db = app.AddAzurePostgresFlexibleServer("pg").WithPasswordAuthentication().AddDatabase("db");
        var username = app.AddParameter("kc-user");
        var password = app.AddParameter("kc-pass", secret: true);
        var kc = app.AddKeycloak("kc").WithPostgres(db, username, password);

        var env = await kc.Resource.GetEnvironmentVariablesAsync(DistributedApplicationOperation.Publish);

        Assert.Equal("{kc-user.value}", env["KC_DB_USERNAME"]);
        Assert.Equal("{kc-pass.value}", env["KC_DB_PASSWORD"]);
    }

    [Fact]
    public void WithPostgres_NoPasswordCredentials_ExplainsRequiredConfiguration()
    {
        using var app = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish);
        var db = app.AddAzurePostgresFlexibleServer("pg").AddDatabase("db");
        var kc = app.AddKeycloak("kc");

        var error = Assert.Throws<InvalidOperationException>(() => kc.WithPostgres(db));

        Assert.Contains("WithPasswordAuthentication", error.Message);
    }
}
