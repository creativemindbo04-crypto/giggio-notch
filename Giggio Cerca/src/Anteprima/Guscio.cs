using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GiggioCerca
{
    // Pezzi di Windows usati dall'Anteprima: miniature, proprieta dei file, file selezionato in Esplora file
    static class Guscio
    {
        // ---------- miniature (le stesse di Esplora file) ----------
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(DIM size, int flags, out IntPtr phbm); }
        [StructLayout(LayoutKind.Sequential)] struct DIM { public int cx, cy; }

        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int n, ref BITMAP b);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint lines, byte[] bits, ref BITMAPINFO bmi, uint usage);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFO
        {
            public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage;
            public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public uint[] colori;
        }

        // lato = misura massima; soloMiniatura = niente icona se Windows non ha una miniatura vera
        public static BitmapSource Miniatura(string percorso, int lato, bool soloMiniatura = false)
        {
            object o = null;
            try
            {
                SHCreateItemFromParsingName(percorso, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out o);
                var f = (IShellItemImageFactory)o;
                if (f.GetImage(new DIM { cx = lato, cy = lato }, soloMiniatura ? 0x8 : 0x0, out IntPtr hb) != 0 || hb == IntPtr.Zero) return null;
                try { return DaHbitmap(hb); } finally { DeleteObject(hb); }
            }
            catch { return null; }
            finally { if (o != null) Marshal.ReleaseComObject(o); }
        }

        static BitmapSource DaHbitmap(IntPtr hb)
        {
            var bm = new BITMAP();
            if (GetObject(hb, Marshal.SizeOf<BITMAP>(), ref bm) == 0 || bm.bmWidth <= 0 || bm.bmHeight == 0) return null;
            int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
            var bmi = new BITMAPINFO { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32, colori = new uint[256] };
            var pix = new byte[w * h * 4];
            var dc = GetDC(IntPtr.Zero);
            try { if (GetDIBits(dc, hb, 0, (uint)h, pix, ref bmi, 0) == 0) return null; }
            finally { ReleaseDC(IntPtr.Zero, dc); }
            bool alfa = false;
            for (int i = 3; i < pix.Length; i += 4) if (pix[i] != 0) { alfa = true; break; }
            var bs = BitmapSource.Create(w, h, 96, 96, alfa ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, pix, w * 4);
            bs.Freeze();
            return bs;
        }

        // ---------- proprieta (titolo, artista, durata, misure del video) ----------
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr pbc, int flags, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore ps);
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint c);
            [PreserveSig] int GetAt(uint i, out CHIAVE k);
            [PreserveSig] int GetValue(ref CHIAVE k, out VALORE v);
        }
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct CHIAVE { public Guid fmtid; public uint pid; }
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        struct VALORE { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr p; [FieldOffset(8)] public ulong u64; [FieldOffset(8)] public uint u32; [FieldOffset(16)] public IntPtr p2; }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref VALORE v);

        public sealed class Proprieta { public string Titolo, Artista, Album; public TimeSpan Durata; public int Larghezza, Altezza; }

        static readonly Guid FMT_TITOLO = new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9");
        static readonly Guid FMT_MUSICA = new Guid("56A3372E-CE9C-11D2-9F0E-006097C686F6");
        static readonly Guid FMT_MEDIA = new Guid("64440490-4C8B-11D1-8B70-080036B11A03");
        static readonly Guid FMT_VIDEO = new Guid("64440491-4C8B-11D1-8B70-080036B11A03");

        public static Proprieta LeggiProprieta(string percorso)
        {
            var r = new Proprieta();
            IPropertyStore ps = null;
            try
            {
                if (SHGetPropertyStoreFromParsingName(percorso, IntPtr.Zero, 0, typeof(IPropertyStore).GUID, out ps) != 0 || ps == null) return r;
                r.Titolo = Testo(ps, FMT_TITOLO, 2);
                r.Artista = Testo(ps, FMT_MUSICA, 2);
                r.Album = Testo(ps, FMT_MUSICA, 4);
                r.Durata = TimeSpan.FromTicks((long)Numero(ps, FMT_MEDIA, 3));
                r.Larghezza = (int)Numero(ps, FMT_VIDEO, 3);
                r.Altezza = (int)Numero(ps, FMT_VIDEO, 4);
            }
            catch { }
            finally { if (ps != null) Marshal.ReleaseComObject(ps); }
            return r;
        }

        static string Testo(IPropertyStore ps, Guid fmt, uint pid)
        {
            var k = new CHIAVE { fmtid = fmt, pid = pid };
            if (ps.GetValue(ref k, out VALORE v) != 0) return null;
            try
            {
                if (v.vt == 31 || v.vt == 8) return Marshal.PtrToStringUni(v.p);                 // VT_LPWSTR, VT_BSTR
                if (v.vt == (0x1000 | 31) && v.u32 > 0)                                          // vettore di testi
                {
                    var parti = new string[Math.Min(v.u32, 8u)];
                    for (int i = 0; i < parti.Length; i++) parti[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(v.p2, i * IntPtr.Size));
                    return string.Join(", ", parti);
                }
                return null;
            }
            finally { PropVariantClear(ref v); }
        }

        static ulong Numero(IPropertyStore ps, Guid fmt, uint pid)
        {
            var k = new CHIAVE { fmtid = fmt, pid = pid };
            if (ps.GetValue(ref k, out VALORE v) != 0) return 0;
            try
            {
                switch (v.vt) { case 21: case 20: return v.u64; case 19: case 3: return v.u32; default: return 0; }
            }
            finally { PropVariantClear(ref v); }
        }

        // ---------- rotazione dei video (iPhone: verticali salvati orizzontali + matrice di rotazione) ----------
        // legge la matrice del primo tkhd video nei box MP4/MOV; 0, 90, 180 o 270
        public static int RotazioneVideo(string percorso)
        {
            try
            {
                using (var fs = new FileStream(percorso, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long pos = 0, fine = fs.Length;
                    var h = new byte[16];
                    while (pos + 8 <= fine)
                    {
                        fs.Position = pos;
                        if (fs.Read(h, 0, 8) < 8) return 0;
                        long dim = BE32(h, 0); string tipo = Encoding.ASCII.GetString(h, 4, 4); int testa = 8;
                        if (dim == 1) { if (fs.Read(h, 8, 8) < 8) return 0; dim = (long)BE64(h, 8); testa = 16; }
                        else if (dim == 0) dim = fine - pos;
                        if (dim < testa) return 0;
                        if (tipo == "moov")
                        {
                            if (dim > 64L << 20) return 0;
                            var moov = new byte[dim - testa];
                            int letti = 0, n;
                            while (letti < moov.Length && (n = fs.Read(moov, letti, moov.Length - letti)) > 0) letti += n;
                            return DaMoov(moov);
                        }
                        pos += dim;
                    }
                }
            }
            catch { }
            return 0;
        }

        static int DaMoov(byte[] m)
        {
            foreach (var (ts, tl) in Box(m, 0, m.Length, "trak"))
            {
                int tk = -1, tkl = 0; bool video = false;
                foreach (var (s, l) in Box(m, ts, tl, "tkhd")) { tk = s; tkl = l; }
                foreach (var (ms, ml) in Box(m, ts, tl, "mdia"))
                    foreach (var (hs, hl) in Box(m, ms, ml, "hdlr"))
                        if (hl >= 12 && Encoding.ASCII.GetString(m, hs + 8, 4) == "vide") video = true;
                if (!video || tk < 0) continue;
                int ver = m[tk];
                int mat = tk + 4 + (ver == 1 ? 32 : 20) + 16;
                if (mat + 20 > tk + tkl) return 0;
                int a = BE32s(m, mat), b = BE32s(m, mat + 4), c = BE32s(m, mat + 12), d = BE32s(m, mat + 16);
                if (a == 0 && b > 0 && c < 0) return 90;
                if (a == 0 && b < 0 && c > 0) return 270;
                if (a < 0 && d < 0) return 180;
                return 0;
            }
            return 0;
        }

        // figli diretti di un tipo dato: (inizio del contenuto, lunghezza)
        static System.Collections.Generic.IEnumerable<(int, int)> Box(byte[] m, int inizio, int lunghezza, string tipo)
        {
            int p = inizio, fine = inizio + lunghezza;
            while (p + 8 <= fine)
            {
                long dim = BE32(m, p); int testa = 8;
                if (dim == 1 && p + 16 <= fine) { dim = (long)BE64(m, p + 8); testa = 16; }
                else if (dim == 0) dim = fine - p;
                if (dim < testa || p + dim > fine) yield break;
                if (Encoding.ASCII.GetString(m, p + 4, 4) == tipo) yield return (p + testa, (int)dim - testa);
                p += (int)dim;
            }
        }
        static uint BE32(byte[] b, int i) => (uint)(b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3]);
        static int BE32s(byte[] b, int i) => (int)BE32(b, i);
        static ulong BE64(byte[] b, int i) => (ulong)BE32(b, i) << 32 | BE32(b, i + 4);

        // ---------- file selezionato in Esplora file / sul desktop ----------
        [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        interface IShellWindows
        {
            [PreserveSig] int get_Count(out int c);
            [PreserveSig] int Item(object index, [MarshalAs(UnmanagedType.IDispatch)] out object finestra);
            void _NewEnum(); void Register(); void RegisterPending(); void Revoke(); void OnNavigate(); void OnActivated();
            [PreserveSig] int FindWindowSW([In] ref object loc, [In] ref object radice, int classe, out int hwnd, int opzioni, [MarshalAs(UnmanagedType.IDispatch)] out object risultato);
        }
        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IServizi { [PreserveSig] int QueryService([In] ref Guid sid, [In] ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellBrowser { [PreserveSig] int GetWindow(out IntPtr h); }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr padre, IntPtr dopo, string classe, string titolo);
        static IShellWindows finestreShell;
        static Guid SID_TopLevelBrowser = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
        static Guid IID_ShellBrowser = new Guid("000214E2-0000-0000-C000-000000000046");

        // finestra = CabinetWClass (Esplora file) oppure Progman/WorkerW (desktop). Restituisce il file col focus.
        public static string FileSelezionato(IntPtr finestra, bool desktop)
        {
            for (int tentativo = 0; tentativo < 2; tentativo++)
            {
                try
                {
                    if (finestreShell == null) finestreShell = (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")));
                    if (desktop)
                    {
                        object loc = 0, radice = null;   // CSIDL_DESKTOP; SWC_DESKTOP = 8, SWFO_NEEDDISPATCH = 1
                        if (finestreShell.FindWindowSW(ref loc, ref radice, 8, out _, 1, out object d) != 0 || d == null) return null;
                        return DalDocumento(((dynamic)d).Document);
                    }
                    // Windows 11 ha le schede: la scheda attiva e la prima ShellTabWindowClass (in cima)
                    IntPtr scheda = FindWindowEx(finestra, IntPtr.Zero, "ShellTabWindowClass", null);
                    finestreShell.get_Count(out int n);
                    for (int i = 0; i < n; i++)
                    {
                        if (finestreShell.Item(i, out object w) != 0 || w == null) continue;
                        try
                        {
                            long hw = Convert.ToInt64(((dynamic)w).HWND);
                            if (hw != finestra.ToInt64()) continue;
                            if (scheda != IntPtr.Zero && w is IServizi sp && sp.QueryService(ref SID_TopLevelBrowser, ref IID_ShellBrowser, out object b) == 0 && b != null)
                            {
                                try { if (((IShellBrowser)b).GetWindow(out IntPtr t) == 0 && t != scheda) continue; }
                                finally { Marshal.ReleaseComObject(b); }
                            }
                            return DalDocumento(((dynamic)w).Document);
                        }
                        finally { Marshal.ReleaseComObject(w); }
                    }
                    return null;
                }
                catch
                {
                    try { if (finestreShell != null) Marshal.ReleaseComObject(finestreShell); } catch { }
                    finestreShell = null;
                }
            }
            return null;
        }

        static string DalDocumento(dynamic doc)
        {
            if (doc == null) return null;
            dynamic it = null;
            try { it = doc.FocusedItem; } catch { }
            if (it == null)
            {
                try { dynamic sel = doc.SelectedItems(); if (sel != null && sel.Count > 0) it = sel.Item(0); } catch { }
            }
            if (it == null) return null;
            string p = it.Path;
            return string.IsNullOrEmpty(p) || p.StartsWith("::") ? null : p;
        }
    }
}
