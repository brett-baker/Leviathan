using Leviathan.Contracts;
using Leviathan.ViewModels.Folders;

namespace Leviathan.ViewModels.Hub;

/// <summary>How a strip line is drawn (spec §12.6).</summary>
public enum StripLineStyle
{
    /// <summary>A solid line filling left to right.</summary>
    Solid,

    /// <summary>A moving shimmer: the total is not known yet (enumerating).</summary>
    Shimmer,

    /// <summary>A dashed line: the job is paused.</summary>
    Dashed,

    /// <summary>A pulsing line: the job waits for a share to answer.</summary>
    Pulse,
}

/// <summary>One line of the activity strip.</summary>
/// <param name="JobId">The job the line stands for; null for the merged line.</param>
/// <param name="ColorIndex">The job's colour (0 to 7), or -1 for the neutral grey of a merged line.</param>
/// <param name="Fraction">How much of the line is filled, 0 to 1.</param>
/// <param name="Style">Solid, shimmer, dashed or pulse.</param>
/// <param name="RedTip">True when the job has failed items nobody has looked at yet.</param>
/// <param name="Tooltip">Job name, percent, bytes, speed and ETA (the merged line lists its jobs).</param>
/// <param name="MergedCount">For the merged line, how many jobs it stands for; otherwise 0.</param>
public sealed record StripLine(Guid? JobId, int ColorIndex, double Fraction, StripLineStyle Style, bool RedTip, string Tooltip, int MergedCount);

/// <summary>One job in the expanded activity strip (spec §12.6): its words, how far it is, and its speed along the whole bar.</summary>
/// <param name="JobId">The job.</param>
/// <param name="ColorIndex">The colour of the kind of operation.</param>
/// <param name="Title">What it is doing, left: e.g. "Copy 12 items to import".</param>
/// <param name="Current">The file it is on; for a job that waits, is paused or has a question, the reason instead.</param>
/// <param name="Stats">Right: "12 items left  ·  38%  ·  3 min left", whatever is known.</param>
/// <param name="Speed">The current speed, e.g. "52.6 MB/s", or empty; the graph shows it.</param>
/// <param name="Fraction">How far along, 0 to 1 (0 when not known).</param>
/// <param name="CanCancel">The job can be cancelled.</param>
/// <param name="Style">Running, paused, waiting or counting.</param>
/// <param name="NeedsAttention">The job has a question or a failure to look at.</param>
/// <param name="Trace">Speed samples: position along the bar (0 to 1) and bytes a second.</param>
/// <param name="Ceiling">The speed that reaches the top of the graph; follows the recent speed so slow stretches stay readable.</param>
/// <param name="ConflictCount">How many name clashes the job waits on an answer for (0 = none); the expanded card shows a bar to answer them.</param>
public sealed record StripCard(Guid JobId, int ColorIndex, string Title, string Current, string Stats, string Speed, double Fraction, bool CanCancel, StripLineStyle Style, bool NeedsAttention, IReadOnlyList<(double X, double Speed)> Trace, double Ceiling, int ConflictCount = 0);

/// <summary>
/// What the activity strip under the address bar draws (spec §12.6): one thin line per running job, at most
/// <see cref="MaxLines"/>; when there are more jobs the last slot becomes one combined line with a "+N" badge. Paused, waiting and
/// still-enumerating jobs look different from running ones, and a job with failed items keeps a red tip until its report is opened.
/// Queued jobs have no line yet. When nothing is going on the list is empty and the strip takes no space. The model only reads
/// <see cref="OperationsModel"/>, so it needs no UI thread.
/// </summary>
public sealed class ActivityStripModel
{
    /// <summary>How many lines stack before the rest merge into the last one.</summary>
    public const int MaxLines = 4;

    /// <summary>How many jobs the expanded strip shows with a graph each; the rest are in the Operations tab.</summary>
    public const int MaxCards = 2;

    private readonly OperationsModel _operations;
    private readonly JobSpeedTrace _trace;

    /// <summary>Creates the model over the operations list.</summary>
    public ActivityStripModel(OperationsModel operations, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(operations);
        _operations = operations;
        _trace = new JobSpeedTrace(time);
    }

    private IEnumerable<OperationEntry> Shown() => _operations.Entries.Where(e => e.State != JobState.Queued && (e.IsActive || e.NeedsAttention));

    /// <summary>Takes a speed sample of every running job (about once a second is kept) and forgets finished jobs. Call it when the operations change.</summary>
    public void Sample()
    {
        var shown = Shown().ToList();
        foreach (var entry in shown.Where(e => e.State == JobState.Running && e.Percent is not null))
        {
            if (entry.BytesTotal > 0)
            {
                _trace.Report(entry.Id, entry.Percent!.Value / 100.0, entry.BytesDone, entry.BytesTotal);
            }
            else
            {
                _trace.Record(entry.Id, entry.Percent!.Value / 100.0, entry.Speeds is { Count: > 0 } speeds ? speeds[^1] : 0);
            }
        }

        _trace.Keep(shown.Select(e => e.Id));
    }

