using System.Net;
using System.Security;

namespace Proton.Drive.Sdk.Sync.Shared.Authentication;

public interface IAuthenticationService
{
    Task AuthenticateAsync(NetworkCredential credential);
    Task AuthenticateWithTotpAsync(string secondFactor);
    Task AuthenticateWithFido2Async();
    Task FinishTwoPasswordAuthenticationAsync(SecureString secondPassword);

    /// <summary>
    /// Starts signing in on the Proton account web page. It is ignored unless web sign-in is available
    /// (<see cref="SessionState.IsWebSignInAvailable"/>) and the status is <see cref="SessionStatus.SignedOut"/>,
    /// or <see cref="SessionStatus.SigningIn"/> with <see cref="SigningInStatus.WaitingForSignIn"/> or <see cref="SigningInStatus.WaitingForWebSignIn"/>
    /// when it runs. The sign-in URL is reported in the session state only.
    /// </summary>
    /// <returns>A task that completes when the start has run, not when the user has signed in.
    /// It ends as cancelled when ending the session drops the start before it runs.</returns>
    Task StartWebSignInAsync();

    /// <summary>
    /// Asks to check now whether the user has signed in on the web page, for example when the user returns to the app.
    /// It ends the wait for the next check after a short spacing since the previous check ended, or since the sign-in URL was reported.
    /// It is ignored unless a web sign-in attempt waits, which it does from right before the status becomes
    /// <see cref="SessionStatus.SigningIn"/> with <see cref="SigningInStatus.WaitingForWebSignIn"/> until the attempt ends.
    /// It does not switch the app to online mode.
    /// </summary>
    void CheckWebSignInNow();

    Task CancelAuthenticationAsync();
    void RestartAuthentication();
}
