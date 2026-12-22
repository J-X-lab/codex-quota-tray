namespace CodexQuota.Codex;

public sealed record AccountLoginResult(bool Succeeded, string? Error);

public sealed record AccountLoginSession(
    string LoginId,
    Uri AuthorizationUri,
    Task<AccountLoginResult> Completion);

public interface IAccountAuthSource
{
    Task<AccountLoginSession> StartChatGptLoginAsync(
        CancellationToken cancellationToken);

    Task CancelLoginAsync(
        string loginId,
        CancellationToken cancellationToken);
}
