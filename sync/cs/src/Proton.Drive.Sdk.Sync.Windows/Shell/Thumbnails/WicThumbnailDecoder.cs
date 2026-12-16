using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.Logging;
using Vanara.PInvoke;

namespace Proton.Drive.Sdk.Sync.Windows.Shell.Thumbnails;

internal sealed class WicThumbnailDecoder(ILogger<WicThumbnailDecoder> logger)
{
    private const int MaxEdgeLength = 4_096;

    private readonly ILogger<WicThumbnailDecoder> _logger = logger;

    public Gdi32.SafeHBITMAP? DecodeOrDefault(ReadOnlyMemory<byte> imageBytes, int maxEdgeLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEdgeLength);

        using var stream = new MemoryStream(imageBytes.ToArray(), writable: false);

        if (!TryReadFrame(stream, out var frame))
        {
            return null;
        }

        return CreateDeviceIndependentBitmap(frame, maxEdgeLength);
    }

    private static Gdi32.SafeHBITMAP CreateDeviceIndependentBitmap(BitmapFrame frame, int maxEdgeLength)
    {
        return frame.ToGdiBitmapHandle(maxEdgeLength);
    }

    private bool TryReadFrame(Stream stream, [NotNullWhen(true)] out BitmapFrame? frame)
    {
        BitmapDecoder decoder;

        try
        {
            decoder = BitmapDecoder.Create(
                stream,
                BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None);
        }
        catch (Exception ex) when (ex is ArgumentException or COMException or FileFormatException or InvalidOperationException or NotSupportedException)
        {
            _logger.LogInformation("Failed to decode thumbnail: image not recognized ({ExceptionType} 0x{HResult:X8})", ex.GetType().Name, ex.HResult);

            frame = null;
            return false;
        }

        if (decoder.Frames.Count == 0)
        {
            _logger.LogInformation("Failed to decode thumbnail: no frame");

            frame = null;
            return false;
        }

        var sourceFrame = decoder.Frames[0];

        if (sourceFrame.PixelHeight == 0 || sourceFrame.PixelWidth == 0)
        {
            _logger.LogInformation("Failed to decode thumbnail: empty image");

            frame = null;
            return false;
        }

        if (sourceFrame.PixelWidth > MaxEdgeLength || sourceFrame.PixelHeight > MaxEdgeLength)
        {
            _logger.LogInformation("Failed to decode thumbnail: image too large {Width}x{Height}", sourceFrame.PixelWidth, sourceFrame.PixelHeight);

            frame = null;
            return false;
        }

        frame = sourceFrame;
        return true;
    }
}
