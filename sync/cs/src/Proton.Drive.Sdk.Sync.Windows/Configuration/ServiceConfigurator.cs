using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Sync.Shared.Authentication;
using Proton.Drive.Sdk.Sync.Shared.Diagnostics.Metrics.Thumbnails;
using Proton.Drive.Sdk.Sync.Shared.FileSystem;
using Proton.Drive.Sdk.Sync.Shared.FileSystem.Integration;
using Proton.Drive.Sdk.Sync.Shared.FileSystem.Metadata;
using Proton.Drive.Sdk.Sync.Shared.FileSystem.Metadata.GoogleTakeout;
using Proton.Drive.Sdk.Sync.Shared.FileSystem.Metadata.LivePhoto;
using Proton.Drive.Sdk.Sync.Shared.FileSystem.Metadata.QuickTime;
using Proton.Drive.Sdk.Sync.Shared.FileSystem.OnDemand;
using Proton.Drive.Sdk.Sync.Shared.FileSystem.Photos;
using Proton.Drive.Sdk.Sync.Shared.FileSystem.Thumbnails;
using Proton.Drive.Sdk.Sync.Windows.FileSystem.Client;
using Proton.Drive.Sdk.Sync.Windows.FileSystem.Integration;
using Proton.Drive.Sdk.Sync.Windows.FileSystem.Metadata;
using Proton.Drive.Sdk.Sync.Windows.FileSystem.OnDemand;
using Proton.Drive.Sdk.Sync.Windows.FileSystem.Thumbnails;
using Proton.Drive.Sdk.Sync.Windows.Reporting;
using Proton.Drive.Sdk.Sync.Windows.Shell;
using Proton.Drive.Sdk.Sync.Windows.Shell.Thumbnails;
using Proton.Drive.Shared.Configuration;
using Proton.Drive.Shared.Features;
using Proton.Drive.Shared.Reporting;
using Proton.Drive.Shared.Telemetry;

namespace Proton.Drive.Sdk.Sync.Windows.Configuration;

