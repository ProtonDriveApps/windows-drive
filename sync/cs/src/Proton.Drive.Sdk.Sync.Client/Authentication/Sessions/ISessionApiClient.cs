using Proton.Drive.Sdk.Sync.Client.Authentication.Contracts;
using Refit;

namespace Proton.Drive.Sdk.Sync.Client.Authentication.Sessions;

internal interface ISessionApiClient
{
    [Post("/v4/sessions/forks")]
    [BearerAuthorizationHeader]
    Task<SessionForkingResponse> ForkSessionAsync(SessionForkingParameters parameters, CancellationToken cancellationToken);
}
