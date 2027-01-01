using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.SqlDatabaseProjects.Tests;

public class GoAppHostTests
{
    [Fact]
    public async Task GoAppHostCompiles()
    {
        await SqlPolyglotAppHostTest.Run(() => GoAppHostTest.Run(
            appHostProject: "CommunityToolkit.Aspire.Hosting.SqlDatabaseProjects.AppHost.Go",
            exampleName: "sql-database-projects",
            validatePublish: true,
            cancellationToken: TestContext.Current.CancellationToken));
    }
}
