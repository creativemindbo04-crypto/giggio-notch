using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

namespace GiggioCerca
{
    // Trasforma un testo nella forma usata per cercare: minuscolo e senza accenti
    static class Piega
    {
        public static readonly byte[] Basso = new byte[256];
        static Piega() { for (int i = 0; i < 256; i++) Basso[i] = (byte)(i >= 'A' && i <= 'Z' ? i + 32 : i); }

        public static string Testo(string s)
        {
            bool semplice = true;
            foreach (char c in s) if (c > 127) { semplice = false; break; }
            if (semplice) return s.ToLowerInvariant();
            var d = s.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(d.Length);
            foreach (char c in d)
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString().Normalize(NormalizationForm.FormC);
        }
        public static byte[] Byte(string s) => Encoding.UTF8.GetBytes(Testo(s));
    }

    // Tutti i nomi di un disco. L'indice di ogni voce e il numero del suo record nella MFT
    // (o un numero progressivo quando il disco e letto da utente normale).
    sealed class Volume
    {
        public const byte USATO = 1, CARTELLA = 2, NON_ASCII = 4, ESCLUSO = 8;

        public char Lettera;
        public string RadiceRete;          // \\server\condivisione\ per le cartelle del NAS (Lettera e allora un codice interno)
        public string Radice => RadiceRete ?? Lettera + ":\\";
        public string NomeStato => RadiceRete != null ? RadiceRete.TrimEnd('\\') : Lettera.ToString();
        byte[] radicePiegata;
        public byte[] RadicePiegata => radicePiegata ?? (radicePiegata = Piega.Byte(Radice));
        public uint Seriale;
        public ulong JournalId;
        public long ProssimoUsn;
        public bool DaMft;                 // true: letto dalla MFT (Indice), false: scansione delle cartelle
        public int RadiceRec = 5;
        public DateTime UltimoAgg = DateTime.Now;

        public int[] Off = new int[0];
        public ushort[] Len = new ushort[0];
        public int[] Padre = new int[0];
        public byte[] Flag = new byte[0];
        public byte[] Pool = new byte[1 << 20];
        public int PoolLen;
        public int Usati;
        public long Spreco;
        public Dictionary<int, byte[]> Piegati = new Dictionary<int, byte[]>();   // nomi con accenti: forma per cercare
        public Dictionary<int, long> Recenti = new Dictionary<int, long>();       // record -> ultimo cambio (ticks)
        public readonly ReaderWriterLockSlim Blocco = new ReaderWriterLockSlim(LockRecursionPolicy.SupportsRecursion);
        public volatile bool EsclusiDaRifare = true;
        public int Versione;               // cresce a ogni modifica

        public int Capacita => Flag.Length;

        public void Prepara(int capacita)
        {
            Array.Resize(ref Off, capacita); Array.Resize(ref Len, capacita);
            Array.Resize(ref Padre, capacita); Array.Resize(ref Flag, capacita);
        }

        void Cresci(int rec)
        {
            if (rec < Flag.Length) return;
            int n = Math.Max(rec + 1, Flag.Length + Flag.Length / 4 + 1024);
            Prepara(n);
        }

        public unsafe void Metti(int rec, int padre, string nome, bool cartella)
        {
            fixed (char* c = nome) Metti(rec, padre, c, nome.Length, cartella);
        }

        // senza creare stringhe: serve per la prima lettura di milioni di nomi
        public unsafe void Metti(int rec, int padre, char* nome, int nchar, bool cartella)
        {
            if (rec < 0) return;
            Cresci(rec);
            if ((Flag[rec] & USATO) != 0) Spreco += Len[rec]; else Usati++;
            bool nonAscii = false;
            for (int i = 0; i < nchar; i++) if (nome[i] > 127) { nonAscii = true; break; }
            int nb = nonAscii ? Encoding.UTF8.GetByteCount(nome, nchar) : nchar;
            if (nb > ushort.MaxValue) { nb = ushort.MaxValue; }
            if (PoolLen + nb > Pool.Length)
            {
                long nuovo = Math.Max((long)Pool.Length * 5 / 4, PoolLen + nb + (4 << 20));
                if (nuovo > int.MaxValue - 64) nuovo = int.MaxValue - 64;
                Array.Resize(ref Pool, (int)nuovo);
            }
            fixed (byte* p = &Pool[PoolLen])
            {
                if (nonAscii) Encoding.UTF8.GetBytes(nome, nchar, p, nb);
                else for (int i = 0; i < nchar; i++) p[i] = (byte)nome[i];
            }
            Off[rec] = PoolLen; Len[rec] = (ushort)nb; PoolLen += nb;
            Padre[rec] = padre;
            Flag[rec] = (byte)(USATO | (cartella ? CARTELLA : 0) | (nonAscii ? NON_ASCII : 0));
            if (nonAscii) Piegati[rec] = Piega.Byte(new string(nome, 0, nchar)); else if (Piegati.Count > 0) Piegati.Remove(rec);
            if (cartella) EsclusiDaRifare = true;
            Versione++;
        }

