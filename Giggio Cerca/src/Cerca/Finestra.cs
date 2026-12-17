using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace GiggioCerca
{
    // La finestrella di Alt+Spazio
    sealed class Finestra : Window
    {
        public static readonly Color Accento = Color.FromRgb(0xA7, 0x8B, 0xFA);
        static readonly Brush Tenue = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x99));
        static readonly Brush Chiaro = new SolidColorBrush(Color.FromRgb(0xEC, 0xEC, 0xF1));

        readonly TextBox casella;
        readonly TextBlock suggerimento, conteggio, filtroTesto;
        readonly ListBox lista;
        readonly Func<IFonte> fonte;
        ListaVirtuale dati;
        public static string[] Evidenzia = new string[0];
        int filtro;
        public Stopwatch DaTasto;
        public Action<string> Diario = _ => { };

        // ricerca in un filo a parte: tiene solo l'ultima richiesta
        readonly AutoResetEvent sveglia = new AutoResetEvent(false);
        string richiesta; int richiestaFiltro; int richiestaN;

        public Finestra(Func<IFonte> fonte)
        {
            this.fonte = fonte;
            Title = "Giggio Cerca";
            Width = 720; Height = 480;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; ShowActivated = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(Stili));

            var bordo = new Border
            {
                CornerRadius = new CornerRadius(16), Margin = new Thickness(14),
                Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x16, 0x16, 0x1B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = 0.55, Color = Colors.Black }
            };
            var griglia = new Grid { Margin = new Thickness(14, 10, 8, 10) };
            griglia.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            griglia.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            griglia.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // riga 1: lente + casella + filtro
            var testa = new Grid { Margin = new Thickness(0, 0, 6, 0) };
            testa.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            testa.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            testa.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var lente = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 17, Foreground = new SolidColorBrush(Accento), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 10, 0) };
            casella = new TextBox
            {
                FontSize = 19, Foreground = Chiaro, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                CaretBrush = new SolidColorBrush(Accento), VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0, 6, 0, 6),
                SelectionBrush = new SolidColorBrush(Accento)
            };
            suggerimento = new TextBlock { Text = "Cerca file e cartelle in tutti i dischi", FontSize = 19, Foreground = new SolidColorBrush(Color.FromRgb(0x5E, 0x5E, 0x68)), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
            filtroTesto = new TextBlock { FontSize = 12, Foreground = Tenue, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), ToolTip = "Tab: cambia filtro" };
            Grid.SetColumn(casella, 1); Grid.SetColumn(suggerimento, 1); Grid.SetColumn(filtroTesto, 2);
            testa.Children.Add(lente); testa.Children.Add(casella); testa.Children.Add(suggerimento); testa.Children.Add(filtroTesto);

            conteggio = new TextBlock { FontSize = 11.5, Foreground = Tenue, Margin = new Thickness(2, 4, 0, 6) };
            Grid.SetRow(conteggio, 1);

            lista = new ListBox
            {
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Chiaro,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, SelectionMode = SelectionMode.Single, Focusable = true
            };
            lista.SetValue(VirtualizingPanel.IsVirtualizingProperty, true);
            lista.SetValue(VirtualizingPanel.VirtualizationModeProperty, VirtualizationMode.Recycling);
            lista.SetValue(VirtualizingPanel.ScrollUnitProperty, ScrollUnit.Item);
            lista.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            lista.SetValue(ScrollViewer.CanContentScrollProperty, true);
            lista.ItemContainerStyle = (Style)Resources["Voce"];
            lista.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(VistaRiga)) };
            lista.ContextMenu = CreaMenu();
            Grid.SetRow(lista, 2);

            griglia.Children.Add(testa); griglia.Children.Add(conteggio); griglia.Children.Add(lista);
            bordo.Child = griglia;
            Content = bordo;

            casella.TextChanged += (s, e) => { suggerimento.Visibility = casella.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Cerca(); };
            casella.PreviewKeyDown += TastiCasella;
            lista.PreviewKeyDown += TastiLista;
            lista.PreviewTextInput += (s, e) =>
            {
                if (string.IsNullOrEmpty(e.Text) || e.Text == " " || char.IsControl(e.Text[0])) return;
                casella.Focus(); casella.SelectedText = ""; casella.AppendText(e.Text); casella.CaretIndex = casella.Text.Length; e.Handled = true;
            };
            lista.MouseDoubleClick += (s, e) =>
            {
                if (e.ChangedButton == MouseButton.Left && ItemsControl.ContainerFromElement(lista, (DependencyObject)e.OriginalSource) is ListBoxItem it && it.DataContext is Riga r)
                    Apri(r, false);
            };
            lista.PreviewMouseRightButtonDown += (s, e) =>
            {
                if (ItemsControl.ContainerFromElement(lista, (DependencyObject)e.OriginalSource) is ListBoxItem it) it.IsSelected = true;
            };
            // un clic fuori la chiude, ma non un clic sull'anteprima
            Deactivated += (s, e) => Dispatcher.BeginInvoke(new Action(() => { if (!lista.ContextMenu.IsOpen && !IsActive && GetForegroundWindow() != Aggancio.Vista) Nascondi(); }));
            lista.SelectionChanged += (s, e) => { if (Anteprime.DaCerca && lista.SelectedItem is Riga r) Anteprime.CambiaDaCerca(r.Percorso); };
            Activated += (s, e) => { if (DaTasto != null) { Diario($"finestrella aperta in {DaTasto.Elapsed.TotalMilliseconds:N0} ms"); DaTasto = null; } };
            AggiornaFiltro();
            new Thread(Cercatore) { IsBackground = true, Name = "Ricerca" }.Start();
        }

        ContextMenu CreaMenu()
        {
            var m = new ContextMenu { Style = (Style)Resources["Menu"] };
            MenuItem voce(string t, string tasto, Action<Riga> a)
            {
                var mi = new MenuItem { Header = t, InputGestureText = tasto, Style = (Style)Resources["VoceMenu"] };
                mi.Click += (s, e) => { if (lista.SelectedItem is Riga r) a(r); };
                m.Items.Add(mi);
                return mi;
            }
            voce("Apri percorso file", "Ctrl+Invio", r => Apri(r, true));
            voce("Apri", "Invio", r => Apri(r, false));
            voce("Copia percorso", "", r => { try { Clipboard.SetText(r.Percorso); } catch { } Nascondi(); });
            m.Closed += (s, e) => { if (!IsActive) Nascondi(); };
            return m;
        }

        // ---------- mostrare / nascondere ----------
        [DllImport("user32.dll")] static extern bool GetCursorPos(out PUNTO p);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(PUNTO p, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref INFOMONITOR info);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int tipo, out uint x, out uint y);
        [StructLayout(LayoutKind.Sequential)] struct PUNTO { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct RETT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct INFOMONITOR { public int cbSize; public RETT monitor, lavoro; public uint flags; }

        public void Mostra()
        {
            GetCursorPos(out var p);
            var mon = MonitorFromPoint(p, 2);
            var info = new INFOMONITOR { cbSize = Marshal.SizeOf<INFOMONITOR>() };
            GetMonitorInfo(mon, ref info);
            // il processo e "consapevole del DPI di sistema": WPF usa la scala del monitor principale
            double scala = 1;
            var src = PresentationSource.FromVisual(this);
            if (src?.CompositionTarget != null) scala = src.CompositionTarget.TransformToDevice.M11;
            else { using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) scala = g.DpiX / 96.0; }
            double larg = (info.lavoro.R - info.lavoro.L) / scala;
            Left = info.lavoro.L / scala + (larg - Width) / 2;
            Top = info.lavoro.T / scala + Math.Max(60, (info.lavoro.B - info.lavoro.T) / scala * 0.12);
            Show();
            Activate();
            SetForegroundWindow(new WindowInteropHelper(this).Handle);
            casella.Focus();
            Keyboard.Focus(casella);
            casella.SelectAll();
            if (casella.Text.Length > 0) Cerca();   // i file potrebbero essere cambiati
        }

        public void Nascondi() { if (IsVisible) Hide(); }

        // ---------- tastiera ----------
        void TastiCasella(object s, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Escape: if (Anteprime.Aperta) Anteprime.Chiudi(); else Nascondi(); e.Handled = true; break;
                case Key.Down:
                    if (lista.Items.Count > 0)
                    {
                        lista.SelectedIndex = Math.Min(lista.Items.Count - 1, lista.SelectedIndex < 0 ? 0 : lista.SelectedIndex + 1);
                        FuocoSuSelezionato();
                    }
                    e.Handled = true; break;
                case Key.Enter:
                    {
                        var r = lista.SelectedItem as Riga ?? (lista.Items.Count > 0 ? lista.Items[0] as Riga : null);
                        if (r != null) Apri(r, (Keyboard.Modifiers & ModifierKeys.Control) != 0);
                        e.Handled = true; break;
                    }
                case Key.Tab: CambiaFiltro((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1); e.Handled = true; break;
            }
        }

        void TastiLista(object s, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Escape: if (Anteprime.Aperta) Anteprime.Chiudi(); else Nascondi(); e.Handled = true; break;
                case Key.Enter: if (lista.SelectedItem is Riga r) Apri(r, (Keyboard.Modifiers & ModifierKeys.Control) != 0); e.Handled = true; break;
                case Key.Tab: CambiaFiltro((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1); casella.Focus(); e.Handled = true; break;
                case Key.Up: if (lista.SelectedIndex <= 0) { casella.Focus(); casella.CaretIndex = casella.Text.Length; e.Handled = true; } break;
                case Key.Space: if (lista.SelectedItem is Riga a) Anteprima?.Invoke(a); e.Handled = true; break;
                case Key.Back: casella.Focus(); casella.CaretIndex = casella.Text.Length; break;
            }
        }
        public Action<Riga> Anteprima;   // fase 8

        void FuocoSuSelezionato()
        {
            lista.ScrollIntoView(lista.SelectedItem);
            lista.UpdateLayout();
            if (lista.ItemContainerGenerator.ContainerFromIndex(lista.SelectedIndex) is ListBoxItem it) it.Focus();
        }

        void CambiaFiltro(int d)
        {
            filtro = (filtro + d + Motore.NomiFiltri.Length) % Motore.NomiFiltri.Length;
            AggiornaFiltro();
            Cerca();
        }
        void AggiornaFiltro() => filtroTesto.Text = Motore.NomiFiltri[filtro] + "  ⇥";

        // ---------- aprire ----------
        void Apri(Riga r, bool percorso)
        {
            if (r == null || r.Sparito) return;
            bool c = Directory.Exists(r.Percorso), f = !c && File.Exists(r.Percorso);
            if (!c && !f) { conteggio.Text = "Questo file non c'è più"; Cerca(); return; }
            try
            {
                if (percorso) Process.Start("explorer.exe", "/select,\"" + r.Percorso + "\"");
                else Process.Start(new ProcessStartInfo(r.Percorso) { UseShellExecute = true, WorkingDirectory = c ? r.Percorso : Path.GetDirectoryName(r.Percorso) });
                ThreadPool.QueueUserWorkItem(_ => { try { fonte()?.Aperto(r); } catch { } });
                Nascondi();
            }
            catch (Exception e) { conteggio.Text = "Non riesco ad aprirlo: " + e.Message; }
        }

        // ---------- ricerca ----------
        void Cerca()
        {
            lock (sveglia) { richiesta = casella.Text; richiestaFiltro = filtro; richiestaN++; }
            sveglia.Set();
        }

        void Cercatore()
        {
            int fatta = 0;
            while (true)
            {
                sveglia.WaitOne();
                while (true)
                {
                    string q; int f, n;
                    lock (sveglia) { q = richiesta; f = richiestaFiltro; n = richiestaN; }
                    if (n == fatta) break;
                    fatta = n;
                    var fo = fonte();
                    if (fo == null || !fo.Pronta) { Dispatcher.BeginInvoke(new Action(() => conteggio.Text = "L'indice si sta preparando…")); continue; }
                    if (string.IsNullOrWhiteSpace(q) && f == 0)
                    {
                        Dispatcher.BeginInvoke(new Action(() => { Mostra(null, 0, 0, null, q, 0); }));
                        continue;
                    }
                    try
                    {
                        var t = Stopwatch.StartNew();
                        var (tot, ms, mostrati) = fo.Cerca(q, f);
                        var primi = fo.Pagina(0, ListaVirtuale.PAGINA);
                        double totale = t.Elapsed.TotalMilliseconds;
                        lock (sveglia) if (richiestaN != n) continue;   // nel frattempo ho scritto altro
                        Dispatcher.BeginInvoke(new Action(() => Mostra(new ListaVirtuale(fo, mostrati, primi), tot, totale, fo.Tipo, q, mostrati)));
                    }
                    catch (Exception e) { Dispatcher.BeginInvoke(new Action(() => conteggio.Text = "Errore: " + e.Message)); }
                }
            }
        }

        void Mostra(ListaVirtuale l, int tot, double ms, string tipo, string q, int mostrati)
        {
            Evidenzia = Piega.Testo(q ?? "").Replace('/', '\\').Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                                .Where(w => w.IndexOfAny(new[] { '*', '?', '\\' }) < 0).ToArray();
            dati = l;
            lista.ItemsSource = l;
            if (l == null) { conteggio.Text = ""; return; }
            conteggio.Text = $"{tot:N0} risultat{(tot == 1 ? "o" : "i")}" + (mostrati < tot ? $" (si scorrono i primi {mostrati:N0})" : "") + $" · {ms:N0} ms" + (tipo == "Riserva" ? " · senza Indice (più lento)" : "");
            if (tot > 0) lista.SelectedIndex = 0;
            lista.ScrollIntoView(lista.SelectedItem);
        }

        public void TogliErrore(string t) => conteggio.Text = t;

        // ---------- stili (XAML letto al volo) ----------
        const string Stili = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='Voce' TargetType='ListBoxItem'>
    <Setter Property='Padding' Value='6,3'/>
    <Setter Property='Margin' Value='0,0,6,1'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ListBoxItem'>
          <Border x:Name='b' CornerRadius='8' Background='Transparent' Padding='{TemplateBinding Padding}'>
            <ContentPresenter/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#14FFFFFF'/></Trigger>
            <Trigger Property='IsSelected' Value='True'><Setter TargetName='b' Property='Background' Value='#33A78BFA'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='6'/>
    <Setter Property='MinWidth' Value='6'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ScrollBar'>
          <Track x:Name='PART_Track' IsDirectionReversed='True'>
            <Track.Thumb>
              <Thumb>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'><Border CornerRadius='3' Background='#40FFFFFF'/></ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='Menu' TargetType='ContextMenu'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ContextMenu'>
          <Border Background='#FF22222A' BorderBrush='#30FFFFFF' BorderThickness='1' CornerRadius='10' Padding='4'>
            <StackPanel IsItemsHost='True'/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='VoceMenu' TargetType='MenuItem'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='MenuItem'>
          <Border x:Name='b' CornerRadius='6' Padding='10,6' Background='Transparent'>
            <Grid>
              <Grid.ColumnDefinitions><ColumnDefinition Width='*' MinWidth='150'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
              <ContentPresenter ContentSource='Header' TextBlock.Foreground='#ECECF1' TextBlock.FontSize='13'/>
              <TextBlock Grid.Column='1' Text='{TemplateBinding InputGestureText}' Foreground='#8E8E99' FontSize='11.5' Margin='16,0,0,0' VerticalAlignment='Center'/>
            </Grid>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='b' Property='Background' Value='#33A78BFA'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";
    }

    // Una riga dei risultati: icona, nome con la parte trovata evidenziata, cartella, dimensione, data
    sealed class VistaRiga : Grid
    {
        static readonly Brush Tenue = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x99));
        static readonly Brush Evid = new SolidColorBrush(Finestra.Accento);
        readonly Image icona = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock nome = new TextBlock { FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly TextBlock cartella = new TextBlock { FontSize = 11, Foreground = Tenue, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly TextBlock dim = new TextBlock { FontSize = 11.5, Foreground = Tenue, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        readonly TextBlock data = new TextBlock { FontSize = 11.5, Foreground = Tenue, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 2, 0) };

        static VistaRiga() { Tenue.Freeze(); Evid.Freeze(); }

        public VistaRiga()
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
            var testi = new StackPanel();
            testi.Children.Add(nome); testi.Children.Add(cartella);
            SetColumn(testi, 1); SetColumn(dim, 2); SetColumn(data, 3);
            Children.Add(icona); Children.Add(testi); Children.Add(dim); Children.Add(data);
            DataContextChanged += (s, e) => Aggiorna(DataContext as Riga);
        }

        void Aggiorna(Riga r)
        {
            nome.Inlines.Clear();
            if (r == null) { cartella.Text = dim.Text = data.Text = ""; icona.Source = null; return; }
            if (r.Sparito) { nome.Inlines.Add(new Run("(non c'è più)") { Foreground = Tenue }); cartella.Text = dim.Text = data.Text = ""; icona.Source = null; return; }
            string n = r.Nome;
            foreach (var (pezzo, acceso) in Pezzi(n, Finestra.Evidenzia))
                nome.Inlines.Add(acceso ? new Run(pezzo) { Foreground = Evid, FontWeight = FontWeights.SemiBold } : new Run(pezzo));
            cartella.Text = r.Cartellina;
            icona.Source = Icone.Di(r);
            if (!r.Letto)
            {
                r.Letto = true;
                try
                {
                    if (r.Cartella) { var di = new DirectoryInfo(r.Percorso); if (di.Exists) r.Data = di.LastWriteTime; }
                    else { var fi = new FileInfo(r.Percorso); if (fi.Exists) { r.Dimensione = fi.Length; r.Data = fi.LastWriteTime; } }
                }
                catch { }
            }
            dim.Text = r.Cartella ? "" : Dimensione(r.Dimensione);
            data.Text = r.Data == default ? "" : r.Data.ToString("dd/MM/yyyy HH:mm");
        }

        public static string Dimensione(long b)
        {
            if (b < 0) return "";
            if (b < 1024) return b + " B";
            if (b < 1 << 20) return (b / 1024.0).ToString("0.#") + " KB";
            if (b < 1L << 30) return (b / 1048576.0).ToString("0.#") + " MB";
            return (b / 1073741824.0).ToString("0.##") + " GB";
        }

        // divide il nome in pezzi evidenziati e no (senza badare a maiuscole e accenti)
        static IEnumerable<(string, bool)> Pezzi(string nome, string[] parole)
        {
            if (parole.Length == 0) { yield return (nome, false); yield break; }
            var piegato = new System.Text.StringBuilder(nome.Length);
            var mappa = new List<int>(nome.Length);
            for (int i = 0; i < nome.Length; i++)
            {
                var p = Piega.Testo(nome[i].ToString());
                foreach (var c in p) { piegato.Append(c); mappa.Add(i); }
            }
            string pg = piegato.ToString();
            var acceso = new bool[nome.Length];
            foreach (var w in parole)
            {
                int pos = 0;
                while ((pos = pg.IndexOf(w, pos, StringComparison.Ordinal)) >= 0)
                {
                    for (int k = pos; k < pos + w.Length && k < mappa.Count; k++) acceso[mappa[k]] = true;
                    pos += Math.Max(1, w.Length);
                }
            }
            int inizio = 0;
            for (int i = 1; i <= nome.Length; i++)
                if (i == nome.Length || acceso[i] != acceso[inizio]) { yield return (nome.Substring(inizio, i - inizio), acceso[inizio]); inizio = i; }
        }
    }

    // Elenco "virtuale": la lista chiede solo le righe che si vedono, a pagine da 100
    sealed class ListaVirtuale : IList, INotifyCollectionChanged
    {
        public const int PAGINA = 100;
        readonly IFonte fonte; readonly int totale;
        readonly Dictionary<int, List<Riga>> pagine = new Dictionary<int, List<Riga>>();
        public event NotifyCollectionChangedEventHandler CollectionChanged { add { } remove { } }

        public ListaVirtuale(IFonte f, int tot, List<Riga> prima) { fonte = f; totale = tot; pagine[0] = prima; }

        public object this[int i]
        {
            get
            {
                if (i < 0 || i >= totale) return null;
                int p = i / PAGINA;
                if (!pagine.TryGetValue(p, out var righe))
                {
                    try { righe = fonte.Pagina(p * PAGINA, PAGINA); } catch { righe = new List<Riga>(); }
                    if (pagine.Count > 200) pagine.Clear();
                    pagine[p] = righe;
                }
                int k = i - p * PAGINA;
                return k < righe.Count ? righe[k] : Vuota;
            }
            set => throw new NotSupportedException();
        }
        static readonly Riga Vuota = new Riga { Percorso = "", Sparito = true };
        public int Count => totale;
        public int IndexOf(object o)
        {
            foreach (var kv in pagine) { int k = kv.Value.IndexOf(o as Riga); if (k >= 0) return kv.Key * PAGINA + k; }
            return -1;
        }
        public bool Contains(object o) => IndexOf(o) >= 0;
        public bool IsReadOnly => true; public bool IsFixedSize => true;
        public object SyncRoot => this; public bool IsSynchronized => false;
        public int Add(object v) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public void Insert(int i, object v) => throw new NotSupportedException();
        public void Remove(object v) => throw new NotSupportedException();
        public void RemoveAt(int i) => throw new NotSupportedException();
        public void CopyTo(Array a, int i) { for (int k = 0; k < totale; k++) a.SetValue(this[k], i + k); }
        public IEnumerator GetEnumerator() { for (int k = 0; k < totale; k++) yield return this[k]; }
    }
}
