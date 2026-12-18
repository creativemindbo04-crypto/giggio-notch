# Giggio Cerca

Cerca file e cartelle in tutti i dischi in un attimo, come Everything. Premi la scorciatoia
(di solito Alt+Spazio), scrivi e apri.

## Come si usa
- **Scorciatoia** (si cambia nella scheda **Cerca** del notch): apre la finestrella in alto al centro.
  Premuta di nuovo la chiude.
- Scrivi: i risultati cambiano a ogni lettera.
  - Più parole insieme: devono esserci tutte, in qualunque ordine (`creative mp4`).
  - Maiuscole e accenti non contano (`perche` trova `perché`).
  - `*` e `?` funzionano come in Windows (`*.mp4`, `foto??.jpg`).
  - Con una `\` cerca in tutto il percorso (`tools\giggio`, `desktop\ creative mp4`).
- **Tab** cambia filtro: Tutto, Cartelle, Documenti, Immagini, Video, Audio, Programmi.
- **Freccia giù** entra nella lista. Se scrivi una lettera torni nella casella.
- **Doppio clic** o **Invio** apre. **Ctrl+Invio** apre la cartella con il file selezionato.
- **Tasto destro**: Apri percorso file, Apri, Copia percorso.
- **Esc**, un clic fuori o l'apertura di un file chiudono la finestrella.
- In cima ci sono prima i nomi uguali, poi quelli che iniziano così, poi quelli che lo contengono,
  poi quelli che lo hanno solo nel percorso. A pari merito salgono i file che hai già aperto da qui
  e quelli cambiati di recente.
- I file si aprono sempre da utente normale, mai da amministratore.

## Come è fatto
Sono due pezzi:

1. **Indice**: legge la tabella dei file del disco (la MFT) e il registro dei cambiamenti di
   Windows, quindi si aggiorna da solo senza riscandire. Non apre mai i file.
   - Gira da amministratore, a bassa priorità.
   - Parte all'accesso con l'attività pianificata **"Giggio Cerca - Indice"**, dalla cartella
     `C:\Program Files\Giggio Cerca`.
   - Tiene i dati in `C:\ProgramData\Giggio Cerca\indice\` e scrive il diario in `C:\ProgramData\Giggio Cerca\indice.log`.
   - Parla con Cerca solo attraverso un canale riservato al tuo utente.
2. **Cerca**: la finestrella. La fa partire il **Giggio Notch**: se il notch è spento, la scorciatoia non c'è.
   - Se l'Indice non risponde, dopo 20 secondi fa da solo una scansione di riserva. È più lenta
     (circa 45-60 s per il disco C:) e la finestrella lo scrive.

Non usa Everything né Windows Search.

## Impostazioni (`dati\impostazioni.txt`, oppure scheda Cerca del notch)
- `cerca_acceso=1`: scorciatoia accesa.
- `tasti=Alt+Spazio`: la combinazione. Se un altro programma la usa già, il notch ti avvisa con
  una notifica: scegline un'altra.
- `sopra_giochi=0`: con un gioco a schermo intero la scorciatoia non fa niente (1 = funziona anche lì).
- `dischi_esclusi=`: lettere dei dischi da saltare, per esempio `D,E`. Se è vuoto, si saltano
  solo i dischi sotto 1 GB.
- `escludi=`: cartelle da non mostrare, separate da `;`.
- `rete=auto`: cartelle di rete (NAS) da cercare.
  - `auto`: i NAS già collegati a questo PC (unità di rete come Z: e cartelle di rete già aperte).
  - `0`: niente rete.
  - Un elenco separato da `;`: `\\nas` prende tutte le sue cartelle condivise, `\\nas\cartella` solo quella.
    Esempio: `rete=\\mio-nas;\\altro-nas\Video`.
- `rete_minuti=30`: ogni quanti minuti si rilegge il NAS per trovare i file nuovi (minimo 5).

Il cestino e "System Volume Information" non compaiono mai.

### Il NAS
Sul NAS non c'è la tabella dei file di Windows. Cerca lo legge cartella per cartella:
- La prima volta ci mette qualche minuto. Parte 20 secondi dopo i dischi del PC.
- Poi i file del NAS si cercano veloci come gli altri. Nei risultati hanno il percorso `\\nas\...`.
- Le modifiche fatte da questo PC compaiono subito; quelle fatte da altri PC dopo il prossimo
  giro (`rete_minuti`).
- Se il NAS è spento o irraggiungibile, i suoi file spariscono dai risultati e si riprova al giro dopo.
- Non legge le copie delle istantanee (`@Recently-Snapshot`), i cestini (`@Recycle`, `#recycle`),
  le miniature (`@eaDir`, `.@__thumb`) e i file nascosti del Mac (`._…`, `.DS_Store`).

