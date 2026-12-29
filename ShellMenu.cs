// The Windows right-click menu of files, with everything other programs add to it, drawn like
// our other menus. Windows draws it itself only if it holds an entry that can't be read.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NeatWindows
{
    class ShellMenu
    {
        [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellFolder
        {
            void a(); void b(); void c(); void d(); void e(); void f(); void g();   // keep the vtable order
            [return: MarshalAs(UnmanagedType.IUnknown)]
            object GetUIObjectOf(IntPtr window, uint count, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] items, ref Guid riid, IntPtr reserved);
        }

        [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IContextMenu
        {
            [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
            [PreserveSig] int InvokeCommand(ref InvokeInfo info);
            [PreserveSig] int GetCommandString(UIntPtr id, uint type, IntPtr reserved, IntPtr text, uint size);
        }

        [ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IContextMenu2
        {
            void a(); void b(); void c();
            [PreserveSig] int HandleMenuMsg(uint message, IntPtr wp, IntPtr lp);
        }

        [ComImport, Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IContextMenu3
        {
            void a(); void b(); void c(); void d();
            [PreserveSig] int HandleMenuMsg2(uint message, IntPtr wp, IntPtr lp, out IntPtr result);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct InvokeInfo   // CMINVOKECOMMANDINFOEX
        {
            public int Size;
            public uint Mask;
            public IntPtr Window, Verb, Parameters, Directory;
            public int Show;
            public uint HotKey;
            public IntPtr Icon, Title, VerbW, ParametersW, DirectoryW, TitleW;
            public int X, Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ItemInfo     // MENUITEMINFOW
        {
            public int Size;
            public uint Mask, Type, State, Id;
            public IntPtr SubMenu, Checked, Unchecked, Data, Text;
            public uint Length;
            public IntPtr Bitmap;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BitmapHeader     // BITMAPINFO, with room for the colour masks
        {
            public int Size, Width, Height;
            public short Planes, BitCount;
            public int Compression, SizeImage, XPerMeter, YPerMeter, ColorsUsed, ColorsImportant, Red, Green, Blue;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMenuItemInfo(IntPtr menu, uint item, bool byPosition, ref ItemInfo info);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint first, uint lines, byte[] pixels, ref BitmapHeader header, uint usage);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHParseDisplayName(string name, IntPtr context, out IntPtr pidl, uint wanted, IntPtr attributes);
        [DllImport("shell32.dll", PreserveSig = false)]
        static extern void SHBindToParent(IntPtr pidl, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object folder, out IntPtr last);
        [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr menu);
        [DllImport("user32.dll")] static extern uint GetMenuItemID(IntPtr menu, int position);
        [DllImport("user32.dll")] static extern bool DeleteMenu(IntPtr menu, uint item, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool InsertMenu(IntPtr menu, uint position, uint flags, UIntPtr id, string text);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool ModifyMenu(IntPtr menu, uint item, uint flags, UIntPtr id, string text);
        [DllImport("user32.dll")] static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr window, IntPtr area);

        const uint First = 1000, Last = 0x7FFF, ByPosition = 0x400, Separator = 0x800;

        // Dialogs such as Properties stay open after the folder closes, so they need another owner.
        static HwndSource owner;

        // Symbols for our own entries and for the Windows commands that come without a picture.
        static readonly Dictionary<string, string> Symbols = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "open", "\uE8E5" }, { "edit", "\uE70F" }, { "print", "\uE749" }, { "cut", "\uE8C6" }, { "copy", "\uE8C8" },
            { "link", "\uE71B" }, { "delete", "\uE74D" }, { "rename", "\uE8AC" }, { "properties", "\uE946" }
        };

        // Our own entries, shown above the Windows ones.
        readonly List<KeyValuePair<string, Action>> extra = new List<KeyValuePair<string, Action>>();
        readonly List<string> extraSymbols = new List<string>();
        public void Add(string symbol, string text, Action action)
        {
            extraSymbols.Add(symbol);
            extra.Add(new KeyValuePair<string, Action>(text, action));
        }
        // Windows commands ("delete", "rename") that we carry out ourselves.
        public readonly Dictionary<string, Action> Instead = new Dictionary<string, Action>(StringComparer.OrdinalIgnoreCase);
        // Windows commands to leave out.
        public readonly HashSet<string> Without = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public string DeleteText;

        IContextMenu menu;
        ContextMenu view;       // our drawing of it
        uint picked;            // what was clicked in it
        bool unreadable;        // it holds an entry that only Windows can draw

        // Shows the menu and carries out the choice. False if Windows has no menu for these files.
        public bool Show(HwndSource window, List<string> files, int x, int y, bool extended)
        {
            // Windows builds a menu for files in one folder. It can take long for network paths, and very long if the server is off.
            if (files.Count == 0 || files.Any(f => f.StartsWith(@"\\") || !Network.Answers(f, 500) || !DesktopFiles.Exists(f))) return false;
            if (files.Select(f => Path.GetDirectoryName(f)).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1) return false;

            var full = new List<IntPtr>();
            IntPtr popup = IntPtr.Zero;
            try
            {
                object folder = null;
                var items = new List<IntPtr>();
                Guid folderId = typeof(IShellFolder).GUID, menuId = typeof(IContextMenu).GUID;
                foreach (string f in files)
                {
                    IntPtr pidl, last;
                    SHParseDisplayName(f, IntPtr.Zero, out pidl, 0, IntPtr.Zero);
                    full.Add(pidl);
                    SHBindToParent(pidl, ref folderId, out folder, out last);
                    items.Add(last);
                }
                menu = (IContextMenu)((IShellFolder)folder).GetUIObjectOf(window.Handle, (uint)items.Count, items.ToArray(), ref menuId, IntPtr.Zero);

                popup = CreatePopupMenu();
                if (menu.QueryContextMenu(popup, 0, First, Last, 0x10u /* CANRENAME */ | (extended ? 0x100u : 0)) < 0) return false;
                Tidy(popup);
                for (int i = 0; i < extra.Count; i++) InsertMenu(popup, (uint)i, ByPosition, new UIntPtr((uint)i + 1), extra[i].Key);
                InsertMenu(popup, (uint)extra.Count, ByPosition | Separator, UIntPtr.Zero, null);

                uint chosen = Track(window, popup);
                if (unreadable) chosen = TrackByWindows(window, popup, x, y);
                if (chosen == 0) return true;
                if (chosen < First) { extra[(int)chosen - 1].Value(); return true; }

                Action own;
                string verb = Verb(chosen);
                if (verb != null && Instead.TryGetValue(verb, out own)) { own(); return true; }
                Invoke(chosen, x, y);
                return true;
            }
            catch (COMException) { return false; }
            catch (InvalidCastException) { return false; }
            catch (IOException) { return false; }
            catch (ArgumentException) { return false; }
            finally
            {
                if (popup != IntPtr.Zero) DestroyMenu(popup);
                foreach (IntPtr p in full) Marshal.FreeCoTaskMem(p);
            }
        }

        // Shows our drawing of the menu until it closes. Returns the chosen entry, 0 for none.
        uint Track(HwndSource window, IntPtr popup)
        {
            picked = 0;
            unreadable = false;
            view = new ContextMenu { Placement = PlacementMode.MousePoint };
            Fill(popup, 0);
            Read(popup, view, true);
            if (unreadable) return 0;

            var frame = new DispatcherFrame();
            // A click is reported just after the menu has closed, so what is queued runs first.
            view.Closed += delegate { view.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false)); };
            // The folder can close while its menu is open.
            EventHandler gone = delegate { view.IsOpen = false; };
            window.Disposed += gone;
            try
            {
                view.IsOpen = true;
                if (view.IsOpen) Dispatcher.PushFrame(frame);
            }
            finally { window.Disposed -= gone; }
            return picked;
        }

        uint TrackByWindows(HwndSource window, IntPtr popup, int x, int y)
        {
            HwndSourceHook hook = Forward;
            window.AddHook(hook);
            try { return TrackPopupMenuEx(popup, 0x100 /* RETURNCMD */ | 2 /* RIGHTBUTTON */, x, y, window.Handle, IntPtr.Zero); }
            finally { window.RemoveHook(hook); }
        }

        // Some menus, such as "Open with" and "Send to", are filled only when they are about to open.
        void Fill(IntPtr popup, int position)
        {
            bool handled = false;
            Forward(IntPtr.Zero, 0x117 /* INITMENUPOPUP */, popup, new IntPtr(position), ref handled);
        }

        // Adds the entries of a Windows menu to ours.
        void Read(IntPtr from, ItemsControl to, bool top)
        {
            IntPtr text = Marshal.AllocCoTaskMem(1024);
            try
            {
                bool line = false;
                for (int i = 0; i < GetMenuItemCount(from); i++)
                {
                    Marshal.WriteInt16(text, 0);
                    var info = new ItemInfo { Mask = 0x1C7 /* STATE, ID, SUBMENU, STRING, BITMAP, FTYPE */, Text = text, Length = 511 };
                    info.Size = Marshal.SizeOf(info);
                    if (!GetMenuItemInfo(from, (uint)i, true, ref info)) continue;
                    if ((info.Type & Separator) != 0) { line = to.Items.Count > 0; continue; }
                    string label = Marshal.PtrToStringUni(text);
                    if (label.Length == 0) { unreadable |= (info.State & 3 /* DISABLED */) == 0; continue; }
                    if (line) to.Items.Add(new Separator());
                    line = false;
                    to.Items.Add(Entry(info, label, i, top));
                }
            }
            finally { Marshal.FreeCoTaskMem(text); }
        }

        MenuItem Entry(ItemInfo info, string label, int position, bool top)
        {
            int tab = label.IndexOf('\t');
            var item = new MenuItem
            {
                Header = Header(tab < 0 ? label : label.Substring(0, tab)),
                InputGestureText = tab < 0 ? "" : label.Substring(tab + 1),
                IsEnabled = (info.State & 3 /* DISABLED */) == 0,
                IsChecked = (info.State & 8 /* CHECKED */) != 0
            };
            if ((info.State & 0x1000 /* DEFAULT */) != 0) item.FontWeight = FontWeights.SemiBold;

            uint id = info.Id;
            string symbol = null;
            // Only our own entries and the top level: some extensions crash when asked for a name.
            if (top && id > 0 && id < First) symbol = extraSymbols[(int)id - 1];
            else if (top && info.SubMenu == IntPtr.Zero && id >= First && id <= Last)
            {
                string verb = Verb(id);
                if (verb != null) Symbols.TryGetValue(verb, out symbol);
            }
            item.Icon = (object)Picture(info.Bitmap) ?? (symbol == null ? null : Menus.Symbol(symbol));

            if (info.SubMenu == IntPtr.Zero)
            {
                item.Click += delegate { picked = id; };
                return item;
            }
            item.Items.Add(new MenuItem { IsEnabled = false });     // makes it a submenu before it is filled
            bool filled = false;
            item.SubmenuOpened += (s, e) =>
            {
                if (filled || e.OriginalSource != item) return;
                filled = true;
                Fill(info.SubMenu, position);
                item.Items.Clear();
                Read(info.SubMenu, item, false);
                if (unreadable) view.IsOpen = false;     // Windows shows the whole menu instead
                else if (item.Items.Count == 0) item.Items.Add(new MenuItem { Header = "Nothing here", IsEnabled = false });
            };
            return item;
        }

        // Windows marks the letter to press with "&", WPF with "_".
        static string Header(string label)
        {
            var header = new StringBuilder();
            for (int i = 0; i < label.Length; i++)
            {
                if (label[i] == '_') header.Append("__");
                else if (label[i] != '&') header.Append(label[i]);
                else if (i + 1 < label.Length && label[i + 1] == '&') { header.Append('&'); i++; }
                else header.Append('_');
            }
            return header.ToString();
        }

        // The pictures have see-through parts, which WPF's own conversion can lose.
        static Image Picture(IntPtr bitmap)
        {
            long symbol = bitmap.ToInt64();
            if (symbol >= -1 && symbol <= 16) return null;     // none, or one that only Windows can draw
            var header = new BitmapHeader { Size = 40 };
            IntPtr dc = GetDC(IntPtr.Zero);
            try
            {
                if (GetDIBits(dc, bitmap, 0, 0, null, ref header, 0) == 0) return null;
                int width = header.Width, height = Math.Abs(header.Height);
                if (width <= 0 || height <= 0 || width > 256 || height > 256) return null;
                header.Height = -height;     // top line first
                header.Planes = 1;
                header.BitCount = 32;
                header.Compression = 0;
                var pixels = new byte[width * height * 4];
                if (GetDIBits(dc, bitmap, 0, (uint)height, pixels, ref header, 0) == 0) return null;
                bool alpha = false;
                for (int i = 3; i < pixels.Length; i += 4) alpha |= pixels[i] != 0;
                var source = BitmapSource.Create(width, height, 96, 96, alpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, pixels, width * 4);
                return new Image { Source = source, MaxWidth = 16, MaxHeight = 16, StretchDirection = StretchDirection.DownOnly };
            }
            finally { ReleaseDC(IntPtr.Zero, dc); }
        }

        void Tidy(IntPtr popup)
        {
            for (int i = GetMenuItemCount(popup) - 1; i >= 0; i--)
            {
                uint id = GetMenuItemID(popup, i);
                string verb = id >= First && id <= Last ? Verb(id) : null;
                if (verb == null) continue;
                if (Without.Contains(verb)) DeleteMenu(popup, (uint)i, ByPosition);
                else if (verb.Equals("delete", StringComparison.OrdinalIgnoreCase) && DeleteText != null)
                    ModifyMenu(popup, (uint)i, ByPosition, new UIntPtr(id), DeleteText);
            }
        }

        // The language-independent name of a command, or null. Some extensions crash on this question.
        [HandleProcessCorruptedStateExceptions]
        string Verb(uint id)
        {
            IntPtr text = Marshal.AllocCoTaskMem(1024);
            try
            {
                Marshal.WriteInt16(text, 0);
                if (menu.GetCommandString(new UIntPtr(id - First), 4 /* GCS_VERBW */, IntPtr.Zero, text, 500) != 0) return null;
                return Marshal.PtrToStringUni(text);
            }
            catch (Exception) { return null; }
            finally { Marshal.FreeCoTaskMem(text); }
        }

        void Invoke(uint id, int x, int y)
        {
            if (owner == null) owner = new HwndSource(new HwndSourceParameters("NeatWindows dialogs") { WindowStyle = 0, Width = 0, Height = 0 });
            var info = new InvokeInfo
            {
                Mask = 0x4000 /* UNICODE */ | 0x20000000 /* PTINVOKE */,
                Window = owner.Handle,
                Verb = new IntPtr(id - First),
                VerbW = new IntPtr(id - First),
                Show = 1,
                X = x,
                Y = y
            };
            info.Size = Marshal.SizeOf(info);
            menu.InvokeCommand(ref info);
        }

        // Submenus such as "Open with" and "Send to" are filled and drawn through these messages.
        IntPtr Forward(IntPtr h, int message, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (message != 0x117 /* INITMENUPOPUP */ && message != 0x2B /* DRAWITEM */ && message != 0x2C /* MEASUREITEM */ && message != 0x120 /* MENUCHAR */)
                return IntPtr.Zero;
            IntPtr result = IntPtr.Zero;
            var three = menu as IContextMenu3;
            if (three != null) handled = three.HandleMenuMsg2((uint)message, wp, lp, out result) == 0;
            else
            {
                var two = menu as IContextMenu2;
                if (two != null) handled = two.HandleMenuMsg((uint)message, wp, lp) == 0;
            }
            return result;
        }
    }
}
