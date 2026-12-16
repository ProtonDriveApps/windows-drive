namespace Proton.Drive.Sdk.Sync.Client.Authentication.WebSignIn;

public enum WebSignInCheckStatus
{
    /// <summary>
    /// The user has not signed in on the web page yet, or the check failed transiently. The attempt goes on.
    /// </summary>
    NotSignedInYet,

    /// <summary>
    /// The forked session has been received and set; the user's keys are not unlocked yet (<c>Session.IsDataUnlockingPending</c>).
    /// <see cref="IWebSignInService.CompleteAsync"/> unlocks them and finishes signing in.
    /// </summary>
    Retrieved,

    /// <summary>
    /// The check failed in a way that ends the attempt, and the attempt has been ended;
    /// or no attempt was waiting for its forked session, and nothing was sent or changed.
    /// </summary>
    Failed,
}
