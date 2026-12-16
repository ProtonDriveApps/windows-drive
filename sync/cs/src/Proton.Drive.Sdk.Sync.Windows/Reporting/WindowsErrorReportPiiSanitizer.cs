using System.Text.RegularExpressions;
using Proton.Drive.Shared.Reporting;

namespace Proton.Drive.Sdk.Sync.Windows.Reporting;

/// <summary>
/// Removes quoted Windows paths, as .NET IO exceptions write them, the user's folders, and the user and machine names.
/// Paths inside the app's own folders are kept, which helps diagnose the error.
/// </summary>
internal sealed partial class WindowsErrorReportPiiSanitizer : IErrorReportPiiSanitizer
{
    public const string RedactedPath = "<private>";
    public const string RedactedUserName = "<user>";
    public const string RedactedMachineName = "<machine>";
    public const string RedactedLocalAppDataPath = "<%LOCALAPPDATA%>";
    public const string RedactedUserProfilePath = "<%USERPROFILE%>";

    // Shorter names would also replace parts of common words
    private const int MinSanitizedNameLength = 4;

    // A drive letter or UNC path
    private const string PathStartPattern = @"(?:[A-Za-z]:\\|\\\\)";

    private readonly IReadOnlyList<string> _appFolderPaths;
    private readonly IReadOnlyList<(string Value, string Replacement)> _replacements;

    internal WindowsErrorReportPiiSanitizer(IEnumerable<string> appFolderPaths, string localAppDataPath, string userProfilePath, string userName, string machineName)
    {
        _appFolderPaths =
        [
            .. appFolderPaths
                .Where(path => path.Length > 0)
                .Select(Path.TrimEndingDirectorySeparator),
        ];

        // The local app data folder is inside the user profile, so it goes first.
        // The longer name goes first, so that a machine name containing the username is replaced as a whole.
        _replacements =
        [
            (Path.TrimEndingDirectorySeparator(localAppDataPath), RedactedLocalAppDataPath),
            (Path.TrimEndingDirectorySeparator(userProfilePath), RedactedUserProfilePath),
            .. new[] { (userName, RedactedUserName), (machineName, RedactedMachineName) }
                .Where(name => name.Item1.Length >= MinSanitizedNameLength)
                .OrderByDescending(name => name.Item1.Length),
        ];
    }

    public string? Sanitize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var result = QuotedPathPattern().Replace(text, match => IsAppFilePath(match.Groups["path"].Value) ? match.Value : $"'{RedactedPath}'");

        foreach (var (value, replacement) in _replacements)
        {
            if (value.Length > 0)
            {
                result = result.Replace(value, replacement, StringComparison.OrdinalIgnoreCase);
            }
        }

        return result;
    }

    // File names may contain quotes ("Kids' photos"), so a path ends at the last quote before the next quoted path or the end of the line.
    // Messages of aggregated exceptions contain several paths, and each one must be judged on its own.
    [GeneratedRegex("'(?<path>" + PathStartPattern + "(?:(?!'" + PathStartPattern + ").)*)'(?!" + PathStartPattern + ")")]
    private static partial Regex QuotedPathPattern();

    private bool IsAppFilePath(string path)
    {
        // The app's own file names never contain quotes, so a quote means the match ran on into other quoted text, which may be personal
        return !path.Contains('\'') && _appFolderPaths.Any(folderPath => path.StartsWith(folderPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }
}
