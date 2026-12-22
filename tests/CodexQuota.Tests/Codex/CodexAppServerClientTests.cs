using System.Text.Json;
using System.Threading.Channels;
using CodexQuota.Codex;
using CodexQuota.Domain;

namespace CodexQuota.Tests.Codex;

public sealed class CodexAppServerClientTests
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-07-13T05:00:00Z");

    [Fact]
    public async Task StartAsync_SendsInitializeThenInitialized()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);

        var startTask = client.StartAsync(CancellationToken.None);
        var initialize = await ReadMessageAsync(connection);
        Assert.Equal("initialize", initialize.RootElement.GetProperty("method").GetString());
        Assert.Equal(0, initialize.RootElement.GetProperty("id").GetInt64());
        Assert.Equal(
            "codex_quota_tray",
            initialize.RootElement
                .GetProperty("params")
                .GetProperty("clientInfo")
                .GetProperty("name")
                .GetString());

        connection.SendIncoming("{\"id\":0,\"result\":{}}");
        await startTask;
        var initialized = await ReadMessageAsync(connection);
        Assert.Equal("initialized", initialized.RootElement.GetProperty("method").GetString());
    }

    [Fact]
    public async Task ReadAsync_ReturnsPrimaryCodexSnapshot()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);

        var readTask = client.ReadAsync(CancellationToken.None);
        var request = await ReadMessageAsync(connection);
        Assert.Equal("account/rateLimits/read", request.RootElement.GetProperty("method").GetString());
        var requestId = request.RootElement.GetProperty("id").GetInt64();
        connection.SendIncoming($$"""
        {"id":{{requestId}},"result":{{FullRateLimitsResult}}}
        """);

        var snapshot = await readTask;
        Assert.Equal(96, snapshot.RemainingPercent);
        Assert.Equal(10080, snapshot.WindowDurationMinutes);
    }

    [Fact]
    public async Task ReadAsync_PlusReturnsFiveHourPrimaryAndWeeklySecondary()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);

        var readTask = client.ReadAsync(CancellationToken.None);
        using var request = await ReadMessageAsync(connection);
        var requestId = request.RootElement.GetProperty("id").GetInt64();
        connection.SendIncoming(
            $"{{\"id\":{requestId},\"result\":{PlusRateLimitsResult}}}");

        var snapshot = await readTask;
        Assert.Equal(12, snapshot.UsedPercent);
        Assert.Equal(88, snapshot.RemainingPercent);
        Assert.Equal(300, snapshot.WindowDurationMinutes);
        Assert.NotNull(snapshot.SecondaryWindow);
        Assert.Equal(34, snapshot.SecondaryWindow.UsedPercent);
        Assert.Equal(66, snapshot.SecondaryWindow.RemainingPercent);
        Assert.Equal(10080, snapshot.SecondaryWindow.WindowDurationMinutes);
    }

    [Fact]
    public async Task UpdatedNotification_PlusMergesWeeklyWindowIndependently()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);
        await CompleteReadAsync(client, connection, PlusRateLimitsResult);
        var updated = new TaskCompletionSource<QuotaSnapshot>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        client.QuotaUpdated += (_, snapshot) => updated.TrySetResult(snapshot);

        connection.SendIncoming("""
        {
          "method": "account/rateLimits/updated",
          "params": {
            "rateLimits": {
              "secondary": { "usedPercent": 41 }
            }
          }
        }
        """);

        var snapshot = await updated.Task.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(12, snapshot.UsedPercent);
        Assert.Equal(88, snapshot.RemainingPercent);
        Assert.Equal(300, snapshot.WindowDurationMinutes);
        Assert.NotNull(snapshot.SecondaryWindow);
        Assert.Equal(41, snapshot.SecondaryWindow.UsedPercent);
        Assert.Equal(59, snapshot.SecondaryWindow.RemainingPercent);
        Assert.Equal(10080, snapshot.SecondaryWindow.WindowDurationMinutes);
    }

    [Fact]
    public async Task UpdatedNotification_MergesSparsePrimaryWindow()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);
        await CompleteReadAsync(client, connection);
        var updated = new TaskCompletionSource<QuotaSnapshot>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        client.QuotaUpdated += (_, snapshot) => updated.TrySetResult(snapshot);

        connection.SendIncoming("""
        {
          "method": "account/rateLimits/updated",
          "params": {
            "rateLimits": {
              "limitId": "codex",
              "limitName": null,
              "primary": { "usedPercent": 9 },
              "secondary": null,
              "credits": null,
              "individualLimit": null,
              "planType": "prolite",
              "rateLimitReachedType": null
            }
          }
        }
        """);

        var snapshot = await updated.Task.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(91, snapshot.RemainingPercent);
        Assert.Equal(10080, snapshot.WindowDurationMinutes);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1784509505), snapshot.ResetsAt);
    }

    [Fact]
    public async Task ReadUsageAsync_UsesAccountUsageMethodAndParsesDailyHistory()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);

        var usageTask = client.ReadUsageAsync(CancellationToken.None);
        using var request = await ReadMessageAsync(connection);
        Assert.Equal("account/usage/read", request.RootElement.GetProperty("method").GetString());
        Assert.Equal(JsonValueKind.Null, request.RootElement.GetProperty("params").ValueKind);
        var requestId = request.RootElement.GetProperty("id").GetInt64();
        connection.SendIncoming($$"""
        {
          "id": {{requestId}},
          "result": {
            "dailyUsageBuckets": [
              { "startDate": "2026-07-12", "tokens": 321 }
            ],
            "summary": { "lifetimeTokens": 12345 }
          }
        }
        """);

        var usage = await usageTask;
        Assert.Equal(321, Assert.Single(usage.DailyUsage).Tokens);
        Assert.Equal(12345, usage.Summary.LifetimeTokens);
    }

    [Fact]
    public async Task ReadAccountKeyAsync_UsesAccountReadWithoutExposingEmail()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);

        var keyTask = client.ReadAccountKeyAsync(CancellationToken.None);
        using var request = await ReadMessageAsync(connection);
        Assert.Equal("account/read", request.RootElement.GetProperty("method").GetString());
        Assert.False(
            request.RootElement.GetProperty("params").GetProperty("refreshToken").GetBoolean());
        var requestId = request.RootElement.GetProperty("id").GetInt64();
        connection.SendIncoming($$"""
        {
          "id": {{requestId}},
          "result": {
            "requiresOpenaiAuth": true,
            "account": {
              "type": "chatgpt",
              "email": "person@example.com",
              "planType": "plus"
            }
          }
        }
        """);

        var accountKey = await keyTask;
        Assert.Equal(16, accountKey.Length);
        Assert.DoesNotContain("person", accountKey, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task StartChatGptLoginAsync_UsesOfficialBrowserFlowAndCompletesFromNotification()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);

        var startTask = client.StartChatGptLoginAsync(CancellationToken.None);
        using var request = await ReadMessageAsync(connection);
        Assert.Equal("account/login/start", request.RootElement.GetProperty("method").GetString());
        var parameters = request.RootElement.GetProperty("params");
        Assert.Equal("chatgpt", parameters.GetProperty("type").GetString());
        Assert.True(parameters.GetProperty("codexStreamlinedLogin").GetBoolean());
        Assert.True(parameters.GetProperty("useHostedLoginSuccessPage").GetBoolean());
        var requestId = request.RootElement.GetProperty("id").GetInt64();
        connection.SendIncoming($$"""
        {
          "id": {{requestId}},
          "result": {
            "type": "chatgpt",
            "authUrl": "https://auth.openai.com/authorize?test=1",
            "loginId": "login-123"
          }
        }
        """);

        var session = await startTask;
        Assert.Equal("login-123", session.LoginId);
        Assert.Equal("https", session.AuthorizationUri.Scheme);
        connection.SendIncoming("""
        {
          "method": "account/login/completed",
          "params": {
            "loginId": "login-123",
            "success": true,
            "error": null
          }
        }
        """);

        var result = await session.Completion.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.True(result.Succeeded);
        Assert.Null(result.Error);
    }

    [Fact]
    public async Task CancelLoginAsync_UsesLoginIdAndCompletesPendingSession()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);
        var startTask = client.StartChatGptLoginAsync(CancellationToken.None);
        using var startRequest = await ReadMessageAsync(connection);
        var startRequestId = startRequest.RootElement.GetProperty("id").GetInt64();
        connection.SendIncoming(
            $"{{\"id\":{startRequestId},\"result\":{{\"authUrl\":\"https://auth.openai.com\",\"loginId\":\"cancel-me\"}}}}");
        var session = await startTask;

        var cancelTask = client.CancelLoginAsync(session.LoginId, CancellationToken.None);
        using var cancelRequest = await ReadMessageAsync(connection);
        Assert.Equal("account/login/cancel", cancelRequest.RootElement.GetProperty("method").GetString());
        Assert.Equal(
            "cancel-me",
            cancelRequest.RootElement.GetProperty("params").GetProperty("loginId").GetString());
        var cancelRequestId = cancelRequest.RootElement.GetProperty("id").GetInt64();
        connection.SendIncoming($"{{\"id\":{cancelRequestId},\"result\":{{}}}}");

        await cancelTask;
        var result = await session.Completion;
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task ReadAsync_ReconnectsAfterConnectionCloses()
    {
        var first = new FakeJsonLineConnection();
        var second = new FakeJsonLineConnection();
        var connections = new Queue<IJsonLineConnection>([first, second]);
        await using var client = CreateClient(() => connections.Dequeue());
        await InitializeAsync(client, first);
        first.Close();

        var readTask = client.ReadAsync(CancellationToken.None);
        await CompleteHandshakeAsync(second);
        var request = await ReadMessageAsync(second);
        var requestId = request.RootElement.GetProperty("id").GetInt64();
        second.SendIncoming($$"""
        {"id":{{requestId}},"result":{{FullRateLimitsResult}}}
        """);

        var snapshot = await readTask;
        Assert.Equal(96, snapshot.RemainingPercent);
        Assert.Equal(1, first.StartCount);
        Assert.Equal(1, second.StartCount);
    }

    [Fact]
    public async Task StartAsync_FailsPromptlyWhenConnectionCloses()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);

        var startTask = client.StartAsync(CancellationToken.None);
        await connection.ReadOutgoingAsync();
        connection.Close();

        await Assert.ThrowsAsync<IOException>(() => startTask);
    }

    [Fact]
    public async Task StartAsync_TimesOutWhenServerDoesNotRespond()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(
            () => connection,
            requestTimeout: TimeSpan.FromMilliseconds(50));

        var startTask = client.StartAsync(CancellationToken.None);
        await connection.ReadOutgoingAsync();

        await Assert.ThrowsAsync<TimeoutException>(() => startTask);
    }

    private static CodexAppServerClient CreateClient(
        Func<IJsonLineConnection> factory,
        TimeSpan? requestTimeout = null) =>
        new(
            factory,
            new QuotaParser(),
            new FixedTimeProvider(Now),
            requestTimeout ?? TimeSpan.FromSeconds(1));

    private static async Task InitializeAsync(
        CodexAppServerClient client,
        FakeJsonLineConnection connection)
    {
        var startTask = client.StartAsync(CancellationToken.None);
        await CompleteHandshakeAsync(connection);
        await startTask;
    }

    private static async Task CompleteHandshakeAsync(FakeJsonLineConnection connection)
    {
        using var initialize = await ReadMessageAsync(connection);
        var requestId = initialize.RootElement.GetProperty("id").GetInt64();
        connection.SendIncoming($"{{\"id\":{requestId},\"result\":{{}}}}");
        using var initialized = await ReadMessageAsync(connection);
        Assert.Equal("initialized", initialized.RootElement.GetProperty("method").GetString());
    }

    private static async Task<QuotaSnapshot> CompleteReadAsync(
        CodexAppServerClient client,
        FakeJsonLineConnection connection,
        string? result = null)
    {
        var readTask = client.ReadAsync(CancellationToken.None);
        using var request = await ReadMessageAsync(connection);
        var requestId = request.RootElement.GetProperty("id").GetInt64();
        connection.SendIncoming(
            $"{{\"id\":{requestId},\"result\":{result ?? FullRateLimitsResult}}}");
        return await readTask;
    }

    private static async Task<JsonDocument> ReadMessageAsync(
        FakeJsonLineConnection connection) =>
        JsonDocument.Parse(await connection.ReadOutgoingAsync());

    private const string FullRateLimitsResult = """
    {
      "rateLimits": {
        "limitId": "codex",
        "limitName": null,
        "primary": {
          "usedPercent": 4,
          "windowDurationMins": 10080,
          "resetsAt": 1784509505
        },
        "secondary": null,
        "credits": {
          "hasCredits": false,
          "unlimited": false,
          "balance": "0"
        },
        "individualLimit": null,
        "planType": "prolite",
        "rateLimitReachedType": null
      },
      "rateLimitsByLimitId": {
        "codex": {
          "limitId": "codex",
          "limitName": null,
          "primary": {
            "usedPercent": 4,
            "windowDurationMins": 10080,
            "resetsAt": 1784509505
          },
          "secondary": null,
          "credits": {
            "hasCredits": false,
            "unlimited": false,
            "balance": "0"
          },
          "individualLimit": null,
          "planType": "prolite",
          "rateLimitReachedType": null
        }
      },
      "rateLimitResetCredits": {
        "availableCount": 0,
        "credits": []
      }
    }
    """;

    private const string PlusRateLimitsResult = """
    {
      "rateLimitsByLimitId": {
        "codex": {
          "limitId": "codex",
          "primary": {
            "usedPercent": 12,
            "windowDurationMins": 300,
            "resetsAt": 1784509505
          },
          "secondary": {
            "usedPercent": 34,
            "windowDurationMins": 10080,
            "resetsAt": 1785114305
          },
          "planType": "plus"
        }
      }
    }
    """;

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeJsonLineConnection : IJsonLineConnection
    {
        private readonly Channel<string> _outgoing = Channel.CreateUnbounded<string>();

        public event EventHandler<string>? LineReceived;
        public event EventHandler? Closed;
        public int StartCount { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            StartCount++;
            return Task.CompletedTask;
        }

        public Task WriteLineAsync(string line, CancellationToken cancellationToken) =>
            _outgoing.Writer.WriteAsync(line, cancellationToken).AsTask();

        public Task<string> ReadOutgoingAsync() =>
            _outgoing.Reader.ReadAsync().AsTask();

        public void SendIncoming(string line) => LineReceived?.Invoke(this, line);

        public void Close() => Closed?.Invoke(this, EventArgs.Empty);

        public ValueTask DisposeAsync()
        {
            _outgoing.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }
}
