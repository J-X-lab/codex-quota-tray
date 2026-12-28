using System.Diagnostics;
using CodexQuota.Codex;
using CodexQuota.SystemIntegration;

namespace CodexQuota.UI;

public sealed partial class TrayApplicationContext
{
    private event Action<ResolvedTheme>? ThemeChanged;

    internal void NotifyUpdated() => Post(_tray.NotifyUpdated);

    private void UpdateFromGitHub(bool fromSource)
    {
        if (_shuttingDown || !_updateMenuItem.Enabled) return;
        _updateMenuItem.Enabled = false;
        _panel?.Hide();
        try
        {
            var target = UpdateInstaller.CurrentExecutable();
            using var source = new GitHubUpdate(GitHubUpdate.Portable, _preview, fromSource ? null : new GitHubReleases());
            using var dialog = new GitHubUpdateForm(_theme, target, source, _lifetime.Token);
            ThemeChanged += dialog.ApplyTheme;
            DialogResult result;
            try { result = dialog.ShowDialog(); }
            finally { ThemeChanged -= dialog.ApplyTheme; }
            if (result == DialogResult.OK && !_shuttingDown) _exitMenuItem.PerformClick();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (!_shuttingDown)
                MessageBox.Show(e.Message, "无法更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            if (!_shuttingDown) _updateMenuItem.Enabled = true;
        }
    }

    private void ConfigureBackground()
    {
        var wasOpen = PanelVisible;
        _panel?.Hide();
        using var dialog = new BackgroundSettingsForm(_backgroundSettingsService, _theme,
            _settings.ClassicLayout, _snapshot?.SecondaryWindow != null, settings: _settings);
        bool saved;
        ThemeChanged += dialog.ApplyTheme;
        try { saved = dialog.ShowDialog() == DialogResult.OK; }
        finally { ThemeChanged -= dialog.ApplyTheme; }
        if (_shuttingDown) return;
        if (saved) ApplyBackground();
        if (saved || wasOpen) ShowDetailsCore();
    }

    private async Task LoginAsync()
    {
        if (_loginInProgress || _shuttingDown || IsGemini) return;
        _loginInProgress = true;
        _loginMenuItem.Enabled = false;
        _panel?.Hide();
        AccountLoginSession? session = null;
        try
        {
            var token = _providerRun.Token;
            session = await _authSource.StartChatGptLoginAsync(token);
            token.ThrowIfCancellationRequested();
            Process.Start(new ProcessStartInfo(session.AuthorizationUri.AbsoluteUri) { UseShellExecute = true });
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            var result = await session.Completion.WaitAsync(timeout.Token);
            token.ThrowIfCancellationRequested();
            if (!result.Succeeded)
            {
                NotifyLogin("登录未完成，请重试。");
                return;
            }
            ResetSession();
            NotifyLogin("登录成功。");
            await RefreshManuallyAsync();
        }
        catch (FileNotFoundException)
        {
            NotifyLogin("未检测到 Codex 运行组件。请安装 Codex CLI 或官方编辑器插件。");
        }
        catch (OperationCanceledException) when (_shuttingDown) { }
        catch (Exception ex)
        {
            if (session != null && !session.Completion.IsCompleted)
            {
                try { await _authSource.CancelLoginAsync(session.LoginId, _lifetime.Token); }
                catch (Exception) { /* The original login error is shown below. */ }
            }
            if (!_shuttingDown && !IsGemini)
                NotifyLogin(ex is OperationCanceledException ? "登录等待超时，请重试。" : "登录失败，请检查网络和 Codex 登录状态。");
        }
        finally
        {
            _loginInProgress = false;
            if (!_shuttingDown)
            {
                _loginMenuItem.Enabled = true;
                if (PanelVisible) UpdatePanel();
            }
        }
    }

    private static void NotifyLogin(string message) =>
        MessageBox.Show(message, "Codex 账号登录", MessageBoxButtons.OK, MessageBoxIcon.Information);
}
