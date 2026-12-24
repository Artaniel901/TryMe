using TryMe;

namespace TryMe.Tests;

public class BackupStoreTests
{
    static string TempDir() => Path.Combine(Path.GetTempPath(), "tryme-backups-" + Guid.NewGuid());

    static Backup Make(DateTime at, bool automatic, string pins = "[]") => new()
    {
        Created = at, Automatic = automatic, Reason = "test", TryMe = "{\"Pinned\":" + pins + "}", TaskbarState = 2,
        Windows = { ["theme"] = new() { ["AppsUseLightTheme"] = "dw:1" } },
    };

    [Fact]
    public void Saves_lists_newest_first_and_skips_an_unchanged_automatic_backup()
    {
        string dir = TempDir();
        var store = new BackupStore(dir);
        var t = new DateTime(2026, 11, 23, 10, 0, 0);
        Assert.NotNull(store.Save(Make(t, true)));
        Assert.Null(store.Save(Make(t.AddMinutes(1), true)));            // same content: skipped
        Assert.NotNull(store.Save(Make(t.AddMinutes(2), false)));         // manual: always saved
        Assert.NotNull(store.Save(Make(t.AddMinutes(3), true, "[1]")));   // changed content: saved
        var list = store.List();
        Assert.Equal(3, list.Count);
        Assert.Equal(t.AddMinutes(3), list[0].Backup.Created);
        Assert.Equal("dw:1", list[0].Backup.Windows["theme"]["AppsUseLightTheme"]);
        Directory.Delete(dir, true);
    }

    [Fact]
    public void Keeps_only_the_newest_twenty()
    {
        string dir = TempDir();
        var store = new BackupStore(dir);
        var t = new DateTime(2026, 1, 1);
        for (int i = 0; i < 25; i++) store.Save(Make(t.AddSeconds(i), false, "[" + i + "]"));
        var list = store.List();
        Assert.Equal(BackupStore.Keep, list.Count);
        Assert.Equal(t.AddSeconds(24), list[0].Backup.Created);
        Assert.Equal(t.AddSeconds(5), list[^1].Backup.Created);
        Directory.Delete(dir, true);
    }

    [Fact]
    public void A_damaged_file_is_ignored()
    {
        string dir = TempDir();
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "2026-01-01_00-00-00-000.json"), "{ not json");
        Assert.Empty(new BackupStore(dir).List());
        Directory.Delete(dir, true);
    }
}

public class ChangeJournalForgetTests
{
    sealed class Delegated(string name, Func<Dictionary<string, string?>> read, Action<Dictionary<string, string?>> write) : ISystemSetting
    {
        public string Name => name;
        public Dictionary<string, string?> Read() => read();
        public void Write(Dictionary<string, string?> v) => write(v);
    }

    [Fact]
    public void Forget_drops_the_saved_value_without_writing_it()
    {
        string path = Path.Combine(Path.GetTempPath(), "tryme-journal-" + Guid.NewGuid() + ".json");
        var values = new Dictionary<string, string?> { ["v"] = "user" };
        var setting = new Delegated("wallpaper", () => new(values), v => values = new(v));
        var j = new ChangeJournal(path, new[] { setting });
        j.Change("wallpaper", () => values["v"] = "tryme");
        Assert.Equal("user", j.Original("wallpaper")!["v"]);
        values["v"] = "picked by the user later";
        j.Forget("wallpaper");
        j.RestoreAll();
        Assert.Equal("picked by the user later", values["v"]);
        Assert.Null(j.Original("wallpaper"));
        Assert.False(File.Exists(path));
    }
}
