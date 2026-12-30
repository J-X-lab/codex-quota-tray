using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Text.Json;
using System.Windows.Forms;
using CodexQuota.Refresh;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;

namespace CodexQuota.Tests.UI;

[Collection("Desktop")]
public sealed class GitHubUpdateFormTests
{
    [Fact]
    public void FailedCheckCanBeRetriedInPlaceAndDownloadingStillRequiresConfirmation()
    {
        DashboardFormTests.Sta(() =>
        {
            var target = typeof(GitHubUpdate).Assembly.Location;
            var version = FileVersionInfo.GetVersionInfo(target).ProductVersion!;
            var preview = version.Split('+')[0].Contains("-preview.", StringComparison.Ordinal);
            var handler = new InterruptedUpdate(preview);
            using var client = new HttpClient(handler);
            using var source = new GitHubUpdate(false, preview, new GitHubReleases(client, new NoWait()));
            using var form = new GitHubUpdateForm(ResolvedTheme.Light, target, source, default);
            form.Show();
            Application.DoEvents();
            var button = form.Controls.OfType<Button>().Single(b => b.Text == "重新检查");
            var labels = form.Controls.OfType<Label>();
            Assert.Equal(3, handler.Requests);
            Assert.Contains(labels, x => x.Text.Contains("检查更新失败"));
            Assert.Contains(labels, x => x.Text.Contains("TLS"));
            Assert.DoesNotContain(labels, x => x.Text.Contains("private detail"));
            button.PerformClick();
            Application.DoEvents();
            Assert.Equal(4, handler.Requests);
            Assert.Equal("更新并重启", button.Text);
            Assert.True(button.Enabled);
            button.PerformClick();
            Application.DoEvents();
            Assert.Equal(7, handler.Requests);
            Assert.Contains(labels, x => x.Text.Contains("下载发布包失败"));
            Assert.Contains(labels, x => x.Text.Contains("HTTP 502"));
            Assert.Equal("重试下载并重启", button.Text);
            Assert.True(button.Visible && button.Enabled);
            button.PerformClick();
            Application.DoEvents();
            Assert.Equal(8, handler.Requests);
            Assert.Contains(labels, x => x.Text.Contains("HTTP 429"));
            Assert.False(button.Visible);
            Assert.NotEqual(DialogResult.OK, form.DialogResult);
        });
    }

    private sealed class NoWait : IAsyncDelay
    {
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class InterruptedUpdate(bool preview) : HttpMessageHandler
    {
        internal int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (++Requests <= 3)
                throw new HttpRequestException(HttpRequestError.SecureConnectionError, "private detail");
            if (Requests == 4)
            {
                var asset = new { id = 10, name = "CodexQuota-net8-x64.exe", state = "uploaded", size = 42,
                    digest = "sha256:" + new string('0', 64) };
                var release = new
                {
                    tag_name = preview ? "v99.0.0-preview.1" : "v99.0.0",
                    draft = false, prerelease = preview, assets = new[] { asset }
                };
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StringContent(JsonSerializer.Serialize(new[] { release })) });
            }
            Assert.EndsWith("/assets/10", request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(Requests <= 7 ?
                HttpStatusCode.BadGateway : HttpStatusCode.TooManyRequests));
        }
    }

    [Fact]
    public void PullDisplaysRevisionAndRequiresExplicitConfirmationBeforePublishing()
    {
        DashboardFormTests.Sta(() =>
        {
            var calls = 0;
            using var source = new GitHubUpdate(false, true, run: info =>
            {
                calls++;
                if (info.ArgumentList[0] == "clone")
                {
                    var folder = Directory.CreateDirectory(Path.Combine(info.ArgumentList[^1], "src", "CodexQuota"));
                    File.WriteAllText(Path.Combine(folder.FullName, "CodexQuota.csproj"), "");
                }
                if (info.FileName == "dotnet.exe") throw new InvalidOperationException("build error");
                return Task.FromResult(new string('a', 40));
            });
            using var form = new GitHubUpdateForm(ResolvedTheme.Dark, typeof(GitHubUpdate).Assembly.Location, source, default);
            form.Show();
            Application.DoEvents();
            var update = form.Controls.OfType<Button>().Single(b => b.Text == "更新并重启");
            Assert.True(update.Enabled);
            Assert.Equal(2, calls);
            Assert.Contains(form.Controls.OfType<Label>(), x => x.Text.Contains("aaaaaaaa"));
            using var image = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
            DashboardRenderTests.Save(image, "GitHubUpdate");
            update.PerformClick();
            Application.DoEvents();
            Assert.Equal(3, calls);
            Assert.False(update.Visible);
            Assert.NotEqual(DialogResult.OK, form.DialogResult);
            Assert.Contains(form.Controls.OfType<Label>(), x => x.Text.Contains("原程序仍在运行"));
        });
    }
}
