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
    public async Task OnlyAccountNotificationsTriggerIdentityReset()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        var notifications = new List<bool>();
        client.AccountChanged += notifications.Add;
        await InitializeAsync(client, connection);
        Assert.Empty(notifications);
        connection.SendIncoming("""{"method":"account/updated","params":{"authMode":"chatgpt"}}""");
        connection.SendIncoming("""{"method":"account/updated","params":{"authMode":null}}""");
        Assert.Equal([true, false], notifications);
    }

    [Fact]
    public async Task StartAsync_SendsInitializeThenInitialized()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);

        var startTask = client.StartAsync(CancellationToken.None);
        var initialize = await ReadMessageAsync(connection);
        Assert.Equal("initialize", initialize.RootElement.GetProperty("method").GetString());
        Assert.Equal(0, initialize.RootElement.GetProperty("id").GetInt64());
        Assert.Equal(typeof(CodexAppServerClient).Assembly.GetName().Version!.ToString(3),
            initialize.RootElement.GetProperty("params").GetProperty("clientInfo")
                .GetProperty("version").GetString());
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
    public async Task InvalidAndUnrelatedNotificationsDoNotRaiseEventsOrInterruptSubsequentUpdates()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);
        await CompleteReadAsync(client, connection);
        var observed = new List<QuotaSnapshot>();
        client.QuotaUpdated += (_, snapshot) => observed.Add(snapshot);

        connection.SendIncoming("[]");
        connection.SendIncoming("""{"id":"invalid","result":{}}""");
        connection.SendIncoming("""{"method":{},"params":{}}""");
        connection.SendIncoming("""{"method":"account/login/completed","params":null}""");
        connection.SendIncoming("""{"method":"account/rateLimits/updated","params":[] }""");
        connection.SendIncoming("""
        {"method":"account/rateLimits/updated","params":{"rateLimits":{"limitId":"spark","primary":{"usedPercent":82}}}}
        """);
        connection.SendIncoming("""
        {"method":"account/rateLimits/updated","params":{"rateLimits":{"primary":{"usedPercent":4}}}}
        """);
        connection.SendIncoming("""
        {"method":"account/rateLimits/updated","params":{"rateLimits":{"primary":{"usedPercent":15}}}}
        """);

        Assert.Equal(15, Assert.Single(observed).UsedPercent);
    }

    [Fact]
    public async Task ServerErrorsDoNotExposeRawAccountData()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);
        var read = client.ReadAsync(CancellationToken.None);
        using var request = await ReadMessageAsync(connection);
        var id = request.RootElement.GetProperty("id").GetInt64();
        connection.SendIncoming($$"""
        { "id": {{id}}, "error":{"code":-32603,"message":"secret-id@example.com"} }
        """);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => read);
        Assert.DoesNotContain("secret-id", error.Message);
    }

    [Fact]
    public async Task AuthChange_DropsOldSnapshotAndRejectsLateReadBeforeAnyMerge()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);
        await CompleteReadAsync(client, connection, FullRateLimitsResult);
        var observed = new List<QuotaSnapshot>();
        client.QuotaUpdated += (_, snapshot) => observed.Add(snapshot);

        var late = client.ReadAsync(CancellationToken.None);
        using var request = await ReadMessageAsync(connection);
        var id = request.RootElement.GetProperty("id").GetInt64();
        connection.SendIncoming("""{"method":"account/updated","params":{"authMode":"chatgpt"}}""");
        connection.SendIncoming($"{{\"id\":{id},\"result\":{FullRateLimitsResult}}}");
        await Assert.ThrowsAsync<InvalidDataException>(() => late);
        const string partial = """
        {"method":"account/rateLimits/updated","params":{"rateLimits":{"primary":{"usedPercent":39}}}}
        """;
        connection.SendIncoming(partial);
        Assert.Empty(observed);

        await CompleteReadAsync(client, connection, PlusRateLimitsResult);
        connection.SendIncoming(partial);
        Assert.Equal("Plus", Assert.Single(observed).Benefits?.PlanName);
    }

    [Fact]
    public async Task AuthChange_RejectsLateIdentityAndUsageResponses()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);

        var key = client.ReadAccountKeyAsync(CancellationToken.None);
        using var keyRequest = await ReadMessageAsync(connection);
        var keyId = keyRequest.RootElement.GetProperty("id").GetInt64();
        var usage = client.ReadUsageAsync(CancellationToken.None);
        using var usageRequest = await ReadMessageAsync(connection);
        var usageId = usageRequest.RootElement.GetProperty("id").GetInt64();

        connection.SendIncoming("""{"method":"account/updated","params":{"authMode":null}}""");
        connection.SendIncoming("{\"id\":" + keyId + ",\"result\":{\"account\":{\"type\":\"chatgpt\"}}}");
        connection.SendIncoming("{\"id\":" + usageId + ",\"result\":{\"summary\":{\"lifetimeTokens\":23}}}");
        await Assert.ThrowsAsync<InvalidDataException>(() => key);
        await Assert.ThrowsAsync<InvalidDataException>(() => usage);
    }

    [Fact]
    public async Task AuthChange_RejectsLateSignedOutIdentity()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);
        var identity = ((IAccountSessionSource)client).ReadIdentityAsync(CancellationToken.None);
        using var request = await ReadMessageAsync(connection);
        var id = request.RootElement.GetProperty("id").GetInt64();

        connection.SendIncoming("""{"method":"account/updated","params":{"authMode":"chatgpt"}}""");
        connection.SendIncoming("{\"id\":" + id + ",\"result\":{\"account\":null}}");
        await Assert.ThrowsAsync<InvalidDataException>(() => identity);
    }

    [Fact]
    public async Task InvalidLoginNotificationsAreIgnoredAndFailureMessagesAreRedacted()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);
        var start = client.StartChatGptLoginAsync(CancellationToken.None);
        using var request = await ReadMessageAsync(connection);
        var id = request.RootElement.GetProperty("id").GetInt64();
        connection.SendIncoming($$"""
        { "id":{{id}}, "result":{"loginId":"demo","authUrl":"https://auth.openai.com"} }
        """);
        var login = await start;
        connection.SendIncoming("""{"method":"account/login/completed","params":{"loginId":"demo"}}""");
        connection.SendIncoming("""{"method":"account/login/completed","params":{"loginId":123,"success":true}}""");
        connection.SendIncoming("""{"method":"account/login/completed","params":{"loginId":"wrong","success":true}}""");
        Assert.False(login.Completion.IsCompleted);
        connection.SendIncoming("""
        {"method":"account/login/completed","params":{"loginId":null,"success":false,"error":"sensitive-details"}}
        """);
        var result = await login.Completion.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.False(result.Succeeded);
        Assert.NotNull(result.Error);
        Assert.DoesNotContain("sensitive-details", result.Error);
    }

    [Fact]
    public async Task InvalidEnvelopesAreIgnoredUntilAValidNotification()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);
        await CompleteReadAsync(client, connection);
        var observed = new List<QuotaSnapshot>();
        client.QuotaUpdated += (_, snapshot) => observed.Add(snapshot);
        connection.SendIncoming("{");
        connection.SendIncoming("""{"method":"\ud800","params":{}}""");
        connection.SendIncoming("""
        {"method":"account/rateLimits/updated","params":{"rateLimits":{"limitId":"\ud800","primary":{"usedPercent":22}}}}
        """);
        connection.SendIncoming("""{"method":"account/unknown","params":{}}""");
        connection.SendIncoming("""
        {"id":999,"method":"account/rateLimits/updated","params":{"rateLimits":{"primary":{"usedPercent":99}}}}
        """);
        connection.SendIncoming("""
        {"method":"account/rateLimits/updated","params":{"rateLimits":{"primary":{"usedPercent":12}}}}
        """);
        Assert.Equal(12, Assert.Single(observed).UsedPercent);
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
    public async Task ReadAsync_KeepsOnlyConfirmedVoucherExpiryAcrossIncompleteReads()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);
        Task<QuotaSnapshot> Read(string? account, int count, int? hours = null) =>
            CompleteReadAsync(client, connection, JsonSerializer.Serialize(new
            {
                accountId = account,
                rateLimits = new
                {
                    primary = new { usedPercent = hours.HasValue ? 20 : 23 },
                    planType = hours.HasValue ? "plus" : null
                },
                rateLimitResetCredits = new
                {
                    availableCount = count,
                    credits = hours is int h
                        ? new[] { new { status = "available", expiresAt = Now.AddHours(h).ToUnixTimeSeconds() } }
                        : null
                }
            }));

        Assert.Null((await Read("A", 1)).Benefits!.NextResetExpiry);
        await Read("A", 1, 4);
        var partial = await Read("A", 1);
        Assert.Equal(23, partial.UsedPercent);
        Assert.Equal(new QuotaBenefits(null, null, 1, Now.AddHours(4)), partial.Benefits);
        Assert.Equal(Now.AddHours(4), (await Read("A", 1)).Benefits!.NextResetExpiry);
        Assert.Equal(Now.AddHours(6), (await Read("A", 1, 6)).Benefits!.NextResetExpiry);
        Assert.Null((await Read("A", 2)).Benefits!.NextResetExpiry);
        await Read("A", 1, 4);
        Assert.Null((await Read("B", 1)).Benefits!.NextResetExpiry);
        await Read("B", 1, 4);
        Assert.Null((await Read(null, 1)).Benefits!.NextResetExpiry);
        await Read("B", 1, 4);
        connection.SendIncoming("""{"method":"account/updated","params":{"authMode":"chatgpt"}}""");
        Assert.Null((await Read("B", 1)).Benefits!.NextResetExpiry);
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
    public async Task StartAsync_CloseDuringInitializedWriteDoesNotResurrectDeadConnection()
    {
        var first = new FakeJsonLineConnection();
        var second = new FakeJsonLineConnection();
        first.OnWrite = line =>
        {
            if (line.Contains("\"initialized\"", StringComparison.Ordinal)) first.Close();
            return Task.CompletedTask;
        };
        var connections = new Queue<IJsonLineConnection>([first, second]);
        await using var client = CreateClient(connections.Dequeue);

        await Assert.ThrowsAsync<IOException>(() => InitializeAsync(client, first));
        await InitializeAsync(client, second).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(96, (await CompleteReadAsync(client, second)).RemainingPercent);
    }

    [Fact]
    public async Task RealLogoutDuringHandshakeIsNotMistakenForConnectionLoss()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        var events = new List<bool>();
        client.AccountChanged += events.Add;
        connection.OnWrite = line =>
        {
            if (line.Contains("\"initialized\"", StringComparison.Ordinal))
                connection.SendIncoming("""{"method":"account/updated","params":{"authMode":null}}""");
            return Task.CompletedTask;
        };

        await InitializeAsync(client, connection);
        Assert.False(Assert.Single(events));
        var read = ((IAccountSessionSource)client).ReadIdentityAsync(CancellationToken.None);
        using var request = await ReadMessageAsync(connection);
        var id = request.RootElement.GetProperty("id").GetInt64();
        connection.SendIncoming("{\"id\":" + id + ",\"result\":{\"account\":null}}");
        Assert.Null((await read).Key);
    }

    [Fact]
    public async Task FailedWriteWithoutClosedEventFailsOtherPendingRequestsAndReconnects()
    {
        var first = new FakeJsonLineConnection();
        var second = new FakeJsonLineConnection();
        var connections = new Queue<IJsonLineConnection>([first, second]);
        await using var client = CreateClient(connections.Dequeue);
        await InitializeAsync(client, first);
        var waiting = client.ReadUsageAsync(CancellationToken.None);
        await first.ReadOutgoingAsync();
        first.OnWrite = _ => Task.FromException(new IOException("Transport closed."));

        await Assert.ThrowsAsync<IOException>(() => client.ReadAsync(CancellationToken.None));
        await Assert.ThrowsAsync<IOException>(() => waiting);
        await InitializeAsync(client, second).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(96, (await CompleteReadAsync(client, second)).RemainingPercent);
    }

    [Fact]
    public async Task ClosedConnectionCannotSendLateAccountOrQuotaNotifications()
    {
        var connection = new FakeJsonLineConnection();
        await using var client = CreateClient(() => connection);
        await InitializeAsync(client, connection);
        await CompleteReadAsync(client, connection);
        var updates = 0;
        client.AccountChanged += _ => updates++;
        client.QuotaUpdated += (_, _) => updates++;

        connection.Close();
        connection.SendIncoming("""
        {"method":"account/rateLimits/updated","params":{"rateLimits":{"primary":{"usedPercent":58}}}}
        """);
        connection.SendIncoming("""{"method":"account/updated","params":{"authMode":null}}""");
        Assert.Equal(0, updates);
    }

    [Fact]
    public async Task DelayedWriteFailureFromPreviousConnectionDoesNotFailNewRequests()
    {
        var first = new FakeJsonLineConnection();
        var second = new FakeJsonLineConnection();
        var connections = new Queue<IJsonLineConnection>([first, second]);
        await using var client = CreateClient(connections.Dequeue);
        await InitializeAsync(client, first);
        var delayedWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first.OnWrite = _ => delayedWrite.Task;
        var staleCallbacks = first.CaptureCallbacks();
        var accountEvents = 0;
        client.AccountChanged += _ => accountEvents++;
        var old = client.ReadAsync(CancellationToken.None);
        await first.ReadOutgoingAsync();
        first.Close();
        await InitializeAsync(client, second);
        var current = client.ReadAsync(CancellationToken.None);
        using var request = await ReadMessageAsync(second);
        var id = request.RootElement.GetProperty("id").GetInt64();

        staleCallbacks();
        delayedWrite.SetException(new IOException("Previous transport closed."));
        await Assert.ThrowsAsync<IOException>(() => old);
        second.SendIncoming($"{{\"id\":{id},\"result\":{FullRateLimitsResult}}}");
        Assert.Equal(96, (await current).RemainingPercent);
        Assert.Equal(0, accountEvents);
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
        public Func<string, Task>? OnWrite { get; set; }
        public int StartCount { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            StartCount++;
            return Task.CompletedTask;
        }

        public async Task WriteLineAsync(string line, CancellationToken cancellationToken)
        {
            await _outgoing.Writer.WriteAsync(line, cancellationToken);
            if (OnWrite is not null) await OnWrite(line);
        }

        public Task<string> ReadOutgoingAsync() =>
            _outgoing.Reader.ReadAsync().AsTask();

        public void SendIncoming(string line) => LineReceived?.Invoke(this, line);

        public void Close() => Closed?.Invoke(this, EventArgs.Empty);

        public Action CaptureCallbacks()
        {
            var closed = Closed;
            var received = LineReceived;
            return () =>
            {
                closed?.Invoke(this, EventArgs.Empty);
                received?.Invoke(this, """{"method":"account/updated","params":{"authMode":null}}""");
            };
        }

        public ValueTask DisposeAsync()
        {
            _outgoing.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }
}
