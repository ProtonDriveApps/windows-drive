using Proton.Drive.Shared.Client;

namespace Proton.Drive.Sdk.Sync.Client.Authentication;

/// <summary>
/// Provides the session for authorizing API requests.
/// </summary>
internal interface ISessionProvider
{
    Task<(Session Session, Func<CancellationToken, Task<Session?>> GetRefreshedSessionAsync)?> GetSessionAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Ends the session implicitly, when the API has rejected it.
    /// </summary>
    void HandleSessionEndedImplicitly(string sessionId, ApiResponse apiResponse);
}
