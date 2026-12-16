using System.Net;
using System.Security;
using Microsoft.Extensions.Logging;
using Proton.Cryptography.Srp;
using Proton.Drive.Sdk.Sync.Client.Authentication.Contracts;
using Proton.Drive.Sdk.Sync.Client.Authentication.Contracts.Fido2;
using Proton.Drive.Sdk.Sync.Client.Authentication.Srp;
using Proton.Drive.Sdk.Sync.Client.Cryptography;
using Proton.Drive.Shared.Authentication;
using Proton.Drive.Shared.Client;
using Proton.Drive.Shared.Extensions;

namespace Proton.Drive.Sdk.Sync.Client.Authentication;

internal sealed class ClientAuthenticationService : IClientAuthenticationService
{
    private const int ServerEphemeralLength = 2048;

    private readonly IAuthenticationApiClient _authenticationApiClient;
    private readonly ISrpClientFactory _srpClientFactory;
    private readonly IUnauthenticatedSessionCreator _unauthenticatedSessionCreator;
    private readonly IKeyUnlockingCompletion _keyUnlockingCompletion;
    private readonly IKeyPassphraseProvider _keyPassphraseProvider;
    private readonly ISessionService _sessionService;
    private readonly ISessionStore _sessionStore;
    private readonly ILogger<ClientAuthenticationService> _logger;
    private readonly HeldLoginPassword _heldLoginPassword = new();

    public ClientAuthenticationService(
        IAuthenticationApiClient authenticationApiClient,
        ISrpClientFactory srpClientFactory,
        IUnauthenticatedSessionCreator unauthenticatedSessionCreator,
        IKeyUnlockingCompletion keyUnlockingCompletion,
        IKeyPassphraseProvider keyPassphraseProvider,
        ISessionService sessionService,
        ISessionStore sessionStore,
        ILogger<ClientAuthenticationService> logger)
    {
        _authenticationApiClient = authenticationApiClient;
        _srpClientFactory = srpClientFactory;
        _unauthenticatedSessionCreator = unauthenticatedSessionCreator;
        _keyUnlockingCompletion = keyUnlockingCompletion;
        _keyPassphraseProvider = keyPassphraseProvider;
        _sessionService = sessionService;
        _sessionStore = sessionStore;
        _logger = logger;
    }

