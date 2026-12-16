namespace Proton.Drive.Sdk.Sync.Shared;

public interface IRemoteThumbnailProvider
{
    /// <summary>
    /// Retrieves the stored thumbnail of a remote file.
    /// </summary>
    /// <returns>
    /// The encoded thumbnail image, or <c>null</c> when the file has no stored thumbnail,
    /// or when the remote side reports for this file that its thumbnail cannot be retrieved.
    /// </returns>
    /// <exception cref="FileSystem.FileSystemClientException">
    /// The remote request failed. The error code tells temporary failures apart,
    /// e.g. <see cref="FileSystem.FileSystemErrorCode.NetworkError"/> for a connection failure.
    /// </exception>
    Task<ReadOnlyMemory<byte>?> GetThumbnailOrDefaultAsync(RemoteIds remoteIds, CancellationToken cancellationToken);
}
