using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace TryMe;

/// <summary>
/// What plays now, from the app Windows names as the current player (Spotify, a browser tab, Media
/// Player): shared by the Menu Bar, Controls and the music panel.
/// </summary>
internal sealed class NowPlaying : IDisposable
{
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    GlobalSystemMediaTransportControlsSessionManager? _manager;
    GlobalSystemMediaTransportControlsSession? _session;
    byte[]? _cover; // as the app sent it; decoded only in the size that is shown
    bool _reading, _again, _gone;

    /// <summary>Raised on the UI thread.</summary>
    public event Action? Changed;

    /// <summary>False while no app offers anything to control.</summary>
    public bool Any { get; private set; }
    public bool Playing { get; private set; }
    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    /// <summary>The app that plays, when Windows knows it.</summary>
    public AppIdentity? App { get; private set; }
    public bool CanPrevious { get; private set; }
    public bool CanNext { get; private set; }
    public bool CanSeek { get; private set; }
    /// <summary>Another number means another cover.</summary>
    public int CoverMark { get; private set; }

    public NowPlaying() => _ = Start();

    async Task Start()
    {
        for (int tries = 1; !_gone; tries++)
        {
            try
            {
                _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                if (_gone) return;
                _manager.CurrentSessionChanged += OnSessionChanged;
                Bind(_manager.GetCurrentSession());
                return;
            }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException or InvalidCastException)
            {
                if (tries == 20)
                {
                    Log.Write("Now playing unavailable: " + e.Message);
                    return;
                }
            }
            await Task.Delay(3000); // right after the sign-in Windows may not be ready for this
        }
    }

    void OnSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) =>
        _ui.BeginInvoke(() => { if (!_gone) Bind(sender.GetCurrentSession()); });

    void OnChanged<T>(GlobalSystemMediaTransportControlsSession sender, T args) => _ui.BeginInvoke(() => { if (!_gone && sender == _session) _ = Read(); });

    void Bind(GlobalSystemMediaTransportControlsSession? session)
    {
        if (_session is not null)
        {
            _session.MediaPropertiesChanged -= OnChanged;
            _session.PlaybackInfoChanged -= OnChanged;
        }
        _session = session;
        _cover = null;
        if (session is null)
        {
            (Any, Playing, Title, Artist, App) = (false, false, "", "", null);
            Changed?.Invoke();
            return;
        }
        App = Source(session.SourceAppUserModelId);
        session.MediaPropertiesChanged += OnChanged;
        session.PlaybackInfoChanged += OnChanged;
        _ = Read();
    }

    /// <summary>One reading at a time; a change that arrives meanwhile is read right after it.</summary>
    async Task Read()
    {
        if (_reading)
        {
            _again = true;
            return;
        }
        _reading = true;
        try
        {
            do
            {
                _again = false;
                if (_session is not { } session) return;
                var info = session.GetPlaybackInfo();
                var media = await session.TryGetMediaPropertiesAsync();
                string app = App?.Name ?? session.SourceAppUserModelId;
                string title = string.IsNullOrWhiteSpace(media.Title) ? app : media.Title, artist = string.IsNullOrWhiteSpace(media.Artist) ? app : media.Artist;
                byte[]? cover = await Load(media.Thumbnail);
                if (_gone) return;
                if (session != _session)
                {
                    _again = true;
                    continue;
                }
                // At a new song many apps send the text first and the cover a moment later.
                if (cover is not null || title != Title || artist != Artist) (_cover, CoverMark) = (cover, cover?.Length ?? 0);
                (Any, Title, Artist) = (true, title, artist);
                Playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                (CanPrevious, CanNext, CanSeek) = (info.Controls.IsPreviousEnabled, info.Controls.IsNextEnabled, info.Controls.IsPlaybackPositionEnabled);
                Changed?.Invoke();
            } while (_again);
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or IOException) { Log.Write("Now playing: " + e.Message); }
        finally { _reading = false; }
    }

    static async Task<byte[]?> Load(IRandomAccessStreamReference? picture)
    {
        if (picture is null) return null;
        using IRandomAccessStreamWithContentType stream = await picture.OpenReadAsync();
        if (stream.Size is 0 or > 16 << 20) return null;
        using var reader = new DataReader(stream);
        await reader.LoadAsync((uint)stream.Size);
        var bytes = new byte[reader.UnconsumedBufferLength];
        reader.ReadBytes(bytes);
        return bytes;
    }

    /// <summary>The cover, so many pixels on its short side; null when the app gave none.</summary>
    public ImageSource? Cover(int pixels)
    {
        if (_cover is null) return null;
        try
        {
            BitmapFrame first = BitmapFrame.Create(new MemoryStream(_cover), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(_cover);
            if (first.PixelWidth < first.PixelHeight) image.DecodePixelWidth = Math.Min(pixels, first.PixelWidth);
            else image.DecodePixelHeight = Math.Min(pixels, first.PixelHeight);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or COMException or ArgumentException or IOException)
        {
            Log.Write("Cover: " + e.Message);
            _cover = null;
            return null;
        }
    }

    /// <summary>Where the song is now and how long it is; null when the app does not tell.</summary>
    public (TimeSpan At, TimeSpan Length)? Position()
    {
        try
        {
            if (_session?.GetTimelineProperties() is not { } line || line.EndTime <= line.StartTime) return null;
            TimeSpan length = line.EndTime - line.StartTime, at = line.Position - line.StartTime;
            if (Playing && line.LastUpdatedTime.Year > 2000) at += DateTimeOffset.Now - line.LastUpdatedTime;
            return (at < TimeSpan.Zero ? TimeSpan.Zero : at > length ? length : at, length);
        }
        catch (COMException) { return null; }
    }

    public void Previous() => Tell(s => _ = s.TrySkipPreviousAsync());
    public void Next() => Tell(s => _ = s.TrySkipNextAsync());
    public void Toggle() => Tell(s => _ = s.TryTogglePlayPauseAsync());
    public void Seek(TimeSpan to) => Tell(s => _ = s.TryChangePlaybackPositionAsync((s.GetTimelineProperties().StartTime + to).Ticks));

    void Tell(Action<GlobalSystemMediaTransportControlsSession> what)
    {
        try { if (_session is { } session) what(session); }
        catch (COMException e) { Log.Write("Now playing: " + e.Message); }
    }

    /// <summary>Players name themselves with an app id ("Chrome") or with their file ("Spotify.exe").</summary>
    static AppIdentity? Source(string id)
    {
        if (AppResolver.ShellName(AppResolver.AppsFolder + id) is { } name) return AppResolver.ForAumid(id, name);
        AppIdentity? app = null;
        foreach (System.Diagnostics.Process process in System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(id)))
            using (process) app ??= AppResolver.ForProcess((uint)process.Id);
        return app;
    }

    public void Dispose()
    {
        _gone = true;
        if (_manager is not null) _manager.CurrentSessionChanged -= OnSessionChanged;
        if (_session is not null)
        {
            _session.MediaPropertiesChanged -= OnChanged;
            _session.PlaybackInfoChanged -= OnChanged;
        }
        (_manager, _session) = (null, null);
    }
}
