using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Sync.Agent.Services;
using Proton.Drive.Sdk.Sync.Windows.Shell.Thumbnails;

namespace Proton.Drive.App.Windows.SystemIntegration;

internal sealed class PlaceholderThumbnailProviderService : IStartableService, IStoppableService
{
    private readonly PlaceholderThumbnailProviderRegistration _registration;
    private readonly ILogger<PlaceholderThumbnailProviderService> _logger;

    public PlaceholderThumbnailProviderService(
        PlaceholderThumbnailProviderRegistration registration,
        ILogger<PlaceholderThumbnailProviderService> logger)
    {
        _registration = registration;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            // COM requires an MTA thread here:
            // the caller's thread depends on service order and may be the STA UI thread.
            await Task.Run(_registration.Register, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning("Thumbnail provider service failed to start: {Message} 0x{HResult:X8}", exception.Message, exception.HResult);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // COM requires an MTA thread here
        await Task.Run(_registration.Dispose, CancellationToken.None).ConfigureAwait(false);
    }
}
