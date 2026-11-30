using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ContainerImages;

internal interface IRegistryClient
{
    Task<IReadOnlyList<string>> TagsAsync(ImageDefault image, CancellationToken cancellationToken);
    Task<IReadOnlySet<string>?> PlatformsAsync(ImageDefault image, string tag, CancellationToken cancellationToken);
}

internal sealed partial class RegistryClient(HttpClient http) : IRegistryClient
{
    private const string ManifestTypes = "application/vnd.oci.image.index.v1+json, application/vnd.docker.distribution.manifest.list.v2+json, application/vnd.oci.image.manifest.v1+json, application/vnd.docker.distribution.manifest.v2+json";
    private readonly Dictionary<string, string> tokens = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlySet<string>?> manifests = new(StringComparer.Ordinal);
    private readonly HashSet<string> dockerHubBacked = new(StringComparer.Ordinal);

    private static string Repository(ImageDefault image) =>
        image.Registry == "docker.io" && !image.Image.Contains('/') ? $"library/{image.Image}" : image.Image;

    internal static Uri BaseUri(ImageDefault image) => new($"https://{(image.Registry == "docker.io" ? "registry-1.docker.io" : image.Registry)}/v2/{Repository(image)}/");

    public async Task<IReadOnlyList<string>> TagsAsync(ImageDefault image, CancellationToken cancellationToken)
    {
        var uri = new Uri(BaseUri(image), "tags/list?n=1000");
        var seen = new HashSet<Uri>();
        var tags = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            if (!seen.Add(uri))
            {
                throw new InvalidDataException($"{image.Reference}: repeated registry pagination link.");
            }

            using var response = await SendAsync(image, uri, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            if (json.RootElement.GetProperty("tags") is { ValueKind: JsonValueKind.Array } array)
            {
                foreach (var tag in array.EnumerateArray())
                {
                    tags.Add(tag.GetString() ?? throw new InvalidDataException("Null registry tag."));
                }
            }

            var link = response.Headers.TryGetValues("Link", out var links) ? string.Join(",", links) : "";
            var next = NextLinkRegex().Match(link);
            if (!next.Success)
            {
                return [.. tags.Order(StringComparer.Ordinal)];
            }

            var following = new Uri(uri, next.Groups["url"].Value);
            if (following.Scheme != "https" || following.Authority != uri.Authority || following.AbsolutePath != uri.AbsolutePath)
            {
                throw new InvalidDataException($"{image.Reference}: unexpected cross-repository pagination URL.");
            }

            uri = following;
        }
    }

    public async Task<IReadOnlySet<string>?> PlatformsAsync(ImageDefault image, string tag, CancellationToken cancellationToken)
    {
        var key = $"{image.Registry}/{image.Image}:{tag}";
        if (manifests.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var dockerHub = image.Registry == "docker.io" || dockerHubBacked.Contains($"{image.Registry}/{image.Image}");
        var repository = Repository(image);
        var uri = dockerHub
            ? new Uri($"https://hub.docker.com/v2/namespaces/{repository.Split('/')[0]}/repositories/{string.Join("/", repository.Split('/').Skip(1))}/tags/{Uri.EscapeDataString(tag)}")
            : new Uri(BaseUri(image), $"manifests/{Uri.EscapeDataString(tag)}");
        // Hub's upstream tag metadata includes platforms without consuming manifest-pull quota.
        using var response = await SendAsync(image, uri, cancellationToken, authenticate: !dockerHub);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            manifests[key] = null;
            return null;
        }

        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var platforms = new HashSet<string>(StringComparer.Ordinal);
        if (dockerHub)
        {
            foreach (var platform in json.RootElement.GetProperty("images").EnumerateArray())
            {
                AddPlatform(platforms, platform);
            }
        }
        else if (json.RootElement.TryGetProperty("manifests", out var index))
        {
            foreach (var manifest in index.EnumerateArray())
            {
                if (manifest.TryGetProperty("platform", out var platform))
                {
                    AddPlatform(platforms, platform);
                }
            }
        }
        else
        {
            var digest = json.RootElement.GetProperty("config").GetProperty("digest").GetString();
            if (digest is null || !DigestRegex().IsMatch(digest))
            {
                throw new InvalidDataException($"{key}: unsupported configuration digest.");
            }

            using var config = await SendAsync(image, new Uri(BaseUri(image), $"blobs/{digest}"), cancellationToken);
            config.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await config.Content.ReadAsStringAsync(cancellationToken));
            AddPlatform(platforms, document.RootElement);
        }

