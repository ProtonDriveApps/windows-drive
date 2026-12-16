using DotNext.Threading;
using Microsoft.Extensions.Logging;
using Proton.Drive.Shared;
using Proton.Drive.Shared.Extensions;

namespace Proton.Drive.Sdk.Sync.Agent.Authentication.WebSignIn;

/// <summary>
/// Waits for the user to sign in on the web page during one web sign-in attempt. It only waits and schedules:
/// the checks for the forked session and the time limit are scheduled through callbacks as session operations,
/// which decide from the session state, and a check's result tells the poller whether to go on.
/// </summary>
/// <remarks>
/// <para>
/// One wait with three ends: the next check due by the interval, the time limit, and, once a client asked to check now,
/// <see cref="WebSignInPollerSettings.MinCheckNowSpacing"/> after the previous check ended. At the time limit it schedules the time limit
/// operation and stops; otherwise it schedules a check and awaits its result. The next wait starts when that check has ended,
/// so checks never overlap or accumulate, and a check running at the time limit finishes before the time limit operation is scheduled.
/// </para>
/// <para>
/// It stops on <see cref="WebSignInPollerDecision.Stop"/>, on cancellation of the attempt's token, which it also awaits
/// the checks with, and when a scheduled check ends as cancelled. An exception that reaches it is logged, and the failure
/// handling is scheduled, so that the state changes only in session operations. The task <see cref="RunAsync"/> returns never fails.
/// </para>
/// <para>
/// <see cref="CheckNow"/> may be called from any thread. It sets the check now event, which the poller resets when a wait ends.
/// </para>
/// </remarks>
internal sealed class WebSignInPoller
{
    private readonly IClock _clock;
    private readonly WebSignInPollerSettings _settings;
    private readonly Func<Task<WebSignInPollerDecision>> _scheduleCheck;
    private readonly Func<Task> _scheduleTimeLimit;
    private readonly Func<Task> _scheduleFailureHandling;
    private readonly ILogger _logger;
    private readonly AsyncManualResetEvent _checkNowRequested = new(initialState: false);

    /// <param name="clock">The clock all waits use.</param>
    /// <param name="settings">The interval, the time limit and the spacing of checks prompted by <see cref="CheckNow"/>.</param>
    /// <param name="scheduleCheck">Schedules a check, whose result tells whether to keep waiting.</param>
    /// <param name="scheduleTimeLimit">Schedules the time limit operation, which checks once more and ends the attempt. It is not awaited.</param>
    /// <param name="scheduleFailureHandling">Schedules the handling of an unexpected failure that reached the poller. It is not awaited.</param>
    /// <param name="logger">The logger.</param>
    public WebSignInPoller(
        IClock clock,
        WebSignInPollerSettings settings,
        Func<Task<WebSignInPollerDecision>> scheduleCheck,
        Func<Task> scheduleTimeLimit,
        Func<Task> scheduleFailureHandling,
        ILogger logger)
    {
        _clock = clock;
        _settings = settings;
        _scheduleCheck = scheduleCheck;
        _scheduleTimeLimit = scheduleTimeLimit;
        _scheduleFailureHandling = scheduleFailureHandling;
        _logger = logger;
    }

    /// <summary>
    /// Asks to check now: ends the current wait once <see cref="WebSignInPollerSettings.MinCheckNowSpacing"/> has passed
    /// since the previous check ended, or since the start during the first wait. During a check, it shortens the next wait.
    /// Several requests during one wait give one check.
    /// </summary>
    public void CheckNow()
    {
        _checkNowRequested.Set();
    }

    /// <summary>
    /// Waits until the poller stops, counting the interval and the time limit from now, when the sign-in URL is reported.
    /// Called once per poller; the owner keeps the returned task, which never fails, to wait for the poller to stop.
    /// </summary>
    /// <param name="cancellationToken">The attempt's token, which stops the poller.</param>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            var startTime = _clock.TickCount;
            var timeLimit = startTime + _settings.TimeLimit;
            var waitStartTime = startTime;

            while (true)
            {
                await WaitAsync(startTime, waitStartTime, timeLimit, cancellationToken).ConfigureAwait(false);

                // Tested first, so that a check due at the time limit gives the time limit operation instead
                if (_clock.TickCount >= timeLimit)
                {
                    _ = _scheduleTimeLimit.Invoke();
                    return;
                }

                // Awaited with the attempt's token, so that a check queued behind other operations does not hold the poller
                // once the attempt has ended
                var decision = await _scheduleCheck.Invoke().WaitAsync(cancellationToken).ConfigureAwait(false);

                if (decision is not WebSignInPollerDecision.KeepWaiting)
                {
                    return;
                }

                waitStartTime = _clock.TickCount;
            }
        }
        catch (OperationCanceledException)
        {
            // The attempt has ended, or ending the session has dropped the check
        }
        catch (Exception ex)
        {
            // The exception does not carry the sign-in URL, which the poller never sees
            _logger.LogError(ex, "Waiting for web sign-in failed unexpectedly: {ErrorMessage}", ex.CombinedMessage());

            _ = _scheduleFailureHandling.Invoke();
        }
    }

    private static TickCount Min(TickCount first, TickCount second) => first <= second ? first : second;

    /// <summary>
    /// Waits until the next check is due, the time limit, or, once a client asked to check now,
    /// <see cref="WebSignInPollerSettings.MinCheckNowSpacing"/> after the wait started, whichever comes first.
    /// </summary>
    private async Task WaitAsync(TickCount startTime, TickCount waitStartTime, TickCount timeLimit, CancellationToken cancellationToken)
    {
        var interval = waitStartTime - startTime < _settings.SlowIntervalAfter ? _settings.Interval : _settings.SlowInterval;
        var checkDueTime = Min(waitStartTime + interval, timeLimit);

        if (!_checkNowRequested.IsSet)
        {
            await DelayUntilAsync(checkDueTime, endWhenCheckNowRequested: true, cancellationToken).ConfigureAwait(false);
        }

        if (_checkNowRequested.IsSet)
        {
            await DelayUntilAsync(Min(waitStartTime + _settings.MinCheckNowSpacing, checkDueTime), endWhenCheckNowRequested: false, cancellationToken)
                .ConfigureAwait(false);
        }

        // Requests from now on, including those during the check, end the next wait
        _checkNowRequested.Reset();
    }

    private async Task DelayUntilAsync(TickCount time, bool endWhenCheckNowRequested, CancellationToken cancellationToken)
    {
        var delay = time - _clock.TickCount;
        if (delay <= TimeSpan.Zero)
        {
            return;
        }

        if (!endWhenCheckNowRequested)
        {
            await _clock.DelayAsync(delay, cancellationToken).ConfigureAwait(false);
            return;
        }

        // The event's own timeout would wait on real time, not on the clock, so the delay and the event are awaited side by side
        using var waitCancellationSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var delayTask = _clock.DelayAsync(delay, waitCancellationSource.Token);
        var checkNowRequestedTask = _checkNowRequested.WaitAsync(waitCancellationSource.Token).AsTask();

        if (await Task.WhenAny(delayTask, checkNowRequestedTask).ConfigureAwait(false) == checkNowRequestedTask)
        {
            // Goes on on the thread pool, not on the thread that requested to check now
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        }

        // Ends the other wait. Cancelled synchronously, so that the poller does not move to the thread pool when the delay ended the wait.
        // The wait for the event is not awaited: it ends only when the event is set or as cancelled.
        waitCancellationSource.Cancel();

        try
        {
            await delayTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The request to check now ended the delay
        }
    }
}
