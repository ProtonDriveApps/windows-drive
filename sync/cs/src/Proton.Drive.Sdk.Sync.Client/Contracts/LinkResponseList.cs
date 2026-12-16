using Proton.Drive.Shared.Client;

namespace Proton.Drive.Sdk.Sync.Client.Contracts;

public sealed record LinkResponseList : ApiResponse
{
    public IReadOnlyList<Link> Links { get; init; } = [];
}
