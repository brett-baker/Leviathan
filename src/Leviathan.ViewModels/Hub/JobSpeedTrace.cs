namespace Leviathan.ViewModels.Hub;

/// <summary>
/// The speed of each running job against how far it has got (spec §12.6): one sample about every second, kept for the whole job, not
/// just the last two minutes, so the expanded activity strip can draw the speed across the full width of the bar, at the place the
/// bar had reached when that speed was measured. A long job keeps at most <see cref="MaxSamples"/> samples: when it fills, every
/// second one is dropped and the picture stays the same shape.
/// </summary>
public sealed class JobSpeedTrace(TimeProvider? time = null)
{
    /// <summary>The most samples kept for one job.</summary>
    public const int MaxSamples = 400;

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<Guid, Track> _tracks = [];

    private sealed class Track
    {
        public List<(double X, double Speed)> Samples { get; } = [];

        public DateTimeOffset Last { get; set; } = DateTimeOffset.MinValue;
    }

    /// <summary>Notes the job's speed (bytes a second) at <paramref name="fraction"/> (0 to 1) of the way, if a second has passed since the last note.</summary>
    public void Record(Guid job, double fraction, double speed)
    {
        var now = _time.GetUtcNow();
        if (!_tracks.TryGetValue(job, out var track))
        {
            _tracks[job] = track = new Track();
        }

        if (now - track.Last < Interval)
        {
            return;
        }

        track.Last = now;
        var x = Math.Clamp(fraction, 0, 1);
        if (track.Samples.Count > 0)
        {
            x = Math.Max(x, track.Samples[^1].X); // the bar never goes back
        }

        track.Samples.Add((x, Math.Max(0, speed)));
        if (track.Samples.Count > MaxSamples)
        {
            var thinned = track.Samples.Where((_, i) => i % 2 == 0 || i == track.Samples.Count - 1).ToList();
            track.Samples.Clear();
            track.Samples.AddRange(thinned);
        }
    }

    /// <summary>The samples of a job, oldest first (position along the bar, bytes a second).</summary>
    public IReadOnlyList<(double X, double Speed)> Points(Guid job) => _tracks.TryGetValue(job, out var track) ? [.. track.Samples] : [];

    /// <summary>Forgets every job not in <paramref name="running"/>.</summary>
    public void Keep(IEnumerable<Guid> running)
    {
        ArgumentNullException.ThrowIfNull(running);
        var keep = running.ToHashSet();
        foreach (var gone in _tracks.Keys.Where(id => !keep.Contains(id)).ToList())
        {
            _tracks.Remove(gone);
        }
    }
}
