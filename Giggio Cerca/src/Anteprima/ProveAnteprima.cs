using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace GiggioCerca
{
    // Prove dell'anteprima senza tastiera e mouse:
    // apre l'anteprima di ogni file fuori dallo schermo, la fotografa (PrintWindow) e scrive i tempi.
    public static class ProveAnteprima
    {
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RETT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr padre, IntPtr dopo, string classe, string titolo);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [StructLayout(LayoutKind.Sequential)] struct RETT { public int L, T, R, B; }

        [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr p, uint codice);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();

        // chiusura di colpo: la libreria PDF di Windows lascia un suo filo che, a chiusura normale, fa cadere il processo
        public static void Esci(int codice = 0) => TerminateProcess(GetCurrentProcess(), (uint)codice);

        public static string Esegui(string[] file, string cartellaFoto)
        {
            var sb = new StringBuilder();
            Directory.CreateDirectory(cartellaFoto);
            if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var t0 = Stopwatch.StartNew();
            var v = Anteprime.Crea();
            v.Diario = r => sb.AppendLine("   diario: " + r);
            sb.AppendLine($"finestra dell'anteprima creata in {t0.ElapsedMilliseconds} ms");
            v.Posizione = new Point(-6000, 100);   // fuori dallo schermo: non si vede e non ruba niente
            long memPrima = Process.GetCurrentProcess().PrivateMemorySize64, gestitaPrima = GC.GetTotalMemory(true);
            int n = 0;
            foreach (var f in file)
            {
                n++;
                if (!File.Exists(f) && !Directory.Exists(f)) { sb.AppendLine("manca: " + f); continue; }
                v.MostraFile(f, IntPtr.Zero);
                var fine = DateTime.Now.AddSeconds(15);
                while (v.MsPronta < 0 && DateTime.Now < fine) Pompa(30);
                Pompa(900);   // il tempo di disegnare (video: primo fotogramma)
                string png = Path.Combine(cartellaFoto, n.ToString("00") + "-" + Path.GetFileName(f.TrimEnd('\\')) + ".png");
                if (Environment.GetEnvironmentVariable("PROVA_NOFOTO") == "1") { } else if (v.Tipo.StartsWith("gestore")) Foto(v.Hwnd, png); else FotoWpf(v, png);
                sb.AppendLine($"{Path.GetFileName(f.TrimEnd('\\')),-45} {v.Tipo,-28} {(v.MsPronta < 0 ? "NON PRONTA" : v.MsPronta.ToString("N0") + " ms"),10}{(v.MsPrimo >= 0 && v.MsPrimo < v.MsPronta - 1 ? " (miniatura a " + v.MsPrimo.ToString("N0") + " ms)" : ""),-26}   {v.Width:N0}×{v.Height:N0}");
            }
            Anteprime.Chiudi();
            Pompa(300);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Pompa(200);
            long memDopo = Process.GetCurrentProcess().PrivateMemorySize64;
            sb.AppendLine($"memoria del processo: prima {memPrima >> 20} MB, dopo la chiusura {memDopo >> 20} MB (oggetti .NET: prima {gestitaPrima >> 20} MB, dopo {GC.GetTotalMemory(true) >> 20} MB; il resto sono le librerie di Windows rimaste caricate: codec, lettore video, PDF)");
            return sb.ToString();
        }

        // passo per passo, con diario su file (per capire dove si ferma il PDF)
        public static void Pdf(string f, string diario)
        {
            void D(string s) { try { File.AppendAllText(diario, DateTime.Now.ToString("HH:mm:ss.fff ") + s + Environment.NewLine); } catch { } }
            AppDomain.CurrentDomain.UnhandledException += (s, e) => D("NON GESTITA: " + e.ExceptionObject);
            if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Dispatcher.CurrentDispatcher.UnhandledException += (s, e) => { D("DISPATCHER: " + e.Exception); e.Handled = true; };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            D("via");
            try
            {
                var t = VistaPdf.Apri(f, 800, 1.5, CancellationToken.None);
                D("chiamata fatta");
                var fine = DateTime.Now.AddSeconds(15);
                while (!t.IsCompleted && DateTime.Now < fine) Pompa(30);
                D("stato " + t.Status + (t.Exception != null ? " " + t.Exception : "") + (t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? " pagine " + t.Result.NumeroPagine : ""));
                if (t.Status != System.Threading.Tasks.TaskStatus.RanToCompletion) return;
                var w = new Window { Left = -6000, Top = 100, Width = 900, Height = 900, ShowActivated = false, Content = t.Result.Elemento };
                w.Show();
                D("finestra mostrata");
                for (int i = 0; i < 30; i++) { Pompa(100); }
                D("dopo 3 s: " + VistaPdf.Disegnate + " pagine disegnate, errori: " + VistaPdf.UltimoErrore);
                w.Close();
                if (Environment.GetEnvironmentVariable("PROVA_LIBERA") == "1") { t.Result.Dispose(); Pompa(500); GC.Collect(); GC.WaitForPendingFinalizers(); D("liberato"); }
            }
            catch (Exception e) { D("ERRORE " + e); }
        }

        // file selezionato nelle finestre di Esplora file aperte e sul desktop (solo lettura)
        public static string Esplora()
        {
            var sb = new StringBuilder();
            IntPtr h = IntPtr.Zero;
            int n = 0;
            while ((h = FindWindowEx(IntPtr.Zero, h, "CabinetWClass", null)) != IntPtr.Zero)
            {
                var t = Stopwatch.StartNew();
                var f = Guscio.FileSelezionato(h, false);
                sb.AppendLine($"Esplora file {h}: {(f ?? "(niente selezionato)")}  [{t.Elapsed.TotalMilliseconds:N0} ms]");
                n++;
            }
            if (n == 0) sb.AppendLine("nessuna finestra di Esplora file aperta");
            var td = Stopwatch.StartNew();
            var d = Guscio.FileSelezionato(GetShellWindow(), true);
            sb.AppendLine($"Desktop: {(d ?? "(niente selezionato)")}  [{td.Elapsed.TotalMilliseconds:N0} ms]");
            return sb.ToString();
        }

        static void FotoWpf(Window w, string png)
        {
            var el = (FrameworkElement)w.Content;
            double k = Anteprime.Finestra.Scala;
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(el.ActualWidth * k), (int)(el.ActualHeight * k), 96 * k, 96 * k, System.Windows.Media.PixelFormats.Pbgra32);
            var dv = new System.Windows.Media.DrawingVisual();
            using (var dc = dv.RenderOpen()) { dc.DrawRectangle(w.Background, null, new Rect(0, 0, el.ActualWidth, el.ActualHeight)); dc.DrawRectangle(new System.Windows.Media.VisualBrush(el), null, new Rect(0, 0, el.ActualWidth, el.ActualHeight)); }
            rtb.Render(dv);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using (var fs = File.Create(png)) enc.Save(fs);
        }

        static void Foto(IntPtr h, string png)
        {
            GetWindowRect(h, out var r);
            int w = r.R - r.L, hh = r.B - r.T;
            if (w <= 0 || hh <= 0) return;
            using (var bmp = new System.Drawing.Bitmap(w, hh))
            {
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    var dc = g.GetHdc();
                    PrintWindow(h, dc, 2);   // PW_RENDERFULLCONTENT: anche i contenuti come Office e video
                    g.ReleaseHdc(dc);
                }
                bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        static void Pompa(int ms)
        {
            var fine = DateTime.Now.AddMilliseconds(ms);
            do
            {
                var fr = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => fr.Continue = false));
                Dispatcher.PushFrame(fr);
                Thread.Sleep(10);
            } while (DateTime.Now < fine);
        }
    }
}
