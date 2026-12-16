using Proton.Drive.App.Onboarding;
using Proton.Drive.Sdk.Sync.Shared.Authentication;
using Proton.Drive.Shared;

namespace Proton.Drive.App.Windows;

internal sealed class AppLifecycleService
{
    private SessionState _sessionState = SessionState.None;
    private OnboardingState _onboardingState = OnboardingState.Initial;
    private AppLifecycleState _state = AppLifecycleState.Initial;
    private bool _isQuiet;

    public AppLifecycleService(AppArguments appArguments)
    {
        _isQuiet = appArguments.LaunchMode is AppLaunchMode.Quiet;
    }

    public event EventHandler<AppLifecycleState>? StateChanged;

    public void SetSessionState(SessionState value)
    {
        _sessionState = value;
        RefreshState();
    }

    public void SetOnboardingState(OnboardingState value)
    {
        _onboardingState = value;
        RefreshState();
    }

    public void Activate()
    {
        _isQuiet = false;
        RefreshState(forceNotify: true);
    }

    private void RefreshState(bool forceNotify = false)
    {
        SetState(GetState(), forceNotify);
    }

    private void SetState(AppLifecycleState state, bool forceNotify)
    {
        if (!forceNotify && state == _state)
        {
            return;
        }

        var previousState = _state;
        _state = state;

        if (_isQuiet)
        {
            if (previousState.CurrentWindow is AppWindow.None || previousState.CurrentWindow == state.CurrentWindow)
            {
                // Prevent showing the first window if the app was started in quiet mode
                return;
            }

            _isQuiet = false;
        }

        StateChanged?.Invoke(this, state);
    }

    private AppLifecycleState GetState()
    {
        var window = GetActiveWindow();

        return new AppLifecycleState(window);
    }

    private AppWindow GetActiveWindow()
    {
        var sessionState = _sessionState;

        // The user is signed out or is signing in, which includes the account setup that follows signing in
        if (sessionState.Status is SessionStatus.SignedOut || sessionState.SigningInStatus is not SigningInStatus.None)
        {
            return AppWindow.SignIn;
        }

        return sessionState.Status switch
        {
            // The sign-in window stays until the session has ended, other windows are closed at once
            SessionStatus.Ending => _state.CurrentWindow is AppWindow.SignIn ? AppWindow.SignIn : AppWindow.None,

            SessionStatus.Started => _onboardingState.Status is OnboardingStatus.Onboarding ? AppWindow.Onboarding : AppWindow.Main,

            // The persisted session could not be validated, e.g. offline. The main window shows the error and stays while retrying
            SessionStatus.Failed => AppWindow.Main,
            SessionStatus.Starting when !sessionState.IsFirstSessionStart => AppWindow.Main,

            // The persisted session has not been checked yet, or is being validated for the first time
            _ => AppWindow.None,
        };
    }
}
