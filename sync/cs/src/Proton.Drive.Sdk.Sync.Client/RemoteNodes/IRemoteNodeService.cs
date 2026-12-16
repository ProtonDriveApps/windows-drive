using Proton.Drive.Sdk.Sync.Client.Contracts;

namespace Proton.Drive.Sdk.Sync.Client.RemoteNodes;

internal interface IRemoteNodeService
{
    Task<RemoteNode> GetRemoteNodeAsync(string shareId, string linkId, CancellationToken cancellationToken);
    Task<RemoteNode> GetRemoteNodeAsync(string shareId, Link link, CancellationToken cancellationToken);
    Task<RemoteNode> GetRemoteNodeAsync(IPrivateKeyHolder parent, Link link, CancellationToken cancellationToken);

    Task<Share> GetShareAsync(string shareId, CancellationToken cancellationToken);
}