        public void Togli(int rec)
        {
            if (rec < 0 || rec >= Flag.Length || (Flag[rec] & USATO) == 0) return;
            if ((Flag[rec] & CARTELLA) != 0) EsclusiDaRifare = true;
            Spreco += Len[rec]; Flag[rec] = 0; Usati--; Piegati.Remove(rec); Recenti.Remove(rec);
            Versione++;
        }

        public bool Usato(int rec) => rec >= 0 && rec < Flag.Length && (Flag[rec] & USATO) != 0;
        public string Nome(int rec) => Encoding.UTF8.GetString(Pool, Off[rec], Len[rec]);

        public string Percorso(int rec)
        {
            var parti = new List<string>(16);
            int r = rec, giri = 0;
            while (r != RadiceRec && Usato(r) && giri++ < 512) { parti.Add(Nome(r)); r = Padre[r]; }
            var sb = new StringBuilder(Radice);
            for (int i = parti.Count - 1; i >= 0; i--) { sb.Append(parti[i]); if (i > 0) sb.Append('\\'); }
            return sb.ToString();
        }

        // Rifiuti di sistema da non mostrare: cestino, System Volume Information, file interni di NTFS,
        // e le cartelle escluse nelle impostazioni (percorsi gia piegati, senza "\" finale).
        public void CalcolaEsclusi(ICollection<string> cartelleEscluse)
        {
            Blocco.EnterWriteLock();
            try
            {
                int n = Flag.Length;
                var stato = new byte[n];   // 0 da vedere, 1 tenuto, 2 escluso
                var catena = new List<int>(64);
                var ultimiNomi = new HashSet<string>();
                foreach (var c in cartelleEscluse) { int i = c.LastIndexOf('\\'); ultimiNomi.Add(i >= 0 ? c.Substring(i + 1) : c); }
                for (int rec = 0; rec < n; rec++)
                {
                    if ((Flag[rec] & USATO) == 0 || stato[rec] != 0) continue;
                    catena.Clear();
                    int r = rec; byte esito = 1;
                    while (true)
                    {
                        if (r == RadiceRec) { esito = 1; break; }
                        if (r < 0 || r >= n || (Flag[r] & USATO) == 0) { esito = 2; break; }   // orfano
                        if (stato[r] != 0) { esito = stato[r]; break; }
                        if (DaMft && r < 24) { stato[r] = 2; esito = 2; break; }            // $MFT, $Extend, ...
                        catena.Add(r);
                        if (catena.Count > 512) { esito = 2; break; }
                        int p = Padre[r];
                        if (p == RadiceRec)
                        {
                            var nome = Piega.Testo(Nome(r));
                            if (nome == "$recycle.bin" || nome == "system volume information" || (DaMft && nome.StartsWith("$"))) { esito = 2; break; }
                        }
                        if ((Flag[r] & CARTELLA) != 0 && ultimiNomi.Count > 0 && ultimiNomi.Contains(Piega.Testo(Nome(r)))
                            && cartelleEscluse.Contains(Piega.Testo(Percorso(r)))) { esito = 2; break; }
                        r = p;
                    }
                    foreach (var c in catena) stato[c] = esito;
                    if (stato[rec] == 0) stato[rec] = esito;
                }
                for (int rec = 0; rec < n; rec++)
                {
                    if ((Flag[rec] & USATO) == 0) continue;
                    if (stato[rec] == 2) Flag[rec] |= ESCLUSO; else Flag[rec] &= unchecked((byte)~ESCLUSO);
                }
                EsclusiDaRifare = false;
            }
            finally { Blocco.ExitWriteLock(); }
        }

        // Compatta i nomi (dopo tanti rinomini/cancellazioni)
        public void Compatta()
        {
            if (Spreco < PoolLen / 3) return;
            var nuovo = new byte[Math.Max(1 << 20, PoolLen - (int)Math.Min(Spreco, PoolLen) + (1 << 20))];
            int pos = 0;
            for (int r = 0; r < Flag.Length; r++)
            {
                if ((Flag[r] & USATO) == 0) continue;
                Buffer.BlockCopy(Pool, Off[r], nuovo, pos, Len[r]); Off[r] = pos; pos += Len[r];
            }
            Pool = nuovo; PoolLen = pos; Spreco = 0;
        }

        public long Memoria() => Off.Length * 4L + Len.Length * 2L + Padre.Length * 4L + Flag.Length + Pool.Length + Piegati.Count * 64L;
    }
}
