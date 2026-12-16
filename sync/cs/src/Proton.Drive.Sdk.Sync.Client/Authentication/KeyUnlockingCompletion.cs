using Proton.Drive.Sdk.Sync.Client.Cryptography;

namespace Proton.Drive.Sdk.Sync.Client.Authentication;

internal sealed class KeyUnlockingCompletion : IKeyUnlockingCompletion
{
    private readonly IAddressKeyProvider _addressKeyProvider;
    private readonly IKeyPassphraseProvider _keyPassphraseProvider;
    private readonly ISessionStore _sessionStore;

    public KeyUnlockingCompletion(IAddressKeyProvider addressKeyProvider, IKeyPassphraseProvider keyPassphraseProvider, ISessionStore sessionStore)
    {
        _addressKeyProvider = addressKeyProvider;
        _keyPassphraseProvider = keyPassphraseProvider;
        _sessionStore = sessionStore;
    }

    public async Task<KeyUnlockingResult> CompleteAsync(CancellationToken cancellationToken)
    {
        // The cached addresses were unlocked with the previous key passphrases, if any
        _addressKeyProvider.ClearUserAddressesCache();

        var address = await _addressKeyProvider.GetUserDefaultAddressAsync(cancellationToken).ConfigureAwait(false);

        if (!address.GetPrimaryKey().PrivateKeyIsUnlocked)
        {
            _keyPassphraseProvider.ClearPassphrases();

            return KeyUnlockingResult.PrimaryAddressKeyLocked;
        }

        // The session is read again, as requests unlocking the data might have refreshed it
        var session = _sessionStore.GetSession();
        if (session == null)
        {
            return KeyUnlockingResult.NoSession;
        }

        _sessionStore.SetSession(session with { IsDataUnlockingPending = false });

        return KeyUnlockingResult.Unlocked;
    }
}
