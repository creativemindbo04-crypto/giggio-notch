using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace GiggioCerca
{
    // Legge la tabella dei file di NTFS (serve l'amministratore) e poi segue il registro delle modifiche (USN journal)
    static unsafe class LettoreMft
    {
        public class RegistroPerso : Exception { public RegistroPerso(string m) : base(m) { } }

        public static SafeFileHandle Apri(char lettera)
        {
            var h = Nativo.CreateFile(@"\\.\" + lettera + ":", Nativo.GENERIC_READ, Nativo.FILE_SHARE_READ | Nativo.FILE_SHARE_WRITE,
                IntPtr.Zero, Nativo.OPEN_EXISTING, 0, IntPtr.Zero);
            if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "Non riesco ad aprire il disco " + lettera + ":");
            return h;
        }

        public static Nativo.USN_JOURNAL_DATA_V0 Registro(SafeFileHandle h)
        {
            Nativo.USN_JOURNAL_DATA_V0 d;
            if (Nativo.DeviceIoControl(h, Nativo.FSCTL_QUERY_USN_JOURNAL, null, 0, &d, sizeof(Nativo.USN_JOURNAL_DATA_V0), out _, IntPtr.Zero)) return d;
            int err = Marshal.GetLastWin32Error();
            if (err != Nativo.ERROR_JOURNAL_NOT_ACTIVE) throw new Win32Exception(err);
            var crea = new Nativo.CREATE_USN_JOURNAL_DATA { MaximumSize = 64UL << 20, AllocationDelta = 8UL << 20 };
            if (!Nativo.DeviceIoControl(h, Nativo.FSCTL_CREATE_USN_JOURNAL, &crea, sizeof(Nativo.CREATE_USN_JOURNAL_DATA), null, 0, out _, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!Nativo.DeviceIoControl(h, Nativo.FSCTL_QUERY_USN_JOURNAL, null, 0, &d, sizeof(Nativo.USN_JOURNAL_DATA_V0), out _, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return d;
        }

        public static int RecordRadice(char lettera)
        {
            using (var h = Nativo.CreateFile(lettera + @":\", 0, Nativo.FILE_SHARE_READ | Nativo.FILE_SHARE_WRITE | Nativo.FILE_SHARE_DELETE,
                IntPtr.Zero, Nativo.OPEN_EXISTING, Nativo.FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero))
            {
                if (h.IsInvalid || !Nativo.GetFileInformationByHandle(h, out var info)) return 5;
                ulong frn = ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow;
                return (int)(frn & 0xFFFFFFFFFFFF);
            }
        }

        static int Rec(ulong frn) => (int)(frn & 0xFFFFFFFFFFFF);

        // quanti record ha la MFT (FSCTL_GET_NTFS_VOLUME_DATA: MftValidDataLength / BytesPerFileRecordSegment)
        static long RecordMft(SafeFileHandle h)
        {
            var buf = new byte[128];
            fixed (byte* b = buf)
            {
                if (!Nativo.DeviceIoControl(h, 0x00090064, null, 0, b, buf.Length, out _, IntPtr.Zero)) return 1 << 20;
                uint perRecord = *(uint*)(b + 48);
                long lunghezza = *(long*)(b + 56);
                return perRecord == 0 ? 1 << 20 : lunghezza / perRecord;
            }
        }

        // Prima lettura completa del disco
        public static Volume Scansiona(char lettera, uint seriale, CancellationToken stop)
        {
            using (var h = Apri(lettera))
            {
                var reg = Registro(h);
                var v = new Volume { Lettera = lettera, Seriale = seriale, DaMft = true, JournalId = reg.UsnJournalID, ProssimoUsn = reg.NextUsn };
                v.RadiceRec = RecordRadice(lettera);
                // tabelle della misura giusta subito (quanti record ha la MFT), cosi non crescono a pezzi
                long record = RecordMft(h);
                int capacita = (int)Math.Min(int.MaxValue / 8, Math.Max(1 << 16, record + 4096));
                v.Prepara(capacita);
                v.Pool = new byte[Math.Max(1 << 20, (long)capacita * 18 > int.MaxValue / 2 ? int.MaxValue / 2 : capacita * 18)];
                var buf = new byte[1 << 20];
                var input = new Nativo.MFT_ENUM_DATA_V0 { StartFileReferenceNumber = 0, LowUsn = 0, HighUsn = reg.NextUsn };
                fixed (byte* b = buf)
                {
                    while (!stop.IsCancellationRequested)
                    {
                        if (!Nativo.DeviceIoControl(h, Nativo.FSCTL_ENUM_USN_DATA, &input, sizeof(Nativo.MFT_ENUM_DATA_V0), b, buf.Length, out int letti, IntPtr.Zero))
                        {
                            int err = Marshal.GetLastWin32Error();
                            if (err == Nativo.ERROR_HANDLE_EOF) break;
                            throw new Win32Exception(err);
                        }
                        if (letti <= 8) break;
                        input.StartFileReferenceNumber = *(ulong*)b;
                        int pos = 8;
                        while (pos < letti)
                        {
                            byte* r = b + pos;
                            int lunghezza = *(int*)r;
                            if (lunghezza <= 0) break;
                            if (*(ushort*)(r + 4) == 2) Applica(v, r, false);
                            pos += lunghezza;
                        }
                    }
                }
                stop.ThrowIfCancellationRequested();
                // toglie lo spazio in piu dei nomi (resta un margine per i file nuovi)
                if (v.Pool.Length > v.PoolLen + (8 << 20)) Array.Resize(ref v.Pool, v.PoolLen + (4 << 20));
                v.EsclusiDaRifare = true;
                v.UltimoAgg = DateTime.Now;
                return v;
            }
        }

        // USN_RECORD_V2: 0 RecordLength, 4 Major, 6 Minor, 8 FRN, 16 ParentFRN, 24 Usn, 32 TimeStamp, 40 Reason,
        // 44 SourceInfo, 48 SecurityId, 52 FileAttributes, 56 FileNameLength, 58 FileNameOffset
        static void Applica(Volume v, byte* r, bool daRegistro)
        {
            int rec = Rec(*(ulong*)(r + 8));
            int padre = Rec(*(ulong*)(r + 16));
            uint motivo = *(uint*)(r + 40);
            uint attr = *(uint*)(r + 52);
            int nl = *(ushort*)(r + 56), no = *(ushort*)(r + 58);
            if (!daRegistro)
            {
                v.Metti(rec, padre, (char*)(r + no), nl / 2, (attr & Nativo.FILE_ATTRIBUTE_DIRECTORY) != 0);
                return;
            }
            if ((motivo & Nativo.USN_REASON_FILE_DELETE) != 0) { v.Togli(rec); return; }
            if ((motivo & (Nativo.USN_REASON_FILE_CREATE | Nativo.USN_REASON_RENAME_NEW_NAME)) != 0)
            {
                v.Metti(rec, padre, new string((char*)(r + no), 0, nl / 2), (attr & Nativo.FILE_ATTRIBUTE_DIRECTORY) != 0);
                lock (v.Recenti) v.Recenti[rec] = DateTime.Now.Ticks;
                return;
            }
            if ((motivo & Nativo.USN_REASON_RENAME_OLD_NAME) != 0) return;
            if ((motivo & (Nativo.USN_REASON_DATA_OVERWRITE | Nativo.USN_REASON_DATA_EXTEND | Nativo.USN_REASON_DATA_TRUNCATION)) != 0
                && v.Usato(rec))
                lock (v.Recenti) { v.Recenti[rec] = DateTime.Now.Ticks; if (v.Recenti.Count > 50000) v.Recenti.Clear(); }
        }

        // Segue le modifiche finche non viene fermato. Lancia RegistroPerso se bisogna rileggere tutto il disco.
        public static void Segui(Volume v, CancellationToken stop, Action dopoModifiche)
        {
            using (var h = Apri(v.Lettera))
            {
                var reg = Registro(h);
                if (reg.UsnJournalID != v.JournalId) throw new RegistroPerso("registro delle modifiche nuovo");
                if (v.ProssimoUsn < reg.FirstUsn || v.ProssimoUsn < reg.LowestValidUsn) throw new RegistroPerso("registro delle modifiche con dei buchi");
                using (stop.Register(() => Nativo.CancelIoEx(h, IntPtr.Zero)))
                {
                    var buf = new byte[256 * 1024];
                    fixed (byte* b = buf)
                    {
                        while (!stop.IsCancellationRequested)
                        {
                            var leggi = new Nativo.READ_USN_JOURNAL_DATA_V0
                            {
                                StartUsn = v.ProssimoUsn,
                                ReasonMask = Nativo.USN_REASON_FILE_CREATE | Nativo.USN_REASON_FILE_DELETE | Nativo.USN_REASON_RENAME_NEW_NAME
                                           | Nativo.USN_REASON_RENAME_OLD_NAME | Nativo.USN_REASON_DATA_OVERWRITE | Nativo.USN_REASON_DATA_EXTEND
                                           | Nativo.USN_REASON_DATA_TRUNCATION,
                                ReturnOnlyOnClose = 0,
                                Timeout = 5,          // secondi
                                BytesToWaitFor = 1,
                                UsnJournalID = v.JournalId
                            };
                            if (!Nativo.DeviceIoControl(h, Nativo.FSCTL_READ_USN_JOURNAL, &leggi, sizeof(Nativo.READ_USN_JOURNAL_DATA_V0), b, buf.Length, out int letti, IntPtr.Zero))
                            {
                                int err = Marshal.GetLastWin32Error();
                                if (stop.IsCancellationRequested) return;
                                if (err == Nativo.ERROR_JOURNAL_ENTRY_DELETED || err == Nativo.ERROR_JOURNAL_NOT_ACTIVE || err == Nativo.ERROR_JOURNAL_DELETE_IN_PROGRESS)
                                    throw new RegistroPerso("registro delle modifiche azzerato (" + err + ")");
                                throw new Win32Exception(err);
                            }
                            if (letti < 8) continue;
                            long prossimo = *(long*)b;
                            if (letti > 8)
                            {
                                v.Blocco.EnterWriteLock();
                                try
                                {
                                    int pos = 8;
                                    while (pos < letti)
                                    {
                                        byte* r = b + pos;
                                        int lunghezza = *(int*)r;
                                        if (lunghezza <= 0) break;
                                        if (*(ushort*)(r + 4) == 2) Applica(v, r, true);
                                        pos += lunghezza;
                                    }
                                    v.ProssimoUsn = prossimo;
                                    v.UltimoAgg = DateTime.Now;
                                }
                                finally { v.Blocco.ExitWriteLock(); }
                                dopoModifiche?.Invoke();
                                // raggruppa le modifiche: un giro al massimo ogni mezzo secondo
                                if (stop.WaitHandle.WaitOne(500)) return;
                            }
                            else v.ProssimoUsn = prossimo;
                        }
                    }
                }
            }
        }
    }
}