    public async Task<StartSessionResult> AuthenticateWithPasswordAsync(NetworkCredential credential, CancellationToken cancellationToken)
    {
        // A new sign-in must not unlock the data with the login password of the previous attempt
        DiscardHeldPassword();

        var unauthenticatedSessionResponse = await _unauthenticatedSessionCreator.CreateAsync(cancellationToken).ConfigureAwait(false);
        if (!unauthenticatedSessionResponse.Succeeded)
        {
            return StartSessionResult.Failure(StartSessionResultCode.SignInRequired, unauthenticatedSessionResponse);
        }

        var authRequestData = new AuthInfoRequest { Username = credential.UserName };
        var authInfo = await _authenticationApiClient.GetAuthInfoAsync(authRequestData, cancellationToken).Safe().ConfigureAwait(false);
        if (!authInfo.Succeeded)
        {
            return AbandonUnauthenticatedSession(authInfo);
        }

        var srpClient = _srpClientFactory.Create(credential, authInfo);
        var srpClientHandshake = srpClient.ComputeHandshake(Convert.FromBase64String(authInfo.ServerEphemeral), ServerEphemeralLength);
        try
        {
            var authData = new AuthRequest
            {
                ClientEphemeral = Convert.ToBase64String(srpClientHandshake.Ephemeral),
                ClientProof = Convert.ToBase64String(srpClientHandshake.Proof),
                SrpSession = authInfo.SrpSession,
                Username = credential.UserName,
            };

            var response = await _authenticationApiClient.LoginAsync(authData, cancellationToken).Safe().ConfigureAwait(false);
            if (!response.Succeeded)
            {
                return AbandonUnauthenticatedSession(response);
            }

            if (!srpClientHandshake.TryComputeSharedKey(Convert.FromBase64String(response.ServerProof)))
            {
                _logger.LogWarning("Invalid server proof");

                return AbandonUnauthenticatedSession(new ApiResponse { Code = ResponseCode.SrpError });
            }

            var session = new Session
            {
                Id = response.SessionId,
                UserId = response.UserId,
                AccessToken = response.AccessToken,
                RefreshToken = response.RefreshToken,
                Scopes = response.Scopes,
                MultiFactorEnabled = (response.MultipleFactor?.Methods ?? default) != default,
                MultiFactor = response.MultipleFactor,
                PasswordMode = response.PasswordMode,
                IsDataUnlockingPending = true,
            };

            _sessionStore.SetSession(session);

            if (session.PasswordMode != PasswordMode.Dual)
            {
                if (!session.MultiFactorEnabled)
                {
                    // The credential returns a new copy of the password, which is cleared from memory once used
                    using var password = credential.SecurePassword;

                    return await UnlockDataAsync(password, cancellationToken).ConfigureAwait(false);
                }

                _heldLoginPassword.Hold(credential.SecurePassword);
            }
        }
        catch (SrpException ex)
        {
            _logger.LogError("SRP calculation failed: {Error}", ex.CombinedMessage());

            return AbandonUnauthenticatedSession(new ApiResponse { Code = ResponseCode.SrpError });
        }

        return FinishSignIn();

        StartSessionResult AbandonUnauthenticatedSession(ApiResponse response)
        {
            // We can safely abandon unauthenticated sessions, they are ephemeral JWE sessions
            // that are not persisted in the database.
            _sessionStore.SetSession(null);

            return StartSessionResult.Failure(StartSessionResultCode.SignInRequired, response);
        }
    }

    public Task<StartSessionResult> AuthenticateWithTotpAsync(string totp, CancellationToken cancellationToken)
    {
        var authRequest = new MultiFactorAuthenticationRequest { Totp = totp };

        return FinishTwoFactorAuthenticationAsync(authRequest, cancellationToken);
    }

    public Task<StartSessionResult> AuthenticateWithFido2Async(Fido2AssertionResult fido2Response, CancellationToken cancellationToken)
    {
        var authRequest = new MultiFactorAuthenticationRequest
        {
            Fido2Response = new Fido2Response
            {
                AuthenticationOptions = fido2Response.AuthenticationOptions,
                ClientData = fido2Response.ClientData,
                AuthenticatorData = fido2Response.AuthenticatorData,
                Signature = fido2Response.Signature,
                CredentialId = [.. fido2Response.CredentialId],
            },
        };

        return FinishTwoFactorAuthenticationAsync(authRequest, cancellationToken);
    }

    public async Task<StartSessionResult> UnlockDataAsync(SecureString dataPassword, CancellationToken cancellationToken)
    {
        var session = _sessionStore.GetSession();
        if (session == null)
        {
            return StartSessionResult.Failure(StartSessionResultCode.SignInRequired);
        }

        var passwordMode = session.PasswordMode;

        try
        {
            await _keyPassphraseProvider.CalculatePassphrasesAsync(dataPassword, cancellationToken).ConfigureAwait(false);

            var unlockingResult = await _keyUnlockingCompletion.CompleteAsync(cancellationToken).ConfigureAwait(false);

            switch (unlockingResult)
            {
                case KeyUnlockingResult.Unlocked:
                    break;

                case KeyUnlockingResult.PrimaryAddressKeyLocked:
                    return passwordMode == PasswordMode.Dual
                        ? IncorrectDataPasswordResult()
                        : StartSessionResult.Failure(
                            StartSessionResultCode.Failure,
                            new ApiResponse
                            {
                                Code = ResponseCode.IncorrectLoginCredentials,
                                Error = "Could not decrypt primary address key",
                            });

                case KeyUnlockingResult.NoSession:
                    return StartSessionResult.Failure(StartSessionResultCode.SignInRequired);
            }
        }
        catch (KeyPassphraseUnavailableException ex) when (passwordMode == PasswordMode.Dual)
        {
            // A user key does not decrypt, most likely because the data password is wrong, so the user can enter it again.
            // In single-password mode, the login password has already been verified, so entering it again would not help.
            _logger.LogWarning("Data password does not decrypt the user keys: {ErrorMessage}", ex.Message);

            _keyPassphraseProvider.ClearPassphrases();

            return IncorrectDataPasswordResult();
        }
        catch (Exception ex) when (ex.IsDriveClientException())
        {
            // A safeguard: unlocking after the second factor has already taken the held login password
            DiscardHeldPassword();
            await _sessionService.EndSessionAsync().ConfigureAwait(false);

            return StartSessionResult.Failure(
                StartSessionResultCode.Failure,
                new ApiResponse
                {
                    Code = ResponseCode.Unknown,
                    Error = (ex is ApiException apiException) ? apiException.Message : null,
                });
        }

        return FinishSignIn();
    }

