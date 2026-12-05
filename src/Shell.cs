using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CrystalUI
{
    internal static class Shell
    {
        // pins we create ourselves get their name from the current language, not from the config
        public static string NameOf(Pin p)
        {
            if (string.Equals(p.Aumid, "Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase)) return Lang.T("Explorador de Arquivos", "File Explorer");
            if (p.Aumid != null && p.Aumid.StartsWith("windows.immersivecontrolpanel_", StringComparison.OrdinalIgnoreCase)) return Lang.T("Configurações", "Settings");
            return p.Name;
        }

        // shortcuts
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLinkCo { }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr fd, uint flags);
            void GetIDList(out IntPtr pidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int cmd);
            void SetShowCmd(int cmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int cch, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr hwnd, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }

        [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPersistFile
        {
            void GetClassID(out Guid id);
            [PreserveSig] int IsDirty();
            void Load([MarshalAs(UnmanagedType.LPWStr)] string file, int mode);
            void Save([MarshalAs(UnmanagedType.LPWStr)] string file, bool remember);
            void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string file);
            void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string file);
        }

        static readonly Guid PKEY_AppUserModel = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

        public static Pin PinFromShortcut(string lnk)
        {
            var pin = new Pin { Path = lnk, Name = System.IO.Path.GetFileNameWithoutExtension(lnk) };
            object link = null;
            try
            {
                link = new ShellLinkCo();
                ((IPersistFile)link).Load(lnk, 0);
                var sl = (IShellLinkW)link;
                var sb = new StringBuilder(1024);
                sl.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
                pin.Target = Environment.ExpandEnvironmentVariables(sb.ToString());
                sb.Clear();
                sl.GetArguments(sb, sb.Capacity);
                pin.Args = sb.ToString();
                var store = link as Native.IPropertyStore;
                if (store != null)
                {
                    var key = new Native.PROPERTYKEY(PKEY_AppUserModel, 5);
                    Native.PROPVARIANT pv;
                    if (store.GetValue(ref key, out pv) == 0)
                    {
                        if (pv.vt == 31) pin.Aumid = Marshal.PtrToStringUni(pv.p);
                        Native.PropVariantClear(ref pv);
                    }
                }
            }
            catch (Exception ex) { Log.Write("lnk " + lnk + ": " + ex.Message); }
            finally { if (link != null) Marshal.ReleaseComObject(link); }
            if (string.IsNullOrEmpty(pin.Aumid)) pin.Aumid = null;
            return pin;
        }

        public static List<Pin> ImportTaskbarPins()
        {
            var list = new List<Pin>();
            try
            {
                var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
                if (Directory.Exists(dir))
                    foreach (var f in Directory.GetFiles(dir, "*.lnk"))
                    {
                        var p = PinFromShortcut(f);
                        if (!string.IsNullOrEmpty(p.Target) || p.Aumid != null) list.Add(p);
                    }
            }
            catch (Exception ex) { Log.Write("import pins: " + ex.Message); }
            // File Explorer first, like Windows.
            list.Sort((a, b) =>
            {
                bool ea = IsExplorer(a), eb = IsExplorer(b);
                if (ea != eb) return ea ? -1 : 1;
                return 0;
            });
            if (!list.Exists(IsExplorer))
            {
                var exp = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                list.Insert(0, new Pin { Name = Lang.T("Explorador de Arquivos", "File Explorer"), Path = exp, Target = exp, Aumid = "Microsoft.Windows.Explorer" });
            }
            return list;
        }

        static bool IsExplorer(Pin p)
        {
            return p.Target != null && p.Target.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase);
        }

        // known folders (tray registry paths start with a folder GUID)
        public static string ExpandKnownFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || path[0] != '{') return path;
            int end = path.IndexOf('}');
            if (end < 0) return path;
            Guid id;
            if (!Guid.TryParse(path.Substring(0, end + 1), out id)) return path;
            IntPtr p;
            if (Native.SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out p) != 0) return path;
            string folder = Marshal.PtrToStringUni(p);
            Native.CoTaskMemFree(p);
            return folder + path.Substring(end + 1);
        }

        // icons
        static readonly Dictionary<string, ImageSource> cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        public static ImageSource Icon(string parsingName, int size)
        {
            if (string.IsNullOrEmpty(parsingName)) return null;
            string key = parsingName + "|" + size;
            ImageSource img;
            lock (cache) if (cache.TryGetValue(key, out img)) return img;
            img = LoadShellImage(parsingName, size); // also called from the start menu's catalog thread
            lock (cache) cache[key] = img;
            return img;
        }

        static ImageSource LoadShellImage(string name, int size)
        {
            Native.IShellItemImageFactory factory = null;
            IntPtr hbm = IntPtr.Zero;
            try
            {
                var iid = typeof(Native.IShellItemImageFactory).GUID;
                if (Native.SHCreateItemFromParsingName(name, IntPtr.Zero, ref iid, out factory) != 0 || factory == null) return null;
                // ICONONLY without BIGGERSIZEOK: windows downscales from the 256px frame
                // instead of giving us a tiny one to stretch
                if (factory.GetImage(new Native.SIZE { cx = size, cy = size }, 0x4, out hbm) != 0 || hbm == IntPtr.Zero) return null;
                return FromHBitmap(hbm);
            }
            catch { return null; }
            finally
            {
                if (hbm != IntPtr.Zero) Native.DeleteObject(hbm);
                if (factory != null) Marshal.ReleaseComObject(factory);
            }
        }

        static BitmapSource FromHBitmap(IntPtr hbm)
        {
            var bmp = new Native.BITMAP();
            if (Native.GetObject(hbm, Marshal.SizeOf(typeof(Native.BITMAP)), ref bmp) == 0) return null;
            int w = bmp.bmWidth, h = Math.Abs(bmp.bmHeight);
            var bi = new Native.BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER)),
                biWidth = w,
                biHeight = -h, // top-down
                biPlanes = 1,
                biBitCount = 32,
            };
            var bits = new byte[w * h * 4];
            IntPtr dc = Native.GetDC(IntPtr.Zero);
            try { if (Native.GetDIBits(dc, hbm, 0, (uint)h, bits, ref bi, 0) == 0) return null; }
            finally { Native.ReleaseDC(IntPtr.Zero, dc); }
            // some icons come back with straight alpha, some premultiplied.
            // treating straight as premultiplied = white fringes
            bool anyAlpha = false, straight = false;
            for (int i = 0; i < bits.Length; i += 4)
            {
                byte a = bits[i + 3];
                if (a != 0) anyAlpha = true;
                if (bits[i] > a || bits[i + 1] > a || bits[i + 2] > a) { straight = true; if (anyAlpha) break; }
            }
            if (!anyAlpha) for (int i = 3; i < bits.Length; i += 4) bits[i] = 255; // legacy icon without alpha
            var format = !anyAlpha || straight ? PixelFormats.Bgra32 : PixelFormats.Pbgra32;
            var src = BitmapSource.Create(w, h, 96, 96, format, null, bits, w * 4);
            src.Freeze();
            return src;
        }

        public static ImageSource WindowIcon(IntPtr hwnd)
        {
            try
            {
                IntPtr icon;
                Native.SendMessageTimeout(hwnd, Native.WM_GETICON, new IntPtr(1), IntPtr.Zero, Native.SMTO_ABORTIFHUNG, 100, out icon);
                if (icon == IntPtr.Zero) Native.SendMessageTimeout(hwnd, Native.WM_GETICON, new IntPtr(2), IntPtr.Zero, Native.SMTO_ABORTIFHUNG, 100, out icon);
                if (icon == IntPtr.Zero) icon = Native.GetClassLongPtr(hwnd, Native.GCLP_HICON);
                if (icon == IntPtr.Zero) return null;
                var src = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            catch { return null; }
        }

        // launching
        public static bool Launch(Pin pin, bool admin = false)
        {
            try
            {
                if (!string.IsNullOrEmpty(pin.Path) && (File.Exists(pin.Path) || pin.Path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)))
                {
                    var psi = new ProcessStartInfo(pin.Path) { UseShellExecute = true };
                    if (!string.IsNullOrEmpty(pin.Args) && !pin.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) psi.Arguments = pin.Args;
                    if (File.Exists(pin.Path) && !pin.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                        psi.WorkingDirectory = System.IO.Path.GetDirectoryName(pin.Path);
                    if (admin) psi.Verb = "runas";
                    Process.Start(psi);
                    return true;
                }
                if (!string.IsNullOrEmpty(pin.Aumid))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + pin.Aumid) { UseShellExecute = true });
                    return true;
                }
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { return false; } // UAC cancelled
            catch (Exception ex) { Log.Write("launch " + pin.Path + ": " + ex.Message); }
            return false;
        }

        public static void Run(string file, string args = null)
        {
            try { Process.Start(new ProcessStartInfo(file, args ?? "") { UseShellExecute = true }); }
            catch (Exception ex) { Log.Write("run " + file + ": " + ex.Message); }
        }
    }
}
