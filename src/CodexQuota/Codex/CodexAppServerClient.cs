using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CodexQuota.Domain;

namespace CodexQuota.Codex;

public sealed class CodexAppServerClient : IQuotaSource, IAccountUsageSource, IAccountAuthSource
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    private readonly Func<IJsonLineConnection> _connectionFactory;
    private readonly QuotaParser _parser;
    private readonly AccountUsageParser _usageParser;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _requestTimeout;
    private readonly SemaphoreSlim _connectionGate = new(1, 1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<AccountLoginResult>>
        _pendingLogins = new(StringComparer.Ordinal);
    private readonly object _stateGate = new();
    private IJsonLineConnection? _connection;
    private QuotaSnapshot? _currentSnapshot;
    private long _nextRequestId = -1;
    private bool _initialized;
    private bool _disposed;

    public CodexAppServerClient(
        Func<IJsonLineConnection> connectionFactory,
        QuotaParser parser,
        TimeProvider timeProvider,
        TimeSpan? requestTimeout = null,
        AccountUsageParser? usageParser = null)
    {
        _connectionFactory = connectionFactory;
        _parser = parser;
        _usageParser = usageParser ?? new AccountUsageParser();
        _timeProvider = timeProvider;
        _requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(10);
    }

    public event EventHandler<QuotaSnapshot>? QuotaUpdated;

    public Task StartAsync(CancellationToken cancellationToken) =>
        EnsureConnectedAsync(cancellationToken);

    public async Task<QuotaSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
        var result = await SendRequestAsync(
                "account/rateLimits/read",
                parameters: null,
                cancellationToken)
            .ConfigureAwait(false);
        var snapshot = _parser.ParseReadResult(result, _timeProvider.GetUtcNow());
        lock (_stateGate)
        {
            _currentSnapshot = snapshot;
        }

        return snapshot;
    }

    public async Task<AccountUsageHistory> ReadUsageAsync(
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
        var result = await SendRequestAsync(
                "account/usage/read",
                parameters: null,
                cancellationToken)
            .ConfigureAwait(false);
        return _usageParser.Parse(result);
    }

    public async Task<string> ReadAccountKeyAsync(
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
        var result = await SendRequestAsync(
                "account/read",
                new { refreshToken = false },
                cancellationToken)
            .ConfigureAwait(false);
        var identity = BuildAccountIdentity(result);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
        return Convert.ToHexString(hash)[..16];
    }

    public async Task<AccountLoginSession> StartChatGptLoginAsync(
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
        var result = await SendRequestAsync(
                "account/login/start",
                new
                {
                    type = "chatgpt",
                    appBrand = "codex",
                    codexStreamlinedLogin = true,
                    useHostedLoginSuccessPage = true
                },
                cancellationToken)
            .ConfigureAwait(false);
        var loginId = GetRequiredString(result, "loginId");
        var authUrl = GetRequiredString(result, "authUrl");
        if (!Uri.TryCreate(authUrl, UriKind.Absolute, out var authorizationUri) ||
            authorizationUri.Scheme is not ("http" or "https"))
        {
            throw new InvalidDataException(
                "Codex app-server returned an invalid login URL.");
        }

        var completion = new TaskCompletionSource<AccountLoginResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pendingLogins.TryAdd(loginId, completion))
        {
            throw new InvalidOperationException(
                $"A Codex login with ID {loginId} is already pending.");
        }

        return new AccountLoginSession(loginId, authorizationUri, completion.Task);
    }

    public async Task CancelLoginAsync(
        string loginId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loginId);
        ObjectDisposedException.ThrowIf(_disposed, this);
        try
        {
            await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
            await SendRequestAsync(
                    "account/login/cancel",
                    new { loginId },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            if (_pendingLogins.TryRemove(loginId, out var completion))
            {
                completion.TrySetResult(new AccountLoginResult(false, "登录已取消"));
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        FailPending(new ObjectDisposedException(nameof(CodexAppServerClient)));
        await _connectionGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await ResetConnectionAsync().ConfigureAwait(false);
        }
        finally
        {
            _connectionGate.Release();
            _connectionGate.Dispose();
        }
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Volatile.Read(ref _initialized))
        {
            return;
        }

        await _connectionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            await ResetConnectionAsync().ConfigureAwait(false);
            var connection = _connectionFactory();
            connection.LineReceived += OnLineReceived;
            connection.Closed += OnConnectionClosed;
            _connection = connection;

            try
            {
                await connection.StartAsync(cancellationToken).ConfigureAwait(false);
                await SendRequestAsync(
                        "initialize",
                        new
                        {
                            clientInfo = new
                            {
                                name = "codex_quota_tray",
                                title = "Codex Quota Tray",
                                version = "1.0.0"
                            }
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
                await SendNotificationAsync("initialized", new { }, cancellationToken)
                    .ConfigureAwait(false);
                Volatile.Write(ref _initialized, true);
            }
            catch
            {
                await ResetConnectionAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _connectionGate.Release();
        }
    }

    private async Task<JsonElement> SendRequestAsync(
        string method,
        object? parameters,
        CancellationToken cancellationToken)
    {
        var connection = _connection ?? throw new IOException(
            "Codex app-server is not connected.");
        var requestId = Interlocked.Increment(ref _nextRequestId);
        var completion = new TaskCompletionSource<JsonElement>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(requestId, completion))
        {
            throw new InvalidOperationException($"Duplicate JSON-RPC request ID {requestId}.");
        }

        try
        {
            var json = JsonSerializer.Serialize(
                new { id = requestId, method, @params = parameters },
                JsonOptions);
            await connection.WriteLineAsync(json, cancellationToken).ConfigureAwait(false);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_requestTimeout);
            try
            {
                return await completion.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"Codex app-server did not respond to {method} within {_requestTimeout}.");
            }
        }
        finally
        {
            _pending.TryRemove(requestId, out _);
        }
    }

    private async Task SendNotificationAsync(
        string method,
        object parameters,
        CancellationToken cancellationToken)
    {
        var connection = _connection ?? throw new IOException(
            "Codex app-server is not connected.");
        var json = JsonSerializer.Serialize(new { method, @params = parameters }, JsonOptions);
        await connection.WriteLineAsync(json, cancellationToken).ConfigureAwait(false);
    }

    private void OnLineReceived(object? sender, string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.TryGetProperty("id", out var idElement) &&
                idElement.TryGetInt64(out var requestId) &&
                _pending.TryRemove(requestId, out var completion))
            {
                if (root.TryGetProperty("error", out var error))
                {
                    completion.TrySetException(new InvalidOperationException(
                        $"Codex app-server returned an error: {error.GetRawText()}"));
                }
                else if (root.TryGetProperty("result", out var result))
                {
                    completion.TrySetResult(result.Clone());
                }
                else
                {
                    completion.TrySetException(new InvalidDataException(
                        "Codex app-server response contains neither result nor error."));
                }

                return;
            }

            if (!root.TryGetProperty("method", out var methodElement) ||
                !root.TryGetProperty("params", out var parameters))
            {
                return;
            }

            var method = methodElement.GetString();
            if (method == "account/login/completed")
            {
                CompleteLogin(parameters);
                return;
            }

            if (method != "account/rateLimits/updated")
            {
                return;
            }

            QuotaSnapshot? updated = null;
            lock (_stateGate)
            {
                if (_currentSnapshot is not null)
                {
                    updated = _parser.MergeUpdate(
                        _currentSnapshot,
                        parameters,
                        _timeProvider.GetUtcNow());
                    _currentSnapshot = updated;
                }
            }

            if (updated is not null)
            {
                QuotaUpdated?.Invoke(this, updated);
            }
        }
        catch (JsonException)
        {
        }
    }

    private void OnConnectionClosed(object? sender, EventArgs eventArgs)
    {
        if (!ReferenceEquals(sender, _connection))
        {
            return;
        }

        Volatile.Write(ref _initialized, false);
        FailPending(new IOException("Codex app-server connection closed."));
    }

    private void FailPending(Exception error)
    {
        foreach (var pair in _pending.ToArray())
        {
            if (_pending.TryRemove(pair.Key, out var completion))
            {
                completion.TrySetException(error);
            }
        }

        foreach (var pair in _pendingLogins.ToArray())
        {
            if (_pendingLogins.TryRemove(pair.Key, out var completion))
            {
                completion.TrySetException(error);
            }
        }
    }

    private void CompleteLogin(JsonElement parameters)
    {
        var loginId = parameters.TryGetProperty("loginId", out var loginIdElement) &&
                      loginIdElement.ValueKind == JsonValueKind.String
            ? loginIdElement.GetString()
            : null;
        TaskCompletionSource<AccountLoginResult>? completion = null;
        if (!string.IsNullOrEmpty(loginId))
        {
            _pendingLogins.TryRemove(loginId, out completion);
        }
        else if (_pendingLogins.Count == 1)
        {
            var pending = _pendingLogins.First();
            _pendingLogins.TryRemove(pending.Key, out completion);
        }

        if (completion is null)
        {
            return;
        }

        var succeeded = parameters.TryGetProperty("success", out var successElement) &&
                        successElement.ValueKind is JsonValueKind.True;
        var error = parameters.TryGetProperty("error", out var errorElement) &&
                    errorElement.ValueKind == JsonValueKind.String
            ? errorElement.GetString()
            : null;
        completion.TrySetResult(new AccountLoginResult(succeeded, error));
    }

    private static string GetRequiredString(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var property) &&
            property.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(property.GetString()))
        {
            return property.GetString()!;
        }

        throw new InvalidDataException(
            $"Codex app-server response is missing {propertyName}.");
    }

    private static string BuildAccountIdentity(JsonElement result)
    {
        if (!result.TryGetProperty("account", out var account) ||
            account.ValueKind != JsonValueKind.Object)
        {
            return "signed-out";
        }

        var type = account.TryGetProperty("type", out var typeElement)
            ? typeElement.GetString() ?? "unknown"
            : "unknown";
        var email = account.TryGetProperty("email", out var emailElement) &&
                    emailElement.ValueKind == JsonValueKind.String
            ? emailElement.GetString()?.Trim().ToLowerInvariant()
            : null;
        var plan = account.TryGetProperty("planType", out var planElement)
            ? planElement.GetString()
            : null;
        return $"{type}|{email ?? plan ?? "default"}";
    }

    private async Task ResetConnectionAsync()
    {
        Volatile.Write(ref _initialized, false);
        var connection = _connection;
        _connection = null;
        if (connection is null)
        {
            return;
        }

        connection.LineReceived -= OnLineReceived;
        connection.Closed -= OnConnectionClosed;
        await connection.DisposeAsync().ConfigureAwait(false);
    }
}
