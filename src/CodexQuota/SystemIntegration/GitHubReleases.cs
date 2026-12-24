using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using CodexQuota.Refresh;

namespace CodexQuota.SystemIntegration;

internal sealed record ReleaseAsset(string Version, long Id, long Size, string Digest, string? DownloadPath = null);

internal sealed class GitHubReleases(HttpClient? client = null, IAsyncDelay? delay = null)
{
    private readonly IAsyncDelay _delay = delay ?? new SystemAsyncDelay();
    private static readonly HttpClient Public = new(new HttpClientHandler { UseCookies = false })
    {
        MaxResponseContentBufferSize = 8 * 1024 * 1024,
        Timeout = TimeSpan.FromSeconds(45)
    };
    internal static readonly string Repository = typeof(GitHubReleases).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "QuotaReleaseRepository").Value!;

    private static HttpRequestMessage Request(ReleaseAsset? asset)
    {
        if (!Regex.IsMatch(Repository, @"\A[a-zA-Z0-9-]+/[a-zA-Z0-9_-][a-zA-Z0-9_.-]*\z"))
            throw new InvalidDataException("发布仓库名称无效。");
        var api = $"https://api.github.com/repos/{Repository}/releases";
        var url = asset switch
        {
            null => api + "?per_page=100",
            { DownloadPath: { } path } => $"https://github.com/{Repository}/releases/download/{path}",
            _ => $"{api}/assets/{asset.Id}"
        };
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("CodexQuota");
        request.Headers.Accept.ParseAdd(asset == null ? "application/vnd.github+json" : "application/octet-stream");
        return request;
    }

    private static string AccessError(HttpResponseMessage response)
    {
        var headers = response.Headers;
        var status = (int)response.StatusCode;
        var now = DateTimeOffset.UtcNow;
        var limited = headers.TryGetValues("X-RateLimit-Remaining", out var values) && values.Contains("0");
        if (limited && headers.TryGetValues("X-RateLimit-Reset", out var resets) &&
            long.TryParse(resets.FirstOrDefault(), out var seconds) && seconds is > 0 and <= 253402300799)
        {
            var reset = DateTimeOffset.FromUnixTimeSeconds(seconds);
            if (reset > now)
                return $"GitHub 匿名 API 请求次数已用完（HTTP {status}）。请在本机时间 {reset.ToLocalTime():MM/dd HH:mm:ss} 后再试。";
        }
        if (headers.RetryAfter is { } retry)
        {
            var wait = retry.Delta ?? retry.Date - now;
            if (wait is { TotalSeconds: > 0 } duration)
                return $"GitHub 要求等待（HTTP {status}），请在 {Math.Ceiling(duration.TotalSeconds)} 秒后重试。";
        }
        return limited || status == 429 ? $"GitHub 请求次数受限（HTTP {status}），请稍后重试。" :
            $"GitHub 拒绝了请求（HTTP {status}），请稍后重试或检查访问权限。";
    }

    internal static bool IsTransient(Exception error) => error switch
    {
        HttpRequestException e => e.StatusCode is null or HttpStatusCode.RequestTimeout or
            HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or
            HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout,
        HttpIOException or OperationCanceledException => true,
        _ => false
    };

    private async Task<T> FetchAsync<T>(ReleaseAsset? asset, Func<HttpContent, CancellationToken, Task<T>> read,
        CancellationToken token)
    {
        var download = asset != null;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(download ? TimeSpan.FromMinutes(5) : TimeSpan.FromSeconds(45));
        for (int attempt = 1; ; attempt++)
        {
            budget.Token.ThrowIfCancellationRequested();
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(14));
                // Start each attempt at GitHub, including after an interrupted redirect or body.
                using var request = Request(asset);
                var completion = download ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead;
                using var response = await (client ?? Public).SendAsync(request, completion, timeout.Token)
                    .ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound)
                    throw new IOException(download ? "找不到该发布包，请重新检查更新。" :
                        "无法公开访问发布仓库。请联系发布者，或在有源码权限时选择从源码更新。");
                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests ||
                    (!response.IsSuccessStatusCode && response.Headers.RetryAfter != null))
                    throw new IOException(AccessError(response));
                response.EnsureSuccessStatusCode();
                if (download) timeout.CancelAfter(Timeout.InfiniteTimeSpan);
                return await read(response.Content, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (attempt < 3 && !budget.IsCancellationRequested && IsTransient(e))
            {
                await _delay.DelayAsync(TimeSpan.FromSeconds(attempt), budget.Token).ConfigureAwait(false);
            }
        }
    }

    internal async Task<ReleaseAsset?> FindAsync(string version, bool portable, bool preview, CancellationToken token)
    {
        var data = await FetchAsync(null, (content, ct) => content.ReadAsByteArrayAsync(ct), token)
            .ConfigureAwait(false);
        using var json = JsonDocument.Parse(data);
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
                // The official public link saves an API call. Never follow an arbitrary URL from the response.
                var path = $"{Uri.EscapeDataString(tag)}/{Uri.EscapeDataString(name!)}";
                var direct = asset.TryGetProperty("browser_download_url", out var link) &&
                    link.ValueKind == JsonValueKind.String &&
                    link.GetString() == $"https://github.com/{Repository}/releases/download/{path}";
                found = new(version, id, size, digest[7..], direct ? path : null);
                best = next;
                break;
            }
        }
        return found;
    }

    internal async Task DownloadAsync(ReleaseAsset asset, string path, CancellationToken token)
    {
        var partial = path + ".part";
        var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous);
        try
        {
            await using (output.ConfigureAwait(false))
            {
                var digest = await FetchAsync(asset, (content, ct) =>
                    CopyPackageAsync(content, output, asset.Size, ct), token).ConfigureAwait(false);
                if (!digest.Equals(asset.Digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("下载的文件与 GitHub 发布包不一致，已取消更新。");
            }
            token.ThrowIfCancellationRequested();
            File.Move(partial, path);
        }
        catch
        {
            File.Delete(partial);
            throw;
        }
    }

    private static async Task<string> CopyPackageAsync(HttpContent content, FileStream output, long size,
        CancellationToken token)
    {
        output.SetLength(0);
        output.Position = 0;
        await using var input = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long bytes = 0;
        while (true)
        {
            idle.CancelAfter(TimeSpan.FromSeconds(15));
            int count;
            try { count = await input.ReadAsync(buffer, idle.Token).ConfigureAwait(false); }
            catch (IOException e) { throw new HttpRequestException(HttpRequestError.ResponseEnded, "下载连接中断。", e); }
            if (count == 0) break;
            bytes += count;
            if (bytes > size) throw new InvalidDataException("下载的文件超过发布包大小。");
            hash.AppendData(buffer, 0, count);
            await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
        }
        if (bytes != size) throw new InvalidDataException("下载的文件大小与发布包不一致，已取消更新。");
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
