using System.Text.Json.Serialization;

namespace Proton.Drive.Sdk.Sync.Client.Authentication.Contracts;

internal sealed record RefreshSessionParameters
{
    public RefreshSessionParameters(string refreshToken)
    {
        RefreshToken = refreshToken;
    }

    public string RefreshToken { get; }

    public string ResponseType => "token";
    public string GrantType => "refresh_token";

    [JsonPropertyName("RedirectURI")]
    public string RedirectUri => "https://proton.me";
}
