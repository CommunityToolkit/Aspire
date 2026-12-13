namespace ContainerImages.Tests;

public sealed class TagPolicyTests
{
    [Theory]
    [InlineData("1.2.3", "1.10.0", true)]
    [InlineData("1.2.3", "1.2.2", false)]
    [InlineData("1.2.3", "2.0.0", false)]
    [InlineData("0.12.1", "0.12.9", true)]
    [InlineData("0.12.1", "0.13.0", false)]
    [InlineData("v1.2.3", "1.2.4", false)]
    [InlineData("1.2", "1.3", true)]
    [InlineData("1.2", "1.3.0", false)]
    [InlineData("2.1.2-alpine", "2.2.0-alpine", true)]
    [InlineData("2.1.2-alpine", "2.2.0", false)]
    [InlineData("7.2-latest", "7.3-latest", true)]
    [InlineData("7.2-latest", "7.3-beta", false)]
    [InlineData("1.2.3", "1.3.0-rc.1", false)]
    [InlineData("v1.36.4-k3s1", "v1.36.4-k3s10", true)]
    [InlineData("v1.36.4-k3s2", "v1.36.4-k3s1", false)]
    public void PreservesReleaseBoundariesAndTagShape(string current, string candidate, bool accepted)
    {
        Assert.Equal(accepted, ReleaseTag.Parse(current)!.Accepts(ReleaseTag.Parse(candidate)!));
    }

    [Theory]
    [InlineData("0.34.4", "0.40.21", true)]
    [InlineData("0.34.4", "0.34.5", false)]
    [InlineData("0.34.4", "1.0.0", true)]
    [InlineData("1.2.3", "2.0.0", true)]
    [InlineData("1.2.3", "1.3.0", false)]
    [InlineData("1.2.3", "0.9.0", false)]
    [InlineData("0.34.4", "0.40.21-rocm", false)]
    [InlineData("v1.2.3", "2.0.0", false)]
    [InlineData("1.2", "2.0.0", false)]
    public void IdentifiesNewerReleaseLinesOutsideTheAutomaticBoundary(string current, string candidate, bool newerLine)
    {
        Assert.Equal(newerLine, ReleaseTag.Parse(current)!.IsNewerReleaseLine(ReleaseTag.Parse(candidate)!));
    }

    [Theory]
    [InlineData("latest")]
    [InlineData("debian")]
    [InlineData("1.99999999999999999999.0")]
    public void DoesNotGuessUnversionedOrInvalidTags(string tag)
    {
        Assert.Null(ReleaseTag.Parse(tag));
    }

    [Fact]
    public void SelectsNumericRatherThanLexicalLatest()
    {
        var values = new[] { "v1.36.4-k3s9", "v1.36.4-k3s10", "v1.36.4-k3s2" };
        Assert.Equal("v1.36.4-k3s10", values.Select(ReleaseTag.Parse).OrderDescending().First()!.Text);
    }

    [Theory]
    [InlineData("FlareApiContainerImageTags", "1.1.0")]
    [InlineData("VLLMRocmContainerImageTags", "0.34.0")]
    [InlineData("KubectlContainerImageTags", "1.37.1")]
    [InlineData("SftpContainerImageTags", "latest")]
    public void ConventionCheckRejectsCoordinatedDriftAndUnclassifiedAliases(string type, string tag)
    {
        var defaults = new Dictionary<string, string>
        {
            ["FlareIngestContainerImageTags"] = "1.0.0",
            ["FlareApiContainerImageTags"] = "1.0.0",
            ["FlareDashboardContainerImageTags"] = "1.0.0",
            ["FlareAlertWorkerContainerImageTags"] = "1.0.0",
            ["VLLMContainerImageTags"] = "0.33.0",
            ["VLLMRocmContainerImageTags"] = "0.33.0",
            ["K3sContainerImageTags"] = "v1.36.4-k3s1",
            ["KubectlContainerImageTags"] = "1.36.4",
            ["SftpContainerImageTags"] = "debian"
        };
        var images = defaults.Select(pair => new ImageDefault("", pair.Key, "docker.io", "example/service", pair.Value)).ToArray();
        TagPolicy.Validate(images);
        Assert.Throws<InvalidDataException>(() => TagPolicy.Validate(images.Select(i => i.Type == type ? i with { Tag = tag } : i).ToArray()));
    }
}
