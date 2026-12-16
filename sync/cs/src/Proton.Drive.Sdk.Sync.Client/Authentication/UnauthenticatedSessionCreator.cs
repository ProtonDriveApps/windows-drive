using Proton.Drive.Sdk.Sync.Client.Authentication.Contracts;
using Proton.Drive.Shared.Client;

namespace Proton.Drive.Sdk.Sync.Client.Authentication;

internal sealed class UnauthenticatedSessionCreator : IUnauthenticatedSessionCreator
{
    private readonly IAuthenticationApiClient _authenticationApiClient;
    private readonly ISessionService _sessionService;
    private readonly ISessionStore _sessionStore;

    public UnauthenticatedSessionCreator(
        IAuthenticationApiClient authenticationApiClient,
        ISessionService sessionService,
        ISessionStore sessionStore)
    {
        _authenticationApiClient = authenticationApiClient;
        _sessionService = sessionService;
        _sessionStore = sessionStore;
    }

    public async Task<UnauthenticatedSessionResponse> CreateAsync(CancellationToken cancellationToken)
    {
        // Signing in supersedes the current session, if any, including the persisted one that was not loaded,
        // and joins an end of session that is running. Signing in proceeds even if ending it fails.
        // Cancelling signing in stops waiting for the end, which keeps running, so that it does not hold back
        // the operations requested after it.
        await _sessionService.EndSessionAsync().WaitAsync(cancellationToken).ConfigureAwait(false);

        var response = await _authenticationApiClient.CreateUnauthenticatedSessionAsync(cancellationToken).Safe().ConfigureAwait(false);
        if (!response.Succeeded)
        {
            return response;
        }

        // The unauthenticated session is used by the authorization handler for signing in
        _sessionStore.SetSession(
            new Session
            {
                Id = response.SessionId,
                AccessToken = response.AccessToken,
                RefreshToken = response.RefreshToken,
                Scopes = response.Scopes,
            });

        return response;
    }
}
