using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Sync.Windows.FileSystem.OnDemand;
using Vanara.PInvoke;

namespace Proton.Drive.Sdk.Sync.Windows.Shell.Thumbnails;

[ComVisible(true)]
internal sealed class PlaceholderThumbnailProviderClassFactory : Ole32.IClassFactory
{
    private readonly IFileContentAvailabilityProvider _fileContentAvailabilityProvider;
    private readonly IPlaceholderThumbnailSource _placeholderThumbnailSource;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<PlaceholderThumbnailProviderClassFactory> _logger;

    public PlaceholderThumbnailProviderClassFactory(
        IFileContentAvailabilityProvider fileContentAvailabilityProvider,
        IPlaceholderThumbnailSource placeholderThumbnailSource,
        ILoggerFactory loggerFactory)
    {
        _fileContentAvailabilityProvider = fileContentAvailabilityProvider;
        _placeholderThumbnailSource = placeholderThumbnailSource;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<PlaceholderThumbnailProviderClassFactory>();
    }

    // riid is intentionally unused: Vanara declares ppvObject with IidParameterIndex = 1, so after this method
    // returns, the runtime queries the returned object for riid and hands that interface to COM. If the provider
    // does not implement riid, the caller receives the query failure (normally E_NOINTERFACE) instead of S_OK.
    public HRESULT CreateInstance(object? pUnkOuter, in Guid riid, out object? ppvObject)
    {
        if (pUnkOuter is not null)
        {
            ppvObject = null;
            return HRESULT.CLASS_E_NOAGGREGATION;
        }

        try
        {
            ppvObject = new PlaceholderThumbnailProvider(
                _fileContentAvailabilityProvider,
                _placeholderThumbnailSource,
                _loggerFactory.CreateLogger<PlaceholderThumbnailProvider>());
            return HRESULT.S_OK;
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Create instance failed: {ExceptionType} 0x{HResult:X8}", exception.GetType().Name, exception.HResult);
            ppvObject = null;
            return HRESULT.E_FAIL;
        }
    }

    public HRESULT LockServer(bool fLock)
    {
        return HRESULT.S_OK;
    }
}
