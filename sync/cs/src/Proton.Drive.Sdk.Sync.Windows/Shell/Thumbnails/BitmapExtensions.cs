using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vanara.PInvoke;

namespace Proton.Drive.Sdk.Sync.Windows.Shell.Thumbnails;

internal static class BitmapExtensions
{
    public static Gdi32.SafeHBITMAP ToGdiBitmapHandle(this BitmapFrame frame, int maxEdgeLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEdgeLength);

        var formattedBitmap = new FormatConvertedBitmap(ScaleToFit(frame, maxEdgeLength), PixelFormats.Bgra32, destinationPalette: null, alphaThreshold: 0);

        var width = formattedBitmap.PixelWidth;
        var height = formattedBitmap.PixelHeight;

        var bmi = new Gdi32.BITMAPINFO(width, -height);

        var hBitmap = Gdi32.CreateDIBSection(default, bmi, Gdi32.DIBColorMode.DIB_RGB_COLORS, out var ppvBits);

        if (hBitmap.IsInvalid)
        {
            throw new InvalidOperationException("Failed to create thumbnail bitmap");
        }

        var stride = width * 4;
        var bufferSize = stride * height;

        try
        {
            formattedBitmap.CopyPixels(Int32Rect.Empty, ppvBits, bufferSize, stride);
            return hBitmap;
        }
        catch
        {
            hBitmap.Dispose();
            throw;
        }
    }

    private static BitmapSource ScaleToFit(BitmapSource source, int maxEdgeLength)
    {
        var scale = Math.Min(1.0, (double)maxEdgeLength / Math.Max(source.PixelWidth, source.PixelHeight));

        return scale < 1 ? new TransformedBitmap(source, new ScaleTransform(scale, scale)) : source;
    }
}
