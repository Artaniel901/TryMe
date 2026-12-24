using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using static TryMe.Native;

namespace TryMe;

/// <summary>The menu behind the three dots of an Explorer window. What Explorer's toolbar offers is here, as the toolbar does not show.</summary>
internal sealed class ExplorerMenu(Settings settings)
{
    static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(500);
    readonly Dispatcher _here = Dispatcher.CurrentDispatcher;
    IntPtr _for;
    int _asked;

    /// <summary>Called by the buttons of an Explorer window, on any thread.</summary>
    /// <param name="place">Where the three dots are on the screen; without it, the menu of this window has to go.</param>
    public void Open(IntPtr explorer, ExplorerButtons buttons, RECT? place) => _here.BeginInvoke(async () =>
    {
        if (place is not { } dots)
        {
            buttons.MenuOpen = false;
            if (_for != explorer) return;
            _asked++; // it may not have opened yet
            PopupWindow.CloseAll(IsWindow(explorer) && !IsIconic(explorer));
            return;
        }
        (int asked, _for) = (++_asked, explorer);
        Task<ExplorerPage> look = ExplorerPage.Look(explorer);
        ExplorerPage page = await Task.WhenAny(look, Task.Delay(Patience)) == look ? look.Result : ExplorerPage.Unknown;
        if (asked != _asked)
        {
            if (_for != explorer) buttons.MenuOpen = false; // the dots of another window were pressed meanwhile
            return;
        }
        double scale = GetDpiForWindow(explorer) / 96.0;
        var anchor = new Rect(dots.Left / scale, dots.Top / scale, dots.Width / scale, dots.Height / scale);
        PopupWindow.ShowMenu(anchor, Placement.Below, Rows(explorer, page), explorer, () => { buttons.MenuOpen = false; _for = 0; }, explorer);
    });

    List<MenuNode> Rows(IntPtr explorer, ExplorerPage page)
    {
        var (newFolder, view, order) = FolderLook.Allows(page.Place);
        string[] views =
        [
            Say.It("Extra Large Icons", "Ikon Sangat Besar"), Say.It("Large Icons", "Ikon Besar"), Say.It("Medium Icons", "Ikon Sedang"), Say.It("Small Icons", "Ikon Kecil"),
            Say.It("List", "Daftar"), Say.It("Details", "Detail"), Say.It("Tiles", "Ubin"), Say.It("Content", "Konten"),
        ];
        string[] orders = [Say.It("Name", "Nama"), Say.It("Date Modified", "Tanggal Diubah"), Say.It("Type", "Jenis"), Say.It("Size", "Ukuran")];
        int look = FolderLook.ViewOf(page.View, page.IconSize);
        var (by, down) = FolderLook.OrderOf(page.Columns);
        MenuNode Order(string text, bool now, int column, bool falling) => new(text, () => ExplorerPage.Do(explorer, p => ExplorerPage.Sort(p, column, falling))) { Checked = now };
        return
        [
            new(Say.It("New Folder", "Folder Baru"), () => ExplorerPage.Do(explorer, ExplorerPage.NewFolder)) { Shortcut = "Ctrl+Shift+N", Enabled = newFolder },
            new(Say.It("New Tab", "Tab Baru"), () => ExplorerPage.NewTab(explorer)) { Shortcut = "Ctrl+T" },
            MenuNode.Sep(),
            new(Say.It("View", "Tampilan"), () => { })
            {
                Enabled = view,
                Children = () => views.Select((text, i) => new MenuNode(text, () => ExplorerPage.Do(explorer, p => ExplorerPage.Show(p, i))) { Shortcut = $"Ctrl+Shift+{i + 1}", Checked = i == look }).ToList(),
            },
            new(Say.It("Sort By", "Urutkan"), () => { })
            {
                Enabled = order,
                Children = () =>
                [
                    .. orders.Select((text, i) => Order(text, i == by, i, i is 1 or 3)), // the newest and the largest first
                    MenuNode.Sep(),
                    Order(Say.It("Ascending", "Naik"), by >= 0 && !down, Math.Max(by, 0), false),
                    Order(Say.It("Descending", "Turun"), by >= 0 && down, Math.Max(by, 0), true),
                ],
            },
            MenuNode.Sep(),
            new(settings.ExplorerToolbar ? Say.It("Hide Toolbar", "Sembunyikan Toolbar") : Say.It("Show Toolbar", "Tampilkan Toolbar"), () =>
            {
                settings.ExplorerToolbar = !settings.ExplorerToolbar;
                settings.Commit();
            }),
        ];
    }

    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
}

