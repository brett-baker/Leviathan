namespace Leviathan.ViewModels.Settings;

/// <summary>The settings the user chose for the Quick settings tab of the status hub (spec §16.1), in the order they were added.</summary>
public sealed record QuickSettingsChoice
{
    /// <summary>Ids from <see cref="QuickSettingsCatalog"/>. Empty until the user adds one: the tab starts with just "All settings".</summary>
    public IReadOnlyList<string> Ids { get; init; } = [];
}

/// <summary>One setting that can be put on the Quick settings tab.</summary>
/// <param name="Id">Stable id, stored in the settings file.</param>
/// <param name="Title">What the user reads in the "Add a setting" list.</param>
/// <param name="Group">The heading it is listed under.</param>
public sealed record QuickSettingInfo(string Id, string Title, string Group);

/// <summary>
/// The settings that have a control on the Quick settings tab, and the rules for choosing among them (add once, remove, forget ids this
/// build does not know so a newer or older copy's file never breaks the tab).
/// </summary>
public static class QuickSettingsCatalog
{
    /// <summary>Every setting that can be added, in the order the picker lists them.</summary>
    public static IReadOnlyList<QuickSettingInfo> All { get; } =
    [
        new("running", "Copies, moves and deletes at once", "How much runs at once"),
        new("perDevice", "At once on one drive or share", "How much runs at once"),
        new("background", "Background work at once", "How much runs at once"),
        new("networkSizes", "Count the size of folders on network drives", "On network drives"),
        new("networkThumbs", "Make thumbnails of files on network drives", "On network drives"),
        new("bandwidth", "Limit for all copies and moves", "Copy speed"),
        new("schedule", "A different limit at set times", "Copy speed"),
        new("verify", "Check copies against the original", "Safety"),
    ];

    /// <summary>The ids in <paramref name="chosen"/> this build knows, once each, in order.</summary>
    public static IReadOnlyList<string> Known(IEnumerable<string>? chosen) =>
        [.. (chosen ?? []).Where(id => All.Any(s => s.Id == id)).Distinct()];

    /// <summary>The settings not on the tab yet (what the "Add a setting" list offers).</summary>
    public static IReadOnlyList<QuickSettingInfo> Available(IEnumerable<string>? chosen)
    {
        var have = Known(chosen);
        return [.. All.Where(s => !have.Contains(s.Id))];
    }

    /// <summary>The choice with <paramref name="id"/> added at the end (unchanged when it is already there or unknown).</summary>
    public static IReadOnlyList<string> Add(IEnumerable<string>? chosen, string id)
    {
        var have = Known(chosen);
        return have.Contains(id) || All.All(s => s.Id != id) ? have : [.. have, id];
    }

    /// <summary>The choice without <paramref name="id"/>.</summary>
    public static IReadOnlyList<string> Remove(IEnumerable<string>? chosen, string id) => [.. Known(chosen).Where(x => x != id)];
}
