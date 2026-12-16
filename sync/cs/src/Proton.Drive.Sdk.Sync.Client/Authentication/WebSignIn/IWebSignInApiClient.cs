using Proton.Drive.Sdk.Sync.Client.Authentication.Contracts;
using Refit;

namespace Proton.Drive.Sdk.Sync.Client.Authentication.WebSignIn;

/// <summary>
/// The session fork routes web sign-in uses: the app requests a fork, the web page pushes the forked session for it,
/// and the app retrieves that session with the selector.
/// </summary>
internal interface IWebSignInApiClient
{
    [Get("/v4/sessions/forks")]
    [BearerAuthorizationHeader]
    Task<SessionForkUserCodeResponse> RequestSessionForkAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Gets the forked session, which the API deletes when returning it.
    /// Until the web page has pushed it, the API answers with HTTP 422 and code 2001.
    /// </summary>
    [Get("/v4/sessions/forks/{selector}")]
    [BearerAuthorizationHeader]
    Task<ForkedSessionResponse> GetForkedSessionAsync(string selector, CancellationToken cancellationToken);
}
