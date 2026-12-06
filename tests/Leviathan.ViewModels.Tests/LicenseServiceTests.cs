using Leviathan.Testing;
using Leviathan.ViewModels.Licensing;

namespace Leviathan.ViewModels.Tests;

public sealed class LicenseServiceTests
{
    private sealed class FakeSource(bool packaged, LicenseSnapshot? snapshot = null, Exception? fail = null) : ILicenseSource
    {
        public bool IsPackaged => packaged;

        public int Calls { get; private set; }

        public Task<LicenseSnapshot> GetAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return fail is null ? Task.FromResult(snapshot!) : Task.FromException<LicenseSnapshot>(fail);
        }
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ACopyNotFromTheStore_IsNeverChecked()
    {
        var source = new FakeSource(packaged: false);

        var state = await new LicenseService(source, new ManualTimeProvider(Now)).CheckAsync(CancellationToken.None);

        Assert.Equal(LicenseKind.NotApplicable, state.Kind);
        Assert.False(state.RequiresPurchase);
        Assert.Equal(0, source.Calls);
    }

    [Fact]
    public void ABoughtApp_IsFull()
    {
        var state = LicenseService.Evaluate(new LicenseSnapshot(true, false, null), Now);

        Assert.Equal(LicenseKind.Full, state.Kind);
        Assert.False(state.RequiresPurchase);
    }

    [Theory]
    [InlineData(30, 30)]
    [InlineData(1, 1)]
    public void ATrial_CountsDownTheDays(int daysAway, int expected)
    {
        var state = LicenseService.Evaluate(new LicenseSnapshot(true, true, Now.AddDays(daysAway)), Now);

        Assert.True(state.IsTrial);
        Assert.Equal(expected, state.DaysLeft);
    }

    [Fact]
    public void TheLastPartOfADay_CountsAsOneDayLeft()
    {
        var state = LicenseService.Evaluate(new LicenseSnapshot(true, true, Now.AddHours(3)), Now);

        Assert.Equal(1, state.DaysLeft);
        Assert.False(state.RequiresPurchase);
    }

    [Fact]
    public void ATrialThatHasEnded_RequiresPurchase()
    {
        Assert.True(LicenseService.Evaluate(new LicenseSnapshot(true, true, Now), Now).RequiresPurchase);
        Assert.True(LicenseService.Evaluate(new LicenseSnapshot(false, true, Now.AddDays(-3)), Now).RequiresPurchase);
        Assert.True(LicenseService.Evaluate(new LicenseSnapshot(false, false, null), Now).RequiresPurchase);
    }

    [Fact]
    public void ATrialWithoutAnEndDate_NeverLocksTheUserOut()
    {
        var state = LicenseService.Evaluate(new LicenseSnapshot(true, true, null), Now);

        Assert.Equal(LicenseKind.Unknown, state.Kind);
        Assert.False(state.RequiresPurchase);
    }

    [Fact]
    public async Task WhenTheStoreCannotBeAsked_TheStateIsUnknown_NotExpired()
    {
        var source = new FakeSource(packaged: true, fail: new IOException("offline"));

        var state = await new LicenseService(source, new ManualTimeProvider(Now)).CheckAsync(CancellationToken.None);

        Assert.Equal(LicenseKind.Unknown, state.Kind);
        Assert.False(state.RequiresPurchase);
    }

    [Fact]
    public async Task ACancelledCheck_IsNotTurnedIntoAnAnswer()
    {
        var source = new FakeSource(packaged: true, fail: new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(() => new LicenseService(source, new ManualTimeProvider(Now)).CheckAsync(CancellationToken.None));
    }
}
