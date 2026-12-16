using System.Collections.Immutable;
using System.Net;
using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Sync.Client.Authentication.Contracts;
using Proton.Drive.Sdk.Sync.Client.Configuration;
using Proton.Drive.Sdk.Sync.Client.Cryptography;
using Proton.Drive.Shared.Caching;
using Proton.Drive.Shared.Client;
using Proton.Drive.Shared.Logging;
using Proton.Drive.Shared.Repository;
using Proton.Drive.Shared.Threading;

namespace Proton.Drive.Sdk.Sync.Client.Authentication;

internal sealed class SessionService : ISessionService, ISessionProvider, ISessionStore
{
    private readonly IAuthenticationApiClient _authenticationApiClient;
    private readonly IUserClient _userClient;
    private readonly IKeyPassphraseProvider _keyPassphraseProvider;
    private readonly IProtectedRepository<Session> _sessionRepository;
    private readonly IClearableMemoryCache _cache;
    private readonly ILogger<SessionService> _logger;

    private readonly SingleAction _endSession;
    private readonly SemaphoreSlim _refreshSemaphore = new(1, 1);
    private readonly Lock _sessionLock = new();

    // The session, the response of ending it implicitly and whether the session requires validation
    // are changed only by UpdateSession, they are read without the lock
    private volatile Session? _session;
    private volatile ApiResponse? _sessionEndedImplicitlyResponse;
    private volatile bool _isValidationRequired;

    // Set once by StopEndingSessionAsync and never reset, read by the end of session run
    private volatile bool _isEndSessionRequestDisabled;

    private volatile Lazy<Task> _refreshTask = new(() => Task.CompletedTask);

    public SessionService(
        IAuthenticationApiClient authenticationApiClient,
        IUserClient userClient,
        IKeyPassphraseProvider keyPassphraseProvider,
        IProtectedRepository<Session> sessionRepository,
        IClearableMemoryCache cache,
        ILogger<SessionService> logger)
    {
        _authenticationApiClient = authenticationApiClient;
        _userClient = userClient;
        _keyPassphraseProvider = keyPassphraseProvider;
        _sessionRepository = sessionRepository;
        _cache = cache;
        _logger = logger;

        _endSession = new SingleAction(EndSessionInternalAsync);
    }

    /// <summary>
    /// Session started.
    /// The event is raised when resumed the persisted session or started a new one.
    /// </summary>
    public event EventHandler<StartSessionResult>? SessionStarted;

    /// <summary>
    /// Session ended implicitly (the API closed the session).
    /// The event is not raised when session ends explicitly (by the request from the app or user).
    /// </summary>
    public event EventHandler<ApiResponse>? SessionEndedImplicitly;

    public bool HasSession => _session is not null;

    /// <summary>
    /// How long stopping waits for a running end of session to finish before cancelling it.
    /// </summary>
    internal TimeSpan EndSessionGracePeriod { get; init; } = TimeSpan.FromSeconds(2);

    public void LoadSession()
    {
        var session = GetPersistedSession();
        if (session == null)
        {
            return;
        }

        if (session.IsEnding || !SignInCompletion.IsCompleted(session, _keyPassphraseProvider))
        {
            // The persisted session is kept, so that the first start ends it
            if (session.IsEnding)
            {
                _logger.LogWarning("Persisted session is marked as being ended, it is ended by the first start");
            }
            else
            {
                _logger.LogWarning("Persisted session has not completed signing in, it is ended by the first start");
            }

            // Key passphrases of the session that is not to be used must not unlock the data
            _keyPassphraseProvider.ClearPassphrases();

            return;
        }

        // The loaded session is already persisted
        UpdateSession(
            _ =>
            {
                // The flag is set before the session is available for starting
                _isValidationRequired = true;

                return session;
            },
            persist: false);
    }

