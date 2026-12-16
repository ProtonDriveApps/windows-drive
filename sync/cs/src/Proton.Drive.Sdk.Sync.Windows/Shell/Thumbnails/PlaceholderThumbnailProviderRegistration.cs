using Microsoft.Extensions.Logging;
using static Vanara.PInvoke.Ole32;

namespace Proton.Drive.Sdk.Sync.Windows.Shell.Thumbnails;

public sealed class PlaceholderThumbnailProviderRegistration : IDisposable
{
    public const string ClassId = "{F99B0321-2DF8-47BB-85D7-43CBAE0D731E}";

    private static readonly Guid Clsid = new(ClassId);
    private readonly PlaceholderThumbnailProviderClassFactory _factory;
    private readonly ThumbnailProviderClassRegistration _classRegistration;
    private readonly ILogger<PlaceholderThumbnailProviderRegistration> _logger;
    private readonly Lock _lock = new();

    private CO_MTA_USAGE_COOKIE? _cookie;
    private uint? _registrationCookie;
    private bool _isDisposed;

    internal PlaceholderThumbnailProviderRegistration(
        PlaceholderThumbnailProviderClassFactory factory,
        ThumbnailProviderClassRegistration classRegistration,
        ILogger<PlaceholderThumbnailProviderRegistration> logger)
    {
        _factory = factory;
        _classRegistration = classRegistration;
        _logger = logger;
    }

    /// <summary>
    /// Removes the COM class registration written by <see cref="Register"/>. Called when the app is uninstalled.
    /// </summary>
    public static void TryUnregisterClass() => ThumbnailProviderClassRegistration.TryUnregisterClass();

    public void Register()
    {
        lock (_lock)
        {
            // The app can stop before the registration started on a worker thread runs,
            // and a class object registered then would never be revoked
            if (_isDisposed)
            {
                _logger.LogWarning("Placeholder thumbnail provider not registered: already disposed");
                return;
            }

            if (_cookie.HasValue)
            {
                _logger.LogWarning("Placeholder thumbnail provider already registered");
                return;
            }

            var apartmentState = Thread.CurrentThread.GetApartmentState();

            if (apartmentState is not ApartmentState.MTA)
            {
                throw new InvalidOperationException("Registration must be called from an MTA thread");
            }

            _classRegistration.RegisterClass();

            var result = CoIncrementMTAUsage(out var cookie);

            result.ThrowIfFailed();

            result = CoRegisterClassObject(Clsid, _factory, CLSCTX.CLSCTX_LOCAL_SERVER, REGCLS.REGCLS_MULTIPLEUSE, out var registrationCookie);

            if (result.Failed)
            {
                CoDecrementMTAUsage(cookie);
                result.ThrowIfFailed();
            }

            _cookie = cookie;
            _registrationCookie = registrationCookie;
        }

        _logger.LogInformation("Placeholder thumbnail provider registered");
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _isDisposed = true;

            if (_registrationCookie is null && _cookie is null)
            {
                return;
            }

            var apartmentState = Thread.CurrentThread.GetApartmentState();

            if (apartmentState is not ApartmentState.MTA)
            {
                _logger.LogWarning("Disposal must be called from an MTA thread");
                return;
            }

            if (_registrationCookie.HasValue)
            {
                var result = CoRevokeClassObject(_registrationCookie.Value);
                if (result.Failed)
                {
                    _logger.LogWarning("Revoking class object failed: {HResult}", result);
                    return;
                }

                _registrationCookie = null;
            }

            if (_cookie.HasValue)
            {
                var result = CoDecrementMTAUsage(_cookie.Value);
                if (result.Failed)
                {
                    _logger.LogWarning("Decrementing MTA usage failed: {HResult}", result);
                    return;
                }

                _cookie = null;
            }
        }
    }
}
