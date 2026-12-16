namespace Proton.Drive.Sdk.Sync.Windows.FileSystem.OnDemand;

internal enum FileContentAvailability
{
    Unknown,
    Directory,
    Local,

    /// <summary>
    /// The placeholder content is not fully present locally. Some of it can be on disk.
    /// </summary>
    NotFullyLocal,
}
