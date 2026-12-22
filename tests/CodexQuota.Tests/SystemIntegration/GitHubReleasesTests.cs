using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class GitHubReleasesTests
{
    private static readonly byte[] Package = [0x4d, 0x5a, 1, 2, 3];
    private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Package));

    private static object Release(string tag, string name = "CodexQuota.exe", bool draft = false,
        string? digest = null, bool uploaded = true) => new
    {
        tag_name = tag, draft, prerelease = tag.Contains("preview"),
        assets = new[] { new
        {
            name, id = 100L, size = Package.Length, state = uploaded ? "uploaded" : "open",
            digest = digest ?? "sha256:" + Hash, browser_download_url = "https://invalid.example/test"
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
        using var client = new HttpClient(new Handler(_ => new(HttpStatusCode.OK)
            { Content = new ByteArrayContent(new byte[size]) }));
        var dir = Directory.CreateTempSubdirectory("Quota download ");
        try
        {
            var asset = new ReleaseAsset("2.1.0", 100, Package.Length, Hash);
            await Assert.ThrowsAsync<InvalidDataException>(() => new GitHubReleases(client)
                .DownloadAsync(asset, Path.Combine(dir.FullName, "bad.exe"), default));
        }
        finally { dir.Delete(true); }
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
