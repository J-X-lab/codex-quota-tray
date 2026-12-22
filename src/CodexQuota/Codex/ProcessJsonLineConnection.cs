using System.Diagnostics;
using System.Text;

namespace CodexQuota.Codex;

public sealed class ProcessJsonLineConnection(CodexCommand command) : IJsonLineConnection
{
    private const string CommandEntryEnvironmentVariable = "CODEX_QUOTA_COMMAND_ENTRY";
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private Process? _process;
    private Task? _stdoutTask;
    private Task? _stderrTask;
    private int _closedRaised;
    private bool _disposed;

    public event EventHandler<string>? LineReceived;
    public event EventHandler? Closed;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_process is not null)
        {
            throw new InvalidOperationException("The JSONL connection has already been started.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var process = new Process
        {
            StartInfo = CreateStartInfo(command),
            EnableRaisingEvents = true
        };
        process.Exited += OnProcessExited;

        if (!process.Start())
        {
            process.Dispose();
            throw new IOException("Codex app-server process did not start.");
        }

        _process = process;
        _stdoutTask = ReadStandardOutputAsync(process, _lifetime.Token);
        _stderrTask = DrainStandardErrorAsync(process, _lifetime.Token);
        return Task.CompletedTask;
    }

    public async Task WriteLineAsync(string line, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var process = _process ?? throw new InvalidOperationException(
            "The JSONL connection has not been started.");
        if (process.HasExited)
        {
            throw new IOException("Codex app-server process has exited.");
        }

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await process.StandardInput.WriteLineAsync(line.AsMemory(), cancellationToken)
                .ConfigureAwait(false);
            await process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            SignalClosed();
            throw new IOException("Writing to Codex app-server failed.", error);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lifetime.Cancel();
        var process = _process;
        if (process is not null)
        {
            process.Exited -= OnProcessExited;
            try
            {
                process.StandardInput.Close();
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }

            var tasks = new[] { _stdoutTask, _stderrTask }
                .Where(task => task is not null)
                .Cast<Task>()
                .ToArray();
            try
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            process.Dispose();
        }

        _writeGate.Dispose();
        _lifetime.Dispose();
    }

    private static ProcessStartInfo CreateStartInfo(CodexCommand resolvedCommand)
    {
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardErrorEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
        };

        if (resolvedCommand.UsesCommandShell)
        {
            startInfo.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            startInfo.Environment[CommandEntryEnvironmentVariable] =
                resolvedCommand.EntryPath;
            var arguments = resolvedCommand.Arguments is { Count: > 0 }
                ? " " + string.Join(' ', resolvedCommand.Arguments)
                : string.Empty;
            startInfo.Arguments =
                $"/d /s /c \"\"%{CommandEntryEnvironmentVariable}%\"{arguments}\"";
        }
        else
        {
            startInfo.FileName = resolvedCommand.EntryPath;
            if (resolvedCommand.Arguments is not null)
            {
                foreach (var argument in resolvedCommand.Arguments)
                {
                    startInfo.ArgumentList.Add(argument);
                }
            }
        }

        return startInfo;
    }

    private async Task ReadStandardOutputAsync(Process process, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                var line = await process.StandardOutput.ReadLineAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                LineReceived?.Invoke(this, line);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            if (!_disposed)
            {
                SignalClosed();
            }
        }
    }

    private static async Task DrainStandardErrorAsync(
        Process process,
        CancellationToken cancellationToken)
    {
        try
        {
            while (await process.StandardError.ReadLineAsync(cancellationToken)
                       .ConfigureAwait(false) is not null)
            {
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void OnProcessExited(object? sender, EventArgs eventArgs) => SignalClosed();

    private void SignalClosed()
    {
        if (Interlocked.Exchange(ref _closedRaised, 1) == 0)
        {
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }
}
