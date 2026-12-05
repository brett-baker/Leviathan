using Leviathan.ViewModels.Settings;

namespace Leviathan.ViewModels.Tests;

public sealed class QuickSettingsCatalogTests
{
    private static QuickSettingsChoice Choice(int max, params string[] ids) => new() { Ids = ids, Max = max };

    [Fact]
    public void ANewInstall_HasNothingPinned_AndRoomForTen()
    {
        var settings = new AppSettings();

        Assert.Empty(settings.Quick.Ids);
        Assert.Equal(10, QuickSettingsCatalog.Limit(settings.Quick));
        Assert.True(QuickSettingsCatalog.HasRoom(settings.Quick));
    }

    [Fact]
    public void Add_KeepsTheOrder_AndAddsEachOnce()
    {
        var ids = QuickSettingsCatalog.Add(Choice(10), "A/one");
        ids = QuickSettingsCatalog.Add(Choice(10, [.. ids]), "B/two");
        ids = QuickSettingsCatalog.Add(Choice(10, [.. ids]), "A/one");

        Assert.Equal(["A/one", "B/two"], ids);
    }

    [Fact]
    public void Add_StopsAtTheLimit()
    {
        var choice = Choice(2, "A/one", "B/two");

        Assert.False(QuickSettingsCatalog.HasRoom(choice));
        Assert.Equal(["A/one", "B/two"], QuickSettingsCatalog.Add(choice, "C/three"));
    }

    [Fact]
    public void ALoweredLimit_KeepsWhatWasPinned_ButAllowsNoMore()
    {
        var choice = Choice(1, "A/one", "B/two", "C/three");

        Assert.Equal(3, QuickSettingsCatalog.Known(choice.Ids).Count);
        Assert.False(QuickSettingsCatalog.HasRoom(choice));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(10, 10)]
    [InlineData(99, QuickSettingsChoice.HighestMax)]
    public void TheLimit_IsKeptBetweenOneAndTheHighest(int set, int expected) =>
        Assert.Equal(expected, QuickSettingsCatalog.Limit(Choice(set)));

    [Fact]
    public void Remove_LeavesTheOthersInOrder()
    {
        Assert.Equal(["A/one", "C/three"], QuickSettingsCatalog.Remove(["A/one", "B/two", "C/three"], "B/two"));
    }

    [Fact]
    public void IdsFromEarlierBuilds_AreMappedToTheNewOnes()
    {
        Assert.Equal(["OperationsPage/Speed limit"], QuickSettingsCatalog.Known(["bandwidth", "OperationsPage/Speed limit", " "]));
        Assert.Empty(QuickSettingsCatalog.Remove(["bandwidth"], "OperationsPage/Speed limit"));
    }

    [Fact]
    public void TheChoice_SurvivesTheSettingsFile()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new AppSettings { Quick = Choice(4, "A/one") });
        var back = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json)!;

        Assert.Equal(["A/one"], back.Quick.Ids);
        Assert.Equal(4, back.Quick.Max);
    }
}
