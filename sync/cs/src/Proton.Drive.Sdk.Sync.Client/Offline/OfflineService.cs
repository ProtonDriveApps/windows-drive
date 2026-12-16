using System.Net;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.CircuitBreaker;
using Polly.Fallback;
using Proton.Drive.Sdk.Sync.Client.Configuration;
using Proton.Drive.Shared.Client;
using Proton.Drive.Shared.Net.Http;
using Proton.Drive.Shared.Offline;
using Proton.Drive.Shared.Threading;
using Proton.Drive.Shared.Update;

namespace Proton.Drive.Sdk.Sync.Client.Offline;

internal sealed class OfflineService : IOfflineService, IOfflinePolicyProvider, IDisposable
{
    private static readonly TimeSpan TimerDelayAfterSwitchingOnline = TimeSpan.FromSeconds(2);

    private readonly TooManyRequestsBlockedEndpoints _blockedEndpoints;
    private readonly Lazy<IEnumerable<IOfflineStateAware>> _offlineStateAware;
    private readonly Lazy<IEnumerable<IUpdateRequiredAware>> _updateRequiredAware;
    private readonly ILogger<OfflineService> _logger;

    private readonly CircuitBreakerManualControl _manualControl = new();
    private readonly CircuitBreakerStateProvider _stateProvider = new();
    private readonly ResiliencePipeline<HttpResponseMessage> _resiliencyPipeline;

    private readonly ISchedulerTimer _timer;

    private readonly Lock _statusLock = new();

    // Last status reported to listeners, guarded by _statusLock and written by the circuit breaker
    // callbacks and the timer tick. It can be Testing while the circuit is still open.
    private OfflineStatus _status = OfflineStatus.Online;

    private volatile bool _appUpdateRequired;

    public OfflineService(
        DriveApiConfig config,
        IScheduler scheduler,
        TooManyRequestsBlockedEndpoints blockedEndpoints,
        Lazy<IEnumerable<IOfflineStateAware>> offlineStateAware,
        Lazy<IEnumerable<IUpdateRequiredAware>> updateRequiredAware,
        TimeProvider timeProvider,
        ILogger<OfflineService> logger)
    {
        _blockedEndpoints = blockedEndpoints;
        _offlineStateAware = offlineStateAware;
        _updateRequiredAware = updateRequiredAware;
        _logger = logger;

        var circuitBreakerOptions = new CircuitBreakerStrategyOptions<HttpResponseMessage>
        {
            ShouldHandle = new PredicateBuilder<HttpResponseMessage>()
                .Handle<Exception>(IsNotOperationCanceledException)
                .HandleResult(IsWorthBreaking),
            SamplingDuration = TimeSpan.FromMinutes(7),
            MinimumThroughput = 20,
            FailureRatio = 0.7,
            BreakDuration = config.DelayBeforeSwitchingOnline,
            ManualControl = _manualControl,
            StateProvider = _stateProvider,
            OnOpened = OnOpened,
            OnClosed = OnClosed,
            OnHalfOpened = OnHalfOpen,
        };

        var fallbackOptions = new FallbackStrategyOptions<HttpResponseMessage>
        {
            ShouldHandle = new PredicateBuilder<HttpResponseMessage>().HandleResult(IsClientError),
            FallbackAction = FallbackAction,
        };

        _resiliencyPipeline = new ResiliencePipelineBuilder<HttpResponseMessage> { TimeProvider = timeProvider }
            .AddCircuitBreaker(circuitBreakerOptions)
            .AddFallback(fallbackOptions)
            .Build();

        _timer = scheduler.CreateTimer();
        _timer.Interval = config.DelayBeforeSwitchingOnline + TimerDelayAfterSwitchingOnline;
        _timer.Tick += OnTimerTick;
    }

    public void ForceOnline()
    {
        if (_appUpdateRequired)
        {
            _logger.LogWarning("Won't reset the offline state, the app update is required");
            return;
        }

        // Clearing HTTP endpoints blocked because of too many requests
        _blockedEndpoints.Clear();

        /* While testing, the next API request is let through to see if it is online,
         * so the circuit is not closed before that request succeeds. Otherwise, a failed setup
         * retried when testing is reported would report online while the API is unreachable. */
        lock (_statusLock)
        {
            if (_status == OfflineStatus.Testing || _stateProvider.CircuitState != CircuitState.Open)
            {
                return;
            }

            _logger.LogInformation("Resetting the offline state");
            _ = _manualControl.CloseAsync();
        }
    }

