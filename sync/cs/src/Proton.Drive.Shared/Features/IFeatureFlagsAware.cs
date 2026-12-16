namespace Proton.Drive.Shared.Features;

/// <summary>
/// Interface for components that need to be notified when feature flags change.
/// </summary>
public interface IFeatureFlagsAware
{
    /// <summary>
    /// Called when feature flags have changed.
    /// </summary>
    /// <remarks>
    /// Notifications are delivered one at a time, so the implementation must not block waiting for another thread
    /// (e.g. by invoking synchronously on the UI thread).
    /// </remarks>
    /// <param name="features">The dictionary of features with their current enabled state.</param>
    void OnFeatureFlagsChanged(IReadOnlyDictionary<Feature, bool> features);
}
