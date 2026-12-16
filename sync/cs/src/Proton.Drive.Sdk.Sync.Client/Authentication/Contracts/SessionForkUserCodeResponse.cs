using Proton.Drive.Shared.Client;

namespace Proton.Drive.Sdk.Sync.Client.Authentication.Contracts;

internal sealed record SessionForkUserCodeResponse : ApiResponse
{
    /// <summary>
    /// The code the user brings to the web page within the sign-in URL, so that the web page pushes the forked session for it.
    /// </summary>
    public string UserCode
    {
        get => field ?? throw new ApiException($"{nameof(UserCode)} is not set");
        init;
    }

    /// <summary>
    /// The selector with which the app retrieves the forked session.
    /// </summary>
    public string Selector
    {
        get => field ?? throw new ApiException($"{nameof(Selector)} is not set");
        init;
    }
}