    public void DiscardHeldPassword()
    {
        _heldLoginPassword.Discard();
    }

    private static StartSessionResult IncorrectDataPasswordResult()
    {
        return StartSessionResult.Failure(
            StartSessionResultCode.DataPasswordRequired,
            new ApiResponse
            {
                Code = ResponseCode.IncorrectLoginCredentials,
                Error = "Incorrect mailbox password. Please try again",
            });
    }

    private async Task<StartSessionResult> FinishTwoFactorAuthenticationAsync(MultiFactorAuthenticationRequest authRequest, CancellationToken cancellationToken)
    {
        var session = _sessionStore.GetSession();
        if (session == null)
        {
            return StartSessionResult.Failure(StartSessionResultCode.SignInRequired);
        }

        var response = await _authenticationApiClient.LoginAsync(authRequest, cancellationToken).Safe().ConfigureAwait(false);
        if (!response.Succeeded)
        {
            // Failed FIDO2 authentication attempt resets the session.
            // Failed TOTP authentication attempt does not reset the session and can be retried.
            if (response.Code == ResponseCode.IncorrectLoginCredentials && authRequest.Totp is not null && session.MultiFactor is not null)
            {
                return StartSessionResult.SecondFactorAuthenticationRequired(session.MultiFactor, response);
            }

            DiscardHeldPassword();
            await _sessionService.EndSessionAsync().ConfigureAwait(false);

            return StartSessionResult.Failure(StartSessionResultCode.SignInRequired, response);
        }

        // The held login password unlocks the data once. Whatever the outcome, the user enters it again to retry
        using var heldLoginPassword = _heldLoginPassword.Take();

        // The session is read again, as the API might have ended it when rejecting the request
        session = _sessionStore.GetSession();
        if (session == null)
        {
            return StartSessionResult.Failure(StartSessionResultCode.SignInRequired);
        }

        session = session with { Scopes = response.Scopes, MultiFactorEnabled = false };
        _sessionStore.SetSession(session);

        if (session.PasswordMode != PasswordMode.Dual && heldLoginPassword != null)
        {
            return await UnlockDataAsync(heldLoginPassword, cancellationToken).ConfigureAwait(false);
        }

        return FinishSignIn();
    }

    private StartSessionResult FinishSignIn()
    {
        var session = _sessionStore.GetSession();
        if (session == null)
        {
            return StartSessionResult.Failure(StartSessionResultCode.SignInRequired);
        }

        if (SignInCompletion.GetPendingStepResult(session, _keyPassphraseProvider) is { } pendingStepResult)
        {
            return pendingStepResult;
        }

        // A safeguard: unlocking after the second factor has already taken the held login password
        DiscardHeldPassword();

        // The sign-in has completed, the session is started by ISessionService.StartSessionAsync
        return StartSessionResult.Success(session);
    }
}
