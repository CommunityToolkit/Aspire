using Aspire.Components.Common.Tests;
using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.Dapr.Tests;

[RequiresDocker]
public class AppHostTests(AspireIntegrationTestFixture<Projects.CommunityToolkit_Aspire_Hosting_Dapr_AppHost> fixture) :
    IClassFixture<AspireIntegrationTestFixture<Projects.CommunityToolkit_Aspire_Hosting_Dapr_AppHost>>
{
    [Fact]
    public async Task ResourceStartsAndRespondsOk()
    {
        // ServiceA reads state and invokes ServiceB, so both apps and their sidecars must be ready
        var resourceName = "servicea";
        await WaitForServiceAndSidecarAsync(resourceName);
        await WaitForServiceAndSidecarAsync("serviceb");
        var httpClient = fixture.CreateHttpClient(resourceName);

        var response = await httpClient.GetAsync("/weatherforecast");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ServiceWithReferencedComponentsRespondsOk()
    {
        // This test verifies that services can correctly use Dapr components
        // that are referenced via the sidecar

        // ServiceB uses pubSub
        var resourceName = "serviceb";
        await WaitForServiceAndSidecarAsync(resourceName);
        var httpClient = fixture.CreateHttpClient(resourceName);

        var response = await httpClient.GetAsync("/weatherforecast");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task WaitForServiceAndSidecarAsync(string resourceName)
    {
        await fixture.ResourceNotificationService.WaitForResourceHealthyAsync(resourceName);
        await fixture.ResourceNotificationService.WaitForResourceHealthyAsync($"{resourceName}-dapr-cli");
    }
}