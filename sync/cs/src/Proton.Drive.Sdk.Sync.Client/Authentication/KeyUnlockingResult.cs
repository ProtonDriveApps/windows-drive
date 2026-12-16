namespace Proton.Drive.Sdk.Sync.Client.Authentication;

internal enum KeyUnlockingResult
{
    Unlocked,

    /// <summary>
    /// The stored key passphrases unlock the user keys, but not the primary key of the default address, for example
    /// a key of the legacy scheme, or a key whose passphrase, decrypted with the user keys, does not unlock it.
    /// The key passphrases have been cleared.
    /// </summary>
    PrimaryAddressKeyLocked,

    /// <summary>
    /// The session is gone, for example ended implicitly while the user's keys were being unlocked. The key passphrases are left as they are.
    /// </summary>
    NoSession,
}
