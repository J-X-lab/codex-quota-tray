using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using CodexQuota.Refresh;
using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class GitHubReleasesTests
{
    private static readonly byte[] Package = [0x4d, 0x5a, 1, 2, 3];
    private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Package));

    private static object Release(string tag, string name = "CodexQuota.exe", bool draft = false,
        string? digest = null, bool uploaded = true, string url = "https://invalid.example/test") => new
    {
        tag_name = tag, draft, prerelease = tag.Contains("preview"),
        assets = new[] { new
        {
            name, id = 100L, size = Package.Length, state = uploaded ? "uploaded" : "open",
            digest = digest ?? "sha256:" + Hash, browser_download_url = url
        } }
    };

    [Fact]
    public void SelectKeepsCurrentChannelAndArchitectureAndUsesNumericVersionOrder()
    {
        var data = JsonSerializer.SerializeToElement(new[]
        {
            Release("v2.0.0-preview.10"), Release("v2.0.0-preview.9"),
            Release("v2.1.0"), Release("v3.2.0", draft: true), Release("v2.3.0", uploaded: false),
            Release("v2.0.0-preview.8", "CodexQuota-net8-x64-v2.0.0-preview.8.exe"),
            Release("v3.1.0", "CodexQuota-net8-x64.exe"), Release("latest")
        });
        Assert.Equal("2.0.0-preview.10", GitHubReleases.Select(data, "2.0.0-preview.6", true, true)?.Version);
        Assert.Equal("2.0.0-preview.8", GitHubReleases.Select(data, "2.0.0-preview.6", false, true)?.Version);
        Assert.Equal("2.1.0", GitHubReleases.Select(data, "2.0.0", true, false)?.Version);
        Assert.Equal("3.1.0", GitHubReleases.Select(data, "2.0.0", false, false)?.Version);
        Assert.Null(GitHubReleases.Select(data, "2.0.0-preview.10", true, true));
        Assert.Null(GitHubReleases.Select(data, "3.2.0", false, false));
    }

    [Theory]
    [InlineData("sha256:xxx")]
    [InlineData("unavailable")]
    public void RejectsMissingOrMalformedDigest(string value)
    {
        var data = JsonSerializer.SerializeToElement(new[] { Release("v2.1.0", digest: value) });
        Assert.Throws<InvalidDataException>(() => GitHubReleases.Select(data, "2.0.0", true, false));
    }

    [Fact]
    public async Task AnonymousReleaseDownloadUsesOnlyTheConfiguredApiAndAssetId()
    {
        var count = 0;
        using var client = new HttpClient(new Handler(request =>
        {
            Assert.Null(request.Headers.Authorization);
            Assert.NotEmpty(request.Headers.UserAgent);
            var url = $"https://api.github.com/repos/{GitHubReleases.Repository}/releases";
            if (++count == 1)
            {
                Assert.Equal(url + "?per_page=100", request.RequestUri!.AbsoluteUri);
                return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new[] { Release("v2.1.0") })) };
            }
            Assert.Equal(url + "/assets/100", request.RequestUri!.AbsoluteUri);
            Assert.Equal("application/octet-stream", Assert.Single(request.Headers.Accept).MediaType);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Package) };
        }));
        var source = new GitHubReleases(client);
        var asset = await source.FindAsync("2.0.0", true, false, default);
        var dir = Directory.CreateTempSubdirectory("Quota release ");
        try
        {
            var path = Path.Combine(dir.FullName, "download.exe");
            await source.DownloadAsync(asset!, path, default);
            Assert.Equal(Package, File.ReadAllBytes(path));
            Assert.Equal(2, count);
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public async Task RejectsCorruptTruncatedAndOversizeDownloads(int size)
    {
        var count = 0;
        using var client = new HttpClient(new Handler(_ =>
        {
            count++;
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[size]) };
        }));
        var dir = Directory.CreateTempSubdirectory("Quota download ");
        try
        {
            var asset = new ReleaseAsset("2.1.0", 100, Package.Length, Hash);
            await Assert.ThrowsAsync<InvalidDataException>(() => new GitHubReleases(client)
                .DownloadAsync(asset, Path.Combine(dir.FullName, "bad.exe"), default));
            Assert.Equal(1, count);
            Assert.Empty(dir.GetFiles());
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task OfficialPublicAssetUsesOneApiRequestAndStillChecksItsDigest()
    {
        const string name = "CodexQuota-net8-x64.exe";
        const string tag = "v2.0.0-preview.12";
        var link = $"https://github.com/{GitHubReleases.Repository}/releases/download/{tag}/{name}";
        var count = 0;
        using var client = new HttpClient(new Handler(request =>
        {
            Assert.Null(request.Headers.Authorization);
            if (++count == 1)
            {
                Assert.Equal("api.github.com", request.RequestUri!.Host);
                return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(
                    new[] { Release(tag, name, url: link) })) };
            }
            Assert.Equal(link, request.RequestUri!.AbsoluteUri);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[Package.Length]) };
        }));
        var dir = Directory.CreateTempSubdirectory("Quota public ");
        try
        {
            var releases = new GitHubReleases(client, new RetryDelay());
            var asset = await releases.FindAsync("2.0.0-preview.11", false, true, default);
            await Assert.ThrowsAsync<InvalidDataException>(() => releases.DownloadAsync(asset!,
                Path.Combine(dir.FullName, "download.exe"), default));
            Assert.Equal(2, count);
            Assert.Empty(dir.GetFiles());
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData("other/repository/releases/download/v2.1.0/CodexQuota.exe")]
    [InlineData("J-X-lab/codex-quota-tray/releases/download/v2.2.0/CodexQuota.exe")]
    [InlineData("J-X-lab/codex-quota-tray/releases/download/v2.1.0/CodexQuota.exe?other=1")]
    public void MismatchedPublicLinksKeepUsingTheConfiguredAssetId(string path)
    {
        var data = JsonSerializer.SerializeToElement(new[] { Release("v2.1.0", url: "https://github.com/" + path) });
        var asset = GitHubReleases.Select(data, "2.0.0", true, false);
        Assert.NotNull(asset);
        Assert.Null(asset.DownloadPath);
        Assert.Equal(100, asset.Id);
    }

    [Fact]
    public async Task RateLimitProvidesTheLocalResetTimeWithoutMoreRequests()
    {
        var reset = DateTimeOffset.UtcNow.AddMinutes(20);
        using var client = new HttpClient(new Handler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Forbidden);
            response.Headers.Add("X-RateLimit-Remaining", "0");
            response.Headers.Add("X-RateLimit-Reset", reset.ToUnixTimeSeconds().ToString());
            return response;
        }));
        var delay = new RetryDelay();
        var error = await Assert.ThrowsAsync<IOException>(() => new GitHubReleases(client, delay)
            .FindAsync("2.0.0", true, false, default));
        Assert.Contains("HTTP 403", error.Message);
        Assert.Contains(reset.ToLocalTime().ToString("MM/dd HH:mm:ss"), error.Message);
        Assert.Empty(delay.Intervals);
    }

    [Fact]
    public async Task ServerRequestedWaitTakesPrecedenceOverShortRetries()
    {
        using var client = new HttpClient(new Handler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            response.Headers.RetryAfter = new(TimeSpan.FromSeconds(90));
            return response;
        }));
        var delay = new RetryDelay();
        var error = await Assert.ThrowsAsync<IOException>(() => new GitHubReleases(client, delay)
            .FindAsync("2.0.0", true, false, default));
        Assert.Contains("90 秒", error.Message);
        Assert.Empty(delay.Intervals);
    }

    [Fact]
    public async Task ReleaseCheckRetriesConnectionAndGatewayFailuresWithFreshRequests()
    {
        var requests = new HashSet<HttpRequestMessage>();
        using var client = new HttpClient(new Handler(request =>
        {
            Assert.True(requests.Add(request));
            Assert.Null(request.Headers.Authorization);
            return requests.Count switch
            {
                1 => throw new HttpRequestException(HttpRequestError.SecureConnectionError, "interrupted"),
                2 => new(HttpStatusCode.BadGateway),
                _ => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new[] { Release("v2.1.0") })) }
            };
        }));
        var delay = new RetryDelay();
        var asset = await new GitHubReleases(client, delay).FindAsync("2.0.0", true, false, default);
        Assert.Equal("2.1.0", asset?.Version);
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)], delay.Intervals);
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout, 3)]
    [InlineData(HttpStatusCode.ServiceUnavailable, 3)]
    [InlineData(HttpStatusCode.Forbidden, 1)]
    [InlineData(HttpStatusCode.NotFound, 1)]
    [InlineData(HttpStatusCode.TooManyRequests, 1)]
    [InlineData(HttpStatusCode.Unauthorized, 1)]
    public async Task RetryBudgetExcludesAccessAndRateLimitErrors(HttpStatusCode status, int expected)
    {
        var count = 0;
        using var client = new HttpClient(new Handler(_ => { count++; return new(status); }));
        var delay = new RetryDelay();
        var error = await Record.ExceptionAsync(() => new GitHubReleases(client, delay)
            .FindAsync("2.0.0", true, false, default));
        Assert.True(error is IOException or HttpRequestException);
        Assert.Equal(expected, count);
        Assert.Equal(expected - 1, delay.Intervals.Count);
    }

    [Fact]
    public async Task CancellationDuringBackoffPreventsAnotherRequest()
    {
        using var cancel = new CancellationTokenSource();
        var count = 0;
        using var client = new HttpClient(new Handler(_ =>
        {
            count++;
            throw new TaskCanceledException("timeout");
        }));
        var delay = new RetryDelay(cancel);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new GitHubReleases(client, delay)
            .FindAsync("2.0.0", true, false, cancel.Token));
        Assert.Equal(1, count);
        Assert.Single(delay.Intervals);
    }

    [Fact]
    public async Task InterruptedBodyRestartsAtZeroAndOnlyExposesTheVerifiedFile()
    {
        var dir = Directory.CreateTempSubdirectory("Quota interrupted ");
        try
        {
            var path = Path.Combine(dir.FullName, "update.exe");
            var calls = 0;
            using var client = new HttpClient(new Handler(request =>
            {
                Assert.False(File.Exists(path));
                Assert.EndsWith("/releases/assets/100", request.RequestUri!.AbsolutePath);
                return ++calls switch
                {
                    1 => new(HttpStatusCode.OK) { Content = new StreamContent(new InterruptedStream()) },
                    2 => throw new HttpRequestException("connection reset"),
                    _ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Package) }
                };
            }));
            var asset = new ReleaseAsset("2.1.0", 100, Package.Length, Hash);
            await new GitHubReleases(client, new RetryDelay()).DownloadAsync(asset, path, default);
            Assert.Equal(3, calls);
            Assert.Equal(path, Assert.Single(dir.GetFiles()).FullName);
            Assert.Equal(Package, File.ReadAllBytes(path));
        }
        finally { dir.Delete(true); }
    }

    private sealed class InterruptedStream() : MemoryStream([9, 8, 7])
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Position == 0 ? base.ReadAsync(buffer, cancellationToken) : throw new IOException("interrupted");
    }

    private sealed class RetryDelay(CancellationTokenSource? cancel = null) : IAsyncDelay
    {
        public List<TimeSpan> Intervals { get; } = [];
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
        {
            Intervals.Add(delay);
            cancel?.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task InaccessibleReleaseDoesNotFallBackToGitOrReadCredentials()
    {
        using var client = new HttpClient(new Handler(_ => new(HttpStatusCode.NotFound)));
        using var update = new GitHubUpdate(true, true, new GitHubReleases(client),
            _ => throw new Exception("Unexpected Git invocation"));
        var error = await Assert.ThrowsAsync<IOException>(() => update.CheckAsync("2.0.0-preview.6", default));
        Assert.Contains("公开访问", error.Message);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(respond(request));
    }
}
