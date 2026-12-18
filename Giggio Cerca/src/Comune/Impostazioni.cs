using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace GiggioCerca
{
    // dati\impostazioni.txt, righe chiave=valore (si cambiano anche dal notch)
    sealed class Impostazioni
    {
        public bool CercaAcceso = true;
        public string Tasti = "Alt+Spazio";
        public bool SopraGiochi = false;
        public bool AnteprimaAccesa = true;
        public bool NelNotch = true;   // Alt+Spazio apre la ricerca dentro il notch (se il notch non risponde: la finestrella)
        public HashSet<char> DischiEsclusi = new HashSet<char>();
        public List<string> CartelleEscluse = new List<string>();
        public bool DischiEsclusiScelti;   // se false si escludono i dischi sotto 1 GB
        // cartelle di rete (NAS): "auto" = i NAS gia collegati a questo PC, "0" = niente rete,
        // oppure elenco separato da ; di \\nas (tutte le sue condivisioni) o \\nas\condivisione
        public string Rete = "auto";
        public int ReteMinuti = 30;       // ogni quanto si rilegge il NAS per i file nuovi

        public static Impostazioni Leggi(string file)
        {
            var i = new Impostazioni();
            try
            {
                if (!File.Exists(file)) return i;
                foreach (var riga in File.ReadAllLines(file, Encoding.UTF8))
                {
                    int p = riga.IndexOf('=');
                    if (p <= 0 || riga.TrimStart().StartsWith("#")) continue;
                    string k = riga.Substring(0, p).Trim().ToLowerInvariant(), val = riga.Substring(p + 1).Trim();
                    switch (k)
                    {
                        case "cerca_acceso": i.CercaAcceso = val != "0"; break;
                        case "tasti": if (val.Length > 0) i.Tasti = val; break;
                        case "sopra_giochi": i.SopraGiochi = val == "1"; break;
                        case "anteprima_accesa": i.AnteprimaAccesa = val != "0"; break;
                        case "nel_notch": i.NelNotch = val != "0"; break;
                        case "dischi_esclusi":
                            i.DischiEsclusiScelti = true;
                            foreach (var c in val.ToUpperInvariant()) if (c >= 'A' && c <= 'Z') i.DischiEsclusi.Add(c);
                            break;
                        case "rete": i.Rete = val.Length == 0 ? "0" : val; break;
                        case "rete_minuti": if (int.TryParse(val, out int m) && m >= 5) i.ReteMinuti = m; break;
                        case "escludi": if (val.Length > 2) i.CartelleEscluse.Add(val.TrimEnd('\\')); break;
                    }
                }
            }
            catch { }
            return i;
        }

        public void Scrivi(string file)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Giggio Cerca - impostazioni (si cambiano anche dal notch)");
            sb.AppendLine("cerca_acceso=" + (CercaAcceso ? 1 : 0));
            sb.AppendLine("tasti=" + Tasti);
            sb.AppendLine("sopra_giochi=" + (SopraGiochi ? 1 : 0));
            sb.AppendLine("anteprima_accesa=" + (AnteprimaAccesa ? 1 : 0));
            sb.AppendLine("nel_notch=" + (NelNotch ? 1 : 0));
            if (DischiEsclusiScelti) sb.AppendLine("dischi_esclusi=" + string.Join(",", DischiEsclusi.OrderBy(c => c)));
            sb.AppendLine("rete=" + Rete);
            sb.AppendLine("rete_minuti=" + ReteMinuti);
            foreach (var c in CartelleEscluse) sb.AppendLine("escludi=" + c);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
        }

        public HashSet<string> EsclusePiegate() => new HashSet<string>(CartelleEscluse.Select(c => Piega.Testo(c.TrimEnd('\\'))));

        public bool DiscoIncluso(DriveInfo d)
        {
            char l = char.ToUpperInvariant(d.Name[0]);
            if (DischiEsclusiScelti) return !DischiEsclusi.Contains(l);
            try { return d.TotalSize >= 1L << 30; } catch { return false; }
        }
    }
}
