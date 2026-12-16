using Proton.Drive.Shared.Client;

namespace Proton.Drive.Sdk.Sync.Client.Authentication.WebSignIn;

public sealed class WebSignInCheckResult
{
    private WebSignInCheckResult(WebSignInCheckStatus status, ApiResponse response)
    {
        Status = status;
        Response = response;
    }

    public static WebSignInCheckResult NotSignedInYet { get; } = new(WebSignInCheckStatus.NotSignedInYet, ApiResponse.Success);

    public static WebSignInCheckResult Retrieved { get; } = new(WebSignInCheckStatus.Retrieved, ApiResponse.Success);

    public WebSignInCheckStatus Status { get; }

    /// <summary>
    /// The response to report when the check failed.
    /// </summary>
    public ApiResponse Response { get; }

    internal static WebSignInCheckResult Failed(ApiResponse response) => new(WebSignInCheckStatus.Failed, response);
}
