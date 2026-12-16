using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Proton.Cryptography.Pgp;
using Proton.Drive.Sdk.Sync.Client.Albums;
using Proton.Drive.Sdk.Sync.Client.Authentication;
using Proton.Drive.Sdk.Sync.Client.Authentication.Sessions;
using Proton.Drive.Sdk.Sync.Client.Authentication.Srp;
using Proton.Drive.Sdk.Sync.Client.Authentication.WebSignIn;
using Proton.Drive.Sdk.Sync.Client.BugReport;
using Proton.Drive.Sdk.Sync.Client.Contacts;
using Proton.Drive.Sdk.Sync.Client.Core.Events;
using Proton.Drive.Sdk.Sync.Client.Cryptography;
using Proton.Drive.Sdk.Sync.Client.Cryptography.TimeProvision;
using Proton.Drive.Sdk.Sync.Client.Devices;
using Proton.Drive.Sdk.Sync.Client.Features;
using Proton.Drive.Sdk.Sync.Client.FileUploading;
using Proton.Drive.Sdk.Sync.Client.Instrumentation.Observability;
using Proton.Drive.Sdk.Sync.Client.Instrumentation.Observability.Download;
using Proton.Drive.Sdk.Sync.Client.Instrumentation.Observability.Integrity;
using Proton.Drive.Sdk.Sync.Client.Instrumentation.Observability.Upload;
using Proton.Drive.Sdk.Sync.Client.Instrumentation.Telemetry;
using Proton.Drive.Sdk.Sync.Client.MediaTypes;
using Proton.Drive.Sdk.Sync.Client.Offline;
using Proton.Drive.Sdk.Sync.Client.Photos;
using Proton.Drive.Sdk.Sync.Client.RemoteNodes;
using Proton.Drive.Sdk.Sync.Client.Repository;
using Proton.Drive.Sdk.Sync.Client.Sdk;
using Proton.Drive.Sdk.Sync.Client.Sdk.Metrics;
using Proton.Drive.Sdk.Sync.Client.Settings;
using Proton.Drive.Sdk.Sync.Client.Shares;
using Proton.Drive.Sdk.Sync.Client.Shares.SharedWithMe;
using Proton.Drive.Sdk.Sync.Client.Thumbnails;
using Proton.Drive.Sdk.Sync.Client.TlsPinning.Reporting;
using Proton.Drive.Sdk.Sync.Client.Volumes;
using Proton.Drive.Sdk.Sync.Client.Volumes.Events;
using Proton.Drive.Sdk.Sync.Shared;
using Proton.Drive.Sdk.Sync.Shared.FileSystem;
using Proton.Drive.Shared.Localization;
using Proton.Drive.Shared.Metrics;
using Proton.Drive.Shared.Net.Http.TlsPinning;
using Proton.Drive.Shared.Offline;
using Proton.Drive.Shared.Repository;
using Proton.Drive.Shared.Threading;
using Proton.Sdk.Telemetry;
using Refit;

namespace Proton.Drive.Sdk.Sync.Client.Configuration;

public static class ApiClientConfigurator
{
    public static readonly string SdkHttpClientName = "Sdk";
    public static readonly string AuthHttpClientName = "Auth";
    public static readonly string WebSignInHttpClientName = "WebSignIn";
    public static readonly string CoreHttpClientName = "Core";
    public static readonly string DataHttpClientName = "Data";
    public static readonly string DriveHttpClientName = "Drive";
    public static readonly string FeatureHttpClientName = "Feature";
    public static readonly string ContactsHttpClientName = "Contacts";
    public static readonly string FileRevisionUpdateHttpClientName = "FileRevisionUpdate";
    public static readonly string PaymentsHttpClientName = "Payments";
    public static readonly string TlsPinningReportHttpClientName = "TlsPinningReport";
    public static readonly string ErrorReportHttpClientName = "ErrorReport";

    private const string RefitHttpClientNameSuffix = "-Refit";
    private const string NonCriticalHttpClientNameSuffix = "-NonCritical";

    private static readonly SystemTextJsonContentSerializer DefaultContentSerializer = new(new JsonSerializerOptions { PropertyNamingPolicy = null });
    private static readonly ProtonApiUrlParameterFormatter DefaultUrlParameterFormatter = new();
    private static readonly RefitSettings DefaultRefitSettings = new(DefaultContentSerializer, DefaultUrlParameterFormatter);

