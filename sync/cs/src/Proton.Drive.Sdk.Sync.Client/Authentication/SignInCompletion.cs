using Proton.Drive.Sdk.Sync.Client.Cryptography;

namespace Proton.Drive.Sdk.Sync.Client.Authentication;

/// <summary>
/// Signing in has completed when the second factor authentication is not pending and the data is unlocked.
/// </summary>
internal static class SignInCompletion
{
    private enum PendingStep
    {
        None,
        SecondFactorAuthentication,
        DataUnlocking,
    }

    public static bool IsCompleted(Session session, IKeyPassphraseProvider keyPassphraseProvider)
    {
        return GetPendingStep(session, keyPassphraseProvider) is PendingStep.None;
    }

    /// <summary>
    /// Gets the result requesting the pending sign-in step, or null when signing in has completed.
    /// </summary>
    public static StartSessionResult? GetPendingStepResult(Session session, IKeyPassphraseProvider keyPassphraseProvider)
    {
        return GetPendingStep(session, keyPassphraseProvider) switch
        {
            PendingStep.SecondFactorAuthentication => StartSessionResult.SecondFactorAuthenticationRequired(session.MultiFactor),
            PendingStep.DataUnlocking => StartSessionResult.Failure(StartSessionResultCode.DataPasswordRequired),
            _ => null,
        };
    }

    private static PendingStep GetPendingStep(Session session, IKeyPassphraseProvider keyPassphraseProvider)
    {
        if (session.IsSecondFactorAuthenticationPending)
        {
            return PendingStep.SecondFactorAuthentication;
        }

        // Key passphrases are calculated when unlocking data, whichever the password mode
        if (session.IsDataUnlockingPending || !keyPassphraseProvider.ContainsAtLeastOnePassphrase)
        {
            return PendingStep.DataUnlocking;
        }

        return PendingStep.None;
    }
}
