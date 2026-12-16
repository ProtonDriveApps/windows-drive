namespace Proton.Drive.App.Onboarding;

internal sealed class OnboardingConfig
{
    /// <summary>
    /// Whether onboarding ends with the step that offers more storage. Releases turn it on and off around sales.
    /// </summary>
    public bool UpgradeStorageStepEnabled { get; internal set; }
}
