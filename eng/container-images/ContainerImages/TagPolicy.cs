using System.Text.RegularExpressions;

namespace ContainerImages;

internal sealed partial record ReleaseTag(string Text, string Prefix, int[] Parts, string Suffix, int Build) : IComparable<ReleaseTag>
{
    internal static ReleaseTag? Parse(string tag)
    {
        var match = ReleaseTagRegex().Match(tag);
        if (!match.Success)
        {
            return null;
        }

        var parts = new List<int>();
        foreach (var part in match.Groups["version"].Value.Split('.'))
        {
            if (!int.TryParse(part, out var value))
            {
                return null;
            }

            parts.Add(value);
        }

        var suffix = match.Groups["suffix"].Value;
        var build = 0;
        if (K3sRegex().Match(suffix) is { Success: true } k3s)
        {
            if (!int.TryParse(k3s.Groups["build"].Value, out build))
            {
                return null;
            }

            suffix = "-k3s";
        }

        return new(tag, match.Groups["prefix"].Value, parts.ToArray(), suffix, build);
    }

    public int CompareTo(ReleaseTag? other)
    {
        if (other is null)
        {
            return 1;
        }

        for (var i = 0; i < Math.Min(Parts.Length, other.Parts.Length); i++)
        {
            var comparison = Parts[i].CompareTo(other.Parts[i]);
            if (comparison != 0)
            {
                return comparison;
            }
        }

        return Build.CompareTo(other.Build);
    }

    internal bool Accepts(ReleaseTag candidate) =>
        Prefix == candidate.Prefix && Suffix == candidate.Suffix && Parts.Length == candidate.Parts.Length
        && Parts[0] == candidate.Parts[0]
        && (Parts[0] != 0 || Parts.Length < 2 || Parts[1] == candidate.Parts[1])
        && (candidate.CompareTo(this) > 0 || candidate.Text == Text);

    // Same tag shape and newer, but beyond the automatic boundary (next major, or next minor for 0.x).
    internal bool IsNewerReleaseLine(ReleaseTag candidate) =>
        Prefix == candidate.Prefix && Suffix == candidate.Suffix && Parts.Length == candidate.Parts.Length
        && candidate.CompareTo(this) > 0 && !Accepts(candidate);

    [GeneratedRegex(@"^(?<prefix>v?)(?<version>\d+(?:\.\d+){0,2})(?<suffix>-[a-zA-Z][a-zA-Z0-9.-]*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseTagRegex();
    [GeneratedRegex(@"^-k3s(?<build>\d+)$")]
    private static partial Regex K3sRegex();
}

internal static class TagPolicy
{
    internal static string Group(ImageDefault image) => image.Type switch
    {
        "FlareIngestContainerImageTags" or "FlareApiContainerImageTags"
            or "FlareAlertWorkerContainerImageTags" or "FlareDashboardContainerImageTags" => "Flare",
        "VLLMContainerImageTags" or "VLLMRocmContainerImageTags" => "VLLM",
        _ => image.Type
    };

    internal static IReadOnlyList<string> Variants(ImageDefault image, string tag) => image.Type switch
    {
        "K6ContainerImageTags" => [tag, $"{tag}-with-browser"],
        "SurrealDbContainerImageTags" => [tag, $"{tag}-dev"],
        "OllamaContainerImageTags" => [tag, $"{tag}-rocm"],
        _ => [tag]
    };

    internal static void Validate(IReadOnlyList<ImageDefault> images)
    {
        foreach (var (group, count) in new[] { ("Flare", 4), ("VLLM", 2) })
        {
            var members = images.Where(i => Group(i) == group).ToArray();
            if (members.Length != count || members.Select(i => i.Tag).Distinct().Count() != 1)
            {
                throw new InvalidDataException($"{group}: expected {count} image defaults with equal tags.");
            }
        }

        var k3s = images.Single(i => i.Type == "K3sContainerImageTags");
        var kubectl = images.Single(i => i.Type == "KubectlContainerImageTags");
        if (!SameMinor(k3s.Tag, kubectl.Tag))
        {
            throw new InvalidDataException("K3s and kubectl defaults must use the same Kubernetes major/minor.");
        }

        foreach (var image in images)
        {
            if (ReleaseTag.Parse(image.Tag) is null && !(image.Type == "SftpContainerImageTags" && image.Tag == "debian"))
            {
                throw new InvalidDataException($"{image.Type}: unclassified tag '{image.Tag}'; add an explicit policy.");
            }
        }
    }

    internal static bool SameMinor(string left, string right)
    {
        var a = ReleaseTag.Parse(left) ?? throw new InvalidDataException($"Invalid version: {left}");
        var b = ReleaseTag.Parse(right) ?? throw new InvalidDataException($"Invalid version: {right}");
        return a.Parts.Length >= 2 && b.Parts.Length >= 2 && a.Parts.Take(2).SequenceEqual(b.Parts.Take(2));
    }
}
