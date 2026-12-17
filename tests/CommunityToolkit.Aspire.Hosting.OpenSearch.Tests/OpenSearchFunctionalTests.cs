// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Components.Common.Tests;
using Aspire.Hosting;
using Aspire.Hosting.Utils;
using CommunityToolkit.Aspire.Testing;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CommunityToolkit.Aspire.Hosting.OpenSearch.Tests;

[RequiresDocker]
public class OpenSearchFunctionalTests(ITestOutputHelper testOutputHelper)
{
    private const string IndexName = "books";

    [Fact]
    public async Task VerifyOpenSearchResource()
    {
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var opensearch = builder.AddOpenSearch("opensearch");

        using var app = builder.Build();

        await app.StartAsync();

        var rns = app.Services.GetRequiredService<ResourceNotificationService>();
        await rns.WaitForResourceHealthyAsync(opensearch.Resource.Name);

        using var client = await CreateClientAsync(opensearch.Resource);

        await CreateTestDataAsync(client);
        await AssertBookIsSearchableAsync(client);
    }

    [Fact]
    public async Task WithDataVolumeShouldPersistStateBetweenUsages()
    {
        string? volumeName = null;

        try
        {
            using var builder1 = TestDistributedApplicationBuilder.Create(testOutputHelper);

            var opensearch1 = builder1.AddOpenSearch("opensearch");

            // Use a deterministic volume name to prevent them from exhausting the machines if deletion fails
            volumeName = VolumeNameGenerator.Generate(opensearch1, nameof(WithDataVolumeShouldPersistStateBetweenUsages));

            // if the volume already exists (because of a crashing previous run), delete it
            DockerUtils.AttemptDeleteDockerVolume(volumeName, throwOnFailure: true);
            opensearch1.WithDataVolume(volumeName);

            using (var app = builder1.Build())
            {
                await app.StartAsync();

                var rns = app.Services.GetRequiredService<ResourceNotificationService>();
                await rns.WaitForResourceHealthyAsync(opensearch1.Resource.Name);

                try
                {
                    using var client = await CreateClientAsync(opensearch1.Resource);
                    await CreateTestDataAsync(client);
                }
                finally
                {
                    // Stops the container, or the Volume would still be in use
                    await app.StopAsync();
                }
            }

            using var builder2 = TestDistributedApplicationBuilder.Create(testOutputHelper);
            var opensearch2 = builder2.AddOpenSearch("opensearch").WithDataVolume(volumeName);

            using (var app = builder2.Build())
            {
                await app.StartAsync();

                var rns = app.Services.GetRequiredService<ResourceNotificationService>();
                await rns.WaitForResourceHealthyAsync(opensearch2.Resource.Name);

                try
                {
                    using var client = await CreateClientAsync(opensearch2.Resource);
                    await AssertBookIsSearchableAsync(client);
                }
                finally
                {
                    // Stops the container, or the Volume would still be in use
                    await app.StopAsync();
                }
            }
        }
        finally
        {
            if (volumeName is not null)
            {
                DockerUtils.AttemptDeleteDockerVolume(volumeName);
            }
        }
    }

    [Fact]
    public async Task VerifyWaitForOnOpenSearchBlocksDependentResources()
    {
        var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var healthCheckTcs = new TaskCompletionSource<HealthCheckResult>();
        builder.Services.AddHealthChecks().AddAsyncCheck("blocking_check", () => healthCheckTcs.Task);

        var resource = builder.AddOpenSearch("resource")
                              .WithHealthCheck("blocking_check");

        var dependentResource = builder.AddContainer("dependentresource", "busybox")
                                       .WithArgs("sleep", "3600")
                                       .WaitFor(resource);

        using var app = builder.Build();

        var pendingStart = app.StartAsync(cts.Token);

        var rns = app.Services.GetRequiredService<ResourceNotificationService>();

        await rns.WaitForResourceAsync(resource.Resource.Name, KnownResourceStates.Running, cts.Token);

        await rns.WaitForResourceAsync(dependentResource.Resource.Name, KnownResourceStates.Waiting, cts.Token);

        healthCheckTcs.SetResult(HealthCheckResult.Healthy());

        await rns.WaitForResourceAsync(resource.Resource.Name, re => re.Snapshot.HealthStatus == HealthStatus.Healthy, cts.Token);

        await rns.WaitForResourceAsync(dependentResource.Resource.Name, KnownResourceStates.Running, cts.Token);

        await pendingStart;

        await app.StopAsync();
    }

    private static async Task<HttpClient> CreateClientAsync(OpenSearchResource resource)
    {
        var uri = await resource.ConnectionStringExpression.GetValueAsync(default);
        return new HttpClient { BaseAddress = new Uri(uri!) };
    }

    private static async Task CreateTestDataAsync(HttpClient client)
    {
        var document = await client.PutAsJsonAsync($"/{IndexName}/_doc/1?refresh=true", new { title = "The Hobbit", year = 1937 });
        Assert.Equal(HttpStatusCode.Created, document.StatusCode);
    }

    private static async Task AssertBookIsSearchableAsync(HttpClient client)
    {
        using var result = await client.GetFromJsonAsync<JsonDocument>($"/{IndexName}/_search?q=title:hobbit");

        Assert.NotNull(result);
        var hits = result.RootElement.GetProperty("hits");
        Assert.Equal(1, hits.GetProperty("total").GetProperty("value").GetInt32());
        Assert.Equal("The Hobbit", hits.GetProperty("hits")[0].GetProperty("_source").GetProperty("title").GetString());
    }
}
