# Giggio Cerca (Alt+Spazio). Lo fa partire il Giggio Notch con --sottofondo; gira da utente normale.
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
[void][Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $dir "bin\GiggioCerca.dll")))
[GiggioCerca.Cerca]::Avvia($dir, ($args -contains "--sottofondo"))
