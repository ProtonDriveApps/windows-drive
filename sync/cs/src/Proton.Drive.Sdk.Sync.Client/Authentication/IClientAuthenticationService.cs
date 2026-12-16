using System.Net;
using System.Security;
using Proton.Drive.Shared.Authentication;

namespace Proton.Drive.Sdk.Sync.Client.Authentication;

/// <summary>
/// Interactive sign-in. When the sign-in completes, the session is expected to be started
/// by <see cref="ISessionService.StartSessionAsync"/>.
/// Its members must not be called concurrently, as they share the state of the sign-in in progress,
/// such as the login password held for unlocking the data after the second factor.
/// </summary>
public interface IClientAuthenticationService
{
    /// <summary>
    /// Starts signing in anew. The session left from the previous sign-in, if any, is ended first.
    /// </summary>
    Task<StartSessionResult> AuthenticateWithPasswordAsync(NetworkCredential credential, CancellationToken cancellationToken);
    Task<StartSessionResult> AuthenticateWithTotpAsync(string totp, CancellationToken cancellationToken);
    Task<StartSessionResult> AuthenticateWithFido2Async(Fido2AssertionResult fido2Response, CancellationToken cancellationToken);
    Task<StartSessionResult> UnlockDataAsync(SecureString dataPassword, CancellationToken cancellationToken);

    /// <summary>
    /// Discards the login password held to unlock the data after the second factor, so that it does not stay
    /// in memory once the sign-in that holds it is left: restarted, ended, stopped, or superseded by another sign-in method.
    /// </summary>
    void DiscardHeldPassword();
}
