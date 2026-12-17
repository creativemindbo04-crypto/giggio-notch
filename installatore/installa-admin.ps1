# Parte da amministratore dell'installazione (la lancia installa.ps1 con la richiesta di Windows).
param([string]$Notch, [string]$Cerca, [string]$Utente)
$ErrorActionPreference = 'Continue'
$codice = 0
Write-Host 'Lettore sensori (gradi, ventole, FPS)...' -ForegroundColor Cyan
try {
  # installa-sensori.ps1 alla fine aspetta qualche secondo: va bene, cosi si leggono i messaggi
  & (Join-Path $Notch 'installa-sensori.ps1')
} catch { Write-Host "Sensori: $($_.Exception.Message)" -ForegroundColor Yellow; $codice = 1 }

Write-Host 'Indice dei file per Giggio Cerca...' -ForegroundColor Cyan
try {
  & (Join-Path $Cerca 'installa-indice.ps1') -Utente $Utente
} catch { Write-Host "Indice: $($_.Exception.Message)" -ForegroundColor Yellow; $codice = 2 }
Start-Sleep 3
exit $codice
