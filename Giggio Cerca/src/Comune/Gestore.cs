using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace GiggioCerca
{
    // Tiene aggiornati i dischi: li legge, segue le modifiche, salva l'indice, aggiunge e toglie i dischi USB
    sealed partial class Gestore : IDisposable
    {
        public readonly Motore Motore = new Motore();
        readonly bool usaMft;
        readonly string cartellaIndice, fileImpostazioni;
        Impostazioni imp;
        DateTime impData;
        readonly Dictionary<char, Disco> dischi = new Dictionary<char, Disco>();
        readonly CancellationTokenSource fine = new CancellationTokenSource();
        Thread guardiano;
        public event Action Cambiato;
        public static Action<string> Diario = _ => { };

        sealed class Disco
        {
            public char Lettera; public uint Seriale; public Volume Volume; public Esploratore Esp;
            public CancellationTokenSource Stop = new CancellationTokenSource();
            public Thread Filo; public string Stato = "in lettura"; public double SecondiLettura; public int VersioneSalvata = -1;
        }

        public Gestore(bool usaMft, string cartellaIndice, string fileImpostazioni)
        {
            this.usaMft = usaMft; this.cartellaIndice = cartellaIndice; this.fileImpostazioni = fileImpostazioni;
        }

        public void Avvia()
        {
            CaricaImpostazioni();
            CaricaAperti();
            guardiano = new Thread(Guarda) { IsBackground = true, Name = "Guardiano dischi", Priority = ThreadPriority.BelowNormal };
            guardiano.Start();
            AvviaRete();
        }

        void CaricaImpostazioni()
        {
            var prima = imp;
            imp = Impostazioni.Leggi(fileImpostazioni);
            if (prima != null && (prima.Rete != imp.Rete || prima.ReteMinuti != imp.ReteMinuti)) reteDaRifare = true;
            impData = File.Exists(fileImpostazioni) ? File.GetLastWriteTimeUtc(fileImpostazioni) : DateTime.MinValue;
            Motore.CartelleEscluse = imp.EsclusePiegate();
            lock (Motore.BloccoVolumi) foreach (var v in Motore.Volumi) v.EsclusiDaRifare = true;
        }

        void Guarda()
        {
            int giri = 0;
            while (!fine.IsCancellationRequested)
            {
                try
                {
                    var data = File.Exists(fileImpostazioni) ? File.GetLastWriteTimeUtc(fileImpostazioni) : DateTime.MinValue;
                    if (data != impData) { CaricaImpostazioni(); Diario("impostazioni ricaricate"); }
                    ControllaDischi();
                    if (++giri % 120 == 0) SalvaTutto(false);   // ogni ~10 minuti
                }
                catch (Exception e) { Diario("guardiano: " + e.Message); }
                if (fine.Token.WaitHandle.WaitOne(5000)) break;
            }
        }

        void ControllaDischi()
        {
            var visti = new HashSet<char>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady || d.DriveFormat != "NTFS") continue;
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                    if (!imp.DiscoIncluso(d)) continue;
                    char l = char.ToUpperInvariant(d.Name[0]);
                    uint seriale = Seriale(l);
                    visti.Add(l);
                    lock (dischi)
                    {
                        if (dischi.TryGetValue(l, out var vecchio))
                        {
                            if (vecchio.Seriale == seriale) continue;
                            Ferma(vecchio);   // stessa lettera, disco diverso
                        }
                        var nuovo = new Disco { Lettera = l, Seriale = seriale };
                        dischi[l] = nuovo;
                        nuovo.Filo = new Thread(() => Lavora(nuovo)) { IsBackground = true, Name = "Disco " + l, Priority = ThreadPriority.BelowNormal };
                        nuovo.Filo.Start();
                    }
                }
                catch { }
            }
            lock (dischi)
                foreach (var l in dischi.Keys.Where(k => !visti.Contains(k)).ToList()) { Ferma(dischi[l]); dischi.Remove(l); Diario("disco tolto " + l); }
        }

        static uint Seriale(char l)
        {
            Nativo.GetVolumeInformation(l + ":\\", null, 0, out uint s, out _, out _, null, 0);
            return s;
        }

        void Ferma(Disco d)
        {
            d.Stop.Cancel();
            d.Esp?.Dispose();
            if (d.Volume != null) lock (Motore.BloccoVolumi) Motore.Volumi.Remove(d.Volume);
            Cambiato?.Invoke();
        }

        void Lavora(Disco d)
        {
            var stop = d.Stop.Token;
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (usaMft)
                    {
                        if (d.Volume == null)
                        {
                            var c = Archivio.Carica(cartellaIndice, d.Lettera, d.Seriale);
                            if (c != null) { Diario($"{d.Lettera}: indice ricaricato ({c.Usati:N0} voci)"); Pubblica(d, c); }
                            else Leggi(d, stop);
                        }
                        d.Stato = "aggiornato";
                        Cambiato?.Invoke();
                        LettoreMft.Segui(d.Volume, stop, () => Cambiato?.Invoke());
                    }
                    else
                    {
                        var esp = new Esploratore(d.Lettera, d.Seriale) { DopoModifiche = () => Cambiato?.Invoke() };
                        d.Esp = esp;
                        var t = Stopwatch.StartNew();
                        d.Stato = "in lettura (senza Indice)";
                        esp.Scansiona(stop);
                        d.SecondiLettura = t.Elapsed.TotalSeconds;
                        Diario($"{d.Lettera}: letto da utente normale in {d.SecondiLettura:N1} s, {esp.Volume.Usati:N0} voci");
                        Pubblica(d, esp.Volume);
                        esp.Segui();
                        d.Stato = "aggiornato (senza Indice)";
                        Cambiato?.Invoke();
                        stop.WaitHandle.WaitOne();
                    }
                    return;
                }
                catch (LettoreMft.RegistroPerso e)
                {
                    Diario($"{d.Lettera}: {e.Message}, rileggo il disco");
                    Leggi(d, stop);
                }
                catch (OperationCanceledException) { return; }
                catch (Exception e)
                {
                    d.Stato = "errore: " + e.Message;
                    Diario($"{d.Lettera}: {e.GetType().Name} {e.Message}");
                    Cambiato?.Invoke();
                    if (stop.WaitHandle.WaitOne(30000)) return;
                    d.Volume = null;
                }
            }
        }

        void Leggi(Disco d, CancellationToken stop)
        {
            d.Stato = "in lettura";
            Cambiato?.Invoke();
            var t = Stopwatch.StartNew();
            var v = LettoreMft.Scansiona(d.Lettera, d.Seriale, stop);
            d.SecondiLettura = t.Elapsed.TotalSeconds;
            Diario($"{d.Lettera}: MFT letta in {d.SecondiLettura:N1} s, {v.Usati:N0} voci");
            Pubblica(d, v);
            try { Archivio.Salva(v, cartellaIndice); d.VersioneSalvata = v.Versione; } catch (Exception e) { Diario("salvataggio: " + e.Message); }
        }

        void Pubblica(Disco d, Volume v)
        {
            lock (Motore.BloccoVolumi)
            {
                if (d.Volume != null) Motore.Volumi.Remove(d.Volume);
                Motore.Volumi.Add(v);
                Motore.Volumi.Sort((a, b) => a.Lettera.CompareTo(b.Lettera));
            }
            d.Volume = v;
            RisolviAperti(v);
            v.CalcolaEsclusi(Motore.CartelleEscluse);
            Cambiato?.Invoke();
            // dopo una lettura grande: libera e compatta la memoria rimasta
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, true, true);
        }

        public void SalvaTutto(bool tutto)
        {
            if (!usaMft) return;
            List<Disco> lista; lock (dischi) lista = dischi.Values.ToList();
            foreach (var d in lista)
            {
                var v = d.Volume;
                if (v == null || (!tutto && v.Versione == d.VersioneSalvata)) continue;
                try { Archivio.Salva(v, cartellaIndice); d.VersioneSalvata = v.Versione; } catch (Exception e) { Diario("salvataggio: " + e.Message); }
            }
            SalvaAperti();
        }

        public void Rifai(char? lettera)
        {
            lock (dischi)
                foreach (var d in dischi.Values.Where(x => lettera == null || x.Lettera == lettera).ToList())
                {
                    Ferma(d); dischi.Remove(d.Lettera);
                    try { File.Delete(Archivio.File(cartellaIndice, d.Lettera, d.Seriale)); } catch { }
                }
            if (lettera == null) reteDaRifare = true;
            ControllaDischi();
        }

        public string Stato()
        {
            lock (dischi)
            {
                var parti = dischi.Values.OrderBy(d => d.Lettera).Select(d =>
                    $"{d.Lettera}:{d.Stato}:{(d.Volume?.Usati ?? 0)}:{d.SecondiLettura:0.0}:{(d.Volume?.UltimoAgg ?? DateTime.MinValue):yyyy-MM-ddTHH:mm:ss}").Concat(StatoRete());
                long mem = Process.GetCurrentProcess().PrivateMemorySize64;
                return $"{Motore.Voci()}\t{(usaMft ? "mft" : "cartelle")}\t{mem}\t{string.Join("|", parti)}";
            }
        }

        // ---------- file aperti dalla ricerca (salgono nei risultati) ----------
        readonly Dictionary<string, int> apertiPercorsi = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        string FileAperti => Path.Combine(cartellaIndice, "aperti.txt");

        void CaricaAperti()
        {
            try
            {
                if (!File.Exists(FileAperti)) return;
                foreach (var r in File.ReadAllLines(FileAperti, Encoding.UTF8))
                {
                    int t = r.IndexOf('\t');
                    if (t > 0 && int.TryParse(r.Substring(0, t), out int n)) apertiPercorsi[r.Substring(t + 1)] = n;
                }
            }
            catch { }
        }
        void SalvaAperti()
        {
            try
            {
                List<string> righe;
                lock (apertiPercorsi) righe = apertiPercorsi.OrderByDescending(k => k.Value).Take(5000).Select(k => k.Value + "\t" + k.Key).ToList();
                Directory.CreateDirectory(cartellaIndice);
                File.WriteAllLines(FileAperti, righe, new UTF8Encoding(false));
            }
            catch { }
        }
        void RisolviAperti(Volume v)
        {
            Dictionary<string, int> mie;
            lock (apertiPercorsi) mie = apertiPercorsi.Where(k => k.Key.StartsWith(v.Radice, StringComparison.OrdinalIgnoreCase))
                                                      .ToDictionary(k => k.Key, k => k.Value, StringComparer.OrdinalIgnoreCase);
            if (mie.Count == 0) return;
            var perNome = mie.Keys.GroupBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
            v.Blocco.EnterReadLock();
            try
            {
                for (int r = 0; r < v.Capacita; r++)
                {
                    if (!v.Usato(r) || !perNome.TryGetValue(v.Nome(r), out var possibili)) continue;
                    var p = v.Percorso(r);
                    if (possibili.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)))
                        lock (Motore.Aperti) Motore.Aperti[(long)v.Lettera << 32 | (uint)r] = mie[p];
                }
            }
            finally { v.Blocco.ExitReadLock(); }
        }
        public void SegnaAperto(long chiave, string percorso)
        {
            Motore.SegnaAperto(chiave);
            lock (apertiPercorsi) { apertiPercorsi.TryGetValue(percorso, out int n); apertiPercorsi[percorso] = n + 1; }
        }

        public void Dispose()
        {
            fine.Cancel();
            lock (dischi) foreach (var d in dischi.Values) d.Stop.Cancel();
            lock (reti) foreach (var r in reti.Values) r.Esp?.Dispose();
            SalvaTutto(false);
        }
    }
}
