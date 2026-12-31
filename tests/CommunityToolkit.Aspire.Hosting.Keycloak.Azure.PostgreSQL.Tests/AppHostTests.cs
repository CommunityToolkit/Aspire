using Aspire.Components.Common.Tests;
using CommunityToolkit.Aspire.Testing;
using AppHost = Projects.CommunityToolkit_Aspire_Hosting_Keycloak_Azure_PostgreSQL_AppHost;

namespace CommunityToolkit.Aspire.Hosting.Keycloak.Azure.PostgreSQL.Tests;

[RequiresDocker]
public class AppHostTests(AspireIntegrationTestFixture<AppHost> fixture)
    : IClassFixture<AspireIntegrationTestFixture<AppHost>>
{
    [Fact]
    public async Task Keycloak_WithAzurePostgresContainer_IsReady()
    {
        await fixture.ResourceNotificationService.WaitForResourceHealthyAsync("kc")
            .WaitAsync(TimeSpan.FromMinutes(5));

        using var client = fixture.App.CreateHttpClient("kc", "management");
        using var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
