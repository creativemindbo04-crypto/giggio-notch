using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GiggioCerca
{
    // Icone di Windows, tenute in memoria per estensione (e per percorso solo per exe, lnk, ico)
    static class Icone
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEINFO
        {
            public IntPtr hIcon; public int iIcon; public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(string path, uint attr, ref SHFILEINFO info, uint size, uint flags);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        const uint SHGFI_ICON = 0x100, SHGFI_SMALLICON = 0x1, SHGFI_LARGEICON = 0x0, SHGFI_USEFILEATTRIBUTES = 0x10, SHGFI_TYPENAME = 0x400;

        static readonly Dictionary<string, ImageSource> perEstensione = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, ImageSource> perPercorso = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> proprie = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".ico", ".url", ".appref-ms", ".cpl", ".msc" };

        public static ImageSource Di(Riga r, bool grande = false)
        {
            if (r.Cartella) return Prendi(perEstensione, grande ? "<cartella-g>" : "<cartella>", "cartella", 0x10, true, grande);
            string ext = Path.GetExtension(r.Percorso);
            if (proprie.Contains(ext))
            {
                if (perPercorso.Count > 3000) perPercorso.Clear();
                return Prendi(perPercorso, r.Percorso + (grande ? "|g" : ""), r.Percorso, 0x80, false, grande)
                       ?? Prendi(perEstensione, ext + (grande ? "|g" : ""), "x" + ext, 0x80, true, grande);
            }
            return Prendi(perEstensione, (ext.Length == 0 ? "<file>" : ext) + (grande ? "|g" : ""), "x" + ext, 0x80, true, grande);
        }

        static ImageSource Prendi(Dictionary<string, ImageSource> cache, string chiave, string percorso, uint attr, bool finto, bool grande)
        {
            if (cache.TryGetValue(chiave, out var img)) return img;
            var info = new SHFILEINFO();
            uint flags = SHGFI_ICON | (grande ? SHGFI_LARGEICON : SHGFI_SMALLICON) | (finto ? SHGFI_USEFILEATTRIBUTES : 0);
            SHGetFileInfo(percorso, attr, ref info, (uint)Marshal.SizeOf(info), flags);
            if (info.hIcon == IntPtr.Zero) { cache[chiave] = null; return null; }
            try
            {
                var bs = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bs.Freeze();
                cache[chiave] = bs;
                return bs;
            }
            finally { DestroyIcon(info.hIcon); }
        }

        public static string Tipo(string percorso, bool cartella)
        {
            var info = new SHFILEINFO();
            SHGetFileInfo(cartella ? "cartella" : "x" + Path.GetExtension(percorso), cartella ? 0x10u : 0x80u, ref info, (uint)Marshal.SizeOf(info), SHGFI_TYPENAME | SHGFI_USEFILEATTRIBUTES);
            return info.szTypeName;
        }
    }
}
