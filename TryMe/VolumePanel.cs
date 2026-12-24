using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TryMe;

/// <summary>
/// The volume, above the Dock. After a volume key or the wheel it only shows itself for a moment and
/// leaves the keyboard alone; opened by a click it stays and takes the arrow keys.
/// </summary>
internal sealed class VolumePanel : GlassPanel
{
    readonly AudioWatcher _audio;
    readonly DispatcherTimer? _hide;
    Ticks? _ticks;

    public VolumePanel(AudioWatcher audio, bool brief) : base("TryMe Volume", fromTop: false, takesFocus: !brief, radius: 30)
    {
        _audio = audio;
        if (!brief) return;
        _hide = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.7) };
        _hide.Tick += (_, _) => Dismiss(false);
        Leaving += _hide.Stop;
        _hide.Start();
    }

    protected override Point Place(Size panel, Size screen) => new(Math.Round((screen.Width - panel.Width) / 2), screen.Height - DockWindow.Above - panel.Height);

    protected override UIElement First => _ticks!;

    /// <summary>The volume was changed again: stay a little longer.</summary>
    public void Stay()
    {
        if (_hide is null || Closing_) return;
        _hide.Stop();
        _hide.Start();
    }

    protected override UIElement Build()
    {
        var speaker = new Mark("sound");
        var mute = new PanelButton(Say.It("Mute", "Bisukan"), speaker, () => { _audio.SetMuted(!_audio.Muted); Stay(); }) { Width = 32, Height = 32, Checked = false, HorizontalAlignment = HorizontalAlignment.Left };
        TextBlock number = Kit.Text("", 28, font: Kit.Display);
        (number.FontWeight, number.HorizontalAlignment) = (FontWeights.Light, HorizontalAlignment.Right);
        Ticks ticks = _ticks = new Ticks(44, 18, v => { _audio.SetLevel((float)(v / 100)); Stay(); }) { AutomationName = Say.It("Sound", "Suara") };
        void Show()
        {
            double level = _audio.Muted ? 0 : Math.Round(_audio.Level * 100);
            (ticks.Value, number.Text, speaker.Level, mute.Checked) = (level, level.ToString("0"), level / 100, _audio.Muted);
        }
        Show();
        _audio.Changed += Show;
        Later(() => _audio.Changed -= Show);
        Grid row = Kit.Row(12, (36, mute), (-1, ticks), (48, number));
        row.Margin = new Thickness(14, 0, 22, 0);
        return new Border { Width = 380, Height = 60, Child = row };
    }
}
