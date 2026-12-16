using Proton.Drive.Shared.Client;

namespace Proton.Drive.Sdk.Sync.Client.Authentication.WebSignIn;

/// <summary>
/// The responses of web sign-in's own failures, which the API did not report, with their messages for the user.
/// </summary>
public static class WebSignInResponses
{
    public static ApiResponse TimedOut { get; } = new()
    {
        Code = ResponseCode.WebSignInTimedOut,
        Error = "Signing in on the web page took too long. Please try again",
    };

    public static ApiResponse Failed { get; } = new()
    {
        Code = ResponseCode.WebSignInFailed,
        Error = "Signing in on the web page failed. Please try again",
    };
}
