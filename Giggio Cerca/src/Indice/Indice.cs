using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace GiggioCerca
{
    // "Giggio Cerca - Indice": gira come amministratore (attivita pianificata), legge la MFT, tiene l'indice
    // e risponde alle ricerche su una named pipe riservata al tuo utente. Non apre mai file: restituisce solo nomi e percorsi.
    public static class Indice
    {
        public const string PIPE = "GiggioCerca.Indice";
        static Gestore gestore;
        static string fileDiario;

        public static void Avvia(string cartellaIndice, string fileImpostazioni, string diario)
        {
            fileDiario = diario;
            using (var unico = new Mutex(true, @"Global\GiggioCerca.Indice", out bool primo))
            {
                if (!primo) { Scrivi("Indice gia in esecuzione, esco"); return; }
                try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                Gestore.Diario = Scrivi;
                Scrivi("avvio Indice, amministratore=" + new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator));
                gestore = new Gestore(true, cartellaIndice, fileImpostazioni);
                gestore.Avvia();
                AppDomain.CurrentDomain.ProcessExit += (s, e) => { try { gestore.Dispose(); } catch { } };
                // pulizia della memoria dopo la prima lettura
                timerGc = new Timer(_ => { GC.Collect(2, GCCollectionMode.Optimized, false); }, null, 60000, 10 * 60000);
                // pulizia a riposo: dopo le ricerche il GC tiene da parte centinaia di MB vuoti; 20 s dopo l'ultima ricerca li restituisce a Windows
                timerRiposo = new Timer(_ => PuliziaARiposo(), null, 15000, 15000);   // tenuti in campi statici: un Timer senza riferimenti lo porta via il GC
                for (int i = 0; i < 4; i++) new Thread(Servi) { IsBackground = true, Name = "Pipe " + i }.Start();
                Thread.Sleep(Timeout.Infinite);
            }
        }

        static Timer timerGc, timerRiposo;
        static readonly Stopwatch orologio = Stopwatch.StartNew();
        static long ultimaRicerca = -1;   // millisecondi di orologio; -1 = nessuna ricerca da pulire
        public static void SegnaRicerca() => Interlocked.Exchange(ref ultimaRicerca, orologio.ElapsedMilliseconds);

        static void PuliziaARiposo()
        {
            long u = Interlocked.Read(ref ultimaRicerca);
            if (u < 0 || orologio.ElapsedMilliseconds - u < 20000) return;
            if (Interlocked.CompareExchange(ref ultimaRicerca, -1, u) != u) return;   // nel frattempo c'è stata un'altra ricerca
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, true, true);
        }

        static void Scrivi(string riga)
        {
            try
            {
                if (fileDiario == null) return;
                var fi = new FileInfo(fileDiario);
                if (fi.Exists && fi.Length > 500000) { File.Delete(fileDiario + ".vecchio"); File.Move(fileDiario, fileDiario + ".vecchio"); }
                File.AppendAllText(fileDiario, DateTime.Now.ToString("dd/MM HH:mm:ss ") + riga + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }

        // ---------- named pipe solo per il mio utente (e SYSTEM), raggiungibile anche dai programmi non amministratore ----------
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafePipeHandle CreateNamedPipe(string name, uint openMode, uint pipeMode, uint maxInst, uint outSize, uint inSize, uint timeout, ref SECURITY_ATTRIBUTES sa);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, uint rev, out IntPtr sd, out uint size);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        [StructLayout(LayoutKind.Sequential)] struct SECURITY_ATTRIBUTES { public int nLength; public IntPtr lpSecurityDescriptor; public int bInheritHandle; }

        static NamedPipeServerStream CreaPipe()
        {
            string sid = WindowsIdentity.GetCurrent().User.Value;
            // D: solo il mio utente e SYSTEM; S: etichetta "media" cosi i programmi non amministratore possono scrivere
            string sddl = $"D:P(A;;GA;;;{sid})(A;;GA;;;SY)S:(ML;;NW;;;ME)";
            if (!ConvertStringSecurityDescriptorToSecurityDescriptor(sddl, 1, out IntPtr sd, out _)) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var sa = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), lpSecurityDescriptor = sd };
                const uint PIPE_ACCESS_DUPLEX = 3, PIPE_TYPE_BYTE = 0, PIPE_REJECT_REMOTE_CLIENTS = 8, MAX = 255;
                var h = CreateNamedPipe(@"\\.\pipe\" + PIPE, PIPE_ACCESS_DUPLEX, PIPE_TYPE_BYTE | PIPE_REJECT_REMOTE_CLIENTS, MAX, 1 << 16, 1 << 16, 0, ref sa);
                if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                return new NamedPipeServerStream(PipeDirection.InOut, false, false, h);
            }
            finally { LocalFree(sd); }
        }

        static void Servi()
        {
            while (true)
            {
                NamedPipeServerStream pipe = null;
                try
                {
                    pipe = CreaPipe();
                    pipe.WaitForConnection();
                    Sessione.Gestisci(pipe, gestore);
                }
                catch (Exception e) { Scrivi("pipe: " + e.Message); Thread.Sleep(1000); }
                finally { try { pipe?.Dispose(); } catch { } }
            }
        }
    }

    // Una conversazione con un programma (Cerca, notch): righe di testo separate da tab
    static class Sessione
    {
        public static void Gestisci(Stream s, Gestore g)
        {
            var r = new StreamReader(s, new UTF8Encoding(false), false, 1 << 14);
            var w = new StreamWriter(s, new UTF8Encoding(false), 1 << 16) { NewLine = "\n", AutoFlush = false };
            Motore.Esito ultimo = null;
            string riga;
            while ((riga = r.ReadLine()) != null)
            {
                var p = riga.Split('\t');
                switch (p[0])
                {
                    case "V": w.WriteLine("V\tGiggioCerca\t1"); break;
                    case "C":
                        {
                            int filtro = p.Length > 1 && int.TryParse(p[1], out int f) ? f : 0;
                            string q = p.Length > 2 ? p[2] : "";
                            try { ultimo = g.Motore.Cerca(q, filtro, CancellationToken.None); Indice.SegnaRicerca(); }
                            catch (Exception e) { ultimo = null; w.WriteLine("E\t" + e.Message.Replace('\t', ' ').Replace('\n', ' ')); break; }
                            w.WriteLine("R\t" + ultimo.Totale + "\t" + ultimo.Millisecondi.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "\t" + ultimo.Chiavi.Length);
                            break;
                        }
                    case "P":
                        {
                            int da = int.Parse(p[1]), quanti = Math.Min(2000, int.Parse(p[2]));
                            foreach (var (chiave, cartella, percorso) in g.Motore.Pagina(ultimo, da, quanti))
                                w.WriteLine(chiave + "\t" + (cartella ? 1 : 0) + "\t" + percorso);
                            w.WriteLine(".");
                            break;
                        }
                    case "A": if (p.Length > 2 && long.TryParse(p[1], out long k)) g.SegnaAperto(k, p[2]); w.WriteLine("OK"); break;
                    case "S": w.WriteLine("S\t" + g.Stato()); break;
                    case "X": g.Rifai(p.Length > 1 && p[1].Length == 1 && char.IsLetter(p[1][0]) ? char.ToUpperInvariant(p[1][0]) : (char?)null); w.WriteLine("OK"); break;
                    default: w.WriteLine("E\tcomando sconosciuto"); break;
                }
                w.Flush();
            }
        }
    }
}
