using System.Net;
using System.Text;

namespace ContainerImages.Tests;

public sealed class RegistryClientTests
{
    private static readonly ImageDefault Image = new("", "ExampleContainerImageTags", "ghcr.io", "example/service", "1.0.0");

    [Fact]
    public async Task FollowsBearerAuthenticationAndTagPagination()
    {
        var step = 0;
        using var http = new HttpClient(new Handler(request =>
        {
            step++;
            if (step == 1)
            {
                var response = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                response.Headers.WwwAuthenticate.ParseAdd("""Bearer realm="https://ghcr.io/token",service="ghcr.io",scope="repository:example/service:pull" """);
                return response;
            }

            if (step == 2)
            {
                Assert.Equal("/token", request.RequestUri!.AbsolutePath);
                Assert.Contains("scope=", request.RequestUri.Query, StringComparison.Ordinal);
                return Json("""{"token":"anonymous-pull-token"}""");
            }

            Assert.Equal("anonymous-pull-token", request.Headers.Authorization?.Parameter);
            if (step == 3)
            {
                var response = Json("""{"tags":["1.9.0"]}""");
                response.Headers.TryAddWithoutValidation("Link", """</v2/example/service/tags/list?n=1000&last=1.9.0>; rel="next" """);
                return response;
            }

            return Json("""{"tags":["1.10.0"]}""");
        }));
        var tags = await new RegistryClient(http).TagsAsync(Image, CancellationToken.None);
        Assert.Equal(["1.10.0", "1.9.0"], tags);
        Assert.Equal(4, step);
    }

    [Fact]
    public async Task RejectsCrossHostPagination()
    {
        using var http = new HttpClient(new Handler(_ =>
        {
            var response = Json("""{"tags":[]}""");
            response.Headers.TryAddWithoutValidation("Link", """<https://unexpected.example/v2/example/service/tags/list>; rel="next" """);
            return response;
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => new RegistryClient(http).TagsAsync(Image, CancellationToken.None));
    }

    [Fact]
    public async Task ReadsRunnableIndexPlatformsWithoutPullingLayers()
    {
        using var http = new HttpClient(new Handler(_ => Json("""
            {"manifests":[
              {"platform":{"os":"linux","architecture":"amd64"}},
              {"platform":{"os":"linux","architecture":"arm64","variant":"v8"}},
              {"platform":{"os":"unknown","architecture":"unknown"}}]}
            """)));
        var platforms = await new RegistryClient(http).PlatformsAsync(Image, "1.1.0", CancellationToken.None);
        Assert.NotNull(platforms);
        Assert.True(platforms.SetEquals(["linux/amd64", "linux/arm64/v8"]));
    }

    [Fact]
    public async Task DistinguishesAbsentTagsFromRegistryFailures()
    {
        using var http = new HttpClient(new Handler(_ => new(HttpStatusCode.NotFound)));
        Assert.Null(await new RegistryClient(http).PlatformsAsync(Image, "1.1.0", CancellationToken.None));
        using var forbidden = new HttpClient(new Handler(_ => new(HttpStatusCode.Forbidden)));
        await Assert.ThrowsAsync<HttpRequestException>(() => new RegistryClient(forbidden).PlatformsAsync(Image, "1.1.0", CancellationToken.None));
    }

    [Fact]
    public async Task UsesDockerHubPlatformMetadataWithoutManifestPulls()
    {
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal("https://hub.docker.com/v2/namespaces/library/repositories/adminer/tags/1.1.0", request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            return Json("""{"images":[{"os":"linux","architecture":"amd64","variant":null},{"os":"linux","architecture":"arm64","variant":"v8"}]}""");
        }));
        var platforms = await new RegistryClient(http).PlatformsAsync(
            Image with { Registry = "docker.io", Image = "library/adminer" }, "1.1.0", CancellationToken.None);
        Assert.NotNull(platforms);
        Assert.True(platforms.SetEquals(["linux/amd64", "linux/arm64/v8"]));
    }

    [Fact]
    public async Task RecognizesRegistryAliasesBackedByDockerHub()
    {
        var image = Image with { Registry = "docker.redpanda.com", Image = "redpandadata/console" };
        var step = 0;
        using var http = new HttpClient(new Handler(request =>
        {
            step++;
            if (step == 1)
            {
                var response = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                response.Headers.WwwAuthenticate.ParseAdd("""Bearer realm="https://auth.docker.io/token",service="registry.docker.io" """);
                return response;
            }

            if (step == 2)
            {
                return Json("""{"token":"anonymous"}""");
            }

            if (step == 3)
            {
                return Json("""{"tags":["1.1.0"]}""");
            }

            Assert.Equal("hub.docker.com", request.RequestUri!.Host);
            Assert.Null(request.Headers.Authorization);
            return Json("""{"images":[{"os":"linux","architecture":"amd64"}]}""");
        }));
        var registry = new RegistryClient(http);
        await registry.TagsAsync(image, CancellationToken.None);
        Assert.NotNull(await registry.PlatformsAsync(image, "1.1.0", CancellationToken.None));
        Assert.Equal(4, step);
    }

    private static HttpResponseMessage Json(string content) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(content, Encoding.UTF8, "application/json")
    };

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