        if (platforms.Count == 0)
        {
            throw new InvalidDataException($"{key}: no runnable image platforms found.");
        }

        manifests[key] = platforms;
        return platforms;
    }

    private static void AddPlatform(HashSet<string> platforms, JsonElement platform)
    {
        var os = platform.GetProperty("os").GetString();
        var architecture = platform.GetProperty("architecture").GetString();
        if (os is null or "unknown" || architecture is null or "unknown")
        {
            return; // OCI indexes may include non-runnable attestation manifests.
        }

        var variant = platform.TryGetProperty("variant", out var v) && !string.IsNullOrEmpty(v.GetString()) ? $"/{v.GetString()}" : "";
        platforms.Add($"{os}/{architecture}{variant}");
    }

    private async Task<HttpResponseMessage> SendAsync(ImageDefault image, Uri uri, CancellationToken cancellationToken, bool authenticate = true)
    {
        var key = $"{image.Registry}/{image.Image}";
        for (var attempt = 0; attempt < 4; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.ParseAdd(authenticate ? ManifestTypes : "application/json");
            request.Headers.UserAgent.ParseAdd("CommunityToolkit-Aspire-ContainerImages/1.0");
            if (authenticate && tokens.TryGetValue(key, out var token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            var response = await http.SendAsync(request, cancellationToken);
            if (authenticate && response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                var challenge = response.Headers.WwwAuthenticate.SingleOrDefault(h => h.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase));
                var parameters = ParametersRegex().Matches(challenge?.Parameter ?? "")
                    .ToDictionary(m => m.Groups["key"].Value, m => m.Groups["value"].Value, StringComparer.OrdinalIgnoreCase);
                response.Dispose();
                if (!parameters.TryGetValue("realm", out var realm) || !Uri.TryCreate(realm, UriKind.Absolute, out var auth)
                    || auth.Scheme != "https" || auth.UserInfo.Length != 0)
                {
                    throw new InvalidDataException($"{key}: expected an HTTPS Bearer authentication challenge.");
                }

                var query = $"scope={Uri.EscapeDataString($"repository:{Repository(image)}:pull")}";
                if (parameters.TryGetValue("service", out var service))
                {
                    query += $"&service={Uri.EscapeDataString(service)}";
                }

                // Registry aliases such as docker.redpanda.com authenticate against Docker Hub.
                if (auth.Host == "auth.docker.io" && service == "registry.docker.io")
                {
                    dockerHubBacked.Add(key);
                }

                var authUri = new UriBuilder(auth) { Query = string.IsNullOrEmpty(auth.Query) ? query : $"{auth.Query[1..]}&{query}" }.Uri;
                using var authResponse = await http.GetAsync(authUri, cancellationToken);
                authResponse.EnsureSuccessStatusCode();
                using var document = JsonDocument.Parse(await authResponse.Content.ReadAsStringAsync(cancellationToken));
                tokens[key] = (document.RootElement.TryGetProperty("token", out var value) ? value : document.RootElement.GetProperty("access_token"))
                    .GetString() ?? throw new InvalidDataException($"{key}: missing registry token.");
                continue;
            }

            if ((response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500) && attempt < 3)
            {
                var seconds = response.Headers.RetryAfter?.Delta?.TotalSeconds ?? Math.Pow(2, attempt);
                response.Dispose();
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 15)), cancellationToken);
                continue;
            }

            if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotFound)
            {
                var code = response.StatusCode;
                response.Dispose();
                throw new HttpRequestException($"{key}: {uri.AbsolutePath} returned {(int)code} ({code}).", null, code);
            }

            return response;
        }

        throw new HttpRequestException($"{key}: registry retry limit exceeded.");
    }

    [GeneratedRegex("<(?<url>[^>]+)>;\\s*rel=\"?next\"?", RegexOptions.CultureInvariant)]
    private static partial Regex NextLinkRegex();
    [GeneratedRegex("^sha256:[a-f0-9]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex DigestRegex();
    [GeneratedRegex("(?<key>\\w+)=\"(?<value>[^\"]*)\"")]
    private static partial Regex ParametersRegex();
}
