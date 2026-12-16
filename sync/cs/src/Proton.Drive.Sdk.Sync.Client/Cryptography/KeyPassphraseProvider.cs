using System.Collections.Immutable;
using System.Security;
using Microsoft.Extensions.Logging;
using Proton.Drive.Shared.Repository;

namespace Proton.Drive.Sdk.Sync.Client.Cryptography;

internal sealed class KeyPassphraseProvider : IKeyPassphraseProvider
{
    /// <summary>
    /// Key ID under which a passphrase for all keys is stored. Not a real key ID:
    /// <see cref="AddressKeyProvider"/> tries every stored passphrase when none is mapped to the key being unlocked.
    /// </summary>
    internal const string AllKeysPassphraseKeyId = "*";

    private readonly IKeyApiClient _keyApiClient;
    private readonly ICryptographyService _cryptographyService;
    private readonly IProtectedRepository<KeyPassphrases> _repository;
    private readonly ILogger<KeyPassphraseProvider> _logger;

    public KeyPassphraseProvider(
        IKeyApiClient keyApiClient,
        ICryptographyService cryptographyService,
        IProtectedRepository<KeyPassphrases> repository,
        ILogger<KeyPassphraseProvider> logger)
    {
        _keyApiClient = keyApiClient;
        _cryptographyService = cryptographyService;
        _repository = repository;
        _logger = logger;
    }

    public bool ContainsAtLeastOnePassphrase => Passphrases.Count > 0;

    private IReadOnlyDictionary<string, ReadOnlyMemory<byte>> Passphrases
    {
        get => _repository.Get()?.Passphrases ?? ImmutableDictionary<string, ReadOnlyMemory<byte>>.Empty;
        set
        {
            _repository.Set(new KeyPassphrases(value));

            if (!value.Any())
            {
                _logger.LogDebug("Key passphrases cleared");
            }
            else
            {
                foreach (var key in value.Keys)
                {
                    _logger.LogDebug("Key passphrase added for key ID={KeyId}", key);
                }
            }
        }
    }

    public async Task CalculatePassphrasesAsync(SecureString password, CancellationToken cancellationToken)
    {
        var keySaltListResponse = await _keyApiClient.GetKeySaltsAsync(cancellationToken).ThrowOnFailure().ConfigureAwait(false);

        Passphrases = keySaltListResponse.KeySalts
            .Where(x => x.Value is not null)
            .ToImmutableDictionary(
                keySalt => keySalt.KeyId,
                keySalt => _cryptographyService.DeriveSecretFromPassword(password, Convert.FromBase64String(keySalt.Value!)));
    }

    public void SetPassphraseForAllKeys(ReadOnlyMemory<byte> passphrase)
    {
        // Copied, as the caller may zero its buffer
        Passphrases = ImmutableDictionary<string, ReadOnlyMemory<byte>>.Empty.Add(AllKeysPassphraseKeyId, passphrase.ToArray());
    }

    public void ClearPassphrases()
    {
        Passphrases = ImmutableDictionary<string, ReadOnlyMemory<byte>>.Empty;
    }

    public IReadOnlyDictionary<string, ReadOnlyMemory<byte>> GetPassphrases()
    {
        return Passphrases;
    }
}
