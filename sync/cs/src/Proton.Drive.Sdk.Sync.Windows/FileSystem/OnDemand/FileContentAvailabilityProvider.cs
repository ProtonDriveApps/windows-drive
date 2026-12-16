using Proton.Drive.Sdk.Sync.Windows.FileSystem.Client;
using Proton.Drive.Shared.Extensions;
using Proton.Drive.Shared.IO;

namespace Proton.Drive.Sdk.Sync.Windows.FileSystem.OnDemand;

internal sealed class FileContentAvailabilityProvider : IFileContentAvailabilityProvider
{
    public FileContentAvailability GetContentAvailability(string path)
    {
        try
        {
            using var file = FileSystemObject.Open(
                path,
                FileMode.Open,
                FileSystemFileAccess.ReadAttributes,
                FileShare.ReadWrite | FileShare.Delete,
                FileOptions.None);

            var isDirectory = (file.Attributes & FileAttributes.Directory) == FileAttributes.Directory;

            if (isDirectory)
            {
                return FileContentAvailability.Directory;
            }

            return GetContentAvailability(file.GetPlaceholderState());
        }
        catch (Exception ex) when (ex.IsFileAccessException())
        {
            // Expected when the file is deleted or renamed after Explorer listed it
            return FileContentAvailability.Unknown;
        }
    }

    internal static FileContentAvailability GetContentAvailability(PlaceholderState placeholderState)
    {
        if (placeholderState is PlaceholderState.Invalid)
        {
            return FileContentAvailability.Unknown;
        }

        const PlaceholderState notFullyLocalStates = PlaceholderState.Placeholder | PlaceholderState.PartiallyOnDisk;

        return (placeholderState & notFullyLocalStates) == notFullyLocalStates
            ? FileContentAvailability.NotFullyLocal
            : FileContentAvailability.Local;
    }
}
