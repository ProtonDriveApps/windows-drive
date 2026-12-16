using Proton.Drive.Sdk.Sync.Client.Authentication;
using Proton.Drive.Shared.Devices;
using Proton.Sdk.Telemetry;

namespace Proton.Drive.Sdk.Sync.Client.Sdk;

internal sealed class SdkClientFactory : ISdkClientFactory, ISdkPhotosClientFactory, IDisposable
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IProtonAccountClient _accountClient;
    private readonly IClientInstanceIdentityProvider _clientInstanceIdentityProvider;
    private readonly SdkFeatureFlagProvider _sdkFeatureFlagProvider;
    private readonly ITelemetry _sdkDiagnostics;

    // Guards the clients and the session flag, so that concurrent callers after a session start all get the same new client, and none gets a client that a concurrent call immediately disposes.
    private readonly Lock _lock = new();

    private DisposableSdkClient<ProtonDriveClient>? _sdkClient;
    private DisposableSdkClient<ProtonPhotosClient>? _sdkPhotosClient;
    private bool _sessionStarted;

    public SdkClientFactory(
        ISessionService sessionService,
        IHttpClientFactory httpClientFactory,
        IProtonAccountClient accountClient,
        IClientInstanceIdentityProvider clientInstanceIdentityProvider,
        SdkFeatureFlagProvider sdkSdkFeatureFlagProvider,
        ITelemetry sdkDiagnostics)
    {
        _httpClientFactory = new SdkHttpClientFactoryDecorator(httpClientFactory);
        _accountClient = accountClient;
        _clientInstanceIdentityProvider = clientInstanceIdentityProvider;
        _sdkFeatureFlagProvider = sdkSdkFeatureFlagProvider;
        _sdkDiagnostics = sdkDiagnostics;

        sessionService.SessionStarted += OnSessionStarted;
    }

    public ProtonDriveClient GetOrCreateClient()
    {
        lock (_lock)
        {
            if (_sessionStarted)
            {
                InvalidateSessionClients();
            }

            return (_sdkClient ??= CreateClient()).Instance;
        }
    }

    public ProtonPhotosClient GetOrCreatePhotosClient()
    {
        lock (_lock)
        {
            if (_sessionStarted)
            {
                InvalidateSessionClients();
            }

            return (_sdkPhotosClient ??= CreatePhotosClient()).Instance;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _sdkClient?.Dispose();
            _sdkPhotosClient?.Dispose();
        }
    }

    private void OnSessionStarted(object? sender, StartSessionResult result)
    {
        lock (_lock)
        {
            _sessionStarted = true;
        }
    }

    private DisposableSdkClient<ProtonDriveClient> CreateClient()
    {
        return new DisposableSdkClient<ProtonDriveClient>(cacheRepository =>
            new ProtonDriveClient(
                new SdkHttpClientFactoryDecorator(_httpClientFactory),
                _accountClient,
                cacheRepository,
                _sdkFeatureFlagProvider,
                _sdkDiagnostics,
                GetClientOptions()));
    }

    private DisposableSdkClient<ProtonPhotosClient> CreatePhotosClient()
    {
        return new DisposableSdkClient<ProtonPhotosClient>(cacheRepository =>
            new ProtonPhotosClient(
                new SdkHttpClientFactoryDecorator(_httpClientFactory),
                _accountClient,
                cacheRepository,
                _sdkFeatureFlagProvider,
                _sdkDiagnostics,
                GetClientOptions()));
    }

    private ProtonDriveClientOptions GetClientOptions()
    {
        return new ProtonDriveClientOptions
        {
            BindingsLanguage = "csharp",
            Uid = _clientInstanceIdentityProvider.GetClientInstanceId(),
        };
    }

    private void InvalidateSessionClients()
    {
        _sdkClient?.Dispose();
        _sdkPhotosClient?.Dispose();
        _sdkClient = null;
        _sdkPhotosClient = null;
        _sessionStarted = false;
    }
}
