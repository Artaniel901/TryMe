using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace TryMe;

/// <summary>What plays now, with the cover from edge to edge.</summary>
internal sealed class MusicPanel : GlassPanel
{
    const double Side = 328;
    readonly NowPlaying _music;
    readonly double _from;
    PanelButton? _toggle;

    /// <param name="from">Where the cover in the Menu Bar begins, in screen units.</param>
    public MusicPanel(NowPlaying music, double from) : base("TryMe Music", fromTop: true) => (_music, _from) = (music, from);

    protected override Point Place(Size panel, Size screen) => new(Math.Max(13, Math.Min(screen.Width - 13 - panel.Width, _from - 154)), 42);

    protected override UIElement First => _toggle!;

    protected override UIElement Build()
    {
        var cover = new Border { Height = Side };
        TextBlock title = Kit.Text("", 20, bold: true, font: Kit.Display), artist = Kit.Text("", 12, soft: true);
        var play = new Mark("play");
        PanelButton previous = Kit.Square(Say.It("Previous", "Sebelumnya"), "previous", _music.Previous, 36, 9),
            toggle = _toggle = new PanelButton(Say.It("Play", "Putar"), play, _music.Toggle, 9) { Width = 36, Height = 36 },
            next = Kit.Square(Say.It("Next", "Berikutnya"), "next", _music.Next, 36, 9);
        Grid words = Kit.Row(2, (-1, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, artist } }), (36, previous), (36, toggle), (36, next));
        words.Margin = new Thickness(20, 14, 10, 0);
        var line = new SeekLine(_music.Seek);
        TextBlock at = Kit.Number(12, soft: true), left = Kit.Number(12, soft: true);
        Grid times = Kit.Row(0, (-1, at), (0, left));
        times.Margin = new Thickness(20, -2, 20, 0);
        StackPanel position = Kit.Stack(line, times);
        string shown = "";
        void Tick()
        {
            var now = _music.Position();
            position.Visibility = now is null ? Visibility.Collapsed : Visibility.Visible;
            if (now is not { } n || line.IsMouseCaptured) return;
            line.Show(n.At, n.Length, _music.CanSeek);
            (at.Text, left.Text) = (Clock(n.At), "-" + Clock(n.Length - n.At));
        }
        void Show()
        {
            if (!_music.Any)
            {
                Dispatcher.BeginInvoke(() => Dismiss(true)); // the player was closed
                return;
            }
            (title.Text, artist.Text) = (_music.Title, _music.Artist);
            Buttons(_music, previous, toggle, play, next);
            Paint(cover, _music, Side, ref shown);
            Tick();
        }
        Show();
        _music.Changed += Show;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => Tick();
        timer.Start();
        Later(() => { _music.Changed -= Show; timer.Stop(); });
        return new Border { Width = Side, Padding = new Thickness(0, 0, 0, 16), Child = Kit.Stack(cover, words, position) };
    }

    static string Clock(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";

    // ---- shared with Controls and the Menu Bar ------------------------------------------

    public static void Buttons(NowPlaying music, ClickTarget previous, ClickTarget toggle, Mark sign, ClickTarget next)
    {
        sign.Icon = music.Playing ? "pause" : "play";
        toggle.AutomationName = music.Playing ? Say.It("Pause", "Jeda") : Say.It("Play", "Putar");
        (previous.IsEnabled, next.IsEnabled) = (music.CanPrevious, music.CanNext);
    }

    /// <summary>The cover on a square of this size; the icon of the app when it sent none.</summary>
    /// <param name="shown">What it shows already, so an unchanged cover is not decoded again.</param>
    public static void Paint(Border square, NowPlaying music, double side, ref string shown)
    {
        string now = music.Title + "\n" + music.Artist + "\n" + music.CoverMark;
        if (now == shown) return;
        shown = now;
        double scale = VisualTreeHelper.GetDpi(square).DpiScaleX;
        ImageSource? cover = music.Cover((int)Math.Ceiling(side * scale));
        if (cover is null)
        {
            double size = Math.Min(side, 96);
            ImageSource? icon = music.App is { } app ? Icons.GetStored(app.Target, (int)Math.Round(size * scale)) : null;
            square.Background = side > size ? Theme.Control : Brushes.Transparent;
            square.Child = icon is null ? new Mark("note", size * 0.6) : new Image { Source = icon, Width = size, Height = size };
            return;
        }
        var brush = new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        square.Background = brush;
        square.Child = null;
    }
}

/// <summary>The line of a song: click or drag to go somewhere else in it.</summary>
internal sealed class SeekLine : FrameworkElement
{
    readonly Action<TimeSpan> _seek;
    TimeSpan _at, _length;
    bool _can;

    public SeekLine(Action<TimeSpan> seek)
    {
        _seek = seek;
        Height = 26;
        Margin = new Thickness(20, 4, 20, 0);
        FocusVisualStyle = Kit.Focus;
    }

    public void Show(TimeSpan at, TimeSpan length, bool can)
    {
        (_at, _length, _can, Focusable) = (at, length, can, can);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        double y = Math.Round(ActualHeight / 2 - 1.5), part = _length > TimeSpan.Zero ? Math.Clamp(_at / _length, 0, 1) : 0;
        dc.DrawRoundedRectangle(Theme.Track, null, new Rect(0, y, ActualWidth, 3), 1.5, 1.5);
        if (part > 0) dc.DrawRoundedRectangle(Theme.Lit, null, new Rect(0, y, Math.Max(3, ActualWidth * part), 3), 1.5, 1.5);
    }

    void Take(MouseEventArgs e)
    {
        _at = _length * Math.Clamp(e.GetPosition(this).X / ActualWidth, 0, 0.999);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!_can) return;
        CaptureMouse();
        Take(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured) Take(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        _seek(_at);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!_can || e.Key is not (Key.Left or Key.Right)) return;
        e.Handled = true;
        _at = TimeSpan.FromSeconds(Math.Clamp(_at.TotalSeconds + (e.Key == Key.Right ? 5 : -5), 0, Math.Max(0, _length.TotalSeconds - 1)));
        InvalidateVisual();
        _seek(_at);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer(SeekLine owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        protected override string GetNameCore() => Say.It("Song position", "Posisi lagu");
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.RangeValue ? this : base.GetPattern(pattern);
        public bool IsReadOnly => !owner._can;
        public double Value => owner._at.TotalSeconds;
        public double Minimum => 0;
        public double Maximum => owner._length.TotalSeconds;
        public double SmallChange => 5;
        public double LargeChange => 5;
        public void SetValue(double value) => owner.Dispatcher.BeginInvoke(() => owner._seek(TimeSpan.FromSeconds(value)));
    }
}
