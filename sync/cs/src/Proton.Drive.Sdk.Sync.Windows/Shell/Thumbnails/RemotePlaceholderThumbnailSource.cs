using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Sync.Shared;
using Proton.Drive.Sdk.Sync.Shared.FileSystem;
using Proton.Drive.Shared.Configuration;
using Proton.Drive.Shared.Logging;

namespace Proton.Drive.Sdk.Sync.Windows.Shell.Thumbnails;

internal sealed class RemotePlaceholderThumbnailSource
    : IPlaceholderThumbnailSource
{
    private static readonly TimeSpan DefaultRetrievalTimeout = TimeSpan.FromSeconds(5);

    private readonly TimeSpan _retrievalTimeout;
    private readonly IRemoteIdsFromLocalPathProvider _remoteIdsFromLocalPathProvider;
    private readonly IRemoteThumbnailProvider _thumbnailProvider;
    private readonly WicThumbnailDecoder _thumbnailDecoder;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RemotePlaceholderThumbnailSource> _logger;

    public RemotePlaceholderThumbnailSource(
        AppConfig appConfig,
        IRemoteIdsFromLocalPathProvider remoteIdsFromLocalPathProvider,
        IRemoteThumbnailProvider thumbnailProvider,
        WicThumbnailDecoder thumbnailDecoder,
        TimeProvider timeProvider,
        ILogger<RemotePlaceholderThumbnailSource> logger)
    {
        _retrievalTimeout = appConfig.ThumbnailRetrievalTimeout <= TimeSpan.Zero ? DefaultRetrievalTimeout : appConfig.ThumbnailRetrievalTimeout;
        _remoteIdsFromLocalPathProvider = remoteIdsFromLocalPathProvider;
        _thumbnailProvider = thumbnailProvider;
        _thumbnailDecoder = thumbnailDecoder;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<PlaceholderThumbnailResult> GetThumbnailAsync(string filePath, int maxEdgeLength, CancellationToken cancellationToken)
    {
        using var timeoutSource = new CancellationTokenSource(_retrievalTimeout, _timeProvider);

        using var linkedTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);

        try
        {
            var start = Stopwatch.GetTimestamp();

            // WaitAsync bounds the wait even when a callee does not observe the token,
            // e.g. the remote ID lookup runs on the sync service's serial scheduler with its own token.
            // The abandoned call keeps running: if it fails later, the app reports it as an unobserved task exception (Sentry).
            var remoteIdsOrDefault = await _remoteIdsFromLocalPathProvider
                .GetRemoteIdsOrDefaultAsync(filePath, linkedTokenSource.Token)
                .WaitAsync(linkedTokenSource.Token)
                .ConfigureAwait(false);

            if (remoteIdsOrDefault is not { } remoteIds)
            {
                _logger.LogInformation(
                    "Thumbnail cannot be provided: remote ID not found for file path: \"{Path}\"",
                    _logger.GetSensitiveValueForLogging(filePath));
                return PlaceholderThumbnailResult.Failure(PlaceholderThumbnailFailure.TemporarilyUnavailable);
            }

            _logger.LogDebug(
                "Thumbnail remote ID found for file path \"{Path}\" in {ElapsedTime} ms",
                filePath,
                Stopwatch.GetElapsedTime(start).TotalMilliseconds);

            start = Stopwatch.GetTimestamp();

            var thumbnailBytesOrDefault = await _thumbnailProvider
                .GetThumbnailOrDefaultAsync(remoteIds, linkedTokenSource.Token)
                .WaitAsync(linkedTokenSource.Token)
                .ConfigureAwait(false);

            if (thumbnailBytesOrDefault is not { } thumbnailBytes)
            {
                // When the timeout cancels the block download, the SDK can report it as a failed thumbnail
                // instead of throwing, so the missing thumbnail is not taken as permanent
                if (linkedTokenSource.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    _logger.LogInformation("Thumbnail cannot be provided: timeout {Timeout} expired", _retrievalTimeout);
                    return PlaceholderThumbnailResult.Failure(PlaceholderThumbnailFailure.TemporarilyUnavailable);
                }

                _logger.LogDebug(
                    "Thumbnail cannot be provided: thumbnail not found for file path: \"{Path}\"",
                    filePath);
                return PlaceholderThumbnailResult.Failure(PlaceholderThumbnailFailure.PermanentlyUnavailable);
            }

            _logger.LogDebug(
                "Thumbnail bytes for file path \"{Path}\" retrieved in {ElapsedTime} ms",
                filePath,
                Stopwatch.GetElapsedTime(start).TotalMilliseconds);

            linkedTokenSource.Token.ThrowIfCancellationRequested();

            var result = _thumbnailDecoder.DecodeOrDefault(thumbnailBytes, maxEdgeLength);

            return result is not null
                ? PlaceholderThumbnailResult.Success(result)
                : PlaceholderThumbnailResult.Failure(PlaceholderThumbnailFailure.PermanentlyUnavailable);
        }
        catch (OperationCanceledException) when (linkedTokenSource.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogInformation("Thumbnail cannot be provided: timeout {Timeout} expired", _retrievalTimeout);
            return PlaceholderThumbnailResult.Failure(PlaceholderThumbnailFailure.TemporarilyUnavailable);
        }
        catch (FileSystemClientException exception) when (IsTemporary(exception.ErrorCode))
        {
            _logger.LogInformation("Thumbnail cannot be provided: remote request failed with {ErrorCode}", exception.ErrorCode);
            return PlaceholderThumbnailResult.Failure(PlaceholderThumbnailFailure.TemporarilyUnavailable);
        }
    }

    private static bool IsTemporary(FileSystemErrorCode errorCode)
    {
        return errorCode is FileSystemErrorCode.Offline
            or FileSystemErrorCode.NetworkError
            or FileSystemErrorCode.ServerError
            or FileSystemErrorCode.TimedOut
            or FileSystemErrorCode.RateLimited;
    }
}
