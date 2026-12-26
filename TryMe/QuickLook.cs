using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.CSharp.RuntimeBinder;
using static TryMe.Native;

namespace TryMe;

/// <summary>Reads the currently selected file from a Windows 11 File Explorer window via Shell COM (zero injection).</summary>
internal static class ExplorerSelection
{
    static readonly Guid SidTopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    static readonly Guid IidShellBrowser = new("000214E2-0000-0000-C000-000000000046");

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServiceProviderCom
    {
        [PreserveSig] int QueryService(in Guid guidService, in Guid riid, out IntPtr ppvObject);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellBrowserWindow
    {
        [PreserveSig] int GetWindow(out IntPtr phwnd);
    }

    public static string? SelectedPath(IntPtr explorerHwnd)
    {
        if (explorerHwnd == IntPtr.Zero) return null;
        try
        {
            Type? shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null) return null;
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic windows = shell.Windows();
            int count = (int)windows.Count;
            IntPtr activeTab = FindWindowExW(explorerHwnd, IntPtr.Zero, "ShellTabWindowClass", null);
            string? fallback = null;

            for (int i = 0; i < count; i++)
            {
                dynamic? w = windows.Item(i);
                if (w is null) continue;
                IntPtr hwnd = new((long)w.HWND);
                if (hwnd != explorerHwnd) continue;

                string? picked = FirstSelected(w);
                if (picked is null) continue;

                // Match the active Windows 11 Explorer tab when multiple tabs share one top-level HWND.
                if (activeTab != IntPtr.Zero && TabHandle(w) == activeTab) return picked;
                fallback ??= picked;
            }
            return fallback;
        }
        catch (Exception e) when (e is COMException or RuntimeBinderException or InvalidCastException)
        {
            Log.Diag("quicklook selection failed: " + e.Message);
            return null;
        }
    }

    static string? FirstSelected(dynamic window)
    {
        dynamic? doc = window.Document;
        if (doc is null) return null;
        dynamic? selected = doc.SelectedItems();
        if (selected is null || (int)selected.Count == 0) return null;
        string? path = selected.Item(0)?.Path as string;
        return !string.IsNullOrWhiteSpace(path) && (File.Exists(path) || Directory.Exists(path)) ? path : null;
    }

    static IntPtr TabHandle(object comWindow)
    {
        if (comWindow is not IServiceProviderCom sp) return IntPtr.Zero;
        if (sp.QueryService(in SidTopLevelBrowser, in IidShellBrowser, out IntPtr raw) != 0 || raw == IntPtr.Zero) return IntPtr.Zero;
        try
        {
            var browser = (IShellBrowserWindow)Marshal.GetObjectForIUnknown(raw);
            return browser.GetWindow(out IntPtr tab) == 0 ? tab : IntPtr.Zero;
        }
        catch { return IntPtr.Zero; }
        finally { Marshal.Release(raw); }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string? title);
}

/// <summary>
/// macOS Quick Look: press Space on a selected file in File Explorer to preview images, code/text,
/// media, ZIP archives, or PDF/document thumbnails in a centered frosted glass panel.
/// </summary>
internal sealed class QuickLookWindow : GlassPanel
{
    readonly List<string> _siblings;
    int _index;
    TextBlock _title = null!, _meta = null!;
    Image _icon = null!;
    ContentControl _body = null!;
    MediaElement? _media;
    bool _playing;

    public QuickLookWindow(string path) : base("Quick Look", fromTop: true, takesFocus: true, radius: 20)
    {
        _siblings = LoadSiblings(path);
        _index = Math.Max(0, _siblings.FindIndex(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)));
        if (_siblings.Count == 0) { _siblings.Add(path); _index = 0; }

