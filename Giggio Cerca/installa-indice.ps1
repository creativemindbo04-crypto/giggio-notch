# Installa "Giggio Cerca - Indice": va lanciato come amministratore (Windows chiede il permesso).
# Copia l'Indice in C:\Program Files\Giggio Cerca (cartella che solo l'amministratore puo cambiare)
# e crea l'attivita pianificata che lo fa partire all'accesso, con i privilegi piu elevati.
# Per toglierlo:  installa-indice.ps1 -Togli
param([switch]$Togli, [string]$Utente = $env:USERNAME)
$ErrorActionPreference = "Stop"
$qui = Split-Path -Parent $MyInvocation.MyCommand.Path
$dest = Join-Path $env:ProgramFiles "Giggio Cerca"
$nome = "Giggio Cerca - Indice"
$imp = Join-Path $qui "dati\impostazioni.txt"

Get-ScheduledTask -TaskName $nome -ErrorAction SilentlyContinue | ForEach-Object {
    Stop-ScheduledTask -TaskName $nome -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName $nome -Confirm:$false
}
# ferma un Indice ancora acceso
Get-CimInstance Win32_Process -Filter "name='powershell.exe'" | Where-Object { $_.CommandLine -like "*avvia-indice.ps1*" } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }

if ($Togli) { Write-Host "Indice tolto (la cartella $dest e l'indice in ProgramData restano)."; return }

New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item (Join-Path $qui "bin\GiggioCerca.dll") $dest -Force
Copy-Item (Join-Path $qui "avvia-indice.ps1") $dest -Force
New-Item -ItemType Directory -Force (Join-Path $env:ProgramData "Giggio Cerca\indice") | Out-Null

$ps = Join-Path $env:SystemRoot "System32\WindowsPowerShell\v1.0\powershell.exe"
$arg = "--headless `"$ps`" -NoProfile -ExecutionPolicy Bypass -File `"$dest\avvia-indice.ps1`" -Impostazioni `"$imp`""
$azione = New-ScheduledTaskAction -Execute (Join-Path $env:SystemRoot "System32\conhost.exe") -Argument $arg
$quando = New-ScheduledTaskTrigger -AtLogOn -User $Utente
$chi = New-ScheduledTaskPrincipal -UserId $Utente -LogonType Interactive -RunLevel Highest
$come = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -MultipleInstances IgnoreNew -RestartCount 5 -RestartInterval (New-TimeSpan -Minutes 1) -Priority 7
Register-ScheduledTask -TaskName $nome -Action $azione -Trigger $quando -Principal $chi -Settings $come `
    -Description "Indice dei file per Giggio Cerca (Alt+Spazio). Legge la MFT dei dischi NTFS e non apre mai i file." | Out-Null
Start-ScheduledTask -TaskName $nome
Write-Host "Fatto: '$nome' installato e acceso."
