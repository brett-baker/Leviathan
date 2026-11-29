using System.Diagnostics;
using System.Globalization;

namespace Leviathan.Engine.Transfers;

/// <summary>
/// An opt-in timing log of each file a copy or move handles, to find out where the time goes before changing the engine: how long the
/// bytes took, how long verifying and removing the original took, and the gap between one file ending and the next starting (the per-file
/// cost that running files in parallel would hide). Switched on by the environment variable <c>LEVIATHAN_COPY_TIMING=1</c>; off, it costs
/// one check. One line per file in <c>copy-timing.log</c> beside the other logs. Diagnostics only: a failure to write is ignored.
/// </summary>
internal static class CopyTiming
{
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("LEVIATHAN_COPY_TIMING") == "1";
    private static readonly Lock Gate = new();
    private static long _lastEnd;

    /// <summary>Starts timing a file; null when the log is off.</summary>
    public static long? Begin() => Enabled ? Stopwatch.GetTimestamp() : null;

    /// <summary>Writes the line for a finished file.</summary>
    public static void End(long? begun, string name, string path, long bytes, long copied, long verified, long finished)
    {
        if (begun is not { } start)
        {
            return;
        }

        try
        {
            string line;
            lock (Gate)
            {
                var gap = _lastEnd == 0 ? 0 : Stopwatch.GetElapsedTime(_lastEnd, start).TotalMilliseconds;
                _lastEnd = finished;
                var total = Stopwatch.GetElapsedTime(start, finished).TotalMilliseconds;
                var copyMs = Stopwatch.GetElapsedTime(start, copied).TotalMilliseconds;
                var verifyMs = Stopwatch.GetElapsedTime(copied, verified).TotalMilliseconds;
                var restMs = Stopwatch.GetElapsedTime(verified, finished).TotalMilliseconds;
                var mbps = copyMs > 0 ? bytes / 1048576.0 / (copyMs / 1000.0) : 0;
                line = string.Create(CultureInfo.InvariantCulture,
                    $"{DateTimeOffset.Now:HH:mm:ss.fff} {path,-16} gap {gap,7:0} ms  copy {copyMs,8:0} ms ({mbps,6:0.0} MB/s)  verify {verifyMs,6:0} ms  after {restMs,6:0} ms  total {total,8:0} ms  {bytes / 1048576.0,9:0.0} MB  {name}");
            }

            var data = Environment.GetEnvironmentVariable("LEVIATHAN_DATA_DIR");
            var folder = Path.Combine(string.IsNullOrEmpty(data) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Leviathan") : data, "logs");
            Directory.CreateDirectory(folder);
            lock (Gate)
            {
                File.AppendAllText(Path.Combine(folder, "copy-timing.log"), line + Environment.NewLine);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Diagnostics only.
        }
    }
}
