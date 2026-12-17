# Giggio Notch + Giggio Cerca - installazione su un PC nuovo
# Si lancia con INSTALLA.bat (doppio clic). Windows chiede una volta il permesso di amministratore:
# serve per il lettore sensori (gradi, ventole, FPS) e per l'Indice dei file di Giggio Cerca.
$ErrorActionPreference = 'Stop'
$qui  = Split-Path -Parent $MyInvocation.MyCommand.Path
$base = Join-Path $env:LOCALAPPDATA 'Programs\Giggio'
$notch = Join-Path $base 'Giggio Notch'
$cerca = Join-Path $base 'Giggio Cerca'
function Ok($t)  { Write-Host "OK  $t" -ForegroundColor Green }
function Info($t){ Write-Host "..  $t" -ForegroundColor Cyan }
function No($t)  { Write-Host "!!  $t" -ForegroundColor Yellow }

Write-Host ''
Write-Host '  GIGGIO NOTCH - installazione' -ForegroundColor Magenta
Write-Host ''

# 0. se c'e gia un notch acceso (reinstallazione), lo chiude
Get-CimInstance Win32_Process -Filter "Name='electron.exe'" | Where-Object { $_.CommandLine -match 'Giggio Notch' } |
  ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -match 'avvia-cerca\.ps1' } |
  ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep 1

# 1. copia i file (le impostazioni gia presenti di una vecchia installazione restano)
Info "Copio i file in $base (ci vuole qualche secondo)"
New-Item -ItemType Directory -Force $base | Out-Null
$tieni = @{}
foreach ($f in @("$notch\config.json", "$cerca\dati\impostazioni.txt")) { if (Test-Path $f) { $tieni[$f] = [IO.File]::ReadAllBytes($f) } }
robocopy (Join-Path $qui 'app') $base /E /NFL /NDL /NJH /NJS /NP /R:2 /W:1 | Out-Null
if ($LASTEXITCODE -ge 8) { No 'Copia non riuscita'; Read-Host 'Invio per chiudere'; exit 1 }
foreach ($k in $tieni.Keys) { [IO.File]::WriteAllBytes($k, $tieni[$k]) }
# i file arrivati da internet o da una chiavetta hanno il "segno del web": lo tolgo, altrimenti Windows li blocca
Get-ChildItem $base -Recurse -File | Unblock-File -ErrorAction SilentlyContinue
Ok 'File copiati'

# 2. parte all'accensione del PC
& (Join-Path $notch 'avvio-automatico.ps1') | Out-Null
if (Test-Path (Join-Path ([Environment]::GetFolderPath('Startup')) 'Giggio Notch.lnk')) { Ok 'Partira da solo all''accensione del PC' } else { No 'Avvio automatico non impostato' }

# 3. parti da amministratore: lettore sensori + Indice di Giggio Cerca (una sola richiesta di Windows)
Info 'Ora Windows chiede il permesso di amministratore: premi Si'
$admin = Join-Path $qui 'installa-admin.ps1'
try {
  $p = Start-Process powershell.exe -Verb RunAs -Wait -PassThru -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$admin`"", '-Notch', "`"$notch`"", '-Cerca', "`"$cerca`"", '-Utente', $env:USERNAME
  if ($p.ExitCode -eq 0) { Ok 'Sensori e Indice installati' } else { No "Parte da amministratore finita con codice $($p.ExitCode)" }
} catch { No 'Permesso di amministratore non dato: il notch funziona lo stesso, ma senza gradi/ventole e senza la ricerca dei file. Rilancia INSTALLA.bat per riprovare.' }

# 4. avvisi di Claude Code / ChatGPT nel notch (solo se ci sono sul PC, e solo se si vuole)
$claude = Join-Path $env:USERPROFILE '.claude\settings.json'
$codex  = Join-Path $env:USERPROFILE '.codex'
if ((Test-Path (Split-Path $claude)) -or (Test-Path $codex)) {
  $r = Read-Host 'Usi Claude Code o ChatGPT (Codex) su questo PC? Vuoi vedere nel notch quando lavorano o ti aspettano? (S/N)'
  if ($r -match '^[sSyY]') { & (Join-Path $qui 'collega-ai.ps1') }
}

# 4b. collegamento sul Desktop con l'icona del notch
$W = New-Object -ComObject WScript.Shell
$d = $W.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) 'Giggio Notch.lnk'))
$d.TargetPath = Join-Path $notch 'node_modules\electron\dist\electron.exe'; $d.Arguments = '"' + $notch + '"'; $d.WorkingDirectory = $notch
$d.IconLocation = (Join-Path $notch 'icona.ico') + ',0'; $d.Description = 'Giggio Notch'; $d.Save()

# 5. accende il notch (il collegamento nel menu Start lo crea il notch stesso)
Start-Process (Join-Path $notch 'node_modules\electron\dist\electron.exe') -ArgumentList "`"$notch`"" -WorkingDirectory $notch
Ok 'Notch acceso: porta il mouse in alto al centro dello schermo'
Write-Host ''
Write-Host 'FATTO.' -ForegroundColor Green
Write-Host ' - Scheda App: trascina dentro i programmi dal menu Start o dal Desktop.'
Write-Host ' - Scheda Tempo > Agenda: collega il tuo Google Calendar (segui le istruzioni nel notch).'
Write-Host ' - Alt+Spazio: cerca i file del PC (la prima volta l''Indice ci mette qualche minuto).'
Write-Host ''
Read-Host 'Invio per chiudere'
