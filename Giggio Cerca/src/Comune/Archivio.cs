using System;
using System.Collections.Generic;
using System.IO;

namespace GiggioCerca
{
    // Salva e ricarica l'indice di un disco, insieme al punto del registro delle modifiche
    static class Archivio
    {
        const int MAGIA = 0x47435249;   // "GCRI"
        const int VERSIONE = 1;

        public static string File(string cartella, char lettera, uint seriale) => Path.Combine(cartella, lettera + "_" + seriale.ToString("X8") + ".idx");

        // file di una cartella del NAS: il nome viene dal percorso (\\nas\condivisione)
        public static string FileRete(string cartella, string radice)
        {
            uint h = 2166136261;
            foreach (char c in radice.ToLowerInvariant()) { h ^= c; h *= 16777619; }
            return Path.Combine(cartella, "rete_" + h.ToString("X8") + ".idx");
        }

        public static void Salva(Volume v, string cartella)
        {
            Directory.CreateDirectory(cartella);
            string f = v.RadiceRete != null ? FileRete(cartella, v.RadiceRete) : File(cartella, v.Lettera, v.Seriale), tmp = f + ".tmp";
            v.Blocco.EnterWriteLock();
            try
            {
                v.Compatta();
                using (var s = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                using (var w = new BinaryWriter(s))
                {
                    w.Write(MAGIA); w.Write(VERSIONE);
                    w.Write(v.Lettera); w.Write(v.Seriale); w.Write(v.JournalId); w.Write(v.ProssimoUsn); w.Write(v.DaMft); w.Write(v.RadiceRec);
                    w.Write(v.Usati);
                    int n = v.Capacita;
                    w.Write(n);
                    Scrivi(w, v.Off, n * 4); Scrivi(w, v.Len, n * 2); Scrivi(w, v.Padre, n * 4); Scrivi(w, v.Flag, n);
                    w.Write(v.PoolLen); w.Write(v.Pool, 0, v.PoolLen);
                    w.Write(v.Piegati.Count);
                    foreach (var kv in v.Piegati) { w.Write(kv.Key); w.Write(kv.Value.Length); w.Write(kv.Value); }
                }
            }
            finally { v.Blocco.ExitWriteLock(); }
            if (System.IO.File.Exists(f)) System.IO.File.Delete(f);
            System.IO.File.Move(tmp, f);
        }

        public static Volume Carica(string cartella, char lettera, uint seriale, string radiceRete = null)
        {
            string f = radiceRete != null ? FileRete(cartella, radiceRete) : File(cartella, lettera, seriale);
            if (!System.IO.File.Exists(f)) return null;
            try
            {
                using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                using (var r = new BinaryReader(s))
                {
                    if (r.ReadInt32() != MAGIA || r.ReadInt32() != VERSIONE) return null;
                    var v = new Volume { Lettera = r.ReadChar(), Seriale = r.ReadUInt32(), JournalId = r.ReadUInt64(), ProssimoUsn = r.ReadInt64(), DaMft = r.ReadBoolean(), RadiceRec = r.ReadInt32() };
                    v.Usati = r.ReadInt32();
                    int n = r.ReadInt32();
                    v.Prepara(n);
                    Leggi(r, v.Off, n * 4); Leggi(r, v.Len, n * 2); Leggi(r, v.Padre, n * 4); Leggi(r, v.Flag, n);
                    v.PoolLen = r.ReadInt32();
                    v.Pool = new byte[v.PoolLen + (1 << 20)];
                    Leggi(r, v.Pool, v.PoolLen);
                    int np = r.ReadInt32();
                    for (int i = 0; i < np; i++) { int k = r.ReadInt32(); int l = r.ReadInt32(); v.Piegati[k] = r.ReadBytes(l); }
                    if (radiceRete != null) { v.Lettera = lettera; v.RadiceRete = radiceRete; }   // il codice interno cambia da un avvio all'altro
                    else if (v.Lettera != lettera || v.Seriale != seriale) return null;
                    v.EsclusiDaRifare = true;
                    v.UltimoAgg = System.IO.File.GetLastWriteTime(f);
                    return v;
                }
            }
            catch { return null; }
        }

        static void Scrivi(BinaryWriter w, Array a, int byteTot)
        {
            var buf = new byte[1 << 20];
            for (int pos = 0; pos < byteTot; pos += buf.Length)
            {
                int n = Math.Min(buf.Length, byteTot - pos);
                Buffer.BlockCopy(a, pos, buf, 0, n);
                w.Write(buf, 0, n);
            }
        }
        static void Leggi(BinaryReader r, Array a, int byteTot)
        {
            var buf = new byte[1 << 20];
            for (int pos = 0; pos < byteTot;)
            {
                int n = r.Read(buf, 0, Math.Min(buf.Length, byteTot - pos));
                if (n <= 0) throw new EndOfStreamException();
                Buffer.BlockCopy(buf, 0, a, pos, n);
                pos += n;
            }
        }
    }
}
