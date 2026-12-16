using Vanara.PInvoke;

namespace Proton.Drive.Sdk.Sync.Windows.Shell.Thumbnails;

internal readonly struct PlaceholderThumbnailResult
{
    private PlaceholderThumbnailResult(Gdi32.SafeHBITMAP? bitmap, PlaceholderThumbnailFailure failureReason = PlaceholderThumbnailFailure.None)
    {
        Bitmap = bitmap;
        FailureReason = failureReason;
    }

    public Gdi32.SafeHBITMAP? Bitmap { get; }

    public PlaceholderThumbnailFailure FailureReason { get; }

    public static PlaceholderThumbnailResult Success(Gdi32.SafeHBITMAP bitmap) => new(bitmap);

    public static PlaceholderThumbnailResult Failure(PlaceholderThumbnailFailure failureReason) => new(bitmap: null, failureReason);
}
