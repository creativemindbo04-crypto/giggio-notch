# Giggio Cerca - Indice. Lo fa partire l'attivita pianificata (amministratore), da C:\Program Files\Giggio Cerca.
param([string]$Impostazioni)
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
[void][Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $dir "GiggioCerca.dll")))
$dati = Join-Path $env:ProgramData "Giggio Cerca"
[GiggioCerca.Indice]::Avvia((Join-Path $dati "indice"), $Impostazioni, (Join-Path $dati "indice.log"))
