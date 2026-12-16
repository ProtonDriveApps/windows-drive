using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Sync.Windows.FileSystem.OnDemand;
using Proton.Drive.Shared.Logging;
using Vanara.PInvoke;

namespace Proton.Drive.Sdk.Sync.Windows.Shell.Thumbnails;

[SuppressMessage("StyleCop.CSharp.NamingRules", "SA1310:Field names should not contain underscore", Justification = "Win32 naming convention")]
[ComVisible(true)]
internal sealed class PlaceholderThumbnailProvider(
    IFileContentAvailabilityProvider fileContentAvailabilityProvider,
    IPlaceholderThumbnailSource placeholderThumbnailSource,
    ILogger<PlaceholderThumbnailProvider> logger)
    : Shell32.IInitializeWithItem, Shell32.IThumbnailProvider
{
    // From thumbcache.h; Vanara does not define these.

    // Explorer falls back to the regular thumbnail handler, which reads the file content.
    // Return it only when the content is local, otherwise it downloads an online-only placeholder.
    internal static readonly HRESULT WTS_E_NOSTORAGEPROVIDERTHUMBNAILHANDLER = unchecked((int)0x8004B207);

    // Returned for temporary failures (offline, signed out, timeout, server errors), although no
    // extraction is pending: Explorer doesn't cache this code as a failure and asks again later.
    // With E_FAIL it caches the failure until the file changes or the thumbnail cache is cleared,
    // so a file declined while offline would keep its icon after reconnecting.
    internal static readonly HRESULT WTS_E_EXTRACTIONPENDING = unchecked((int)0x8004B205);

    private readonly IFileContentAvailabilityProvider _fileContentAvailabilityProvider = fileContentAvailabilityProvider;
    private readonly IPlaceholderThumbnailSource _placeholderThumbnailSource = placeholderThumbnailSource;
    private readonly ILogger<PlaceholderThumbnailProvider> _logger = logger;

    private string? _filePath;

    public HRESULT Initialize(Shell32.IShellItem psi, STGM grfMode)
    {
        if (_filePath is not null)
        {
            return HRESULT.HRESULT_FROM_WIN32(Win32Error.ERROR_ALREADY_INITIALIZED);
        }

        try
        {
            _filePath = psi.GetDisplayName(Shell32.SIGDN.SIGDN_FILESYSPATH);
            return HRESULT.S_OK;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                "Failed to initialize: {ExceptionType} 0x{HResult:X8}",
                exception.GetType().Name,
                exception.HResult);
            return HRESULT.E_FAIL;
        }
    }

    public HRESULT GetThumbnail(uint cx, out HBITMAP phbmp, out Shell32.WTS_ALPHATYPE pdwAlpha)
    {
        if (_filePath is null)
        {
            phbmp = default;
            pdwAlpha = default;
            return HRESULT.E_FAIL;
        }

        try
        {
            _logger.LogDebug("Thumbnail requested ({Cx}px) for {FilePath}", cx, _filePath);

            var start = Stopwatch.GetTimestamp();
            var contentAvailability = _fileContentAvailabilityProvider.GetContentAvailability(_filePath);

            if (contentAvailability is not FileContentAvailability.NotFullyLocal)
            {
                if (contentAvailability is not FileContentAvailability.Directory)
                {
                    _logger.LogDebug("Thumbnail generation skipped: file content availability {Availability}", contentAvailability);
                }

                phbmp = default;
                pdwAlpha = default;
                return contentAvailability is FileContentAvailability.Unknown ? HRESULT.E_FAIL : WTS_E_NOSTORAGEPROVIDERTHUMBNAILHANDLER;
            }

            // IThumbnailProvider.GetThumbnail is synchronous, so the async source has to be waited on by blocking.
            // This is safe because COM calls this method on an MTA thread (there is no SynchronizationContext).
            // Never call this from the UI (STA) thread.
            var thumbnailResult = _placeholderThumbnailSource
                .GetThumbnailAsync(_filePath, maxEdgeLength: checked((int)cx), CancellationToken.None)
                .GetAwaiter().GetResult();

            if (thumbnailResult.Bitmap is null)
            {
                phbmp = default;
                pdwAlpha = default;
                return thumbnailResult.FailureReason is PlaceholderThumbnailFailure.TemporarilyUnavailable
                    ? WTS_E_EXTRACTIONPENDING // Explorer asks again later
                    : HRESULT.E_FAIL; // Explorer caches the failure until the file changes
            }

            using var hBitmap = thumbnailResult.Bitmap;

            // Explorer takes ownership of the returned bitmap and deletes it.
            // ReleaseOwnership detaches it, so the using doesn't delete it.
            // Don't replace it with the implicit conversion.
            phbmp = hBitmap.ReleaseOwnership();
            pdwAlpha = Shell32.WTS_ALPHATYPE.WTSAT_ARGB;

            _logger.LogDebug(
                "Thumbnail generated for {FilePath} in {ElapsedTime} ms",
                _logger.GetSensitiveValueForLogging(_filePath),
                (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds);

            return HRESULT.S_OK;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                "Thumbnail generation failed: {ExceptionType} 0x{HResult:X8}",
                exception.GetType().Name,
                exception.HResult);

            phbmp = default;
            pdwAlpha = default;
            return HRESULT.E_FAIL;
        }
    }
}
