using Proton.Drive.Sdk.Sync.Shared.FileSystem;
using Proton.Drive.Shared.Features;
using Proton.Drive.Shared.IO;

namespace Proton.Drive.Sdk.Sync.Client;

/// <summary>
/// A hybrid file system client that falls back to legacy implementation for functions not yet available in the SDK client.
/// </summary>
internal sealed class HybridRemoteFileSystemClient : IFileSystemClient<string>
{
    private readonly IFeatureFlagProvider _featureFlagProvider;
    private readonly IFileSystemClient<string> _legacyClient;
    private readonly IFileSystemClient<string> _sdkClient;

    public HybridRemoteFileSystemClient(
        IFeatureFlagProvider featureFlagProvider,
        IFileSystemClient<string> legacyClient,
        IFileSystemClient<string> sdkClient)
    {
        _featureFlagProvider = featureFlagProvider;
        _legacyClient = legacyClient;
        _sdkClient = sdkClient;
    }

    public void Connect(string syncRootPath, IFileHydrationDemandHandler<string> fileHydrationDemandHandler)
    {
        _legacyClient.Connect(syncRootPath, fileHydrationDemandHandler);
        _sdkClient.Connect(syncRootPath, fileHydrationDemandHandler);
    }

    public async Task DisconnectAsync()
    {
        await Task.WhenAll(
            _legacyClient.DisconnectAsync(),
            _sdkClient.DisconnectAsync()).ConfigureAwait(false);
    }

    public Task<IDestinationRevision<string>> CreateFileAsync(
        NodeInfo<string> info,
        string? tempFileName,
        IThumbnailProvider thumbnailProvider,
        IFileMetadataProvider fileMetadataProvider,
        Action<Progress>? progressCallback,
        CancellationToken cancellationToken)
    {
        return _sdkClient.CreateFileAsync(info, tempFileName, thumbnailProvider, fileMetadataProvider, progressCallback, cancellationToken);
    }

    public Task<IDestinationRevision<string>> CreateRevisionAsync(
        NodeInfo<string> info,
        long size,
        DateTime lastWriteTime,
        string? tempFileName,
        IThumbnailProvider thumbnailProvider,
        IFileMetadataProvider fileMetadataProvider,
        Action<Progress>? progressCallback,
        CancellationToken cancellationToken)
    {
        return _sdkClient.CreateRevisionAsync(
            info,
            size,
            lastWriteTime,
            tempFileName,
            thumbnailProvider,
            fileMetadataProvider,
            progressCallback,
            cancellationToken);
    }

    public Task<ISourceRevision> OpenFileForReadingAsync(NodeInfo<string> info, CancellationToken cancellationToken)
    {
        return _sdkClient.OpenFileForReadingAsync(info, cancellationToken);
    }

    public Task<NodeInfo<string>> GetInfoAsync(NodeInfo<string> info, CancellationToken cancellationToken)
    {
        return _legacyClient.GetInfoAsync(info, cancellationToken);
    }

    public IAsyncEnumerable<NodeInfo<string>> EnumerateAsync(NodeInfo<string> info, CancellationToken cancellationToken)
    {
        return _legacyClient.EnumerateAsync(info, cancellationToken);
    }

    public Task<NodeInfo<string>> CreateDirectoryAsync(NodeInfo<string> info, CancellationToken cancellationToken)
    {
        return _legacyClient.CreateDirectoryAsync(info, cancellationToken);
    }

    public Task MoveAsync(IReadOnlyList<NodeInfo<string>> sourceNodes, NodeInfo<string> destinationInfo, CancellationToken cancellationToken)
    {
        return _legacyClient.MoveAsync(sourceNodes, destinationInfo, cancellationToken);
    }

    public Task MoveAsync(NodeInfo<string> info, NodeInfo<string> destinationInfo, CancellationToken cancellationToken)
    {
        return _legacyClient.MoveAsync(info, destinationInfo, cancellationToken);
    }

    public async Task DeleteAsync(NodeInfo<string> info, CancellationToken cancellationToken)
    {
        var client = await GetClientAsync(cancellationToken).ConfigureAwait(false);

        await client.DeleteAsync(info, cancellationToken).ConfigureAwait(false);
    }

    public Task DeletePermanentlyAsync(NodeInfo<string> info, CancellationToken cancellationToken)
    {
        return _legacyClient.DeletePermanentlyAsync(info, cancellationToken);
    }

    public void SetInSyncState(NodeInfo<string> info)
    {
        _sdkClient.SetInSyncState(info);
    }

    public Task HydrateFileAsync(NodeInfo<string> info, CancellationToken cancellationToken)
    {
        return _sdkClient.HydrateFileAsync(info, cancellationToken);
    }

    /// <summary>
    /// Gets the client for the operations of the first part of the migration to the SDK client: the legacy client while its kill switch is set.
    /// File transfers stay on the SDK client when it is set.
    /// </summary>
    private async Task<IFileSystemClient<string>> GetClientAsync(CancellationToken cancellationToken)
    {
        return await _featureFlagProvider.IsEnabledAsync(Feature.DriveWindowsSdkMigrationPart1Disabled, cancellationToken).ConfigureAwait(false)
            ? _legacyClient
            : _sdkClient;
    }
}
