# Giggio Notch - installazione del lettore sensori (va eseguito come AMMINISTRATORE, una volta sola)
#  1. installa il driver PawnIO (firmato, serve a LibreHardwareMonitor per i gradi della CPU e le ventole)
#  2. crea l'attivita pianificata "Giggio Notch Sensori": parte all'accesso, come amministratore, senza finestre
#  3. la avvia subito
# Per togliere tutto: esegui questo file con il parametro -Togli
param([switch]$Togli)
$qui = Split-Path -Parent $MyInvocation.MyCommand.Path
$nomeAttivita = 'Giggio Notch Sensori'
function Ok($t) { Write-Host "OK  $t" -ForegroundColor Green }
function No($t) { Write-Host "!!  $t" -ForegroundColor Yellow }

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { No 'Serve l''amministratore: riapri con "Esegui come amministratore".'; Read-Host 'Invio per chiudere'; exit 1 }

if ($Togli) {
  Stop-ScheduledTask -TaskName $nomeAttivita -ErrorAction SilentlyContinue
  Unregister-ScheduledTask -TaskName $nomeAttivita -Confirm:$false -ErrorAction SilentlyContinue
  Get-Process PresentMon -ErrorAction SilentlyContinue | Stop-Process -Force
  Ok 'Attivita tolta (PawnIO resta installato: si toglie da Impostazioni > App).'
  Read-Host 'Invio per chiudere'; exit 0
}

# 1. PawnIO
$pawn = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO' -ErrorAction SilentlyContinue
if ($pawn) { Ok "PawnIO gia installato ($($pawn.DisplayVersion))" }
else {
  Write-Host 'Installo PawnIO...'
  $p = Start-Process (Join-Path $qui 'strumenti\pawnio\PawnIO_setup.exe') -ArgumentList '-install', '-silent' -Wait -PassThru
  $pawn = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO' -ErrorAction SilentlyContinue
  if ($pawn) { Ok "PawnIO installato ($($pawn.DisplayVersion))" }
  else {
    No 'Installazione silenziosa non riuscita: si apre il programma di installazione, premi Install.'
    Start-Process (Join-Path $qui 'strumenti\pawnio\PawnIO_setup.exe') -Wait
  }
}

# 2. attivita pianificata
$utente = "$env:USERDOMAIN\$env:USERNAME"
$azione = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$(Join-Path $qui 'sensori.ps1')`"" -WorkingDirectory $qui
$avvio = New-ScheduledTaskTrigger -AtLogOn -User $utente
$chi = New-ScheduledTaskPrincipal -UserId $utente -LogonType Interactive -RunLevel Highest
$imp = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -Priority 7
Register-ScheduledTask -TaskName $nomeAttivita -Action $azione -Trigger $avvio -Principal $chi -Settings $imp -Description 'Giggio Notch: FPS, gradi di CPU e GPU, ventole' -Force | Out-Null
Ok "Attivita '$nomeAttivita' creata (parte all'accesso, come amministratore)"

# 3. avvio
Start-ScheduledTask -TaskName $nomeAttivita
Start-Sleep 4
if (Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -match 'sensori\.ps1' }) { Ok 'Lettore sensori acceso' } else { No 'Il lettore non risulta acceso: guarda sensori.log' }
Write-Host ''
Write-Host 'FATTO. Puoi chiudere questa finestra.' -ForegroundColor Green
Start-Sleep 6
