using System.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace Proton.Drive.Sdk.Sync.Windows.Shell.Thumbnails;

/// <summary>
/// Registers the COM class of the placeholder thumbnail provider, so that File Explorer can activate it.
/// </summary>
/// <remarks>
/// The class is registered without <c>LocalServer32</c>, so COM can only reach the class object of the running app,
/// and Windows never starts the app to produce a thumbnail.
/// The class is registered per user under <c>HKCU</c>, so no elevation is needed.
/// Explorer finds the class through the <c>ThumbnailProvider</c> value on each sync root key,
/// which <see cref="FileSystem.OnDemand.CloudFilterSyncRootRegistry"/> writes.
/// </remarks>
internal sealed class ThumbnailProviderClassRegistration(ILogger<ThumbnailProviderClassRegistration> logger)
{
    private const string ClassDisplayName = "Proton Drive Thumbnail Provider";
    private const string ClassKeyName = $@"Software\Classes\CLSID\{PlaceholderThumbnailProviderRegistration.ClassId}";

    private readonly ILogger<ThumbnailProviderClassRegistration> _logger = logger;

    public static void TryUnregisterClass()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(ClassKeyName, throwOnMissingSubKey: false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or SecurityException or UnauthorizedAccessException or IOException)
        {
            // Uninstallation must not fail, and no logger is available at this point.
        }
    }

    public void RegisterClass()
    {
        try
        {
            using var classKey = Registry.CurrentUser.CreateSubKey(ClassKeyName, writable: true);
            classKey.SetValue(name: null, ClassDisplayName, RegistryValueKind.String);

            _logger.LogInformation("Thumbnail provider class registered");
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or SecurityException or UnauthorizedAccessException or IOException)
        {
            _logger.LogWarning("Failed to register the thumbnail provider class: {ExceptionType} 0x{HResult:X8}", ex.GetType().Name, ex.HResult);
        }
    }
}
