using System.Diagnostics;
using CodexQuota.SystemIntegration;

namespace CodexQuota.UI;

internal sealed class GitHubUpdateForm : Form
{
    private readonly string _target;
    private readonly GitHubUpdate _source;
    private readonly CancellationTokenSource _cancel;
    private readonly Label _status = new() { Bounds = new(20, 83, 420, 24), AutoEllipsis = true };
    private readonly Label _detail = new() { Bounds = new(20, 111, 420, 62), AutoEllipsis = true };
    private readonly ProgressBar _progress = new() { Bounds = new(20, 175, 420, 5), Style = ProgressBarStyle.Marquee };
    private readonly Button _update = new() { Text = "更新并重启", Bounds = new(222, 198, 116, 32), Enabled = false };
    private readonly Button _close = new() { Text = "取消", Bounds = new(350, 198, 90, 32) };
    private readonly string _version;
    private bool _handingOff;
    private bool _readyToInstall;

    internal GitHubUpdateForm(ResolvedTheme theme, string target, GitHubUpdate source, CancellationToken lifetime)
    {
        _target = target;
        _source = source;
        _version = FileVersionInfo.GetVersionInfo(target).ProductVersion ?? "";
        var currentCommit = GitHubUpdate.Revision(_version);
        _cancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9f);
        ClientSize = new(460, 248);
        Text = source.FromSource ? "从 GitHub 源码更新" : "检查更新";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = MinimizeBox = false;
        TopMost = true;
        var title = new Label
        {
            Text = source.Repository, Bounds = new(20, 16, 420, 25), AutoEllipsis = true,
            Font = new Font(Font.FontFamily, 11f, FontStyle.Bold)
        };
        var current = new Label
        {
            Text = $"当前版本  {_version.Split('+')[0]}   ·   {currentCommit?[..8] ?? "本地构建"}   ·   {source.Edition}",
            Bounds = new(20, 46, 420, 24), AutoEllipsis = true
        };
        _update.Click += async (_, _) =>
        {
            if (_readyToInstall) await InstallAsync();
            else await CheckAsync();
        };
        _close.Click += (_, _) => Close();
        CancelButton = _close;
        Controls.AddRange([title, current, _status, _detail, _progress, _update, _close]);
        ApplyTheme(theme);
        ResumeLayout();
        Shown += async (_, _) => await CheckAsync();
    }

    internal void ApplyTheme(ResolvedTheme theme) => ThemeStyler.ApplyDialog(this, theme);

    private async Task CheckAsync()
    {
        if (_cancel.IsCancellationRequested) return;
        _update.Enabled = false;
        _update.Text = "更新并重启";
        _close.Text = "取消";
        _progress.Visible = true;
        _status.Text = _source.FromSource ? "正在拉取默认分支的最新代码…" : "正在检查 GitHub Releases…";
        _detail.Text = _source.FromSource ? "代码将下载到临时目录，不改动本地项目。" : "仅检查匹配的发布包。连接中断时会自动重试两次。";
        try
        {
            var latest = await _source.CheckAsync(_version, _cancel.Token);
            if (_cancel.IsCancellationRequested) return;
            if (latest == null)
            {
                if (_source.FromSource) Finish("GitHub 暂无新提交", "当前程序已基于该提交构建，保留本机版本。");
                else Finish("暂无适用的新版", "没有找到更高版本的匹配发布包。");
                return;
            }
            _progress.Visible = false;
            _status.Text = _source.FromSource ? $"可更新至提交  {latest}" : $"可更新至版本  {latest}";
            _detail.Text = _source.FromSource
                ? $"将编译此提交，备份并替换 {Path.GetFileName(_target)}，然后自动重启。\n新版只包含已推送的代码。请确认你信任该提交。"
                : $"将下载并校验发布包，备份并替换 {Path.GetFileName(_target)}，然后自动重启。设置和历史记录会保留。";
            _readyToInstall = _update.Enabled = true;
        }
        catch (Exception e) { Failed(e); }
    }

    private async Task InstallAsync()
    {
        if (!_update.Enabled || _cancel.IsCancellationRequested) return;
        _update.Enabled = false;
        _close.Text = "取消";
        _progress.Visible = true;
        _status.Text = _source.FromSource ? "正在打包并检查单文件程序…" : "正在下载并校验发布包…";
        _detail.Text = _source.FromSource ? "当前程序会继续运行。取消更新不会替换程序。" :
            "连接中断时会自动重试两次。取消更新不会替换程序。";
        try
        {
            var package = await _source.PrepareAsync(_cancel.Token);
            if (_cancel.IsCancellationRequested) return;
            _handingOff = true;
            _close.Enabled = false;
            _status.Text = "正在备份并准备重启…";
            _detail.Text = "重启后可在原目录找到上一版备份。";
            var installer = new UpdateInstaller(_target, Guid.NewGuid());
            await Task.Run(() => installer.HandOff(package, _cancel.Token));
            DialogResult = DialogResult.OK;
        }
        catch (Exception e)
        {
            _handingOff = false;
            Failed(e);
        }
    }

    private void Failed(Exception error)
    {
        if (_cancel.IsCancellationRequested) return;
        var detail = error switch
        {
            HttpRequestException { StatusCode: { } status } => $"GitHub 返回 HTTP {(int)status}。",
            HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => "无法解析 GitHub 的域名。",
            HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => "无法与 GitHub 建立安全连接（TLS）。",
            HttpRequestException { HttpRequestError: HttpRequestError.ResponseEnded } or HttpIOException => "GitHub 连接在接收数据时中断。",
            HttpRequestException => "无法连接到 GitHub。",
            OperationCanceledException => "网络请求超时。",
            _ => error.Message
        };
        var canRetry = !_source.FromSource && GitHubReleases.IsTransient(error);
        var stage = _source.FromSource ? "更新未完成" : !_readyToInstall ? "检查更新失败" :
            canRetry ? "下载发布包失败" : "更新未完成";
        Finish($"{stage}，原程序仍在运行", detail);
        if (!canRetry) return;
        _update.Text = _readyToInstall ? "重试下载并重启" : "重新检查";
        _update.Visible = _update.Enabled = true;
    }

    private void Finish(string status, string detail)
    {
        _status.Text = status;
        _detail.Text = detail;
        _progress.Visible = _update.Visible = false;
        _close.Enabled = true;
        _close.Text = "关闭";
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_handingOff && DialogResult != DialogResult.OK && e.CloseReason == CloseReason.UserClosing)
            e.Cancel = true;
        else if (!_handingOff) _cancel.Cancel();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _cancel.Dispose();
        base.Dispose(disposing);
    }
}
