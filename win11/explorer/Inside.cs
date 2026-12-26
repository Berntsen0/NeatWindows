// Runs inside Explorer, not in NeatWindows. From build 22621 Windows 11 draws the taskbar's background
// as two XAML rectangles, so only code in Explorer can change it. Windows' XAML diagnostics (made for
// Visual Studio's Live Visual Tree) loads this and tells it about every element; it finds those two and
// gives them another brush. win11\ExplorerTaskbar.cs puts it there and says which look to use.
//
// An error that leaves this code can end Explorer: catch everything in whatever Windows calls.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;
using Color = Windows.UI.Color;

namespace NeatWindows
{
    // ---- What Windows calls, as described in xamlom.h ------------------------------------------------

    [ComVisible(true), ComImport, Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IClassFactory
    {
        [PreserveSig] int CreateInstance(IntPtr outer, ref Guid iid, out IntPtr result);
        [PreserveSig] int LockServer(bool on);
    }

    [ComVisible(true), ComImport, Guid("FC4801A3-2BA9-11CF-A229-00AA003D7352"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IObjectWithSite
    {
        [PreserveSig] int SetSite(IntPtr site);
        [PreserveSig] int GetSite(ref Guid iid, out IntPtr site);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Relation { public ulong Parent, Child; public uint Index; }

    // The texts are ours to free.
    [StructLayout(LayoutKind.Sequential)]
    public struct Element
    {
        public ulong Handle;
        public IntPtr File;
        public uint Line, Column, Position;
        public IntPtr Hash, Type, Name;
        public uint Children;
    }

    [ComVisible(true), ComImport, Guid("AA7A8931-80E4-4FEC-8F3B-553F87B4966E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IVisualTreeServiceCallback
    {
        [PreserveSig] int OnVisualTreeChange(Relation relation, Element element, int change);
    }

    [ComVisible(true), ComImport, Guid("BAD9EB88-AE77-4397-B948-5FA2DB0A19EA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IVisualTreeServiceCallback2
    {
        [PreserveSig] int OnVisualTreeChange(Relation relation, Element element, int change);
        [PreserveSig] int OnElementStateChanged(ulong element, int state, IntPtr context);
    }

    // ---- Finding the taskbar -------------------------------------------------------------------------

    [ComVisible(true)]
    public class WatcherFactory : IClassFactory
    {
        public int CreateInstance(IntPtr outer, ref Guid iid, out IntPtr result)
        {
            result = IntPtr.Zero;
            try { return TaskbarInside.Query(new Watcher(), ref iid, out result); }
            catch (Exception ex) { return TaskbarInside.Failed(ex); }
        }

        public int LockServer(bool on) { return 0; }
    }

    [ComVisible(true)]
    public class Watcher : IObjectWithSite, IVisualTreeServiceCallback, IVisualTreeServiceCallback2
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Advise(IntPtr self, IntPtr callback);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int FromHandle(IntPtr self, ulong handle, out IntPtr result);

        static Watcher only;   // also keeps it alive

        IntPtr site, diagnostics;
        FromHandle fromHandle;

        public int SetSite(IntPtr given)
        {
            try
            {
                if (given == IntPtr.Zero || only != null) return 0;
                // Called directly, not through .NET's wrappers: those tie an object to the thread that made them.
                Guid xamlDiagnostics = new Guid("18C9E2B6-3F43-4116-9F2B-FF935D7770D2"), treeService = new Guid("A593B11A-D17F-48BB-8F66-83910731C8A5");
                IntPtr tree;
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(given, ref xamlDiagnostics, out diagnostics));
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(given, ref treeService, out tree));
                fromHandle = TaskbarInside.Method<FromHandle>(diagnostics, 6 /* GetIInspectableFromHandle */);
                var advise = TaskbarInside.Method<Advise>(tree, 3 /* AdviseVisualTreeChange */);
                IntPtr me = Marshal.GetComInterfaceForObject(this, typeof(IVisualTreeServiceCallback));
                Marshal.AddRef(given);
                site = given;
                only = this;
                // From another thread, as this one has to be free to report what is there already.
                new Thread(() =>
                {
                    try { Marshal.ThrowExceptionForHR(advise(tree, me)); }
                    catch (Exception ex) { TaskbarInside.Failed(ex); }
                }) { IsBackground = true }.Start();
                return 0;
            }
            catch (Exception ex) { return TaskbarInside.Failed(ex); }
        }

        public int GetSite(ref Guid iid, out IntPtr result)
        {
            result = IntPtr.Zero;
            return site == IntPtr.Zero ? unchecked((int)0x80004005) : Marshal.QueryInterface(site, ref iid, out result);
        }

        public int OnElementStateChanged(ulong element, int state, IntPtr context) { return 0; }

        // For every element in every window of Explorer, on that window's thread: be quick.
        public int OnVisualTreeChange(Relation relation, Element element, int change)
        {
            try
            {
                bool fill = Is(element.Name, "BackgroundFill"), stroke = !fill && Is(element.Name, "BackgroundStroke");
                bool wanted = (fill || stroke) && Is(element.Type, "Windows.UI.Xaml.Shapes.Rectangle");
                foreach (IntPtr text in new[] { element.File, element.Hash, element.Type, element.Name }) Marshal.FreeBSTR(text);
                if (change == 1 /* removed: only the handle is given */) TaskbarInside.Lost(element.Handle);
                else if (wanted && OnTaskbar(relation.Parent)) TaskbarInside.Found(element.Handle, (Rectangle)Get(element.Handle), fill);
            }
            catch (Exception ex) { TaskbarInside.Failed(ex); }
            return 0;
        }

        static bool Is(IntPtr text, string wanted)
        {
            // The length in bytes is just before the text.
            return text != IntPtr.Zero && Marshal.ReadInt32(text, -4) == wanted.Length * 2 && Marshal.PtrToStringBSTR(text) == wanted;
        }

        object Get(ulong handle)
        {
            IntPtr p;
            Marshal.ThrowExceptionForHR(fromHandle(diagnostics, handle, out p));
            try { return Marshal.GetObjectForIUnknown(p); }
            finally { Marshal.Release(p); }
        }

        // The panes that open above the taskbar have a background of the same name.
        bool OnTaskbar(ulong parent)
        {
            for (var o = Get(parent) as DependencyObject; o != null; o = VisualTreeHelper.GetParent(o))
                if (TaskbarInside.ClassOf(o) == "Taskbar.TaskbarFrame") return true;
            return false;
        }
    }

    // ---- Changing it ---------------------------------------------------------------------------------

    public static class TaskbarInside
    {
        // Shared with win11\ExplorerTaskbar.cs. Raise the number when the message changes: an older copy
        // stays in Explorer until that restarts.
        const string WindowClass = "NeatWindowsTaskbar1";
        const uint SetLook = 0x8001;     // w: 0 normal, 1 clear, 2 blurred; l: the process it is for
        const uint OwnerGone = 0x8002;   // l: that process

        delegate IntPtr WindowProc(IntPtr window, uint message, IntPtr w, IntPtr l);
        delegate IntPtr SubclassProc(IntPtr window, uint message, IntPtr w, IntPtr l, IntPtr id, IntPtr data);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WindowClassInfo
        {
            public uint style;
            public WindowProc proc;
            public int classExtra, windowExtra;
            public IntPtr instance, icon, cursor, background;
            public string menu, name;
        }

        [StructLayout(LayoutKind.Sequential)] struct Box { public int left, top, right, bottom; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClass(ref WindowClassInfo info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWindowEx(int exStyle, string cls, string title, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool InvalidateRect(IntPtr window, IntPtr area, bool erase);
        [DllImport("user32.dll")] static extern IntPtr GetDCEx(IntPtr window, IntPtr clip, int flags);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Box box);
        [DllImport("user32.dll")] static extern int FillRect(IntPtr dc, ref Box box, IntPtr brush);
        [DllImport("gdi32.dll")] static extern IntPtr GetStockObject(int which);
        [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(IntPtr window, SubclassProc proc, IntPtr id, IntPtr data);
        [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(IntPtr window, SubclassProc proc, IntPtr id);
        [DllImport("comctl32.dll")] static extern IntPtr DefSubclassProc(IntPtr window, uint message, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int id);

        class Part
        {
            public ulong handle;
            public Rectangle shape;
            public bool fill;        // the background itself; otherwise the thin line above it
            public Brush windows;    // Windows' own brush
            public bool local;       // Windows set it on the rectangle itself, not through a style
            public Brush ours;       // null while it looks as Windows wants
            public long token;
        }

        // All of this is used on the taskbars' thread only.
        static readonly List<Part> parts = new List<Part>();
        static readonly WindowProc messages = Message;    // kept, as Windows calls them
        static readonly SubclassProc paint = Paint;
        static IntPtr window;
        static int look, owner;

        // Called by Door.il for DllGetClassObject.
        public static int GetClass(IntPtr clsid, IntPtr iid, IntPtr result)
        {
            try
            {
                Marshal.WriteIntPtr(result, IntPtr.Zero);
                var wanted = (Guid)Marshal.PtrToStructure(iid, typeof(Guid));
                IntPtr factory;
                int hr = Query(new WatcherFactory(), ref wanted, out factory);
                Marshal.WriteIntPtr(result, factory);
                return hr;
            }
            catch (Exception ex) { return Failed(ex); }
        }

        internal static void Found(ulong handle, Rectangle shape, bool fill)
        {
            var part = new Part { handle = handle, shape = shape, fill = fill };
            Remember(part);
            parts.Add(part);
            part.token = shape.RegisterPropertyChangedCallback(Shape.FillProperty, delegate { Changed(part); });
            if (window == IntPtr.Zero)
            {
                var info = new WindowClassInfo { proc = messages, name = WindowClass };
                RegisterClass(ref info);
                window = CreateWindowEx(0, WindowClass, null, 0, 0, 0, 0, 0, new IntPtr(-3) /* only for messages */, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (window == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            }
            // Another screen was connected.
            if (look != 0)
            {
                PaintBlack(true);
                Dress(part);
            }
        }

        internal static void Lost(ulong handle)
        {
            for (int i = parts.Count - 1; i >= 0; i--)
                if (parts[i].handle == handle)
                {
                    Part part = parts[i];
                    parts.RemoveAt(i);
                    part.shape.UnregisterPropertyChangedCallback(Shape.FillProperty, part.token);
                }
        }

        static void Remember(Part part)
        {
            part.windows = part.shape.Fill;
            part.local = part.shape.ReadLocalValue(Shape.FillProperty) != DependencyProperty.UnsetValue;
        }

        // Windows gave it a brush of its own again: keep that for later, and put ours back.
        static void Changed(Part part)
        {
            try
            {
                if (part.ours == null || ReferenceEquals(part.shape.Fill, part.ours)) return;
                Remember(part);
                part.shape.Fill = part.ours;
            }
            catch (Exception ex) { Failed(ex); }
        }

        static void Dress(Part part)
        {
            if (look == 0)
            {
                if (part.ours == null) return;
                part.ours = null;
                if (part.local) part.shape.Fill = part.windows;
                else part.shape.ClearValue(Shape.FillProperty);
                return;
            }
            Brush brush;
            if (look == 2 && part.fill)
            {
                // Without a tint this is only the blur. Backdrop: what is behind the XAML, and the taskbar
                // is see-through there, so that is what lies behind the taskbar.
                var usual = part.windows as AcrylicBrush;
                Color plain = usual != null ? usual.FallbackColor : Color.FromArgb(255, 32, 32, 32);
                plain.A = 170;   // where Windows does not blur, such as with transparency effects off
                brush = new AcrylicBrush
                {
                    BackgroundSource = AcrylicBackgroundSource.Backdrop,
                    TintColor = Color.FromArgb(255, 0, 0, 0),
                    TintOpacity = 0,
                    TintLuminosityOpacity = 0,
                    FallbackColor = plain
                };
            }
            else brush = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
            part.ours = brush;
            part.shape.Fill = brush;
        }

        static void Apply(int wanted)
        {
            look = wanted;
            PaintBlack(look != 0);
            foreach (Part part in parts.ToArray()) Dress(part);
        }

        static IntPtr Message(IntPtr h, uint message, IntPtr w, IntPtr l)
        {
            try
            {
                if (message == SetLook)
                {
                    int wanted = w.ToInt32();
                    if (wanted < 0 || wanted > 2) return IntPtr.Zero;
                    if (wanted != 0) Watch(l.ToInt32());
                    else if (owner != 0 && l.ToInt32() != owner) return new IntPtr(1);   // another copy of NeatWindows took over
                    Apply(wanted);
                    return new IntPtr(1);
                }
                if (message == OwnerGone)
                {
                    if (l.ToInt32() != owner) return IntPtr.Zero;
                    owner = 0;
                    Apply(0);
                    return IntPtr.Zero;
                }
            }
            catch (Exception ex)
            {
                Failed(ex);
                return IntPtr.Zero;
            }
            return DefWindowProc(h, message, w, l);
        }

        // If NeatWindows is killed it cannot put the taskbar back, so that is done here.
        static void Watch(int process)
        {
            if (process == owner) return;
            IntPtr h = OpenProcess(0x100000 /* SYNCHRONIZE */, false, process);
            if (h == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            owner = process;
            var ended = new ManualResetEvent(false) { SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(h, true) };
            ThreadPool.RegisterWaitForSingleObject(ended, delegate
            {
                PostMessage(window, OwnerGone, IntPtr.Zero, new IntPtr(process));
                ended.Dispose();
            }, null, Timeout.Infinite, true);
        }

        // Under the XAML the old taskbar still paints itself. Black there counts as see-through.
        static void PaintBlack(bool on)
        {
            foreach (string cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
                for (IntPtr h = FindWindowEx(IntPtr.Zero, IntPtr.Zero, cls, null); h != IntPtr.Zero; h = FindWindowEx(IntPtr.Zero, h, cls, null))
                {
                    if (on) SetWindowSubclass(h, paint, new IntPtr(1), IntPtr.Zero);
                    else RemoveWindowSubclass(h, paint, new IntPtr(1));
                    InvalidateRect(h, IntPtr.Zero, true);
                }
        }

        static IntPtr Paint(IntPtr h, uint message, IntPtr w, IntPtr l, IntPtr id, IntPtr data)
        {
            if (message == 0x000F /* WM_PAINT */)
            {
                IntPtr dc = GetDCEx(h, IntPtr.Zero, 3 /* the whole window */);
                if (dc != IntPtr.Zero)
                {
                    Box box;
                    if (GetClientRect(h, out box)) FillRect(dc, ref box, GetStockObject(4 /* BLACK_BRUSH */));
                    ReleaseDC(h, dc);
                }
            }
            return DefSubclassProc(h, message, w, l);
        }

        // ---- Helpers

        internal static T Method<T>(IntPtr o, int place)
        {
            return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), place * IntPtr.Size), typeof(T));
        }

        internal static int Query(object o, ref Guid iid, out IntPtr result)
        {
            IntPtr unknown = Marshal.GetIUnknownForObject(o);
            try { return Marshal.QueryInterface(unknown, ref iid, out result); }
            finally { Marshal.Release(unknown); }
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetRuntimeClassName(IntPtr self, out IntPtr name);

        // The class as XAML knows it. .NET cannot name the taskbar's own classes.
        internal static string ClassOf(object o)
        {
            var inspectable = new Guid("AF86E2E0-B12D-4C6A-9C5A-D7AA65101E90");
            IntPtr p, name;
            if (Query(o, ref inspectable, out p) != 0) return "";
            try
            {
                if (Method<GetRuntimeClassName>(p, 4)(p, out name) != 0) return "";
                try { return WindowsRuntimeMarshal.PtrToStringHString(name); }
                finally { WindowsRuntimeMarshal.FreeHString(name); }
            }
            finally { Marshal.Release(p); }
        }

        static int failures;

        // Notes the first few errors beside this DLL's file, and returns E_FAIL.
        internal static int Failed(Exception error)
        {
            try
            {
                if (Interlocked.Increment(ref failures) <= 10)
                    File.AppendAllText(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "NeatWindows", "taskbar", "errors.log"), DateTime.Now + " " + error + "\r\n");
            }
            catch (Exception) { }
            return unchecked((int)0x80004005);
        }
    }
}
