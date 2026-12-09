using System.Text;

namespace ContainerImages;

internal static class ReleaseLineReport
{
    internal const string IssueMarker = "<!-- container-image-release-lines -->";

    internal static string Table(IReadOnlyList<ReleaseLine> lines)
    {
        var text = new StringBuilder()
            .AppendLine("| Image | Current | Newest verified release line | Update together with |")
            .AppendLine("|---|---|---|---|");
        foreach (var line in lines.OrderBy(l => l.Image.Path, StringComparer.Ordinal).ThenBy(l => l.Image.Type, StringComparer.Ordinal))
        {
            var coordinated = line.CoordinatedWith.Count == 0 ? "" : string.Join("<br>", line.CoordinatedWith.Select(c => $"`{c}`"));
            text.AppendLine($"| `{line.Image.Registry}/{line.Image.Image}` (`{line.Image.Type}`) | `{line.Image.Tag}` | `{line.Tag}` | {coordinated} |");
        }

        return text.ToString();
    }

    // Deterministic content so an unchanged weekly result does not rewrite the issue.
    internal static string IssueBody(IReadOnlyList<ReleaseLine> lines) => lines.Count == 0 ? "" : new StringBuilder()
        .AppendLine(IssueMarker)
        .AppendLine("The weekly container image updater found newer upstream release lines that are outside its automatic boundary")
        .AppendLine("(the next major version, or the next minor version for `0.x` images). These are not updated automatically.")
        .AppendLine()
        .Append(Table(lines))
        .AppendLine()
        .AppendLine("Each tag exists with the same prefix/suffix, derived variants and baseline platforms; runtime compatibility is not verified.")
        .AppendLine("Review upstream release notes, then update the matching `*ContainerImageTags.cs` holder in a normal PR.")
        .AppendLine()
        .AppendLine("This issue is maintained by `.github/workflows/container-images-update.yml`: its body is replaced weekly and it is closed when no newer release lines remain.")
        .ToString();
}
