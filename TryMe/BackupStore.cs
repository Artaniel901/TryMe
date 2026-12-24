using System.Text.Json;

namespace TryMe;

/// <summary>
/// One saved copy of everything TryMe can change: its own preferences (Dock apps included) and
/// the user's own Windows values for the taskbar, theme, desktop picture and pointers.
/// </summary>
public sealed class Backup
{
    public DateTime Created { get; set; }
    public string Reason { get; set; } = "";
    public bool Automatic { get; set; }
    /// <summary>TryMe's settings.json content.</summary>
    public string TryMe { get; set; } = "";
    /// <summary>Windows values by setting name, as ISystemSetting.Read returns them.</summary>
    public Dictionary<string, Dictionary<string, string?>> Windows { get; set; } = new();
    public int? TaskbarState { get; set; }

    /// <summary>The same content ignoring when and why it was saved.</summary>
    public bool SameContent(Backup other) =>
        TryMe == other.TryMe && TaskbarState == other.TaskbarState
        && JsonSerializer.Serialize(Windows) == JsonSerializer.Serialize(other.Windows);
}

/// <summary>Backups as files in a folder, newest first, at most <see cref="Keep"/> of them.</summary>
public sealed class BackupStore
{
    public const int Keep = 20;
    public readonly string Folder;
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public BackupStore(string folder) => Folder = folder;

    /// <summary>Save a backup. An automatic one equal to the newest backup is skipped (returns null).</summary>
    public string? Save(Backup backup)
    {
        if (backup.Automatic && List() is [var newest, ..] && newest.Backup.SameContent(backup)) return null;
        Directory.CreateDirectory(Folder);
        string name = backup.Created.ToString("yyyy-MM-dd_HH-mm-ss-fff") + ".json";
        string path = Path.Combine(Folder, name);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(backup, Json));
        File.Move(tmp, path, true);
        Prune();
        return path;
    }

    public List<(string Path, Backup Backup)> List()
    {
        var result = new List<(string, Backup)>();
        if (!Directory.Exists(Folder)) return result;
        foreach (string file in Directory.GetFiles(Folder, "*.json").OrderByDescending(Path.GetFileName, StringComparer.Ordinal))
        {
            Backup? b = Load(file);
            if (b is not null) result.Add((file, b));
        }
        return result;
    }

    public static Backup? Load(string path)
    {
        try { return JsonSerializer.Deserialize<Backup>(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Only TryMe's own backup files in its own folder are removed, oldest first.</summary>
    void Prune()
    {
        var files = Directory.GetFiles(Folder, "*.json").OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToList();
        foreach (string old in files.Skip(Keep))
        {
            try { File.Delete(old); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
