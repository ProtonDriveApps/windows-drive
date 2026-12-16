using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Proton.Cryptography;

namespace Proton.Drive.Sdk.Sync.Client.Authentication.WebSignIn;

/// <summary>
/// Decrypts the payload the web page pushes with the forked session: Base64 of the nonce, the ciphertext and the tag
/// that <see cref="AesGcmDecrypter"/> reads, encrypted with AES-256-GCM using the key of the sign-in URL and the associated data <c>fork</c>.
/// The plaintext is a JSON object whose <c>keyPassword</c> is the key passphrase.
/// </summary>
internal static class WebSignInPayloadDecrypter
{
    /// <summary>
    /// The API's own limit of the payload's length, so that a payload with more fields than <c>keyPassword</c> is not rejected.
    /// Checked before decoding, so that an oversized payload is never decoded.
    /// </summary>
    public const int MaxPayloadLength = 16_384;

    private static ReadOnlySpan<byte> AssociatedData => "fork"u8;

    /// <summary>
    /// Decrypts the payload and returns the UTF-8 bytes of the key passphrase, which the caller zeroes once used.
    /// </summary>
    /// <exception cref="CryptographicException">The payload is missing, too long, malformed, or does not decrypt with the key.</exception>
    public static byte[] DecryptKeyPassphrase(string? payload, ReadOnlySpan<byte> key)
    {
        if (payload is null)
        {
            throw new CryptographicException("The forked session has no payload");
        }

        if (payload.Length > MaxPayloadLength)
        {
            throw new CryptographicException("The payload of the forked session is too long");
        }

        byte[] blob;
        try
        {
            blob = Convert.FromBase64String(payload);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("The payload of the forked session is not Base64", ex);
        }

        // Throws when the blob is too short to contain a nonce and a tag
        var plaintext = new byte[AesGcmDecrypter.GetPlaintextLength(blob.Length)];
        try
        {
            AesGcmDecrypter.Decrypt(key, blob, plaintext, AssociatedData);

            // The key passphrase is deserialized to a managed string that cannot be zeroed; it lives until collected
            var keyPassphrase = Deserialize(plaintext).KeyPassword
                ?? throw new CryptographicException("The payload of the forked session has no key passphrase");

            return Encoding.UTF8.GetBytes(keyPassphrase);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static Payload Deserialize(ReadOnlySpan<byte> plaintext)
    {
        try
        {
            return JsonSerializer.Deserialize<Payload>(plaintext)
                ?? throw new CryptographicException("The payload of the forked session is not a JSON object");
        }
        catch (JsonException ex)
        {
            throw new CryptographicException("The payload of the forked session is not valid JSON", ex);
        }
    }

    private sealed record Payload
    {
        [JsonPropertyName("keyPassword")]
        public string? KeyPassword { get; init; }
    }
}
