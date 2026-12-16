using CommunityToolkit.Mvvm.ComponentModel;
using Proton.Drive.App.Windows.Configuration.Hyperlinks;
using Proton.Drive.App.Windows.Toolkit.Threading;
using Proton.Drive.Sdk.Sync.Shared.Authentication;

namespace Proton.Drive.App.Windows.Views.SignIn;

internal sealed class SessionWorkflowViewModel : ObservableObject, ISessionStateAware, IDialogViewModel
{
    private readonly IAuthenticationService _authenticationService;
    private readonly CredentialInputViewModel _credentialInputViewModel;
    private readonly SecondFactorInputViewModel _secondFactorInputViewModel;
    private readonly DataPasswordInputViewModel _dataPasswordInputViewModel;

    private SessionWorkflowStepViewModelBase _currentStepViewModel;
    private bool _isConnecting;

    public SessionWorkflowViewModel(
        IAuthenticationService authenticationService,
        IExternalHyperlinks externalHyperlinks,
        DispatcherScheduler scheduler)
    {
        _authenticationService = authenticationService;

        _credentialInputViewModel = new CredentialInputViewModel(authenticationService, externalHyperlinks, scheduler);
        _secondFactorInputViewModel = new SecondFactorInputViewModel(authenticationService, externalHyperlinks, scheduler);
        _dataPasswordInputViewModel = new DataPasswordInputViewModel(authenticationService);

        _currentStepViewModel = _credentialInputViewModel;
    }

    string? IDialogViewModel.Title => null;

    public SessionWorkflowStepViewModelBase CurrentStepViewModel
    {
        get => _currentStepViewModel;
        private set
        {
            if (SetProperty(ref _currentStepViewModel, value))
            {
                OnPropertyChanged(nameof(IsSecondFactorView));
            }
        }
    }

    public bool IsSecondFactorView => CurrentStepViewModel is SecondFactorInputViewModel;

    public bool IsConnecting
    {
        get => _isConnecting;
        private set => SetProperty(ref _isConnecting, value);
    }

    void ISessionStateAware.OnSessionStateChanged(SessionState value)
    {
        if (value.Status is not (SessionStatus.SigningIn or SessionStatus.Starting))
        {
            ClearPasswords();
        }

        var previousStepViewModel = CurrentStepViewModel;
        var wasConnecting = IsConnecting;

        IsConnecting = value.SigningInStatus == SigningInStatus.Authenticating;

        if (value.Status is SessionStatus.Ending)
        {
            CurrentStepViewModel = _credentialInputViewModel;
            return;
        }

        if (value.Status is not (SessionStatus.SigningIn or SessionStatus.SignedOut))
        {
            return;
        }

        _secondFactorInputViewModel.HandleSessionStateChange(value);

        // The signed-out user is offered to sign in. That state carries the reason the session has ended, if any
        CurrentStepViewModel = value switch
        {
            { Status: SessionStatus.SignedOut } => _credentialInputViewModel,
            { SigningInStatus: SigningInStatus.WaitingForSignIn } => _credentialInputViewModel,
            { SigningInStatus: SigningInStatus.WaitingForSecondFactorAuthentication } => _secondFactorInputViewModel,
            { SigningInStatus: SigningInStatus.WaitingForDataPassword } => _dataPasswordInputViewModel,

            // The app does not start web sign-in, so it has no step that shows the sign-in URL. The credentials step is not shown either,
            // as the sync agent ignores the login password while waiting for web sign-in. Closing the window cancels signing in.
            { SigningInStatus: SigningInStatus.WaitingForWebSignIn } => CurrentStepViewModel,

            _ => CurrentStepViewModel,
        };

        var stepChanged = CurrentStepViewModel != previousStepViewModel;

        // Going back to the credentials step starts a new attempt, so its empty password box is not reported as missing
        if (stepChanged && CurrentStepViewModel == _credentialInputViewModel)
        {
            _credentialInputViewModel.FirstLoginAttempt = false;
        }

        // The step's view is recreated when the step is shown again, and its password box starts empty.
        // The password is cleared before setting the response, so that the response's error is shown instead of the empty password error.
        if (!IsConnecting &&
            (wasConnecting || stepChanged) &&
            CurrentStepViewModel is SessionWorkflowStepWithPasswordViewModel stepWithPassword)
        {
            stepWithPassword.Password = null;
        }

        CurrentStepViewModel.LastResponse = value.Response;
    }

    public void CancelAuthentication()
    {
        _authenticationService.CancelAuthenticationAsync();
        ClearPasswords();
    }

    private void ClearPasswords()
    {
        _credentialInputViewModel.Password = null;
        _credentialInputViewModel.FirstLoginAttempt = false;
        _secondFactorInputViewModel.TotpCode = null;
        _dataPasswordInputViewModel.Password = null;
    }
}
