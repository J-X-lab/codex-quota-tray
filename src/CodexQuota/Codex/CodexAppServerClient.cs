using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CodexQuota.Domain;

namespace CodexQuota.Codex;

public sealed class CodexAppServerClient : IQuotaSource, IAccountUsageSource, IAccountAuthSource, IAccountSessionSource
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
    private Connection? _connection;
    private QuotaSnapshot? _currentSnapshot;
    private int _accountGeneration;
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
    public event Action<bool>? AccountChanged;

    public Task StartAsync(CancellationToken cancellationToken) =>
        EnsureConnectedAsync(cancellationToken);

    public async Task<QuotaSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
        var generation = Volatile.Read(ref _accountGeneration);
        var result = await SendRequestAsync(
                "account/rateLimits/read",
                parameters: null,
                cancellationToken)
            .ConfigureAwait(false);
        var snapshot = _parser.ParseReadResult(result, _timeProvider.GetUtcNow());
        lock (_stateGate)
        {
            EnsureCurrentAccount(generation);
            _currentSnapshot = snapshot;
        }

        return snapshot;
    }

    public async Task<AccountUsageHistory> ReadUsageAsync(
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
        var generation = Volatile.Read(ref _accountGeneration);
        var result = await SendRequestAsync(
                "account/usage/read",
                parameters: null,
                cancellationToken)
            .ConfigureAwait(false);
        var history = _usageParser.Parse(result);
        EnsureCurrentAccount(generation);
        return history;
    }

    public async Task<string> ReadAccountKeyAsync(
        CancellationToken cancellationToken) =>
        (await ReadIdentityAsync(cancellationToken).ConfigureAwait(false)).Key
            ?? throw new InvalidDataException("Codex account is unavailable.");

    Task<AccountIdentity> IAccountSessionSource.ReadIdentityAsync(CancellationToken token) =>
        ReadIdentityAsync(token);

    private async Task<AccountIdentity> ReadIdentityAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
        var generation = Volatile.Read(ref _accountGeneration);
        var result = await SendRequestAsync(
                "account/read",
                new { refreshToken = false },
                cancellationToken)
            .ConfigureAwait(false);
        var identity = BuildAccountIdentity(result);
        if (identity == "signed-out")
        {
            EnsureCurrentAccount(generation);
            return new(null, null);
        }
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
        var stamp = result.TryGetProperty("workspaceRouting", out var route) &&
            route.ValueKind == JsonValueKind.Object &&
            route.TryGetProperty("chatgptAccountId", out var id) &&
            ProtocolJson.Text(id) is { Length: > 0 } value
            ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..16] : null;
        EnsureCurrentAccount(generation);
        return new(Convert.ToHexString(hash)[..16], stamp);
    }

    public async Task<AccountLoginSession> StartChatGptLoginAsync(
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
        var connection = CurrentConnection();
        var result = await SendRequestAsync(
                "account/login/start",
                new
                {
                    type = "chatgpt",
                    appBrand = "codex",
                    codexStreamlinedLogin = true,
                    useHostedLoginSuccessPage = true
                },
                cancellationToken, connection)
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
        lock (_stateGate)
        {
            EnsureCurrentConnection(connection);
            if (!_pendingLogins.TryAdd(loginId, completion))
            {
                throw new InvalidOperationException("已有同一登录请求正在处理。");
            }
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
        lock (_stateGate)
        {
            if (_disposed) return;
            _disposed = true;
            FailPending(new ObjectDisposedException(nameof(CodexAppServerClient)));
        }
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
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (Volatile.Read(ref _initialized))
            {
                return;
            }

            await ResetConnectionAsync().ConfigureAwait(false);
            var connection = new Connection(this, _connectionFactory());
            lock (_stateGate) _connection = connection;

            try
            {
                await connection.Transport.StartAsync(cancellationToken).ConfigureAwait(false);
                await SendRequestAsync(
                        "initialize",
                        new
                        {
                            clientInfo = new
                            {
                                name = "codex_quota_tray",
                                title = "Codex Quota Tray",
                                version = typeof(CodexAppServerClient).Assembly.GetName().Version!.ToString(3)
                            }
                        },
                        cancellationToken, connection)
                    .ConfigureAwait(false);
                await SendNotificationAsync(connection, "initialized", new { }, cancellationToken)
                    .ConfigureAwait(false);
                lock (_stateGate)
                {
                    EnsureCurrentConnection(connection);
                    Volatile.Write(ref _initialized, true);
                }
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
        CancellationToken cancellationToken,
        Connection? expected = null)
    {
        var connection = expected ?? CurrentConnection();
        var requestId = Interlocked.Increment(ref _nextRequestId);
        var completion = new TaskCompletionSource<JsonElement>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_stateGate)
        {
            EnsureCurrentConnection(connection);
            if (!_pending.TryAdd(requestId, completion))
            {
                throw new InvalidOperationException($"Duplicate JSON-RPC request ID {requestId}.");
            }
        }

        try
        {
            var json = JsonSerializer.Serialize(
                new { id = requestId, method, @params = parameters },
                JsonOptions);
            try
            {
                await connection.Transport.WriteLineAsync(json, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException)
            {
                _pending.TryRemove(requestId, out _);
                OnConnectionClosed(connection);
                throw;
            }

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
        Connection connection,
        string method,
        object parameters,
        CancellationToken cancellationToken)
    {
        lock (_stateGate) EnsureCurrentConnection(connection);
        var json = JsonSerializer.Serialize(new { method, @params = parameters }, JsonOptions);
        await connection.Transport.WriteLineAsync(json, cancellationToken).ConfigureAwait(false);
    }

    private void OnLineReceived(Connection connection, string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            bool? signedIn = null;
            QuotaSnapshot? updated = null;
            lock (_stateGate)
            {
                if (!IsCurrentConnection(connection)) return;
                if (root.TryGetProperty("id", out var idElement))
                {
                    CompleteRequest(root, idElement);
                    return;
                }
                if (!root.TryGetProperty("method", out var methodElement) ||
                    !root.TryGetProperty("params", out var parameters) ||
                    parameters.ValueKind != JsonValueKind.Object)
                {
                    return;
                }
                switch (ProtocolJson.Text(methodElement))
                {
                    case "account/updated" when parameters.TryGetProperty("authMode", out var mode) &&
                        mode.ValueKind is JsonValueKind.String or JsonValueKind.Null:
                        InvalidateAccount();
                        signedIn = mode.ValueKind == JsonValueKind.String;
                        break;
                    case "account/login/completed":
                        CompleteLogin(parameters);
                        break;
                    case "account/rateLimits/updated":
                        updated = HandleQuotaUpdate(parameters);
                        break;
                }
            }

            // Subscribers may synchronously start a new request.
            if (signedIn.HasValue) AccountChanged?.Invoke(signedIn.Value);
            if (updated is not null) QuotaUpdated?.Invoke(this, updated);
        }
        catch (JsonException)
        {
            // Discard this frame without terminating the long-lived response reader.
        }
    }

    private void CompleteRequest(JsonElement root, JsonElement id)
    {
        // Server requests also have IDs, in an independent namespace.
        if (root.TryGetProperty("method", out _) || id.ValueKind != JsonValueKind.Number ||
            !id.TryGetInt64(out var requestId) || !_pending.TryRemove(requestId, out var completion))
        {
            return;
        }

        if (root.TryGetProperty("error", out _))
        {
            completion.TrySetException(new InvalidOperationException(
                "Codex 服务返回错误，请稍后重试。"));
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
    }

    private QuotaSnapshot? HandleQuotaUpdate(JsonElement parameters)
    {
        if (_currentSnapshot is null) return null;
        var updated = _parser.MergeUpdate(_currentSnapshot, parameters, _timeProvider.GetUtcNow());
        if (ReferenceEquals(updated, _currentSnapshot)) return null;
        _currentSnapshot = updated;
        return updated;
    }

    private Connection CurrentConnection()
    {
        lock (_stateGate)
        {
            if (!_initialized || _connection is null)
                throw new IOException("Codex app-server is not connected.");
            return _connection;
        }
    }

    private bool IsCurrentConnection(Connection connection) =>
        !_disposed && !connection.Closed && ReferenceEquals(connection, _connection);

    private void EnsureCurrentConnection(Connection connection)
    {
        if (!IsCurrentConnection(connection))
            throw new IOException("Codex app-server connection closed.");
    }

    private void OnConnectionClosed(Connection connection)
    {
        lock (_stateGate)
        {
            if (!IsCurrentConnection(connection)) return;
            connection.Closed = true;
            Volatile.Write(ref _initialized, false);
            InvalidateAccount();
            FailPending(new IOException("Codex app-server connection closed."));
        }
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
        if (!parameters.TryGetProperty("success", out var success) ||
            success.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return;
        }

        var hasId = parameters.TryGetProperty("loginId", out var loginIdElement);
        var loginId = ProtocolJson.Text(loginIdElement);
        if (hasId && loginIdElement.ValueKind != JsonValueKind.Null && string.IsNullOrWhiteSpace(loginId))
        {
            return;
        }

        TaskCompletionSource<AccountLoginResult>? completion = null;
        if (!string.IsNullOrEmpty(loginId))
        {
            _pendingLogins.TryRemove(loginId, out completion);
        }
        else if (loginId is null && _pendingLogins.ToArray() is [var pending])
        {
            _pendingLogins.TryRemove(pending.Key, out completion);
        }

        if (completion is null)
        {
            return;
        }

        var succeeded = success.GetBoolean();
        if (succeeded)
        {
            InvalidateAccount();
        }

        var error = succeeded ? null : "登录未完成，请重试。";
        completion.TrySetResult(new AccountLoginResult(succeeded, error));
    }

    private void InvalidateAccount()
    {
        ++_accountGeneration;
        _currentSnapshot = null;
    }

    private void EnsureCurrentAccount(int generation)
    {
        if (generation != Volatile.Read(ref _accountGeneration))
        {
            throw new InvalidDataException("Account changed during refresh.");
        }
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
        Connection? connection;
        lock (_stateGate)
        {
            Volatile.Write(ref _initialized, false);
            InvalidateAccount();
            connection = _connection;
            _connection = null;
        }
        if (connection is not null) await connection.DisposeAsync().ConfigureAwait(false);
    }

    // Each handshake owns its callbacks. A late close, read or write failure from an old
    // transport cannot invalidate requests on its replacement, even if the factory reuses it.
    private sealed class Connection : IAsyncDisposable
    {
        private readonly CodexAppServerClient _owner;
        internal IJsonLineConnection Transport { get; }
        internal bool Closed { get; set; }

        internal Connection(CodexAppServerClient owner, IJsonLineConnection transport)
        {
            _owner = owner;
            Transport = transport;
            Transport.LineReceived += OnLine;
            Transport.Closed += OnClosed;
        }

        private void OnLine(object? sender, string line) => _owner.OnLineReceived(this, line);
        private void OnClosed(object? sender, EventArgs args) => _owner.OnConnectionClosed(this);

        public ValueTask DisposeAsync()
        {
            Transport.LineReceived -= OnLine;
            Transport.Closed -= OnClosed;
            return Transport.DisposeAsync();
        }
    }
}
