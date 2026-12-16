using System.Security;

namespace Proton.Drive.Sdk.Sync.Client.Authentication;

/// <summary>
/// The login password held to unlock the data after the second factor. A password that is discarded is disposed,
/// so that it does not stay in memory until garbage collected.
/// Not thread-safe: its owner, <see cref="ClientAuthenticationService"/>, is not called concurrently.
/// </summary>
internal sealed class HeldLoginPassword
{
    private SecureString? _password;

    /// <summary>
    /// Holds the password, which this instance then owns, discarding the one held before, if any.
    /// </summary>
    public void Hold(SecureString password)
    {
        Discard();
        _password = password;
    }

    /// <summary>
    /// Stops holding the password and returns it, if any. The caller then owns it and disposes it.
    /// </summary>
    public SecureString? Take()
    {
        var password = _password;
        _password = null;

        return password;
    }

    public void Discard()
    {
        Take()?.Dispose();
    }
}
