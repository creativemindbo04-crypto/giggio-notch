using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Streams;

namespace GiggioCerca
{
    // PDF con l'API di Windows (Windows.Data.Pdf). Le pagine si disegnano solo quando sono vicine allo schermo
    // e si buttano quando ci si allontana: la memoria resta poca anche con PDF di centinaia di pagine.
    sealed class VistaPdf : IDisposable
    {
        static readonly Guid BMP = new Guid("0af1d87e-fcfe-4188-bdeb-a7906471cbe3");

        PdfDocument doc;
        readonly List<Border> pagine = new List<Border>();
        readonly HashSet<int> inCorso = new HashSet<int>();
        ScrollViewer scorri;
        double larghezza;    // in pixel, quella a cui si disegnano le pagine
        bool chiuso;
        public FrameworkElement Elemento => scorri;
        public System.Windows.Size Prima;   // misura della prima pagina (in DIP)
        public int NumeroPagine;
        public static int Disegnate; public static string UltimoErrore = "";
        List<System.Windows.Size> misure = new List<System.Windows.Size>();

        // tutto il lavoro della libreria PDF di Windows va su un filo di sottofondo (sul filo della finestra si blocca)
        public static async Task<VistaPdf> Apri(string percorso, double larghezzaDip, double scala, CancellationToken t)
        {
            var v = new VistaPdf();
            await Task.Run(() =>
            {
                var file = Attendi(StorageFile.GetFileFromPathAsync(percorso)).Result;
                try { t.ThrowIfCancellationRequested(); v.doc = Attendi(PdfDocument.LoadFromFileAsync(file)).Result; }
                finally { Libera(file); }
                v.NumeroPagine = (int)v.doc.PageCount;
                for (int i = 0; i < Math.Min(v.NumeroPagine, 2000); i++)
                {
                    if (t.IsCancellationRequested) break;
                    using (var p = v.doc.GetPage((uint)i)) v.misure.Add(new System.Windows.Size(p.Size.Width, p.Size.Height));
                }
            }, t);
            t.ThrowIfCancellationRequested();
            v.Prima = v.misure.Count > 0 ? v.misure[0] : new System.Windows.Size(612, 792);
            v.Costruisci(larghezzaDip, scala);
            return v;
        }

        void Costruisci(double larghezzaDip, double scala)
        {
            larghezza = larghezzaDip * scala;
            var pila = new StackPanel { Margin = new Thickness(0, 12, 0, 12) };
            for (int i = 0; i < misure.Count; i++)
            {
                double w = misure[i].Width, h = misure[i].Height;
                var b = new Border
                {
                    Width = larghezzaDip, Height = larghezzaDip * h / Math.Max(1, w), Margin = new Thickness(0, 0, 0, 12),
                    Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center,
                    Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Opacity = 0.5, Color = Colors.Black }
                };
                pagine.Add(b); pila.Children.Add(b);
            }
            if (NumeroPagine > misure.Count) pila.Children.Add(new TextBlock { Text = "… e altre " + (NumeroPagine - misure.Count) + " pagine", Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center });
            scorri = new ScrollViewer { Content = pila, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly };
            scorri.ScrollChanged += (s, e) => Visibili();
            scorri.Loaded += (s, e) => Visibili();
        }

        void Visibili()
        {
            if (chiuso || scorri == null) return;
            double su = scorri.VerticalOffset, giu = su + Math.Max(scorri.ViewportHeight, 400);
            double y = 12;
            for (int i = 0; i < pagine.Count; i++)
            {
                var b = pagine[i];
                double top = y, bottom = y + b.Height;
                y = bottom + 12;
                bool vicina = bottom >= su - scorri.ViewportHeight && top <= giu + scorri.ViewportHeight;
                bool lontana = bottom < su - 4 * scorri.ViewportHeight || top > giu + 4 * scorri.ViewportHeight;
                if (vicina && b.Child == null && !inCorso.Contains(i)) _ = Disegna(i);
                else if (lontana && b.Child != null) b.Child = null;
            }
        }

        async Task Disegna(int i)
        {
            inCorso.Add(i);
            try
            {
                var d = doc; uint larg = (uint)Math.Max(100, larghezza);
                if (d == null || chiuso) return;
                Interlocked.Increment(ref attivi);
                byte[] dati = await Task.Run(() =>
                {
                    using (var p = d.GetPage((uint)i))
                    using (var s = new InMemoryRandomAccessStream())
                    {
                        var o = new PdfPageRenderOptions { DestinationWidth = larg };
                        try { Attendi(p.RenderToStreamAsync(s, o)).Wait(); } finally { Libera(o); }
                        var b = new byte[s.Size];
                        using (var r = new DataReader(s.GetInputStreamAt(0)))
                        {
                            Attendi(r.LoadAsync((uint)s.Size)).Wait();
                            r.ReadBytes(b);
                        }
                        return b;
                    }
                }).ContinueWith(x => { if (Interlocked.Decrement(ref attivi) == 0 && chiuso) LiberaDoc(); return x.Result; });
                if (chiuso) return;
                var bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = new MemoryStream(dati); bi.EndInit(); bi.Freeze();
                pagine[i].Child = new Image { Source = bi, Stretch = Stretch.Uniform };
                Disegnate++;
            }
            catch (Exception e) { UltimoErrore = e.GetBaseException().Message; }
            finally { inCorso.Remove(i); }
        }

        public void Dispose()
        {
            chiuso = true;
            foreach (var b in pagine) b.Child = null;
            pagine.Clear();
            // gli oggetti PDF di Windows si liberano subito, dal filo di sottofondo dove sono nati
            if (Volatile.Read(ref attivi) == 0) LiberaDoc();   // altrimenti lo fa l'ultima pagina in disegno
        }

        int attivi, liberato;
        void LiberaDoc()
        {
            if (Interlocked.Exchange(ref liberato, 1) == 1) return;
            var d = doc; doc = null;
            if (d != null) Task.Run(() => Libera(d));
        }

        static void Libera(object o)
        {
            try { if (o != null && Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o); } catch { }
        }

        // ---------- attese per le operazioni asincrone di Windows ----------
        static Task<T> Attendi<T>(IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = (o, s) =>
            {
                if (s == AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                else if (s == AsyncStatus.Error) tcs.TrySetException(o.ErrorCode ?? new Exception("errore PDF"));
                else tcs.TrySetCanceled();
            };
            return tcs.Task;
        }

        static Task Attendi(IAsyncAction op)
        {
            var tcs = new TaskCompletionSource<bool>();
            op.Completed = (o, s) =>
            {
                if (s == AsyncStatus.Completed) tcs.TrySetResult(true);
                else if (s == AsyncStatus.Error) tcs.TrySetException(o.ErrorCode ?? new Exception("errore PDF"));
                else tcs.TrySetCanceled();
            };
            return tcs.Task;
        }
    }
}
