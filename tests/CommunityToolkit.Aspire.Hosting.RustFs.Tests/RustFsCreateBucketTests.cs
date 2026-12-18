using System.Net;
using Microsoft.Extensions.Logging.Abstractions;

namespace CommunityToolkit.Aspire.Hosting.RustFs.Tests;

public class RustFsCreateBucketTests
{
    private static readonly Uri s_endpoint = new("http://localhost:9000");

    [Fact]
    public async Task CreateBucketRetriesWhileServiceIsNotReady()
    {
        var handler = new SequenceHandler(
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.OK);
        using var httpClient = new HttpClient(handler);

        await CreateBucketAsync(httpClient);

        Assert.Equal(3, handler.Requests.Count);
        Assert.All(handler.Requests, r => Assert.Equal(HttpMethod.Put, r.Method));
        Assert.All(handler.Requests, r => Assert.True(r.Headers.Contains("Authorization")));
    }

    [Fact]
    public async Task CreateBucketStopsRetryingAfterMaxAttempts()
    {
        var handler = new SequenceHandler(Enumerable.Repeat(HttpStatusCode.ServiceUnavailable, 20).ToArray());
        using var httpClient = new HttpClient(handler);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateBucketAsync(httpClient));

        Assert.Contains("503", ex.Message);
        Assert.Equal(RustFsBucketCreator.MaxCreateBucketAttempts, handler.Requests.Count);
    }

    [Fact]
    public async Task CreateBucketDoesNotRetryOtherErrors()
    {
        var handler = new SequenceHandler(HttpStatusCode.Forbidden, HttpStatusCode.OK);
        using var httpClient = new HttpClient(handler);

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateBucketAsync(httpClient));

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task CreateBucketTreatsConflictAsSuccess()
    {
        var handler = new SequenceHandler(HttpStatusCode.Conflict);
        using var httpClient = new HttpClient(handler);

        await CreateBucketAsync(httpClient);

        Assert.Single(handler.Requests);
    }

    private static Task CreateBucketAsync(HttpClient httpClient) =>
        RustFsBucketCreator.CreateBucketAsync(
            httpClient,
            s_endpoint,
            "files",
            accessKey: "access",
            secretKey: "secret",
            signingRegion: "us-east-1",
            NullLogger.Instance,
            CancellationToken.None,
            initialRetryDelay: TimeSpan.FromMilliseconds(1));

    private sealed class SequenceHandler(params HttpStatusCode[] statusCodes) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var statusCode = statusCodes[Math.Min(Requests.Count, statusCodes.Length - 1)];
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(statusCode) { Content = new StringContent(string.Empty) });
        }
    }
}
