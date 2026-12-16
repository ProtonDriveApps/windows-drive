namespace Proton.Drive.Sdk.Sync.Shared.Authentication;

public enum SessionStatus
{
    /// <summary>
    /// The persisted session has not been checked yet. Initial status, never reported
    /// </summary>
    None,

    /// <summary>
    /// No session is started and the user is not signing in
    /// </summary>
    SignedOut,

    /// <summary>
    /// Validating the loaded session
    /// </summary>
    Starting,

    /// <summary>
    /// Interactively signing in
    /// </summary>
    SigningIn,

    /// <summary>
    /// User session has been successfully started
    /// </summary>
    Started,

    /// <summary>
    /// User session or an attempt to start user session is ending
    /// </summary>
    Ending,

    /// <summary>
    /// Validating the loaded session failed without the session being ended
    /// </summary>
    Failed,
}
