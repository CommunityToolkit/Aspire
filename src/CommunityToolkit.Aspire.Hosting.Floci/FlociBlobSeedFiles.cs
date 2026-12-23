namespace CommunityToolkit.Aspire.Hosting.Floci;

internal static class FlociBlobSeedFiles
{
    internal static IReadOnlyList<FlociBlobSeedFile> Enumerate(string sourceDirectory)
    {
        string root = Path.GetFullPath(sourceDirectory);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"The blob seed source directory '{root}' was not found.");
        }

        EnumerationOptions options = new()
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint,
            ReturnSpecialDirectories = false
        };

        List<FlociBlobSeedFile> files = [];
        foreach (string path in Directory.EnumerateFiles(root, "*", options))
        {
            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            string relativePath = Path.GetRelativePath(root, path);
            string blobName = relativePath.Replace(Path.DirectorySeparatorChar, '/');
            if (blobName.Split('/').Any(segment => segment.StartsWith('.')))
            {
                continue;
            }

            files.Add(new FlociBlobSeedFile(Path.GetFullPath(path), blobName));
        }

        files.Sort(static (left, right) => string.CompareOrdinal(left.BlobName, right.BlobName));
        return files;
    }
}

internal readonly record struct FlociBlobSeedFile(string FullPath, string BlobName);