    public async Task<StartSessionResult> StartSessionAsync(CancellationToken cancellationToken)
    {
        var session = _session;
        if (session == null)
        {
            // The persisted session, if any, was not loaded and is kept for ending it
            return StartSessionResult.Failure(StartSessionResultCode.SignInRequired, _sessionEndedImplicitlyResponse);
        }

        if (!_isValidationRequired)
        {
            return FinishStartSession(session, null);
        }

        // Retrieving scopes validates the persisted session
        var scopesResponse = await _authenticationApiClient.GetScopesAsync(cancellationToken).Safe().ConfigureAwait(false);

        // API call might refresh or abandon the session
        var currentSession = _session;

        if (scopesResponse.Succeeded && currentSession != null)
        {
            return FinishStartSession(currentSession, scopesResponse.Scopes);
        }

        if (scopesResponse.Code != ResponseCode.Unauthorized && currentSession != null)
        {
            return StartSessionResult.Failure(StartSessionResultCode.Failure, scopesResponse);
        }

        // The session is abandoned, unless it has been replaced meanwhile
        UpdateSession(current => current?.Id == session.Id ? null : current);

        return StartSessionResult.Failure(StartSessionResultCode.SignInRequired, scopesResponse);
    }

    public Task EndSessionAsync()
    {
        return _endSession.RunAsync();
    }

    public async Task StopEndingSessionAsync()
    {
        try
        {
            await _endSession.WaitForCompletionAsync().WaitAsync(EndSessionGracePeriod).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("Ending session has not finished within the grace period, cancelling it");
        }

        // Disabled before cancelling, so that an end started meanwhile is either cancelled or sends no request
        _isEndSessionRequestDisabled = true;
        _endSession.Cancel();

        await _endSession.WaitForCompletionAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Ends the session implicitly (the API closed the session).
    /// The session is abandoned and the persisted session is removed, so that it is not loaded when the app starts again.
    /// The owner of the session state reports the end in response to the <see cref="SessionEndedImplicitly"/> event.
    /// </summary>
    public void HandleSessionEndedImplicitly(string sessionId, ApiResponse apiResponse)
    {
        var isEndedImplicitly = UpdateSession(current =>
        {
            // The API rejecting the session being ended explicitly does not end it implicitly
            if (current is not { } session || session.Id != sessionId || session.IsEnding)
            {
                return current;
            }

            _sessionEndedImplicitlyResponse = apiResponse;

            return null;
        });

        if (!isEndedImplicitly)
        {
            return;
        }

        ClearUserData();

        OnSessionEndedImplicitly(apiResponse);
    }

    public async Task<(Session Session, Func<CancellationToken, Task<Session?>> GetRefreshedSessionAsync)?> GetSessionAsync(CancellationToken cancellationToken)
    {
        await _refreshSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var currentRefreshTask = _refreshTask;
            var session = _session;

            return session is not null ? (session, ct => GetRefreshedSessionAsync(session, currentRefreshTask, ct)) : null;
        }
        finally
        {
            _refreshSemaphore.Release();
        }
    }

    public Session? GetSession()
    {
        return _session;
    }

    public void SetSession(Session? session)
    {
        UpdateSession(_ =>
        {
            // The session being signed in is validated by signing in
            _isValidationRequired = false;

            if (session is not null)
            {
                // Signing in starts anew
                _sessionEndedImplicitlyResponse = null;
            }

            return session;
        });
    }

    /// <summary>
    /// Updates the session atomically with other updates. It is the single way of changing the session.
    /// </summary>
    /// <param name="update">
    /// Gets the new session from the current one. Returning the current one leaves it unchanged.
    /// It is called under the lock, so it also changes the response of ending the session implicitly
    /// and whether the session requires validation when needed.
    /// </param>
    /// <param name="persist">
    /// Whether the changed session is persisted. Authenticated session is persisted, so that it can be ended later,
    /// otherwise the persisted session is removed. An unchanged session leaves the persisted one untouched,
    /// as that might be a session that was not loaded.
    /// </param>
    /// <returns>Whether the session has changed.</returns>
    private bool UpdateSession(Func<Session?, Session?> update, bool persist = true)
    {
        lock (_sessionLock)
        {
            var currentSession = _session;
            var newSession = update.Invoke(currentSession);

            if (ReferenceEquals(newSession, currentSession))
            {
                return false;
            }

            if (persist)
            {
                _sessionRepository.Set(newSession is { IsAuthenticated: true } ? newSession : null);
            }

            _session = newSession;

            return true;
        }
    }