        PreviewKeyDown += OnKey;
        Closed += (_, _) => StopMedia();
    }

    static List<string> LoadSiblings(string path)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return [path];
            return Directory.EnumerateFileSystemEntries(dir)
                .OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
                .Take(500)
                .ToList();
        }
        catch { return [path]; }
    }

    protected override Point Place(Size panel, Size screen) =>
        new(Math.Max(16, (screen.Width - panel.Width) / 2), Math.Max(46, (screen.Height - panel.Height) / 2));

    protected override UIElement Build()
    {
        double w = Math.Clamp(SystemParameters.PrimaryScreenWidth * 0.68, 560, 1080);
        double h = Math.Clamp(SystemParameters.PrimaryScreenHeight * 0.74, 420, 740);

        _icon = new Image { Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        _title = new TextBlock { FontWeight = FontWeights.SemiBold, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        _meta = new TextBlock { FontSize = 12, Foreground = Theme.Soft, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };

        var openBtn = ActionButton(Say.It("Open", "Buka"), () =>
        {
            string current = _siblings[_index];
            Dismiss(false);
            Ui.Open(current);
        });
        var closeBtn = ActionButton("✕", () => Dismiss(false));
        closeBtn.Margin = new Thickness(6, 0, 0, 0);

        var leftHeader = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_icon, Dock.Left);
        DockPanel.SetDock(_meta, Dock.Right);
        leftHeader.Children.Add(_icon);
        leftHeader.Children.Add(_meta);
        leftHeader.Children.Add(_title);

        var rightHeader = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) };
        rightHeader.Children.Add(openBtn);
        rightHeader.Children.Add(closeBtn);

        var header = new DockPanel { Margin = new Thickness(16, 12, 14, 10) };
        DockPanel.SetDock(rightHeader, Dock.Right);
        header.Children.Add(rightHeader);
        header.Children.Add(leftHeader);

        var rule = new Border { Height = 1, Background = Theme.Rule };
        _body = new ContentControl { Margin = new Thickness(14, 10, 14, 14) };

        var root = new DockPanel { Width = w, Height = h };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(rule, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(rule);
        root.Children.Add(_body);

        ShowItem(_siblings[_index]);
        return root;
    }

    static ClickTarget ActionButton(string label, Action click)
    {
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Ink, FontSize = 12 };
        var btn = new ClickTarget
        {
            AutomationName = label,
            Padding = new Thickness(10, 4, 10, 4),
            CornerRadius = new CornerRadius(7),
            Background = Theme.Control,
            Child = text,
            Invoked = click,
        };
        btn.MouseEnter += (_, _) => btn.Background = Theme.ControlHot;
        btn.MouseLeave += (_, _) => btn.Background = Theme.Control;
        btn.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return btn;
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Space:
                e.Handled = true;
                Dismiss(false);
                break;
            case Key.Enter:
                e.Handled = true;
                string cur = _siblings[_index];
                Dismiss(false);
                Ui.Open(cur);
                break;
            case Key.Right or Key.Down when _siblings.Count > 1:
                e.Handled = true;
                _index = (_index + 1) % _siblings.Count;
                ShowItem(_siblings[_index]);
                break;
            case Key.Left or Key.Up when _siblings.Count > 1:
                e.Handled = true;
                _index = (_index - 1 + _siblings.Count) % _siblings.Count;
                ShowItem(_siblings[_index]);
                break;
        }
    }

    void StopMedia()
    {
        if (_media is null) return;
        try { _media.Stop(); _media.Close(); _media.Source = null; }
        catch { }
        _media = null;
        _playing = false;
    }

    void ShowItem(string path)
    {
        StopMedia();
        _title.Text = Path.GetFileName(path);
        if (string.IsNullOrEmpty(_title.Text)) _title.Text = path;
        _icon.Source = Icons.Get(path, 32);

        bool isDir = Directory.Exists(path);
        long size = 0;
        DateTime modified = default;
        try
        {
            if (isDir) modified = Directory.GetLastWriteTime(path);
            else { var fi = new FileInfo(path); size = fi.Length; modified = fi.LastWriteTime; }
        }
        catch { }

        string baseMeta = isDir
            ? Say.It("Folder", "Folder") + " · " + modified.ToString("d MMM yyyy HH:mm", Say.Culture)
            : QuickLookPlan.FormatSize(size) + " · " + modified.ToString("d MMM yyyy HH:mm", Say.Culture);
        _meta.Text = baseMeta;

        PreviewKind kind = isDir ? PreviewKind.Info : QuickLookPlan.Classify(path);
        _body.Content = kind switch
        {
            PreviewKind.Image => BuildImage(path, baseMeta),
            PreviewKind.Text => BuildText(path, baseMeta),
            PreviewKind.Archive => BuildArchive(path, baseMeta),
            PreviewKind.Media => BuildMedia(path),
            _ => BuildInfo(path, isDir, size, modified),
        };
    }

    UIElement BuildImage(string path, string baseMeta)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 1400;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            _meta.Text = $"{bmp.PixelWidth} × {bmp.PixelHeight} · {baseMeta}";
            var img = new Image { Source = bmp, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return img;
        }
        catch { return BuildInfo(path, false, 0, default); }
    }

    UIElement BuildText(string path, string baseMeta)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] buf = new byte[Math.Min(fs.Length, 65536)];
            int read = fs.Read(buf, 0, buf.Length);
            string raw = Encoding.UTF8.GetString(buf, 0, read);
            var (text, truncated) = QuickLookPlan.TruncateText(raw, maxChars: 24000, maxLines: 300);
            if (truncated || fs.Length > buf.Length) text += "\n\n…";
            _meta.Text = $"{text.Split('\n').Length} " + Say.It("lines", "baris") + " · " + baseMeta;

            return new TextBox
            {
                Text = text,
                IsReadOnly = true,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Foreground = Theme.Ink,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New"),
                FontSize = 12.5,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                TextWrapping = TextWrapping.NoWrap,
            };
        }
        catch { return BuildInfo(path, false, 0, default); }
    }

    UIElement BuildArchive(string path, string baseMeta)
    {
        try
        {
            using ZipArchive zip = ZipFile.OpenRead(path);
            _meta.Text = $"{zip.Entries.Count} " + Say.It("items", "item") + " · " + baseMeta;
            var sb = new StringBuilder();
            int shown = 0;
            foreach (ZipArchiveEntry entry in zip.Entries.Take(200))
            {
                sb.Append(entry.FullName);
                if (entry.Length > 0) sb.Append("   (").Append(QuickLookPlan.FormatSize(entry.Length)).Append(')');
                sb.AppendLine();
                shown++;
            }
            if (zip.Entries.Count > shown) sb.AppendLine($"… +{zip.Entries.Count - shown}");
            return new TextBox
            {
                Text = sb.ToString(),
                IsReadOnly = true,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Foreground = Theme.Ink,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New"),
                FontSize = 12.5,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
        }
        catch { return BuildInfo(path, false, 0, default); }
    }

    UIElement BuildMedia(string path)
    {
        var media = _media = new MediaElement
        {
            Source = new Uri(path),
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Stop,
            Stretch = Stretch.Uniform,
        };
        media.MediaEnded += (_, _) => { media.Position = TimeSpan.Zero; media.Play(); };
        media.Play();
        _playing = true;

        var playLabel = new TextBlock { Text = Say.It("Pause", "Jeda"), Foreground = Theme.Ink, FontSize = 12 };
        var playBtn = new ClickTarget
        {
            AutomationName = "Play/Pause",
            Padding = new Thickness(12, 5, 12, 5),
            CornerRadius = new CornerRadius(7),
            Background = Theme.Control,
            Child = playLabel,
        };
        void TogglePlay()
        {
            if (_playing) { media.Pause(); playLabel.Text = Say.It("Play", "Putar"); }
            else { media.Play(); playLabel.Text = Say.It("Pause", "Jeda"); }
            _playing = !_playing;
        }
        playBtn.Invoked = TogglePlay;
        playBtn.MouseLeftButtonUp += (_, e) => { e.Handled = true; TogglePlay(); };
        playBtn.MouseEnter += (_, _) => playBtn.Background = Theme.ControlHot;
        playBtn.MouseLeave += (_, _) => playBtn.Background = Theme.Control;

        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        controls.Children.Add(playBtn);

        var dock = new DockPanel();
        DockPanel.SetDock(controls, Dock.Bottom);
        dock.Children.Add(controls);
        dock.Children.Add(media);
        return dock;
    }

    static UIElement BuildInfo(string path, bool isDir, long size, DateTime modified)
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if ((Icons.Thumbnail(path, 384) ?? Icons.Get(path, 256)) is { } preview)
        {
            var img = new Image { Source = preview, MaxWidth = 380, MaxHeight = 380, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 16) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            stack.Children.Add(img);
        }
        string detail = isDir
            ? path
            : $"{QuickLookPlan.FormatSize(size)}  ·  {Path.GetExtension(path).TrimStart('.').ToUpperInvariant()}\n{path}";
        stack.Children.Add(new TextBlock
        {
            Text = detail,
            Foreground = Theme.Soft,
            FontSize = 12.5,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 540,
        });
        return stack;
    }
}
