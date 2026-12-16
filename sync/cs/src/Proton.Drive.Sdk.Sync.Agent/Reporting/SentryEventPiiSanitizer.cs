using Proton.Drive.Shared.Reporting;

namespace Proton.Drive.Sdk.Sync.Agent.Reporting;

/// <summary>
/// Applies the platform's <see cref="IErrorReportPiiSanitizer"/> to every part of a Sentry event or breadcrumb that can contain personal data.
/// </summary>
internal sealed class SentryEventPiiSanitizer
{
    private readonly IErrorReportPiiSanitizer _piiSanitizer;

    public SentryEventPiiSanitizer(IErrorReportPiiSanitizer piiSanitizer)
    {
        _piiSanitizer = piiSanitizer;
    }

    public SentryEvent Sanitize(SentryEvent sentryEvent)
    {
        if (sentryEvent.Message is { } message)
        {
            message.Message = _piiSanitizer.Sanitize(message.Message);
            message.Formatted = _piiSanitizer.Sanitize(message.Formatted);
        }

        foreach (var exception in sentryEvent.SentryExceptions ?? [])
        {
            exception.Value = _piiSanitizer.Sanitize(exception.Value);
        }

        // Module paths contain the username when the app is installed per user
        foreach (var image in sentryEvent.DebugImages ?? [])
        {
            image.CodeFile = _piiSanitizer.Sanitize(image.CodeFile);
        }

        return sentryEvent;
    }

    // Sentry records the message of every captured exception as a breadcrumb, which is sent with later events.
    // Data values are cleaned too, because other breadcrumbs can carry the same text there.
    public Breadcrumb Sanitize(Breadcrumb breadcrumb)
    {
        if (breadcrumb.Message is null && breadcrumb.Data is null)
        {
            return breadcrumb;
        }

        var data = breadcrumb.Data?.ToDictionary(pair => pair.Key, pair => _piiSanitizer.Sanitize(pair.Value) ?? pair.Value);

        return new Breadcrumb(_piiSanitizer.Sanitize(breadcrumb.Message) ?? string.Empty, breadcrumb.Type ?? "default", data, breadcrumb.Category, breadcrumb.Level);
    }
}
