namespace Leviathan.ViewModels.Hub;

/// <summary>
/// The 8 colours jobs take in turn (spec §12.6): the strip under the address bar, the Operations rows and the status bar entry of a
/// job all use the same one. Chosen to stay apart in light and dark themes and for common colour-vision deficiencies; red is left out
/// because it is reserved for failures, and a neutral grey is kept for background tasks.
/// </summary>
public static class JobPalette
{
    /// <summary>How many job colours there are.</summary>
    public const int Count = 8;

    private static readonly uint[] Colors =
    [
        0xFF0067C0, // blue
        0xFFC25A00, // orange
        0xFF6B4FBB, // violet
        0xFF2A8A8A, // teal
        0xFFA0457A, // magenta
        0xFF5C7A1F, // olive
        0xFF8A6D00, // ochre
        0xFF3B5B8C, // slate blue
    ];

    /// <summary>The grey of background tasks and of jobs without a colour.</summary>
    public const uint Neutral = 0xFF8A8A8A;

    /// <summary>Red, for failures only (the tip of a line with failed items).</summary>
    public const uint Failure = 0xFFD13438;

    /// <summary>Colour indexes from here up are the colours of kinds of operation (<see cref="KindIndex"/>), not of single jobs.</summary>
    public const int KindBase = 100;

    // Green copies, blue moves, red deletes; the rest follow the same idea: what the job does to your files, at a glance.
    private static readonly uint[] KindColors =
    [
        0xFF107C10, // copy and shortcuts: green
        0xFF0067C0, // move and undo: blue
        0xFFC42B1C, // delete and purge: red
        0xFF6B4FBB, // archives (extract, compress): violet
        0xFF2A8A8A, // sync: teal
        0xFFC25A00, // renames: orange
        0xFF5B6B7B, // checks that change nothing (duplicates, checksums, compare): slate
        Neutral,    // background work
    ];

    /// <summary>The colour index of a kind of operation: green copy, blue move, red delete, violet archives, teal sync, orange rename, slate checks.</summary>
    public static int KindIndex(Contracts.JobKind kind) => KindBase + kind switch
    {
        Contracts.JobKind.Copy or Contracts.JobKind.Link => 0,
        Contracts.JobKind.Move or Contracts.JobKind.Restore => 1,
        Contracts.JobKind.Delete or Contracts.JobKind.Purge => 2,
        Contracts.JobKind.Extract or Contracts.JobKind.Compress => 3,
        Contracts.JobKind.Sync => 4,
        Contracts.JobKind.Rename or Contracts.JobKind.BulkRename => 5,
        Contracts.JobKind.FindDuplicates or Contracts.JobKind.Checksum or Contracts.JobKind.Compare => 6,
        _ => 7,
    };

    /// <summary>The colour as 0xAARRGGBB; the neutral grey for an index that is neither a job colour (0 to 7) nor a kind colour.</summary>
    public static uint Argb(int index) =>
        index is >= 0 and < Count ? Colors[index]
        : index >= KindBase && index - KindBase < KindColors.Length ? KindColors[index - KindBase]
        : Neutral;
}
