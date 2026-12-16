using Proton.Drive.Sdk.Sync.Client.Configuration;

namespace Proton.Drive.Sdk.Sync.Client.Authentication.WebSignIn;

/// <summary>
/// Builds the sign-in URL the user opens in the browser, and decides whether web sign-in is available.
/// </summary>
internal sealed class WebSignInUrlBuilder
{
    /// <summary>
    /// The version of the payload in the fragment of the sign-in URL
    /// </summary>
    public const int PayloadVersion = 0;

    /// <summary>
    /// The value of the <c>pv</c> query parameter, the version of the protocol the web page follows
    /// </summary>
    public const string ProtocolVersion = "3";

    private const char ClientVersionSeparator = '@';

    /// <summary>
    /// The settings read once from the configuration, which does not change while the app runs, or null when web sign-in is not available.
    /// </summary>
    private readonly Settings? _settings;

    public WebSignInUrlBuilder(WebSignInConfig webSignInConfig, DriveApiConfig driveApiConfig)
    {
        _settings = GetSettings(webSignInConfig, driveApiConfig);
    }

    /// <summary>
    /// Web sign-in is available when the configuration provides an absolute <c>https</c> account page URL and the app ID,
    /// a redirect URL, if any, is absolute and not a <c>file</c> URL, and the client version the app sends has a client part,
    /// so that building the URL cannot fail on the configuration.
    /// </summary>
    public bool IsAvailable => _settings is not null;

    public Uri Build(string userCode, ReadOnlySpan<byte> key)
    {
        var settings = _settings ?? throw new InvalidOperationException("Web sign-in is not available");

        var payload = $"{PayloadVersion}:{userCode}:{Convert.ToBase64String(key)}:{settings.ClientId}";

        List<(string Name, string Value)> queryParameters =
        [
            ("app", settings.AppId),
            ("pv", ProtocolVersion),
        ];

        if (settings.RedirectUrl is { } redirectUrl)
        {
            queryParameters.Add(("redirectUrl", redirectUrl.AbsoluteUri));
        }

        var uriBuilder = new UriBuilder(settings.AccountPageUrl)
        {
            Query = FormatParameters(queryParameters),

            // Browsers do not send the fragment to the server, so the key stays in the browser
            Fragment = FormatParameters([("payload", payload)]),
        };

        // Created from the absolute URI, so that the serialized form has no default port and keeps the escaping
        return new Uri(uriBuilder.Uri.AbsoluteUri);
    }

    private static string FormatParameters(IEnumerable<(string Name, string Value)> parameters)
    {
        return string.Join('&', parameters.Select(p => $"{Uri.EscapeDataString(p.Name)}={Uri.EscapeDataString(p.Value)}"));
    }

    private static Settings? GetSettings(WebSignInConfig webSignInConfig, DriveApiConfig driveApiConfig)
    {
        if (webSignInConfig.AccountPageUrl is not { IsAbsoluteUri: true } accountPageUrl || accountPageUrl.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(webSignInConfig.AppId))
        {
            return null;
        }

        if (webSignInConfig.RedirectUrl is { } redirectUrl && !CanWebPageRedirectTo(redirectUrl))
        {
            return null;
        }

        // The client ID is the client part before the "@" of the client version the app sends in the x-pm-appversion header.
        // The API finds the fork only for the client ID of the requests that check for it, so it is not configured.
        var clientVersion = driveApiConfig.ClientVersion;
        var separatorIndex = clientVersion?.IndexOf(ClientVersionSeparator) ?? -1;
        if (clientVersion is null || separatorIndex <= 0)
        {
            return null;
        }

        return new Settings(accountPageUrl, webSignInConfig.AppId, ClientId: clientVersion[..separatorIndex], webSignInConfig.RedirectUrl);
    }

    /// <summary>
    /// Decides whether the web page can redirect to the URL: it is absolute and not a <c>file</c> URL.
    /// The configuration binder reads URLs as relative or absolute, and on Linux and macOS .NET reads a rooted path
    /// such as <c>/signed-in</c> as an absolute <c>file</c> URL. Neither is a URL the web page can redirect to.
    /// </summary>
    private static bool CanWebPageRedirectTo(Uri url)
    {
        return url.IsAbsoluteUri && !url.IsFile;
    }

    private sealed record Settings(Uri AccountPageUrl, string AppId, string ClientId, Uri? RedirectUrl);
}
