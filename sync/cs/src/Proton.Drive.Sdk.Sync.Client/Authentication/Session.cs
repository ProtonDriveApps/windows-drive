using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Proton.Drive.Sdk.Sync.Client.Authentication.Contracts;

namespace Proton.Drive.Sdk.Sync.Client.Authentication;

internal sealed record Session
{
    public string Id { get; init; } = string.Empty;
    public string AccessToken { get; init; } = string.Empty;
    public string RefreshToken { get; init; } = string.Empty;
    public IImmutableList<string> Scopes { get; init; } = ImmutableList<string>.Empty;
    public bool MultiFactorEnabled { get; init; }
    public PasswordMode PasswordMode { get; init; }
    public string? UserId { get; init; }
    public string? Username { get; init; }
    public string? UserEmailAddress { get; init; }

    /// <summary>
    /// Signing in has not yet confirmed that the key passphrases unlock the data.
    /// The calculated key passphrases are persisted before being confirmed, so they do not prove the data is unlocked.
    /// Sessions persisted by earlier versions have completed signing in, which is the default.
    /// </summary>
    public bool IsDataUnlockingPending { get; init; }

    /// <summary>
    /// The session is being ended, so it is provided only to the request ending it,
    /// and the API rejecting it meanwhile does not end it implicitly.
    /// It is persisted, so that the session whose ending has not completed is ended later instead of being started.
    /// Sessions persisted by earlier versions are not being ended, which is the default.
    /// </summary>
    public bool IsEnding { get; init; }

    [JsonIgnore]
    public Contracts.MultiFactorAuthenticationParameters? MultiFactor { get; init; }

    /// <summary>
    /// Authenticated session must be ended explicitly, unauthenticated session can be abandoned.
    /// Unauthenticated session has no scopes.
    /// </summary>
    [JsonIgnore]
    public bool IsAuthenticated => Scopes.Count > 0;

    [JsonIgnore]
    public bool IsSecondFactorAuthenticationPending => MultiFactorEnabled && !Scopes.Contains("full");
}