    /// <summary>The jobs of the expanded strip (at most <see cref="MaxCards"/>) and how many more there are.</summary>
    public (IReadOnlyList<StripCard> Cards, int More) Cards()
    {
        var shown = Shown().ToList();
        var cards = shown.Take(MaxCards).Select(Card).ToList();
        return (cards, Math.Max(0, shown.Count - MaxCards));
    }

    /// <summary>How many of the latest samples set the scale of the graph.</summary>
    internal const int ScaleWindow = 60;

    private StripCard Card(OperationEntry entry)
    {
        var trace = _trace.Points(entry.Id).ToList();
        var speed = _trace.CurrentSpeed(entry.Id) ?? (entry.Speeds is { Count: > 0 } speeds ? speeds[^1] : 0);

        // The samples come about four times a second; the live end of the graph and the percent follow the predicted position, which
        // moves on between reports at the average speed (and never goes back), so they move smoothly.
        var fraction = Math.Clamp((entry.Percent ?? 0) / 100.0, 0, 1);
        if (entry.State == JobState.Running && entry.Percent is not null)
        {
            fraction = _trace.Predicted(entry.Id, fraction);
            if (trace.Count == 0 || fraction > trace[^1].X)
            {
                trace.Add((fraction, speed));
            }
        }

        var stats = new List<string>();
        if (entry.ItemsLeft is { } left and > 0)
        {
            stats.Add(left == 1 ? "1 item left" : $"{left:N0} items left");
        }

        if (entry.Percent is not null)
        {
            stats.Add($"{fraction * 100:0}%");
        }

        if (entry.Remaining is { } time)
        {
            stats.Add(OperationsModel.Remaining(time));
        }

        return new StripCard(
            entry.Id,
            entry.ColorIndex,
            entry.Title,
            string.IsNullOrEmpty(entry.CurrentItem) || entry.State != JobState.Running ? entry.Detail : FileNameOf(entry.CurrentItem),
            string.Join("  \u00B7  ", stats),
            speed > 0 ? DisplayFormat.Size((long)speed) + "/s" : string.Empty,
            fraction,
            entry.CanCancel,
            StyleOf(entry),
            entry.NeedsAttention,
            trace,
            CeilingOf(trace, speed),
            entry.Conflicts is { } conflicts && entry.State is JobState.Running or JobState.Waiting ? conflicts.TotalCount : 0);
    }

    // The top of the graph follows what the job is doing now: the fastest of the latest samples (with a little headroom), but never
    // below a quarter of the fastest ever, so a short stall does not blow a flat line up to full height. Older fast stretches that
    // are above it are cut off at the top; a slow stretch stays readable, which a scale set by one early burst would not allow.
    internal static double CeilingOf(IReadOnlyList<(double X, double Speed)> trace, double speed)
    {
        var recent = trace.Count == 0 ? 0 : trace.Skip(Math.Max(0, trace.Count - ScaleWindow)).Max(t => t.Speed);
        var overall = trace.Count == 0 ? 0 : trace.Max(t => t.Speed);
        return Math.Max(1, Math.Max(Math.Max(recent, speed), overall * 0.25) * 1.1);
    }

    private static string FileNameOf(string item)
    {
        var cut = item.LastIndexOfAny(['\\', '/']);
        return cut >= 0 && cut < item.Length - 1 ? item[(cut + 1)..] : item;
    }

    /// <summary>The lines as they are now, top to bottom.</summary>
    public IReadOnlyList<StripLine> Lines
    {
        get
        {
            var shown = Shown().ToList();
            if (shown.Count <= MaxLines)
            {
                return [.. shown.Select(Single)];
            }

            var lines = shown.Take(MaxLines - 1).Select(Single).ToList();
            lines.Add(Merge([.. shown.Skip(MaxLines - 1)]));
            return lines;
        }
    }

    private StripLine Single(OperationEntry entry) => new(
        entry.Id,
        entry.ColorIndex,
        entry.State == JobState.Running && entry.Percent is { } percent ? _trace.Predicted(entry.Id, Math.Clamp(percent / 100.0, 0, 1)) : Math.Clamp((entry.Percent ?? 0) / 100.0, 0, 1),
        StyleOf(entry),
        entry.NeedsAttention,
        entry.Tooltip,
        0);

    private static StripLineStyle StyleOf(OperationEntry entry) => entry.State switch
    {
        JobState.Paused => StripLineStyle.Dashed,
        JobState.Waiting => StripLineStyle.Pulse,
        _ when entry.IsActive && entry.Percent is null => StripLineStyle.Shimmer,
        _ => StripLineStyle.Solid,
    };

    private static StripLine Merge(IReadOnlyList<OperationEntry> entries)
    {
        var known = entries.Where(e => e.Percent is not null).Select(e => e.Percent!.Value).ToList();
        var fraction = known.Count == 0 ? 0 : known.Average() / 100.0;
        var tooltip = string.Join(Environment.NewLine, entries.Select(e => e.Title));
        return new StripLine(null, -1, Math.Clamp(fraction, 0, 1), known.Count == 0 ? StripLineStyle.Shimmer : StripLineStyle.Solid, entries.Any(e => e.NeedsAttention), tooltip, entries.Count);
    }
}
