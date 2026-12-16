namespace Proton.Drive.Sdk.Sync.Client.Configuration;

/// <summary>
/// The configuration of web sign-in, from the optional <c>WebSignIn</c> section.
/// Web sign-in is not available unless the section provides the account page URL and the app ID.
/// </summary>
public sealed class WebSignInConfig
{
    /// <summary>
    /// The Proton account web page the user signs in on, e.g. <c>https://account.proton.me/desktop/login/</c>.
    /// It must be an absolute <c>https</c> URL, as the sign-in URL carries the key in its fragment.
    /// </summary>
    public Uri? AccountPageUrl { get; internal set; }

    /// <summary>
    /// The app the web page signs the user in for, e.g. <c>drive</c>.
    /// </summary>
    public string? AppId { get; internal set; }

    /// <summary>
    /// The URL the web page redirects to after signing in, if any.
    /// It must be an absolute URL other than a <c>file</c> URL.
    /// </summary>
    public Uri? RedirectUrl { get; internal set; }
}