## Perché parte con PowerShell
Su questo PC è acceso **Smart App Control**, che blocca i programmi compilati qui (exe e dll non
firmati). PowerShell invece è firmato da Microsoft e carica `bin\GiggioCerca.dll` dalla memoria.
Per questo non c'è un `.exe`. Smart App Control resta acceso.

## Dopo una modifica al codice
1. Compila:
   `& "C:\Program Files\dotnet\dotnet.exe" build src\GiggioCerca.csproj -c Release -o bin`
2. Chiudi e riapri il notch: riparte anche Cerca.
3. Se hai cambiato l'Indice (cartelle `src\Comune` o `src\Indice`), reinstallalo. Windows chiede il permesso:
   `Start-Process powershell.exe -Verb RunAs -ArgumentList '-NoProfile -ExecutionPolicy Bypass -File "<questa cartella>\installa-indice.ps1" -Utente <nome utente di Windows>'`
4. Per toglierlo del tutto, usa lo stesso comando con `-Togli`.

## Prove senza tastiera e mouse
- `prova.ps1 indice "notch" "*.mp4"`: cerca tramite l'Indice e scrive i tempi.
- `prova.ps1 riserva "notch"`: scansione di riserva e tempi, in `prova-riserva.txt`.
- `dati\foto.ps1`: fotografa la finestrella senza mostrarla.

