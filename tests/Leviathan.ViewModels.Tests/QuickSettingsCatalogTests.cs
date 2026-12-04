using Leviathan.ViewModels.Settings;

namespace Leviathan.ViewModels.Tests;

public sealed class QuickSettingsCatalogTests
{
    [Fact]
    public void ANewInstall_HasNothingOnTheTab_AndEverythingToAdd()
    {
        var settings = new AppSettings();

        Assert.Empty(settings.Quick.Ids);
        Assert.Equal(QuickSettingsCatalog.All.Count, QuickSettingsCatalog.Available(settings.Quick.Ids).Count);
    }

    [Fact]
    public void Add_KeepsTheOrder_AndAddsEachOnce()
    {
        var ids = QuickSettingsCatalog.Add(QuickSettingsCatalog.Add([], "verify"), "bandwidth");
        ids = QuickSettingsCatalog.Add(ids, "verify");

        Assert.Equal(["verify", "bandwidth"], ids);
        Assert.DoesNotContain(QuickSettingsCatalog.Available(ids), s => s.Id is "verify" or "bandwidth");
    }

    [Fact]
    public void Add_IgnoresAnIdThisBuildDoesNotKnow()
    {
        Assert.Empty(QuickSettingsCatalog.Add([], "from-a-newer-version"));
    }

    [Fact]
    public void Remove_PutsTheSettingBackInTheList()
    {
        var ids = QuickSettingsCatalog.Remove(["verify", "running"], "verify");

        Assert.Equal(["running"], ids);
        Assert.Contains(QuickSettingsCatalog.Available(ids), s => s.Id == "verify");
    }

    [Fact]
    public void Known_DropsUnknownAndRepeatedIds()
    {
        Assert.Equal(["running"], QuickSettingsCatalog.Known(["running", "nope", "running"]));
    }

    [Fact]
    public void TheChoice_SurvivesTheSettingsFile()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new AppSettings { Quick = new QuickSettingsChoice { Ids = ["verify"] } });
        var back = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json)!;

        Assert.Equal(["verify"], back.Quick.Ids);
    }
}
