using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.Traefik.Tests;

[RequiresDocker]
public class TypeScriptAppHostTests
{
    [Fact]
    public async Task TypeScriptAppHostCompilesAndStarts()
    {
        await TypeScriptAppHostTest.Run(
            appHostProject: "CommunityToolkit.Aspire.Hosting.Traefik.AppHost.TypeScript",
            packageName: "CommunityToolkit.Aspire.Hosting.Traefik",
            exampleName: "traefik",
            waitForResources: ["traefik"],
            cancellationToken: TestContext.Current.CancellationToken);
    }
}
