using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace GiggioCerca
{
    // Decide quando aprire, cambiare e chiudere l'anteprima.
    static class Anteprime
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint filo, ref INFOFILO info);
        [StructLayout(LayoutKind.Sequential)] struct RETT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)]
        struct INFOFILO { public int cbSize; public uint flags; public IntPtr attiva, fuoco, cattura, menu, spostamento, cursore; public RETT caret; }

        static Vista vista;
        static DispatcherTimer controllo, ritardo;
        static Action<string> diario = _ => { };

        public static bool Aperta => vista != null && vista.IsVisible;
        public static bool DaCerca => Aperta && vista.Origine != IntPtr.Zero && vista.Origine == Aggancio.Popup;
        public static Vista Finestra => vista;

        public static void Avvia(Dispatcher ui, IntPtr popup, bool accesa, Action<string> d)
        {
            diario = d ?? diario;
            Crea();
            Aggancio.Vista = vista.Hwnd;
            Aggancio.Popup = popup;
            Aggancio.Acceso = accesa;
            Aggancio.Tasto = Tasto;
            Aggancio.Avvia(ui);
        }

        // solo la finestra, senza aggancio (per le prove)
        public static Vista Crea()
        {
            if (vista != null) return vista;
            vista = new Vista { Diario = diario };
            vista.Left = -30000; vista.Show(); vista.Hide();   // crea la finestra subito: la prima anteprima parte piu in fretta
            controllo = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (s, e) => Controlla(), vista.Dispatcher);
            controllo.Stop();
            ritardo = new DispatcherTimer(TimeSpan.FromMilliseconds(90), DispatcherPriority.Input, (s, e) => { ritardo.Stop(); Segui(); }, vista.Dispatcher);
            ritardo.Stop();
            return vista;
        }

        public static void Imposta(bool accesa)
        {
            Aggancio.Acceso = accesa;
            Aggancio.Rivaluta();
            if (!accesa && Aperta && !DaCerca) Chiudi();
        }

        public static void Chiudi()
        {
            controllo?.Stop(); ritardo?.Stop();
            vista?.Chiudi();
        }

        static void Mostra(string file, IntPtr origine)
        {
            vista.MostraFile(file, origine);
            controllo.Start();
        }

        // Spazio sulla lista della finestrella di Cerca
        public static void MostraDaCerca(string file)
        {
            if (Aperta && string.Equals(vista.File, file, StringComparison.OrdinalIgnoreCase)) { Chiudi(); return; }
            Mostra(file, Aggancio.Popup);
        }

        // nella finestrella ho cambiato riga con le frecce
        public static void CambiaDaCerca(string file)
        {
            if (DaCerca && !string.Equals(vista.File, file, StringComparison.OrdinalIgnoreCase)) Mostra(file, Aggancio.Popup);
        }

        // Spazio sulla lista di ricerca del notch: origine = finestra del notch (sempre visibile, quindi la chiude il notch)
        static IntPtr notch;
        public static bool DaNotch => Aperta && notch != IntPtr.Zero && vista.Origine == notch;
        public static void MostraDaNotch(string file, IntPtr finestraNotch)
        {
            notch = finestraNotch;
            if (Aperta && string.Equals(vista.File, file, StringComparison.OrdinalIgnoreCase)) { Chiudi(); return; }
            Mostra(file, notch);
        }
        public static void CambiaDaNotch(string file, IntPtr finestraNotch)
        {
            if (finestraNotch == notch && DaNotch && !string.Equals(vista.File, file, StringComparison.OrdinalIgnoreCase)) Mostra(file, notch);
        }

        static bool Desktop(IntPtr h) { var c = Aggancio.Classe(h); return c == "Progman" || c == "WorkerW"; }
        static bool Esplora(IntPtr h) { var c = Aggancio.Classe(h); return c == "CabinetWClass" || c == "Progman" || c == "WorkerW"; }

        // il focus e sulla lista dei file (non mentre rinomino, nella barra dell'indirizzo, nella ricerca, in un menu)
        public static bool FuocoSuLista(IntPtr finestra)
        {
            uint filo = GetWindowThreadProcessId(finestra, out _);
            var info = new INFOFILO { cbSize = Marshal.SizeOf<INFOFILO>() };
            if (!GetGUIThreadInfo(filo, ref info) || info.fuoco == IntPtr.Zero) return false;
            if ((info.flags & (0x4 | 0x8 | 0x10)) != 0) return false;   // un menu aperto
            var c = Aggancio.Classe(info.fuoco);
            if (c != "DirectUIHWND" && c != "SysListView32") return false;
            return Aggancio.Classe(GetParent(info.fuoco)) == "SHELLDLL_DefView";
        }

        static void Tasto(int vk, IntPtr fg, bool scrivendo)
        {
            if (vista == null) return;
            // dentro l'anteprima (per esempio dopo un clic sul video)
            if (fg == vista.Hwnd)
            {
                if (vk == 0x20 || vk == 0x1B) Chiudi();
                else if (vk == 0x0D) vista.ApriFile();
                return;
            }
            if (fg == Aggancio.Popup) return;          // la finestrella di Cerca gestisce i suoi tasti
            if (!Aggancio.Acceso || !Esplora(fg)) return;
            bool mia = Aperta && vista.Origine == fg;
            switch (vk)
            {
                case 0x20:
                    if (scrivendo || !FuocoSuLista(fg)) return;
                    if (mia) { Chiudi(); return; }
                    var f = Guscio.FileSelezionato(fg, Desktop(fg));
                    if (f != null) Mostra(f, fg);
                    break;
                case 0x1B:
                    if (mia) Chiudi();
                    break;
                case 0x0D:
                    // Invio lo apre gia Esplora file: l'anteprima si chiude e basta
                    if (mia && FuocoSuLista(fg)) Chiudi();
                    break;
                default:
                    // frecce, Inizio, Fine, Pagina su/giu: l'anteprima passa al nuovo file
                    if (mia) { ritardo.Stop(); ritardo.Start(); }
                    break;
            }
        }

        static void Segui()
        {
            if (!Aperta || vista.Origine == IntPtr.Zero || vista.Origine == Aggancio.Popup) return;
            var o = vista.Origine;
            if (GetForegroundWindow() != o || !FuocoSuLista(o)) return;
            var f = Guscio.FileSelezionato(o, Desktop(o));
            if (f != null && !string.Equals(f, vista.File, StringComparison.OrdinalIgnoreCase)) Mostra(f, o);
        }

        // ogni 400 ms mentre l'anteprima e aperta
        static void Controlla()
        {
            if (!Aperta) { controllo.Stop(); return; }
            var o = vista.Origine;
            if (o == IntPtr.Zero) return;   // prove
            var fg = GetForegroundWindow();
            if (o == Aggancio.Popup)
            {
                if (!IsWindowVisible(o) && fg != vista.Hwnd) Chiudi();
                return;
            }
            if (!IsWindow(o) || IsIconic(o) || !IsWindowVisible(o)) { Chiudi(); return; }
            if (o == notch) return;   // il notch la chiude da solo (Esc, Spazio, notch chiuso)
            if (fg == o) Segui();   // per i clic col mouse su un altro file
        }
    }
}
