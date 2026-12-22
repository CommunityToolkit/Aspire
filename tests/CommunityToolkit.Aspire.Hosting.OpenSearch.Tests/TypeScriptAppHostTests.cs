using Aspire.Components.Common.Tests;
using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.OpenSearch.Tests;

[RequiresDocker]
public class TypeScriptAppHostTests
{
    [Fact]
    public async Task TypeScriptAppHostCompilesAndStarts()
    {
        await TypeScriptAppHostTest.Run(
            appHostProject: "CommunityToolkit.Aspire.Hosting.OpenSearch.AppHost.TypeScript",
            packageName: "CommunityToolkit.Aspire.Hosting.OpenSearch",
            exampleName: "opensearch",
            waitForResources: ["search", "search-defaults"],
            cancellationToken: TestContext.Current.CancellationToken);
    }
}
