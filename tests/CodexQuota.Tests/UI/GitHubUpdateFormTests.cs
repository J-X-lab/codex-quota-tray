using System.Drawing;
using System.Windows.Forms;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;

namespace CodexQuota.Tests.UI;

[Collection("Desktop")]
public sealed class GitHubUpdateFormTests
{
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
