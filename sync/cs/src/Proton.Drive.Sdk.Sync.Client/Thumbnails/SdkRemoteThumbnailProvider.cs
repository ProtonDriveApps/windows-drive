using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Nodes;
using Proton.Drive.Sdk.Sync.Client.Sdk;
using Proton.Drive.Sdk.Sync.Shared;

namespace Proton.Drive.Sdk.Sync.Client.Thumbnails;

internal sealed class SdkRemoteThumbnailProvider(ISdkClientFactory clientFactory, ILogger<SdkRemoteThumbnailProvider> logger) : IRemoteThumbnailProvider
{
    private readonly ISdkClientFactory _clientFactory = clientFactory;
    private readonly ILogger<SdkRemoteThumbnailProvider> _logger = logger;

    public async Task<ReadOnlyMemory<byte>?> GetThumbnailOrDefaultAsync(RemoteIds remoteIds, CancellationToken cancellationToken)
    {
        var nodeUid = remoteIds.ToNodeUid();

        var client = _clientFactory.GetOrCreateClient();

        try
        {
            await foreach (var thumbnail in client.EnumerateThumbnailsAsync([nodeUid], ThumbnailType.Thumbnail, cancellationToken).ConfigureAwait(false))
            {
                if (thumbnail.Result.TryGetValueElseError(out var thumbnailBytes, out var error) && thumbnailBytes.Length > 0)
                {
                    return thumbnailBytes;
                }

                if (error is not null)
                {
                    _logger.LogDebug("Remote thumbnail for file with NodeUid {NodeUid} cannot be retrieved: {Message}", nodeUid, error.Message);
                }
            }
        }
        catch (Exception ex) when (ExceptionMapping.TryMapSdkClientException(ex, id: null, includeObjectId: false, out var mappedException))
        {
            // Exposes SDK and HTTP failures as FileSystemClientException, so callers can tell temporary failures apart without SDK types
            throw mappedException;
        }

        _logger.LogDebug("Remote thumbnail not found for file with NodeUid {NodeUid}", nodeUid);

        return null;
    }
}
