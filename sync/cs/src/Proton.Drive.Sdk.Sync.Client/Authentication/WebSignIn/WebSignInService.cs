using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Sync.Client.Authentication.Contracts;
using Proton.Drive.Sdk.Sync.Client.Configuration;
using Proton.Drive.Sdk.Sync.Client.Cryptography;
using Proton.Drive.Shared.Client;

namespace Proton.Drive.Sdk.Sync.Client.Authentication.WebSignIn;

internal sealed class WebSignInService : IWebSignInService
{
    /// <summary>
    /// The length of the key for AES-256-GCM, with which the web page encrypts the payload
    /// </summary>
    private const int KeyLength = 32;

    private readonly IWebSignInApiClient _webSignInApiClient;
    private readonly IUnauthenticatedSessionCreator _unauthenticatedSessionCreator;
    private readonly IKeyUnlockingCompletion _keyUnlockingCompletion;
    private readonly IKeyPassphraseProvider _keyPassphraseProvider;
    private readonly ISessionService _sessionService;
    private readonly ISessionStore _sessionStore;
    private readonly WebSignInUrlBuilder _urlBuilder;
    private readonly ILogger<WebSignInService> _logger;

    private Attempt? _attempt;

    public WebSignInService(
        IWebSignInApiClient webSignInApiClient,
        IUnauthenticatedSessionCreator unauthenticatedSessionCreator,
        IKeyUnlockingCompletion keyUnlockingCompletion,
        IKeyPassphraseProvider keyPassphraseProvider,
        ISessionService sessionService,
        ISessionStore sessionStore,
        WebSignInUrlBuilder urlBuilder,
        ILogger<WebSignInService> logger)
    {
        _webSignInApiClient = webSignInApiClient;
        _unauthenticatedSessionCreator = unauthenticatedSessionCreator;
        _keyUnlockingCompletion = keyUnlockingCompletion;
        _keyPassphraseProvider = keyPassphraseProvider;
        _sessionService = sessionService;
        _sessionStore = sessionStore;
        _urlBuilder = urlBuilder;
        _logger = logger;
    }

    public bool IsAvailable => _urlBuilder.IsAvailable;

    public async Task<WebSignInStartResult> StartAsync(CancellationToken cancellationToken)
    {
        // Checked before the previous session is ended, so that starting has no effect when the sign-in URL cannot be built
        if (!_urlBuilder.IsAvailable)
        {
            throw new InvalidOperationException("Web sign-in is not available");
        }

        EndAttempt();

        var unauthenticatedSessionResponse = await _unauthenticatedSessionCreator.CreateAsync(cancellationToken).ConfigureAwait(false);
        if (!unauthenticatedSessionResponse.Succeeded)
        {
            _logger.LogWarning("Web sign-in could not create the unauthenticated session: {ErrorCode}", unauthenticatedSessionResponse.Code);

            return WebSignInStartResult.Failed(StartSessionResult.Failure(StartSessionResultCode.SignInRequired, unauthenticatedSessionResponse));
        }

        // Kept from now on, so that ending the attempt abandons the unauthenticated session
        var attempt = new Attempt(unauthenticatedSessionResponse.SessionId);
        _attempt = attempt;

        string userCode;
        try
        {
            var response = await _webSignInApiClient.RequestSessionForkAsync(cancellationToken).ThrowOnFailure().ConfigureAwait(false);

            attempt.Selector = response.Selector;
            userCode = response.UserCode;
        }
        catch (ApiException ex)
        {
            _logger.LogWarning("Web sign-in could not request the session fork: {ErrorCode} {ErrorMessage}", ex.ResponseCode, ex.Message);

            EndAttempt();

            return WebSignInStartResult.Failed(StartSessionResult.Failure(StartSessionResultCode.SignInRequired, GetFailureResponse(ex)));
        }

        attempt.Key = RandomNumberGenerator.GetBytes(KeyLength);

        var signInUrl = _urlBuilder.Build(userCode, attempt.Key);

        _logger.LogInformation("Web sign-in started");

        return WebSignInStartResult.Started(signInUrl);
    }

