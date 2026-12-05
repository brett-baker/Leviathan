using Leviathan.Diagnostics;
using Leviathan.ViewModels.Activity;

namespace Leviathan.ViewModels.Tests;

public sealed class ActivityLogNavigationTests
{
    private static UserAction Action(string command, string? target = null, string? where = null, string? detail = null) =>
        new(new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero), command, target, where, detail);

    [Fact]
    public void TabsViewsAndSettings_AreNotLogged()
    {
        var log = new ActivityLog();

        log.Add(Action("tab.new"));
        log.Add(Action("view.details"));
        log.Add(Action("favorite.add", @"C:\media"));

        Assert.Empty(log.Find());
    }

    [Fact]
    public void Navigation_SaysWhichTabAndPane()
    {
        var log = new ActivityLog();

        log.Add(Action("nav.go", @"C:\media", where: "Tab 2, right pane"));

        Assert.Equal("Went to media · Tab 2, right pane", Assert.Single(log.Find()).Summary);
    }

    [Fact]
    public void OpeningAFolder_IsNavigation_NotAFileAction()
    {
        var log = new ActivityLog();

        log.Add(Action("nav.open", @"C:\media"));

        Assert.Equal(ActivityKind.Navigation, Assert.Single(log.Find()).Kind);
    }

    [Fact]
    public void ADrop_NamesWhereTheItemsCameFromAndWhereTheyWent()
    {
        var log = new ActivityLog();

        log.Add(Action("item.drop", @"D:\backup", detail: @"3 items from C:\media"));

        Assert.Equal(@"Dropped 3 items from C:\media onto backup", Assert.Single(log.Find()).Summary);
    }

    [Fact]
    public void Debug_CanBeHiddenFromTheList()
    {
        var log = new ActivityLog();
        log.Note("Copied 3 files");
        log.Add(Action("nav.go", @"C:\media"));

        Assert.Equal(2, log.Find(new ActivityQuery()).Count);
        Assert.Single(log.Find(new ActivityQuery(IncludeDebug: false)));
    }

    [Fact]
    public void AnExportedLog_CanBeLoadedBack_AsEarlierEntries()
    {
        var source = new ActivityLog();
        source.Add(Action("nav.go", @"C:\media"));
        source.Note("Copy failed", isError: true);
        var json = ActivityLog.ExportJson(source.Find());

        var log = new ActivityLog();
        Assert.Equal(2, log.ImportJson(json));
        Assert.Equal(2, log.Find(new ActivityQuery(IncludeEarlier: true)).Count);
        Assert.Empty(log.Find());
        Assert.Equal(0, log.ImportJson("not json"));
    }
}
