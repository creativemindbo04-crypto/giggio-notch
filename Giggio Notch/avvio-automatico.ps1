# Mette Giggio Notch tra i programmi che partono all'accensione del PC.
# Per toglierlo: cancella "Giggio Notch.lnk" dalla cartella Esecuzione automatica (Win+R -> shell:startup).
$cartella = [Environment]::GetFolderPath('Startup')
$app = Split-Path -Parent $MyInvocation.MyCommand.Path
$W = New-Object -ComObject WScript.Shell
$lnk = $W.CreateShortcut((Join-Path $cartella 'Giggio Notch.lnk'))
$lnk.TargetPath = Join-Path $app 'node_modules\electron\dist\electron.exe'
$lnk.Arguments = '"' + $app + '"'
$lnk.WorkingDirectory = $app
$lnk.Description = 'Giggio Notch'
if (Test-Path (Join-Path $app 'icona.ico')) { $lnk.IconLocation = (Join-Path $app 'icona.ico') + ',0' }
$lnk.Save()
if (Test-Path (Join-Path $cartella 'Giggio Notch.lnk')) { Write-Host 'FATTO: Giggio Notch partira all accensione del PC' -ForegroundColor Green }
else { Write-Host 'ERRORE: collegamento non creato' -ForegroundColor Red }
