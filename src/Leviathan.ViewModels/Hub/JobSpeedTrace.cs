namespace Leviathan.ViewModels.Hub;

/// <summary>
/// The speed of each running job against how far it has got (spec §12.6): a sample about four times a second, kept for the whole job,
/// not just the last two minutes, so the expanded activity strip can draw the speed across the full width of the bar, at the place the
/// bar had reached when that speed was measured. A long job keeps at most <see cref="MaxSamples"/> samples: when it fills, every
/// second one is dropped and the picture stays the same shape.
/// <para>
/// The speed is the average over the last <see cref="Window"/> of bytes done, not the rate of the latest second: a copy delivers its
/// bytes in bursts (a chunk, a file, a flush) and the rate of one short stretch jumps about, where the average of several seconds is
/// what the transfer is really doing. <see cref="Predicted"/> lets the bar and the percent keep moving at that speed between reports,
/// without ever going backwards or running far ahead of what was reported.
/// </para>
/// </summary>
public sealed class JobSpeedTrace(TimeProvider? time = null)
{
    /// <summary>The most samples kept for one job.</summary>
    public const int MaxSamples = 600;

    /// <summary>How far back the average looks.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(4);

    /// <summary>The longest the bar is moved on by guessing, after the last report (a stalled transfer then shows as a stall).</summary>
    public static readonly TimeSpan MaxLead = TimeSpan.FromSeconds(1.5);

    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<Guid, Track> _tracks = [];

    private sealed class Track
    {
        public List<(double X, double Speed)> Samples { get; } = [];

        public DateTimeOffset Last { get; set; } = DateTimeOffset.MinValue;

        public Queue<(DateTimeOffset At, long Bytes)> Window { get; } = new();

        public double? Speed { get; set; }

        public double Truth { get; set; }

        public DateTimeOffset TruthAt { get; set; }

        public long Total { get; set; }

        public double Shown { get; set; }
    }

    /// <summary>
    /// A report of how far the job is: <paramref name="bytesDone"/> of <paramref name="bytesTotal"/> (<paramref name="fraction"/> is the
    /// same as a share). Works out the speed over the last <see cref="Window"/> and, about four times a second, adds a sample to the trace.
    /// </summary>
    public void Report(Guid job, double fraction, long bytesDone, long bytesTotal)
    {
        var now = _time.GetUtcNow();
        if (!_tracks.TryGetValue(job, out var track))
        {
            _tracks[job] = track = new Track();
        }

        track.Window.Enqueue((now, bytesDone));
        while (track.Window.Count > 2 && now - track.Window.Peek().At > Window)
        {
            track.Window.Dequeue();
        }

        var first = track.Window.Peek();
        var seconds = (now - first.At).TotalSeconds;
        if (seconds > 0.2)
        {
            track.Speed = Math.Max(0, (bytesDone - first.Bytes) / seconds);
        }

        track.Truth = Math.Clamp(fraction, 0, 1);
        track.TruthAt = now;
        track.Total = bytesTotal;
        Record(job, fraction, track.Speed ?? 0);
    }

    /// <summary>The average speed over the window, bytes a second, or null before there is enough to say.</summary>
    public double? CurrentSpeed(Guid job) => _tracks.TryGetValue(job, out var track) ? track.Speed : null;

    /// <summary>
    /// How far the job probably is now (0 to 1): the last reported share plus what the average speed would have moved since, for at most
    /// <see cref="MaxLead"/>, never above 99.9% before it is reported done, and never less than it showed before. The next report
    /// moves it forward if it was behind and holds it if it was ahead, so the bar only ever goes one way.
    /// </summary>
    public double Predicted(Guid job, double reported)
    {
        if (!_tracks.TryGetValue(job, out var track) || track.Total <= 0 || track.Speed is not { } speed || reported >= 1)
        {
            return reported;
        }

        var lead = Math.Min((_time.GetUtcNow() - track.TruthAt).TotalSeconds, MaxLead.TotalSeconds);
        var guess = reported + (speed * lead / track.Total);
        var shown = Math.Max(Math.Max(Math.Min(guess, 0.999), reported), track.Shown);
        track.Shown = shown;
        return shown;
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
