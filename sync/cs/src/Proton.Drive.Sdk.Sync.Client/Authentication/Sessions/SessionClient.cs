using Proton.Drive.Sdk.Sync.Client.Authentication.Contracts;

namespace Proton.Drive.Sdk.Sync.Client.Authentication.Sessions;

internal sealed class SessionClient : ISessionClient
{
    private readonly ISessionApiClient _apiClient;

    public SessionClient(ISessionApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    public async Task<string> ForkSessionAsync(SessionForkingParameters parameters, CancellationToken cancellationToken)
    {
        var result = await _apiClient.ForkSessionAsync(parameters, cancellationToken).ThrowOnFailure().ConfigureAwait(false);

        return result.Selector;
    }
}
