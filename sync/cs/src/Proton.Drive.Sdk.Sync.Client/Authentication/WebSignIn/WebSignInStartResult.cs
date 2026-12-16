using System.Diagnostics.CodeAnalysis;

namespace Proton.Drive.Sdk.Sync.Client.Authentication.WebSignIn;

public sealed class WebSignInStartResult
{
    private WebSignInStartResult(Uri? signInUrl, StartSessionResult? failure)
    {
        SignInUrl = signInUrl;
        Failure = failure;
    }

    /// <summary>
    /// The URL the user opens in the browser. It carries the key, so it is never logged.
    /// </summary>
    public Uri? SignInUrl { get; }

    public StartSessionResult? Failure { get; }

    [MemberNotNullWhen(true, nameof(SignInUrl))]
    [MemberNotNullWhen(false, nameof(Failure))]
    public bool IsStarted => SignInUrl is not null;

    /// <inheritdoc/>
    /// <remarks>Leaves out the sign-in URL, which is secret.</remarks>
    public override string ToString()
    {
        return IsStarted ? "Started" : $"Failed: {Failure.Response.Code}";
    }

    internal static WebSignInStartResult Started(Uri signInUrl) => new(signInUrl, failure: null);

    internal static WebSignInStartResult Failed(StartSessionResult failure) => new(signInUrl: null, failure);
}
