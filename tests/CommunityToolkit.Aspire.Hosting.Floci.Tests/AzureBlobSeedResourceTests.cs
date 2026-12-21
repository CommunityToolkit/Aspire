using Aspire.Hosting;
using Aspire.Hosting.Utils;

namespace CommunityToolkit.Aspire.Hosting.Floci.Tests;

public class AzureBlobSeedResourceTests
{
    [Fact]
    public void AddBlobSeedDefaultsContainerNameToResourceName()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();

        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);

        Assert.Equal("submission-documents", seed.Resource.Name);
        Assert.Equal("submission-documents", seed.Resource.ContainerName);
        Assert.Equal(Path.GetFullPath(source.Path), seed.Resource.Source);
    }

    [Fact]
    public void AddBlobSeedHonorsExplicitContainerName()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();

        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed(
            "seed",
            source.Path,
            containerName: "submission-documents");

        Assert.Equal("seed", seed.Resource.Name);
        Assert.Equal("submission-documents", seed.Resource.ContainerName);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("a-b")]
    [InlineData("blob0")]
    public void AddBlobSeedAcceptsValidContainerNames(string containerName)
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();

        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("seed", source.Path, containerName);

        Assert.Equal(containerName, seed.Resource.ContainerName);
    }

    [Fact]
    public void AddBlobSeedAcceptsMaximumLengthContainerName()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();
        string containerName = new('a', 63);

        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("seed", source.Path, containerName);

        Assert.Equal(containerName, seed.Resource.ContainerName);
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("Abc")]
    [InlineData("-abc")]
    [InlineData("abc-")]
    [InlineData("a--b")]
    [InlineData("a_b")]
    [InlineData("a.b")]
    public void AddBlobSeedRejectsInvalidContainerNames(string containerName)
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();

        ArgumentException exception = Assert.Throws<ArgumentException>(
            () => storage.AddBlobSeed("seed", source.Path, containerName));

        Assert.Equal("containerName", exception.ParamName);
    }

    [Fact]
    public void AddBlobSeedRejectsTooLongContainerName()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();

        ArgumentException exception = Assert.Throws<ArgumentException>(
            () => storage.AddBlobSeed("seed", source.Path, new string('a', 64)));

        Assert.Equal("containerName", exception.ParamName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void AddBlobSeedRejectsBlankContainerNameOverride(string? containerName)
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();

        if (containerName is null)
        {
            IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path, containerName);
            Assert.Equal("submission-documents", seed.Resource.ContainerName);
            return;
        }

        ArgumentException exception = Assert.Throws<ArgumentException>(
            () => storage.AddBlobSeed("seed", source.Path, containerName));
        Assert.Equal("containerName", exception.ParamName);
    }

    [Fact]
    public void AddBlobSeedRejectsInvalidDefaultContainerNameFromResourceName()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();

        ArgumentException exception = Assert.Throws<ArgumentException>(
            () => storage.AddBlobSeed("Seed", source.Path));

        Assert.Equal("name", exception.ParamName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void AddBlobSeedRejectsBlankSource(string? source)
    {
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();

        if (source is null)
        {
            Assert.Throws<ArgumentNullException>(() => storage.AddBlobSeed("seed", source!));
            return;
        }

        Assert.Throws<ArgumentException>(() => storage.AddBlobSeed("seed", source));
    }

    [Fact]
    public void AddBlobSeedRejectsNullBuilder()
    {
        IResourceBuilder<FlociAzureStorageResource> storage = null!;

        Assert.Throws<ArgumentNullException>(() => storage.AddBlobSeed("seed", "Fixtures"));
    }

    [Fact]
    public void AddBlobSeedResolvesRelativeSourceAgainstAppHostDirectory()
    {
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        string relative = Path.Combine("blob-seed-fixtures", Guid.NewGuid().ToString("N"));
        string absolute = Path.Combine(builder.AppHostDirectory, relative);
        Directory.CreateDirectory(absolute);

        try
        {
            IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();
            IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", relative);

            Assert.Equal(Path.GetFullPath(absolute), seed.Resource.Source);
        }
        finally
        {
            Directory.Delete(absolute, recursive: true);
        }
    }

    [Fact]
    public void AddBlobSeedAllowsEmptyDirectory()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();

        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);

        Assert.Equal(Path.GetFullPath(source.Path), seed.Resource.Source);
    }

    [Fact]
    public void AddBlobSeedThrowsWhenSourceDirectoryIsMissingInRunMode()
    {
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();
        string missing = Path.Combine("missing-blob-seed", Guid.NewGuid().ToString("N"));

        DistributedApplicationException exception = Assert.Throws<DistributedApplicationException>(
            () => storage.AddBlobSeed("submission-documents", missing));

        Assert.Contains(missing, exception.Message);
    }

    [Fact]
    public void AddBlobSeedSkipsMissingDirectoryCheckInPublishMode()
    {
        using IDistributedApplicationTestingBuilder builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish);
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();
        string missing = Path.Combine("missing-blob-seed", Guid.NewGuid().ToString("N"));

        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", missing);

        Assert.False(builder.ExecutionContext.IsRunMode);
        Assert.Equal(Path.GetFullPath(missing, builder.AppHostDirectory), seed.Resource.Source);
    }

    [Fact]
    public void AddBlobSeedParentsTheSeedUnderStorageAndExcludesItFromTheManifest()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();
        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);

        Assert.Same(storage.Resource, seed.Resource.Parent);
        Assert.False(seed.Resource is IResourceWithParent);
        Assert.Contains(
            seed.Resource.Annotations.OfType<ResourceRelationshipAnnotation>(),
            annotation => annotation.Type == "Parent" && ReferenceEquals(annotation.Resource, storage.Resource));
        Assert.Contains(ManifestPublishingCallbackAnnotation.Ignore, seed.Resource.Annotations);
        Assert.False(seed.Resource is IResourceWithConnectionString);
        Assert.IsAssignableFrom<IResourceWithConnectionString>(storage.Resource);
    }

    [Fact]
    public async Task AddBlobSeedLeavesStorageReferencesUnchanged()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        IResourceBuilder<FlociAzureContainerResource> floci = builder.AddFlociAzure("floci-az");
        IResourceBuilder<FlociAzureStorageResource> storage = floci.WithStorage();
        _ = storage.AddBlobSeed("submission-documents", source.Path);
        IResourceBuilder<ExecutableResource> worker = builder.AddExecutable("worker", "dotnet", ".").WithReference(storage);

        Dictionary<string, object> envVars = await ResolveEnvironmentAsync(builder, worker);

        ConnectionStringReference connectionStringReference = Assert.IsType<ConnectionStringReference>(envVars["ConnectionStrings__storage"]);
        Assert.Same(storage.Resource, connectionStringReference.Resource);
        Assert.Empty(storage.Resource.Annotations.OfType<HealthCheckAnnotation>());
        Assert.True(storage.Resource.TryGetAnnotationsIncludingAncestorsOfType<HealthCheckAnnotation>(out IEnumerable<HealthCheckAnnotation>? healthChecks));
        Assert.Equal(
            floci.Resource.Annotations.OfType<HealthCheckAnnotation>().Select(annotation => annotation.Key),
            healthChecks.Select(annotation => annotation.Key));
    }

    [Fact]
    public void AddBlobSeedSupportsWaitForCompletionWithoutChangingStorageWait()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();
        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);
        IResourceBuilder<ExecutableResource> worker = builder.AddExecutable("worker", "dotnet", ".")
            .WithReference(storage)
            .WaitForCompletion(seed)
            .WaitFor(storage);

        Assert.Contains(
            worker.Resource.Annotations.OfType<WaitAnnotation>(),
            annotation => ReferenceEquals(annotation.Resource, seed.Resource) && annotation.WaitType == WaitType.WaitForCompletion);
        Assert.Contains(
            worker.Resource.Annotations.OfType<WaitAnnotation>(),
            annotation => ReferenceEquals(annotation.Resource, storage.Resource) && annotation.WaitType == WaitType.WaitUntilHealthy);
        ResourceCommandAnnotation command = Assert.Single(seed.Resource.Annotations.OfType<ResourceCommandAnnotation>());
        Assert.Equal("reseed-blobs", command.Name);
        Assert.Equal("Reseed Blobs", command.DisplayName);
        Assert.False(string.IsNullOrWhiteSpace(command.ConfirmationMessage));
    }

    [Fact]
    public void AddBlobSeedDoesNotRegisterReseedCommandInPublishMode()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        using IDistributedApplicationTestingBuilder builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish);
        IResourceBuilder<FlociAzureStorageResource> storage = builder.AddFlociAzure("floci-az").WithStorage();
        IResourceBuilder<FlociAzureBlobSeedResource> seed = storage.AddBlobSeed("submission-documents", source.Path);

        Assert.DoesNotContain(seed.Resource.Annotations, annotation => annotation is ResourceCommandAnnotation);
    }

    private static async Task<Dictionary<string, object>> ResolveEnvironmentAsync<T>(
        IDistributedApplicationBuilder builder,
        IResourceBuilder<T> dependent)
        where T : IResource
    {
        Assert.True(dependent.Resource.TryGetAnnotationsOfType(out IEnumerable<EnvironmentCallbackAnnotation>? envAnnotations));

        Dictionary<string, object> envVars = [];
        EnvironmentCallbackContext context = new(builder.ExecutionContext, envVars);
        foreach (EnvironmentCallbackAnnotation annotation in envAnnotations!)
        {
            await annotation.Callback(context);
        }

        return envVars;
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        private TemporaryDirectory(string path)
        {
            Path = path;
        }

        public string Path { get; }

        public static TemporaryDirectory Create()
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "floci-blob-seed-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return new TemporaryDirectory(path);
        }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
