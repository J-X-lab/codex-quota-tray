using System.IO.Pipes;

namespace CodexQuota.SystemIntegration;

public sealed class SingleInstanceCoordinator : IAsyncDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Task _listenerTask;
    private bool _disposed;

    public SingleInstanceCoordinator(string instanceName = "CodexQuota")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceName);
        _mutex = new Mutex(
            initiallyOwned: false,
            name: $@"Local\{instanceName}.Singleton.v1",
            createdNew: out var createdNew);
        IsPrimary = createdNew;
        _pipeName = $"{instanceName}.Activate.v1";
        _listenerTask = IsPrimary
            ? ListenForActivationsAsync(_lifetime.Token)
            : Task.CompletedTask;
    }

    public bool IsPrimary { get; }

    public event EventHandler? Activated;

    public async Task<bool> SignalPrimaryAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsPrimary)
        {
            return false;
        }

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            await using var client = new NamedPipeClientStream(
                serverName: ".",
                pipeName: _pipeName,
                direction: PipeDirection.Out,
                options: PipeOptions.Asynchronous);
            await client.ConnectAsync(timeoutSource.Token).ConfigureAwait(false);
            await client.WriteAsync(new byte[] { 1 }, timeoutSource.Token).ConfigureAwait(false);
            await client.FlushAsync(timeoutSource.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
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
        try
        {
            await _listenerTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        _mutex.Dispose();
        _lifetime.Dispose();
    }

    private async Task ListenForActivationsAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            await using var server = new NamedPipeServerStream(
                _pipeName,
                PipeDirection.In,
                maxNumberOfServerInstances: 1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                var buffer = new byte[1];
                var bytesRead = await server.ReadAsync(buffer, cancellationToken)
                    .ConfigureAwait(false);
                if (bytesRead > 0)
                {
                    Activated?.Invoke(this, EventArgs.Empty);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (IOException) when (!cancellationToken.IsCancellationRequested)
            {
            }
        }
    }
}
