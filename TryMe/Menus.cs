using System.Text;
using System.Windows.Automation;
using static TryMe.Native;

namespace TryMe;

/// <summary>One row of a menu. Children is set for a submenu; it may return null when the app showed its own menu instead.</summary>
internal sealed class MenuNode
{
    public string Text = "";
    public string? Shortcut;
    public bool Enabled = true, Checked, Separator;
    public Action? Invoke;
    public Func<List<MenuNode>?>? Children;

    public MenuNode() { }
    public MenuNode(string text, Action? invoke = null) { Text = text; Invoke = invoke; }
    public static MenuNode Sep() => new() { Separator = true };
}

/// <summary>Reads classic Win32 menus of another window and builds the fallback Window menu.</summary>
internal static class MenuReader
{
    public static List<MenuNode>? Win32Titles(IntPtr hwnd)
    {
        IntPtr menu = GetMenu(hwnd);
        if (menu == IntPtr.Zero) return null;
        var list = Read(hwnd, menu, true);
        return list.Count > 0 ? list : null;
    }

    static List<MenuNode> Read(IntPtr hwnd, IntPtr menu, bool topLevel)
    {
        var list = new List<MenuNode>();
        int count = GetMenuItemCount(menu);
        if (count <= 0 || count > 300) return list;
        for (int i = 0; i < count; i++)
        {
            var info = new MENUITEMINFO
            {
                cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MENUITEMINFO>(),
                fMask = MIIM_STATE | MIIM_ID | MIIM_SUBMENU | MIIM_FTYPE,
            };
            if (!GetMenuItemInfo(menu, (uint)i, true, ref info)) continue;
            if ((info.fType & MFT_SEPARATOR) != 0)
            {
                if (!topLevel) list.Add(MenuNode.Sep());
                continue;
            }
            var text = new StringBuilder(260);
            GetMenuString(menu, (uint)i, text, text.Capacity, MF_BYPOSITION);
            var (label, shortcut) = SplitLabel(text.ToString());
            if (label.Length == 0) continue; // owner-drawn or bitmap item: nothing we can show
            var node = new MenuNode(label)
            {
                Shortcut = shortcut,
                Enabled = (info.fState & MFS_DISABLED) == 0,
                Checked = (info.fState & MFS_CHECKED) != 0,
            };
            if (info.hSubMenu != IntPtr.Zero)
            {
                IntPtr sub = info.hSubMenu;
                int position = i;
                node.Children = () =>
                {
                    // Let the app refresh enabled and checked states, as it does before showing the menu itself.
                    SendMessageTimeout(hwnd, WM_INITMENUPOPUP, sub, (IntPtr)position, SMTO_ABORTIFHUNG, 200, out _);
                    return Read(hwnd, sub, false);
                };
            }
            else
            {
                uint id = info.wID;
                node.Invoke = () => PostMessage(hwnd, WM_COMMAND, (IntPtr)id, IntPtr.Zero);
            }
            list.Add(node);
        }
        return list;
    }