/// <summary>
/// The page that shows in an Explorer window, read and changed as a script would do it. That goes over to Explorer and back, so it
/// happens on a thread of its own: an Explorer that hangs holds nobody up.
/// </summary>
/// <param name="Place">A path, or "::{…}" for a page of Explorer itself.</param>
internal sealed record ExplorerPage(string Place, int View, int IconSize, string Columns)
{
    public static readonly ExplorerPage Unknown = new("", 0, 0, "");

    public static Task<ExplorerPage> Look(IntPtr explorer)
    {
        var done = new TaskCompletionSource<ExplorerPage>(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(explorer, page => done.SetResult(new ExplorerPage(
            (string)Get(Get(Get(page, "Folder")!, "Self")!, "Path")!, Convert.ToInt32(Get(page, "CurrentViewMode")), Convert.ToInt32(Get(page, "IconSize")), Get(page, "SortColumns") as string ?? "")),
            () => done.TrySetResult(Unknown));
        return done.Task;
    }

    /// <param name="otherwise">There is no such page, or it did not answer.</param>
    public static void Do(IntPtr explorer, Action<object> work, Action? otherwise = null)
    {
        var thread = new Thread(() =>
        {
            try
            {
                if (Page(explorer) is { } page) work(page);
                else otherwise?.Invoke();
            }
            catch (Exception e)
            {
                Log.Write((e as TargetInvocationException)?.InnerException ?? e);
                otherwise?.Invoke();
            }
        }) { IsBackground = true, Name = "Explorer page" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    // ---- what the menu does ------------------------------------------------------------------------

    /// <summary>A folder with a name that is still free; then the box for its name is open.</summary>
    public static void NewFolder(object page)
    {
        const int Select = 1, Rename = 3, OnlyThis = 4, Shown = 8, Focused = 16;
        object folder = Get(page, "Folder")!;
        string name = Say.It("New folder", "Folder baru"), free = name;
        for (int i = 2; Call(folder, "ParseName", free) is not null; i++) free = $"{name} ({i})";
        Call(folder, "NewFolder", free);
        for (int i = 0; i < 40; i++)
        {
            // It comes into the list a moment later.
            if (Call(folder, "ParseName", free) is { } made)
            {
                Call(page, "SelectItem", made, Select | OnlyThis | Shown | Focused);
                if (Convert.ToInt32(Get(Call(page, "SelectedItems")!, "Count")) == 1)
                {
                    Call(page, "SelectItem", made, Rename | OnlyThis | Shown | Focused);
                    return;
                }
            }
            Thread.Sleep(50);
        }
    }

    public static void Show(object page, int view)
    {
        var (mode, size) = FolderLook.Views[view];
        Set(page, "CurrentViewMode", mode);
        if (mode == 1) Set(page, "IconSize", size);
    }

    public static void Sort(object page, int column, bool down) => Set(page, "SortColumns", FolderLook.Columns(column, down));

    public static void NewTab(IntPtr explorer)
    {
        const int WM_COMMAND = 0x111, NewTabCommand = 0xA21B;
        PostMessage(Tab(explorer), WM_COMMAND, NewTabCommand, 0);
    }

    // ---- Explorer from outside ---------------------------------------------------------------------

    /// <summary>The tab that shows lies over the others.</summary>
    static IntPtr Tab(IntPtr explorer) => FindWindowExW(explorer, 0, "ShellTabWindowClass", null);

    static object? Page(IntPtr explorer)
    {
        IntPtr tab = Tab(explorer);
        object windows = Call(Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!, "Windows")!;
        for (int i = Convert.ToInt32(Get(windows, "Count")) - 1; i >= 0; i--)
        {
            // Every tab is one of these "windows", and all tabs of a window have the same handle.
            if (Call(windows, "Item", i) is not { } one || Convert.ToInt64(Get(one, "HWND")) != explorer) continue;
            if (one is IServiceProvider provider && provider.QueryService(TopLevelBrowser, ShellBrowser, out object? browser) == 0 && browser is IOleWindow owner && owner.GetWindow(out IntPtr its) == 0 && its == tab)
                return Get(one, "Document");
        }
        return null;
    }

    static object? Get(object of, string name) => of.GetType().InvokeMember(name, BindingFlags.GetProperty, null, of, null);
    static void Set(object of, string name, object value) => of.GetType().InvokeMember(name, BindingFlags.SetProperty, null, of, [value]);
    static object? Call(object of, string name, params object[] with) => of.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, of, with);

    static readonly Guid TopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837"), ShellBrowser = new("000214E2-0000-0000-C000-000000000046");

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServiceProvider
    {
        [PreserveSig] int QueryService(in Guid service, in Guid kind, [MarshalAs(UnmanagedType.IUnknown)] out object? found);
    }

    [ComImport, Guid("00000114-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IOleWindow
    {
        [PreserveSig] int GetWindow(out IntPtr window);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string name, string? title);
}
