using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace GiggioCerca
{
    // Cerca: gira da utente normale, ascolta Alt+Spazio, mostra la finestrella e parla col notch
    public static class Cerca
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RETT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint f);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref INFOMONITOR info);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [StructLayout(LayoutKind.Sequential)] struct RETT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct INFOMONITOR { public int cbSize; public RETT monitor, lavoro; public uint flags; }
        const int WM_HOTKEY = 0x312, ID_TASTI = 0x4743;

        static string cartella, fileImp, fileDiario;
        static Impostazioni imp;
        static Finestra finestra;
        static HwndSource ricevitore;
        static volatile IFonte fonte;
        static FonteIndice indice;
        static FonteLocale riserva;
        static string erroreTasti = "";
        static Dispatcher ui;

        public static void Avvia(string baseDir, bool sottofondo = false)
        {
            cartella = baseDir;
            fileImp = Path.Combine(baseDir, "dati", "impostazioni.txt");
            fileDiario = Path.Combine(baseDir, "dati", "cerca.log");
            Directory.CreateDirectory(Path.Combine(baseDir, "dati"));
            using (var unico = new Mutex(true, "GiggioCerca.Finestra.Unica", out bool primo))
            {
                if (!primo) { if (!sottofondo) MandaComando("mostra"); return; }   // gia acceso
                try { SetProcessDPIAware(); } catch { }
                imp = Impostazioni.Leggi(fileImp);
                if (!File.Exists(fileImp)) imp.Scrivi(fileImp);
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                ui = app.Dispatcher;
                finestra = new Finestra(() => fonte) { Diario = Scrivi };
                // crea la finestra una volta (nascosta) cosi la prima apertura e immediata
                finestra.Left = -10000; finestra.Show(); finestra.Hide();
                // Anteprima (Spazio): aggancio alla tastiera solo con Esplora file, desktop o Cerca in primo piano
                Anteprime.Avvia(ui, new WindowInteropHelper(finestra).Handle, imp.AnteprimaAccesa, Scrivi);
                finestra.Anteprima = r => Anteprime.MostraDaCerca(r.Percorso);
                ricevitore = new HwndSource(new HwndSourceParameters("GiggioCercaTasti") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0, WindowStyle = 0 });
                ricevitore.AddHook(Messaggi);
                RegistraTasti();
                new Thread(Collegamento) { IsBackground = true, Name = "Collegamento Indice" }.Start();
                new Thread(Comandi) { IsBackground = true, Name = "Comandi notch" }.Start();
                new Thread(StatoAlNotch) { IsBackground = true, Name = "Stato al notch", Priority = ThreadPriority.BelowNormal }.Start();
                // controlla le impostazioni cambiate dal notch
                var dataImp = File.GetLastWriteTimeUtc(fileImp);
                int giri = 0;
                var timer = new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Background, (s, e) =>
                {
                    var d = File.Exists(fileImp) ? File.GetLastWriteTimeUtc(fileImp) : DateTime.MinValue;
                    if (d != dataImp) { dataImp = d; Ricarica(); }
                    // scorciatoia occupata da un altro programma: riprova ogni 30 s (per esempio quando Everything si chiude)
                    else if (++giri % 10 == 0 && erroreTasti.Contains("già usato") && Interpreta(imp.Tasti, out uint m, out uint k)
                             && RegisterHotKey(ricevitore.Handle, ID_TASTI, m, k))
                    {
                        erroreTasti = ""; Scrivi("scorciatoia registrata (riprovando): " + imp.Tasti); MandaStato(true);
                    }
                }, ui);
                Scrivi("Cerca avviato");
                app.Run();
            }
        }

        static void Ricarica()
        {
            imp = Impostazioni.Leggi(fileImp);
            RegistraTasti();
            Anteprime.Imposta(imp.AnteprimaAccesa);
            Scrivi("impostazioni ricaricate: tasti " + imp.Tasti + ", acceso " + imp.CercaAcceso);
        }

        public static void Scrivi(string riga)
        {
            try
            {
                var fi = new FileInfo(fileDiario);
                if (fi.Exists && fi.Length > 300000) { File.Delete(fileDiario + ".vecchio"); File.Move(fileDiario, fileDiario + ".vecchio"); }
                File.AppendAllText(fileDiario, DateTime.Now.ToString("dd/MM HH:mm:ss ") + riga + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }

        // ---------- scorciatoia ----------
        public static bool Interpreta(string testo, out uint mod, out uint vk)
        {
            mod = 0x4000; vk = 0;   // MOD_NOREPEAT
            foreach (var parte in (testo ?? "").Split('+'))
            {
                var p = parte.Trim().ToLowerInvariant();
                if (p == "alt") mod |= 1;
                else if (p == "ctrl" || p == "control") mod |= 2;
                else if (p == "shift" || p == "maiusc") mod |= 4;
                else if (p == "win") mod |= 8;
                else if (p == "spazio" || p == "space") vk = 0x20;
                else if (p.Length == 1 && char.IsLetterOrDigit(p[0])) vk = char.ToUpperInvariant(p[0]);
                else if (p.StartsWith("f") && int.TryParse(p.Substring(1), out int n) && n >= 1 && n <= 24) vk = (uint)(0x70 + n - 1);
                else return false;
            }
            return vk != 0 && (mod & 0xF) != 0;
        }

        static void RegistraTasti()
        {
            var h = ricevitore.Handle;
            UnregisterHotKey(h, ID_TASTI);
            erroreTasti = "";
            if (!imp.CercaAcceso) return;
            if (!Interpreta(imp.Tasti, out uint mod, out uint vk)) { erroreTasti = "Combinazione non valida: " + imp.Tasti; Scrivi(erroreTasti); return; }
            if (!RegisterHotKey(h, ID_TASTI, mod, vk))
            {
                erroreTasti = imp.Tasti + " è già usato da un altro programma: scegli un'altra combinazione";
                Scrivi(erroreTasti);
            }
            else Scrivi("scorciatoia registrata: " + imp.Tasti);
            MandaStato(true);
        }

        static IntPtr Messaggi(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool gestito)
        {
            if (msg == WM_HOTKEY && w.ToInt32() == ID_TASTI)
            {
                gestito = true;
                if (finestra.IsVisible) { finestra.Nascondi(); return IntPtr.Zero; }
                if (!imp.SopraGiochi && InGioco()) { Scrivi("Alt+Spazio ignorato: c'è un gioco a schermo intero"); return IntPtr.Zero; }
                if (imp.NelNotch) { ApriNelNotch(); return IntPtr.Zero; }
                finestra.DaTasto = Stopwatch.StartNew();
                finestra.Mostra();
            }
            return IntPtr.Zero;
        }

        // un programma a schermo intero (che non sia il desktop o Esplora file) = probabilmente un gioco
        static bool InGioco()
        {
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            var cls = new StringBuilder(64); GetClassName(h, cls, 64);
            var c = cls.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "CabinetWClass") return false;
            if (!GetWindowRect(h, out var r)) return false;
            var info = new INFOMONITOR { cbSize = Marshal.SizeOf<INFOMONITOR>() };
            GetMonitorInfo(MonitorFromWindow(h, 2), ref info);
            bool schermoIntero = r.L <= info.monitor.L && r.T <= info.monitor.T && r.R >= info.monitor.R && r.B >= info.monitor.B;
            if (!schermoIntero) return false;
            try
            {
                GetWindowThreadProcessId(h, out uint pid);
                var nome = Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant();
                // browser e lettori video a schermo intero non sono giochi
                if (nome == "chrome" || nome == "msedge" || nome == "firefox" || nome == "vlc" || nome == "explorer" || nome == "applicationframehost") return false;
            }
            catch { }
            return true;
        }

        // ---------- collegamento all'Indice, con riserva ----------
        static void Collegamento()
        {
            var inizio = Stopwatch.StartNew();
            indice = new FonteIndice();
            while (true)
            {
                try
                {
                    if (fonte != indice || !indice.Pronta)
                    {
                        if (indice.Collega(1500))
                        {
                            Scrivi("collegato all'Indice");
                            fonte = indice;
                            if (riserva != null) { riserva.Dispose(); riserva = null; Scrivi("riserva spenta"); GC.Collect(); }
                        }
                        else if (riserva == null && inizio.Elapsed.TotalSeconds > 20)
                        {
                            Scrivi("Indice non trovato: uso la scansione di riserva (più lenta)");
                            riserva = new FonteLocale(fileImp);
                            fonte = riserva;
                        }
                    }
                }
                catch (Exception e) { Scrivi("collegamento: " + e.Message); }
                Thread.Sleep(fonte == indice ? 5000 : 10000);
            }
        }

        // ---------- comandi dal notch (named pipe del mio utente) ----------
        public const string PIPE_COMANDI = "GiggioCerca.Finestra";
        static void Comandi()
        {
            while (true)
            {
                try
                {
                    using (var p = new NamedPipeServerStream(PIPE_COMANDI, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None))
                    {
                        p.WaitForConnection();
                        var r = new StreamReader(p, new UTF8Encoding(false));
                        var w = new StreamWriter(p, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                        var riga = (r.ReadLine() ?? "").TrimEnd('\r', '\n');
                        var parti = riga.Split('\t');
                        var cmd = parti[0].Trim();
                        switch (cmd)
                        {
                            // ricerca dal notch: cerca \t filtro \t da \t quanti \t testo  ->  una riga JSON
                            case "cerca": w.WriteLine(CercaPerNotch(parti)); break;
                            case "apri": if (parti.Length > 2) ApriDalNotch(parti[1], parti[2], false); w.WriteLine("ok"); break;
                            case "cartella": if (parti.Length > 2) ApriDalNotch(parti[1], parti[2], true); w.WriteLine("ok"); break;
                            case "anteprima":
                                if (parti.Length > 2 && long.TryParse(parti[1], out long hw)) { var pf = parti[2]; ui.BeginInvoke(new Action(() => Anteprime.MostraDaNotch(pf, new IntPtr(hw)))); }
                                w.WriteLine("ok"); break;
                            case "anteprima-segui":
                                if (parti.Length > 2 && long.TryParse(parti[1], out long hs)) { var pf = parti[2]; ui.BeginInvoke(new Action(() => Anteprime.CambiaDaNotch(pf, new IntPtr(hs)))); }
                                w.WriteLine("ok"); break;
                            case "anteprima-chiudi": ui.BeginInvoke(new Action(() => { if (Anteprime.DaNotch) Anteprime.Chiudi(); })); w.WriteLine("ok"); break;
                            case "mostra": ui.BeginInvoke(new Action(() => { finestra.DaTasto = Stopwatch.StartNew(); finestra.Mostra(); })); w.WriteLine("ok"); break;
                            case "rifai": try { fonte?.Rifai(); w.WriteLine("ok"); } catch (Exception e) { w.WriteLine("errore " + e.Message); } break;
                            case "ricarica": ui.BeginInvoke(new Action(Ricarica)); w.WriteLine("ok"); break;
                            case "stato": w.WriteLine(StatoJson()); break;
                            case "esci": w.WriteLine("ok"); w.Flush(); Scrivi("Cerca spento"); ProveAnteprima.Esci(); break;
                            default: w.WriteLine("?"); break;
                        }
                    }
                }
                catch { Thread.Sleep(500); }
            }
        }

        // ---------- ricerca per il notch: una connessione all'Indice tutta sua, cosi non si mescola con la finestrella ----------
        static FonteIndice indiceNotch;
        static readonly object bloccoNotch = new object();
        static IFonte FonteNotch()
        {
            if (fonte != indice) return fonte;   // riserva (o niente)
            if (indiceNotch == null) indiceNotch = new FonteIndice();
            if (!indiceNotch.Pronta && !indiceNotch.Collega(1500)) return fonte;
            return indiceNotch;
        }

        static string CercaPerNotch(string[] p)
        {
            try
            {
                int filtro = p.Length > 1 && int.TryParse(p[1], out int fl) ? fl : 0;
                int da = p.Length > 2 && int.TryParse(p[2], out int d) ? Math.Max(0, d) : 0;
                int quanti = p.Length > 3 && int.TryParse(p[3], out int q) ? Math.Max(1, Math.Min(500, q)) : 60;
                string testo = p.Length > 4 ? string.Join("\t", p, 4, p.Length - 4) : "";
                lock (bloccoNotch)
                {
                    var f = FonteNotch();
                    if (f == null) return "{\"errore\":\"Cerca si sta collegando all'Indice\"}";
                    var (totale, ms, mostrati) = f.Cerca(testo, filtro);
                    var righe = f.Pagina(da, Math.Min(quanti, Math.Max(0, mostrati - da)));
                    var sb = new StringBuilder(4096);
                    sb.Append("{\"totale\":").Append(totale).Append(",\"mostrati\":").Append(mostrati)
                      .Append(",\"ms\":").Append(ms.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append(",\"righe\":[");
                    bool primo = true;
                    foreach (var x in righe)
                    {
                        if (x.Sparito) continue;
                        long dim = -1; string data = "";
                        try
                        {
                            if (x.Cartella) { var di = new DirectoryInfo(x.Percorso); if (di.Exists) data = di.LastWriteTime.ToString("yyyy-MM-ddTHH:mm"); }
                            else { var fi = new FileInfo(x.Percorso); if (fi.Exists) { dim = fi.Length; data = fi.LastWriteTime.ToString("yyyy-MM-ddTHH:mm"); } }
                        }
                        catch { }
                        if (!primo) sb.Append(',');
                        primo = false;
                        sb.Append("{\"k\":\"").Append(x.Chiave).Append("\",\"c\":").Append(x.Cartella ? "true" : "false")
                          .Append(",\"p\":\"").Append(JsonTesto(x.Percorso)).Append("\",\"s\":").Append(dim).Append(",\"d\":\"").Append(data).Append("\"}");
                    }
                    return sb.Append("]}").ToString();
                }
            }
            catch (Exception e) { return "{\"errore\":\"" + JsonTesto(e.Message) + "\"}"; }
        }

        static string JsonTesto(string s)
        {
            var sb = new StringBuilder(s.Length + 8);
            foreach (char c in s)
            {
                if (c == '\\') sb.Append("\\\\");
                else if (c == '"') sb.Append("\\\"");
                else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.ToString();
        }

        static void ApriDalNotch(string chiave, string percorso, bool cartella)
        {
            try
            {
                if (cartella) Process.Start("explorer.exe", "/select,\"" + percorso + "\"");
                else Process.Start(new ProcessStartInfo(percorso) { UseShellExecute = true, WorkingDirectory = Directory.Exists(percorso) ? percorso : Path.GetDirectoryName(percorso) });
                long.TryParse(chiave, out long k);
                var r = new Riga { Chiave = k, Percorso = percorso };
                ThreadPool.QueueUserWorkItem(_ => { try { lock (bloccoNotch) FonteNotch()?.Aperto(r); } catch { } });
            }
            catch (Exception e) { Scrivi("apri dal notch: " + e.Message); }
        }

        // Alt+Spazio: apre la ricerca nel notch; se il notch non risponde, la finestrella di sempre
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
        static void ApriNelNotch()
        {
            AllowSetForegroundWindow(-1);   // il notch puo prendersi la tastiera: il tasto l'ho ricevuto io
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:47900/cerca/apri");
                    req.Method = "POST"; req.Timeout = 800; req.ContentLength = 0; req.Proxy = null;
                    using (var risp = (HttpWebResponse)req.GetResponse()) if ((int)risp.StatusCode == 200) return;
                }
                catch { }
                ui.BeginInvoke(new Action(() => { finestra.DaTasto = Stopwatch.StartNew(); finestra.Mostra(); }));
            });
        }

        static void MandaComando(string c)
        {
            try
            {
                using (var p = new NamedPipeClientStream(".", PIPE_COMANDI, PipeDirection.InOut))
                {
                    p.Connect(1000);
                    var w = new StreamWriter(p) { AutoFlush = true, NewLine = "\n" };
                    w.WriteLine(c);
                    new StreamReader(p).ReadLine();
                }
            }
            catch { }
        }

        // ---------- stato al notch (POST su http://127.0.0.1:47900/cerca) ----------
        static string ultimoStato = "";
        static string StatoJson()
        {
            string s = "";
            try { s = fonte?.Stato() ?? ""; } catch { }
            var p = s.Split('\t');
            long voci = p.Length > 0 && long.TryParse(p[0], out long v) ? v : 0;
            string tipo = fonte == null ? "attesa" : fonte.Tipo == "Indice" ? "indice" : "riserva";
            long memIndice = p.Length > 2 && long.TryParse(p[2], out long m) ? m : 0;
            string dischi = p.Length > 3 ? p[3] : "";
            long memCerca = Process.GetCurrentProcess().PrivateMemorySize64;
            return "{\"voci\":" + voci + ",\"tipo\":\"" + tipo + "\",\"memIndice\":" + memIndice + ",\"memCerca\":" + memCerca
                 + ",\"dischi\":\"" + Esc(dischi) + "\",\"tasti\":\"" + Esc(imp.Tasti) + "\",\"acceso\":" + (imp.CercaAcceso ? "true" : "false")
                 + ",\"sopraGiochi\":" + (imp.SopraGiochi ? "true" : "false") + ",\"anteprima\":" + (imp.AnteprimaAccesa ? "true" : "false")
                 + ",\"nelNotch\":" + (imp.NelNotch ? "true" : "false")
                 + ",\"quicklook\":" + (Process.GetProcessesByName("QuickLook").Length > 0 ? "true" : "false")
                 + ",\"errore\":\"" + Esc(erroreTasti) + "\"}";
        }
        static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

        static void MandaStato(bool sempre)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var j = StatoJson();
                    if (!sempre && j == ultimoStato) return;
                    ultimoStato = j;
                    using (var wc = new WebClient())
                    {
                        wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                        wc.Encoding = Encoding.UTF8;
                        wc.UploadString("http://127.0.0.1:47900/cerca", j);
                    }
                }
                catch { }
            });
        }

        static void StatoAlNotch()
        {
            Thread.Sleep(3000);
            int giri = 0;
            while (true)
            {
                MandaStato(giri++ % 30 == 0);   // ogni 10 s se cambia, ogni 5 minuti comunque
                Thread.Sleep(10000);
            }
        }
    }
}
