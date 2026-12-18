using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;

namespace GiggioCerca
{
    // Prove da riga di comando: prova.ps1 riserva|indice "parola" "altra parola" ...
    public static class Prove
    {
        public static string Riserva(string fileImpostazioni, string[] ricerche) => Riserva(fileImpostazioni, ricerche, null);
        // con cartellaIndice: si salvano e ricaricano anche gli elenchi del NAS
        public static string Riserva(string fileImpostazioni, string[] ricerche, string cartellaIndice)
        {
            var sb = new StringBuilder();
            var t = Stopwatch.StartNew();
            var g = new Gestore(false, cartellaIndice, fileImpostazioni);
            g.Avvia();
            // aspetta che tutti i dischi siano letti
            while (true)
            {
                Thread.Sleep(500);
                var s = g.Stato().Split('\t');
                if (s.Length > 3 && s[3].Length > 0 && s[3].Split('|').All(x => x.Contains("aggiornato"))) break;
                if (t.Elapsed.TotalMinutes > 30) { sb.AppendLine("troppo tempo, mi fermo"); break; }
            }
            sb.AppendLine($"Scansione da utente normale: {t.Elapsed.TotalSeconds:N1} s");
            sb.AppendLine("Stato: " + g.Stato());
            Esegui(sb, (q) => { var e = g.Motore.Cerca(q, 0, CancellationToken.None); return (e.Totale, e.Millisecondi, g.Motore.Pagina(e, 0, 5).Select(x => x.percorso).ToArray()); }, ricerche);
            GC.Collect(); GC.WaitForPendingFinalizers();
            sb.AppendLine($"Memoria (privata) dopo la scansione: {Process.GetCurrentProcess().PrivateMemorySize64 / 1048576} MB");
            g.Dispose();
            return sb.ToString();
        }

        public static string Indice(string[] ricerche)
        {
            var sb = new StringBuilder();
            var f = new FonteIndice();
            var t = Stopwatch.StartNew();
            if (!f.Collega(2000)) return "L'Indice non risponde (non e acceso?)";
            sb.AppendLine($"Collegato all'Indice in {t.Elapsed.TotalMilliseconds:N0} ms");
            sb.AppendLine("Stato: " + f.Stato());
            Esegui(sb, q =>
            {
                var c = Stopwatch.StartNew();
                var (tot, ms, _) = f.Cerca(q, 0);
                var righe = f.Pagina(0, 30);
                return (tot, c.Elapsed.TotalMilliseconds, righe.Take(5).Select(x => x.Percorso).ToArray());
            }, ricerche);
            f.Dispose();
            return sb.ToString();
        }

        // Foto della finestrella con una ricerca, disegnata fuori schermo (senza toccare mouse e tastiera)
        public static string Foto(string testo, string filePng)
        {
            string esito = "";
            var t = new Thread(() =>
            {
                try
                {
                    var f = new FonteIndice();
                    if (!f.Collega(2000)) { esito = "Indice non raggiungibile"; return; }
                    var w = new Finestra(() => f) { Left = -20000, Top = 0, ShowActivated = false, Topmost = false };
                    w.Show();
                    var casella = Trova<System.Windows.Controls.TextBox>(w);
                    casella.Text = testo;
                    var fine = DateTime.Now.AddSeconds(3);
                    while (DateTime.Now < fine) { Pompa(); Thread.Sleep(30); }
                    w.UpdateLayout();
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(w.ActualWidth * 1.5), (int)(w.ActualHeight * 1.5), 144, 144, System.Windows.Media.PixelFormats.Pbgra32);
                    bmp.Render((System.Windows.Media.Visual)w.Content);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using (var s = System.IO.File.Create(filePng)) enc.Save(s);
                    esito = "foto salvata: " + filePng;
                    w.Close(); f.Dispose();
                }
                catch (Exception e) { esito = "errore: " + e; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start(); t.Join();
            return esito;
        }

        static void Pompa()
        {
            var fr = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() => fr.Continue = false));
            System.Windows.Threading.Dispatcher.PushFrame(fr);
        }

        static T Trova<T>(System.Windows.DependencyObject d) where T : System.Windows.DependencyObject
        {
            if (d is T x) return x;
            int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++) { var r = Trova<T>(System.Windows.Media.VisualTreeHelper.GetChild(d, i)); if (r != null) return r; }
            return null;
        }

        static void Esegui(StringBuilder sb, Func<string, (int, double, string[])> cerca, string[] ricerche)
        {
            foreach (var q in ricerche)
            {
                cerca(q);   // il primo giro scalda
                var tempi = new double[5]; int tot = 0; string[] primi = null;
                for (int i = 0; i < 5; i++) { var (n, ms, p) = cerca(q); tempi[i] = ms; tot = n; primi = p; }
                Array.Sort(tempi);
                sb.AppendLine($"\"{q}\": {tot:N0} risultati, {tempi[2]:N1} ms (mediana di 5)");
                foreach (var p in primi) sb.AppendLine("    " + p);
            }
        }
    }
}
