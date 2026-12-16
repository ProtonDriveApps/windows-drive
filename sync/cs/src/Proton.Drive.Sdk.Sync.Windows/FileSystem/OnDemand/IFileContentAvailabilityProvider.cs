namespace Proton.Drive.Sdk.Sync.Windows.FileSystem.OnDemand;

internal interface IFileContentAvailabilityProvider
{
    FileContentAvailability GetContentAvailability(string path);
}
