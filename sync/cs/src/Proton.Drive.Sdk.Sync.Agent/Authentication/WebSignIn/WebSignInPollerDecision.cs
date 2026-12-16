namespace Proton.Drive.Sdk.Sync.Agent.Authentication.WebSignIn;

/// <summary>
/// What a check for the forked session tells the <see cref="WebSignInPoller"/> to do next.
/// </summary>
internal enum WebSignInPollerDecision
{
    /// <summary>
    /// The user has not signed in yet, or the check failed transiently: check again after the interval.
    /// </summary>
    KeepWaiting,

    /// <summary>
    /// The attempt has ended, or a scheduled operation has taken it over: stop waiting.
    /// </summary>
    Stop,
}
