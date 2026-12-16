namespace Proton.Drive.Sdk.Sync.Client.Authentication;

/// <summary>
/// Holds the current session. The session is used for authorizing API requests.
/// It is persisted as soon as it becomes authenticated, so that it can be ended later.
/// It is used while signing in, when only the sign-in steps send API requests, as the services using the API
/// wait for the session to start. So reading the session and setting its changed copy does not lose tokens
/// refreshed by other requests.
/// </summary>
internal interface ISessionStore
{
    Session? GetSession();
    void SetSession(Session? session);
}
