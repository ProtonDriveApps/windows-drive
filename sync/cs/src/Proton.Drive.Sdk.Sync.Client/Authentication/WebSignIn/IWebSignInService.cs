namespace Proton.Drive.Sdk.Sync.Client.Authentication.WebSignIn;

/// <summary>
/// Web sign-in: the user signs in on the Proton account web page, which forks its session for the app.
/// It holds the web sign-in attempt in progress: its selector, its key and its unauthenticated session.
/// Its members are called only from one thread at a time, the state machine's scheduler, so the attempt needs no lock,
/// except <see cref="IsAvailable"/>, which can be read from any thread.
/// When signing in completes, the session is expected to be started by <see cref="ISessionService.StartSessionAsync"/>.
/// </summary>
public interface IWebSignInService
{
    /// <summary>
    /// Whether the configuration allows web sign-in. It is decided once from the configuration and does not change
    /// while the app runs, so it can be read from any thread.
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Starts a new web sign-in attempt, discarding the one in progress. Ends the current session, or the persisted one
    /// when none is loaded, creates an unauthenticated session, requests a session fork and generates the attempt's key.
    /// </summary>
    /// <returns>The sign-in URL the user opens, which carries the key and is therefore secret, or the failure.</returns>
    /// <exception cref="InvalidOperationException">Web sign-in is not available, see <see cref="IsAvailable"/>. Nothing has been changed.</exception>
    Task<WebSignInStartResult> StartAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Checks once for the forked session of the attempt in progress. Once it is received, cancellation is not observed
    /// until the session is set, as the API has deleted the fork by then.
    /// </summary>
    Task<WebSignInCheckResult> CheckAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Completes signing in with the forked session that a check retrieved: decrypts the key passphrase from the payload
    /// and unlocks the user's keys with it. On failure the forked session is ended.
    /// </summary>
    Task<StartSessionResult> CompleteAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Ends the attempt in progress, if any: discards its selector, zeroes its key, and abandons its unauthenticated session
    /// while it is the current session. A forked session already set is left to be ended as an incomplete sign-in is.
    /// </summary>
    void EndAttempt();
}
