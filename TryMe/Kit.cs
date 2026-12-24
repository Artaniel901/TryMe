using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace TryMe;

/// <summary>What the glass panels are made of: text, buttons, switches and rows of strokes.</summary>
internal static class Kit
{
    public static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");

    /// <param name="soft">Secondary text.</param>
    public static TextBlock Text(string text, double size = Ui.FontSize, bool bold = false, bool soft = false, FontFamily? font = null) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, FontFamily = font ?? Ui.Font,
        Foreground = soft ? Theme.Soft : Theme.Ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>Text for numbers that change: every digit equally wide, so nothing beside it moves.</summary>
    public static TextBlock Number(double size = Ui.FontSize, bool soft = false, FontFamily? font = null)
    {
        TextBlock text = Text("", size, soft: soft, font: font);
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        return text;
    }

    /// <summary>A grid of one row. Widths: a number of units, 0 = as wide as its content, below 0 = a share of what is left.</summary>
    public static Grid Row(double gap, params (double Width, UIElement? Child)[] cells)
    {
        var grid = new Grid();
        for (int i = 0; i < cells.Length; i++)
        {
            if (i > 0) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
            var (width, child) = cells[i];
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = width > 0 ? new GridLength(width) : width == 0 ? GridLength.Auto : new GridLength(-width, GridUnitType.Star),
            });
            if (child is null) continue;
            Grid.SetColumn(child, i * 2);
            grid.Children.Add(child);
        }
        return grid;
    }

    public static StackPanel Stack(params UIElement[] children)
    {
        var stack = new StackPanel();
        foreach (UIElement child in children) stack.Children.Add(child);
        return stack;
    }

    /// <summary>A name with a smaller line below it.</summary>
    public static StackPanel Lines(TextBlock name, TextBlock below)
    {
        below.Margin = new Thickness(0, 2, 0, 0);
        return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, below } };
    }

    /// <summary>A part of a panel, set off from the part above it by a hairline.</summary>
    public static Border Section(UIElement content, bool first = false) => new()
    {
        BorderBrush = Theme.Rule, BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0), Padding = new Thickness(0, first ? 6 : 12, 0, 12), Child = content,
    };

    /// <summary>A square button with one icon.</summary>
    public static PanelButton Square(string name, string icon, Action run, double size = 32, double radius = 8) =>
        new(name, new Mark(icon), run) { Width = size, Height = size, CornerRadius = new CornerRadius(radius) };

    /// <summary>The ring around the control the keyboard is on.</summary>
    public static readonly Style Focus = FocusRing();

    static Style FocusRing()
    {
        var ring = new FrameworkElementFactory(typeof(FocusBorder));
        var style = new Style();
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate { VisualTree = ring }));
        style.Seal();
        return style;
    }

    sealed class FocusBorder : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            var pen = new Pen(Theme.Ink, 2);
            pen.Freeze();
            dc.DrawRoundedRectangle(null, pen, new Rect(-3, -3, ActualWidth + 6, ActualHeight + 6), 9, 9);
        }
    }
}

/// <summary>A button inside a panel: it lights up under the mouse and works with Tab, Space and Enter.</summary>
internal sealed class PanelButton : ClickTarget
{
    /// <summary>How strongly something shows that cannot be used now.</summary>
    public const double Away = 0.35;
    readonly Action _run;

    public PanelButton(string name, UIElement content, Action run, double radius = 8)
    {
        (AutomationName, _run, Child, CornerRadius) = (name, run, content, new CornerRadius(radius));
        Focusable = true;
        FocusVisualStyle = Kit.Focus;
        Background = Brushes.Transparent;
        Invoked = Run;
        MouseEnter += (_, _) => Paint();
        MouseLeave += (_, _) => Paint();
        MouseLeftButtonDown += (_, _) => Paint();
        MouseLeftButtonUp += (_, e) => { e.Handled = true; Paint(); Run(); };
        IsEnabledChanged += (_, _) => { Opacity = IsEnabled ? 1 : Away; Paint(); };
        KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Space) || e.IsRepeat) return;
            e.Handled = true;
            Run();
        };
    }

    /// <summary>False where something inside the button shows the mouse instead.</summary>
    public bool FillsWhenHot { get; init; } = true;

    /// <summary>What it lights up with now: nothing, a little under the mouse, more while pressed.</summary>
    public Brush Glow => !IsMouseOver || !IsEnabled ? Brushes.Transparent : Mouse.LeftButton == MouseButtonState.Pressed ? Theme.ControlHot : Theme.Control;

    /// <summary>Told when <see cref="Glow"/> may have changed.</summary>
    public Action? Painted;

    void Paint()
    {
        if (FillsWhenHot) Background = Glow;
        Painted?.Invoke();
    }

    void Run()
    {
        if (IsEnabled) _run();
    }
}

