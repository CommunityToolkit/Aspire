using ContainerImages;
using System.Text;

if (args.Length == 0 || args[0] is not ("validate" or "check" or "update"))
{
    Console.Error.WriteLine("Usage: ContainerImages <validate|check|update> --root <repository> [--report <markdown-path>] [--release-lines <markdown-path>]");
    return 1;
}

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
try
{
    string? root = null;
    string? report = null;
    string? releaseLines = null;
    for (var i = 1; i < args.Length; i += 2)
    {
        if (i + 1 == args.Length)
        {
            throw new ArgumentException($"Missing value for {args[i]}.");
        }

        switch (args[i])
        {
            case "--root": root = Path.GetFullPath(args[i + 1]); break;
            case "--report": report = Path.GetFullPath(args[i + 1]); break;
            case "--release-lines": releaseLines = Path.GetFullPath(args[i + 1]); break;
            default: throw new ArgumentException($"Unknown argument: {args[i]}");
        }
    }

    if (root is null)
    {
        throw new ArgumentException("--root is required.");
    }

    var images = ImageCatalog.Read(root);
    TagPolicy.Validate(images);
    Console.WriteLine($"Validated {images.Count} image defaults; digest-only StableDiffusionCpp is explicitly excluded.");
    if (args[0] == "validate")
    {
        return 0;
    }

    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    var plan = await new ImageUpdater(new RegistryClient(http)).PlanAsync(images, cancellation.Token);
    var text = new StringBuilder("# Container image update report\n\n")
        .AppendLine("Policy: preserve tag precision, prefix and suffix; stay within the current major and current minor for 0.x.")
        .AppendLine("Verify tag/derived-tag existence and retain baseline platforms. Floating alias contents are not tracked.")
        .AppendLine("\nImage existence is not runtime compatibility; integration CI still requires maintainer approval for GITHUB_TOKEN PRs.\n");
    foreach (var line in plan.Status)
    {
        Console.WriteLine(line);
        text.AppendLine($"- {line}");
    }

    text.AppendLine("\n## Newer release lines available\n")
        .AppendLine("Outside the automatic boundary (next major, or next minor for 0.x); not applied. Update manually after reviewing release notes.\n");
    foreach (var line in plan.ReleaseLines)
    {
        Console.WriteLine($"Newer release line: {line.Image.Reference} -> {line.Tag}");
    }

    text.Append(plan.ReleaseLines.Count == 0 ? "None found.\n" : ReleaseLineReport.Table(plan.ReleaseLines));

    // Complete all discovery, network requests and rewrite preparation before touching source.
    var edits = plan.Updates.Select(u => (u.Image.Path, Content: ImageCatalog.ReplaceTag(u.Image, u.Tag))).ToArray();
    if (args[0] == "update")
    {
        foreach (var edit in edits)
        {
            await File.WriteAllTextAsync(edit.Path, edit.Content, cancellation.Token);
        }
    }

    if (report is not null)
    {
        await File.WriteAllTextAsync(report, text.ToString(), cancellation.Token);
    }

    if (releaseLines is not null)
    {
        // Always written: an empty file tells the workflow to close the tracking issue.
        await File.WriteAllTextAsync(releaseLines, ReleaseLineReport.IssueBody(plan.ReleaseLines), cancellation.Token);
    }

    Console.WriteLine($"{plan.Updates.Count} updates {(args[0] == "update" ? "applied" : "available (dry run)")}.");
    return 0;
}
catch (Exception exception) when (exception is ArgumentException or IOException or InvalidDataException or HttpRequestException
    or System.Text.Json.JsonException or InvalidOperationException or OperationCanceledException or KeyNotFoundException)
{
    Console.Error.WriteLine($"Container image update failed: {exception.Message}");
    return 1;
}
