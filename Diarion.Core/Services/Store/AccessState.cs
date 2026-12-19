namespace Diarion.Services.Store;

/// <summary>What the subscription buys. <see cref="None"/> is also the tier of a legacy user: they
/// write for free, but a paid tier above Base (AI) is not part of that promise.</summary>
public enum AccessTier
{
    None,
    Base,
    Plus
}

/// <summary>Why the current <see cref="AccessState"/> is what it is — shown on the subscription
/// screen, never used for gating on its own.</summary>
public enum AccessSource
{
    None,
    /// <summary>Installed build 2 or earlier: writes for free until <see cref="AccessState.ExpiresAt"/>,
    /// ninety days from the first paid launch (<see cref="StoreCatalog.LegacyFreeDays"/>).</summary>
    Legacy,
    Subscription,
    /// <summary>A subscription inside its introductory offer; same entitlement, different wording.</summary>
    Trial,
    /// <summary>Apple is retrying the payment; access is kept until the grace period ends.</summary>
    GracePeriod,
    /// <summary>No store on this platform yet (Android before Play Billing, Windows, Mac Catalyst).</summary>
    StoreUnavailable
}

/// <summary>
/// The one answer the rest of the app asks: may the user write? Everything else here is for the
/// subscription screen. Read paths never consult this type — spec 15, R0.1.
/// </summary>
public sealed record AccessState(
    bool CanWrite,
    AccessTier Tier,
    AccessSource Source,
    DateTime? ExpiresAt,
    bool WillAutoRenew)
{
    public bool IsReadOnly => !CanWrite;

    /// <summary>AI is a Plus feature for everyone, legacy users included (spec 15, decision 4).</summary>
    public bool HasAi => Tier == AccessTier.Plus;

    /// <summary>Workouts are a Plus feature too (spec 22, D14, R10). What a tier below Plus may
    /// still start, the one trial workout, is the answer of <c>WorkoutAccess</c>.</summary>
    public bool HasWorkouts => Tier == AccessTier.Plus;

    public static AccessState ReadOnly { get; } = new(false, AccessTier.None, AccessSource.None, null, false);

    /// <summary>A 1.0 user inside their free months; <paramref name="until"/> is when the paywall starts to apply.</summary>
    public static AccessState LegacyUntil(DateTime until) => new(true, AccessTier.None, AccessSource.Legacy, until, false);

    public static AccessState StoreUnavailable { get; } = new(true, AccessTier.None, AccessSource.StoreUnavailable, null, false);
}
