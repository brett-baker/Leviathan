using System.IO.Abstractions.TestingHelpers;
using Leviathan.Testing;
using Leviathan.ViewModels.Settings;

namespace Leviathan.ViewModels.Tests;

public sealed class SettingsStoreTests
{
    private const string Path = @"C:\data\settings.json";

    private static (SettingsStore Store, MockFileSystem Fs, ManualTimeProvider Time) Make(string? existing = null)
    {
        var fs = new MockFileSystem();
        if (existing is not null)
        {
            fs.AddFile(Path, new MockFileData(existing));
        }

        var time = new ManualTimeProvider(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));
        return (new SettingsStore(fs, Path, time), fs, time);
    }

    [Fact]
    public async Task LoadAsync_MissingFile_GivesDefaults()
    {
        var (store, _, _) = Make();

        var settings = await store.LoadAsync(CancellationToken.None);

        Assert.Equal(StartupMode.LastSession, settings.General.Startup);
        Assert.True(settings.Files.ShowExtensions);
        Assert.False(store.RecoveredFromCorruption);
    }

    [Fact]
    public async Task UpdateAsync_WritesFile_RoundTripsAndRaisesChanged()
    {
        var (store, fs, _) = Make();
        AppSettings? seen = null;
        store.Changed += (_, s) => seen = s;

        await store.UpdateAsync(s => s with { Appearance = s.Appearance with { Theme = ThemeMode.Dark, Density = Density.Compact } }, CancellationToken.None);

        Assert.Equal(ThemeMode.Dark, seen?.Appearance.Theme);
        Assert.Contains("\"Dark\"", fs.File.ReadAllText(Path));
        var reloaded = new SettingsStore(fs, Path);
        var settings = await reloaded.LoadAsync(CancellationToken.None);
        Assert.Equal(ThemeMode.Dark, settings.Appearance.Theme);
        Assert.Equal(Density.Compact, settings.Appearance.Density);
    }

    [Fact]
    public async Task Updates_AreOnByDefault_AndTheChannelChoiceSurvivesAReload()
    {
        var (store, fs, _) = Make();
        var defaults = (await store.LoadAsync(CancellationToken.None)).Updates;
        Assert.True(defaults.CheckForUpdates);
        Assert.Equal(UpdateChannelChoice.FollowBuild, defaults.Channel);

        await store.UpdateAsync(s => s with { Updates = new UpdateSettings { CheckForUpdates = false, Channel = UpdateChannelChoice.Beta } }, CancellationToken.None);

        var reloaded = (await new SettingsStore(fs, Path).LoadAsync(CancellationToken.None)).Updates;
        Assert.False(reloaded.CheckForUpdates);
        Assert.Equal(UpdateChannelChoice.Beta, reloaded.Channel);
        Assert.Contains("\"Beta\"", fs.File.ReadAllText(Path));
    }

    [Fact]
    public async Task KeepOwnTrashOnShares_IsOnByDefault_AndTurningItOffSurvivesAReload()
    {
        var (store, fs, _) = Make();
        Assert.True((await store.LoadAsync(CancellationToken.None)).Files.KeepOwnTrashOnShares);

        await store.UpdateAsync(s => s with { Files = s.Files with { KeepOwnTrashOnShares = false } }, CancellationToken.None);

        var reloaded = await new SettingsStore(fs, Path).LoadAsync(CancellationToken.None);
        Assert.False(reloaded.Files.KeepOwnTrashOnShares);
    }

    [Fact]
    public void BinPolicy_DefaultsToThirtyDaysAnd100GiB_ZeroIsOff_AndNonsenseIsClamped()
    {
        var defaults = new FilesSettings().BinPolicy();
        Assert.Equal(30, defaults.MaxAgeDays);
        Assert.Equal(100L * 1024 * 1024 * 1024, defaults.MaxBytes);

        var off = new FilesSettings { BinKeepDays = 0, BinMaxGiB = 0 }.BinPolicy();
        Assert.Equal(new Leviathan.Contracts.PurgePolicy(0, 0), off);

        var silly = new FilesSettings { BinKeepDays = -5, BinMaxGiB = int.MaxValue }.BinPolicy();
        Assert.Equal(0, silly.MaxAgeDays);
        Assert.Equal(100_000L * 1024 * 1024 * 1024, silly.MaxBytes);
    }

    [Fact]
    public async Task UpdateAsync_LeavesNoTempFileBehind()
    {
        var (store, fs, _) = Make();

        await store.UpdateAsync(s => s with { Files = s.Files with { ShowHidden = true } }, CancellationToken.None);

        Assert.False(fs.File.Exists(Path + ".tmp"));
        Assert.True(fs.File.Exists(Path));
    }

    [Fact]
    public async Task LoadAsync_CorruptFile_IsSetAsideAndDefaultsUsed()
    {
        var (store, fs, _) = Make("{ this is not json");

        var settings = await store.LoadAsync(CancellationToken.None);

        Assert.True(store.RecoveredFromCorruption);
        Assert.Equal(new AppSettings().General, settings.General);
        Assert.False(fs.File.Exists(Path));
        Assert.Equal("{ this is not json", fs.File.ReadAllText(Path + ".corrupt"));
    }

    [Fact]
    public async Task LoadAsync_CommentsTrailingCommasUnknownPropertiesAndNullSections_AreTolerated()
    {
        var (store, _, _) = Make("""
            {
              // hand edited
              "futureSetting": 42,
              "general": null,
              "appearance": { "theme": "light", },
            }
            """);

        var settings = await store.LoadAsync(CancellationToken.None);

        Assert.Equal(ThemeMode.Light, settings.Appearance.Theme);
        Assert.NotNull(settings.General);
        Assert.False(store.RecoveredFromCorruption);
    }

    [Fact]
    public async Task UpdateAsync_BacksUpOncePerDay()
    {
        var (store, fs, time) = Make();
        await store.UpdateAsync(s => s, CancellationToken.None);
        await store.UpdateAsync(s => s with { Files = s.Files with { ShowHidden = true } }, CancellationToken.None);
        await store.UpdateAsync(s => s with { Files = s.Files with { ShowSystem = true } }, CancellationToken.None);

        Assert.Single(fs.Directory.GetFiles(@"C:\data", "settings.json.bak-*"));

        time.Advance(TimeSpan.FromDays(1));
        await store.UpdateAsync(s => s with { Tabs = s.Tabs with { CtrlTabUsesMruOrder = true } }, CancellationToken.None);

        Assert.Equal(2, fs.Directory.GetFiles(@"C:\data", "settings.json.bak-*").Length);
    }

    [Fact]
    public async Task UpdateAsync_KeepsOnlyTheNewestBackups()
    {
        var (store, fs, time) = Make();
        await store.UpdateAsync(s => s, CancellationToken.None);
        for (var day = 0; day < SettingsStore.BackupsKept + 3; day++)
        {
            time.Advance(TimeSpan.FromDays(1));
            await store.UpdateAsync(s => s with { General = s.General with { NewTabLocation = "C:\\" + day } }, CancellationToken.None);
        }

        var backups = fs.Directory.GetFiles(@"C:\data", "settings.json.bak-*");
        Assert.Equal(SettingsStore.BackupsKept, backups.Length);
    }

    [Fact]
    public async Task UpdateAsync_Cancelled_DoesNotChangeCurrent()
    {
        var (store, _, _) = Make();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.UpdateAsync(s => s with { Files = s.Files with { ShowHidden = true } }, cts.Token));

        Assert.False(store.Current.Files.ShowHidden);
    }

    [Fact]
    public async Task UpdateAsync_ConcurrentUpdates_AreSerializedAndNoneIsLost()
    {
        var (store, _, _) = Make();

        var tasks = Enumerable.Range(0, 20).Select(i =>
            store.UpdateAsync(s => { s.KeyBindings["cmd" + i] = "Ctrl+" + (char)('A' + (i % 26)); return s; }, CancellationToken.None));
        await Task.WhenAll(tasks);

        Assert.Equal(20, store.Current.KeyBindings.Count);
    }

    [Fact]
    public async Task UpdateAsync_KeepsASectionThisBuildDoesNotKnow_SoAnOlderCopyDoesNotEraseIt()
    {
        var (store, fs, _) = Make();
        fs.Directory.CreateDirectory(fs.Path.GetDirectoryName(Path)!);
        fs.File.WriteAllText(Path, "{ \"Appearance\": { \"Theme\": \"Dark\" }, \"FutureThing\": { \"Enabled\": true, \"Items\": [1, 2, 3] } }");
        await store.LoadAsync(CancellationToken.None);

        await store.UpdateAsync(s => s with { Appearance = s.Appearance with { Density = Density.Compact } }, CancellationToken.None);

        var text = fs.File.ReadAllText(Path);
        Assert.Contains("FutureThing", text);
        Assert.Contains("\"Items\"", text);
        Assert.Contains("Compact", text);
    }
}

