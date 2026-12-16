using Proton.Drive.Shared.Client;

namespace Proton.Drive.Sdk.Sync.Shared.Authentication;

public sealed class SessionState
{
    public static SessionState None { get; } = new();

    public SessionStatus Status { get; init; }
    public SigningInStatus SigningInStatus { get; init; }
    public MultiFactorAuthenticationMethods MultiFactorAuthenticationMethods { get; init; }
    public bool IsFido2Available { get; init; }

    /// <summary>
    /// Whether web sign-in is available. Set in every state, including <see cref="SessionStatus.SignedOut"/>,
    /// so that a client can decide whether to offer it.
    /// </summary>
    public bool IsWebSignInAvailable { get; init; }

    /// <summary>
    /// The sign-in URL the user opens in the browser, set only in the state
    /// <see cref="SessionStatus.SigningIn"/>/<see cref="SigningInStatus.WaitingForWebSignIn"/>.
    /// It carries the key the web page encrypts the key passphrase with, so it is secret: it is never logged,
    /// nor serialized into logs or error reports.
    /// </summary>
    public Uri? WebSignInUrl { get; init; }

    public bool IsFirstSessionStart { get; init; }
    public IReadOnlyCollection<string> Scopes { get; init; } = [];
    public ApiResponse Response { get; init; } = ApiResponse.Success;
    public string? UserId { get; init; }
    public string? Username { get; init; }
    public string? UserEmailAddress { get; init; }
}