    private async Task<Session?> GetRefreshedSessionAsync(Session session, Lazy<Task> previousRefreshTask, CancellationToken cancellationToken)
    {
        var newRefreshTask = new Lazy<Task>(() => RefreshSessionAsync(session, cancellationToken));

        await _refreshSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            Interlocked.CompareExchange(ref _refreshTask, newRefreshTask, previousRefreshTask);

            await _refreshTask.Value.WaitAsync(cancellationToken).ConfigureAwait(false);

            return _session;
        }
        finally
        {
            _refreshSemaphore.Release();
        }
    }

    private async Task RefreshSessionAsync(Session? session, CancellationToken cancellationToken)
    {
        if (session is null)
        {
            throw new HttpRequestException("Unauthorized", null, HttpStatusCode.Unauthorized);
        }

        _logger.LogInformation(
            "Refreshing token of session with ID=\"{SessionId}\" " +
            "(expired access token \"{AccessTokenFingerprint:x4}\", refresh token \"{RefreshTokenFingerprint:x4}\")",
            session.Id,
            session.AccessToken.GetHashCode() & 0xFFFF,
            session.RefreshToken.GetHashCode() & 0xFFFF);

        RefreshSessionResponse response;
        try
        {
            response = await _authenticationApiClient.RefreshSessionAsync(
                new RefreshSessionParameters(session.RefreshToken),
                session.Id,
                session.AccessToken,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Refit.ApiException e) when (IsSessionRejected(e.StatusCode))
        {
            var apiResponse = await e.TryGetContentAsApiResponseAsync<ApiResponse>().ConfigureAwait(false);

            HandleSessionEndedImplicitly(session.Id, apiResponse ?? new ApiResponse { Code = ResponseCode.SessionRefreshFailed });

            throw;
        }

        _logger.LogInformation(
            "Refreshing token of session with ID=\"{SessionId}\" succeeded " +
            "(new access token \"{AccessTokenFingerprint:x4}\", refresh token \"{RefreshTokenFingerprint:x4}\", refresh counter: {RefreshCounter})",
            session.Id,
            response.AccessToken.GetHashCode() & 0xFFFF,
            response.RefreshToken.GetHashCode() & 0xFFFF,
            response.RefreshCounter);

        // The tokens of the current session are updated, keeping its state changed meanwhile (e.g. being ended)
        UpdateSession(current => current?.Id == session.Id
            ? current with
            {
                /* Session ID value does not change when refreshing tokens */
                Id = response.SessionId,
                AccessToken = response.AccessToken,
                RefreshToken = response.RefreshToken,
                Scopes = response.Scopes,
            }
            : current);
    }

    private StartSessionResult FinishStartSession(Session session, IImmutableList<string>? validatedScopes)
    {
        if (validatedScopes is not null)
        {
            session = session with { Scopes = validatedScopes };
        }

        if (SignInCompletion.GetPendingStepResult(session, _keyPassphraseProvider) is { } pendingStepResult)
        {
            return pendingStepResult;
        }

        // Clearing the cache once again in case something was added to it while ending the session.
        _cache.Clear();

        var cachedUser = _userClient.GetCachedUser() is { } user && user.Id == session.UserId ? user : null;

        Session? startedSession = null;

        // The tokens refreshed meanwhile are kept
        UpdateSession(current =>
        {
            if (current?.Id != session.Id)
            {
                return current;
            }

            // The started session is validated
            _isValidationRequired = false;

            startedSession = current with
            {
                Scopes = validatedScopes ?? current.Scopes,
                Username = cachedUser?.Name ?? current.Username,
                UserEmailAddress = cachedUser?.EmailAddress ?? current.UserEmailAddress,
            };

            return startedSession;
        });

        if (startedSession is null)
        {
            // The session has been ended or replaced meanwhile
            return StartSessionResult.Failure(StartSessionResultCode.SignInRequired, _sessionEndedImplicitlyResponse);
        }

        var result = StartSessionResult.Success(startedSession);
        OnSessionStarted(result);

        return result;
    }

    private Task EndSessionInternalAsync(CancellationToken cancellationToken)
    {
        return WithLoggedException(UnsafeEndSessionInternalAsync);

        async Task UnsafeEndSessionInternalAsync()
        {
            var session = MarkSessionAsEnding();
            if (session == null)
            {
                return;
            }

            ClearUserData();

            var isEnded = false;

            try
            {
                // Unauthenticated session is abandoned without a request
                isEnded = !session.IsAuthenticated || await TryEndSessionOnApiAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // The session is abandoned even if ending it has failed. It then stays persisted,
                // marked as being ended, so that ending it is tried again later
                UpdateSession(_ => null, persist: isEnded);
            }
        }
    }

    /// <summary>
    /// Sends the request ending the session.
    /// </summary>
    /// <returns>
    /// Whether the API has ended the session or rejected it, so that ending it again would not help.
    /// </returns>
    private async Task<bool> TryEndSessionOnApiAsync(CancellationToken cancellationToken)
    {
        if (_isEndSessionRequestDisabled)
        {
            _logger.LogInformation("Ending session is postponed until the next start, as the app is stopping");

            return false;
        }

        try
        {
            await _authenticationApiClient.EndSessionAsync(cancellationToken).WithApiFailureMapping().ConfigureAwait(false);

            return true;
        }
        catch (ApiException ex)
        {
            var isRejected = IsSessionRejected(ex.HttpStatusCode);

            _logger.LogWarning(
                "Ending session failed with {ErrorCode} (HTTP status {HttpStatusCode}), session rejected: {IsSessionRejected}",
                ex.ResponseCode,
                (int)ex.HttpStatusCode,
                isRejected);

            return isRejected;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogInformation("Ending session was cancelled");

            return false;
        }
    }

    /// <summary>
    /// Marks the current session, or the persisted one if there is no current session, as being ended.
    /// The session is provided only to the request ending it, which refreshes the expired access token
    /// the same way as other requests. The mark is persisted, so that the session is ended later
    /// instead of being started, if ending it does not complete.
    /// </summary>
    /// <returns>The session being ended, or null if there is no session to end.</returns>
    private Session? MarkSessionAsEnding()
    {
        Session? sessionBeingEnded = null;

        UpdateSession(current =>
        {
            sessionBeingEnded = (current ?? GetPersistedSession()) is { } session ? session with { IsEnding = true } : null;

            return sessionBeingEnded;
        });

        return sessionBeingEnded;
    }

    /// <summary>
    /// The API rejected the session or its refresh token, so retrying the request would fail again.
    /// </summary>
    private static bool IsSessionRejected(HttpStatusCode statusCode)
    {
        return statusCode is >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError
            && !TransientHttpFailure.IsTransient(statusCode);
    }

    private void ClearUserData()
    {
        _cache.Clear();
        _keyPassphraseProvider.ClearPassphrases();
        _userClient.ClearCache();
    }

    private void OnSessionStarted(StartSessionResult result)
    {
        SessionStarted?.Invoke(this, result);
    }

    private void OnSessionEndedImplicitly(ApiResponse reason)
    {
        SessionEndedImplicitly?.Invoke(this, reason);
    }

    private Session? GetPersistedSession()
    {
        return _sessionRepository.Get();
    }

    private Task WithLoggedException(Func<Task> origin)
    {
        return _logger.WithLoggedException(origin, includeStackTrace: true);
    }
}
