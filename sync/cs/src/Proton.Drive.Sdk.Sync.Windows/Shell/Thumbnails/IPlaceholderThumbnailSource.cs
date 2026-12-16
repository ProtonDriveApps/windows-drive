namespace Proton.Drive.Sdk.Sync.Windows.Shell.Thumbnails;

internal interface IPlaceholderThumbnailSource
{
    Task<PlaceholderThumbnailResult> GetThumbnailAsync(string filePath, int maxEdgeLength, CancellationToken cancellationToken);
}
