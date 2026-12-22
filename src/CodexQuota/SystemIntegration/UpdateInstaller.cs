using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace CodexQuota.SystemIntegration;

// The backup is the helper. It never starts a second tray or loads the user's settings.
internal sealed record UpdateInstaller(string Target, Guid Ticket)
{
    internal const string Switch = "--apply-github-update";
    internal const string Updated = "--github-update-complete";
    internal string Backup => Path.Combine(Path.GetDirectoryName(Target)!, "QuotaBackup-" + Path.GetFileName(Target));
    internal string Pending => $"{Target}.{Ticket:N}.new";
    private string Ready => $@"Local\CodexQuota.Ready.{Ticket:N}";
    private string Commit => $@"Local\CodexQuota.Commit.{Ticket:N}";

    internal static string CurrentExecutable()
    {
#pragma warning disable IL3000 // An empty location identifies a bundled assembly.
        if (typeof(Program).Assembly.Location.Length != 0 || Environment.ProcessPath is not { } path)
            throw new InvalidOperationException("仅支持更新打包后的单文件 EXE。");
#pragma warning restore IL3000
        return path;
    }

    internal void Prepare(string package)
    {
        if (File.GetAttributes(Target).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("当前程序是文件链接，请从实际安装目录运行。");
        if (File.Exists(Backup) && (File.GetAttributes(Backup).HasFlag(FileAttributes.ReparsePoint) ||
            FileVersionInfo.GetVersionInfo(Backup).ProductName != "CodexQuota"))
            throw new IOException($"备份位置已有其他文件，请先移走 {Backup}");

        // Both renames stay on the target volume, even if TEMP is on a different drive.
        File.Copy(Target, Pending);
        File.Move(Pending, Backup, overwrite: true);
        File.Copy(package, Pending);
    }

    internal void HandOff(string package, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            Prepare(package);
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, Ready);
            using var commit = new EventWaitHandle(false, EventResetMode.ManualReset, Commit);
            var info = StartInfo(Backup);
            info.ArgumentList.Add(Switch);
            info.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            info.ArgumentList.Add(Ticket.ToString("N"));
            using var helper = Process.Start(info) ?? throw new IOException("更新助手未能启动。");
            var elapsed = Stopwatch.StartNew();
            while (!ready.WaitOne(100))
            {
                token.ThrowIfCancellationRequested();
                if (helper.HasExited || elapsed.Elapsed > TimeSpan.FromSeconds(20))
                    throw new IOException("更新助手未就绪，当前程序将继续运行。");
            }
            token.ThrowIfCancellationRequested();
            commit.Set();
        }
        catch
        {
            Discard();
            throw;
        }
    }

    internal static int RunHelper(string[] args)
    {
        if (args is not [Switch, var processId, var ticket] ||
            !int.TryParse(processId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
            !Guid.TryParseExact(ticket, "N", out var guid)) return 1;
        try
        {
            using var parent = Process.GetProcessById(id);
            // Derive the destination from the live tray, never from a command-line file path.
            if (parent.MainModule?.FileName is not { } target) return 1;
            var update = new UpdateInstaller(target, guid);
            if (!string.Equals(CurrentExecutable(), update.Backup, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(update.Pending) ||
                FileVersionInfo.GetVersionInfo(target).ProductName != "CodexQuota" ||
                FileVersionInfo.GetVersionInfo(update.Pending).ProductName != "CodexQuota") return 1;
            using var ready = EventWaitHandle.OpenExisting(update.Ready);
            using var commit = EventWaitHandle.OpenExisting(update.Commit);
            ready.Set();
            if (!commit.WaitOne(TimeSpan.FromSeconds(25))) return 1;
            try
            {
                if (!parent.WaitForExit(60_000))
                    throw new IOException("原程序还在退出，本次没有替换文件。");
                update.Install(Restart);
            }
            finally { update.Discard(); }
            return 0;
        }
        catch (Exception e) when (e is ArgumentException or WaitHandleCannotBeOpenedException or InvalidOperationException)
        {
            return 1;
        }
        catch (Exception e)
        {
            MessageBox.Show(e.Message, "Codex 额度更新失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    internal void Install(Func<string, bool, bool> restart)
    {
        var replaced = false;
        try
        {
            Replace();
            replaced = true;
            if (restart(Target, true)) return;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception) { }

        try
        {
            if (replaced)
            {
                File.Copy(Backup, Pending);
                Replace();
            }
            if (!restart(Target, false)) throw new IOException();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            throw new IOException($"无法自动恢复，请手动运行备份程序。\n{Backup}", e);
        }
        throw new IOException("未能替换或启动新版，已重新启动原版本。");
    }

    private void Replace()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(Pending, Target, overwrite: true);
                return;
            }
            catch (Exception e) when (attempt < 10 && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200);
            }
        }
    }

    private static ProcessStartInfo StartInfo(string file) => new(file)
    {
        UseShellExecute = false,
        WorkingDirectory = Path.GetDirectoryName(file)!,
        CreateNoWindow = true
    };

    private static bool Restart(string file, bool updated)
    {
        var info = StartInfo(file);
        if (updated) info.ArgumentList.Add(Updated);
        using var app = Process.Start(info);
        // A user may deliberately exit immediately after the new tray appears.
        return app != null && (!app.WaitForExit(4000) || app.ExitCode == 0);
    }

    private void Discard()
    {
        try { File.Delete(Pending); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