    public async Task<WebSignInCheckResult> CheckAsync(CancellationToken cancellationToken)
    {
        if (_attempt is not { Selector: { } selector } attempt)
        {
            _logger.LogWarning("Web sign-in has no attempt waiting for the forked session");

            return WebSignInCheckResult.Failed(WebSignInResponses.Failed);
        }

        ForkedSessionResponse response;
        try
        {
            response = await _webSignInApiClient.GetForkedSessionAsync(selector, cancellationToken).ThrowOnFailure().ConfigureAwait(false);
        }
        catch (ApiException ex) when (IsNotSignedInYet(ex))
        {
            return WebSignInCheckResult.NotSignedInYet;
        }
        catch (ApiException ex) when (TransientHttpFailure.IsTransient(ex))
        {
            _logger.LogInformation("Web sign-in check failed transiently: {ErrorCode} {ErrorMessage}", ex.ResponseCode, ex.Message);

            return WebSignInCheckResult.NotSignedInYet;
        }
        catch (ApiException ex)
        {
            _logger.LogWarning("Web sign-in check failed: {ErrorCode} {ErrorMessage}", ex.ResponseCode, ex.Message);

            EndAttempt();

            return WebSignInCheckResult.Failed(GetFailureResponse(ex));
        }

        // The API has deleted the fork, so cancellation is no longer observed until the forked session is set,
        // as a session dropped here would exist only on the API
        if (!TryCreateForkedSession(response, out var session))
        {
            EndAttempt();

            return WebSignInCheckResult.Failed(WebSignInResponses.Failed);
        }

        // Replacing the unauthenticated session abandons it. The forked session is authenticated, so it is persisted.
        _sessionStore.SetSession(session);

        attempt.Selector = null;
        attempt.Payload = response.Payload;
        attempt.IsForkedSessionSet = true;

        // The rest of the app assumes that the user has access to their own account, as after password sign-in
        if (response.AccessType is not (null or ForkedSessionResponse.OwnAccessType))
        {
            _logger.LogWarning("Web sign-in received a forked session with access type {AccessType}, ending it", response.AccessType);

            EndAttempt();
            await _sessionService.EndSessionAsync().ConfigureAwait(false);

            return WebSignInCheckResult.Failed(WebSignInResponses.Failed);
        }

        _logger.LogInformation("Web sign-in retrieved the forked session with ID=\"{SessionId}\"", session.Id);

        return WebSignInCheckResult.Retrieved;
    }

    public async Task<StartSessionResult> CompleteAsync(CancellationToken cancellationToken)
    {
        if (_attempt is not { IsForkedSessionSet: true, Key: { } key } attempt)
        {
            _logger.LogWarning("Web sign-in has no forked session to complete signing in with");

            return StartSessionResult.Failure(StartSessionResultCode.SignInRequired, WebSignInResponses.Failed);
        }

        var keyPassphrase = TryDecryptKeyPassphrase(attempt.Payload, key);

        // The key is no longer needed, whether the payload decrypted or not
        EndAttempt();

        if (keyPassphrase is null)
        {
            return await EndSessionAsync(WebSignInResponses.Failed).ConfigureAwait(false);
        }

        try
        {
            // The web page hands over one key passphrase for the account, so no key salts are requested
            _keyPassphraseProvider.SetPassphraseForAllKeys(keyPassphrase);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyPassphrase);
        }

        KeyUnlockingResult unlockingResult;
        try
        {
            unlockingResult = await _keyUnlockingCompletion.CompleteAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex.IsDriveClientException())
        {
            _logger.LogWarning("Web sign-in could not unlock the user's keys: {ErrorType} {ErrorMessage}", ex.GetType().Name, ex.Message);

            _keyPassphraseProvider.ClearPassphrases();

            return await EndSessionAsync(ex is ApiException apiException ? GetFailureResponse(apiException) : WebSignInResponses.Failed)
                .ConfigureAwait(false);
        }

        switch (unlockingResult)
        {
            case KeyUnlockingResult.Unlocked:
                break;

            case KeyUnlockingResult.PrimaryAddressKeyLocked:
                _logger.LogWarning("Web sign-in key passphrase does not unlock the primary key of the default address");

                return await EndSessionAsync(WebSignInResponses.Failed).ConfigureAwait(false);

            case KeyUnlockingResult.NoSession:
                return StartSessionResult.Failure(StartSessionResultCode.SignInRequired);
        }

        var session = _sessionStore.GetSession();
        if (session is null)
        {
            return StartSessionResult.Failure(StartSessionResultCode.SignInRequired);
        }