    /// <summary>"&amp;Save\tCtrl+S" becomes ("Save", "Ctrl+S").</summary>
    public static (string label, string? shortcut) SplitLabel(string raw)
    {
        string? shortcut = null;
        int tab = raw.IndexOfAny(new[] { '\t', '\b' });
        if (tab >= 0)
        {
            shortcut = raw[(tab + 1)..].Trim();
            raw = raw[..tab];
        }
        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '&')
            {
                if (i + 1 < raw.Length && raw[i + 1] == '&') { sb.Append('&'); i++; }
                continue;
            }
            sb.Append(raw[i]);
        }
        return (sb.ToString().Trim(), string.IsNullOrEmpty(shortcut) ? null : shortcut);
    }

    /// <summary>Window actions that work for any top-level window.</summary>
    public static MenuNode WindowMenu(IntPtr hwnd) => new(Say.It("Window", "Jendela"))
    {
        Children = () =>
        {
            long style = GetWindowLongPtr(hwnd, GWL_STYLE);
            bool minimized = IsIconic(hwnd), changed = minimized || IsZoomed(hwnd);
            return new List<MenuNode>
            {
                new(Say.It("Minimize", "Minimalkan"), () => SysCommand(hwnd, SC_MINIMIZE)) { Enabled = !minimized && (style & WS_MINIMIZEBOX) != 0 },
                changed
                    ? new(Say.It("Restore", "Pulihkan"), () => SysCommand(hwnd, SC_RESTORE))
                    : new(Say.It("Maximize", "Maksimalkan"), () => SysCommand(hwnd, SC_MAXIMIZE)) { Enabled = (style & WS_MAXIMIZEBOX) != 0 },
                MenuNode.Sep(),
                new(Say.It("Close", "Tutup"), () => { GlassWindow.Leaving(hwnd); SysCommand(hwnd, SC_CLOSE); }),
            };
        },
    };

    public static void SysCommand(IntPtr hwnd, int command)
    {
        if (!IsWindow(hwnd)) return;
        Changing?.Invoke(hwnd, command == SC_CLOSE);
        PostMessage(hwnd, WM_SYSCOMMAND, (IntPtr)command, IntPtr.Zero);
    }
}

