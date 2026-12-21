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

            string fullPath = Path.GetFullPath(path);
            if (!IsInsideRoot(root, fullPath))
            {
                continue;
            }

            string fileName = Path.GetFileName(fullPath);
            if (fileName.StartsWith('.'))
            {
                continue;
            }

            string relativePath = Path.GetRelativePath(root, fullPath);
            if (relativePath.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relativePath))
            {
                continue;
            }

            string blobName = relativePath.Replace(Path.DirectorySeparatorChar, '/');
            if (blobName.Split('/').Any(segment => segment.StartsWith('.')))
            {
                continue;
            }

            files.Add(new FlociBlobSeedFile(fullPath, blobName));
        }

        files.Sort(static (left, right) => string.CompareOrdinal(left.BlobName, right.BlobName));
        return files;
    }

    private static bool IsInsideRoot(string root, string fullPath)
    {
        string normalizedRoot = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(normalizedRoot, StringComparison.Ordinal) ||
            string.Equals(fullPath, root, StringComparison.Ordinal);
    }
}

internal readonly record struct FlociBlobSeedFile(string FullPath, string BlobName);