    public static IServiceCollection AddFileSystemClient(this IServiceCollection services)
    {
        services.AddSingleton<IFileContentTypeProvider, FileContentTypeProvider>();

        services.AddSingleton<ITelemetry, SdkDiagnostics>();
        services.AddSingleton<SdkErrorReporting>();
        services.AddSingleton<SdkFeatureFlagProvider>();
        services.AddSingleton<SdkClientFactory>();
        services.AddSingleton<ISdkClientFactory>(sp => sp.GetRequiredService<SdkClientFactory>());
        services.AddSingleton<ISdkPhotosClientFactory>(sp => sp.GetRequiredService<SdkClientFactory>());
        services.AddSingleton<ISdkPhotosTransferClient, SdkPhotosTransferClient>();
        services.AddSingleton<ISdkPhotosUploadClient, SdkPhotosUploadClient>();
        services.AddSingleton<IRemoteThumbnailProvider, SdkRemoteThumbnailProvider>();

        services.AddSingleton<SdkMetrics>();
        services.AddSingleton<IMetricsRecorder>(provider => provider.GetRequiredService<SdkMetrics>());

        services.AddSingleton<UploadMetrics>();
        services.AddSingleton<DownloadMetrics>();
        services.AddSingleton<IntegrityMetrics>();

        services.AddSingleton<UploadMetricsCollector>();
        services.AddSingleton<DownloadMetricsCollector>();
        services.AddSingleton<IntegrityMetricsCollector>();

        services.AddSingleton<IMetricsService, MetricsService>();
        services.AddSingleton<UploadMetricsMapper>();
        services.AddSingleton<DownloadMetricsMapper>();
        services.AddSingleton<IntegrityMetricsMapper>();

        services.AddSingleton<IRemoteFileSystemClientFactory, RemoteFileSystemClientFactory>();
        services.AddSingleton<IRemoteEventLogClientFactory, RemoteEventLogClientFactory>();

        services.AddSingleton<IExtendedAttributesReader, ExtendedAttributesReader>();

        return services;
    }

