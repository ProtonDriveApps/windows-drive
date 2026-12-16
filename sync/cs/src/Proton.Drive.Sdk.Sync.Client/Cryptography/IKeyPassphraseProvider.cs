using System.Security;

namespace Proton.Drive.Sdk.Sync.Client.Cryptography;

internal interface IKeyPassphraseProvider
{
    bool ContainsAtLeastOnePassphrase { get; }
    Task CalculatePassphrasesAsync(SecureString password, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the stored passphrases with one passphrase that is tried for every key
    /// </summary>
    void SetPassphraseForAllKeys(ReadOnlyMemory<byte> passphrase);

    void ClearPassphrases();
    IReadOnlyDictionary<string, ReadOnlyMemory<byte>> GetPassphrases();
}
