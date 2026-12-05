namespace Leviathan.ViewModels.Settings;

/// <summary>The settings the user pinned to the Quick settings tab of the status hub (spec §16.1), in the order they were pinned.</summary>
public sealed record QuickSettingsChoice
{
    /// <summary>The most settings the tab holds unless the user changes it.</summary>
    public const int DefaultMax = 10;

    /// <summary>The largest limit the user can set.</summary>
    public const int HighestMax = 30;

    /// <summary>Ids of the pinned settings (see <see cref="QuickSettingsCatalog"/>). Empty until the user pins one.</summary>
    public IReadOnlyList<string> Ids { get; init; } = [];

    /// <summary>How many settings the tab may hold (Settings > General); 1 to <see cref="HighestMax"/>.</summary>
    public int Max { get; init; } = DefaultMax;
}

/// <summary>
/// The rules for pinning settings to the Quick settings tab: any setting of the sheet can be pinned, each once, up to the limit the user
/// chose. The id of a setting is its page and title (made by the settings sheet); ids saved by earlier builds are mapped to the new ones.
/// </summary>
public static class QuickSettingsCatalog
{
    // Builds before the sheet's own ids named the eight settings that had a quick control like this.
    private static readonly Dictionary<string, string> Legacy = new(StringComparer.Ordinal)
    {
        ["running"] = "OperationsPage/Operations at once",
        ["perDevice"] = "OperationsPage/At once on one drive or share",
        ["background"] = "OperationsPage/Background jobs at once",
        ["networkSizes"] = "NetworkPage/Count the size of folders on network drives",
        ["networkThumbs"] = "NetworkPage/Make thumbnails of files on network drives",
        ["bandwidth"] = "OperationsPage/Speed limit",
        ["schedule"] = "OperationsPage/Use a different limit at certain hours",
        ["verify"] = "OperationsPage/Check copies against their sources",
    };

    /// <summary>The limit as it applies: 1 to <see cref="QuickSettingsChoice.HighestMax"/>.</summary>
    public static int Limit(QuickSettingsChoice? choice) => Math.Clamp(choice?.Max ?? QuickSettingsChoice.DefaultMax, 1, QuickSettingsChoice.HighestMax);

    /// <summary>The pinned ids with old ones mapped, repeats and blanks dropped, in order. Not cut to the limit: a lowered limit keeps what was pinned.</summary>
    public static IReadOnlyList<string> Known(IEnumerable<string>? chosen) =>
        [.. (chosen ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => Legacy.GetValueOrDefault(id, id)).Distinct()];

    /// <summary>True when one more setting may be pinned.</summary>
    public static bool HasRoom(QuickSettingsChoice? choice) => Known(choice?.Ids).Count < Limit(choice);

    /// <summary>The ids with <paramref name="id"/> added at the end; unchanged when it is already there or the tab is full.</summary>
    public static IReadOnlyList<string> Add(QuickSettingsChoice? choice, string id)
    {
        var have = Known(choice?.Ids);
        var wanted = Known([id]);
        return wanted.Count == 0 || have.Contains(wanted[0]) || have.Count >= Limit(choice) ? have : [.. have, wanted[0]];
    }

    /// <summary>The ids without <paramref name="id"/>.</summary>
    public static IReadOnlyList<string> Remove(IEnumerable<string>? chosen, string id)
    {
        var gone = Known([id]);
        return [.. Known(chosen).Where(x => gone.Count == 0 || x != gone[0])];
    }
}