    public static IServiceCollection AddApiClients(this IServiceCollection services)
    {
        services.AddSingleton<IScheduler, ThreadPoolScheduler>();
        services.AddSingleton<CookieContainer>();

        services.AddSingleton<IErrorReportingHttpClientConfigurator>(provider => new ErrorReportingHttpClientConfigurator(provider));
        services.AddSingleton<SessionService>();
        services.AddSingleton<ISrpClientFactory, SrpClientFactory>();
        services.AddSingleton<ISessionService>(sp => sp.GetRequiredService<SessionService>());
        services.AddSingleton<ISessionProvider>(sp => sp.GetRequiredService<SessionService>());
        services.AddSingleton<ISessionStore>(sp => sp.GetRequiredService<SessionService>());
        services.AddSingleton<IUnauthenticatedSessionCreator, UnauthenticatedSessionCreator>();
        services.AddSingleton<IKeyUnlockingCompletion, KeyUnlockingCompletion>();
        services.AddSingleton<IClientAuthenticationService, ClientAuthenticationService>();

        // WebSignInConfig is registered by the agent, bound from the configuration, as DriveApiConfig is
        services.AddSingleton(sp => new WebSignInUrlBuilder(
            sp.GetRequiredService<WebSignInConfig>(),
            sp.GetRequiredService<DriveApiConfig>()));
        services.AddSingleton<IWebSignInService, WebSignInService>();

        services.AddSingleton(sp => new Lazy<ISessionProvider>(sp.GetRequiredService<ISessionProvider>));

        services.AddSingleton<ISessionClient, SessionClient>();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<OfflineService>();
        services.AddSingleton<IOfflineService>(sp => sp.GetRequiredService<OfflineService>());
        services.AddSingleton<IOfflinePolicyProvider>(sp => sp.GetRequiredService<OfflineService>());

        services.AddSingleton<ProtectedSessionRepository>();
        services.AddSingleton<IProtectedRepository<Session>>(sp => new CachingRepository<Session>(sp.GetRequiredService<ProtectedSessionRepository>()));
        services.AddSingleton(sp => sp.GetRequiredService<IRepositoryFactory>().GetRepository<Session>("Session.json"));
        services.AddSingleton<TlsPinningConfigFactory>();
        services.AddSingleton<TlsPinningHandlerFactory>();

        services.AddTransient<AuthorizationHandler>();
        services.AddTransient<OfflineHandler>();
        services.AddTransient<ChunkedTransferEncodingHandler>();

        services.AddSingleton<CryptographyTimeProvider>();
        services.AddTransient<CryptographyTimeProvisionHandler>();

        services.AddSingleton<IPgpTransformerFactory, PgpTransformerFactory>();
        services.AddSingleton<IKeyPassphraseProvider, KeyPassphraseProvider>();

        services.AddSingleton<ProtectedKeyPassphraseRepository>();
        services.AddSingleton<IProtectedRepository<KeyPassphrases>>(sp => new CachingRepository<KeyPassphrases>(
            sp.GetRequiredService<ProtectedKeyPassphraseRepository>()));
        services.AddSingleton(sp => sp.GetRequiredService<IRepositoryFactory>()
            .GetRepository<KeyPassphrases>("KeyPassphrases.json"));

        services.AddSingleton<TlsPinningReportClient>();
        services.AddSingleton<ITlsPinningReportClient>(provider =>
            new CachingTlsPinningReportClient(
                new SafeTlsPinningReportClient(
                    provider.GetRequiredService<TlsPinningReportClient>())));
        services.AddSingleton<Func<ITlsPinningReportClient>>(provider => provider.GetRequiredService<ITlsPinningReportClient>);

        services.AddSingleton<IUserClient, UserClient>();
        services.AddSingleton<IVolumeCreationParametersFactory, VolumeCreationParametersFactory>();
        services.AddSingleton<IVolumeClient, VolumeClient>();
        services.AddSingleton<IDeviceCreationParametersFactory, DeviceCreationParametersFactory>();
        services.AddSingleton<IDeviceClient, DeviceClient>();
        services.AddSingleton<IContactService, ContactService>();
        services.AddSingleton<ISharedWithMeClient, SharedWithMeClient>();
        services.AddSingleton<ICoreFeatureClient, CoreFeatureClient>();

        services.AddSingleton<IPhotoHashProvider, PhotoHashProvider>();
        services.AddSingleton<IPhotoDuplicateService, PhotoDuplicateService>();

        services.AddApiHttpClient(SdkHttpClientName, GetDriveSdkBaseAddress, GetDriveApiNumberOfRetries, _ => Timeout.InfiniteTimeSpan)
            .EnableAuthorization()
            ;

        services.AddApiHttpClients(AuthHttpClientName, GetAuthBaseAddress, GetDefaultNumberOfRetries, GetDefaultTimeout)
            .AddApiClient<IAuthenticationApiClient>()
            .AddApiClient<ISessionApiClient>()
            ;

        // Without retries, as the polling interval of web sign-in is the retry
        services.AddApiHttpClients(WebSignInHttpClientName, GetAuthBaseAddress, numberOfRetriesSelector: _ => 0, GetDefaultTimeout)
            .AddApiClient<IWebSignInApiClient>()
            ;

        services.AddApiHttpClients(PaymentsHttpClientName, GetPaymentsBaseAddress, GetDefaultNumberOfRetries, GetDefaultTimeout)
            .AddApiClient<IPaymentsApiClient>()
            ;

        services.AddApiHttpClients(CoreHttpClientName, GetCoreBaseAddress, GetDefaultNumberOfRetries, GetDefaultTimeout)
            .AddApiClient<IUserApiClient>()
            .AddApiClient<IAddressApiClient>()
            .AddApiClient<IKeyApiClient>()
            .AddApiClient<ISettingsApiClient>()
            .AddApiClient<ICoreEventApiClient>()
            .AddApiClient<ICoreFeatureApiClient>()
            ;

        services.AddApiHttpClients(TlsPinningReportHttpClientName, GetCoreBaseAddress, GetDefaultNumberOfRetries, GetDefaultTimeout)
            .AddApiClient<ITlsPinningReportApiClient>();

        services.AddApiHttpClients(DriveHttpClientName, GetDriveBaseAddress, GetDriveApiNumberOfRetries, GetDefaultTimeout)
            .AddApiClient<IVolumeApiClient>()
            .AddApiClient<IVolumeEventApiClient>()
            .AddApiClient<IDeviceApiClient>()
            .AddApiClient<IShareApiClient>()
            .AddApiClient<ILinkApiClient>()
            .AddApiClient<IFolderApiClient>()
            .AddApiClient<IPhotoApiClient>()
            ;

        services.AddApiHttpClients(
                DriveHttpClientName + NonCriticalHttpClientNameSuffix,
                GetDriveBaseAddress,
                numberOfRetriesSelector: _ => 0,
                GetDefaultTimeout,
                useOfflinePolicy: false)
            .AddApiClient<IDriveUserApiClient>()
            ;

        services.AddApiHttpClients(
                FeatureHttpClientName + NonCriticalHttpClientNameSuffix,
                GetFeatureBaseAddress,
                numberOfRetriesSelector: _ => 0,
                GetDefaultTimeout,
                useOfflinePolicy: false)
            .AddApiClient<IFeatureApiClient>()
            ;

        services.AddApiHttpClients(
                ContactsHttpClientName + NonCriticalHttpClientNameSuffix,
                GetContactsBaseAddress,
                numberOfRetriesSelector: _ => 0,
                GetDefaultTimeout,
                useOfflinePolicy: false)
            .AddApiClient<IContactApiClient>()
            ;

        services.AddApiHttpClients(
                DataHttpClientName + NonCriticalHttpClientNameSuffix,
                GetDataBaseAddress,
                numberOfRetriesSelector: _ => 0,
                GetDefaultTimeout,
                useOfflinePolicy: false)
            .AddApiClient<ITelemetryApiClient>()
            .AddApiClient<IObservabilityApiClient>()
            ;

        services.AddSingleton<IAddressKeyProvider, AddressKeyProvider>();
        services.AddSingleton<IProtonAccountClient, SdkAccountClient>();
        services.AddSingleton(provider => new Func<IAddressKeyProvider>(provider.GetRequiredService<IAddressKeyProvider>));
        services.AddSingleton<ICryptographyService, CryptographyService>();
        services.AddSingleton<IRemoteNodeService, RemoteNodeService>();
        services.AddSingleton<IAlbumNodeService, AlbumNodeService>();

        services.AddSingleton<IBugReportClient, BugReportClient>();

        services.AddSingleton<CoreEventClient>();
        services.AddSingleton<ICoreEventClient>(provider => provider.GetRequiredService<CoreEventClient>());
        services.AddSingleton<ICoreEventProvider>(provider => provider.GetRequiredService<CoreEventClient>());

        services.AddSingleton<UserAddressChangeHandler>();

        services.AddSingleton<VolumeEventClient>();
        services.AddSingleton<IVolumeEventClient>(provider => provider.GetRequiredService<VolumeEventClient>());

        return services;

        static Uri GetAuthBaseAddress(DriveApiConfig config) => EnsureEndsWithSlash(config.AuthBaseUrl, "Missing Auth base URL.");
        static Uri GetCoreBaseAddress(DriveApiConfig config) => EnsureEndsWithSlash(config.CoreBaseUrl, "Missing Core base URL.");
        static Uri GetFeatureBaseAddress(DriveApiConfig config) => EnsureEndsWithSlash(config.FeatureBaseUrl, "Missing Feature base URL.");
        static Uri GetContactsBaseAddress(DriveApiConfig config) => EnsureEndsWithSlash(config.ContactsBaseUrl, "Missing Contacts base URL.");
        static Uri GetDataBaseAddress(DriveApiConfig config) => EnsureEndsWithSlash(config.DataBaseUrl, "Missing Data base URL.");
        static Uri GetDriveBaseAddress(DriveApiConfig config) => EnsureEndsWithSlash(config.DriveBaseUrl, "Missing Drive base URL.");
        static Uri GetDriveSdkBaseAddress(DriveApiConfig config) => EnsureEndsWithSlash(config.DriveSdkBaseUrl, "Missing Drive SDK base URL.");
        static Uri GetPaymentsBaseAddress(DriveApiConfig config) => EnsureEndsWithSlash(config.PaymentsBaseUrl, "Missing Payments base URL.");

        static int GetDefaultNumberOfRetries(DriveApiConfig config) => config.DefaultNumberOfRetries;
        static int GetDriveApiNumberOfRetries(DriveApiConfig config) => config.DriveApiNumberOfRetries;

        static TimeSpan GetDefaultTimeout(DriveApiConfig config) => config.Timeout;
    }

