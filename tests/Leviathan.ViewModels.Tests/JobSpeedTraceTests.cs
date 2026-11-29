using Leviathan.Contracts;
using Leviathan.Testing;
using Leviathan.ViewModels.Hub;

namespace Leviathan.ViewModels.Tests;

/// <summary>The speed of a job along the whole bar, kept for the expanded activity strip (spec §12.6).</summary>
public sealed class JobSpeedTraceTests
{
    [Fact]
    public void Record_KeepsAboutOneSampleASecond_AtTheBarsPosition()
    {
        var clock = new ManualTimeProvider();
        var trace = new JobSpeedTrace(clock);
        var job = Guid.NewGuid();

        trace.Record(job, 0.1, 100);
        trace.Record(job, 0.12, 999); // the same second: ignored
        clock.Advance(TimeSpan.FromSeconds(1));
        trace.Record(job, 0.2, 200);

        Assert.Equal([(0.1, 100.0), (0.2, 200.0)], trace.Points(job));
    }

    [Fact]
    public void Record_TheBarNeverGoesBack()
    {
        var clock = new ManualTimeProvider();
        var trace = new JobSpeedTrace(clock);
        var job = Guid.NewGuid();
        trace.Record(job, 0.5, 1);
        clock.Advance(TimeSpan.FromSeconds(1));

        trace.Record(job, 0.4, 1);

        Assert.Equal(0.5, trace.Points(job)[1].X);
    }

