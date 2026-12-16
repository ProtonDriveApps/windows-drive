namespace Proton.Drive.Shared.Reporting;

/// <summary>
/// Removes personal data from text before it is sent in an error report. Paths and user data look different on each platform,
/// so each platform provides its own implementation.
/// </summary>
public interface IErrorReportPiiSanitizer
{
    string? Sanitize(string? text);
}
