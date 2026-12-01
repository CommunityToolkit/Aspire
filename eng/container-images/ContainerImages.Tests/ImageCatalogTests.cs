namespace ContainerImages.Tests;

public sealed class ImageCatalogTests
{
    private const string Source = """
        namespace Example;
        internal static class ExampleContainerImageTags
        {
            public const string Registry = "ghcr.io";
            public const string Image = "example/service";
            /// <summary>v1.2.3</summary>
            public const string Tag = "v1.2.3";
        }
        """;

    [Fact]
    public void ReadsAndRewritesOnlyTagAndValueDocumentation()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "ExampleContainerImageTags.cs");
        try
        {
            File.WriteAllText(path, Source);
            var image = Assert.Single(ImageCatalog.ReadFile(path, Source));
            Assert.Equal("ghcr.io/example/service:v1.2.3", image.Reference);
            var result = ImageCatalog.ReplaceTag(image, "v1.2.4");
            Assert.Equal(Source.Replace("v1.2.3", "v1.2.4", StringComparison.Ordinal), result);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("internal static class", "internal sealed class")]
    [InlineData("public const string Tag", "public static string Tag")]
    [InlineData("public const string Tag", "internal const string Tag")]
    [InlineData("Tag = \"v1.2.3\"", "Tag = GetTag()")]
    [InlineData("public const string Image", "public const string OtherImage")]
    [InlineData("ghcr.io", "ghcr.io/path")]
    [InlineData("example/service", "example/service:latest")]
    [InlineData("example/service", "example/service?tag=1")]
    public void RejectsUnmanagedMetadataShapes(string original, string replacement)
    {
        Assert.Throws<InvalidDataException>(() => ImageCatalog.ReadFile(
            "ExampleContainerImageTags.cs", Source.Replace(original, replacement, StringComparison.Ordinal)));
    }

    [Fact]
    public void RejectsMismatchedFilename()
    {
        Assert.Throws<InvalidDataException>(() => ImageCatalog.ReadFile("Unexpected.cs", Source));
    }

    [Theory]
    [InlineData("""class Builder { void Add() { builder.WithImage("repo/image", "1.2"); } }""")]
    [InlineData("""class Builder { void Add() { builder.WithImageTag("1.2"); } }""")]
    [InlineData("""class Builder { object Add() => new ContainerImageAnnotation { Image = "repo/image" }; }""")]
    public void RejectsNewInlineDefaults(string source)
    {
        Assert.Throws<InvalidDataException>(() => ImageCatalog.ReadFile("Builder.cs", source));
    }

    [Fact]
    public void AllowsSettingsWithoutImageMetadataAndCallerOverrides()
    {
        Assert.Empty(ImageCatalog.ReadFile("Settings.cs", """
            internal static class ActiveMQContainerImageSettings { public const string DataPath = "/data"; }
            class Builder { void Add(string tag) { builder.WithImageTag(tag); } }
            """));
    }

    [Fact]
    public void ReadsModernExtensionBlocks()
    {
        Assert.Empty(ImageCatalog.ReadFile("Builder.cs", """
            static class Builder
            {
                extension(SomeBuilder builder)
                {
                    public void Add() { builder.WithImage(ExampleContainerImageTags.Image, ExampleContainerImageTags.Tag); }
                }
            }
            """));
    }
}