## Numeri misurati (17/12/2026, disco C:)
- Lettura MFT: **5,7 s** per **2.783.865** file e cartelle.
- Indice dopo la ricarica: circa 150 MB di memoria, compreso PowerShell.
- Ricerche tramite Indice:
  - "notch": 12 ms
  - `*.mp4`: 10 ms
  - "capcut draft": 21 ms
  - "a": 33 ms (2,7 milioni di risultati)
  - ricerche con `\`: 12-20 ms
- Scansione di riserva da utente normale: 45-60 s.

## Anteprima (Spazio, come QuickLook)
In Esplora file o sul desktop, con un file selezionato, premi **Spazio** e si apre l'anteprima. Funziona anche nella lista di Cerca.
- **Spazio** o **Esc** chiudono l'anteprima. **Invio** apre il file e chiude l'anteprima. Le **frecce** passano al file vicino.
- L'anteprima si chiude anche quando chiudi o riduci a icona la finestra da cui l'hai aperta.
- Non prende il fuoco della tastiera. Se ci clicchi dentro, Spazio ed Esc la chiudono lo stesso.
- Non parte mentre scrivi: rinominando, nella barra dell'indirizzo, nella casella di ricerca o subito dopo una lettera.
- La finestra si apre al centro dello schermo di Esplora file, grande al massimo l'80% dello schermo. Si sposta trascinando la barra in alto e si ridimensiona dai bordi.
- Si accende e si spegne con l'interruttore "Anteprima con Spazio" nella scheda Cerca del notch (`anteprima_accesa=1/0`).

Cosa mostra per ogni tipo di file:
| Tipo | Come |
|---|---|
| Foto: jpg, png, gif animata, bmp, webp, tiff, ico, heic, raw | WIC, girate secondo l'EXIF. Prima compare la miniatura, poi la foto intera. |
| Video | MediaElement con barra di avanzamento e volume. I verticali dell'iPhone vengono raddrizzati con la rotazione scritta nel file. |
| Audio | Copertina, titolo, artista, durata, barra di avanzamento |
| PDF | Windows.Data.Pdf, tutte le pagine scorrendo in verticale. Si disegnano solo quelle vicine alla parte che stai guardando. |
| Testo e codice | Carattere a larghezza fissa, primi 2 MB, codifica riconosciuta da sola |
| Word, Excel, PowerPoint e gli altri file con un'anteprima registrata in Windows | IPreviewHandler, lo stesso sistema del riquadro di anteprima di Esplora file |
| Cartella | Numero di file e cartelle e peso totale (contati mentre guardi), poi i primi elementi |
| zip, jar, nupkg | Elenco del contenuto |
| Tutto il resto | Miniatura grande, tipo, peso, date e pulsante Apri |

Come è fatto:
- Il codice sta in `src\Anteprima\`.
- `Aggancio.cs` ascolta la tastiera solo quando in primo piano ci sono Esplora file, il desktop, Cerca o l'anteprima. Segue i cambi di finestra con SetWinEventHook. Con un gioco in primo piano non ascolta niente. Ascolta solo Spazio, Esc, Invio e le frecce, passa sempre i tasti agli altri programmi e non ne blocca nessuno.
- `Guscio.cs` legge il file selezionato da Esplora file, scegliendo la scheda attiva con le schede di Windows 11, e dal desktop. Prepara anche miniature e proprietà.
- `Vista.cs` disegna la finestra, `Ospite.cs` ospita le anteprime di Office, `Pdf.cs` disegna i PDF.
- Alla chiusura di Cerca il processo si chiude di colpo. Una chiusura normale, dopo aver aperto un PDF, faceva cadere PowerShell (errore 0xC0000409) per colpa di un filo interno della libreria PDF di Windows.

**QuickLook**: se resta aperto, con Spazio si aprono due anteprime. Il notch lo segnala. Per chiuderlo: icona di QuickLook vicino all'orologio, tasto destro, Esci. Per toglierlo dall'avvio: Impostazioni, App, Avvio, spegni QuickLook.

Prove senza tastiera:
- `prova-anteprima.ps1 <file> <file> ...` apre ogni file in un'anteprima fuori dallo schermo e la fotografa in `dati\prove-anteprima\`. I tempi vanno in `prova-anteprima.txt`.
- `prova-anteprima.ps1 -Esplora` scrive il file selezionato in ogni finestra di Esplora file aperta e sul desktop.

Tempi misurati il 17/12/2026, finestra già creata:
- jpg 44-69 ms; webp 54-69 ms; gif animata 171 ms
- HEIC: miniatura a 73-135 ms, foto intera 1,6-1,9 s
- RAW Sony: miniatura a 66 ms, foto intera 0,8 s
- mp4 179-285 ms; MOV 4K 354-485 ms; mp3 138-186 ms
- PDF 13 pagine 61-69 ms; testo 2-8 ms
- docx 80-151 ms (2,9 s la prima volta dopo l'accensione); xlsx 0,7-0,9 s; pptx 0,8-1 s
- zip 32-40 ms; cartella 11-16 ms; altri file 35-38 ms
- Creazione della finestra (una sola volta, all'avvio di Cerca): 200-300 ms
- Lettura del file selezionato: 70 ms da Esplora file, 11 ms dal desktop
- Cerca a riposo, con l'aggancio della tastiera: 178 MB, CPU 0,02 s ogni 30 s
- Dopo aver aperto video, PDF e Office, il processo tiene 130-280 MB in più. Sono le librerie di Windows (codec, lettore video, PDF) che restano caricate. Gli oggetti .NET tornano a 6-7 MB.

## Ricerca dentro il notch (dal 17/12/2026)
- **Alt+Spazio apre la ricerca nella scheda Cerca del notch.** Non serve più la finestrella separata: Cerca riceve il tasto e lo passa al notch con POST `http://127.0.0.1:47900/cerca/apri`. Se il notch non risponde si apre la finestrella di prima. Impostazione `nel_notch=1/0`.
- **Tasti:**
  - Freccia giù porta nella lista dei risultati.
  - **Spazio** (nella lista) apre o chiude l'anteprima del risultato scelto.
  - **Invio** apre il file. **Ctrl+Invio** o tasto destro apre la cartella che lo contiene.
  - **Tab** cambia filtro.
  - **Esc** chiude prima l'anteprima, poi il notch. Lo chiudono anche un altro Alt+Spazio o un clic fuori dal notch.
- **Come passano i dati:** il notch scrive sulla pipe `GiggioCerca.Finestra` la riga `cerca \t filtro \t da \t quanti \t testo` e Cerca risponde con una riga JSON (totale, ms, righe con percorso, peso e data). Ci sono anche i comandi `apri`, `cartella`, `anteprima`, `anteprima-segui` e `anteprima-chiudi`. Per il notch Cerca usa una connessione all'Indice tutta sua.
- Ricerca "giggio notch" dal notch: 82-86 ms, compreso il viaggio notch → Cerca → Indice.

## Memoria dell'Indice
Dopo ricerche pesanti (per esempio "a", con 2,7 milioni di risultati) .NET tiene da parte memoria vuota. Venti secondi dopo l'ultima ricerca l'Indice fa una pulizia e la restituisce a Windows. Misura: 159 MB prima, 305 MB subito dopo le ricerche, 163 MB 45 secondi dopo. I timer sono in campi statici: un Timer senza riferimenti lo porta via il GC, ed era il motivo per cui la pulizia non partiva.