/// <summary>
/// Menus of apps that have no Win32 menu but publish a menu bar through UI Automation.
/// Such apps only create their commands while the menu is open, so reading a menu opens it
/// in the app for a moment. When the commands cannot be read the app's own menu is left open.
/// </summary>
internal static class UiaMenus
{
    static readonly HashSet<string> SkipClasses = new()
    {
        // Explorer has no menu bar; browsers and terminals would switch on heavy accessibility support.
        "CabinetWClass", "ExploreWClass", "MozillaWindowClass", "ConsoleWindowClass", "CASCADIA_HOSTING_WINDOW_CLASS",
    };
    static readonly Condition ItemCondition = new OrCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Separator));

    public static bool Allowed(string windowClass) =>
        !windowClass.StartsWith("Chrome_", StringComparison.Ordinal) && !SkipClasses.Contains(windowClass);

    /// <summary>Menu titles of the window, or null. Call from a background thread.</summary>
    public static List<MenuNode>? Titles(IntPtr hwnd)
    {
        try
        {
            AutomationElement? bar = FindMenuBar(AutomationElement.FromHandle(hwnd));
            if (bar is null) return null;
            var list = new List<MenuNode>();
            foreach (AutomationElement item in bar.FindAll(TreeScope.Children,
                         new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem)))
            {
                string name = MenuReader.SplitLabel(item.Current.Name).label;
                if (name.Length == 0) continue;
                AutomationElement element = item;
                list.Add(new MenuNode(name) { Children = () => Timed(() => Open(hwnd, element), 2000) });
            }
            return list.Count > 0 ? list : null;
        }
        catch (Exception e) when (IsUiaFailure(e)) { return null; }
    }

    static bool IsUiaFailure(Exception e) =>
        e is ElementNotAvailableException or InvalidOperationException or ArgumentException
            or System.Runtime.InteropServices.COMException or TimeoutException;

    static AutomationElement? FindMenuBar(AutomationElement root)
    {
        // Breadth first with a hard limit: a menu bar sits near the top of the tree.
        TreeWalker walker = TreeWalker.ControlViewWalker;
        var queue = new Queue<(AutomationElement element, int depth)>();
        queue.Enqueue((root, 0));
        int visited = 0;
        while (queue.Count > 0 && visited < 300)
        {
            var (element, depth) = queue.Dequeue();
            for (AutomationElement? child = walker.GetFirstChild(element); child is not null && visited < 300; child = walker.GetNextSibling(child))
            {
                visited++;
                ControlType type = child.Current.ControlType;
                if (type == ControlType.TitleBar) continue; // holds the system menu, not app commands
                if (type == ControlType.MenuBar)
                {
                    if (child.Current.AutomationId != "SystemMenuBar") return child;
                    continue;
                }
                if (depth < 6 && (type == ControlType.Pane || type == ControlType.Window || type == ControlType.Group
                                  || type == ControlType.Custom || type == ControlType.ToolBar))
                    queue.Enqueue((child, depth + 1));
            }
        }
        return null;
    }

    static AutomationElementCollection? WaitForItems(AutomationElement title)
    {
        for (int attempt = 0; attempt < 15; attempt++)
        {
            Thread.Sleep(40);
            var items = title.FindAll(TreeScope.Children, ItemCondition);
            if (items.Count == 0) items = title.FindAll(TreeScope.Descendants, ItemCondition);
            if (items.Count > 0) return items;
        }
        return null;
    }

    /// <summary>Open the app's menu, read its commands, close it again. Null leaves the app's menu showing.</summary>
    static List<MenuNode>? Open(IntPtr hwnd, AutomationElement title)
    {
        if (!title.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object pattern))
        {
            if (title.TryGetCurrentPattern(InvokePattern.Pattern, out object invoke)) ((InvokePattern)invoke).Invoke();
            return null;
        }
        var expand = (ExpandCollapsePattern)pattern;
        expand.Expand();
        var items = WaitForItems(title);
        if (items is null) return null;

        var list = new List<MenuNode>();
        int index = 0;
        foreach (AutomationElement item in items)
        {
            int position = index++;
            var current = item.Current;
            if (current.ControlType == ControlType.Separator) { list.Add(MenuNode.Sep()); continue; }
            string name = MenuReader.SplitLabel(current.Name).label;
            if (name.Length == 0) continue;
            bool isChecked = item.TryGetCurrentPattern(TogglePattern.Pattern, out object toggle)
                             && ((TogglePattern)toggle).Current.ToggleState == ToggleState.On;
            list.Add(new MenuNode(name)
            {
                Shortcut = string.IsNullOrWhiteSpace(current.AcceleratorKey) ? null : current.AcceleratorKey,
                Enabled = current.IsEnabled,
                Checked = isChecked,
                Invoke = () => Task.Run(() => Run(hwnd, title, name, position)),
            });
        }
        try { expand.Collapse(); }
        catch (Exception e) when (IsUiaFailure(e)) { }
        return list.Count > 0 ? list : null;
    }

    /// <summary>Open the menu again in the app and trigger the chosen command.</summary>
    static void Run(IntPtr hwnd, AutomationElement title, string name, int position)
    {
        try
        {
            Thread.Sleep(60); // let the target window become active again first
            ((ExpandCollapsePattern)title.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
            var items = WaitForItems(title);
            if (items is null) return;
            AutomationElement? match = null;
            if (position < items.Count && MenuReader.SplitLabel(items[position].Current.Name).label == name) match = items[position];
            else
                foreach (AutomationElement item in items)
                    if (MenuReader.SplitLabel(item.Current.Name).label == name) { match = item; break; }
            if (match is null) return;
            if (match.TryGetCurrentPattern(InvokePattern.Pattern, out object invoke)) ((InvokePattern)invoke).Invoke();
            else if (match.TryGetCurrentPattern(TogglePattern.Pattern, out object toggle)) ((TogglePattern)toggle).Toggle();
            else if (match.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object sub)) ((ExpandCollapsePattern)sub).Expand();
        }
        catch (Exception e) when (IsUiaFailure(e)) { Log.Write("Menu command failed: " + e.Message); }
    }

    static T? Timed<T>(Func<T?> work, int milliseconds) where T : class
    {
        try
        {
            var task = Task.Run(work);
            return task.Wait(milliseconds) ? task.Result : null;
        }
        catch (AggregateException e) when (e.InnerExceptions.All(IsUiaFailure)) { return null; }
    }
}
