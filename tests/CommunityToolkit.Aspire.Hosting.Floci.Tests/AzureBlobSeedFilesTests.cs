namespace CommunityToolkit.Aspire.Hosting.Floci.Tests;

public class AzureBlobSeedFilesTests
{
    [Fact]
    public void EnumerateSkipsDotFilesAndDotDirectoriesAndUsesForwardSlashes()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();
        source.Write("root.txt", "root");
        source.Write(Path.Combine("nested", "child.txt"), "child");
        source.Write(".hidden", "hidden");
        source.Write(Path.Combine("nested", ".secret"), "secret");
        source.Write(Path.Combine(".git", "config"), "config");

        IReadOnlyList<FlociBlobSeedFile> files = FlociBlobSeedFiles.Enumerate(source.Path);

        Assert.Equal(["nested/child.txt", "root.txt"], files.Select(file => file.BlobName).ToArray());
    }

    [Fact]
    public void EnumerateAllowsAnEmptyDirectory()
    {
        using TemporaryDirectory source = TemporaryDirectory.Create();

        IReadOnlyList<FlociBlobSeedFile> files = FlociBlobSeedFiles.Enumerate(source.Path);

        Assert.Empty(files);
    }

    [Fact]
    public void EnumerateThrowsWhenTheDirectoryIsMissing()
    {
        string missing = Path.Combine(Path.GetTempPath(), "missing-blob-seed-" + Guid.NewGuid().ToString("N"));

        Assert.Throws<DirectoryNotFoundException>(() => FlociBlobSeedFiles.Enumerate(missing));
    }
}
