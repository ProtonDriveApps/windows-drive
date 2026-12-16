using Proton.Drive.Shared.Client;

namespace Proton.Drive.Sdk.Sync.Client.Authentication;

public interface ISessionService
{
    public event EventHandler<StartSessionResult>? SessionStarted;
    public event EventHandler<ApiResponse>? SessionEndedImplicitly;

    /// <summary>
    /// Whether a session is held in memory: a loaded one, one being signed in, or one being ended.
    /// </summary>
    bool HasSession { get; }

    /// <summary>
    /// Loads the persisted session, if any, without calling the API. The loaded session is validated when it is started.
    /// The persisted session that has not completed signing in, or is marked as being ended, is not loaded.
    /// It is kept persisted for the first start to end it by <see cref="EndSessionAsync"/>.
    /// </summary>
    void LoadSession();

    Task<StartSessionResult> StartSessionAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Ends the current session, or the persisted one when no session is loaded. Requests made while the session
    /// is being ended share the same run. A failure is logged before the returned task fails with it.
    /// </summary>
    Task EndSessionAsync();

    /// <summary>
    /// Stops ending sessions on the API, for stopping the app. A running end of session gets a grace period to finish,
    /// then is cancelled. From then on, ending a session sends no request: the session stays persisted,
    /// marked as being ended, and is ended on the next start.
    /// </summary>
    /// <returns>A <see cref="Task"/> that completes when no end of session is running.</returns>
    Task StopEndingSessionAsync();
}
