namespace ContainerImages;

internal sealed record ImageUpdate(ImageDefault Image, string Tag);
internal sealed record ReleaseLine(ImageDefault Image, string Tag, IReadOnlyList<string> CoordinatedWith);
internal sealed record UpdatePlan(IReadOnlyList<ImageUpdate> Updates, IReadOnlyList<string> Status, IReadOnlyList<ReleaseLine> ReleaseLines);

internal sealed class ImageUpdater(IRegistryClient registry)
{
    // Bounds registry/platform lookups for advisory release lines that keep failing verification.
    private const int MaxReleaseLineCandidates = 10;

    internal async Task<UpdatePlan> PlanAsync(IReadOnlyList<ImageDefault> images, CancellationToken cancellationToken)
    {
        var available = new Dictionary<string, IReadOnlyList<string>>();
        var newerLines = new Dictionary<string, IReadOnlyList<string>>();
        var status = new List<string>
        {
            "Excluded: Perl publishing base images (not container resources).",
            "Excluded: StableDiffusionCpp digest pins (tracking references not agreed).",
            "Excluded: SFTP's `debian` alias (no numeric release; mutable tag unchanged).",
            "Excluded: Kind node version (default delegated to Kind, not pinned by the toolkit)."
        };
        foreach (var image in images)
        {
            if (image.Type == "SftpContainerImageTags")
            {
                continue;
            }

            Console.WriteLine($"Querying {image.Reference}");
            var current = ReleaseTag.Parse(image.Tag)!;
            var published = (await registry.TagsAsync(image, cancellationToken))
                .Select(ReleaseTag.Parse).OfType<ReleaseTag>()
                .OrderByDescending(t => t).ThenBy(t => t.Text, StringComparer.Ordinal).ToArray();
            available[image.Type] = published.Where(current.Accepts).Select(t => t.Text).ToArray();
            newerLines[image.Type] = published.Where(current.IsNewerReleaseLine).Select(t => t.Text).ToArray();
        }

        var updates = new List<ImageUpdate>();
        foreach (var group in images.Where(i => available.ContainsKey(i.Type)).GroupBy(TagPolicy.Group))
        {
            if (group.Key is "K3sContainerImageTags" or "KubectlContainerImageTags")
            {
                continue;
            }

            var members = group.ToArray();
            var candidates = available[members[0].Type].Where(t => members.All(m => available[m.Type].Contains(t, StringComparer.Ordinal)));
            var selected = await SelectAsync(members, candidates, status, cancellationToken);
            foreach (var image in members)
            {
                Record(image, selected, updates, status);
            }
        }

        // Keep kubectl on the selected server minor, not an independently chosen latest minor.
        var server = images.Single(i => i.Type == "K3sContainerImageTags");
        var kubectl = images.Single(i => i.Type == "KubectlContainerImageTags");
        string? selectedServer = null;
        string? selectedKubectl = null;
        foreach (var serverTag in available[server.Type])
        {
            var serverCandidate = await SelectAsync([server], [serverTag], status, cancellationToken);
            if (serverCandidate is null)
            {
                continue;
            }

            selectedKubectl = await SelectAsync([kubectl], available[kubectl.Type].Where(t => TagPolicy.SameMinor(t, serverTag)), status, cancellationToken);
            if (selectedKubectl is not null)
            {
                selectedServer = serverTag;
                break;
            }
        }

        Record(server, selectedServer, updates, status);
        Record(kubectl, selectedKubectl, updates, status);
        return new(updates, status, await FindReleaseLinesAsync(images, newerLines, status, cancellationToken));
    }

    // Advisory only: never rewrites source. Coordinated images must share one verified tag.
    private async Task<IReadOnlyList<ReleaseLine>> FindReleaseLinesAsync(
        IReadOnlyList<ImageDefault> images, Dictionary<string, IReadOnlyList<string>> newerLines, List<string> status, CancellationToken cancellationToken)
    {
        var lines = new List<ReleaseLine>();
        foreach (var group in images.Where(i => newerLines.ContainsKey(i.Type)).GroupBy(TagPolicy.Group))
        {
            var members = group.ToArray();
            var candidates = newerLines[members[0].Type]
                .Where(t => members.All(m => newerLines[m.Type].Contains(t, StringComparer.Ordinal)))
                .Take(MaxReleaseLineCandidates).ToArray();
            if (candidates.Length == 0)
            {
                continue;
            }

            // Rejections outside the boundary are not actionable, so keep them out of the report.
            var selected = await SelectAsync(members, candidates, [], cancellationToken);
            if (selected is null)
            {
                status.Add($"Newer release line unverified: {string.Join(", ", members.Select(m => m.Reference))} (newest `{candidates[0]}` failed tag/variant/platform checks).");
                continue;
            }

            foreach (var image in members)
            {
                lines.Add(new(image, selected, members.Where(m => m != image).Select(m => $"{m.Registry}/{m.Image}").ToArray()));
            }
        }

        return lines;
    }

    private async Task<string?> SelectAsync(ImageDefault[] members, IEnumerable<string> candidates, List<string> status, CancellationToken cancellationToken)
    {
        foreach (var candidate in candidates)
        {
            if (members.All(m => m.Tag == candidate))
            {
                return candidate; // No rewrite: tag listing already proves the current spelling exists.
            }

            var valid = true;
            foreach (var image in members)
            {
                var baselineVariants = TagPolicy.Variants(image, image.Tag);
                var variants = TagPolicy.Variants(image, candidate);
                for (var i = 0; i < variants.Count; i++)
                {
                    var baseline = await registry.PlatformsAsync(image, baselineVariants[i], cancellationToken)
                        ?? throw new InvalidDataException($"{image.Reference}: current image variant '{baselineVariants[i]}' no longer exists.");
                    var next = await registry.PlatformsAsync(image, variants[i], cancellationToken);
                    if (next is null || !baseline.IsSubsetOf(next))
                    {
                        status.Add($"Rejected: {image.Registry}/{image.Image}:{variants[i]} (missing tag or baseline platforms).");
                        valid = false;
                        break;
                    }
                }

                if (!valid)
                {
                    break;
                }
            }

            if (valid)
            {
                return candidate;
            }
        }

        return null;
    }

    private static void Record(ImageDefault image, string? selected, List<ImageUpdate> updates, List<string> status)
    {
        if (selected is null)
        {
            throw new InvalidDataException($"{image.Reference}: no compatible published tag found.");
        }

        if (selected != image.Tag)
        {
            updates.Add(new(image, selected));
            status.Add($"Update: {image.Reference} -> `{selected}`.");
        }
        else
        {
            status.Add($"Current: {image.Reference} (within configured release boundary).");
        }
    }
}
