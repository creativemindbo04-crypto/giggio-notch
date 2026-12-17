using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;

namespace GiggioCerca
{
    sealed class Riga
    {
        public long Chiave; public bool Cartella; public string Percorso;
        public string Nome => Percorso.Length <= 3 ? Percorso : Path.GetFileName(Percorso);
        public string Cartellina => Percorso.Length <= 3 ? "" : Path.GetDirectoryName(Percorso);
        // letti al momento, solo per le righe a schermo
        public bool Letto; public long Dimensione = -1; public DateTime Data; public bool Sparito;
    }

    // Da dove arrivano i risultati: l'Indice (amministratore, veloce) o la scansione di riserva dentro Cerca
    interface IFonte
    {
        bool Pronta { get; }
        string Tipo { get; }
        (int totale, double ms, int mostrati) Cerca(string testo, int filtro);
        List<Riga> Pagina(int da, int quanti);
        void Aperto(Riga r);
        string Stato();
        void Rifai();
    }

    sealed class FonteIndice : IFonte, IDisposable
    {
        NamedPipeClientStream pipe; StreamReader r; StreamWriter w;
        readonly object blocco = new object();
        public string Tipo => "Indice";
        public bool Pronta { get { lock (blocco) return pipe != null && pipe.IsConnected; } }

        public bool Collega(int attesaMs)
        {
            lock (blocco)
            {
                try
                {
                    Chiudi();
                    pipe = new NamedPipeClientStream(".", Indice.PIPE, PipeDirection.InOut);
                    pipe.Connect(attesaMs);
                    r = new StreamReader(pipe, new UTF8Encoding(false), false, 1 << 16);
                    w = new StreamWriter(pipe, new UTF8Encoding(false), 1 << 14) { NewLine = "\n" };
                    return Chiedi("V").StartsWith("V\tGiggioCerca");
                }
                catch { Chiudi(); return false; }
            }
        }

        void Chiudi() { try { pipe?.Dispose(); } catch { } pipe = null; r = null; w = null; }

        string Chiedi(string comando)
        {
            w.WriteLine(comando); w.Flush();
            return r.ReadLine() ?? throw new IOException("Indice chiuso");
        }

        public (int, double, int) Cerca(string testo, int filtro)
        {
            lock (blocco)
            {
                var risp = Chiedi("C\t" + filtro + "\t" + (testo ?? "").Replace('\t', ' ').Replace('\n', ' ')).Split('\t');
                if (risp[0] != "R") throw new IOException(risp.Length > 1 ? risp[1] : "risposta strana");
                return (int.Parse(risp[1]), double.Parse(risp[2], System.Globalization.CultureInfo.InvariantCulture), risp.Length > 3 ? int.Parse(risp[3]) : int.Parse(risp[1]));
            }
        }

        public List<Riga> Pagina(int da, int quanti)
        {
            lock (blocco)
            {
                var lista = new List<Riga>(quanti);
                w.WriteLine("P\t" + da + "\t" + quanti); w.Flush();
                string riga;
                while ((riga = r.ReadLine()) != null && riga != ".")
                {
                    var p = riga.Split(new[] { '\t' }, 3);
                    if (p.Length < 3) continue;
                    lista.Add(new Riga { Chiave = long.Parse(p[0]), Cartella = p[1] == "1", Percorso = p[2], Sparito = p[2].Length == 0 });
                }
                return lista;
            }
        }

        public void Aperto(Riga x) { try { lock (blocco) Chiedi("A\t" + x.Chiave + "\t" + x.Percorso); } catch { } }
        public string Stato() { lock (blocco) { var s = Chiedi("S"); return s.Length > 2 ? s.Substring(2) : s; } }
        public void Rifai() { lock (blocco) Chiedi("X\t*"); }
        public void Dispose() { lock (blocco) Chiudi(); }
    }

    sealed class FonteLocale : IFonte, IDisposable
    {
        readonly Gestore g;
        Motore.Esito ultimo;
        public string Tipo => "Riserva";
        public bool Pronta => true;
        public FonteLocale(string fileImpostazioni)
        {
            g = new Gestore(false, null, fileImpostazioni);
            g.Avvia();
        }
        public (int, double, int) Cerca(string testo, int filtro) { ultimo = g.Motore.Cerca(testo, filtro, CancellationToken.None); return (ultimo.Totale, ultimo.Millisecondi, ultimo.Chiavi.Length); }
        public List<Riga> Pagina(int da, int quanti)
        {
            var lista = new List<Riga>();
            foreach (var (k, c, p) in g.Motore.Pagina(ultimo, da, quanti)) lista.Add(new Riga { Chiave = k, Cartella = c, Percorso = p, Sparito = p.Length == 0 });
            return lista;
        }
        public void Aperto(Riga r) => g.SegnaAperto(r.Chiave, r.Percorso);
        public string Stato() => g.Stato();
        public void Rifai() => g.Rifai(null);
        public void Dispose() => g.Dispose();
    }
}