        if (!SignInCompletion.IsCompleted(session, _keyPassphraseProvider))
        {
            _logger.LogWarning("Web sign-in has not completed after unlocking the user's keys");

            return await EndSessionAsync(WebSignInResponses.Failed).ConfigureAwait(false);
        }

        _logger.LogInformation("Web sign-in completed");

        // The sign-in has completed, the session is started by ISessionService.StartSessionAsync
        return StartSessionResult.Success(session);
    }

    public void EndAttempt()
    {
        var attempt = _attempt;
        if (attempt is null)
        {
            return;
        }

        _attempt = null;

        if (attempt.Key is { } key)
        {
            CryptographicOperations.ZeroMemory(key);
        }

        // Unauthenticated sessions are ephemeral on the API, so they are abandoned without a request.
        // Any other session, including the forked one, is left to be ended as an incomplete sign-in is.
        if (_sessionStore.GetSession()?.Id == attempt.UnauthenticatedSessionId)
        {
            _sessionStore.SetSession(null);
        }
    }

    /// <summary>
    /// Gets the API's response when the API reported the failure with a message for the user, as only the API is trusted
    /// to provide a message suitable for displaying in the UI, and the failure's own code and message when the request
    /// got no response, so that the user can tell that the app cannot reach the API, as when creating the unauthenticated
    /// session fails. Otherwise gets <see cref="WebSignInResponses.Failed"/>.
    /// </summary>
    private static ApiResponse GetFailureResponse(ApiException exception)
    {
        return exception.IsMessageAuthoritative || TransientHttpFailure.IsWithoutResponse(exception)
            ? new ApiResponse { Code = exception.ResponseCode, Error = exception.Message }
            : WebSignInResponses.Failed;
    }

    /// <summary>
    /// The API answers the same for an unknown, expired or already retrieved selector
    /// </summary>
    private static bool IsNotSignedInYet(ApiException exception)
    {
        return exception is { HttpStatusCode: HttpStatusCode.UnprocessableEntity, ResponseCode: ResponseCode.InvalidValue };
    }

    private bool TryCreateForkedSession(ForkedSessionResponse response, [NotNullWhen(true)] out Session? session)
    {
        session = null;

        try
        {
            if (response.Scopes.Count == 0)
            {
                // A session without scopes would be taken for an unauthenticated one, neither persisted nor ended on the API
                _logger.LogWarning("Web sign-in received a forked session without scopes");

                return false;
            }

            session = new Session
            {
                Id = response.SessionId,
                UserId = response.UserId,
                AccessToken = response.AccessToken,
                RefreshToken = response.RefreshToken,
                Scopes = response.Scopes,
                PasswordMode = PasswordMode.Single,
                MultiFactorEnabled = false,
                IsDataUnlockingPending = true,
            };

            return true;
        }
        catch (ApiException ex)
        {
            _logger.LogWarning("Web sign-in received an incomplete forked session: {ErrorMessage}", ex.Message);

            return false;
        }
    }

    private byte[]? TryDecryptKeyPassphrase(string? payload, byte[] key)
    {
        try
        {
            return WebSignInPayloadDecrypter.DecryptKeyPassphrase(payload, key);
        }
        catch (CryptographicException ex)
        {
            _logger.LogWarning("Web sign-in could not decrypt the payload of the forked session: {ErrorMessage}", ex.Message);

            return null;
        }
    }

    private async Task<StartSessionResult> EndSessionAsync(ApiResponse response)
    {
        await _sessionService.EndSessionAsync().ConfigureAwait(false);

        return StartSessionResult.Failure(StartSessionResultCode.Failure, response);
    }

    /// <summary>
    /// The web sign-in attempt: its unauthenticated session, then the selector and the key once the fork is requested,
    /// then the payload once the forked session is set, when the selector is discarded.
    /// </summary>
    private sealed class Attempt
    {
        public Attempt(string unauthenticatedSessionId)
        {
            UnauthenticatedSessionId = unauthenticatedSessionId;
        }

        public string UnauthenticatedSessionId { get; }
        public string? Selector { get; set; }
        public byte[]? Key { get; set; }
        public bool IsForkedSessionSet { get; set; }
        public string? Payload { get; set; }
    }
}
