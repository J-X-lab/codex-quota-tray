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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var process = _process;
        try
        {
            if (process is null) return;
            process.Exited -= OnProcessExited;
            await _writeGate.WaitAsync(timeout.Token).ConfigureAwait(false);
            try
            {
                // EOF requests a graceful stdio shutdown; let the reader drain final messages.
                process.StandardInput.Close();
            }
            finally { _writeGate.Release(); }
            await Task.WhenAll(process.WaitForExitAsync(timeout.Token),
                _stdoutTask ?? Task.CompletedTask, _stderrTask ?? Task.CompletedTask)
                .WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or InvalidOperationException)
        {
            // The server may have closed its pipes before the EOF request.
        }
        finally
        {
            _lifetime.Cancel();
            process?.Dispose();
            _lifetime.Dispose();
        }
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