    [Fact]
    public void Record_ALongJob_IsThinnedToTheLimit_KeepingTheFirstAndTheLast()
    {
        var clock = new ManualTimeProvider();
        var trace = new JobSpeedTrace(clock);
        var job = Guid.NewGuid();
        var count = JobSpeedTrace.MaxSamples + 50;
        for (var i = 0; i < count; i++)
        {
            trace.Record(job, (double)i / count, i);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        var points = trace.Points(job);

        Assert.True(points.Count <= JobSpeedTrace.MaxSamples);
        Assert.Equal(0, points[0].Speed);
        Assert.Equal(count - 1, points[^1].Speed);
        Assert.True(points.Zip(points.Skip(1)).All(pair => pair.First.X <= pair.Second.X));
    }

    [Fact]
    public void Keep_ForgetsFinishedJobs()
    {
        var trace = new JobSpeedTrace(new ManualTimeProvider());
        var running = Guid.NewGuid();
        var done = Guid.NewGuid();
        trace.Record(running, 0.1, 1);
        trace.Record(done, 0.9, 1);

        trace.Keep([running]);

        Assert.Single(trace.Points(running));
        Assert.Empty(trace.Points(done));
    }

    [Fact]
    public void Cards_ShowTheWordsAndTheTrace_OfARunningJob()
    {
        var clock = new ManualTimeProvider();
        var operations = new OperationsModel();
        var id = Guid.NewGuid();
        operations.Apply(new JobSnapshot
        {
            Id = id, Kind = JobKind.Copy, Lane = JobLane.Operations, Title = "Copy 3 items", State = JobState.Running, Priority = JobPriority.Normal,
            BytesDone = 25, BytesTotal = 100, BytesPerSecond = 50 * 1024 * 1024, SpeedHistory = [50.0 * 1024 * 1024], Remaining = TimeSpan.FromMinutes(3),
            ItemsTotal = 12, ItemsDone = 3, CurrentItem = @"\\nas\media\clip one.mp4",
        });
        var strip = new ActivityStripModel(operations, clock);

        strip.Sample();
        var (cards, more) = strip.Cards();

        var card = Assert.Single(cards);
        Assert.Equal(0, more);
        Assert.Equal("Copy 3 items", card.Title);
        Assert.Equal("clip one.mp4", card.Current);
        Assert.Equal("9 items left  \u00B7  25%  \u00B7  3 min left", card.Stats);
        Assert.Equal("50 MB/s", card.Speed);
        Assert.True(card.CanCancel);
        Assert.Equal(0.25, Assert.Single(card.Trace).X);
        Assert.Equal(50.0 * 1024 * 1024 * 1.1, card.Ceiling, 0);
    }

    [Fact]
    public void Cards_ShowTwoJobs_AndCountTheRest()
    {
        var operations = new OperationsModel();
        for (var i = 0; i < 4; i++)
        {
            operations.Apply(new JobSnapshot { Id = Guid.NewGuid(), Kind = JobKind.Copy, Lane = JobLane.Operations, Title = $"Job {i}", State = JobState.Running, Priority = JobPriority.Normal });
        }

        var (cards, more) = new ActivityStripModel(operations).Cards();

        Assert.Equal(ActivityStripModel.MaxCards, cards.Count);
        Assert.Equal(2, more);
    }

    [Fact]
    public void Ceiling_FollowsTheRecentSpeed_SoASlowStretchStaysReadable()
    {
        (double X, double Speed)[] earlyBurst = [.. Enumerable.Range(0, 20).Select(i => (i / 100.0, 500.0)), .. Enumerable.Range(20, 100).Select(i => (i / 100.0, 20.0))];

        var ceiling = ActivityStripModel.CeilingOf(earlyBurst, 20);

        Assert.Equal(500 * 0.25 * 1.1, ceiling, 3); // not 550: the burst is long past, but a stall never blows the line up to the top
    }

    [Fact]
    public void Ceiling_RisesAtOnce_WhenTheJobSpeedsUp()
    {
        (double X, double Speed)[] slow = [(0.1, 10), (0.2, 10)];

        Assert.Equal(1000 * 1.1, ActivityStripModel.CeilingOf(slow, 1000), 3);
    }

    [Fact]
    public void Report_TheSpeedIsTheAverageOverTheWindow_NotTheLatestBurst()
    {
        var clock = new ManualTimeProvider();
        var trace = new JobSpeedTrace(clock);
        var job = Guid.NewGuid();

        // 100 bytes a second for three seconds, then a burst of 400 in the last 250 ms.
        long bytes = 0;
        trace.Report(job, 0, 0, 10_000);
        for (var i = 0; i < 3; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            bytes += 100;
            trace.Report(job, bytes / 10_000.0, bytes, 10_000);
        }

        clock.Advance(TimeSpan.FromMilliseconds(250));
        bytes += 400;
        trace.Report(job, bytes / 10_000.0, bytes, 10_000);

        var speed = trace.CurrentSpeed(job)!.Value;
        Assert.InRange(speed, 200, 250); // 700 bytes over 3.25 s: far from the 1,600 a second the last burst alone would give
    }

    [Fact]
    public void Predicted_MovesOnBetweenReports_StopsAfterTheLead_AndNeverGoesBack()
    {
        var clock = new ManualTimeProvider();
        var trace = new JobSpeedTrace(clock);
        var job = Guid.NewGuid();
        trace.Report(job, 0, 0, 1000);
        clock.Advance(TimeSpan.FromSeconds(1));
        trace.Report(job, 0.1, 100, 1000); // 100 bytes a second

        clock.Advance(TimeSpan.FromMilliseconds(500));
        var half = trace.Predicted(job, 0.1);
        clock.Advance(TimeSpan.FromSeconds(10));
        var stalled = trace.Predicted(job, 0.1);

        Assert.Equal(0.15, half, 3);
        Assert.Equal(0.25, stalled, 3); // 1.5 s of lead at most: a stalled copy does not keep climbing
        clock.Advance(TimeSpan.FromSeconds(1));
        trace.Report(job, 0.12, 120, 1000); // the truth is behind what was shown
        Assert.Equal(0.25, trace.Predicted(job, 0.12), 3);
    }

    [Fact]
    public void Predicted_NeverReachesDone_BeforeTheJobIsReportedDone()
    {
        var clock = new ManualTimeProvider();
        var trace = new JobSpeedTrace(clock);
        var job = Guid.NewGuid();
        trace.Report(job, 0.95, 950, 1000);
        clock.Advance(TimeSpan.FromSeconds(1));
        trace.Report(job, 0.99, 990, 1000);

        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.True(trace.Predicted(job, 0.99) <= 0.999);
        Assert.Equal(1.0, trace.Predicted(job, 1.0));
    }
}

