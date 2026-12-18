using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GiggioCerca
{
    // La ricerca vera e propria su tutti i dischi in memoria
    sealed unsafe class Motore
    {
        public readonly List<Volume> Volumi = new List<Volume>();
        public readonly object BloccoVolumi = new object();
        public readonly Dictionary<long, int> Aperti = new Dictionary<long, int>();      // (lettera<<32 | record) -> volte aperto dalla ricerca
        public ICollection<string> CartelleEscluse = new HashSet<string>();

        public static readonly string[][] Filtri =
        {
            null,                                                     // 0 Tutto
            new string[0],                                            // 1 Cartelle
            new[] { "pdf","doc","docx","xls","xlsx","ppt","pptx","txt","md","rtf","odt","ods","odp","csv","json","xml","epub","pages","numbers","key" },
            new[] { "jpg","jpeg","png","gif","bmp","webp","tif","tiff","ico","heic","heif","raw","cr2","cr3","nef","arw","dng","svg","psd","avif" },
            new[] { "mp4","mov","mkv","avi","webm","wmv","m4v","mpg","mpeg","flv","3gp","mts","m2ts","ts","prores" },
            new[] { "mp3","wav","m4a","flac","ogg","aac","wma","opus","aiff","aif","mid" },
            new[] { "exe","lnk","msi","bat","cmd","ps1","appref-ms","url","com" },
        };
        public static readonly string[] NomiFiltri = { "Tutto", "Cartelle", "Documenti", "Immagini", "Video", "Audio", "Programmi" };

        // ---------- risultato dell'ultima ricerca ----------
        public sealed class Esito
        {
            public ulong[] Chiavi = new ulong[0];
            public int Totale;
            public int OrdinatiFinoA;
            public double Millisecondi;
            public Volume[] Volumi;
            public readonly object Blocco = new object();
        }

        sealed class Parola
        {
            public byte[] B; public bool Jolly; public bool Percorso; public byte[] Coda, Radice;   // Coda: la parte dopo l'ultima \ ; Radice: la parola senza le \ finali
        }

        public Esito Cerca(string testo, int filtro, CancellationToken stop)
        {
            var cronometro = Stopwatch.StartNew();
            var esito = new Esito();
            Volume[] volumi;
            lock (BloccoVolumi) volumi = Volumi.ToArray();
            esito.Volumi = volumi;
            foreach (var v in volumi) if (v.EsclusiDaRifare) v.CalcolaEsclusi(CartelleEscluse);

            var parole = Dividi(testo);
            if (parole.Count == 0 && filtro == 0) { esito.Millisecondi = cronometro.Elapsed.TotalMilliseconds; return esito; }
            byte[][] estensioni = filtro > 1 && filtro < Filtri.Length ? Filtri[filtro].Select(e => Encoding.ASCII.GetBytes("." + e)).ToArray() : null;
            bool soloCartelle = filtro == 1;

            var tutte = new List<ulong[]>();
            var bloccoTutte = new object();
            for (int vi = 0; vi < volumi.Length; vi++)
            {
                var v = volumi[vi];
                int vIdx = vi;
                v.Blocco.EnterReadLock();
                // per ogni parola normale: una cartella antenata la contiene? (0 non so, 1 no, 2 si)
                var memo = new byte[parole.Count][];
                try
                {
                    int n = v.Capacita;
                    for (int i = 0; i < parole.Count; i++) if (!parole[i].Jolly) memo[i] = Affitta(n);
                    Dictionary<int, int> aperti;
                    lock (Aperti) aperti = Aperti.Where(k => (char)(k.Key >> 32) == v.Lettera).ToDictionary(k => (int)(k.Key & 0xffffffff), k => k.Value);
                    long recente = DateTime.Now.AddDays(-7).Ticks;
                    Dictionary<int, long> recenti;
                    lock (v.Recenti) recenti = new Dictionary<int, long>(v.Recenti);

                    const int PEZZO = 1 << 16;
                    int pezzi = (n + PEZZO - 1) / PEZZO;
                    Parallel.For(0, pezzi, new ParallelOptions { CancellationToken = stop }, () => new Lavoro(), (p, stato, lav) =>
                    {
                        int da = p * PEZZO, a = Math.Min(n, da + PEZZO);
                        fixed (byte* pool = v.Pool)
                        {
                            for (int rec = da; rec < a; rec++)
                            {
                                byte f = v.Flag[rec];
                                if ((f & Volume.USATO) == 0 || (f & Volume.ESCLUSO) != 0) continue;
                                if (soloCartelle && (f & Volume.CARTELLA) == 0) continue;
                                byte* nome; int len;
                                bool piegato = (f & Volume.NON_ASCII) != 0;
                                byte[] pb = null;
                                if (piegato) { pb = v.Piegati.TryGetValue(rec, out var x) ? x : new byte[0]; len = pb.Length; }
                                else len = v.Len[rec];
                                fixed (byte* pp = pb)
                                {
                                    nome = piegato ? pp : pool + v.Off[rec];
                                    if (estensioni != null && !FinisceCon(nome, len, !piegato, estensioni)) continue;
                                    int livello = Livello(v, rec, nome, len, !piegato, parole, memo, lav);
                                    if (livello < 0) continue;
                                    int volte = 0; aperti.TryGetValue(rec, out volte);
                                    int spinta = 15 - Math.Min(15, volte);
                                    int vecchio = recenti.TryGetValue(rec, out long t) && t >= recente ? 0 : 1;
                                    ulong chiave = ((ulong)livello << 62) | ((ulong)spinta << 58) | ((ulong)vecchio << 57)
                                                 | ((ulong)Math.Min(255, (int)v.Len[rec]) << 49) | ((ulong)vIdx << 32) | (uint)rec;
                                    lav.Trovati.Add(chiave);
                                }
                            }
                        }
                        return lav;
                    }, lav => { if (lav.Trovati.Count > 0) lock (bloccoTutte) tutte.Add(lav.Trovati.ToArray()); });
                }
                finally { v.Blocco.ExitReadLock(); foreach (var m in memo) if (m != null) Restituisci(m); }
            }
            int totale = tutte.Sum(a => a.Length);
            var chiavi = new ulong[totale];
            int pos = 0;
            foreach (var a in tutte) { Array.Copy(a, 0, chiavi, pos, a.Length); pos += a.Length; }
            esito.Chiavi = chiavi; esito.Totale = totale;
            OrdinaPrimi(esito, 2000);
            // si tengono al massimo i primi MASSIMO risultati (gli altri si contano soltanto): meno memoria
            if (chiavi.Length > MASSIMO)
            {
                if (esito.OrdinatiFinoA < MASSIMO) { Seleziona(chiavi, esito.OrdinatiFinoA, chiavi.Length - 1, MASSIMO); }
                var tenuti = new ulong[MASSIMO]; Array.Copy(chiavi, tenuti, MASSIMO); esito.Chiavi = tenuti;
            }
            esito.Millisecondi = cronometro.Elapsed.TotalMilliseconds;
            return esito;
        }

        public const int MASSIMO = 200000;

        // tabelle di lavoro riusate da una ricerca all'altra (niente memoria nuova a ogni lettera)
        readonly List<byte[]> scorta = new List<byte[]>();
        byte[] Affitta(int n)
        {
            lock (scorta)
                for (int i = 0; i < scorta.Count; i++)
                    if (scorta[i].Length == n) { var a = scorta[i]; scorta.RemoveAt(i); Array.Clear(a, 0, n); return a; }
            return new byte[n];
        }
        void Restituisci(byte[] a) { lock (scorta) { if (scorta.Count < 6) scorta.Add(a); } }

        sealed class Lavoro
        {
            public List<ulong> Trovati = new List<ulong>();
            public List<int> Catena = new List<int>(64);
            public byte[] Buffer = new byte[4096];
        }

        // ordina subito i primi k (quelli che si vedono), il resto quando si scorre
        public static void OrdinaPrimi(Esito e, int k)
        {
            var c = e.Chiavi;
            if (c.Length <= 100000 || c.Length <= k) { Array.Sort(c); e.OrdinatiFinoA = c.Length; return; }
            Seleziona(c, 0, c.Length - 1, k);
            Array.Sort(c, 0, k);
            e.OrdinatiFinoA = k;
        }
        public static void OrdinaTutto(Esito e)
        {
            lock (e.Blocco)
            {
                if (e.OrdinatiFinoA >= e.Chiavi.Length) return;
                Array.Sort(e.Chiavi, e.OrdinatiFinoA, e.Chiavi.Length - e.OrdinatiFinoA);
                e.OrdinatiFinoA = e.Chiavi.Length;
            }
        }
        // quickselect: porta i k piu piccoli nelle prime k posizioni
        static void Seleziona(ulong[] a, int sx, int dx, int k)
        {
            var rnd = new Random(1);
            while (sx < dx)
            {
                ulong perno = a[sx + rnd.Next(dx - sx + 1)];
                int i = sx, j = dx;
                while (i <= j)
                {
                    while (a[i] < perno) i++;
                    while (a[j] > perno) j--;
                    if (i <= j) { var t = a[i]; a[i] = a[j]; a[j] = t; i++; j--; }
                }
                if (k - 1 <= j) dx = j; else if (k - 1 >= i) sx = i; else return;
            }
        }

        // 0 nome identico, 1 inizia cosi (o jolly), 2 contiene, 3 solo nel percorso, -1 niente
        int Livello(Volume v, int rec, byte* nome, int len, bool piega, List<Parola> parole, byte[][] memo, Lavoro lav)
        {
            if (parole.Count == 0) return 2;
            bool tutteNelNome = true, primaAllInizio = false;
            for (int i = 0; i < parole.Count; i++)
            {
                var w = parole[i];
                if (w.Percorso)
                {
                    if (!w.Jolly)
                    {
                        // il percorso della cartella che lo contiene ha gia la parola? (calcolato una volta per cartella)
                        if (w.Coda.Length > 0)
                        {
                            if (PercorsoHa(v, v.Padre[rec], w.B, memo[i], lav)) continue;
                            // altrimenti la parola deve finire nel nome: il nome deve iniziare con la parte dopo l'ultima "\"
                            if (len < w.Coda.Length || Trova(nome, w.Coda.Length, piega, w.Coda) != 0) return -1;
                        }
                        // parola che finisce con "\": la parte prima deve essere nel percorso della cartella
                        else if (!PercorsoHa(v, v.Padre[rec], w.Radice, memo[i], lav)) return -1;
                    }
                    int lp = CostruisciPercorso(v, rec, lav);
                    fixed (byte* pp = lav.Buffer)
                    {
                        bool ok = w.Jolly ? Jolly(pp, lp, false, w.B) : Trova(pp, lp, false, w.B) >= 0;
                        if (!ok) return -1;
                    }
                    continue;
                }
                if (w.Jolly)
                {
                    if (!Jolly(nome, len, piega, w.B)) return -1;
                    if (i == 0) primaAllInizio = true;
                    continue;
                }
                int pos = Trova(nome, len, piega, w.B);
                if (pos >= 0) { if (i == 0 && pos == 0) primaAllInizio = true; continue; }
                tutteNelNome = false;
                if (!AntenatoHa(v, v.Padre[rec], i, w.B, memo[i], lav)) return -1;
            }
            if (!tutteNelNome) return 3;
            if (parole.Count == 1 && !parole[0].Jolly && !parole[0].Percorso && len == parole[0].B.Length) return 0;
            return primaAllInizio ? 1 : 2;
        }

        bool AntenatoHa(Volume v, int r, int idx, byte[] w, byte[] memo, Lavoro lav)
        {
            var catena = lav.Catena; catena.Clear();
            byte esito = 1;
            int giri = 0;
            while (true)
            {
                if (r == v.RadiceRec && v.RadiceRete != null)
                {
                    // sul NAS anche il nome della cartella condivisa vale come cartella sopra (\\nas\Repertorio -> "repertorio")
                    var rp = v.RadicePiegata;
                    fixed (byte* p = rp) esito = Trova(p, rp.Length, false, w) >= 0 ? (byte)2 : (byte)1;
                    break;
                }
                if (r == v.RadiceRec || r < 0 || r >= memo.Length || (v.Flag[r] & Volume.USATO) == 0 || giri++ > 512) { esito = 1; break; }
                byte m = memo[r];
                if (m != 0) { esito = m; break; }
                catena.Add(r);
                if (ContieneNome(v, r, w)) { esito = 2; break; }
                r = v.Padre[r];
            }
            // memo[c] = "c o una cartella sopra c contiene la parola": vale per tutta la catena guardata
            foreach (var c in catena) memo[c] = esito;
            return esito == 2;
        }

        // memo[c] = 2 se il percorso intero della cartella c contiene la parola, 1 se no
        bool PercorsoHa(Volume v, int r, byte[] w, byte[] memo, Lavoro lav)
        {
            if (r < 0 || r >= memo.Length) return false;
            if (memo[r] != 0) return memo[r] == 2;
            var catena = new List<int>(32);
            int x = r, giri = 0;
            while (x >= 0 && x < memo.Length && memo[x] == 0 && giri++ < 512)
            {
                catena.Add(x);
                if (x == v.RadiceRec || !v.Usato(x)) break;
                x = v.Padre[x];
            }
            for (int i = catena.Count - 1; i >= 0; i--)
            {
                int c = catena[i];
                int p = c == v.RadiceRec ? -1 : v.Padre[c];
                if (p >= 0 && p < memo.Length && memo[p] == 2) { memo[c] = 2; continue; }
                int lp = CostruisciPercorso(v, c, lav);
                fixed (byte* pp = lav.Buffer) memo[c] = Trova(pp, lp, false, w) >= 0 ? (byte)2 : (byte)1;
            }
            return memo[r] == 2;
        }

        bool ContieneNome(Volume v, int r, byte[] w)
        {
            if ((v.Flag[r] & Volume.NON_ASCII) != 0)
            {
                var pb = v.Piegati.TryGetValue(r, out var x) ? x : new byte[0];
                fixed (byte* p = pb) return Trova(p, pb.Length, false, w) >= 0;
            }
            fixed (byte* p = &v.Pool[v.Off[r]]) return Trova(p, v.Len[r], true, w) >= 0;
        }

        // percorso intero piegato in lav.Buffer, restituisce la lunghezza
        int CostruisciPercorso(Volume v, int rec, Lavoro lav)
        {
            var catena = lav.Catena; catena.Clear();
            int r = rec, giri = 0;
            while (r != v.RadiceRec && v.Usato(r) && giri++ < 512) { catena.Add(r); r = v.Padre[r]; }
            int pos = 0;
            void Metti(byte b) { if (pos >= lav.Buffer.Length) Array.Resize(ref lav.Buffer, lav.Buffer.Length * 2); lav.Buffer[pos++] = b; }
            foreach (var b in v.RadicePiegata) Metti(b);   // "c:\" oppure "\\nas\condivisione\"
            for (int i = catena.Count - 1; i >= 0; i--)
            {
                int c = catena[i];
                if ((v.Flag[c] & Volume.NON_ASCII) != 0 && v.Piegati.TryGetValue(c, out var pb)) foreach (var b in pb) Metti(b);
                else { int o = v.Off[c], l = v.Len[c]; for (int k = 0; k < l; k++) Metti(Piega.Basso[v.Pool[o + k]]); }
                if (i > 0) Metti((byte)'\\');
            }
            return pos;
        }

        static int Trova(byte* s, int n, bool piega, byte[] w)
        {
            int m = w.Length;
            if (m == 0) return 0;
            if (m > n) return -1;
            byte primo = w[0];
            fixed (byte* pw = w)
            {
                if (piega)
                {
                    for (int i = 0; i <= n - m; i++)
                    {
                        if (Piega.Basso[s[i]] != primo) continue;
                        int k = 1;
                        while (k < m && Piega.Basso[s[i + k]] == pw[k]) k++;
                        if (k == m) return i;
                    }
                }
                else
                {
                    for (int i = 0; i <= n - m; i++)
                    {
                        if (s[i] != primo) continue;
                        int k = 1;
                        while (k < m && s[i + k] == pw[k]) k++;
                        if (k == m) return i;
                    }
                }
            }
            return -1;
        }

        // * e ? su tutto il nome
        static bool Jolly(byte* s, int n, bool piega, byte[] p)
        {
            int i = 0, j = 0, stella = -1, segno = 0;
            while (i < n)
            {
                byte c = piega ? Piega.Basso[s[i]] : s[i];
                if (j < p.Length && (p[j] == '?' || p[j] == c)) { i++; j++; }
                else if (j < p.Length && p[j] == '*') { stella = j++; segno = i; }
                else if (stella >= 0) { j = stella + 1; i = ++segno; }
                else return false;
            }
            while (j < p.Length && p[j] == '*') j++;
            return j == p.Length;
        }

        static bool FinisceCon(byte* s, int n, bool piega, byte[][] est)
        {
            foreach (var e in est)
            {
                if (e.Length > n) continue;
                int k = 0;
                while (k < e.Length && (piega ? Piega.Basso[s[n - e.Length + k]] : s[n - e.Length + k]) == e[k]) k++;
                if (k == e.Length) return true;
            }
            return false;
        }

        static List<Parola> Dividi(string testo)
        {
            var parole = new List<Parola>();
            foreach (var pezzo in Piega.Testo(testo ?? "").Replace('/', '\\').Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var w = new Parola { B = Encoding.UTF8.GetBytes(pezzo), Jolly = pezzo.IndexOfAny(new[] { '*', '?' }) >= 0, Percorso = pezzo.IndexOf('\\') >= 0, Coda = Encoding.UTF8.GetBytes(pezzo.Substring(pezzo.LastIndexOf('\\') + 1)), Radice = Encoding.UTF8.GetBytes(pezzo.TrimEnd('\\')) };
                if (w.B.Length > 0 && !(w.Jolly && pezzo.Trim('*').Length == 0)) parole.Add(w);
            }
            return parole;
        }

        // ---------- pagina di risultati ----------
        public List<(long chiave, bool cartella, string percorso)> Pagina(Esito e, int da, int quanti)
        {
            var righe = new List<(long, bool, string)>();
            if (e == null) return righe;
            if (da + quanti > e.OrdinatiFinoA) OrdinaTutto(e);
            for (int i = da; i < Math.Min(e.Chiavi.Length, da + quanti); i++)
            {
                ulong c = e.Chiavi[i];
                int vi = (int)((c >> 32) & 0xffff), rec = (int)(c & 0xffffffff);
                if (vi >= e.Volumi.Length) continue;
                var v = e.Volumi[vi];
                v.Blocco.EnterReadLock();
                try
                {
                    if (!v.Usato(rec)) { righe.Add(((long)v.Lettera << 32 | (uint)rec, false, "")); continue; }
                    righe.Add(((long)v.Lettera << 32 | (uint)rec, (v.Flag[rec] & Volume.CARTELLA) != 0, v.Percorso(rec)));
                }
                finally { v.Blocco.ExitReadLock(); }
            }
            return righe;
        }

        public int VolumeIndice(Volume v) { lock (BloccoVolumi) return Volumi.IndexOf(v); }

        public void SegnaAperto(long chiave)
        {
            lock (Aperti) { Aperti.TryGetValue(chiave, out int n); Aperti[chiave] = n + 1; }
        }

        public long Voci() { lock (BloccoVolumi) return Volumi.Sum(v => (long)v.Usati); }
    }
}
