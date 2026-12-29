// Reads and positions real desktop icons through the shell's IFolderView interface.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public static class DesktopView
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServiceProvider
    {
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object QueryService(ref Guid service, ref Guid riid);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellBrowser
    {
        // Unused methods are placeholders that keep the vtable order.
        void a(); void b(); void c(); void d(); void e(); void f(); void g(); void h(); void i(); void j(); void k(); void l();
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object QueryActiveShellView();
    }

    [ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFolderView
    {
        void GetCurrentViewMode(); void SetCurrentViewMode(); void GetFolder();
        IntPtr Item(int index);
        int ItemCount(uint flags);
        void Items(); void GetSelectionMarkedItem(); void GetFocusedItem();
        POINT GetItemPosition(IntPtr pidl);
        POINT GetSpacing(IntPtr point);
        void GetDefaultSpacing();
        [PreserveSig] int GetAutoArrange();
        void SelectItem();
        void SelectAndPositionItems(uint count, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] pidls,
            [MarshalAs(UnmanagedType.LPArray)] POINT[] points, uint flags);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern string SHGetNameFromIDList(IntPtr pidl, uint sigdn);

    static IFolderView View()
    {
        object windows = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")));
        object[] args = { 0, null, 8 /* SWC_DESKTOP */, 0, 1 /* SWFO_NEEDDISPATCH */ };
        var byRef = new System.Reflection.ParameterModifier(5);
        byRef[0] = byRef[1] = byRef[3] = true;
        object desktop = windows.GetType().InvokeMember("FindWindowSW", System.Reflection.BindingFlags.InvokeMethod,
            null, windows, args, new[] { byRef }, null, null);
        Guid service = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
        Guid iid = typeof(IShellBrowser).GUID;
        var browser = (IShellBrowser)((IServiceProvider)desktop).QueryService(ref service, ref iid);
        return (IFolderView)browser.QueryActiveShellView();
    }

    [DllImport("user32.dll")] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);

    // The list control that draws the desktop icons.
    public static IntPtr List()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) =>
        {
            IntPtr v = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (v != IntPtr.Zero) found = FindWindowEx(v, IntPtr.Zero, "SysListView32", null);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint message, IntPtr wp, IntPtr lp);

    // Turns "Show desktop icons" on or off, as Explorer's own View menu does.
    public static void ToggleIcons()
    {
        PostMessage(GetParent(List()), 0x111 /* WM_COMMAND */, new IntPtr(0x7402), IntPtr.Zero);
    }

    public class Icon { public string Path; public int X, Y; }

    public static List<Icon> Icons()
    {
        IFolderView view = View();
        var result = new List<Icon>();
        ForEach(view, result.Clear, (pidl, path) =>
        {
            POINT p = view.GetItemPosition(pidl);
            result.Add(new Icon { Path = path, X = p.x, Y = p.y });
            return false;
        });
        return result;
    }

    // Shows each icon to the function, until that says true. An icon that comes or goes meanwhile gives the others
    // new numbers: then the last one is not there, or one is left out. So it starts again, after calling again().
    static bool ForEach(IFolderView view, Action again, Func<IntPtr, string, bool> found)
    {
        for (int tries = 1; ; tries++)
        {
            again();
            try
            {
                int count = view.ItemCount(2 /* SVGIO_ALLVIEW */);
                for (int i = 0; i < count; i++)
                {
                    IntPtr pidl = view.Item(i);
                    try { if (found(pidl, SHGetNameFromIDList(pidl, 0x80028000 /* full parsing path */))) return true; }
                    finally { Marshal.FreeCoTaskMem(pidl); }
                }
                if (tries == 5 || view.ItemCount(2) == count) return false;
            }
            catch (Exception) { if (tries == 5) throw; }
        }
    }

    // ---- Real pixels. Explorer places its icons in those, and a mouse hook gets them. Windows tells a program that knows
    // one scaling, as this one, other numbers for a monitor with another scaling.
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int size; public RECT monitor, work; public int flags; }
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, int flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref POINT p);

    // Does something while Windows tells this thread the real pixels.
    static void InReal(Action action)
    {
        IntPtr old = IntPtr.Zero;
        try { old = SetThreadDpiAwarenessContext(new IntPtr(-3 /* PER_MONITOR_AWARE */)); }
        catch (EntryPointNotFoundException) { }   // Windows 10 before version 1607
        try { action(); }
        finally { if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old); }
    }

    static RECT Area(IntPtr monitor)
    {
        var info = new MONITORINFO { size = Marshal.SizeOf(typeof(MONITORINFO)) };
        GetMonitorInfo(monitor, ref info);
        return info.monitor;
    }

    static POINT Map(POINT p, RECT from, RECT to)
    {
        if (from.right == from.left || from.bottom == from.top) return p;
        p.x = to.left + (p.x - from.left) * (to.right - to.left) / (from.right - from.left);
        p.y = to.top + (p.y - from.top) * (to.bottom - to.top) / (from.bottom - from.top);
        return p;
    }

    // Real pixels as this program counts them.
    public static POINT FromReal(POINT p)
    {
        IntPtr monitor = IntPtr.Zero;
        var real = new RECT();
        InReal(() => { monitor = MonitorFromPoint(p, 2 /* NEAREST */); real = Area(monitor); });
        return Map(p, real, Area(monitor));
    }

    // A place on the screen as a place in the list of icons.
    public static POINT ToList(POINT p)
    {
        IntPtr monitor = MonitorFromPoint(p, 2 /* NEAREST */);
        RECT ours = Area(monitor);
        InReal(() => { p = Map(p, ours, Area(monitor)); ScreenToClient(List(), ref p); });
        return p;
    }

    // Same as Move, but in screen pixels.
    public static bool MoveToScreen(string path, int x, int y)
    {
        POINT p = ToList(new POINT { x = x, y = y });
        return Move(path, p.x, p.y);
    }

    // Top left corner of an icon in screen pixels.
    public static bool FindOnScreen(string path, out POINT p)
    {
        p = new POINT();
        Icon icon = Icons().Find(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
        if (icon == null) return false;
        var at = new POINT { x = icon.X, y = icon.Y };
        InReal(() => ClientToScreen(List(), ref at));
        p = FromReal(at);
        return true;
    }

    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint message, IntPtr wp, IntPtr lp);

    // The path of the selected icon if exactly one is selected, else null.
    public static string OnlySelected()
    {
        IFolderView view = View();
        if (view.ItemCount(1 /* SVGIO_SELECTION */) != 1) return null;
        // Not GetSelectionMarkedItem: that number stays the same when an icon before it goes away.
        int at = (int)SendMessage(List(), 0x100C /* LVM_GETNEXTITEM */, new IntPtr(-1), new IntPtr(2 /* LVNI_SELECTED */));
        if (at < 0) return null;
        IntPtr pidl = view.Item(at);
        string path = SHGetNameFromIDList(pidl, 0x80028000);
        Marshal.FreeCoTaskMem(pidl);
        return path;
    }

    public static bool AutoArrange() { return View().GetAutoArrange() == 0; }

    public static bool Move(string path, int x, int y)
    {
        IFolderView view = View();
        return ForEach(view, () => { }, (pidl, other) =>
        {
            if (!string.Equals(other, path, StringComparison.OrdinalIgnoreCase)) return false;
            view.SelectAndPositionItems(1, new[] { pidl }, new[] { new POINT { x = x, y = y } }, 0x80 /* SVSI_POSITIONITEM */);
            return true;
        });
    }
}
