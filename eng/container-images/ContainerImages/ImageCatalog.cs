using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.RegularExpressions;

namespace ContainerImages;

internal sealed record ImageDefault(string Path, string Type, string Registry, string Image, string Tag)
{
    internal string Reference => $"{Registry}/{Image}:{Tag}";
}

internal static partial class ImageCatalog
{
    internal const string DigestHolder = "StableDiffusionCppContainerImageTags";
    private static readonly string[] Fields = ["Registry", "Image", "Tag"];

    internal static IReadOnlyList<ImageDefault> Read(string repository)
    {
        var images = new List<ImageDefault>();
        foreach (var directory in Directory.GetDirectories(Path.Combine(repository, "src"), "CommunityToolkit.Aspire.Hosting.*").Order())
        {
            foreach (var path in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories).Order())
            {
                var relative = Path.GetRelativePath(directory, path);
                if (relative.Split(Path.DirectorySeparatorChar).Any(p => p is "obj" or "bin" or "api"))
                {
                    continue;
                }

                images.AddRange(ReadFile(path, File.ReadAllText(path)));
            }
        }

        if (images.Count == 0)
        {
            throw new InvalidDataException("No container image defaults found. Check --root.");
        }

        var duplicates = images.GroupBy(i => i.Type).Where(g => g.Count() != 1).Select(g => g.Key).ToArray();
        if (duplicates.Length != 0)
        {
            throw new InvalidDataException($"Ambiguous image holder names: {string.Join(", ", duplicates)}.");
        }

        return images;
    }

    internal static IReadOnlyList<ImageDefault> ReadFile(string path, string content)
    {
        var tree = CSharpSyntaxTree.ParseText(content);
        var root = tree.GetRoot();
        if (tree.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            throw new InvalidDataException($"{path}: C# syntax errors prevent image discovery.");
        }

        var images = new List<ImageDefault>();
        foreach (var type in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
        {
            var name = type.Identifier.ValueText;
            var fields = type.Members.OfType<FieldDeclarationSyntax>().ToArray();
            var names = fields.SelectMany(f => f.Declaration.Variables).Select(v => v.Identifier.ValueText).ToArray();
            var isHolder = name.EndsWith("ContainerImageTags", StringComparison.Ordinal)
                || names.Contains("Registry") && names.Contains("Image")
                || fields.Any(f => f.Modifiers.Any(SyntaxKind.ConstKeyword)
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText.EndsWith("Tag", StringComparison.Ordinal)
                        && v.Initializer?.Value is LiteralExpressionSyntax));
            if (!isHolder)
            {
                continue;
            }

            if (name == DigestHolder && Path.GetFileName(path) == $"{DigestHolder}.cs"
                && new[] { "Registry", "Image", "CudaSha256", "CudaSparkSha256", "VulkanSha256", "SyclSha256", "MusaSha256" }.SequenceEqual(names))
            {
                continue;
            }

            if (type is not ClassDeclarationSyntax || !type.Modifiers.Any(SyntaxKind.InternalKeyword)
                || !type.Modifiers.Any(SyntaxKind.StaticKeyword) || !name.EndsWith("ContainerImageTags", StringComparison.Ordinal)
                || Path.GetFileName(path) != $"{name}.cs" || type.Members.Count != 3 || !Fields.SequenceEqual(names))
            {
                throw new InvalidDataException($"{path}: {name} must be an internal static *ContainerImageTags class in a matching file, containing only Registry, Image, Tag (in that order).");
            }

            var values = new List<string>();
            foreach (var field in fields)
            {
                if (!field.Modifiers.Any(SyntaxKind.PublicKeyword) || !field.Modifiers.Any(SyntaxKind.ConstKeyword)
                    || field.Declaration.Type is not PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.StringKeyword }
                    || field.Declaration.Variables.Single().Initializer?.Value is not LiteralExpressionSyntax literal
                    || !literal.IsKind(SyntaxKind.StringLiteralExpression) || string.IsNullOrWhiteSpace(literal.Token.ValueText))
                {
                    throw new InvalidDataException($"{path}: image fields must be public const string with nonempty literal values.");
                }

                values.Add(literal.Token.ValueText);
            }

            var registry = values[0];
            var image = values[1];
            if (!Uri.TryCreate($"https://{registry}/", UriKind.Absolute, out var uri)
                || uri.Host != registry || uri.Port != 443 || uri.UserInfo.Length != 0
                || !ImageRepositoryRegex().IsMatch(image))
            {
                throw new InvalidDataException($"{path}: use a registry hostname and a separate repository path.");
            }

            images.Add(new(path, name, registry, image, values[2]));
        }

        // Catch new inline defaults without executing resource builders.
        foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is MemberAccessExpressionSyntax member
                && member.Name.Identifier.ValueText is "WithImage" or "WithImageTag" or "WithImageRegistry"
                && call.ArgumentList.Arguments.Any(a => a.Expression is LiteralExpressionSyntax))
            {
                throw new InvalidDataException($"{path}: inline image defaults must be extracted into a *ContainerImageTags holder.");
            }
        }

        foreach (var creation in root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Where(c => c.Type.ToString().EndsWith("ContainerImageAnnotation", StringComparison.Ordinal)))
        {
            if (creation.Initializer?.Expressions.OfType<AssignmentExpressionSyntax>()
                .Any(a => a.Left.ToString() is "Registry" or "Image" or "Tag"
                    && a.Right is LiteralExpressionSyntax) == true)
            {
                throw new InvalidDataException($"{path}: inline ContainerImageAnnotation defaults must use image metadata.");
            }
        }

        return images;
    }

    internal static string ReplaceTag(ImageDefault image, string next)
    {
        var content = File.ReadAllText(image.Path);
        var root = CSharpSyntaxTree.ParseText(content).GetRoot();
        var field = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == image.Type)
            .Members.OfType<FieldDeclarationSyntax>().Single(f => f.Declaration.Variables.Single().Identifier.ValueText == "Tag");
        var literal = (LiteralExpressionSyntax)field.Declaration.Variables.Single().Initializer!.Value;
        if (literal.Token.ValueText != image.Tag)
        {
            throw new InvalidDataException($"{image.Path}: tag changed during update.");
        }

        var updated = field.ReplaceNode(literal, literal.WithToken(SyntaxFactory.Literal(next).WithTriviaFrom(literal.Token)));
        // Several public APIs inherit the value-only summary from the constant.
        updated = updated.WithLeadingTrivia(SyntaxFactory.ParseLeadingTrivia(
            updated.GetLeadingTrivia().ToFullString().Replace($"<summary>{image.Tag}</summary>", $"<summary>{next}</summary>", StringComparison.Ordinal)));
        return root.ReplaceNode(field, updated).ToFullString();
    }

    [GeneratedRegex(@"^[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*(?:/[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*)*$", RegexOptions.CultureInvariant)]
    private static partial Regex ImageRepositoryRegex();
}
