namespace Proton.Drive.Sdk.Sync.Agent.Authentication.WebSignIn;

/// <summary>
/// The durations that tune <see cref="WebSignInPoller"/>: how long a web sign-in waits for the user,
/// and how often it checks for the forked session meanwhile.
/// </summary>
internal sealed record WebSignInPollerSettings
{
    public static WebSignInPollerSettings Default { get; } = new();

    /// <summary>
    /// The interval between the end of a check and the next one, while less than <see cref="SlowIntervalAfter"/>
    /// has passed since the sign-in URL was reported.
    /// </summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The interval for the waits that start <see cref="SlowIntervalAfter"/> or later after the sign-in URL was reported.
    /// </summary>
    public TimeSpan SlowInterval { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How long after the sign-in URL was reported the waits switch from <see cref="Interval"/> to <see cref="SlowInterval"/>.
    /// A wait uses the slow interval if it starts at this time or later.
    /// </summary>
    public TimeSpan SlowIntervalAfter { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long after the sign-in URL was reported the agent stops waiting. It is the lifetime of the user code on the API,
    /// after which the web page accepts it no longer.
    /// </summary>
    public TimeSpan TimeLimit { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The least time between the end of a check, or the sign-in URL being reported, and a check prompted by a request to check now.
    /// </summary>
    public TimeSpan MinCheckNowSpacing { get; init; } = TimeSpan.FromSeconds(1);
}
