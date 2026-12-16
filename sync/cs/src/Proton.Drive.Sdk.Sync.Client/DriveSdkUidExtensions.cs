using Proton.Drive.Sdk.Nodes;
using Proton.Drive.Sdk.Sync.Shared;

namespace Proton.Drive.Sdk.Sync.Client;

internal static class DriveSdkUidExtensions
{
    public static string ToLinkId(this NodeUid nodeUid)
    {
        return nodeUid.ToString().Split('~')[1];
    }

    public static string ToRevisionId(this RevisionUid nodeUid)
    {
        return nodeUid.ToString().Split('~')[2];
    }

    public static NodeUid ToNodeUid(this RemoteIds remoteIds)
    {
        if (!NodeUid.TryParse($"{remoteIds.VolumeId}~{remoteIds.LinkId}", out var nodeUid))
        {
            throw new InvalidOperationException("Invalid node UID");
        }

        return nodeUid.Value;
    }
}
