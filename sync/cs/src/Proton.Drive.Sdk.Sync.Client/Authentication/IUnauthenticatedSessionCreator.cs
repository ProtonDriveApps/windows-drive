using Proton.Drive.Sdk.Sync.Client.Authentication.Contracts;

namespace Proton.Drive.Sdk.Sync.Client.Authentication;

/// <summary>
/// Begins signing in, whichever the sign-in method.
/// </summary>
internal interface IUnauthenticatedSessionCreator
{
    /// <summary>
    /// Ends the current session, or the persisted one when none is loaded, and creates the unauthenticated session
    /// that authorizes the sign-in requests. The unauthenticated session is set only when the response succeeded.
    /// </summary>
    Task<UnauthenticatedSessionResponse> CreateAsync(CancellationToken cancellationToken);
}
