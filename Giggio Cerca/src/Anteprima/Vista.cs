using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace GiggioCerca
{
    // La finestra dell'anteprima (Spazio): scura, senza bordi di Windows, spostabile e ridimensionabile.
    // Non ruba il focus quando si apre. Quando si chiude libera tutto (video fermato, immagini, gestori).
    sealed class Vista : Window
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint f);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(PUNTO p, uint f);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out PUNTO p);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref INFOMONITOR info);
        [StructLayout(LayoutKind.Sequential)] struct PUNTO { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct RETT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct INFOMONITOR { public int cbSize; public RETT monitor, lavoro; public uint flags; }

        static readonly Brush Chiaro = new SolidColorBrush(Color.FromRgb(0xEC, 0xEC, 0xF1));
        static readonly Brush Tenue = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x99));
        static readonly Brush Fondo = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x14));
        const double TESTA = 46;

        static readonly HashSet<string> IMMAGINI = Insieme("jpg jpeg jpe jfif png bmp dib gif tif tiff ico cur webp heic heif hif avif jxr wdp dng cr2 cr3 crw nef nrw arw srf sr2 raf orf rw2 pef raw srw 3fr erf kdc mrw x3f");
        static readonly HashSet<string> VIDEO = Insieme("mp4 m4v mov mkv avi webm wmv mpg mpeg mpe ts mts m2ts 3gp 3g2 flv asf");
        static readonly HashSet<string> AUDIO = Insieme("mp3 wav m4a flac ogg oga opus aac wma aif aiff aifc mka amr");
        static readonly HashSet<string> TESTI = Insieme("txt text md markdown json jsonc csv tsv log ps1 psm1 psd1 py pyw cs vb fs js mjs cjs ts tsx jsx xml xaml csproj vbproj sln props targets config manifest html htm xhtml css scss sass less ini inf cfg conf yaml yml toml bat cmd sh bash zsh c h cpp cc cxx hpp hh ino java kt kts go rs rb php pl lua r sql srt vtt ass ssa sub tex gitignore gitattributes editorconfig env properties reg nfo diff patch cmake mk gradle dockerfile asm s swift dart vue svelte svg lrc m3u m3u8 cue");
        static readonly HashSet<string> ARCHIVI = Insieme("zip jar nupkg");
        static HashSet<string> Insieme(string s) => new HashSet<string>(s.Split(' '), StringComparer.OrdinalIgnoreCase);

        public string File { get; private set; }
        public IntPtr Origine { get; private set; }
        public IntPtr Hwnd { get; private set; }
        public Point? Posizione;              // solo per le prove: posizione fissa (fuori schermo)
        public Action<string> Diario = _ => { };
        public Stopwatch Cronometro;
        public double MsPronta = -1, MsPrimo = -1;   // contenuto completo / prima cosa vista (miniatura)
        public string Tipo = "";

        readonly ContentControl corpo;
        readonly TextBlock titolo, dettagli;
        readonly Image icona;
        string dettagliBase = "";
        Action pulisci;
        CancellationTokenSource annulla;
        Size massimo = new Size(1400, 900);     // 80% dello schermo, in DIP
        double scala = 1;
        static double volume = 0.6;

        public Vista()
        {
            Title = "Giggio Anteprima";
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanResize; ShowInTaskbar = false; Topmost = true; ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Background = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x1B));
            Foreground = Chiaro;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            Width = 640; Height = 420; MinWidth = 360; MinHeight = 200;
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = TESTA, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
            Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(Stili));

            var griglia = new Grid();
            griglia.RowDefinitions.Add(new RowDefinition { Height = new GridLength(TESTA) });
            griglia.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var testa = new Grid { Margin = new Thickness(14, 0, 8, 0) };
            testa.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            testa.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            testa.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            testa.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            icona = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            var testi = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
            titolo = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Chiaro, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            dettagli = new TextBlock { FontSize = 12, Foreground = Tenue, Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            testi.Children.Add(titolo); testi.Children.Add(dettagli);
            var apri = new Button { Content = "Apri", Style = (Style)Resources["Pulsante"], Margin = new Thickness(10, 0, 6, 0), ToolTip = "Apri con l'app predefinita (Invio)" };
            var chiudi = new Button { Content = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11, Style = (Style)Resources["Pulsante"], ToolTip = "Chiudi (Spazio o Esc)" };
            WindowChrome.SetIsHitTestVisibleInChrome(apri, true);
            WindowChrome.SetIsHitTestVisibleInChrome(chiudi, true);
            apri.Click += (s, e) => ApriFile();
            chiudi.Click += (s, e) => Anteprime.Chiudi();
            Grid.SetColumn(testi, 1); Grid.SetColumn(apri, 2); Grid.SetColumn(chiudi, 3);
            testa.Children.Add(icona); testa.Children.Add(testi); testa.Children.Add(apri); testa.Children.Add(chiudi);

            corpo = new ContentControl { Focusable = false };
            var fondoCorpo = new Border { Background = Fondo, Child = corpo };
            Grid.SetRow(fondoCorpo, 1);
            griglia.Children.Add(testa); griglia.Children.Add(fondoCorpo);
            Content = griglia;

            // Spazio, Esc e Invio li gestisce l'aggancio alla tastiera: qui non devono fare altro (per esempio premere "Apri")
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Space || e.Key == Key.Escape || e.Key == Key.Enter)
                {
                    e.Handled = true;
                    if (!Aggancio.Attivo) { if (e.Key == Key.Enter) ApriFile(); else Anteprime.Chiudi(); }
                }
            };
            SourceInitialized += (s, e) =>
            {
                Hwnd = new WindowInteropHelper(this).Handle;
                int v = 2; DwmSetWindowAttribute(Hwnd, 33, ref v, 4);       // angoli arrotondati di Windows 11
                v = 1; DwmSetWindowAttribute(Hwnd, 20, ref v, 4);           // tema scuro
                v = 0x00403A3A; DwmSetWindowAttribute(Hwnd, 34, ref v, 4);  // bordo sottile scuro
            };
        }

        // ---------- aprire / chiudere ----------
        public void MostraFile(string file, IntPtr origine)
        {
            // le parti asincrone (PDF) devono tornare sul filo della finestra
            if (!(SynchronizationContext.Current is DispatcherSynchronizationContext)) SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
            Svuota();
            File = file; Origine = origine;
            Cronometro = Stopwatch.StartNew(); MsPronta = -1; MsPrimo = -1; Tipo = "";
            annulla = new CancellationTokenSource();
            bool cartella = Directory.Exists(file);
            titolo.Text = file.Length <= 3 ? file : Path.GetFileName(file);
            icona.Source = Icone.Di(new Riga { Percorso = file, Cartella = cartella });
            dettagliBase = cartella ? "Cartella" : Descrivi(file);
            dettagli.Text = dettagliBase;
            CalcolaSchermo(origine);

            Size voluta;
            FrameworkElement el;
            try { el = Crea(file, cartella, out voluta); }
            catch (Exception e) { el = Generico(file, cartella, out voluta, e.Message); }
            corpo.Content = el;
            Ridimensiona(voluta, !IsVisible);
            if (!IsVisible) Show();
        }

        public void Chiudi()
        {
            Svuota();
            if (IsVisible) Hide();
            File = null; Origine = IntPtr.Zero;
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => { if (!IsVisible) GC.Collect(); }));
        }

        void Svuota()
        {
            try { annulla?.Cancel(); } catch { }
            var p = pulisci; pulisci = null;
            try { p?.Invoke(); } catch { }
            corpo.Content = null;
        }

        public void ApriFile()
        {
            var f = File;
            if (f == null) return;
            try { Process.Start(new ProcessStartInfo(f) { UseShellExecute = true }); } catch (Exception e) { Diario("anteprima: non si apre " + f + ": " + e.Message); }
            Anteprime.Chiudi();
        }

        void Pronto(string tipo, string extra = null)
        {
            if (MsPronta >= 0) return;
            MsPronta = Cronometro.Elapsed.TotalMilliseconds;
            if (MsPrimo < 0) MsPrimo = MsPronta;
            Tipo = tipo;
            if (!string.IsNullOrEmpty(extra)) dettagli.Text = dettagliBase + " · " + extra;
            Diario($"anteprima {tipo} in {MsPronta:N0} ms: {File}");
        }

        void Extra(string extra) => dettagli.Text = string.IsNullOrEmpty(extra) ? dettagliBase : dettagliBase + " · " + extra;

        static string Descrivi(string f)
        {
            try
            {
                var fi = new FileInfo(f);
                return Misura(fi.Length) + " · " + fi.LastWriteTime.ToString("dd/MM/yyyy HH:mm");
            }
            catch { return ""; }
        }

        public static string Misura(long b)
        {
            if (b < 1024) return b + " byte";
            string[] u = { "KB", "MB", "GB", "TB" };
            double v = b; int i = -1;
            do { v /= 1024; i++; } while (v >= 1024 && i < u.Length - 1);
            return v.ToString(v < 10 ? "0.0" : "0") + " " + u[i];
        }

        // ---------- misure e posizione ----------
        RETT area;
        void CalcolaSchermo(IntPtr origine)
        {
            IntPtr mon;
            if (origine != IntPtr.Zero) mon = MonitorFromWindow(origine, 2);
            else { GetCursorPos(out var p); mon = MonitorFromPoint(p, 2); }
            var info = new INFOMONITOR { cbSize = Marshal.SizeOf<INFOMONITOR>() };
            GetMonitorInfo(mon, ref info);
            area = info.lavoro;
            var src = PresentationSource.FromVisual(this);
            if (src?.CompositionTarget != null) scala = src.CompositionTarget.TransformToDevice.M11;
            else { using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) scala = g.DpiX / 96.0; }
            massimo = new Size((area.R - area.L) / scala * 0.8, (area.B - area.T) / scala * 0.8);
        }

        public double Scala => scala;

        // contenuto = misura voluta del contenuto (senza la barra in alto), in DIP
        void Ridimensiona(Size contenuto, bool centra)
        {
            double maxH = massimo.Height - TESTA;
            double k = Math.Min(1, Math.Min(massimo.Width / Math.Max(1, contenuto.Width), maxH / Math.Max(1, contenuto.Height)));
            double w = Math.Max(420, contenuto.Width * k), h = Math.Max(240, contenuto.Height * k) + TESTA;
            double cx = Left + ActualWidth / 2, cy = Top + ActualHeight / 2;
            Width = w; Height = h;
            if (Posizione is Point fisso) { Left = fisso.X; Top = fisso.Y; return; }
            if (centra || !IsVisible)
            {
                cx = (area.L + area.R) / 2.0 / scala; cy = (area.T + area.B) / 2.0 / scala;
            }
            Left = cx - w / 2; Top = cy - h / 2;
            // dentro lo schermo
            Left = Math.Max(area.L / scala, Math.Min(Left, area.R / scala - w));
            Top = Math.Max(area.T / scala, Math.Min(Top, area.B / scala - h));
        }

        // ---------- scelta del tipo ----------
        FrameworkElement Crea(string f, bool cartella, out Size voluta)
        {
            if (cartella) return Cartella(f, out voluta);
            string ext = Path.GetExtension(f).TrimStart('.');
            if (IMMAGINI.Contains(ext)) return Immagine(f, ext, out voluta);
            if (VIDEO.Contains(ext)) return Media(f, true, out voluta);
            if (AUDIO.Contains(ext)) return Media(f, false, out voluta);
            if (ext.Equals("pdf", StringComparison.OrdinalIgnoreCase)) return Pdf(f, out voluta);
            if (TESTI.Contains(ext) || Path.GetFileName(f).Equals("dockerfile", StringComparison.OrdinalIgnoreCase)) return Testo(f, out voluta);
            if (ARCHIVI.Contains(ext)) return Zip(f, out voluta);
            var g = Ospite.GestoreDi(f);
            if (g != Guid.Empty) return GestoreWindows(f, g, ext, out voluta);
            if (SembraTesto(f)) return Testo(f, out voluta);
            return Generico(f, false, out voluta, null);
        }

        static TextBlock Caricamento() => new TextBlock { Text = "Caricamento…", Foreground = Tenue, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        void SuUi(Action a) => Dispatcher.BeginInvoke(a);

        // ---------- foto ----------
        FrameworkElement Immagine(string f, string ext, out Size voluta)
        {
            int w = 0, h = 0, orient = 1, fotogrammi = 1;
            try
            {
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                    var fr = dec.Frames[0];
                    w = fr.PixelWidth; h = fr.PixelHeight;
                    if (dec is GifBitmapDecoder) fotogrammi = dec.Frames.Count;
                    try { if (fr.Metadata is BitmapMetadata md && md.GetQuery("System.Photo.Orientation") is object o) orient = Convert.ToInt32(o); } catch { }
                }
            }
            catch
            {
                // Windows non ha il codec: miniatura di Esplora file, se c'e
                var mini = Guscio.Miniatura(f, 1024);
                if (mini == null) return Generico(f, false, out voluta, "formato di immagine non leggibile");
                voluta = new Size(mini.PixelWidth / scala, mini.PixelHeight / scala);
                Pronto("immagine (miniatura)");
                return new Image { Source = mini, Stretch = Stretch.Uniform, Margin = new Thickness(8) };
            }
            bool ruotata = orient >= 5 && orient <= 8;
            int vw = ruotata ? h : w, vh = ruotata ? w : h;
            voluta = new Size(vw / scala + 16, vh / scala + 16);
            Extra(w + " × " + h + (fotogrammi > 1 ? " · animata" : ""));

            var img = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(8) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var g = new Grid();
            var attesa = Caricamento();
            g.Children.Add(img); g.Children.Add(attesa);
            var t = annulla.Token;
            int maxLato = (int)Math.Max(area.R - area.L, area.B - area.T);
            DispatcherTimer anima = null;

            if (fotogrammi > 1)
            {
                Task.Run(() => LeggiGif(f, t), t).ContinueWith(r => SuUi(() =>
                {
                    if (t.IsCancellationRequested) return;
                    g.Children.Remove(attesa);
                    if (r.Status != TaskStatus.RanToCompletion || r.Result == null) { attesa.Text = "GIF non leggibile"; g.Children.Add(attesa); Pronto("gif"); return; }
                    anima = AvviaGif(r.Result, img);
                    Pronto("gif animata");
                }));
            }
            else
            {
                // la miniatura di Windows se la foto vera tarda (foto grandi, RAW)
                Task.Run(() => Guscio.Miniatura(f, 512, true), t).ContinueWith(r => SuUi(() =>
                {
                    if (!t.IsCancellationRequested && img.Source == null && r.Status == TaskStatus.RanToCompletion && r.Result != null) { img.Source = r.Result; attesa.Visibility = Visibility.Collapsed; MsPrimo = Cronometro.Elapsed.TotalMilliseconds; }
                }));
                Task.Run(() => Decodifica(f, w, h, orient, maxLato), t).ContinueWith(r => SuUi(() =>
                {
                    if (t.IsCancellationRequested) return;
                    g.Children.Remove(attesa);
                    if (r.Status == TaskStatus.RanToCompletion && r.Result != null) img.Source = r.Result;
                    else if (img.Source == null) { attesa.Text = "Immagine non leggibile"; g.Children.Add(attesa); }
                    Pronto("immagine");
                }));
            }
            pulisci = () => { anima?.Stop(); img.Source = null; };
            return g;
        }

        static BitmapSource Decodifica(string f, int w, int h, int orient, int maxLato)
        {
            using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.StreamSource = fs;
                if (w > maxLato || h > maxLato) { if (w >= h) bi.DecodePixelWidth = maxLato; else bi.DecodePixelHeight = maxLato; }
                bi.EndInit();
                bi.Freeze();
                if (orient <= 1 || orient > 8) return bi;
                var tg = new TransformGroup();
                if (orient == 2 || orient == 4 || orient == 5 || orient == 7) tg.Children.Add(new ScaleTransform(orient == 4 ? 1 : -1, orient == 4 ? -1 : 1));
                double gradi = orient == 3 ? 180 : (orient == 6 || orient == 5) ? 90 : (orient == 8 || orient == 7) ? 270 : 0;
                if (gradi != 0) tg.Children.Add(new RotateTransform(gradi));
                var tb = new TransformedBitmap(bi, tg);
                tb.Freeze();
                return tb;
            }
        }

        // GIF animate: fotogrammi gia convertiti in BGRA, composti al volo in una WriteableBitmap
        sealed class Gif { public int W, H; public List<Fotogramma> F = new List<Fotogramma>(); }
        sealed class Fotogramma { public byte[] Px; public int X, Y, W, H, Ritardo, Smaltimento; }

        static Gif LeggiGif(string f, CancellationToken t)
        {
            using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var dec = new GifBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var g = new Gif();
                try { g.W = Convert.ToInt32(dec.Metadata.GetQuery("/logscrdesc/Width")); g.H = Convert.ToInt32(dec.Metadata.GetQuery("/logscrdesc/Height")); } catch { }
                if (g.W <= 0 || g.H <= 0) { g.W = dec.Frames[0].PixelWidth; g.H = dec.Frames[0].PixelHeight; }
                long totale = 0;
                foreach (var fr in dec.Frames)
                {
                    t.ThrowIfCancellationRequested();
                    var md = fr.Metadata as BitmapMetadata;
                    int Q(string q, int d) { try { var o = md?.GetQuery(q); return o == null ? d : Convert.ToInt32(o); } catch { return d; } }
                    var conv = new FormatConvertedBitmap(fr, PixelFormats.Bgra32, null, 0);
                    var x = new Fotogramma { W = conv.PixelWidth, H = conv.PixelHeight, X = Q("/imgdesc/Left", 0), Y = Q("/imgdesc/Top", 0), Ritardo = Q("/grctlext/Delay", 10) * 10, Smaltimento = Q("/grctlext/Disposal", 0) };
                    if (x.Ritardo < 20) x.Ritardo = 100;
                    x.Px = new byte[x.W * x.H * 4];
                    conv.CopyPixels(x.Px, x.W * 4, 0);
                    totale += x.Px.Length;
                    g.F.Add(x);
                    if (totale > 300L << 20) break;   // GIF enormi: ci si ferma qui
                }
                return g;
            }
        }

        static DispatcherTimer AvviaGif(Gif g, Image img)
        {
            var tela = new byte[g.W * g.H * 4];
            byte[] salvato = null;
            var wb = new WriteableBitmap(g.W, g.H, 96, 96, PixelFormats.Bgra32, null);
            img.Source = wb;
            int i = 0;
            Fotogramma prec = null;
            var timer = new DispatcherTimer(DispatcherPriority.Render);
            void Passo()
            {
                if (prec != null)
                {
                    if (prec.Smaltimento == 2) Rettangolo(tela, g.W, g.H, prec, null);
                    else if (prec.Smaltimento == 3 && salvato != null) Array.Copy(salvato, tela, tela.Length);
                }
                var fr = g.F[i];
                if (fr.Smaltimento == 3) salvato = (byte[])tela.Clone();
                Rettangolo(tela, g.W, g.H, fr, fr.Px);
                wb.WritePixels(new Int32Rect(0, 0, g.W, g.H), tela, g.W * 4, 0);
                prec = fr;
                timer.Interval = TimeSpan.FromMilliseconds(fr.Ritardo);
                i = (i + 1) % g.F.Count;
                if (i == 0) prec = null;
                if (i == 0) Array.Clear(tela, 0, tela.Length);
            }
            timer.Tick += (s, e) => Passo();
            Passo();
            timer.Start();
            return timer;
        }

        // copia i pixel non trasparenti del fotogramma nella tela (px null = cancella la zona)
        static void Rettangolo(byte[] tela, int W, int H, Fotogramma fr, byte[] px)
        {
            for (int y = 0; y < fr.H; y++)
            {
                int ty = fr.Y + y; if (ty < 0 || ty >= H) continue;
                for (int x = 0; x < fr.W; x++)
                {
                    int tx = fr.X + x; if (tx < 0 || tx >= W) continue;
                    int d = (ty * W + tx) * 4;
                    if (px == null) { tela[d] = tela[d + 1] = tela[d + 2] = tela[d + 3] = 0; continue; }
                    int s = (y * fr.W + x) * 4;
                    if (px[s + 3] == 0) continue;
                    tela[d] = px[s]; tela[d + 1] = px[s + 1]; tela[d + 2] = px[s + 2]; tela[d + 3] = px[s + 3];
                }
            }
        }

        // ---------- video e audio (Media Foundation di Windows) ----------
        FrameworkElement Media(string f, bool video, out Size voluta)
        {
            var pr = Guscio.LeggiProprieta(f);
            var me = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform, Volume = volume, ScrubbingEnabled = false };
            var radice = new Grid();
            radice.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            radice.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var miniatura = new Image { Stretch = Stretch.Uniform };
            var avviso = new TextBlock { Foreground = Tenue, FontSize = 13, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20), Visibility = Visibility.Collapsed };
            var t = annulla.Token;

            if (video)
            {
                double w = pr.Larghezza > 0 ? pr.Larghezza : 1280, h = pr.Altezza > 0 ? pr.Altezza : 720;
                int rot = Guscio.RotazioneVideo(f);   // i video verticali dell'iPhone sono salvati orizzontali con la rotazione a parte
                if (rot == 90 || rot == 270) { var s = w; w = h; h = s; }
                voluta = new Size(w / scala, h / scala + 52);
                var area = new Grid { Background = Brushes.Black };
                if (rot != 0) me.LayoutTransform = new RotateTransform(rot);
                area.Children.Add(miniatura); area.Children.Add(me); area.Children.Add(avviso);
                radice.Children.Add(area);
                if (pr.Larghezza > 0) Extra(pr.Larghezza + " × " + pr.Altezza + (pr.Durata.TotalSeconds > 0 ? " · " + Tempo(pr.Durata) : ""));
                Task.Run(() => Guscio.Miniatura(f, 1024, true), t).ContinueWith(r => SuUi(() => { if (!t.IsCancellationRequested && r.Status == TaskStatus.RanToCompletion) miniatura.Source = r.Result; }));
            }
            else
            {
                voluta = new Size(640, 290);
                var riga = new Grid { Margin = new Thickness(22) };
                riga.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                riga.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var copertina = new Border { Width = 190, Height = 190, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromRgb(0x24, 0x24, 0x2C)), ClipToBounds = true };
                copertina.Child = miniatura;
                var testi = new StackPanel { Margin = new Thickness(22, 4, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                testi.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(pr.Titolo) ? Path.GetFileNameWithoutExtension(f) : pr.Titolo, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Chiaro, TextWrapping = TextWrapping.Wrap });
                if (!string.IsNullOrWhiteSpace(pr.Artista)) testi.Children.Add(new TextBlock { Text = pr.Artista, FontSize = 14, Foreground = Chiaro, Margin = new Thickness(0, 6, 0, 0) });
                if (!string.IsNullOrWhiteSpace(pr.Album)) testi.Children.Add(new TextBlock { Text = pr.Album, FontSize = 13, Foreground = Tenue, Margin = new Thickness(0, 2, 0, 0) });
                if (pr.Durata.TotalSeconds > 0) testi.Children.Add(new TextBlock { Text = Tempo(pr.Durata), FontSize = 13, Foreground = Tenue, Margin = new Thickness(0, 8, 0, 0) });
                testi.Children.Add(avviso);
                Grid.SetColumn(testi, 1);
                riga.Children.Add(copertina); riga.Children.Add(testi); riga.Children.Add(me);
                me.Visibility = Visibility.Collapsed;
                radice.Children.Add(riga);
                Task.Run(() => Guscio.Miniatura(f, 256), t).ContinueWith(r => SuUi(() => { if (!t.IsCancellationRequested && r.Status == TaskStatus.RanToCompletion) miniatura.Source = r.Result; }));
            }

            // comandi: play/pausa, avanzamento, tempo, volume
            var barra = new Grid { Margin = new Thickness(12, 8, 14, 10) };
            foreach (var c in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto }) barra.ColumnDefinitions.Add(new ColumnDefinition { Width = c });
            var play = new Button { Content = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Style = (Style)Resources["Pulsante"], Focusable = false };
            var avanza = new Slider { Style = (Style)Resources["Cursore"], Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), IsMoveToPointEnabled = true, Focusable = false };
            var tempo = new TextBlock { Foreground = Tenue, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0), Text = "0:00" };
            var altop = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Foreground = Tenue, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            var vol = new Slider { Style = (Style)Resources["Cursore"], Minimum = 0, Maximum = 1, Value = volume, Width = 80, VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true, Focusable = false };
            Grid.SetColumn(avanza, 1); Grid.SetColumn(tempo, 2); Grid.SetColumn(altop, 3); Grid.SetColumn(vol, 4);
            barra.Children.Add(play); barra.Children.Add(avanza); barra.Children.Add(tempo); barra.Children.Add(altop); barra.Children.Add(vol);
            Grid.SetRow(barra, 1);
            radice.Children.Add(barra);

            bool suona = true, aggiorno = false;
            var orologio = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (s, e) =>
            {
                if (!me.NaturalDuration.HasTimeSpan) return;
                aggiorno = true; avanza.Value = me.Position.TotalSeconds; aggiorno = false;
                tempo.Text = Tempo(me.Position) + " / " + Tempo(me.NaturalDuration.TimeSpan);
            }, Dispatcher);
            orologio.Stop();
            avanza.ValueChanged += (s, e) => { if (!aggiorno && me.NaturalDuration.HasTimeSpan) me.Position = TimeSpan.FromSeconds(avanza.Value); };
            vol.ValueChanged += (s, e) => { volume = vol.Value; me.Volume = volume; };
            play.Click += (s, e) =>
            {
                if (suona) { me.Pause(); play.Content = ""; } else { me.Play(); play.Content = ""; }
                suona = !suona;
            };
            me.MediaOpened += (s, e) =>
            {
                if (me.NaturalDuration.HasTimeSpan) avanza.Maximum = Math.Max(0.1, me.NaturalDuration.TimeSpan.TotalSeconds);
                if (video && me.NaturalVideoWidth > 0)
                {
                    miniatura.Visibility = Visibility.Collapsed;
                    if (pr.Larghezza <= 0) Ridimensiona(new Size(me.NaturalVideoWidth / scala, me.NaturalVideoHeight / scala + 52), false);
                }
                orologio.Start();
                Pronto(video ? "video" : "audio", me.NaturalDuration.HasTimeSpan ? (video ? me.NaturalVideoWidth + " × " + me.NaturalVideoHeight + " · " : "") + Tempo(me.NaturalDuration.TimeSpan) : null);
            };
            me.MediaEnded += (s, e) => { me.Position = TimeSpan.Zero; me.Pause(); suona = false; play.Content = ""; };
            me.MediaFailed += (s, e) =>
            {
                avviso.Text = "Questo file non si riesce a riprodurre con i codec di Windows.\n" + (e.ErrorException?.Message ?? "");
                avviso.Visibility = Visibility.Visible;
                barra.Visibility = Visibility.Collapsed;
                Pronto(video ? "video (non riproducibile)" : "audio (non riproducibile)");
            };
            me.Source = new Uri(f);
            me.Play();
            pulisci = () =>
            {
                orologio.Stop();
                try { me.Stop(); me.Close(); } catch { }
                me.Source = null;
                miniatura.Source = null;
            };
            return radice;
        }

        static string Tempo(TimeSpan t) => t.TotalHours >= 1 ? ((int)t.TotalHours) + t.ToString("\\:mm\\:ss") : ((int)t.TotalMinutes) + t.ToString("\\:ss");

        // ---------- PDF ----------
        FrameworkElement Pdf(string f, out Size voluta)
        {
            voluta = new Size(Math.Min(860, massimo.Width), massimo.Height);
            var g = new Grid();
            var attesa = Caricamento();
            g.Children.Add(attesa);
            var t = annulla.Token;
            double larg = Math.Min(860, massimo.Width) - 48;
            VistaPdf pdf = null;
            pulisci = () => { pdf?.Dispose(); pdf = null; };
            Avvia();
            return g;

            async void Avvia()
            {
                try
                {
                    pdf = await VistaPdf.Apri(f, larg, scala, t);
                    if (t.IsCancellationRequested) { pdf.Dispose(); return; }
                    g.Children.Clear();
                    g.Children.Add(pdf.Elemento);
                    Pronto("pdf", pdf.NumeroPagine + (pdf.NumeroPagine == 1 ? " pagina" : " pagine"));
                }
                catch (Exception e)
                {
                    if (t.IsCancellationRequested) return;
                    // con la libreria di Windows non va (per esempio PDF con password): prova il gestore di anteprima registrato
                    var gest = Ospite.GestoreDi(f);
                    if (gest != Guid.Empty)
                    {
                        g.Children.Clear();
                        var el = GestoreWindows(f, gest, "pdf", out _);
                        g.Children.Add(el);
                    }
                    else { attesa.Text = "PDF non leggibile: " + e.Message; Pronto("pdf (errore)"); }
                }
            }
        }

        // ---------- testo e codice ----------
        const int MAX_TESTO = 2 << 20;

        FrameworkElement Testo(string f, out Size voluta)
        {
            var (testo, tagliato, codifica) = LeggiTesto(f);
            int righe = 1, lunga = 0, corrente = 0;
            foreach (char c in testo)
            {
                if (c == '\n') { righe++; if (corrente > lunga) lunga = corrente; corrente = 0; }
                else if (c != '\r') corrente++;
            }
            if (corrente > lunga) lunga = corrente;
            voluta = new Size(Math.Max(560, Math.Min(lunga, 160) * 7.6 + 56), Math.Max(300, Math.Min(righe, 60) * 17.5 + 40));
            var tb = new TextBox
            {
                Text = testo, IsReadOnly = true, IsUndoEnabled = false, AcceptsReturn = true, AcceptsTab = true,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, Foreground = Chiaro, Background = Fondo,
                BorderThickness = new Thickness(0), Padding = new Thickness(14, 10, 14, 10), TextWrapping = TextWrapping.NoWrap,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                SelectionBrush = new SolidColorBrush(Finestra.Accento), CaretBrush = Brushes.Transparent
            };
            pulisci = () => tb.Text = "";
            Pronto("testo", codifica + " · " + righe.ToString("N0") + (righe == 1 ? " riga" : " righe") + (tagliato ? " · primi 2 MB" : ""));
            return tb;
        }

        static (string, bool, string) LeggiTesto(string f)
        {
            byte[] b;
            bool tagliato;
            using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                tagliato = fs.Length > MAX_TESTO;
                b = new byte[Math.Min(fs.Length, MAX_TESTO)];
                int letti = 0, n;
                while (letti < b.Length && (n = fs.Read(b, letti, b.Length - letti)) > 0) letti += n;
                if (letti < b.Length) Array.Resize(ref b, letti);
            }
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return (Encoding.UTF8.GetString(b, 3, b.Length - 3), tagliato, "UTF-8");
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return (Encoding.Unicode.GetString(b, 2, (b.Length - 2) & ~1), tagliato, "UTF-16");
            if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return (Encoding.BigEndianUnicode.GetString(b, 2, (b.Length - 2) & ~1), tagliato, "UTF-16 BE");
            // UTF-16 senza BOM: tanti zeri nelle posizioni dispari
            int zeriDispari = 0, campione = Math.Min(b.Length, 4096);
            for (int i = 1; i < campione; i += 2) if (b[i] == 0) zeriDispari++;
            if (campione > 16 && zeriDispari > campione / 4) return (Encoding.Unicode.GetString(b, 0, b.Length & ~1), tagliato, "UTF-16");
            int fine = b.Length;
            if (tagliato) { int nl = Array.LastIndexOf(b, (byte)'\n'); if (nl > 0) fine = nl + 1; }
            try { return (new UTF8Encoding(false, true).GetString(b, 0, fine), tagliato, "UTF-8"); }
            catch { return (Encoding.GetEncoding(1252).GetString(b, 0, fine), tagliato, "Windows-1252"); }
        }

        static bool SembraTesto(string f)
        {
            try
            {
                var fi = new FileInfo(f);
                if (fi.Length == 0 || fi.Length > 50L << 20) return false;
                var b = new byte[Math.Min(fi.Length, 4096)];
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) fs.Read(b, 0, b.Length);
                if (b.Length >= 2 && (b[0] == 0xFF && b[1] == 0xFE || b[0] == 0xFE && b[1] == 0xFF)) return true;
                int strani = 0;
                foreach (var x in b) { if (x == 0) return false; if (x < 9 || (x > 13 && x < 32)) strani++; }
                return strani < b.Length / 50;
            }
            catch { return false; }
        }

        // ---------- zip ----------
        sealed class Voce { public string Nome { get; set; } public string Misura { get; set; } public ImageSource Icona { get; set; } }

        FrameworkElement Zip(string f, out Size voluta)
        {
            voluta = new Size(680, 520);
            var g = new Grid();
            var attesa = Caricamento();
            var lista = ListaVoci();
            g.Children.Add(lista); g.Children.Add(attesa);
            var t = annulla.Token;
            Task.Run(() =>
            {
                var voci = new List<Voce>();
                long totale = 0; int file = 0;
                using (var z = ZipFile.OpenRead(f))
                {
                    foreach (var e in z.Entries)
                    {
                        if (t.IsCancellationRequested) return (voci, 0L, 0);
                        bool dir = e.FullName.EndsWith("/");
                        if (!dir) { file++; totale += e.Length; }
                        if (voci.Count < 5000) voci.Add(new Voce { Nome = e.FullName, Misura = dir ? "" : Misura(e.Length) });
                    }
                }
                return (voci, totale, file);
            }, t).ContinueWith(r => SuUi(() =>
            {
                if (t.IsCancellationRequested) return;
                g.Children.Remove(attesa);
                if (r.Status != TaskStatus.RanToCompletion) { attesa.Text = "Archivio non leggibile"; g.Children.Add(attesa); Pronto("zip (errore)"); return; }
                var (voci, totale, file) = r.Result;
                lista.ItemsSource = voci;
                Pronto("zip", file.ToString("N0") + " file · " + Misura(totale) + " non compressi");
            }));
            pulisci = () => lista.ItemsSource = null;
            return g;
        }

        ListBox ListaVoci()
        {
            var l = new ListBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Chiaro, Padding = new Thickness(10, 8, 6, 8), HorizontalContentAlignment = HorizontalAlignment.Stretch, Focusable = false };
            l.SetValue(VirtualizingPanel.IsVirtualizingProperty, true);
            l.SetValue(VirtualizingPanel.VirtualizationModeProperty, VirtualizationMode.Recycling);
            l.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            l.ItemContainerStyle = (Style)Resources["Voce"];
            l.ItemTemplate = (DataTemplate)Resources["ModelloVoce"];
            return l;
        }

        // ---------- cartella ----------
        FrameworkElement Cartella(string f, out Size voluta)
        {
            voluta = new Size(620, 500);
            var radice = new Grid();
            radice.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            radice.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var cima = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 16, 18, 8) };
            var grande = new Image { Width = 56, Height = 56, Source = Guscio.Miniatura(f, 96) };
            var conto = new TextBlock { Text = "Conto file e cartelle…", Foreground = Chiaro, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
            cima.Children.Add(grande); cima.Children.Add(conto);
            var lista = ListaVoci();
            Grid.SetRow(lista, 1);
            radice.Children.Add(cima); radice.Children.Add(lista);

            // primi elementi (cartelle prima)
            var voci = new List<Voce>();
            try
            {
                var di = new DirectoryInfo(f);
                var tutti = di.EnumerateFileSystemInfos().Take(2000).ToList();
                foreach (var x in tutti.OrderBy(x => (x.Attributes & FileAttributes.Directory) == 0).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).Take(300))
                {
                    bool dir = (x.Attributes & FileAttributes.Directory) != 0;
                    voci.Add(new Voce { Nome = x.Name, Misura = dir ? "" : Misura(((FileInfo)x).Length), Icona = Icone.Di(new Riga { Percorso = x.FullName, Cartella = dir }) });
                }
            }
            catch (Exception e) { conto.Text = "Non si può leggere: " + e.Message; }
            lista.ItemsSource = voci;
            Pronto("cartella");

            // conteggio completo in sottofondo (si ferma se chiudo)
            var t = annulla.Token;
            long file = 0, cartelle = 0, byte_ = 0;
            bool finito = false;
            var aggiorna = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (s, e) => Scrivi(), Dispatcher);
            void Scrivi() => conto.Text = file.ToString("N0") + (file == 1 ? " file, " : " file, ") + cartelle.ToString("N0") + (cartelle == 1 ? " cartella" : " cartelle") + " · " + Misura(byte_) + (finito ? "" : "  (sto contando…)");
            new Thread(() =>
            {
                var pila = new Stack<string>();
                pila.Push(f);
                while (pila.Count > 0 && !t.IsCancellationRequested)
                {
                    var d = pila.Pop();
                    try
                    {
                        foreach (var x in new DirectoryInfo(d).EnumerateFileSystemInfos())
                        {
                            if (t.IsCancellationRequested) return;
                            if ((x.Attributes & FileAttributes.Directory) != 0)
                            {
                                Interlocked.Increment(ref cartelle);
                                if ((x.Attributes & FileAttributes.ReparsePoint) == 0) pila.Push(x.FullName);
                            }
                            else { Interlocked.Increment(ref file); Interlocked.Add(ref byte_, ((FileInfo)x).Length); }
                        }
                    }
                    catch { }
                }
                if (t.IsCancellationRequested) return;
                finito = true;
                SuUi(() => { aggiorna.Stop(); if (!t.IsCancellationRequested) Scrivi(); });
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Conto cartella" }.Start();
            aggiorna.Start();
            pulisci = () => { aggiorna.Stop(); lista.ItemsSource = null; };
            return radice;
        }

        // ---------- gestore di anteprima di Windows (Word, Excel, PowerPoint...) ----------
        FrameworkElement GestoreWindows(string f, Guid clsid, string ext, out Size voluta)
        {
            ext = ext.ToLowerInvariant();
            if (ext.StartsWith("doc") || ext == "rtf" || ext == "odt" || ext == "pdf") voluta = new Size(900, 1000);
            else if (ext.StartsWith("ppt") || ext == "odp") voluta = new Size(1120, 700);
            else voluta = new Size(1100, 760);
            var g = new Grid();
            var attesa = Caricamento();
            var o = new Ospite(f, clsid);
            g.Children.Add(o); g.Children.Add(attesa);
            var t = annulla.Token;
            // si carica quando la finestra e gia a schermo (il gestore vuole una finestra vera)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (t.IsCancellationRequested) return;
                bool ok = o.Carica();
                g.Children.Remove(attesa);
                if (!ok)
                {
                    g.Children.Remove(o);
                    o.Scarica();
                    g.Children.Add(Generico(f, false, out _, o.Errore));
                }
                Pronto(ok ? "gestore di Windows" : "gestore di Windows (errore)");
            }));
            pulisci = () => { o.Scarica(); o.Dispose(); };
            return g;
        }

        // ---------- tutto il resto ----------
        FrameworkElement Generico(string f, bool cartella, out Size voluta, string nota)
        {
            voluta = new Size(560, 330);
            var riga = new Grid { Margin = new Thickness(26) };
            riga.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            riga.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var img = new Image { Width = 160, Height = 160, VerticalAlignment = VerticalAlignment.Top, Source = Guscio.Miniatura(f, 256) };
            var testi = new StackPanel { Margin = new Thickness(24, 6, 0, 0) };
            testi.Children.Add(new TextBlock { Text = f.Length <= 3 ? f : Path.GetFileName(f), FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Chiaro, TextWrapping = TextWrapping.Wrap });
            void Riga(string a, string b) { if (!string.IsNullOrEmpty(b)) testi.Children.Add(new TextBlock { Text = a + "  " + b, FontSize = 13, Foreground = Tenue, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap }); }
            try
            {
                Riga("Tipo", Icone.Tipo(f, cartella));
                if (!cartella)
                {
                    var fi = new FileInfo(f);
                    Riga("Dimensione", Misura(fi.Length) + (fi.Length >= 1024 ? " (" + fi.Length.ToString("N0") + " byte)" : ""));
                    Riga("Creato", fi.CreationTime.ToString("dd/MM/yyyy HH:mm"));
                    Riga("Modificato", fi.LastWriteTime.ToString("dd/MM/yyyy HH:mm"));
                }
            }
            catch { }
            if (!string.IsNullOrEmpty(nota)) Riga("Nota", nota);
            var apri = new Button { Content = "Apri", Style = (Style)Resources["Pulsante"], HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(22, 6, 22, 6) };
            apri.Click += (s, e) => ApriFile();
            testi.Children.Add(apri);
            Grid.SetColumn(testi, 1);
            riga.Children.Add(img); riga.Children.Add(testi);
            Pronto("informazioni");
            return riga;
        }

        // ---------- stili ----------
        const string Stili = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='Pulsante' TargetType='Button'>
    <Setter Property='Foreground' Value='#ECECF1'/>
    <Setter Property='FontSize' Value='12.5'/>
    <Setter Property='Padding' Value='14,5'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border x:Name='b' CornerRadius='8' Background='#26FFFFFF' Padding='{TemplateBinding Padding}'>
            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#40FFFFFF'/></Trigger>
            <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='#55A78BFA'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='Cursore' TargetType='Slider'>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Slider'>
          <Grid Height='16'>
            <Border Height='4' CornerRadius='2' Background='#33FFFFFF' VerticalAlignment='Center'/>
            <Track x:Name='PART_Track'>
              <Track.DecreaseRepeatButton>
                <RepeatButton Command='Slider.DecreaseLarge' Focusable='False'>
                  <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Height='4' CornerRadius='2' Background='#A78BFA' VerticalAlignment='Center'/></ControlTemplate></RepeatButton.Template>
                </RepeatButton>
              </Track.DecreaseRepeatButton>
              <Track.IncreaseRepeatButton>
                <RepeatButton Command='Slider.IncreaseLarge' Focusable='False'>
                  <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template>
                </RepeatButton>
              </Track.IncreaseRepeatButton>
              <Track.Thumb>
                <Thumb Focusable='False'><Thumb.Template><ControlTemplate TargetType='Thumb'><Ellipse Width='12' Height='12' Fill='#ECECF1'/></ControlTemplate></Thumb.Template></Thumb>
              </Track.Thumb>
            </Track>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='Voce' TargetType='ListBoxItem'>
    <Setter Property='Padding' Value='6,2'/>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ListBoxItem'>
          <Border x:Name='b' CornerRadius='6' Background='Transparent' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#12FFFFFF'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <DataTemplate x:Key='ModelloVoce'>
    <Grid>
      <Grid.ColumnDefinitions><ColumnDefinition Width='Auto'/><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
      <Image Source='{Binding Icona}' Width='16' Height='16' Margin='0,0,8,0'/>
      <TextBlock Grid.Column='1' Text='{Binding Nome}' Foreground='#ECECF1' FontSize='12.5' TextTrimming='CharacterEllipsis'/>
      <TextBlock Grid.Column='2' Text='{Binding Misura}' Foreground='#8E8E99' FontSize='12' Margin='12,0,0,0'/>
    </Grid>
  </DataTemplate>
  <Style TargetType='ScrollBar'>
    <Setter Property='Background' Value='Transparent'/>
    <Style.Triggers>
      <Trigger Property='Orientation' Value='Vertical'>
        <Setter Property='Width' Value='8'/>
        <Setter Property='MinWidth' Value='8'/>
        <Setter Property='Template'>
          <Setter.Value>
            <ControlTemplate TargetType='ScrollBar'>
              <Track x:Name='PART_Track' IsDirectionReversed='True'>
                <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border CornerRadius='4' Margin='1' Background='#45FFFFFF'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
              </Track>
            </ControlTemplate>
          </Setter.Value>
        </Setter>
      </Trigger>
      <Trigger Property='Orientation' Value='Horizontal'>
        <Setter Property='Height' Value='8'/>
        <Setter Property='MinHeight' Value='8'/>
        <Setter Property='Template'>
          <Setter.Value>
            <ControlTemplate TargetType='ScrollBar'>
              <Track x:Name='PART_Track'>
                <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border CornerRadius='4' Margin='1' Background='#45FFFFFF'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
              </Track>
            </ControlTemplate>
          </Setter.Value>
        </Setter>
      </Trigger>
    </Style.Triggers>
  </Style>
</ResourceDictionary>";
    }
}
