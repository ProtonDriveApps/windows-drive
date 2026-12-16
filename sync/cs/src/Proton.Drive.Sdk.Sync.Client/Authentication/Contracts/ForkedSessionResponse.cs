using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Proton.Drive.Shared.Client;

namespace Proton.Drive.Sdk.Sync.Client.Authentication.Contracts;

internal sealed record ForkedSessionResponse : ApiResponse
{
    /// <summary>
    /// The value of <see cref="AccessType"/> for a session giving the user access to their own account.
    /// Other values are flags of admin (1), delegated (2) and organization (4) access.
    /// </summary>
    public const int OwnAccessType = 0;

    [JsonPropertyName("UID")]
    public string SessionId
    {
        get => field ?? throw new ApiException($"{nameof(SessionId)} is not set");
        init;
    }

    [JsonPropertyName("UserID")]
    public string UserId
    {
        get => field ?? throw new ApiException($"{nameof(UserId)} is not set");
        init;
    }

    public string AccessToken
    {
        get => field ?? throw new ApiException($"{nameof(AccessToken)} is not set");
        init;
    }

    public string RefreshToken
    {
        get => field ?? throw new ApiException($"{nameof(RefreshToken)} is not set");
        init;
    }

    public IImmutableList<string> Scopes
    {
        get => field ?? throw new ApiException($"{nameof(Scopes)} is not set");
        init;
    }

    /// <summary>
    /// The Base64 text the web page pushed with the fork, as it was given, or null.
    /// </summary>
    public string? Payload { get; init; }

    /// <summary>
    /// The kind of access the session gives, absent from responses of older API versions,
    /// which gave only <see cref="OwnAccessType"/>.
    /// </summary>
    public int? AccessType { get; init; }
}
