# Toglie Giggio Notch e Giggio Cerca da questo PC (si lancia con DISINSTALLA.bat).
$base = Join-Path $env:LOCALAPPDATA 'Programs\Giggio'
Write-Host 'Chiudo il notch...'
Get-CimInstance Win32_Process -Filter "Name='electron.exe'" | Where-Object { $_.CommandLine -match 'Giggio Notch' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -match 'avvia-cerca\.ps1' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Remove-Item (Join-Path ([Environment]::GetFolderPath('Startup')) 'Giggio Notch.lnk') -ErrorAction SilentlyContinue
Remove-Item (Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Giggio Notch.lnk') -ErrorAction SilentlyContinue
Write-Host 'Tolgo sensori e Indice (Windows chiede il permesso)...'
$cmd = "Unregister-ScheduledTask -TaskName 'Giggio Notch Sensori' -Confirm:`$false -ErrorAction SilentlyContinue; " +
       "Unregister-ScheduledTask -TaskName 'Giggio Cerca - Indice' -Confirm:`$false -ErrorAction SilentlyContinue; " +
       "Get-CimInstance Win32_Process -Filter `"Name='powershell.exe'`" | Where-Object { `$_.CommandLine -match 'sensori\.ps1|avvia-indice\.ps1' } | ForEach-Object { Stop-Process -Id `$_.ProcessId -Force }; " +
       "Remove-Item (Join-Path `$env:ProgramFiles 'Giggio Cerca') -Recurse -Force -ErrorAction SilentlyContinue; " +
       "Remove-Item (Join-Path `$env:ProgramData 'Giggio Cerca') -Recurse -Force -ErrorAction SilentlyContinue"
try { Start-Process powershell.exe -Verb RunAs -Wait -ArgumentList '-NoProfile', '-Command', $cmd } catch { Write-Host 'Permesso non dato: sensori e Indice restano.' -ForegroundColor Yellow }
Start-Sleep 1
Remove-Item $base -Recurse -Force -ErrorAction SilentlyContinue
Write-Host 'Fatto: Giggio Notch e Giggio Cerca tolti. (PawnIO, il driver dei sensori, si toglie da Impostazioni > App.)' -ForegroundColor Green
Read-Host 'Invio per chiudere'
