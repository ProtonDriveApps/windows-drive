using System.Text.Json.Serialization;

namespace Proton.Drive.Shared.Features;

[JsonConverter(typeof(JsonStringEnumConverter<Feature>))]
public enum Feature
{
    DriveAlbumsDisabled,
    DriveCryptoEncryptBlocksWithPgpAead,
    DriveCryptoEncryptBlocksWithPgpAeadDisabled,
    DriveDownloadVerificationDisabled,
    DrivePhotosUploadDisabled,
    DriveSmallFileUpload,
    DriveSharingDisabled,
    DriveSharingEditingDisabled,
    DriveUploadVerificationDisabled,
    DriveWindowsBulkDeletionSquashingDisabled,
    DriveWindowsDeviceEventHandlingDisabled,

    // Not used any more. Kept so that the feature flags cached by earlier versions still load, until these flags are retired.
    [Obsolete]
    DriveWindowsFileConsistencyGuard,
    [Obsolete]
    DriveWindowsFileConsistencyGuardDownloadWave1,
    [Obsolete]
    DriveWindowsFileConsistencyGuardDownloadWave2,
    [Obsolete]
    DriveWindowsFileConsistencyGuardSanitization,
    [Obsolete]
    DriveWindowsForceMigrationToVolumeEvents,

    DriveWindowsOffers,
    DriveWindowsOffersSystemNotificationPopup,
    DriveWindowsPlaceholderThumbnails,
    DriveWindowsPlaceholderThumbnailsDisabled,
    DriveWindowsSdkMigrationPart1Disabled,
    DriveWindowsStorageOptimizationDisabled,
    DriveWindowsTwoPassUpdateDetectionDisabled,
}
