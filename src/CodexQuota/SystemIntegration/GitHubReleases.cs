using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodexQuota.SystemIntegration;

internal sealed record ReleaseAsset(string Version, long Id, long Size, string Digest);

internal sealed class GitHubReleases(HttpClient? client = null)
{
    private static readonly HttpClient Public = new(new HttpClientHandler { UseCookies = false })
    {
        MaxResponseContentBufferSize = 8 * 1024 * 1024,
        Timeout = TimeSpan.FromSeconds(45)
    };
    internal static readonly string Repository = typeof(GitHubReleases).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "QuotaReleaseRepository").Value!;

    private static HttpRequestMessage Request(string path, string accept)
    {
        if (!Regex.IsMatch(Repository, @"\A[a-zA-Z0-9-]+/[a-zA-Z0-9_-][a-zA-Z0-9_.-]*\z"))
            throw new InvalidDataException("发布仓库名称无效。");
        var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases{path}");
        request.Headers.UserAgent.ParseAdd("CodexQuota");
        request.Headers.Accept.ParseAdd(accept);
        return request;
    }

    internal async Task<ReleaseAsset?> FindAsync(string version, bool portable, bool preview, CancellationToken token)
    {
        using var request = Request("?per_page=100", "application/vnd.github+json");
        using var response = await (client ?? Public).SendAsync(request, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new IOException("无法公开访问发布仓库。请联系发布者，或在有源码权限时选择从源码更新。");
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new IOException("GitHub 拒绝了请求或已达到访问频率限制，请稍后重试。");
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
        return Select(json.RootElement, version, portable, preview);
    }

    // Compare the numeric preview counter separately: preview.10 follows preview.9.
    private static Version? Number(string text, bool preview)
    {
        var parts = text.Split("-preview.", StringSplitOptions.None);
        if (parts.Length != (preview ? 2 : 1) || !Version.TryParse(parts[0], out var version) ||
            version.Build < 0 || version.Revision >= 0) return null;
        if (!preview) return version;
        return int.TryParse(parts[1], out var n) && n >= 0
            ? new Version(version.Major, version.Minor, version.Build, n) : null;
    }

    internal static ReleaseAsset? Select(JsonElement releases, string installed, bool portable, bool preview)
    {
        var best = Number(installed, preview) ?? throw new InvalidDataException("当前程序版本无法识别。");
        var stem = portable ? "CodexQuota" : "CodexQuota-net8-x64";
        ReleaseAsset? found = null;
        foreach (var release in releases.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean() ||
                release.GetProperty("prerelease").GetBoolean() != preview) continue;
            var tag = release.GetProperty("tag_name").GetString() ?? "";
            var version = tag.StartsWith('v') ? tag[1..] : tag;
            if (Number(version, preview) is not { } next || next <= best) continue;
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString();
                if ((name != stem + ".exe" && name != $"{stem}-v{version}.exe") ||
                    asset.GetProperty("state").GetString() != "uploaded") continue;
                var digest = asset.TryGetProperty("digest", out var hash) ? hash.GetString() : null;
                var size = asset.GetProperty("size").GetInt64();
                var id = asset.GetProperty("id").GetInt64();
                if (id <= 0 || size is <= 0 or > (256L << 20) ||
                    digest is not { Length: 71 } || !digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                    !digest[7..].All(Uri.IsHexDigit))
                    throw new InvalidDataException("发布包缺少有效的大小或 SHA-256 信息，已取消更新。");
                found = new(version, id, size, digest[7..]);
                best = next;
                break;
            }
        }
        return found;
    }

    internal async Task DownloadAsync(ReleaseAsset asset, string path, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        token = timeout.Token;
        using var request = Request($"/assets/{asset.Id}", "application/octet-stream");
        using var response = await (client ?? Public).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long bytes = 0;
        int count;
        while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            bytes += count;
            if (bytes > asset.Size) throw new InvalidDataException("下载的文件超过发布包大小。");
            hash.AppendData(buffer, 0, count);
            await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
        }
        if (bytes != asset.Size ||
            !Convert.ToHexString(hash.GetHashAndReset()).Equals(asset.Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("下载的文件与 GitHub 发布包不一致，已取消更新。");
    }
}
