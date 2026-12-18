using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace GiggioCerca
{
    // Riserva quando l'Indice (amministratore) non c'e: legge le cartelle da utente normale, piu lento,
    // e segue le modifiche con FileSystemWatcher.
    sealed class Esploratore : IDisposable
    {
        readonly Volume v;
        FileSystemWatcher osservatore;
        readonly Dictionary<string, int> cartelle = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int prossimo = 1;
        readonly Queue<(WatcherChangeTypes tipo, string vecchio, string nuovo)> coda = new Queue<(WatcherChangeTypes, string, string)>();
        Timer giro;
        public Action DopoModifiche;

        public Volume Volume => v;

        public Esploratore(char lettera, uint seriale, string radiceRete = null)
        {
            v = new Volume { Lettera = lettera, Seriale = seriale, DaMft = false, RadiceRec = 0, RadiceRete = radiceRete };
            v.Prepara(1 << 16);
        }

        // Sul NAS (QNAP, Synology, dischi del Mac) ci sono copie delle istantanee, cestini e file nascosti:
        // non si leggono nemmeno, altrimenti ogni file comparirebbe piu volte e la lettura durerebbe ore.
        static readonly HashSet<string> CartelleRifiutoRete = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "@Recently-Snapshot", "@Recycle", "@eaDir", ".@__thumb", ".@__desc", "@__thumb", "#recycle", "#snapshot", ".snapshot", "~snapshot",
            ".streams", ".fseventsd", ".Spotlight-V100", ".Trashes", ".TemporaryItems", ".DocumentRevisions-V100", "$RECYCLE.BIN", "System Volume Information"
        };
        bool Rifiuto(string nome, bool cartella)
        {
            if (v.RadiceRete == null) return false;
            if (cartella) return CartelleRifiutoRete.Contains(nome);
            return nome.StartsWith("._", StringComparison.Ordinal) || nome.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase)
                || nome.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase) || nome.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);
        }

        public void Scansiona(CancellationToken stop)
        {
            v.Blocco.EnterWriteLock();
            try
            {
                cartelle[v.Radice.TrimEnd('\\')] = 0;
                var pila = new Stack<(string, int)>();
                pila.Push((v.Radice, 0));
                while (pila.Count > 0 && !stop.IsCancellationRequested)
                {
                    var (dir, idDir) = pila.Pop();
                    var h = Nativo.FindFirstFileEx(Path.Combine(dir, "*"), Nativo.FindExInfoBasic, out var d, 0, IntPtr.Zero, Nativo.FIND_FIRST_EX_LARGE_FETCH);
                    if (h == new IntPtr(-1)) continue;
                    try
                    {
                        do
                        {
                            var nome = d.cFileName;
                            if (nome == "." || nome == "..") continue;
                            bool cartella = (d.dwFileAttributes & Nativo.FILE_ATTRIBUTE_DIRECTORY) != 0;
                            if (Rifiuto(nome, cartella)) continue;
                            int id = prossimo++;
                            v.Metti(id, idDir, nome, cartella);
                            if (cartella && (d.dwFileAttributes & Nativo.FILE_ATTRIBUTE_REPARSE_POINT) == 0)
                            {
                                var p = Path.Combine(dir, nome);
                                cartelle[p] = id;
                                pila.Push((p, id));
                            }
                        } while (Nativo.FindNextFile(h, out d));
                    }
                    finally { Nativo.FindClose(h); }
                }
                v.EsclusiDaRifare = true;
                v.UltimoAgg = DateTime.Now;
            }
            finally { v.Blocco.ExitWriteLock(); }
        }

        public void Segui()
        {
            osservatore = new FileSystemWatcher(v.Radice)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                InternalBufferSize = 64 * 1024
            };
            osservatore.Created += (s, e) => Accoda(WatcherChangeTypes.Created, null, e.FullPath);
            osservatore.Deleted += (s, e) => Accoda(WatcherChangeTypes.Deleted, e.FullPath, null);
            osservatore.Renamed += (s, e) => Accoda(WatcherChangeTypes.Renamed, e.OldFullPath, e.FullPath);
            osservatore.Changed += (s, e) => Accoda(WatcherChangeTypes.Changed, null, e.FullPath);
            osservatore.Error += (s, e) => { };   // NAS irraggiungibile o troppe modifiche: ci pensa il giro completo
            osservatore.EnableRaisingEvents = true;
            giro = new Timer(_ => Svuota(), null, 1000, 1000);
        }

        void Accoda(WatcherChangeTypes t, string a, string b) { lock (coda) { if (coda.Count < 200000) coda.Enqueue((t, a, b)); } }

        void Svuota()
        {
            List<(WatcherChangeTypes tipo, string vecchio, string nuovo)> lista;
            lock (coda) { if (coda.Count == 0) return; lista = new List<(WatcherChangeTypes, string, string)>(coda); coda.Clear(); }
            v.Blocco.EnterWriteLock();
            try
            {
                foreach (var (tipo, vecchio, nuovo) in lista)
                {
                    if (tipo == WatcherChangeTypes.Deleted || tipo == WatcherChangeTypes.Renamed) Togli(vecchio);
                    if (tipo == WatcherChangeTypes.Created || tipo == WatcherChangeTypes.Renamed) Aggiungi(nuovo);
                    if (tipo == WatcherChangeTypes.Changed) { int r = Trova(nuovo); if (r >= 0) lock (v.Recenti) v.Recenti[r] = DateTime.Now.Ticks; }
                }
                v.UltimoAgg = DateTime.Now;
            }
            finally { v.Blocco.ExitWriteLock(); }
            DopoModifiche?.Invoke();
        }

        int Trova(string percorso)
        {
            if (cartelle.TryGetValue(percorso.TrimEnd('\\'), out int id)) return id;
            var dir = Path.GetDirectoryName(percorso);
            if (dir == null || !cartelle.TryGetValue(dir.TrimEnd('\\'), out int padre)) return -1;
            string nome = Path.GetFileName(percorso);
            for (int r = 0; r < v.Capacita; r++)
                if (v.Usato(r) && v.Padre[r] == padre && string.Equals(v.Nome(r), nome, StringComparison.OrdinalIgnoreCase)) return r;
            return -1;
        }

        void Togli(string percorso)
        {
            int r = Trova(percorso);
            if (r < 0) return;
            if ((v.Flag[r] & Volume.CARTELLA) != 0)
            {
                var chiavi = new List<string>();
                foreach (var k in cartelle.Keys) if (k.StartsWith(percorso + "\\", StringComparison.OrdinalIgnoreCase)) chiavi.Add(k);
                foreach (var k in chiavi) cartelle.Remove(k);
                cartelle.Remove(percorso);
                // i figli diventano orfani e vengono esclusi; alla prossima scansione spariscono
            }
            v.Togli(r);
        }

        void Aggiungi(string percorso)
        {
            var dir = Path.GetDirectoryName(percorso);
            if (dir == null || !cartelle.TryGetValue(dir.TrimEnd('\\'), out int padre)) return;
            bool cartella = Directory.Exists(percorso);
            if (Rifiuto(Path.GetFileName(percorso), cartella)) return;
            int id = prossimo++;
            v.Metti(id, padre, Path.GetFileName(percorso), cartella);
            lock (v.Recenti) v.Recenti[id] = DateTime.Now.Ticks;
            if (cartella)
            {
                cartelle[percorso] = id;
                // cartella spostata qui con dentro dei file: la leggo
                var pila = new Stack<(string, int)>(); pila.Push((percorso, id));
                while (pila.Count > 0)
                {
                    var (d, idD) = pila.Pop();
                    try
                    {
                        foreach (var e in new DirectoryInfo(d).EnumerateFileSystemInfos())
                        {
                            bool c = (e.Attributes & FileAttributes.Directory) != 0;
                            if (Rifiuto(e.Name, c)) continue;
                            int n = prossimo++;
                            v.Metti(n, idD, e.Name, c);
                            if (c && (e.Attributes & FileAttributes.ReparsePoint) == 0) { cartelle[e.FullName] = n; pila.Push((e.FullName, n)); }
                        }
                    }
                    catch { }
                }
            }
        }

        public void Dispose() { giro?.Dispose(); osservatore?.Dispose(); }
    }
}
