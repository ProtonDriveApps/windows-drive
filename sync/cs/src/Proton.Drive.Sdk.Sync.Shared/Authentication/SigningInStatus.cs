namespace Proton.Drive.Sdk.Sync.Shared.Authentication;

public enum SigningInStatus
{
    /// <summary>
    /// Not signing in
    /// </summary>
    None,

    /// <summary>
    /// Waiting for the user to sign in. A client offers its sign-in methods in this status, as it does when signed out (<see cref="SessionStatus.SignedOut"/>), and sign-in returns to it after a failed attempt
    /// </summary>
    WaitingForSignIn,

    /// <summary>
    /// Waiting for the second factor (TOTP code or FIDO2 assertion)
    /// </summary>
    WaitingForSecondFactorAuthentication,

    /// <summary>
    /// Waiting for the data password, in two-password mode
    /// </summary>
    WaitingForDataPassword,

    /// <summary>
    /// Waiting for the user to sign in on the Proton account web page, at the sign-in URL the session state carries
    /// </summary>
    WaitingForWebSignIn,

    /// <summary>
    /// A sign-in step or the account setup is running
    /// </summary>
    Authenticating,
}
