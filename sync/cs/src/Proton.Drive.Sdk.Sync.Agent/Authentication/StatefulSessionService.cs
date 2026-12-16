using System.Net;
using System.Security;
using DotNext.Threading;
using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Sync.Agent.Account;
using Proton.Drive.Sdk.Sync.Agent.Authentication.WebSignIn;
using Proton.Drive.Sdk.Sync.Agent.Services;
using Proton.Drive.Sdk.Sync.Agent.Volumes;
using Proton.Drive.Sdk.Sync.Client.Authentication;
using Proton.Drive.Sdk.Sync.Client.Authentication.WebSignIn;
using Proton.Drive.Sdk.Sync.Shared.Authentication;
using Proton.Drive.Shared;
using Proton.Drive.Shared.Authentication;
using Proton.Drive.Shared.Client;
using Proton.Drive.Shared.Extensions;
using Proton.Drive.Shared.Logging;
using Proton.Drive.Shared.Offline;
using Proton.Drive.Shared.Threading;
using MultiFactorAuthenticationMethods = Proton.Drive.Sdk.Sync.Shared.Authentication.MultiFactorAuthenticationMethods;

namespace Proton.Drive.Sdk.Sync.Agent.Authentication;

internal sealed class StatefulSessionService
    : IStatefulSessionService, IAuthenticationService, IStartableService, IStoppableService, IAccountStateAware, IMainVolumeStateAware
{
    private readonly ISessionService _sessionService;
    private readonly IClientAuthenticationService _clientAuthenticationService;
    private readonly IWebSignInService _webSignInService;
    private readonly IFido2Authenticator _fido2Authenticator;
    private readonly IOfflineService _offlineService;
    private readonly IClock _clock;
    private readonly Lazy<IEnumerable<ISessionStateAware>> _sessionStateAware;
    private readonly ILogger<StatefulSessionService> _logger;

    private readonly CancellationHandle _cancellationHandle = new();
    private readonly SerialScheduler _scheduler = new();
    private readonly AsyncManualResetEvent _accountSetupCompleted = new(initialState: false);

    /// <summary>
    /// The completions of the pollers of web sign-in attempts that have not stopped yet, for stopping to wait for them.
    /// Owned by the scheduler: changed and read only in scheduled operations.
    /// </summary>
    private readonly HashSet<Task> _webSignInPollerCompletions = [];

    private volatile bool _stopping;
    private bool _isFirstSessionStart = true;
    private SessionState _state = SessionState.None;
    private Fido2AssertionParameters? _fido2AssertionParameters;
    private string? _accountSetupErrorMessage;

    /// <summary>
    /// The web sign-in attempt the agent waits for, while the status is <see cref="SigningInStatus.WaitingForWebSignIn"/>.
    /// Replaced and cleared only in scheduled operations, and also read on other threads, hence volatile.
    /// </summary>
    private volatile WebSignInAttempt? _webSignInAttempt;

    public StatefulSessionService(
        ISessionService sessionService,
        IClientAuthenticationService clientAuthenticationService,
        IWebSignInService webSignInService,
        IFido2Authenticator fido2Authenticator,
        IOfflineService offlineService,
        IClock clock,
        Lazy<IEnumerable<ISessionStateAware>> sessionStateAware,
        ILogger<StatefulSessionService> logger)
    {
        _sessionService = sessionService;
        _clientAuthenticationService = clientAuthenticationService;
        _webSignInService = webSignInService;
        _fido2Authenticator = fido2Authenticator;
        _offlineService = offlineService;
        _clock = clock;
        _sessionStateAware = sessionStateAware;
        _logger = logger;

        _sessionService.SessionEndedImplicitly += OnSessionEndedImplicitly;
    }

    private SessionState State
    {
        get => _state;
        set
        {
            if (value.Status != _state.Status ||
                value.SigningInStatus != _state.SigningInStatus)
            {
                _state = value;
                OnStateChanged(value);
            }

            if (value.Status is not SessionStatus.SignedOut and not SessionStatus.Starting and not SessionStatus.SigningIn)
            {
                _isFirstSessionStart = false;
            }
        }
    }

    void IAccountStateAware.OnAccountStateChanged(AccountState value)
    {
        if (value.Status is AccountStatus.Failed)
        {
            _accountSetupErrorMessage = "Something went wrong";
            _accountSetupCompleted.Set();
        }
        else
        {
            _accountSetupErrorMessage = null;
            _accountSetupCompleted.Reset();
        }
    }

    void IMainVolumeStateAware.OnMainVolumeStateChanged(VolumeState value)
    {
        switch (value.Status)
        {
            case VolumeStatus.Ready:
                _accountSetupErrorMessage = null;
                _accountSetupCompleted.Set();
                break;

            case VolumeStatus.Failed:
                _accountSetupErrorMessage = value.ErrorMessage;
                _accountSetupCompleted.Set();
                break;

            default:
                _accountSetupErrorMessage = null;
                _accountSetupCompleted.Reset();
                break;
        }
    }

    Task IStartableService.StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation($"{nameof(StatefulSessionService)} is starting, scheduling session start");
        _sessionService.LoadSession();
        StartSessionAsync();

        return Task.CompletedTask;
    }

    async Task IStoppableService.StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation($"{nameof(StatefulSessionService)} is stopping");
        _stopping = true;
        _cancellationHandle.Cancel();

        // Stops the poller of the web sign-in attempt and its running check
        _webSignInAttempt?.Cancel();

        // The end session request is not awaited by the scheduled operations, so stopping waits for it,
        // which also lets an operation that has joined it finish
        await _sessionService.StopEndingSessionAsync().ConfigureAwait(false);

        // Wait for the scheduler to finish all previously scheduled tasks. An attempt started meanwhile ends here, and the held login
        // password is discarded here, as the sign-in steps that use it run on the scheduler and must not run concurrently with discarding it
        var webSignInPollerCompletions = await _scheduler.Schedule(
                () =>
                {
                    EndWebSignInAttempt();
                    _clientAuthenticationService.DiscardHeldPassword();
                    return _webSignInPollerCompletions.ToList();
                },
                CancellationToken.None)
            .ConfigureAwait(false);

        // The pollers await their checks with the attempt's token, so the operations queued behind the barrier do not hold them
        await Task.WhenAll(webSignInPollerCompletions).ConfigureAwait(false);

        // An operation that was running when stopping began may have started ending the session since,
        // which sends no request any more but still updates the persisted session
        await _sessionService.StopEndingSessionAsync().ConfigureAwait(false);

        _logger.LogInformation($"{nameof(StatefulSessionService)} stopped");
    }

    public Task StartSessionAsync()
    {
        ForceOnline();
        return Schedule(InternalStartSessionAsync);
    }

    public Task EndSessionAsync()
    {
        _logger.LogInformation("Requested to end session (sign-out)");

        return ScheduleEndSession(ApiResponse.Success);
    }

    public Task AuthenticateAsync(NetworkCredential credential)
    {
        ForceOnline();
        return Schedule(ct => InternalAuthenticateAsync(credential, ct));
    }

    public Task AuthenticateWithTotpAsync(string totp)
    {
        ForceOnline();
        return Schedule(ct => InternalAuthenticateWithTotpAsync(totp, ct));
    }

    public Task AuthenticateWithFido2Async()
    {
        ForceOnline();
        return Schedule(InternalAuthenticateWithFido2Async);
    }

    public Task FinishTwoPasswordAuthenticationAsync(SecureString secondPassword)
    {
        ForceOnline();
        return Schedule(ct => InternalFinishTwoPasswordAuthenticationAsync(secondPassword, ct));
    }

    public Task StartWebSignInAsync()
    {
        _logger.LogInformation("Requested to start web sign-in");

        // Availability comes from the configuration, which does not change while the app runs, so it is read outside the scheduler
        if (!_webSignInService.IsAvailable)
        {
            _logger.LogWarning("Web sign-in is not available");
            return Task.CompletedTask;
        }

        // The attempt in progress is replaced, so the new attempt does not wait for its running check
        _webSignInAttempt?.Cancel();

        ForceOnline();
        return Schedule(InternalStartWebSignInAsync);
    }

    public void CheckWebSignInNow()
    {
        // Only wakes the poller, so the state changes in scheduled operations only, and nothing waits behind other operations
        _webSignInAttempt?.Poller?.CheckNow();
    }

    public Task CancelAuthenticationAsync()
    {
        _logger.LogInformation("Requested to cancel session authentication");

        if (State.Status is not SessionStatus.SigningIn && State.SigningInStatus is SigningInStatus.None)
        {
            return Task.CompletedTask;
        }

        return ScheduleEndSession();
    }

    public void RestartAuthentication()
    {
        // Restarting does not wait for a running check for the forked session
        _webSignInAttempt?.Cancel();

        _ = Schedule(InternalRestartAuthenticationAsync);
    }

    private static MultiFactorAuthenticationMethods GetMultiFactorMethods(StartSessionResult? result)
    {
        var methods = (MultiFactorAuthenticationMethods)(result?.MultiFactor?.Methods ?? default);

        methods &= MultiFactorAuthenticationMethods.Totp | MultiFactorAuthenticationMethods.Fido2;

        if (result?.MultiFactor?.Fido2 is null)
        {
            methods &= ~MultiFactorAuthenticationMethods.Fido2;
        }

        return methods;
    }

    private async Task InternalStartSessionAsync(CancellationToken cancellationToken)
    {
        if (_stopping || State.Status is not SessionStatus.None and not SessionStatus.Failed)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Without a session, there is nothing to validate
        if (_sessionService.HasSession)
        {
            SetState(SessionStatus.Starting);
        }

        var result = await _sessionService.StartSessionAsync(cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        if (result.Code is not StartSessionResultCode.SignInRequired)
        {
            SetState(result);
            return;
        }

        SetSignedOut(result.Response);

        // The persisted session that is not to be started, if any, is ended
        StartEndingSession();
    }

    private async Task InternalAuthenticateAsync(NetworkCredential credential, CancellationToken cancellationToken)
    {
        // Signing in ends the current session first, so it is accepted only when the login password is awaited
        var isLoginPasswordAwaited = State.Status is SessionStatus.SignedOut ||
            State is { Status: SessionStatus.SigningIn, SigningInStatus: SigningInStatus.WaitingForSignIn };

        if (_stopping || !isLoginPasswordAwaited)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        SetSigningIn(SigningInStatus.Authenticating);

        var result = await _clientAuthenticationService.AuthenticateWithPasswordAsync(credential, cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        await FinishSignInAsync(result, cancellationToken).ConfigureAwait(false);
    }

    private async Task InternalAuthenticateWithTotpAsync(string totp, CancellationToken cancellationToken)
    {
        if (_stopping ||
            State.Status != SessionStatus.SigningIn ||
            State.SigningInStatus != SigningInStatus.WaitingForSecondFactorAuthentication ||
            !State.MultiFactorAuthenticationMethods.HasFlag(MultiFactorAuthenticationMethods.Totp))
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        SetSigningIn(SigningInStatus.Authenticating);

        var result = await _clientAuthenticationService.AuthenticateWithTotpAsync(totp, cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        await FinishSignInAsync(result, cancellationToken).ConfigureAwait(false);
    }

    private async Task InternalAuthenticateWithFido2Async(CancellationToken cancellationToken)
    {
        var fido2AssertionParameters = _fido2AssertionParameters;

        if (_stopping ||
            State.Status != SessionStatus.SigningIn ||
            State.SigningInStatus != SigningInStatus.WaitingForSecondFactorAuthentication ||
            !State.MultiFactorAuthenticationMethods.HasFlag(MultiFactorAuthenticationMethods.Fido2) ||
            fido2AssertionParameters is null)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        SetSigningIn(SigningInStatus.Authenticating);

        var (assertionResult, errorResponse) = await AssertFido2Async(fido2AssertionParameters, cancellationToken).ConfigureAwait(false);

        // Cancelled only when ending the session or stopping, neither of which may end the session here as well
        cancellationToken.ThrowIfCancellationRequested();

        if (assertionResult is null)
        {
            InternalEndSession(errorResponse);
            return;
        }

        var result = await _clientAuthenticationService.AuthenticateWithFido2Async(assertionResult, cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        await FinishSignInAsync(result, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(Fido2AssertionResult? Result, ApiResponse? ErrorResponse)> AssertFido2Async(Fido2AssertionParameters fido2AssertionParameters, CancellationToken cancellationToken)
    {
        try
        {
            return (await _fido2Authenticator.AssertAsync(fido2AssertionParameters, cancellationToken).ConfigureAwait(false), null);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("FIDO2 operation cancelled");
            return (Result: null, ErrorResponse: ApiResponse.Success);
        }
        catch (NotSupportedException ex)
        {
            _logger.LogWarning("FIDO2 is not supported: {ErrorMessage}", ex.Message);
            return (Result: null, ErrorResponse: new ApiResponse { Code = ResponseCode.Unknown, Error = ex.Message });
        }
        catch (TimeoutException ex)
        {
            _logger.LogWarning("FIDO2 operation timed out");
            return (Result: null, ErrorResponse: new ApiResponse { Code = ResponseCode.Unknown, Error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError("FIDO2 operation failed: {ErrorCode} : {ErrorMessage}", ex.GetRelevantFormattedErrorCode(), ex.Message);
            return (Result: null, ErrorResponse: new ApiResponse { Code = ResponseCode.Unknown, Error = ex.Message });
        }
    }

    private async Task InternalFinishTwoPasswordAuthenticationAsync(SecureString secondPassword, CancellationToken cancellationToken)
    {
        if (_stopping || State.Status != SessionStatus.SigningIn || State.SigningInStatus != SigningInStatus.WaitingForDataPassword)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        SetSigningIn(SigningInStatus.Authenticating);

        var result = await _clientAuthenticationService.UnlockDataAsync(secondPassword, cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        await FinishSignInAsync(result, cancellationToken).ConfigureAwait(false);
    }

    private async Task InternalStartWebSignInAsync(CancellationToken cancellationToken)
    {
        // Web sign-in ends the current session first, as the login password does, so it is accepted where the login password is,
        // and while waiting for a web sign-in, where it replaces the attempt
        var isStartAccepted = State.Status is SessionStatus.SignedOut ||
            State is { Status: SessionStatus.SigningIn, SigningInStatus: SigningInStatus.WaitingForSignIn or SigningInStatus.WaitingForWebSignIn };

        if (_stopping || !isStartAccepted)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        // A login password held for an incomplete password sign-in is not needed any more
        _clientAuthenticationService.DiscardHeldPassword();

        // The attempt in progress, if any, is replaced
        if (State.SigningInStatus is SigningInStatus.WaitingForWebSignIn)
        {
            EndWebSignInAttempt();
        }

        SetSigningIn(SigningInStatus.Authenticating);

        WebSignInStartResult result;
        try
        {
            result = await _webSignInService.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsUnexpected(ex, cancellationToken))
        {
            // An operation's exceptions change no state, so the status would stay Authenticating.
            // The exception does not carry the sign-in URL, which only a successful start returns.
            _logger.LogError(ex, "Starting web sign-in failed unexpectedly: {ErrorMessage}", ex.CombinedMessage());

            _webSignInService.EndAttempt();

            // When cancelled, the failure is not reported: the operation that cancelled this one reports the state, and stopping reports none
            cancellationToken.ThrowIfCancellationRequested();

            SetState(StartSessionResult.Failure(StartSessionResultCode.SignInRequired, WebSignInResponses.Failed));
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (!result.IsStarted)
        {
            SetState(result.Failure);
            return;
        }

        // The attempt waits before the URL is reported, so that a listener that throws does not leave the status without a poller,
        // and a listener that asks to check now reaches the poller
        StartWaitingForWebSignIn();

        SetSigningIn(SigningInStatus.WaitingForWebSignIn, webSignInUrl: result.SignInUrl);
    }

    /// <summary>
    /// Starts the poller of a new web sign-in attempt, counting the interval and the time limit from now, right before the URL is reported.
    /// </summary>
    private void StartWaitingForWebSignIn()
    {
        var attempt = new WebSignInAttempt();

        attempt.Poller = new WebSignInPoller(
            _clock,
            WebSignInPollerSettings.Default,
            scheduleCheck: () => ScheduleWebSignInCheckAsync(attempt),
            scheduleTimeLimit: () => Schedule(ct => InternalCheckWebSignInAtTimeLimitAsync(attempt, ct)),
            scheduleFailureHandling: () => Schedule(_ => InternalHandleWebSignInFailureAsync(attempt)),
            _logger);

        // The poller's callbacks run no operation before this one ends, as the scheduler runs one at a time
        var pollerCompletion = attempt.Poller.RunAsync(attempt.CancellationToken);

        // Published with its poller, for requests to check now from other threads
        _webSignInAttempt = attempt;

        TrackWebSignInPollerCompletion(pollerCompletion);
    }

    private void TrackWebSignInPollerCompletion(Task pollerCompletion)
    {
        _webSignInPollerCompletions.Add(pollerCompletion);

        // Removed on the scheduler, which owns the set
        pollerCompletion.ContinueWith(
            task => _scheduler.Schedule(() => _webSignInPollerCompletions.Remove(task)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>
    /// Schedules a check for the forked session of the attempt, which is not requested by the user, so it does not switch
    /// to online mode. It logs its unexpected exceptions itself, as the poller no longer awaits it once the attempt has ended.
    /// </summary>
    private Task<WebSignInPollerDecision> ScheduleWebSignInCheckAsync(WebSignInAttempt attempt)
    {
        if (_stopping)
        {
            return Task.FromResult(WebSignInPollerDecision.Stop);
        }

        var cancellationToken = _cancellationHandle.Token;

        return _scheduler.Schedule(
            async () =>
            {
                try
                {
                    return await InternalCheckWebSignInAsync(attempt, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || attempt.CancellationToken.IsCancellationRequested)
                {
                    // Expected
                    _logger.LogInformation("Checking for or completing web sign-in was cancelled");
                    return WebSignInPollerDecision.Stop;
                }
                catch (Exception ex)
                {
                    // The check handles its own failures, so this is a failure while handling one, e.g. of a state listener
                    _logger.LogError(ex, "Checking for web sign-in failed unexpectedly: {ErrorMessage}", ex.CombinedMessage());
                    return WebSignInPollerDecision.Stop;
                }
            },
            cancellationToken);
    }

    private async Task<WebSignInPollerDecision> InternalCheckWebSignInAsync(WebSignInAttempt attempt, CancellationToken cancellationToken)
    {
        if (!IsWaitingForWebSignIn(attempt))
        {
            return WebSignInPollerDecision.Stop;
        }

        cancellationToken.ThrowIfCancellationRequested();

        return await CheckWebSignInAsync(attempt, isLastCheck: false, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The time limit: checks once more, and ends the attempt only if that check does not receive the forked session.
    /// </summary>
    private async Task InternalCheckWebSignInAtTimeLimitAsync(WebSignInAttempt attempt, CancellationToken cancellationToken)
    {
        if (!IsWaitingForWebSignIn(attempt))
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        _logger.LogInformation("Web sign-in reached its time limit, checking for the forked session once more");

        await CheckWebSignInAsync(attempt, isLastCheck: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles an unexpected failure that reached the poller of the attempt.
    /// </summary>
    private Task InternalHandleWebSignInFailureAsync(WebSignInAttempt attempt)
    {
        if (IsWaitingForWebSignIn(attempt))
        {
            EndFailedWebSignIn();
        }

        return Task.CompletedTask;
    }

    private async Task<WebSignInPollerDecision> CheckWebSignInAsync(WebSignInAttempt attempt, bool isLastCheck, CancellationToken cancellationToken)
    {
        WebSignInCheckResult result;

        // Cancelled also when the attempt is replaced or sign-in is restarted, neither of which waits for the check
        using (var checkCancellationSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, attempt.CancellationToken))
        {
            try
            {
                result = await _webSignInService.CheckAsync(checkCancellationSource.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsUnexpected(ex, checkCancellationSource.Token))
            {
                _logger.LogError(ex, "Checking for web sign-in failed unexpectedly: {ErrorMessage}", ex.CombinedMessage());

                // A failure after the operation was cancelled is not reported: the operation that cancelled it reports the state
                // and ends the forked session, and stopping reports none and leaves it for the next start
                cancellationToken.ThrowIfCancellationRequested();

                // The check may have set the forked session before it failed. Ending the session ends it,
                // and ends nothing otherwise, as ending the attempt abandons the unauthenticated session.
                EndFailedWebSignInAndSession();
                return WebSignInPollerDecision.Stop;
            }
        }

        // Ending the session cancels the operation, e.g. when the check was unauthorized, and reports the end instead.
        // It ends a forked session that has been set.
        cancellationToken.ThrowIfCancellationRequested();

        switch (result.Status)
        {
            case WebSignInCheckStatus.NotSignedInYet when !isLastCheck:
                return WebSignInPollerDecision.KeepWaiting;

            case WebSignInCheckStatus.NotSignedInYet:
                _logger.LogWarning("Web sign-in timed out");

                EndWebSignInAttempt();
                SetState(StartSessionResult.Failure(StartSessionResultCode.SignInRequired, WebSignInResponses.TimedOut));
                return WebSignInPollerDecision.Stop;

            case WebSignInCheckStatus.Failed:
                EndWebSignInAttempt();
                SetState(StartSessionResult.Failure(StartSessionResultCode.SignInRequired, result.Response));
                return WebSignInPollerDecision.Stop;

            case WebSignInCheckStatus.Retrieved:
                // From now on, the attempt's token is not used: neither the time limit, nor restarting sign-in,
                // nor starting again cancels completing. The client service keeps the key for completing.
                DetachWebSignInAttempt();

                await CompleteWebSignInAsync(cancellationToken).ConfigureAwait(false);
                return WebSignInPollerDecision.Stop;

            default:
                throw new NotSupportedException($"Unexpected web sign-in check status {result.Status}");
        }
    }

    /// <summary>
    /// Reports <see cref="SigningInStatus.Authenticating"/>, unlocks the user's keys and starts the session. An unexpected failure,
    /// also of a state listener or while starting the session, ends the forked session, so that signing in does not stay
    /// in <see cref="SigningInStatus.Authenticating"/>.
    /// </summary>
    private async Task CompleteWebSignInAsync(CancellationToken cancellationToken)
    {
        try
        {
            SetSigningIn(SigningInStatus.Authenticating);

            var result = await _webSignInService.CompleteAsync(cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            await FinishSignInAsync(result, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsUnexpected(ex, cancellationToken))
        {
            _logger.LogError(ex, "Completing web sign-in failed unexpectedly: {ErrorMessage}", ex.CombinedMessage());

            // A failure after the operation was cancelled is not reported: the operation that cancelled it reports the state
            // and ends the forked session, and stopping reports none and leaves it for the next start
            cancellationToken.ThrowIfCancellationRequested();

            EndFailedWebSignInAndSession();
        }
    }

    /// <summary>
    /// Tells whether an exception is unexpected: any exception, except a cancellation requested through the token.
    /// A cancellation that no operation requested, e.g. a timeout of a request, is unexpected too.
    /// </summary>
    private static bool IsUnexpected(Exception exception, CancellationToken cancellationToken)
    {
        return exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested;
    }

    private bool IsWaitingForWebSignIn(WebSignInAttempt attempt)
    {
        return !_stopping &&
            State is { Status: SessionStatus.SigningIn, SigningInStatus: SigningInStatus.WaitingForWebSignIn } &&
            ReferenceEquals(_webSignInAttempt, attempt);
    }

    /// <summary>
    /// Ends web sign-in after an unexpected failure that reached the poller, before any forked session was set:
    /// ends the attempt and reports <see cref="SigningInStatus.WaitingForSignIn"/> with <see cref="ResponseCode.WebSignInFailed"/>.
    /// </summary>
    private void EndFailedWebSignIn()
    {
        EndWebSignInAttempt();

        SetState(StartSessionResult.Failure(StartSessionResultCode.SignInRequired, WebSignInResponses.Failed));
    }

    /// <summary>
    /// Ends web sign-in after an unexpected failure of a check or of completing: ends the attempt and the session,
    /// which ends the forked session if it has been set, and reports <see cref="SigningInStatus.WaitingForSignIn"/>
    /// with <see cref="ResponseCode.WebSignInFailed"/>.
    /// </summary>
    private void EndFailedWebSignInAndSession()
    {
        EndWebSignInAttempt();
        StartEndingSession();

        SetState(StartSessionResult.Failure(StartSessionResultCode.SignInRequired, WebSignInResponses.Failed));
    }

    /// <summary>
    /// Ends the web sign-in attempt, if any: stops its poller and its running check, and discards its selector and key
    /// and its unauthenticated session in the client service.
    /// </summary>
    private void EndWebSignInAttempt()
    {
        DetachWebSignInAttempt();

        _webSignInService.EndAttempt();
    }

    /// <summary>
    /// Stops the poller of the web sign-in attempt, if any, and its running check, leaving the attempt in the client service.
    /// </summary>
    private void DetachWebSignInAttempt()
    {
        var attempt = _webSignInAttempt;
        if (attempt is null)
        {
            return;
        }

        _webSignInAttempt = null;

        attempt.Cancel();
    }

    private Task InternalRestartAuthenticationAsync(CancellationToken cancellationToken)
    {
        if (_stopping ||
            State.SigningInStatus is not SigningInStatus.WaitingForSecondFactorAuthentication
                and not SigningInStatus.WaitingForDataPassword
                and not SigningInStatus.WaitingForSignIn
                and not SigningInStatus.WaitingForWebSignIn)
        {
            return Task.CompletedTask;
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (State.SigningInStatus is SigningInStatus.WaitingForWebSignIn)
        {
            EndWebSignInAttempt();
        }

        // The user enters the login password again, so the held one is not needed any more
        _clientAuthenticationService.DiscardHeldPassword();

        SetSigningIn(SigningInStatus.WaitingForSignIn);

        return Task.CompletedTask;
    }

    private async Task FinishSignInAsync(StartSessionResult result, CancellationToken cancellationToken)
    {
        if (result.IsSuccess)
        {
            // The client authentication service has stored the signed-in session, the session service starts it
            result = await _sessionService.StartSessionAsync(cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
        }

        if (!result.IsSuccess)
        {
            SetState(result);
            return;
        }

        SetState(SessionStatus.Started, result, SigningInStatus.Authenticating);

        SetState(await GetAccountSetupResultAsync(cancellationToken).ConfigureAwait(false) ?? result);
    }

    private async Task<StartSessionResult?> GetAccountSetupResultAsync(CancellationToken cancellationToken)
    {
        await _accountSetupCompleted.WaitAsync(cancellationToken).ConfigureAwait(false);

        var errorMessage = _accountSetupErrorMessage;

        if (string.IsNullOrEmpty(errorMessage))
        {
            // Account related setup has succeeded
            return null;
        }

        // Account related setup has failed
        return StartSessionResult.Failure(
            StartSessionResultCode.Failure,
            new ApiResponse
            {
                Code = ResponseCode.Unknown,
                Error = errorMessage,
            });
    }

    private Task ScheduleEndSession(ApiResponse? reason = null)
    {
        _cancellationHandle.Cancel();
        ForceOnline();
        return Schedule(_ =>
        {
            InternalEndSession(reason);
            return Task.CompletedTask;
        });
    }

    private void InternalEndSession(ApiResponse? reason)
    {
        if (_stopping || State.Status is SessionStatus.SignedOut)
        {
            return;
        }

        // Abandons the attempt's unauthenticated session, which is then not ended again. A forked session is ended below.
        EndWebSignInAttempt();

        // Signing in again starts from the login password, so the one held for the ended sign-in is not needed any more
        _clientAuthenticationService.DiscardHeldPassword();

        SetState(SessionStatus.Ending);
        SetSignedOut(reason);

        StartEndingSession();
    }

    /// <summary>
    /// Starts ending the session without waiting for the end session request, so that the request does not hold back
    /// signing in again. Signing in joins the running end, and stopping waits for it.
    /// </summary>
    private void StartEndingSession()
    {
        _ = EndSessionAsync();

        async Task EndSessionAsync()
        {
            try
            {
                await _sessionService.EndSessionAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // The task is not awaited, so the failure is observed here. The session service has already logged it as an error
                _logger.LogWarning("Ending session failed: {ErrorMessage}", ex.CombinedMessage());
            }
        }
    }

    private void OnSessionEndedImplicitly(object? sender, ApiResponse reason)
    {
        _logger.LogWarning("Session terminated by the backend");

        // The session service has already abandoned the session and removed the persisted one,
        // ending the session reports the end.
        ScheduleEndSession(reason);
    }

    private void SetState(SessionStatus status)
    {
        State = new SessionState
        {
            Status = status,
            IsFirstSessionStart = _isFirstSessionStart,
            IsWebSignInAvailable = _webSignInService.IsAvailable,
        };
    }

    /// <summary>
    /// Sets the resting state without a session. It carries the reason the session has ended, if any,
    /// for the user to see when signing in again.
    /// </summary>
    private void SetSignedOut(ApiResponse? reason = null)
    {
        State = new SessionState
        {
            Status = SessionStatus.SignedOut,
            IsFirstSessionStart = _isFirstSessionStart,
            IsWebSignInAvailable = _webSignInService.IsAvailable,
            Response = reason ?? ApiResponse.Success,
        };
    }

    private void SetState(StartSessionResult result)
    {
        if (result.IsSuccess)
        {
            SetState(SessionStatus.Started, result);
            return;
        }

        if (result.Code == StartSessionResultCode.Failure && State.Status is SessionStatus.Starting)
        {
            SetState(SessionStatus.Failed, result);
            return;
        }

        switch (result.Code)
        {
            case StartSessionResultCode.SignInRequired:
            case StartSessionResultCode.Failure:
                SetState(SessionStatus.SigningIn, result, SigningInStatus.WaitingForSignIn);
                break;

            case StartSessionResultCode.SecondFactorRequired:
                SetSigningIn(SigningInStatus.WaitingForSecondFactorAuthentication, result);
                break;

            case StartSessionResultCode.DataPasswordRequired:
                SetSigningIn(SigningInStatus.WaitingForDataPassword, result);
                break;

            default:
                throw new NotSupportedException();
        }
    }

    private void SetState(SessionStatus status, StartSessionResult startSessionResult, SigningInStatus authenticationStatus = SigningInStatus.None)
    {
        State = new SessionState
        {
            Status = status,
            SigningInStatus = authenticationStatus,
            IsFirstSessionStart = _isFirstSessionStart,
            IsWebSignInAvailable = _webSignInService.IsAvailable,
            Response = startSessionResult.Response,
            Scopes = startSessionResult.Scopes,
            UserId = startSessionResult.UserId,
            Username = startSessionResult.Username,
            UserEmailAddress = startSessionResult.UserEmailAddress,
        };
    }

    private void SetSigningIn(SigningInStatus authenticationStatus, StartSessionResult? result = null, Uri? webSignInUrl = null)
    {
        State = new SessionState
        {
            Status = SessionStatus.SigningIn,
            SigningInStatus = authenticationStatus,
            IsFirstSessionStart = _isFirstSessionStart,
            UserId = result?.UserId,
            Response = result?.Response ?? ApiResponse.Success,
            MultiFactorAuthenticationMethods = GetMultiFactorMethods(result),
            IsFido2Available = _fido2Authenticator.IsAvailable,
            IsWebSignInAvailable = _webSignInService.IsAvailable,
            WebSignInUrl = webSignInUrl,
        };

        _fido2AssertionParameters = result?.MultiFactor?.Fido2;
    }

    private void OnStateChanged(SessionState state)
    {
        LogStateChange(state);

        foreach (var listener in _sessionStateAware.Value)
        {
            listener.OnSessionStateChanged(state);
        }
    }

    private void LogStateChange(SessionState state)
    {
        if (!state.Response.Succeeded)
        {
            _logger.LogWarning("Session service responded with {ErrorCode}: {ErrorMessage}", state.Response.Code, state.Response.Error);
        }

        if (state.Status is SessionStatus.SigningIn || state.SigningInStatus is not SigningInStatus.None)
        {
            _logger.LogInformation("Session state changed to {SessionStatus}/{AuthenticationStatus}", state.Status, state.SigningInStatus);
        }
        else if (state.Status is SessionStatus.Started && state.SigningInStatus is not SigningInStatus.None)
        {
            _logger.LogInformation("Session state changed to {SessionStatus}/{AuthenticationStatus}, user with ID \"{UserId}\"", state.Status, state.SigningInStatus, state.UserId);
        }
        else if (!string.IsNullOrEmpty(state.UserId))
        {
            _logger.LogInformation("Session state changed to {SessionStatus}, user with ID \"{UserId}\"", state.Status, state.UserId);
        }
        else
        {
            _logger.LogInformation("Session state changed to {SessionStatus}", state.Status);
        }
    }

    private void ForceOnline()
    {
        if (_stopping)
        {
            return;
        }

        _offlineService.ForceOnline();
    }

    private Task Schedule(Func<CancellationToken, Task> action)
    {
        if (_stopping)
        {
            return Task.CompletedTask;
        }

        var cancellationToken = _cancellationHandle.Token;

        return _scheduler.Schedule(() => WithLoggedExceptions(() => WithSafeCancellation(() => action(cancellationToken))), cancellationToken);
    }

    private Task WithLoggedExceptions(Func<Task> origin)
    {
        return _logger.WithLoggedException(origin, "Authentication failed", includeStackTrace: true);
    }

    private async Task WithSafeCancellation(Func<Task> origin)
    {
        try
        {
            await origin().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected
            _logger.LogInformation($"{nameof(StatefulSessionService)} operation was cancelled");
        }
    }

    /// <summary>
    /// A web sign-in attempt the agent waits for: the cancellation source that stops its poller and its running check, and its poller.
    /// </summary>
    /// <remarks>
    /// The source is cancelled from any thread, which is thread-safe. It is never disposed, as it has neither a timer nor a linked token;
    /// the linked sources of the checks are created and disposed by the checks.
    /// </remarks>
    private sealed class WebSignInAttempt
    {
        private readonly CancellationTokenSource _cancellationSource = new();

        public CancellationToken CancellationToken => _cancellationSource.Token;

        /// <summary>
        /// Set before the attempt is published as the current one.
        /// </summary>
        public WebSignInPoller? Poller { get; set; }

        public void Cancel()
        {
            _cancellationSource.Cancel();
        }
    }
}