    public static void InitializeApiClients(this IServiceProvider provider)
    {
        // UserAddressChangeHandler is not directly referenced, therefore it is instantiated explicitly
        provider.GetRequiredService<UserAddressChangeHandler>();

        PgpConfiguration.DefaultTimeProviderOverride = provider.GetRequiredService<CryptographyTimeProvider>();
    }

    private static ApiClientBuilder AddApiHttpClients(
        this IServiceCollection services,
        string name,
        Func<DriveApiConfig, Uri> baseAddressSelector,
        Func<DriveApiConfig, int> numberOfRetriesSelector,
        Func<DriveApiConfig, TimeSpan> timeoutSelector,
        bool useOfflinePolicy = true)
    {
        services.AddApiHttpClient(name, baseAddressSelector, numberOfRetriesSelector, timeoutSelector, useOfflinePolicy);

        // Separate configuration for Refit that excludes the trailing slash
        var refitHttpClientBuilder = services.AddApiHttpClient(
            name + RefitHttpClientNameSuffix,
            driveApiConfig =>
            {
                var uri = baseAddressSelector.Invoke(driveApiConfig);
                var uriBuilder = new UriBuilder(uri) { Path = uri.AbsolutePath.TrimEnd('/') };
                return uriBuilder.Uri;
            },
            numberOfRetriesSelector,
            timeoutSelector,
            useOfflinePolicy);

        return new ApiClientBuilder(refitHttpClientBuilder);
    }

