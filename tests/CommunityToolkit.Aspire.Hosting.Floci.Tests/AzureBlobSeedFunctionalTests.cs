using System.Diagnostics;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Utils;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.Floci.Tests;

[RequiresDocker]
public class AzureBlobSeedFunctionalTests(ITestOutputHelper testOutputHelper)
{
    [Fact]
    public async Task InitialSeedUploadsNestedFilesSkipsDotFilesAndCreatesEmptyContainer()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        using TemporaryDirectory empty = TemporaryDirectory.Create();
        source.Write("root.txt", "root");
        source.Write(Path.Combine("nested", "child.txt"), "child");
        source.Write(".hidden", "hidden");
        source.Write(Path.Combine("nested", ".secret"), "secret");

        using CancellationTokenSource timeout = CreateTimeout();
        using IDistributedApplicationTestingBuilder builder = TestDistributedApplicationBuilder.Create(testOutputHelper);
        IResourceBuilder<FlociAzureContainerResource> azure = builder.AddFlociAzure("floci-az");
        IResourceBuilder<FlociAzureStorageResource> storage = azure.WithStorage();
        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);
        IResourceBuilder<FlociAzureBlobSeedResource> emptySeed = storage.AddBlobSeed("empty-seed", empty.Path, "empty-documents");

        await using DistributedApplication app = await builder.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);
        await WaitForFinishedAsync(app, seed.Resource.Name, timeout.Token);
        await WaitForFinishedAsync(app, emptySeed.Resource.Name, timeout.Token);

        BlobContainerClient container = await GetContainerAsync(app, storage.Resource.Name, "submission-documents", timeout.Token);
        Assert.Equal("root", await ReadBlobAsync(container, "root.txt", timeout.Token));
        Assert.Equal("child", await ReadBlobAsync(container, "nested/child.txt", timeout.Token));
        Assert.False(await container.GetBlobClient(".hidden").ExistsAsync(timeout.Token));
        Assert.False(await container.GetBlobClient("nested/.secret").ExistsAsync(timeout.Token));

        BlobContainerClient emptyContainer = await GetContainerAsync(app, storage.Resource.Name, "empty-documents", timeout.Token);
        Assert.True(await emptyContainer.ExistsAsync(timeout.Token));
        Assert.Empty(await ListBlobNamesAsync(emptyContainer, timeout.Token));

        Assert.Equal(KnownResourceStates.Finished, GetState(app, seed.Resource.Name));
        Assert.Equal(KnownResourceStates.Finished, GetState(app, emptySeed.Resource.Name));
        Assert.Equal(0, GetExitCode(app, seed.Resource.Name));
        Assert.Equal(0, GetExitCode(app, emptySeed.Resource.Name));
    }

    [Fact]
    public async Task SameEmulatorKeepsRemoteEditAndUploadsNewFileOnNextAutomaticSeed()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        using TemporaryDirectory data = TemporaryDirectory.Create();
        source.Write("root.txt", "original");

        using CancellationTokenSource timeout = CreateTimeout();
        using IDistributedApplicationTestingBuilder builder = TestDistributedApplicationBuilder.Create(testOutputHelper);
        IResourceBuilder<FlociAzureContainerResource> azure = builder.AddFlociAzure("floci-az")
            .WithDataBindMount(data.Path);
        IResourceBuilder<FlociAzureStorageResource> storage = azure.WithStorage();
        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);

        await using DistributedApplication app = await builder.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);
        await WaitForFinishedAsync(app, seed.Resource.Name, timeout.Token);

        BlobContainerClient container = await GetContainerAsync(app, storage.Resource.Name, "submission-documents", timeout.Token);
        await container.GetBlobClient("root.txt").UploadAsync(BinaryData.FromString("edited"), overwrite: true, timeout.Token);
        source.Write("later.txt", "later");

        await RestartAndWaitForNewSeedCycleAsync(app, azure.Resource.Name, seed.Resource.Name, timeout.Token);

        container = await GetContainerAsync(app, storage.Resource.Name, "submission-documents", timeout.Token);
        Assert.Equal("edited", await ReadBlobAsync(container, "root.txt", timeout.Token));
        Assert.Equal("later", await ReadBlobAsync(container, "later.txt", timeout.Token));
    }

    [Fact]
    public async Task ReseedReplacesSameNamedBlobsAndKeepsDestinationOnlyBlobs()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        source.Write("root.txt", "original");

        using CancellationTokenSource timeout = CreateTimeout();
        using IDistributedApplicationTestingBuilder builder = TestDistributedApplicationBuilder.Create(testOutputHelper);
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();
        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);

        await using DistributedApplication app = await builder.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);
        await WaitForFinishedAsync(app, seed.Resource.Name, timeout.Token);

        BlobContainerClient container = await GetContainerAsync(app, storage.Resource.Name, "submission-documents", timeout.Token);
        await container.GetBlobClient("root.txt").UploadAsync(BinaryData.FromString("edited"), overwrite: true, timeout.Token);
        await container.GetBlobClient("destination-only.txt").UploadAsync(BinaryData.FromString("keep"), overwrite: true, timeout.Token);
        source.Write("root.txt", "reseeded");

        ExecuteCommandResult result = await app.ResourceCommands.ExecuteCommandAsync(seed.Resource.Name, "reseed-blobs", timeout.Token);
        Assert.True(result.Success, result.Message);
        await WaitForFinishedAsync(app, seed.Resource.Name, timeout.Token);

        Assert.Equal("reseeded", await ReadBlobAsync(container, "root.txt", timeout.Token));
        Assert.Equal("keep", await ReadBlobAsync(container, "destination-only.txt", timeout.Token));
    }

    [Fact]
    public async Task InMemoryEmulatorRestartStartsANewSeedCycle()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        source.Write("root.txt", "original");

        using CancellationTokenSource timeout = CreateTimeout();
        using IDistributedApplicationTestingBuilder builder = TestDistributedApplicationBuilder.Create(testOutputHelper);
        IResourceBuilder<FlociAzureContainerResource> azure = builder.AddFlociAzure("floci-az");
        IResourceBuilder<FlociAzureStorageResource> storage = azure.WithStorage();
        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);

        await using DistributedApplication app = await builder.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);
        await WaitForFinishedAsync(app, seed.Resource.Name, timeout.Token);

        BlobContainerClient container = await GetContainerAsync(app, storage.Resource.Name, "submission-documents", timeout.Token);
        await container.GetBlobClient("destination-only.txt").UploadAsync(BinaryData.FromString("gone"), overwrite: true, timeout.Token);
        source.Write("root.txt", "after-restart");

        await RestartAndWaitForNewSeedCycleAsync(app, azure.Resource.Name, seed.Resource.Name, timeout.Token);

        container = await GetContainerAsync(app, storage.Resource.Name, "submission-documents", timeout.Token);
        Assert.Equal("after-restart", await ReadBlobAsync(container, "root.txt", timeout.Token));
        Assert.False(await container.GetBlobClient("destination-only.txt").ExistsAsync(timeout.Token));
        Assert.Equal(0, GetExitCode(app, seed.Resource.Name));
    }

    [Fact]
    public async Task MissingSourceDirectoryMarksSeedFailedToStart()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        source.Write("root.txt", "root");

        using CancellationTokenSource timeout = CreateTimeout();
        using IDistributedApplicationTestingBuilder builder = TestDistributedApplicationBuilder.Create(testOutputHelper);
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();
        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);
        source.Delete();

        await using DistributedApplication app = await builder.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);
        await app.ResourceNotifications.WaitForResourceAsync(seed.Resource.Name, KnownResourceStates.FailedToStart, timeout.Token);

        Assert.Equal(KnownResourceStates.FailedToStart, GetState(app, seed.Resource.Name));
    }

    [Fact]
    public async Task FailedReseedReturnsFailedCommandResult()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        source.Write("root.txt", "root");

        using CancellationTokenSource timeout = CreateTimeout();
        using IDistributedApplicationTestingBuilder builder = TestDistributedApplicationBuilder.Create(testOutputHelper);
        IResourceBuilder<FlociAzureContainerResource> azure = builder.AddFlociAzure("floci-az");
        IResourceBuilder<FlociAzureStorageResource> storage = azure.WithStorage();
        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);

        await using DistributedApplication app = await builder.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);
        await WaitForFinishedAsync(app, seed.Resource.Name, timeout.Token);

        ExecuteCommandResult stop = await app.ResourceCommands.ExecuteCommandAsync(azure.Resource.Name, "stop", timeout.Token);
        Assert.True(stop.Success, stop.Message);
        await app.ResourceNotifications.WaitForResourceAsync(azure.Resource.Name, KnownResourceStates.Exited, timeout.Token);

        Stopwatch duration = Stopwatch.StartNew();
        ExecuteCommandResult reseed = await app.ResourceCommands.ExecuteCommandAsync(seed.Resource.Name, "reseed-blobs", timeout.Token);
        duration.Stop();
        Assert.False(reseed.Success);
        Assert.False(string.IsNullOrWhiteSpace(reseed.Message));
        Assert.True(duration.Elapsed < TimeSpan.FromSeconds(30), $"Stopped-emulator reseed took {duration.Elapsed}.");
        await app.ResourceNotifications.WaitForResourceAsync(seed.Resource.Name, KnownResourceStates.FailedToStart, timeout.Token);
        Assert.Equal(KnownResourceStates.FailedToStart, GetState(app, seed.Resource.Name));
        Assert.Equal(1, GetExitCode(app, seed.Resource.Name));
    }

    [Fact]
    public async Task OverlappingReseedDoesNotCorruptSeededBlobs()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        source.Write("root.txt", "original");
        source.WriteBytes("payload.bin", 2 * 1024 * 1024);

        using CancellationTokenSource timeout = CreateTimeout();
        using IDistributedApplicationTestingBuilder builder = TestDistributedApplicationBuilder.Create(testOutputHelper);
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();
        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);

        await using DistributedApplication app = await builder.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);
        await WaitForFinishedAsync(app, seed.Resource.Name, timeout.Token);

        Task<ExecuteCommandResult> first = app.ResourceCommands.ExecuteCommandAsync(seed.Resource.Name, "reseed-blobs", timeout.Token);
        Task<ExecuteCommandResult> second = app.ResourceCommands.ExecuteCommandAsync(seed.Resource.Name, "reseed-blobs", timeout.Token);
        ExecuteCommandResult[] results = await Task.WhenAll(first, second);

        Assert.Contains(results, result => result.Success);
        Assert.All(results, result => Assert.True(result.Success || result.Message == "Blob reseed was cancelled.", result.Message));
        await WaitForFinishedAsync(app, seed.Resource.Name, timeout.Token);

        BlobContainerClient container = await GetContainerAsync(app, storage.Resource.Name, "submission-documents", timeout.Token);
        Assert.Equal("original", await ReadBlobAsync(container, "root.txt", timeout.Token));
        Assert.Equal(2 * 1024 * 1024, (await container.GetBlobClient("payload.bin").GetPropertiesAsync(cancellationToken: timeout.Token)).Value.ContentLength);
    }

    [Fact]
    public async Task StoppingTheAppHostCancelsAnInProgressSeed()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        for (int i = 0; i < 80; i++)
        {
            source.WriteBytes($"payload-{i:D3}.bin", 512 * 1024);
        }

        using CancellationTokenSource timeout = CreateTimeout();
        using IDistributedApplicationTestingBuilder builder = TestDistributedApplicationBuilder.Create(testOutputHelper);
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();
        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);

        await using DistributedApplication app = await builder.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);
        await app.ResourceNotifications.WaitForResourceAsync(seed.Resource.Name, KnownResourceStates.Starting, timeout.Token);
        Assert.Equal(KnownResourceStates.Starting, GetState(app, seed.Resource.Name));

        await app.StopAsync(timeout.Token);
        Assert.NotEqual(KnownResourceStates.Finished, GetState(app, seed.Resource.Name));
    }

    [Fact]
    public async Task WaitForCompletionStartsDependentOnlyAfterBlobsExist()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        source.Write("root.txt", "root");
        source.WriteBytes("payload.bin", 2 * 1024 * 1024);

        using CancellationTokenSource timeout = CreateTimeout();
        using IDistributedApplicationTestingBuilder builder = TestDistributedApplicationBuilder.Create(testOutputHelper);
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();
        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);
        builder.AddExecutable("worker", "dotnet", builder.AppHostDirectory, "--version")
            .WaitForCompletion(seed);

        await using DistributedApplication app = await builder.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);
        await app.ResourceNotifications.WaitForResourceAsync(
            "worker",
            [KnownResourceStates.Exited, KnownResourceStates.Finished],
            timeout.Token);

        Assert.Equal(KnownResourceStates.Finished, GetState(app, seed.Resource.Name));
        Assert.Equal(0, GetExitCode(app, seed.Resource.Name));
        BlobContainerClient container = await GetContainerAsync(app, storage.Resource.Name, "submission-documents", timeout.Token);
        Assert.Equal("root", await ReadBlobAsync(container, "root.txt", timeout.Token));
        Assert.Equal(2 * 1024 * 1024, (await container.GetBlobClient("payload.bin").GetPropertiesAsync(cancellationToken: timeout.Token)).Value.ContentLength);
    }

    [Fact]
    public async Task StorageBecomesHealthyBeforeALongSeedFinishes()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        for (int i = 0; i < 80; i++)
        {
            source.WriteBytes($"payload-{i:D3}.bin", 512 * 1024);
        }

        using CancellationTokenSource timeout = CreateTimeout();
        using IDistributedApplicationTestingBuilder builder = TestDistributedApplicationBuilder.Create(testOutputHelper);
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();
        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);

        await using DistributedApplication app = await builder.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);
        await app.ResourceNotifications.WaitForResourceHealthyAsync(storage.Resource.Name, timeout.Token);

        string? seedState = GetState(app, seed.Resource.Name);
        Assert.NotEqual(KnownResourceStates.Finished, seedState);
        await WaitForFinishedAsync(app, seed.Resource.Name, timeout.Token);
        Assert.Equal(0, GetExitCode(app, seed.Resource.Name));
    }

    [Fact]
    public async Task DependentStartedWhileTheEmulatorStopsWaitsForTheNextSeedRun()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        source.Write("root.txt", "root");

        using CancellationTokenSource timeout = CreateTimeout();
        using IDistributedApplicationTestingBuilder builder = TestDistributedApplicationBuilder.Create(testOutputHelper);
        IResourceBuilder<FlociAzureContainerResource> azure = builder.AddFlociAzure("floci-az");
        IResourceBuilder<FlociAzureStorageResource> storage = azure.WithStorage();
        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);
        builder.AddExecutable("worker", "dotnet", builder.AppHostDirectory, "--version")
            .WithExplicitStart()
            .WaitForCompletion(seed);

        await using DistributedApplication app = await builder.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);
        await WaitForFinishedAsync(app, seed.Resource.Name, timeout.Token);
        DateTime? firstRunStart = GetStartTimeStamp(app, seed.Resource.Name);

        Task<ExecuteCommandResult> restart = app.ResourceCommands.ExecuteCommandAsync(azure.Resource.Name, "restart", timeout.Token);
        await app.ResourceNotifications.WaitForResourceAsync(azure.Resource.Name, KnownResourceStates.Stopping, timeout.Token);

        Task<DateTime?> seedStartWhenWorkerRuns = Task.Run(async () =>
        {
            await app.ResourceNotifications.WaitForResourceAsync(
                "worker",
                [KnownResourceStates.Running, KnownResourceStates.Exited, KnownResourceStates.Finished],
                timeout.Token);
            return GetStartTimeStamp(app, seed.Resource.Name);
        });

        ExecuteCommandResult start = await app.ResourceCommands.ExecuteCommandAsync("worker", "start", timeout.Token);
        Assert.True(start.Success, start.Message);
        ExecuteCommandResult restarted = await restart;
        Assert.True(restarted.Success, restarted.Message);
        Assert.True(await seedStartWhenWorkerRuns > firstRunStart, "The worker ran before the seed ran again after the emulator restart.");
    }

    [Fact]
    public async Task DependentStartedWhileTheEmulatorIsStoppedWaitsForTheNextSeedRun()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        source.Write("root.txt", "root");

        using CancellationTokenSource timeout = CreateTimeout();
        using IDistributedApplicationTestingBuilder builder = TestDistributedApplicationBuilder.Create(testOutputHelper);
        IResourceBuilder<FlociAzureContainerResource> azure = builder.AddFlociAzure("floci-az");
        IResourceBuilder<FlociAzureStorageResource> storage = azure.WithStorage();
        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);
        builder.AddExecutable("worker", "dotnet", builder.AppHostDirectory, "--version")
            .WithExplicitStart()
            .WaitForCompletion(seed);

        await using DistributedApplication app = await builder.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);
        await WaitForFinishedAsync(app, seed.Resource.Name, timeout.Token);
        DateTime? firstRunStart = GetStartTimeStamp(app, seed.Resource.Name);

        ExecuteCommandResult stop = await app.ResourceCommands.ExecuteCommandAsync(azure.Resource.Name, "stop", timeout.Token);
        Assert.True(stop.Success, stop.Message);
        await app.ResourceNotifications.WaitForResourceAsync(azure.Resource.Name, KnownResourceStates.Exited, timeout.Token);

        Task<DateTime?> seedStartWhenWorkerRuns = Task.Run(async () =>
        {
            await app.ResourceNotifications.WaitForResourceAsync(
                "worker",
                [KnownResourceStates.Running, KnownResourceStates.Exited, KnownResourceStates.Finished],
                timeout.Token);
            return GetStartTimeStamp(app, seed.Resource.Name);
        });

        Task<ExecuteCommandResult> start = app.ResourceCommands.ExecuteCommandAsync("worker", "start", timeout.Token);
        await app.ResourceNotifications.WaitForResourceAsync(
            "worker",
            [KnownResourceStates.Waiting, KnownResourceStates.Running, KnownResourceStates.Exited, KnownResourceStates.Finished],
            timeout.Token);
        ExecuteCommandResult emulatorStart = await app.ResourceCommands.ExecuteCommandAsync(azure.Resource.Name, "start", timeout.Token);
        Assert.True(emulatorStart.Success, emulatorStart.Message);
        ExecuteCommandResult started = await start;
        Assert.True(started.Success, started.Message);
        Assert.True(await seedStartWhenWorkerRuns > firstRunStart, "The worker ran while the emulator was stopped, before the seed ran again.");
    }

    private static CancellationTokenSource CreateTimeout()
    {
        CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        return timeout;
    }

    private static async Task WaitForFinishedAsync(DistributedApplication app, string resourceName, CancellationToken cancellationToken)
    {
        await app.ResourceNotifications.WaitForResourceAsync(resourceName, KnownResourceStates.Finished, cancellationToken);
    }

    private static async Task RestartAndWaitForNewSeedCycleAsync(
        DistributedApplication app,
        string emulatorName,
        string seedName,
        CancellationToken cancellationToken)
    {
        DateTime? previousStart = GetStartTimeStamp(app, seedName);
        Assert.NotNull(previousStart);

        ExecuteCommandResult restart = await app.ResourceCommands.ExecuteCommandAsync(emulatorName, "restart", cancellationToken);
        Assert.True(restart.Success, restart.Message);
        await app.ResourceNotifications.WaitForResourceAsync(
            seedName,
            resourceEvent => resourceEvent.Snapshot.State?.Text == KnownResourceStates.Finished &&
                resourceEvent.Snapshot.StartTimeStamp is DateTime start &&
                start > previousStart,
            cancellationToken);
    }

    private static async Task<BlobContainerClient> GetContainerAsync(
        DistributedApplication app,
        string storageName,
        string containerName,
        CancellationToken cancellationToken)
    {
        string? connectionString = await app.GetConnectionStringAsync(storageName, cancellationToken);
        Assert.NotNull(connectionString);
        return new BlobServiceClient(connectionString).GetBlobContainerClient(containerName);
    }

    private static async Task<string> ReadBlobAsync(BlobContainerClient container, string blobName, CancellationToken cancellationToken)
    {
        BlobDownloadResult download = (await container.GetBlobClient(blobName).DownloadContentAsync(cancellationToken)).Value;
        return download.Content.ToString();
    }

    private static async Task<List<string>> ListBlobNamesAsync(BlobContainerClient container, CancellationToken cancellationToken)
    {
        List<string> names = [];
        await foreach (BlobItem blob in container.GetBlobsAsync(cancellationToken: cancellationToken))
        {
            names.Add(blob.Name);
        }

        return names;
    }

    private static string? GetState(DistributedApplication app, string resourceName)
    {
        Assert.True(app.ResourceNotifications.TryGetCurrentState(resourceName, out ResourceEvent? resourceEvent));
        return resourceEvent.Snapshot.State?.Text;
    }

    private static int? GetExitCode(DistributedApplication app, string resourceName)
    {
        Assert.True(app.ResourceNotifications.TryGetCurrentState(resourceName, out ResourceEvent? resourceEvent));
        return resourceEvent.Snapshot.ExitCode;
    }

    private static DateTime? GetStartTimeStamp(DistributedApplication app, string resourceName)
    {
        Assert.True(app.ResourceNotifications.TryGetCurrentState(resourceName, out ResourceEvent? resourceEvent));
        return resourceEvent.Snapshot.StartTimeStamp;
    }
}
