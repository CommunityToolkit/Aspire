namespace ContainerImages.Tests;

public sealed class ImageUpdaterTests
{
    [Fact]
    public async Task ChoosesSharedVersionAndPreservesDerivedVariantsAndPlatforms()
    {
        var fake = new Registry();
        var images = new[]
        {
            Image("FlareIngestContainerImageTags", "1.0.0"),
            Image("FlareApiContainerImageTags", "1.0.0"),
            Image("K6ContainerImageTags", "1.0.0"),
            Image("SurrealDbContainerImageTags", "v1.0.0"),
            Image("K3sContainerImageTags", "v1.36.4-k3s1"),
            Image("KubectlContainerImageTags", "1.36.4")
        };
        fake.Tags[images[0].Type] = ["1.0.0", "1.1.0", "1.2.0"];
        fake.Tags[images[1].Type] = ["1.0.0", "1.1.0"];
        fake.Tags[images[2].Type] = ["1.0.0", "1.1.0", "1.2.0"];
        fake.Absent.Add(("K6ContainerImageTags", "1.2.0-with-browser"));
        fake.Tags[images[3].Type] = ["v1.0.0", "v1.1.0", "v1.2.0"];
        fake.Absent.Add(("SurrealDbContainerImageTags", "v1.2.0-dev"));
        fake.Tags[images[4].Type] = ["v1.36.4-k3s1", "v1.36.4-k3s2", "v1.37.1-k3s1"];
        fake.Tags[images[5].Type] = ["1.36.4", "1.36.5"];
        var plan = await new ImageUpdater(fake).PlanAsync(images, CancellationToken.None);
        Assert.Equal("1.1.0", plan.Updates.Single(u => u.Image.Type == images[0].Type).Tag);
        Assert.Equal("1.1.0", plan.Updates.Single(u => u.Image.Type == images[1].Type).Tag);
        Assert.Equal("1.1.0", plan.Updates.Single(u => u.Image.Type == images[2].Type).Tag);
        Assert.Equal("v1.1.0", plan.Updates.Single(u => u.Image.Type == images[3].Type).Tag);
        Assert.Equal("v1.36.4-k3s2", plan.Updates.Single(u => u.Image.Type == images[4].Type).Tag);
        Assert.Equal("1.36.5", plan.Updates.Single(u => u.Image.Type == images[5].Type).Tag);
    }

    [Fact]
    public async Task RejectsUpdatesDroppingBaselineArchitecture()
    {
        var image = Image("ExampleContainerImageTags", "1.0.0");
        var fake = new Registry { ReducedPlatform = (image.Type, "1.1.0") };
        fake.Tags[image.Type] = ["1.0.0", "1.1.0"];
        var plan = await new ImageUpdater(fake).PlanAsync(
            [image, Image("K3sContainerImageTags", "v1.36.4-k3s1"), Image("KubectlContainerImageTags", "1.36.4")], CancellationToken.None);
        Assert.Empty(plan.Updates);
        Assert.Contains(plan.Status, line => line.StartsWith("Rejected:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NoOpIsEmptyAndNetworkErrorsAreNotReportedAsCurrent()
    {
        var images = new[] { Image("K3sContainerImageTags", "v1.36.4-k3s1"), Image("KubectlContainerImageTags", "1.36.4") };
        var fake = new Registry();
        Assert.Empty((await new ImageUpdater(fake).PlanAsync(images, CancellationToken.None)).Updates);
        fake.Fail = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => new ImageUpdater(fake).PlanAsync(images, CancellationToken.None));
    }

    private static ImageDefault Image(string type, string tag) => new("", type, "docker.io", $"example/{type.ToLowerInvariant()}", tag);

    private sealed class Registry : IRegistryClient
    {
        internal Dictionary<string, IReadOnlyList<string>> Tags { get; } = [];
        internal HashSet<(string, string)> Absent { get; } = [];
        internal (string, string)? ReducedPlatform { get; init; }
        internal bool Fail { get; set; }

        public Task<IReadOnlyList<string>> TagsAsync(ImageDefault image, CancellationToken cancellationToken) =>
            Fail ? throw new HttpRequestException("Registry unavailable") : Task.FromResult(Tags.GetValueOrDefault(image.Type) ?? [image.Tag]);

        public Task<IReadOnlySet<string>?> PlatformsAsync(ImageDefault image, string tag, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<string>?>(Absent.Contains((image.Type, tag)) ? null :
                new HashSet<string>(ReducedPlatform == (image.Type, tag) ? ["linux/amd64"] : ["linux/amd64", "linux/arm64"]));
    }
}
