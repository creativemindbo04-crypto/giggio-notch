using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace GiggioCerca
{
    // Le cartelle condivise del NAS. Qui non c'e la MFT: si leggono cartella per cartella (Esploratore),
    // poi si seguono le modifiche fatte da questo PC e ogni "rete_minuti" si rilegge tutto per i file nuovi.
    static class Rete
    {
        [DllImport("Netapi32.dll", CharSet = CharSet.Unicode)]
        static extern int NetShareEnum(string server, int level, out IntPtr buf, int prefmaxlen, out int letti, out int totali, ref int ripresa);
        [DllImport("Netapi32.dll")] static extern int NetApiBufferFree(IntPtr buf);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHARE_INFO_1 { public string netname; public uint type; public string remark; }

        // condivisioni "disco" normali di un server (niente C$, ADMIN$, IPC$, stampanti)
        public static List<string> Condivisioni(string server)
        {
            var lista = new List<string>();
            int ripresa = 0;
            int esito = NetShareEnum(server, 1, out IntPtr buf, -1, out int letti, out _, ref ripresa);
            if (esito != 0) throw new Exception("non risponde (codice " + esito + ")");
            try
            {
                int passo = Marshal.SizeOf<SHARE_INFO_1>();
                for (int i = 0; i < letti; i++)
                {
                    var s = Marshal.PtrToStructure<SHARE_INFO_1>(buf + i * passo);
                    if ((s.type & 0xFF) != 0 || (s.type & 0x80000000) != 0 || s.netname.EndsWith("$")) continue;
                    lista.Add(server.TrimEnd('\\') + "\\" + s.netname + "\\");
                }
            }
            finally { NetApiBufferFree(buf); }
            return lista;
        }

        // "auto": i server delle unita di rete collegate e delle cartelle di rete aperte da Esplora file su questo PC
        public static List<string> ServerAutomatici()
        {
            var server = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Prendi(string unc)
            {
                if (string.IsNullOrEmpty(unc) || !unc.StartsWith(@"\\")) return;
                var nome = unc.Substring(2).Split('\\')[0];
                if (nome.Length > 0 && nome != "." && nome != "?" && !nome.Equals("localhost", StringComparison.OrdinalIgnoreCase)) server.Add(@"\\" + nome);
            }
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey("Network"))
                    if (k != null) foreach (var n in k.GetSubKeyNames()) using (var u = k.OpenSubKey(n)) Prendi(u?.GetValue("RemotePath") as string);
            }
            catch { }
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\MountPoints2"))
                    if (k != null) foreach (var n in k.GetSubKeyNames()) if (n.StartsWith("##")) Prendi(n.Replace('#', '\\'));
            }
            catch { }
            try { foreach (var d in DriveInfo.GetDrives()) if (d.DriveType == DriveType.Network) Prendi(Unc(d.Name)); } catch { }
            return server.OrderBy(s => s).ToList();
        }

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetGetConnection(string locale, System.Text.StringBuilder remoto, ref int lunghezza);
        static string Unc(string lettera)
        {
            var sb = new System.Text.StringBuilder(512); int n = sb.Capacity;
            return WNetGetConnection(lettera.TrimEnd('\\'), sb, ref n) == 0 ? sb.ToString() : null;
        }

        // le radici da leggere secondo le impostazioni (\\nas\condivisione\)
        public static List<string> Radici(string impostazione, Action<string> diario)
        {
            var radici = new List<string>();
            if (string.IsNullOrWhiteSpace(impostazione) || impostazione.Trim() == "0") return radici;
            var voci = impostazione.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase)
                ? ServerAutomatici()
                : impostazione.Split(';').Select(x => x.Trim().TrimEnd('\\')).Where(x => x.StartsWith(@"\\") && x.Length > 2).ToList();
            foreach (var v in voci)
            {
                var parti = v.Substring(2).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
                if (parti.Length == 0) continue;
                if (parti.Length >= 2) { radici.Add(v + "\\"); continue; }
                try { radici.AddRange(Condivisioni(v)); }
                catch (Exception e) { diario?.Invoke(v + ": " + e.Message); }
            }
            return radici.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    // Gestore: la parte del NAS
    sealed partial class Gestore
    {
        sealed class CartellaRete
        {
            public string Radice; public char Codice; public Esploratore Esp; public Volume Volume;
            public string Stato = "in attesa"; public double SecondiLettura;
        }
        readonly Dictionary<string, CartellaRete> reti = new Dictionary<string, CartellaRete>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, char> codiciRete = new Dictionary<string, char>(StringComparer.OrdinalIgnoreCase);
        volatile bool reteDaRifare = true;
        Thread filoRete;

        void AvviaRete()
        {
            filoRete = new Thread(GiroRete) { IsBackground = true, Name = "NAS", Priority = ThreadPriority.Lowest };
            filoRete.Start();
        }

        // il codice interno di una cartella di rete: resta lo stesso finche Cerca e acceso
        char Codice(string radice)
        {
            lock (codiciRete)
            {
                if (!codiciRete.TryGetValue(radice, out char c)) { c = (char)(0xE000 + codiciRete.Count); codiciRete[radice] = c; }
                return c;
            }
        }

        void GiroRete()
        {
            var stop = fine.Token;
            if (stop.WaitHandle.WaitOne(5000)) return;   // prima partono i dischi del PC
            var ultimo = DateTime.MinValue;
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (reteDaRifare || DateTime.Now - ultimo >= TimeSpan.FromMinutes(imp.ReteMinuti))
                    {
                        reteDaRifare = false;
                        ultimo = DateTime.Now;
                        LeggiRete(stop);
                    }
                }
                catch (OperationCanceledException) { return; }
                catch (Exception e) { Diario("NAS: " + e.Message); }
                if (stop.WaitHandle.WaitOne(10000)) return;
            }
        }

        void LeggiRete(CancellationToken stop)
        {
            var radici = Rete.Radici(imp.Rete, Diario);
            // cartelle tolte dalle impostazioni
            List<CartellaRete> via;
            lock (reti) via = reti.Values.Where(r => !radici.Contains(r.Radice, StringComparer.OrdinalIgnoreCase)).ToList();
            foreach (var r in via) { TogliRete(r); lock (reti) reti.Remove(r.Radice); }

            // all'avvio: subito l'elenco salvato l'ultima volta, poi si rilegge il NAS con calma
            if (cartellaIndice != null)
                foreach (var radice in radici)
                {
                    CartellaRete cr;
                    lock (reti) if (!reti.TryGetValue(radice, out cr)) reti[radice] = cr = new CartellaRete { Radice = radice, Codice = Codice(radice) };
                    if (cr.Volume != null) continue;
                    var salvato = Archivio.Carica(cartellaIndice, cr.Codice, 0, radice);
                    if (salvato == null) continue;
                    PubblicaRete(cr, salvato);
                    cr.Stato = "aggiornato (sto rileggendo)";
                    Diario($"{radice}: elenco salvato ricaricato ({salvato.Usati:N0} voci)");
                }

            foreach (var radice in radici)
            {
                if (stop.IsCancellationRequested) return;
                CartellaRete cr;
                lock (reti) if (!reti.TryGetValue(radice, out cr)) reti[radice] = cr = new CartellaRete { Radice = radice, Codice = Codice(radice) };
                if (!Directory.Exists(radice))
                {
                    // NAS spento o non raggiungibile: si tolgono i suoi risultati, si riprova al prossimo giro
                    if (cr.Volume != null) TogliRete(cr);
                    cr.Stato = "non raggiungibile";
                    Cambiato?.Invoke();
                    continue;
                }
                var esp = new Esploratore(cr.Codice, 0, radice) { DopoModifiche = () => Cambiato?.Invoke() };
                var t = Stopwatch.StartNew();
                cr.Stato = cr.Volume == null ? "in lettura" : "aggiornato (sto rileggendo)";
                Cambiato?.Invoke();
                esp.Scansiona(stop);
                if (stop.IsCancellationRequested) { esp.Dispose(); return; }
                cr.SecondiLettura = t.Elapsed.TotalSeconds;
                Diario($"{radice}: letto in {cr.SecondiLettura:N1} s, {esp.Volume.Usati:N0} voci");
                var vecchio = cr.Esp;
                PubblicaRete(cr, esp.Volume);
                cr.Esp = esp;
                vecchio?.Dispose();
                if (cartellaIndice != null) try { Archivio.Salva(esp.Volume, cartellaIndice); } catch (Exception e) { Diario(radice + ": salvataggio " + e.Message); }
                try { esp.Segui(); } catch (Exception e) { Diario(radice + ": modifiche non seguite (" + e.Message + ")"); }
                cr.Stato = "aggiornato";
                Cambiato?.Invoke();
            }
        }

        void PubblicaRete(CartellaRete cr, Volume v)
        {
            lock (Motore.BloccoVolumi)
            {
                if (cr.Volume != null) Motore.Volumi.Remove(cr.Volume);
                Motore.Volumi.Add(v);
                Motore.Volumi.Sort((a, b) => a.Lettera.CompareTo(b.Lettera));
            }
            cr.Volume = v;
            // i numeri delle voci cambiano a ogni lettura: si ricollegano i file aperti spesso
            lock (Motore.Aperti) foreach (var k in Motore.Aperti.Keys.Where(k => (char)(k >> 32) == v.Lettera).ToList()) Motore.Aperti.Remove(k);
            RisolviAperti(v);
            v.CalcolaEsclusi(Motore.CartelleEscluse);
            Cambiato?.Invoke();
            GC.Collect(2, GCCollectionMode.Optimized, false);
        }

        void TogliRete(CartellaRete cr)
        {
            cr.Esp?.Dispose(); cr.Esp = null;
            if (cr.Volume != null) lock (Motore.BloccoVolumi) Motore.Volumi.Remove(cr.Volume);
            cr.Volume = null;
            Cambiato?.Invoke();
        }

        IEnumerable<string> StatoRete()
        {
            lock (reti)
                return reti.Values.OrderBy(r => r.Radice, StringComparer.OrdinalIgnoreCase).Select(r =>
                    $"{r.Radice.TrimEnd('\\')}:{r.Stato}:{(r.Volume?.Usati ?? 0)}:{r.SecondiLettura:0.0}:{(r.Volume?.UltimoAgg ?? DateTime.MinValue):yyyy-MM-ddTHH:mm:ss}").ToList();
        }
    }
}
