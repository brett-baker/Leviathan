namespace Leviathan.ViewModels.Licensing;

/// <summary>What the Store says about this copy of the app.</summary>
/// <param name="IsActive">True when the user may run the app: bought, or inside the free trial.</param>
/// <param name="IsTrial">True when the licence is the free trial, not a purchase.</param>
/// <param name="ExpiresAt">When the trial ends; null for a purchase.</param>
public sealed record LicenseSnapshot(bool IsActive, bool IsTrial, DateTimeOffset? ExpiresAt);

/// <summary>Where the app stands with the Store licence.</summary>
public enum LicenseKind
{
    /// <summary>Not a Store copy (a build from Visual Studio, the GitHub release): nothing is checked and nothing is locked.</summary>
    NotApplicable,

    /// <summary>Bought.</summary>
    Full,

    /// <summary>Inside the free trial.</summary>
    Trial,

    /// <summary>The trial ended and the app was not bought.</summary>
    Expired,

    /// <summary>The Store could not be asked (offline, Store unavailable). Never locks the user out.</summary>
    Unknown,
}

/// <summary>The licence at one moment; <see cref="DaysLeft"/> is set while in trial (0 on the last day).</summary>
public sealed record LicenseState(LicenseKind Kind, int DaysLeft = 0)
{
    /// <summary>True when the app must ask for payment before it is used: only after a trial that ended.</summary>
    public bool RequiresPurchase => Kind == LicenseKind.Expired;

    /// <summary>True while the trial banner is shown.</summary>
    public bool IsTrial => Kind == LicenseKind.Trial;
}

/// <summary>The seam to the Microsoft Store (<c>Windows.Services.Store</c>); a fake stands in for it in tests.</summary>
public interface ILicenseSource
{
    /// <summary>True when the process has package identity, i.e. was installed from the Store (or an MSIX).</summary>
    bool IsPackaged { get; }

    /// <summary>Reads the app's licence from the Store. The Store keeps a local copy, so this works offline for a licence it already saw.</summary>
    Task<LicenseSnapshot> GetAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The paid-with-a-free-period rule (Store build): free for the trial the Store sets in Partner Center, then payment is required. A copy
/// that is not from the Store is never checked, and an answer that cannot be had never locks anyone out. Pure, so it is unit-tested with a
/// fake clock and a fake source.
/// </summary>
public sealed class LicenseService(ILicenseSource source, TimeProvider time)
{
    /// <summary>Asks the Store and works out the state.</summary>
    public async Task<LicenseState> CheckAsync(CancellationToken cancellationToken)
    {
        if (!source.IsPackaged)
        {
            return new LicenseState(LicenseKind.NotApplicable);
        }

        try
        {
            return Evaluate(await source.GetAsync(cancellationToken).ConfigureAwait(false), time.GetUtcNow());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new LicenseState(LicenseKind.Unknown);
        }
    }

    /// <summary>The state for what the Store reported at <paramref name="now"/>.</summary>
    public static LicenseState Evaluate(LicenseSnapshot? snapshot, DateTimeOffset now)
    {
        if (snapshot is null)
        {
            return new LicenseState(LicenseKind.Unknown);
        }

        if (!snapshot.IsActive)
        {
            return new LicenseState(LicenseKind.Expired);
        }

        if (!snapshot.IsTrial)
        {
            return new LicenseState(LicenseKind.Full);
        }

        if (snapshot.ExpiresAt is not { } end)
        {
            return new LicenseState(LicenseKind.Unknown); // a trial with no end date cannot be counted down
        }

        return end <= now
            ? new LicenseState(LicenseKind.Expired)
            : new LicenseState(LicenseKind.Trial, (int)Math.Ceiling((end - now).TotalDays));
    }
}
