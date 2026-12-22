using CodexQuota.Codex;

namespace CodexQuota.Tests.Codex;

public sealed class ProcessJsonLineConnectionTests
{
    [Fact]
    public async Task Dispose_SendsEofAndDrainsFinalAcknowledgement()
    {
        var dir = Directory.CreateTempSubdirectory("Quota graceful ");
        try
        {
            var command = Path.Combine(dir.FullName, "finish.cmd");
            await File.WriteAllTextAsync(command, "@echo off\r\nmore >nul\r\necho drained\r\n");
            var connection = new ProcessJsonLineConnection(new CodexCommand(command, true));
            var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            connection.LineReceived += (_, line) => received.TrySetResult(line);
            await connection.StartAsync(CancellationToken.None);
            await connection.WriteLineAsync("start", CancellationToken.None);
            await connection.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(received.Task.IsCompletedSuccessfully);
            Assert.Equal("drained", await received.Task);
            await connection.DisposeAsync();
            await Assert.ThrowsAsync<ObjectDisposedException>(() =>
                connection.WriteLineAsync("too late", CancellationToken.None));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task Connection_WritesAndReceivesUtf8JsonLine()
    {
        var command = new CodexCommand(
            Path.Combine(Environment.SystemDirectory, "more.com"),
            UsesCommandShell: false);
        await using var connection = new ProcessJsonLineConnection(command);
        var received = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        connection.LineReceived += (_, line) => received.TrySetResult(line);

        await connection.StartAsync(CancellationToken.None);
        await connection.WriteLineAsync("{\"text\":\"额度\"}", CancellationToken.None);

        var line = await received.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("{\"text\":\"额度\"}", line);
    }

    [Fact]
    public async Task Connection_RunsCommandShellEntryWhenPathContainsSpaces()
    {
        var temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            $"Codex Quota {Guid.NewGuid():N}");
        Directory.CreateDirectory(temporaryDirectory);
        var commandPath = Path.Combine(temporaryDirectory, "echo.cmd");
        await File.WriteAllTextAsync(commandPath, "@echo off\r\nmore\r\n");

        try
        {
            var command = new CodexCommand(commandPath, UsesCommandShell: true);
            await using var connection = new ProcessJsonLineConnection(command);
            var received = new TaskCompletionSource<string>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var closed = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            connection.LineReceived += (_, line) => received.TrySetResult(line);
            connection.Closed += (_, _) => closed.TrySetResult();

            await connection.StartAsync(CancellationToken.None);
            await connection.WriteLineAsync("{\"remaining\":96}", CancellationToken.None);

            var completed = await Task.WhenAny(received.Task, closed.Task)
                .WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Same(received.Task, completed);
            Assert.Equal("{\"remaining\":96}", await received.Task);
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }
}
