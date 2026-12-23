namespace CommunityToolkit.Aspire.Hosting.Floci.Tests;

internal sealed class TemporaryDirectory : IDisposable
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

    public void WriteBytes(string relativePath, int length)
    {
        string fullPath = System.IO.Path.Combine(Path, relativePath);
        File.WriteAllBytes(fullPath, new byte[length]);
    }

    public void Delete()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }

    public void Dispose()
    {
        Delete();
    }
}
