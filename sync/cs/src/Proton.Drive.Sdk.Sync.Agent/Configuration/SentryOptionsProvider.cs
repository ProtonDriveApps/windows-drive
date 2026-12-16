using Proton.Drive.Sdk.Sync.Agent.Reporting;
using Proton.Drive.Sdk.Sync.Client.Configuration;
using Proton.Drive.Shared.Reporting;

namespace Proton.Drive.Sdk.Sync.Agent.Configuration;

internal sealed class SentryOptionsProvider
{
    private readonly DriveApiConfig _driveApiConfig;
    private readonly IErrorReportPiiSanitizer _piiSanitizer;
    private readonly IErrorReportingHttpClientConfigurator _httpClientConfigurator;

    public SentryOptionsProvider(DriveApiConfig driveApiConfig, IErrorReportPiiSanitizer piiSanitizer, IErrorReportingHttpClientConfigurator httpClientConfigurator)
    {
        _driveApiConfig = driveApiConfig;
        _piiSanitizer = piiSanitizer;
        _httpClientConfigurator = httpClientConfigurator;
    }

    public SentryOptions GetOptions()
    {
        ArgumentNullException.ThrowIfNull(_driveApiConfig.CoreBaseUrl);

        var baseUrlHost = _driveApiConfig.CoreBaseUrl.Host;
        var publicKey = _driveApiConfig.SentryDsnPublicKey;
        var projectId = _driveApiConfig.SentryDsnProjectId;

        var options = new SentryOptions
        {
            Dsn = $"https://{publicKey}@{baseUrlHost}/core/v4/reports/sentry/{projectId}",
            Release = _driveApiConfig.ClientVersion,
            Environment = "production",
            AttachStacktrace = true,
            SendClientReports = false,
            CreateHttpMessageHandler = _httpClientConfigurator.CreateHttpMessageHandler,
            ConfigureClient = _httpClientConfigurator.ConfigureHttpClient,
            AutoSessionTracking = false, // Disable Sentry's "Release Health" feature.
            IsGlobalModeEnabled = true, // Enabling this option is recommended for client applications only. It ensures all threads use the same global scope.
        };

        var sentryEventPiiSanitizer = new SentryEventPiiSanitizer(_piiSanitizer);

        options.SetBeforeSend(sentryEventPiiSanitizer.Sanitize);
        options.SetBeforeBreadcrumb(sentryEventPiiSanitizer.Sanitize);

        options.DisableDuplicateEventDetection();

#if DEBUG
        options.Environment = "debug";
#endif

        return options;
    }
}
