using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace GiggioCerca
{
    // Ospita il gestore di anteprima di Windows (IPreviewHandler), lo stesso del riquadro di anteprima di Esplora file:
    // serve per Word, Excel, PowerPoint e tutto quello che ha un'anteprima registrata.
    sealed class Ospite : HwndHost
    {
        [ComImport, Guid("8895b1c6-b41f-4c1c-a562-0d564250836f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPreviewHandler
        {
            [PreserveSig] int SetWindow(IntPtr hwnd, ref RETT r);
            [PreserveSig] int SetRect(ref RETT r);
            [PreserveSig] int DoPreview();
            [PreserveSig] int Unload();
        }
        [ComImport, Guid("b7d14566-0509-4cce-a71f-0a554233bd9b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IInitializeWithFile { [PreserveSig] int Initialize([MarshalAs(UnmanagedType.LPWStr)] string path, uint mode); }
        [ComImport, Guid("7f73be3f-fb79-493c-a6c7-7ee14e245841"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IInitializeWithItem { [PreserveSig] int Initialize(IntPtr item, uint mode); }
        [ComImport, Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IInitializeWithStream { [PreserveSig] int Initialize(IntPtr stream, uint mode); }
        [ComImport, Guid("196bf9a5-b346-4ef0-aa1e-5dcdb76768b1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPreviewHandlerVisuals { [PreserveSig] int SetBackgroundColor(uint c); [PreserveSig] int SetFont(IntPtr lf); [PreserveSig] int SetTextColor(uint c); }
        [StructLayout(LayoutKind.Sequential)] struct RETT { public int L, T, R, B; }

        [DllImport("ole32.dll")] static extern int CoCreateInstance([In] ref Guid clsid, IntPtr outer, uint ctx, [In] ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int AssocQueryString(int flags, int str, string assoc, string extra, StringBuilder outStr, ref uint n);
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int SHCreateStreamOnFileEx(string file, uint mode, uint attr, bool create, IntPtr template, out IntPtr stream);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppv);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string cls, string nome, int stile, int x, int y, int w, int h, IntPtr padre, IntPtr menu, IntPtr inst, IntPtr par);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RETT r);

        static readonly Guid IID_Sconosciuto = new Guid("00000000-0000-0000-C000-000000000046");
        static readonly Guid IID_ShellItem = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");

        // il gestore registrato per questa estensione (vuoto se non c'e)
        public static Guid GestoreDi(string percorso)
        {
            string ext = Path.GetExtension(percorso);
            if (string.IsNullOrEmpty(ext)) return Guid.Empty;
            var sb = new StringBuilder(64); uint n = 64;
            // ASSOCF_INIT_DEFAULTTOSTAR = 4, ASSOCSTR_SHELLEXTENSION = 16
            if (AssocQueryString(4, 16, ext, "{8895b1c6-b41f-4c1c-a562-0d564250836f}", sb, ref n) != 0) return Guid.Empty;
            return Guid.TryParse(sb.ToString(), out var g) ? g : Guid.Empty;
        }

        readonly string file;
        readonly Guid clsid;
        IntPtr finestra;
        object gestore;
        public string Errore;

        public Ospite(string file, Guid clsid) { this.file = file; this.clsid = clsid; }

        protected override HandleRef BuildWindowCore(HandleRef padre)
        {
            // WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN | WS_CLIPSIBLINGS
            finestra = CreateWindowEx(0, "Static", "", 0x40000000 | 0x10000000 | 0x02000000 | 0x04000000, 0, 0, 100, 100, padre.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            return new HandleRef(this, finestra);
        }

        protected override void DestroyWindowCore(HandleRef h) { Scarica(); DestroyWindow(h.Handle); }

        // da chiamare quando la finestra e gia a schermo
        public bool Carica()
        {
            try
            {
                var c = clsid; var iid = IID_Sconosciuto;
                // fuori processo (prevhost.exe, come fa Esplora file); se non si puo, dentro
                if (CoCreateInstance(ref c, IntPtr.Zero, 4, ref iid, out gestore) != 0 || gestore == null)
                    if (CoCreateInstance(ref c, IntPtr.Zero, 1, ref iid, out gestore) != 0 || gestore == null) { Errore = "il gestore di anteprima non parte"; return false; }

                int hr = -1;
                if (gestore is IInitializeWithFile iwf) hr = iwf.Initialize(file, 0);
                if (hr != 0 && gestore is IInitializeWithItem iwi && SHCreateItemFromParsingName(file, IntPtr.Zero, IID_ShellItem, out IntPtr item) == 0)
                {
                    try { hr = iwi.Initialize(item, 0); } finally { Marshal.Release(item); }
                }
                if (hr != 0 && gestore is IInitializeWithStream iws && SHCreateStreamOnFileEx(file, 0x40, 0, false, IntPtr.Zero, out IntPtr st) == 0)
                {
                    try { hr = iws.Initialize(st, 0); } finally { Marshal.Release(st); }
                }
                if (hr != 0) { Errore = "il gestore di anteprima non accetta il file"; return false; }

                if (gestore is IPreviewHandlerVisuals vis) { vis.SetBackgroundColor(0x001B1616); vis.SetTextColor(0x00F1ECEC); }
                var ph = (IPreviewHandler)gestore;
                GetClientRect(finestra, out RETT r);
                ph.SetWindow(finestra, ref r);
                hr = ph.DoPreview();
                if (hr != 0) { Errore = "anteprima non riuscita (" + hr.ToString("X8") + ")"; return false; }
                return true;
            }
            catch (Exception e) { Errore = e.Message; return false; }
        }

        protected override void OnWindowPositionChanged(Rect r)
        {
            base.OnWindowPositionChanged(r);
            if (gestore is IPreviewHandler ph && GetClientRect(finestra, out RETT c)) { try { ph.SetRect(ref c); } catch { } }
        }

        public void Scarica()
        {
            var g = gestore; gestore = null;
            if (g == null) return;
            try { ((IPreviewHandler)g).Unload(); } catch { }
            try { Marshal.FinalReleaseComObject(g); } catch { }
        }
    }
}
