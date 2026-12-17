using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace GiggioCerca
{
    // Aggancio alla tastiera (WH_KEYBOARD_LL) per sentire Spazio in Esplora file.
    // - c'e SOLO quando in primo piano ci sono Esplora file, il desktop, la finestrella di Cerca o l'anteprima:
    //   con un gioco (o qualunque altra finestra) davanti non c'e nessun aggancio;
    // - vive in un filo suo: la funzione dell'aggancio guarda il tasto, al massimo passa un messaggio e ritorna subito,
    //   cosi Windows non la stacca mai e i tasti degli altri programmi non aspettano;
    // - non blocca mai nessun tasto: lo lascia sempre passare (CallNextHookEx).
    static class Aggancio
    {
        delegate IntPtr ProcTastiera(int code, IntPtr w, IntPtr l);
        delegate void ProcEvento(IntPtr gancio, uint evento, IntPtr hwnd, int oggetto, int figlio, uint filo, uint tempo);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int tipo, ProcTastiera proc, IntPtr mod, uint filo);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, ProcEvento proc, uint pid, uint filo, uint flag);
        [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
        [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint filo, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string nome);
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr w, l; public uint time; public int x, y; }

        const uint WM_RIVALUTA = 0x8000 + 0x47;

        public static volatile bool Acceso;                 // impostazione "Anteprima con Spazio"
        public static IntPtr Vista, Popup;                   // finestra dell'anteprima e finestrella di Cerca
        public static Action<int, IntPtr, bool> Tasto;      // (tasto, finestra in primo piano, stava scrivendo) sul filo dell'interfaccia
        public static volatile bool Attivo;                 // c'e l'aggancio in questo momento

        static Dispatcher ui;
        static uint filo;
        static IntPtr gancio;
        static ProcTastiera proc;
        static ProcEvento procEvento;
        static bool spazioGiu;
        static int ultimaLettera = Environment.TickCount - 100000;

        public static void Avvia(Dispatcher d)
        {
            ui = d;
            new Thread(Ciclo) { IsBackground = true, Name = "Aggancio tastiera", Priority = ThreadPriority.AboveNormal }.Start();
        }

        public static void Rivaluta() { if (filo != 0) PostThreadMessage(filo, WM_RIVALUTA, IntPtr.Zero, IntPtr.Zero); }

        static void Ciclo()
        {
            filo = GetCurrentThreadId();
            proc = Gancio;
            procEvento = (g, e, h, o, f, t, tm) => Valuta();
            SetWinEventHook(3, 3, IntPtr.Zero, procEvento, 0, 0, 0);   // EVENT_SYSTEM_FOREGROUND, fuori dal processo
            Valuta();
            while (GetMessage(out MSG m, IntPtr.Zero, 0, 0) > 0)
            {
                if (m.message == WM_RIVALUTA) { Valuta(); continue; }
                TranslateMessage(ref m); DispatchMessage(ref m);
            }
        }

        static void Valuta()
        {
            IntPtr fg = GetForegroundWindow();
            bool serve = (Acceso && Adatta(fg)) || (fg != IntPtr.Zero && fg == Vista);
            if (serve && gancio == IntPtr.Zero)
            {
                gancio = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);
                Attivo = gancio != IntPtr.Zero;
            }
            else if (!serve && gancio != IntPtr.Zero)
            {
                UnhookWindowsHookEx(gancio); gancio = IntPtr.Zero; Attivo = false; spazioGiu = false;
            }
        }

        public static string Classe(IntPtr h)
        {
            var s = new StringBuilder(64);
            GetClassName(h, s, 64);
            return s.ToString();
        }

        public static bool Adatta(IntPtr fg)
        {
            if (fg == IntPtr.Zero) return false;
            if (fg == Vista || fg == Popup) return true;
            var c = Classe(fg);
            return c == "CabinetWClass" || c == "Progman" || c == "WorkerW";
        }

        static IntPtr Gancio(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0)
            {
                int msg = w.ToInt32();
                int vk = Marshal.ReadInt32(l);
                if (msg == 0x100)   // WM_KEYDOWN (con Alt premuto arriva WM_SYSKEYDOWN: non ci interessa)
                {
                    if (vk == 0x20) { if (!spazioGiu) { spazioGiu = true; Manda(vk); } }
                    else if (vk == 0x1B || vk == 0x0D || (vk >= 0x21 && vk <= 0x28)) Manda(vk);
                    else if ((vk >= 0x30 && vk <= 0x5A) || (vk >= 0x60 && vk <= 0x6F) || (vk >= 0xBA && vk <= 0xE2)) ultimaLettera = Environment.TickCount;
                }
                else if (msg == 0x101 && vk == 0x20) spazioGiu = false;
            }
            return CallNextHookEx(gancio, code, w, l);
        }

        static void Manda(int vk)
        {
            // con Ctrl, Shift, Alt o Win premuti il tasto non e per l'anteprima (le frecce con Shift le vede il controllo periodico)
            if (GetAsyncKeyState(0x11) < 0 || GetAsyncKeyState(0x12) < 0 || GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0) return;
            if (GetAsyncKeyState(0x10) < 0 && (vk == 0x20 || vk == 0x0D)) return;
            // Spazio subito dopo una lettera = sto scrivendo il nome di un file per saltarci (ricerca veloce di Esplora file)
            bool scrivendo = vk == 0x20 && unchecked(Environment.TickCount - ultimaLettera) < 700;
            IntPtr fg = GetForegroundWindow();
            var t = Tasto;
            if (t != null) ui.BeginInvoke(new Action(() => t(vk, fg, scrivendo)));
        }
    }
}
