using Leviathan.Core.Model;
using Leviathan.Core.Paths;
using Leviathan.Testing;
using Leviathan.ViewModels.Commands;
using Leviathan.ViewModels.Triage;

namespace Leviathan.ViewModels.Tests;

/// <summary>The keys 1 to 9 and 0 (the tenth) discard with the reject reason in that position of the user's list; an empty position does nothing.</summary>
public sealed class TriageReasonKeysTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private sealed class Actions : ITriageActions
    {
        public Task<TriageActionResult> KeepAsync(FileEntry file, CancellationToken cancellationToken) => Task.FromResult(new TriageActionResult(() => Task.CompletedTask));

        public Task<TriageActionResult> DiscardAsync(FileEntry file, CancellationToken cancellationToken) => Task.FromResult(new TriageActionResult(() => Task.CompletedTask));

        public Task<bool> ToggleTagAsync(FileEntry file, int tagNumber, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task ClearTagsAsync(FileEntry file, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private static FileEntry Video(string path)
    {
        var location = LocationPath.Parse(path);
        return new FileEntry(location.Name, location, FileEntryKind.File, 5000, T0, T0, FileAttributes.Normal);
    }

    private static async Task<(TriageSession Session, TriageDispatcher Dispatcher)> StartAsync(Func<int, string?> reasonAt)
    {
        var session = new TriageSession([Video(@"Z:\a.mp4"), Video(@"Z:\b.mp4")], new FakeVideoEngine(), new Actions(), new TriageOptions { StartOffset = 0 });
        await session.StartAsync();
        return (session, new TriageDispatcher(session, TriageCommands.DefaultKeyMap(), reasonAt));
    }

    private static string? Reasons(int n) => n switch { 1 => "short", 2 => "seen", 10 => "tenth", _ => null };

    [Theory]
    [InlineData("1", "short")]
    [InlineData("2", "seen")]
    [InlineData("0", "tenth")]
    public async Task Digit_DiscardsWithThatReason(string gesture, string reason)
    {
        var (session, dispatcher) = await StartAsync(Reasons);

        var handled = await dispatcher.HandleAsync(KeyGesture.Parse(gesture));

        Assert.True(handled);
        Assert.Equal(TriageDecision.Discarded, session.Items[0].Decision);
        Assert.Equal(reason, session.Items[0].RejectReasonId);
    }

    [Fact]
    public async Task Digit_WithNoReasonThere_DiscardsNothing()
    {
        var (session, dispatcher) = await StartAsync(Reasons);

        await dispatcher.HandleAsync(KeyGesture.Parse("5"));

        Assert.Equal(TriageDecision.None, session.Items[0].Decision);
    }

    [Fact]
    public async Task Digit_WithNoReasonListAtAll_DiscardsNothing()
    {
        var (session, dispatcher) = await StartAsync(_ => null);

        await dispatcher.HandleAsync(KeyGesture.Parse("1"));

        Assert.Equal(TriageDecision.None, session.Items[0].Decision);
        Assert.Empty(session.Items[0].Tags);
    }

    [Fact]
    public async Task ShiftDigits_ToggleTags_AndPlainDiscardHasNoReason()
    {
        var (session, dispatcher) = await StartAsync(Reasons);

        await dispatcher.HandleAsync(KeyGesture.Parse("Shift+1"));
        Assert.Contains(1, session.Items[0].Tags);
        Assert.Equal(TriageDecision.None, session.Items[0].Decision);

        await dispatcher.HandleAsync(KeyGesture.Parse("X"));
        Assert.Equal(TriageDecision.Discarded, session.Items[0].Decision);
        Assert.Null(session.Items[0].RejectReasonId);
    }

    [Fact]
    public void TheTenReasonCommands_AreListedWithTheirKeys()
    {
        var rows = TriageCommands.Rows(TriageCommands.DefaultKeyMap()).Where(r => r.Command.Value.StartsWith("triageMode.discardReason", StringComparison.Ordinal)).ToList();

        Assert.Equal(10, rows.Count);
        Assert.Equal("1", rows[0].Keys);
        Assert.Equal("9", rows[8].Keys);
        Assert.Equal("0", rows[9].Keys);
    }
}
