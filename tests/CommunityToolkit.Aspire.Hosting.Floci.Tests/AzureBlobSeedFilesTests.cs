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

        public void Write(string relativePath, string content)
        {
            string fullPath = System.IO.Path.Combine(Path, relativePath);
            string? directory = System.IO.Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(fullPath, content);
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
