// The real Windows right-click menu of files, with everything other programs add to it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;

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

        // Our own entries, shown above the Windows ones.
        public readonly List<KeyValuePair<string, Action>> Extra = new List<KeyValuePair<string, Action>>();
        // Windows commands ("delete", "rename") that we carry out ourselves.
        public readonly Dictionary<string, Action> Instead = new Dictionary<string, Action>(StringComparer.OrdinalIgnoreCase);
        // Windows commands to leave out.
        public readonly HashSet<string> Without = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public string DeleteText;

        IContextMenu menu;

        // Shows the menu and carries out the choice. False if Windows has no menu for these files.
        public bool Show(HwndSource window, List<string> files, int x, int y, bool extended)
        {
            // Windows builds a menu for files in one folder. Network paths could block.
            if (files.Count == 0 || files.Any(f => f.StartsWith(@"\\") || !DesktopFiles.Exists(f))) return false;
            if (files.Select(f => Path.GetDirectoryName(f)).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1) return false;

            var full = new List<IntPtr>();
            IntPtr popup = IntPtr.Zero;
            HwndSourceHook hook = Forward;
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
                for (int i = 0; i < Extra.Count; i++) InsertMenu(popup, (uint)i, ByPosition, new UIntPtr((uint)i + 1), Extra[i].Key);
                InsertMenu(popup, (uint)Extra.Count, ByPosition | Separator, UIntPtr.Zero, null);

                window.AddHook(hook);
                uint chosen;
                try { chosen = TrackPopupMenuEx(popup, 0x100 /* RETURNCMD */ | 2 /* RIGHTBUTTON */, x, y, window.Handle, IntPtr.Zero); }
                finally { window.RemoveHook(hook); }
                if (chosen == 0) return true;
                if (chosen < First) { Extra[(int)chosen - 1].Value(); return true; }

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
