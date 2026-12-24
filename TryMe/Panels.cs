namespace TryMe;

internal enum PanelKind { None, Controls, Today, Music, Volume, Themes, Downloads }

/// <summary>Opens the glass panels, one at a time, for the Menu Bar, the Dock and the volume keys.</summary>
internal sealed class Panels : IDisposable
{
    readonly Settings _settings;
    readonly WindowTracker _tracker;
    readonly KeepAwake _awake = new();
    GlassPanel? _open;

    public AudioWatcher Audio { get; } = new();
    public NowPlaying Music { get; } = new();
    public DownloadsFolder Downloads { get; } = new();

    /// <summary>What is open now.</summary>
    public PanelKind Shown { get; private set; }
    public event Action? Changed;

    public Panels(Settings settings, WindowTracker tracker) => (_settings, _tracker) = (settings, tracker);

    /// <summary>Open this panel, or close it when it is open already.</summary>
    /// <param name="at">Where on the screen it belongs to, for the panels that follow their button.</param>
    public void Toggle(PanelKind kind, double at = 0)
    {
        if (kind == Shown)
        {
            Close(true);
            return;
        }
        if (_open is ControlPanel both && kind is (PanelKind.Controls or PanelKind.Today))
        {
            both.Switch(kind == PanelKind.Today);
            return;
        }
        if (kind == PanelKind.Music && !Music.Any) return;
        if (kind == PanelKind.Downloads)
        {
            _ = ShowDownloads(at);
            return;
        }
        Open(kind, kind switch
        {
            PanelKind.Controls or PanelKind.Today => Controls(kind == PanelKind.Today),
            PanelKind.Music => new MusicPanel(Music, at),
            PanelKind.Volume => new VolumePanel(Audio, brief: false),
            PanelKind.Themes => new ThemesPanel(_settings, video =>
            {
                _settings.LiveVideo = video;
                _settings.Commit();
            }),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        });
    }

    /// <summary>The folder is read first: with nothing in it, File Explorer shows it.</summary>
    async Task ShowDownloads(double middle)
    {
        List<DownloadEntry> all = await Task.Run(Downloads.Read);
        if (TryMe.Downloads.Newest(all, 1).Count == 0)
        {
            Ui.Open(Downloads.Path);
            return;
        }
        _settings.DownloadsSeen = DateTime.UtcNow;
        _settings.Commit(); // the badge goes
        Open(PanelKind.Downloads, new DownloadsPanel(Downloads, all, middle));
    }

    ControlPanel Controls(bool today)
    {
        var panel = new ControlPanel(_settings, Audio, Music, _awake, _tracker, today, () => Toggle(PanelKind.Themes));
        panel.TabChanged += () =>
        {
            Shown = panel.ShowsToday ? PanelKind.Today : PanelKind.Controls;
            Changed?.Invoke();
        };
        return panel;
    }

    void Open(PanelKind kind, GlassPanel panel)
    {
        panel.Leaving += () =>
        {
            if (_open != panel) return;
            (_open, Shown) = (null, PanelKind.None);
            Changed?.Invoke();
        };
        panel.Present(); // closes the one before it
        (_open, Shown) = (panel, kind);
        Changed?.Invoke();
    }

    /// <summary>One step louder or softer, and show it for a moment.</summary>
    public void StepVolume(int direction)
    {
        if (!Audio.Available) return;
        Audio.SetLevel((float)VolumeStep.Next(Audio.Muted ? 0 : Audio.Level, direction));
        ShowVolume();
    }

    public void ToggleMute()
    {
        if (!Audio.Available) return;
        Audio.SetMuted(!Audio.Muted);
        ShowVolume();
    }

    void ShowVolume()
    {
        if (Shown == PanelKind.Controls) return; // it shows the volume itself
        if (_open is VolumePanel open) open.Stay();
        else Open(PanelKind.Volume, new VolumePanel(Audio, brief: true));
    }

    /// <summary>Close whatever glass is open: a panel, the volume or Spotlight.</summary>
    public void Close(bool restore) => GlassPanel.Current?.Dismiss(restore);

    public void Dispose()
    {
        GlassPanel.DropAll();
        _awake.Dispose();
        Music.Dispose();
        Downloads.Dispose();
        Audio.Dispose();
    }
}