/// <summary>The sign for on and off at the end of a row.</summary>
internal sealed class SwitchMark : FrameworkElement
{
    bool _on;

    public SwitchMark(bool on = false)
    {
        (_on, Width, Height) = (on, 38, 22);
        VerticalAlignment = VerticalAlignment.Center;
    }

    public bool On
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_on)
        {
            dc.DrawRoundedRectangle(Theme.Lit, null, new Rect(0, 0, 38, 22), 11, 11);
            dc.DrawEllipse(Theme.OnLit, null, new Point(27, 11), 7.3, 7.3);
            return;
        }
        var edge = new Pen(Theme.Rule, 1);
        edge.Freeze();
        dc.DrawRoundedRectangle(Theme.Control, edge, new Rect(0.5, 0.5, 37, 21), 10.5, 10.5);
        dc.DrawEllipse(Theme.Ink, null, new Point(11, 11), 7.3, 7.3);
    }
}

/// <summary>
/// A row of thin strokes, lit up to a value from 0 to 100. It is a meter, or, with
/// <see cref="Moved"/>, a slider for the mouse, the wheel and the keyboard.
/// </summary>
internal sealed class Ticks : FrameworkElement
{
    readonly int _count;
    readonly double _tall;
    double _value;

    /// <summary>The user moved it to this value.</summary>
    public Action<double>? Moved;
    public double Least;
    public string AutomationName = "";

    public Ticks(int count, double tall, Action<double>? moved = null)
    {
        (_count, _tall, Moved) = (count, tall, moved);
        VerticalAlignment = VerticalAlignment.Center;
        Height = moved is null ? tall : 38;
        if (moved is null) return;
        Focusable = true;
        FocusVisualStyle = Kit.Focus;
    }

    public double Value
    {
        get => _value;
        set
        {
            value = Math.Clamp(value, 0, 100);
            if (_value == value) return;
            bool same = Lit(_value) == Lit(value);
            double before = _value;
            _value = value;
            if (!same) InvalidateVisual();
            if (Moved is not null) (UIElementAutomationPeer.FromElement(this))?.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, before, value);
        }
    }

    int Lit(double value) => Math.Clamp((int)Math.Ceiling(value / 100 * _count - 0.001), 0, _count);

    protected override void OnRender(DrawingContext dc)
    {
        if (Moved is not null) dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight)); // all of it takes the mouse
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double wide = Math.Max(1, Math.Round(2.5 * scale)) / scale, top = Math.Round((ActualHeight - _tall) / 2 * scale) / scale;
        int lit = Lit(_value);
        for (int i = 0; i < _count; i++)
        {
            double x = Math.Round(i * (ActualWidth - wide) / (_count - 1) * scale) / scale; // on whole pixels: every stroke is equally sharp
            dc.DrawRoundedRectangle(i < lit ? Theme.Lit : Theme.Unlit, null, new Rect(x, top, wide, _tall), 1, 1);
        }
    }

    void Move(double value)
    {
        if (Moved is null) return;
        value = Math.Clamp(Math.Round(value), Least, 100);
        if (value == _value) return;
        Value = value;
        Moved(value);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (Moved is null) return;
        e.Handled = true;
        CaptureMouse();
        Move(e.GetPosition(this).X / ActualWidth * 100);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured) Move(e.GetPosition(this).X / ActualWidth * 100);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Moved is null) return;
        e.Handled = true;
        Move(_value + Math.Sign(e.Delta) * 4);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Moved is null) return;
        double? to = e.Key switch
        {
            Key.Right or Key.Up => _value + 2,
            Key.Left or Key.Down => _value - 2,
            Key.PageUp => _value + 10,
            Key.PageDown => _value - 10,
            Key.Home => 0,
            Key.End => 100,
            _ => null,
        };
        if (to is null) return;
        e.Handled = true;
        Move(to.Value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer(Ticks owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => owner.Moved is null ? AutomationControlType.ProgressBar : AutomationControlType.Slider;
        protected override string GetNameCore() => owner.AutomationName;
        protected override string GetClassNameCore() => nameof(Ticks);
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.RangeValue ? this : base.GetPattern(pattern);
        public bool IsReadOnly => owner.Moved is null;
        public double Value => owner._value;
        public double Minimum => 0;
        public double Maximum => 100;
        public double SmallChange => 2;
        public double LargeChange => 10;
        public void SetValue(double value) => owner.Dispatcher.BeginInvoke(() => owner.Move(value));
    }
}