    private static Uri EnsureEndsWithSlash(Uri? uri, string errorMessage)
    {
        if (uri is null)
        {
            throw new InvalidOperationException(errorMessage);
        }

        var path = uri.AbsolutePath.EndsWith('/') ? uri.AbsolutePath : uri.AbsolutePath + "/";

        var uriBuilder = new UriBuilder(uri) { Path = path };

        return uriBuilder.Uri;
    }

    private static IHttpClientBuilder AddApiHttpClient(
        this IServiceCollection services,
        string name,
        Func<DriveApiConfig, Uri> baseAddressSelector,
        Func<DriveApiConfig, int> numberOfRetriesSelector,
        Func<DriveApiConfig, TimeSpan> timeoutSelector,
        bool useOfflinePolicy = true)
    {
        return services
            .AddHttpClient(
                name,
                (provider, httpClient) =>
                {
                    var config = provider.GetRequiredService<DriveApiConfig>();
                    var languageProvider = provider.GetRequiredService<ILanguageProvider>();
                    var culture = languageProvider.GetCulture();

                    httpClient.BaseAddress = baseAddressSelector.Invoke(config);
                    httpClient.DefaultRequestHeaders.AddApiRequestHeaders(config, culture);
                    httpClient.DefaultRequestHeaders.TransferEncodingChunked = false;

                    // Make sure the HttpClient does not interfere with the TimeoutHandler
                    httpClient.Timeout = Timeout.InfiniteTimeSpan;
                })
            .ApplyHttpClientPrimaryHandler(name)
            .ConfigureHttpClient(numberOfRetriesSelector, timeoutSelector, useOfflinePolicy);
    }

    /// <summary>
    /// Adds authorization header to the request. The <see cref="AuthorizationHandler"/> will take care
    /// of adding required value and other authorization related headers.
    /// </summary>
    /// <remarks>
    /// Make sure the <see cref="AuthorizationHandler"/> is added to the chain of HTTP request handlers.
    /// </remarks>
    private static void EnableAuthorization(this IHttpClientBuilder builder)
    {
        builder.ConfigureHttpClient((_, client) => client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer"));
    }

    private sealed class ProtonApiUrlParameterFormatter : DefaultUrlParameterFormatter
    {
        public override string? Format(object? parameterValue, ICustomAttributeProvider attributeProvider, Type type)
        {
            if (parameterValue is bool booleanValue)
            {
                return booleanValue ? "1" : "0";
            }

            return base.Format(parameterValue, attributeProvider, type);
        }
    }

    private sealed class ApiClientBuilder
    {
        private readonly IHttpClientBuilder _builder;

        public ApiClientBuilder(IHttpClientBuilder builder)
        {
            _builder = builder;
        }

        public ApiClientBuilder AddApiClient<T>()
            where T : class
        {
            _builder.Services.AddSingleton(_ => RequestBuilder.ForType<T>(DefaultRefitSettings));

            _builder.Services.AddTransient(sp =>
            {
                var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
                var httpClient = httpClientFactory.CreateClient(_builder.Name);

                return RestService.For(httpClient, sp.GetRequiredService<IRequestBuilder<T>>());
            });

            return this;
        }
    }
}
