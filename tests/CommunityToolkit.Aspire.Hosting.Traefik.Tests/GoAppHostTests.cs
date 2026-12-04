using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.Traefik.Tests;

public class GoAppHostTests
{
    [Fact]
    public async Task GoAppHostCompiles()
    {
        await GoAppHostTest.Run(
            appHostProject: "CommunityToolkit.Aspire.Hosting.Traefik.AppHost.Go",
            exampleName: "traefik",
            cancellationToken: TestContext.Current.CancellationToken);
    }
}
