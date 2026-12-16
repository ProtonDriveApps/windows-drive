using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Sync.Agent.Services;
using Proton.Drive.Shared.Configuration;
using Proton.Drive.Shared.Extensions;

namespace Proton.Drive.Sdk.Sync.Agent;

/// <summary>
/// Deletes data files left behind by removed features.
/// </summary>
/// <remarks>
/// Runs on every start, so that a file that could not be deleted is deleted on a later start.
/// Once the files are gone, it only looks them up in the app data folder.
/// </remarks>
internal sealed class ObsoleteDataFileDeletionService : IStartableService
{
    private static readonly string[] ObsoleteDataFileNamePatterns =
    [
        "FileConsistencyGuard.sqlite*",
        "FileConsistencyGuardSettings.json",
    ];

    private readonly AppConfig _appConfig;
    private readonly ILogger<ObsoleteDataFileDeletionService> _logger;

    public ObsoleteDataFileDeletionService(AppConfig appConfig, ILogger<ObsoleteDataFileDeletionService> logger)
    {
        _appConfig = appConfig;
        _logger = logger;
    }

    Task IStartableService.StartAsync(CancellationToken cancellationToken)
    {
        DeleteObsoleteDataFiles(cancellationToken);

        return Task.CompletedTask;
    }

    private void DeleteObsoleteDataFiles(CancellationToken cancellationToken)
    {
        foreach (var filePath in GetObsoleteDataFilePaths())
        {
            cancellationToken.ThrowIfCancellationRequested();

            TryDeleteFile(filePath);
        }
    }

    private IReadOnlyList<string> GetObsoleteDataFilePaths()
    {
        try
        {
            return ObsoleteDataFileNamePatterns
                .SelectMany(pattern => Directory.EnumerateFiles(_appConfig.AppDataPath, pattern, SearchOption.TopDirectoryOnly))
                .ToList();
        }
        catch (Exception ex) when (ex.IsFileAccessException())
        {
            _logger.LogWarning("Failed to look for obsolete data files: {Error}", ex.Message);

            return [];
        }
    }

    private void TryDeleteFile(string filePath)
    {
        var fileName = Path.GetFileName(filePath);

        try
        {
            File.Delete(filePath);

            _logger.LogInformation("Deleted obsolete data file \"{FileName}\"", fileName);
        }
        catch (Exception ex) when (ex.IsFileAccessException())
        {
            // The other files are still deleted, and this one is retried on the next start
            _logger.LogWarning("Failed to delete obsolete data file \"{FileName}\": {Error}", fileName, ex.Message);
        }
    }
}