    public ResiliencePipeline<HttpResponseMessage> GetPolicy() => _resiliencyPipeline;

    public void Dispose()
    {
        _timer.Dispose();
    }

    private static bool IsNotOperationCanceledException(Exception exception)
    {
        return exception is not OperationCanceledException;
    }

    private static bool IsWorthBreaking(HttpResponseMessage message)
    {
        return message.StatusCode switch
        {
            >= HttpStatusCode.OK and < HttpStatusCode.Ambiguous => false,   // 2xx
            HttpStatusCode.Unauthorized => false,                           // 401
            HttpStatusCode.Forbidden => false,                              // 403
            HttpStatusCode.NotFound => false,                               // 404
            HttpStatusCode.Conflict => false,                               // 409
            HttpStatusCode.UnprocessableEntity => false,                    // 422
            _ => true,
        };
    }

    private static bool IsClientError(HttpResponseMessage message)
    {
        return message.StatusCode is >= HttpStatusCode.BadRequest and <= HttpStatusCode.InternalServerError;
    }

    private static bool IsAppUpdateRequired(ApiResponse? apiResponse)
    {
        return apiResponse is
        {
            Code: ResponseCode.InvalidApp or ResponseCode.OutdatedApp,
        };
    }

    private async ValueTask<Outcome<HttpResponseMessage>> FallbackAction(FallbackActionArguments<HttpResponseMessage> args)
    {
        var response = args.Outcome.Result;
        if (response == null)
        {
            return args.Outcome;
        }

        var apiResponse = await response.TryReadFromJsonAsync<ApiResponse?>(CancellationToken.None).ConfigureAwait(false);

        if (IsAppUpdateRequired(apiResponse))
        {
            HandleAppUpdateRequired();
        }

        return args.Outcome;
    }

    private ValueTask OnOpened(OnCircuitOpenedArguments<HttpResponseMessage> args)
    {
        _logger.LogInformation("Service offline: API requests cannot flow.");

        _timer.Start();
        OnStateChanged(OfflineStatus.Offline);

        return ValueTask.CompletedTask;
    }

    private ValueTask OnHalfOpen(OnCircuitHalfOpenedArguments args)
    {
        _logger.LogInformation("Service offline: Single API request can flow to see if it is online");

        _timer.Stop();
        OnStateChanged(OfflineStatus.Testing);

        return ValueTask.CompletedTask;
    }

    private ValueTask OnClosed(OnCircuitClosedArguments<HttpResponseMessage> args)
    {
        _logger.LogInformation("Service online: API requests flow normally.");

        _timer.Stop();
        OnStateChanged(OfflineStatus.Online);

        return ValueTask.CompletedTask;
    }

    private void OnStateChanged(OfflineStatus status)
    {
        lock (_statusLock)
        {
            if (_status == status)
            {
                return;
            }

            _status = status;

            foreach (var listener in _offlineStateAware.Value)
            {
                // A listener reporting a newer status re-entrantly has already notified all listeners
                if (_status != status)
                {
                    break;
                }

                listener.OnOfflineStateChanged(status);
            }
        }
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        /* The Polly circuit breaker switches to half-open only when a request passes through,
         * and nothing sends requests while offline. The timer elapses after the break duration,
         * when the next request is let through, so report testing to let failed setup be retried.
         * When the app update is required, the circuit stays open until the app is updated,
         * so no request is let through and testing is not reported. */
        lock (_statusLock)
        {
            if (_status != OfflineStatus.Offline || _appUpdateRequired)
            {
                return;
            }

            _logger.LogInformation("Service offline: Break duration elapsed, next API request can flow to see if it is online");

            _timer.Stop();
            OnStateChanged(OfflineStatus.Testing);
        }
    }

    private void HandleAppUpdateRequired()
    {
        if (_appUpdateRequired)
        {
            return;
        }

        // Set before isolating, so that the timer does not report testing for the isolated circuit
        _appUpdateRequired = true;
        _manualControl.IsolateAsync();

        OnAppUpdateRequired();
    }

    private void OnAppUpdateRequired()
    {
        foreach (var listener in _updateRequiredAware.Value)
        {
            listener.OnUpdateRequired();
        }
    }
}