public static class ServiceConfigurator
{
    extension(IServiceCollection services)
    {
        public IServiceCollection AddWindowsSyncServices()
        {
            services.TryAddSingleton(TimeProvider.System);
            services.AddSingleton<IFileContentAvailabilityProvider, FileContentAvailabilityProvider>();
            services.AddSingleton<IPlaceholderThumbnailSource, RemotePlaceholderThumbnailSource>();
            services.AddSingleton<PlaceholderThumbnailProviderClassFactory>();
            services.AddSingleton<ThumbnailProviderClassRegistration>();
            services.AddSingleton<WicThumbnailDecoder>();

            services.AddSingleton(provider => new PlaceholderThumbnailProviderRegistration(
                provider.GetRequiredService<PlaceholderThumbnailProviderClassFactory>(),
                provider.GetRequiredService<ThumbnailProviderClassRegistration>(),
                provider.GetRequiredService<ILogger<PlaceholderThumbnailProviderRegistration>>()));

            services.AddSingleton<ISystemInfoProvider, SystemInfoProvider>();
            services.AddSingleton<ILocalVolumeInfoProvider, VolumeInfoProvider>();
            services.AddSingleton<IOpenByFileIdSupportVerifier, OpenByFileIdSupportVerifier>();
            services.AddSingleton<ILocalFolderService, LocalFolderService>();
            services.AddSingleton<IFileSystemIdentityProvider<long>, FileSystemIdentityProvider>();
            services.AddSingleton<IReadOnlyFileAttributeRemover, ReadOnlyFileAttributeRemover>();
            services.AddSingleton<IPlaceholderToRegularItemConverter, PlaceholderToRegularItemConverter>();
            services.AddSingleton<INonSyncablePathProvider, NonSyncablePathProvider>();

            services.AddSingleton<IErrorReportPiiSanitizer>(provider =>
            {
                var appConfig = provider.GetRequiredService<AppConfig>();

                return new WindowsErrorReportPiiSanitizer(
                    [appConfig.AppDataPath, appConfig.AppFolderPath],
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    Environment.UserName,
                    Environment.MachineName);
            });

            services.AddSingleton<ISyncFolderStructureProtector>(provider =>
                    new SafeSyncFolderStructureProtectorDecorator(
                        new LoggingSyncFolderStructureProtectorDecorator(
                            provider.GetRequiredService<ILogger<LoggingSyncFolderStructureProtectorDecorator>>(),
                            new NtfsPermissionsBasedSyncFolderStructureProtector(
                                provider.GetRequiredService<ILogger<NtfsPermissionsBasedSyncFolderStructureProtector>>()))));

            services.AddSingleton<IShellSyncFolderRegistry, Win32ShellSyncFolderRegistry>();
            services.AddSingleton<IFolderAppearanceCustomizer, Win32FolderAppearanceCustomizer>();

            services.AddSingleton<CloudFilterSyncRootRegistry>();
            services.AddSingleton<IOnDemandSyncRootRegistry>(provider => provider.GetRequiredService<CloudFilterSyncRootRegistry>());
            services.AddSingleton<ISessionStateAware>(provider => provider.GetRequiredService<CloudFilterSyncRootRegistry>());
            services.AddSingleton<IFeatureFlagsAware>(provider => provider.GetRequiredService<CloudFilterSyncRootRegistry>());

            services.AddSingleton<WinRtFileMetadataExtractor>();
            services.AddSingleton<QuickTimeFileMetadataExtractor>();

            services.AddSingleton<ILivePhotoFileDetector, LivePhotoFileDetector>()
                .AddSingleton<IFileMetadataGenerator>(provider =>
                    new TelemetryFileMetadataGeneratorDecorator(
                        new LivePhotoMetadataExtractingDecorator(
                            new GoogleTakeoutMetadataExtractingDecorator(
                                new QuickTimeFileMetadataExtractingDecorator(
                                    provider.GetRequiredService<WinRtFileMetadataExtractor>(),
                                    provider.GetRequiredService<QuickTimeFileMetadataExtractor>()),
                                provider.GetRequiredService<IGoogleTakeoutMetadataExtractor>()),
                            provider.GetRequiredService<ILivePhotoFileDetector>()),
                        provider.GetRequiredService<IErrorCounter>(),
                        provider.GetRequiredService<ILogger<TelemetryFileMetadataGeneratorDecorator>>()));

            services.AddSingleton<Win32ThumbnailGenerator>();
            services.AddSingleton<SkiaThumbnailGenerator>();

            services.AddSingleton<IThumbnailGenerator>(provider =>
                    new LivePhotoThumbnailExtractingDecorator(
                        provider.GetRequiredService<ILivePhotoFileDetector>(),
                        new DispatchingThumbnailGenerator(
                            [
                                new TelemetryThumbnailGeneratorDecorator(
                                    provider.GetRequiredService<Win32ThumbnailGenerator>(),
                                    ThumbnailGenerationMethod.Win32,
                                    provider.GetRequiredService<IThumbnailGenerationMetricsCollector>(),
                                    provider.GetRequiredService<ILogger<TelemetryThumbnailGeneratorDecorator>>()),
                                new TelemetryThumbnailGeneratorDecorator(
                                    provider.GetRequiredService<SkiaThumbnailGenerator>(),
                                    ThumbnailGenerationMethod.Skia,
                                    provider.GetRequiredService<IThumbnailGenerationMetricsCollector>(),
                                    provider.GetRequiredService<ILogger<TelemetryThumbnailGeneratorDecorator>>()),
                            ],
                            provider.GetRequiredService<ILogger<IThumbnailGenerator>>())));

            services.AddSingleton<IPhotoTagsGenerator, PhotoTagsGenerator>();

            services.AddSingleton<ILocalFileSystemClientFactory, LocalFileSystemClientFactory>();
            services.AddSingleton<ILocalEventLogClientFactory, LocalEventLogClientFactory>();

            return services;
        }
    }
}
