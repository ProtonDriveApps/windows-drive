namespace Proton.Drive.Sdk.Sync.Client.Authentication;

/// <summary>
/// Completes unlocking the user's keys with the key passphrases stored by the sign-in method, the last step of signing in.
/// </summary>
internal interface IKeyUnlockingCompletion
{
    /// <summary>
    /// Clears the cached user addresses, checks that the stored key passphrases unlock the primary key of the
    /// default address, and then clears <see cref="Session.IsDataUnlockingPending"/> on the session read again from the store.
    /// </summary>
    /// <remarks>
    /// A wrong key passphrase usually fails before the address key is checked: no stored passphrase unlocks a user key,
    /// and <see cref="Cryptography.KeyPassphraseUnavailableException"/> is thrown. That, a <see cref="System.Security.Cryptography.CryptographicException"/>
    /// (no active user key, or an address key token that does not decrypt) and API failures are thrown with the key
    /// passphrases left stored and the data unlocking left pending, so that the sign-in method decides whether the user
    /// can try again or the session is ended, which also clears the key passphrases.
    /// </remarks>
    Task<KeyUnlockingResult> CompleteAsync(CancellationToken cancellationToken);
}
