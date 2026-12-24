using System.Text.Json;

namespace TryMe;

/// <summary>
/// One Windows setting TryMe may change on the user's request (theme, wallpaper, cursors).
/// Read() returns the current values; Write() puts values back exactly.
/// </summary>
public interface ISystemSetting
{
    string Name { get; }
    Dictionary<string, string?> Read();
    void Write(Dictionary<string, string?> values);
}

/// <summary>
/// Keeps the user's own value of every Windows setting TryMe changed, on disk, written before
/// the change is made. Restore puts them back when the option is turned off, when TryMe
/// closes, and on the next start or "TryMe.exe --quit" after a crash. The first saved value of
/// a setting is never overwritten, so changing twice still restores the user's original.
/// </summary>
public sealed class ChangeJournal
{
    readonly string _path;
    readonly Dictionary<string, ISystemSetting> _settings;
    Dictionary<string, Dictionary<string, string?>> _saved;

    public ChangeJournal(string path, IEnumerable<ISystemSetting> settings)
    {
        _path = path;
        _settings = settings.ToDictionary(s => s.Name);
        _saved = Load(path);
    }

    /// <summary>Settings currently changed by TryMe.</summary>
    public IReadOnlyCollection<string> Held => _saved.Keys;

    public bool Holds(string name) => _saved.ContainsKey(name);

    /// <summary>Remember the user's value (first time only), then make the change.</summary>
    public void Change(string name, Action apply)
    {
        if (!_saved.ContainsKey(name))
        {
            _saved[name] = _settings[name].Read();
            Save();
        }
        apply();
    }

    /// <summary>Put one setting back and forget it.</summary>
    public void Restore(string name)
    {
        if (!_saved.Remove(name, out var values)) return;
        if (_settings.TryGetValue(name, out var setting)) setting.Write(values);
        Save();
    }

    /// <summary>The user's own values of a setting TryMe holds, or null when TryMe changed nothing.</summary>
    public Dictionary<string, string?>? Original(string name) => _saved.TryGetValue(name, out var v) ? new(v) : null;

    /// <summary>
    /// Drop a saved value without writing it: the user has since chosen something else in Windows
    /// themselves, and putting the old value back would undo their choice.
    /// </summary>
    public void Forget(string name)
    {
        if (_saved.Remove(name)) Save();
    }

    public void RestoreAll()
    {
        foreach (string name in _saved.Keys.ToList()) Restore(name);
    }

    static Dictionary<string, Dictionary<string, string?>> Load(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string?>>>(File.ReadAllText(path)) ?? new()
                : new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            if (_saved.Count == 0) { File.Delete(_path); return; }
            string tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_saved, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
