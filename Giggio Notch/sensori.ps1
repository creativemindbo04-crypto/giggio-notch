# Giggio Notch - lettore sensori (gira come AMMINISTRATORE, avviato dall'attivita pianificata "Giggio Notch Sensori").
# Ogni secondo:
#   - capisce se in primo piano c'e un gioco (cartelle dei giochi o finestra a tutto schermo)
#   - conta gli FPS del gioco con PresentMon (Intel)
#   - legge % e gradi di CPU e GPU, giri e comandi delle ventole con LibreHardwareMonitor
#   - manda tutto al notch (http://127.0.0.1:47900/sensori) e riceve i comandi per le ventole
# Sicurezza ventole: se la CPU supera 90 gradi o la GPU 85, tutte le ventole tornano in automatico.
# All'uscita le ventole tornano sempre in automatico.
$ErrorActionPreference = 'SilentlyContinue'
if ($env:GN_DEBUG) { $ErrorActionPreference = 'Continue' }
$qui = Split-Path -Parent $MyInvocation.MyCommand.Path
$log = Join-Path $qui 'sensori.log'
function Scrivi-Log($t) { try { Add-Content $log "$(Get-Date -Format 'dd/MM HH:mm:ss')  $t" } catch {} }

# una sola copia alla volta
$mutex = New-Object System.Threading.Mutex($false, 'Global\GiggioNotchSensori')
if (-not $mutex.WaitOne(0)) { exit 0 }
# priorita bassa: il gioco viene sempre prima
try { (Get-Process -Id $PID).PriorityClass = 'BelowNormal' } catch {}

Add-Type -Namespace GN -Name Win -MemberDefinition @'
[DllImport("user32.dll")] public static extern System.IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(System.IntPtr h, out uint pid);
[DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern System.IntPtr MonitorFromWindow(System.IntPtr h, uint f);
[DllImport("user32.dll")] public static extern bool GetMonitorInfo(System.IntPtr m, ref MONITORINFO i);
[DllImport("user32.dll")] public static extern System.IntPtr GetShellWindow();
[DllImport("user32.dll")] public static extern System.IntPtr GetDesktopWindow();
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct RECT { public int Left, Top, Right, Bottom; }
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
'@

# ---------- LibreHardwareMonitor ----------
Add-Type -Path (Join-Path $qui 'strumenti\lhm\LibreHardwareMonitorLib.dll')
$pc = New-Object LibreHardwareMonitor.Hardware.Computer
$pc.IsCpuEnabled = $true; $pc.IsGpuEnabled = $true; $pc.IsMotherboardEnabled = $true; $pc.IsControllerEnabled = $true
$pc.Open()
Scrivi-Log "avviato. Hardware: $(($pc.Hardware | % { $_.Name }) -join ', ')"

function Tutti-Sensori {
  foreach ($h in $pc.Hardware) {
    $h.Update()
    foreach ($s in $h.Sensors) { $s }
    foreach ($sh in $h.SubHardware) { $sh.Update(); foreach ($s in $sh.Sensors) { $s } }
  }
}
function Valore($sensori, $tipoHw, $tipo, [string[]]$nomi) {
  foreach ($n in $nomi) {
    $s = $sensori | Where-Object { $_.Hardware.HardwareType.ToString() -match $tipoHw -and $_.SensorType.ToString() -eq $tipo -and $_.Name -eq $n -and $null -ne $_.Value } | Select-Object -First 1
    if ($s) { return [math]::Round([double]$s.Value, 0) }
  }
  return $null
}

# ventole: riporta tutto in automatico
function Ventole-Auto {
  foreach ($s in (Tutti-Sensori)) { if ($s.SensorType.ToString() -eq 'Control' -and $s.Control) { try { $s.Control.SetDefault() } catch {} } }
}

# ---------- riconoscere il gioco ----------
$cartelleGiochi = '\\steamapps\\common\\', '\\Epic Games\\', '\\XboxGames\\', '\\Riot Games\\', '\\EA Games\\', '\\Electronic Arts\\',
  '\\Ubisoft Game Launcher\\games\\', '\\GOG Galaxy\\Games\\', '\\GOG Games\\', '\\Rockstar Games\\', '\\Battle.net\\.+\\', '\\Games\\'
$nonGiochi = 'explorer','chrome','msedge','firefox','opera','brave','comet','code','capcut','resolve','afterfx','adobe media encoder','vlc',
  'spotify','electron','applicationframehost','claude','chatgpt','whatsapp','powerpnt','excel','winword','figma','lockapp','searchhost',
  'startmenuexperiencehost','shellexperiencehost','textinputhost','wmplayer','video.ui','photos','mpc-hc64','obs64','teams','ms-teams','outlook',
  'olk','lightroom','cinema 4d','notepad','steam','steamwebhelper','epicgameslauncher','battle.net','riotclientservices','eadesktop',
  'galaxyclient','upc','dwm','taskmgr','powershell','windowsterminal','cmd','qfinder pro','everything','localsend','blackmagic raw player',
  'dolby access','nvidia app','nvcontainer','alienware command center','gamebar','xboxpcapp','mstsc','remotedesktop'

$cfgData = $null; $cfgOra = [datetime]::MinValue
function Leggi-Config {
  try {
    $f = Join-Path $qui 'config.json'; $ora = (Get-Item $f).LastWriteTime
    if ($ora -ne $script:cfgOra) { $script:cfgData = Get-Content $f -Raw -Encoding UTF8 | ConvertFrom-Json; $script:cfgOra = $ora }
  } catch {}
  return $script:cfgData
}

function Gioco-In-Primo-Piano {
  $h = [GN.Win]::GetForegroundWindow()
  if ($h -eq [IntPtr]::Zero -or $h -eq [GN.Win]::GetShellWindow() -or $h -eq [GN.Win]::GetDesktopWindow()) { return $null }
  $procId = [uint32]0; [void][GN.Win]::GetWindowThreadProcessId($h, [ref]$procId)
  $p = Get-Process -Id $procId
  if (-not $p) { return $null }
  $nome = $p.ProcessName.ToLower(); $percorso = "$($p.Path)"
  $cfg = Leggi-Config
  $extra = @(); $esclusi = @()
  if ($cfg) { $extra = @($cfg.giochiExtra | % { "$_".ToLower() -replace '\.exe$', '' }); $esclusi = @($cfg.nonGiochi | % { "$_".ToLower() -replace '\.exe$', '' }) }
  if ($extra -contains $nome) { return @{ pid = $procId; exe = $p.ProcessName; nome = (Nome-Bello $p) } }
  if ($nonGiochi -contains $nome -or $esclusi -contains $nome) { return $null }
  if ($percorso -match '\\Windows\\') { return $null }
  $inCartella = $false; foreach ($c in $cartelleGiochi) { if ($percorso -match $c) { $inCartella = $true; break } }
  # finestra a tutto schermo (copre tutto il monitor, barra delle applicazioni compresa)
  $r = New-Object GN.Win+RECT; [void][GN.Win]::GetWindowRect($h, [ref]$r)
  $mi = New-Object GN.Win+MONITORINFO; $mi.cbSize = [System.Runtime.InteropServices.Marshal]::SizeOf($mi)
  [void][GN.Win]::GetMonitorInfo([GN.Win]::MonitorFromWindow($h, 2), [ref]$mi)
  $m = $mi.rcMonitor
  $schermoIntero = ($r.Left -le $m.Left -and $r.Top -le $m.Top -and $r.Right -ge $m.Right -and $r.Bottom -ge $m.Bottom)
  if ($inCartella -or $schermoIntero) { return @{ pid = $procId; exe = $p.ProcessName; nome = (Nome-Bello $p) } }
  return $null
}
function Nome-Bello($p) {
  $d = "$($p.MainModule.FileVersionInfo.ProductName)".Trim()
  if (-not $d -or $d.Length -gt 40) { $d = "$($p.MainModule.FileVersionInfo.FileDescription)".Trim() }
  if (-not $d -or $d.Length -gt 40) { $d = $p.ProcessName }
  return $d
}

# ---------- FPS con PresentMon ----------
$pmExe = Join-Path $qui 'strumenti\presentmon\PresentMon.exe'
$pm = $null; $pmPid = 0; $pmLettura = $null; $pmCol = -1; $tempi = New-Object System.Collections.Generic.List[double]
function Ferma-PresentMon {
  if ($script:pm) { try { if (-not $script:pm.HasExited) { $script:pm.Kill() } } catch {} }
  $script:pm = $null; $script:pmPid = 0; $script:pmCol = -1; $script:tempi.Clear()
}
function Avvia-PresentMon($procId) {
  Ferma-PresentMon
  $psi = New-Object System.Diagnostics.ProcessStartInfo $pmExe
  $psi.Arguments = "--process_id $procId --output_stdout --no_console_stats --v1_metrics --stop_existing_session --session_name GiggioNotch --terminate_on_proc_exit --no_track_input --no_track_display"
  $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
  $script:pm = [System.Diagnostics.Process]::Start($psi)
  $script:pmPid = $procId
  $script:pmLettura = $script:pm.StandardOutput.ReadLineAsync()
}
function Leggi-Fps {
  if (-not $script:pm) { return $null }
  $n = 0
  while ($script:pmLettura -and $script:pmLettura.IsCompleted -and $n -lt 5000) {
    $riga = $script:pmLettura.Result; $n++
    if ($null -eq $riga) { $script:pmLettura = $null; break }
    $campi = $riga.Split(',')
    if ($script:pmCol -lt 0) { $script:pmCol = [array]::IndexOf($campi, 'MsBetweenPresents') }
    elseif ($script:pmCol -lt $campi.Count) { $v = 0.0; if ([double]::TryParse($campi[$script:pmCol], [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$v) -and $v -gt 0) { $script:tempi.Add($v) } }
    $script:pmLettura = $script:pm.StandardOutput.ReadLineAsync()
  }
  if ($script:tempi.Count -eq 0) { return $null }
  $media = ($script:tempi | Measure-Object -Average).Average
  $script:tempi.Clear()
  return [math]::Round(1000 / $media, 0)
}

# ---------- invio al notch ----------
$web = New-Object System.Net.WebClient
function Manda($dati) {
  try {
    $web.Headers['Content-Type'] = 'application/json'
    $risposta = $web.UploadString('http://127.0.0.1:47900/sensori', ($dati | ConvertTo-Json -Depth 5 -Compress))
    if ($risposta) { return ($risposta | ConvertFrom-Json) }
  } catch {}
  return $null
}

# ---------- ciclo ----------
$manuali = @{}   # id ventola -> percentuale scelta da Giggio
$serve = $true   # il notch dice se gli servono i numeri (pannello PC/Ventole aperto)
$serveVentole = $false
$ultimoGioco = $null
try {
  while ($true) {
    $gioco = Gioco-In-Primo-Piano
    if ($gioco) { if ($gioco.pid -ne $pmPid -or -not $pm -or $pm.HasExited) { Avvia-PresentMon $gioco.pid } }
    elseif ($pm) { Ferma-PresentMon }

    # RISPARMIO: se non sei in gioco e il notch non mostra i numeri, non si leggono i sensori
    $cambiato = ("$($gioco.pid)" -ne "$ultimoGioco"); $ultimoGioco = $gioco.pid
    if (-not $gioco -and -not $serve -and $manuali.Count -eq 0) {
      if ($cambiato) { $r0 = Manda @{ gioco = $null; leggero = $true }; if ($r0) { $serve = [bool]$r0.serve; $serveVentole = [bool]$r0.serveVentole } }
      else { $r0 = Manda @{ leggero = $true; gioco = $null }; if ($r0) { $serve = [bool]$r0.serve; $serveVentole = [bool]$r0.serveVentole } }
      if (-not $serve) { Start-Sleep -Milliseconds 3000 }; continue
    }

    $sensori = @(Tutti-Sensori)
    $cpuTemp = Valore $sensori 'Cpu' 'Temperature' @('CPU Package', 'Core Max', 'Core Average', 'CPU Cores', 'Core (Tctl/Tdie)')
    $cpuUso  = Valore $sensori 'Cpu' 'Load' @('CPU Total')
    $gpuTemp = Valore $sensori 'GpuNvidia|GpuAmd' 'Temperature' @('GPU Core', 'GPU Hot Spot')
    $gpuUso  = Valore $sensori 'GpuNvidia|GpuAmd' 'Load' @('GPU Core', 'D3D 3D')
    if ($null -eq $gpuUso) { $gpuUso = Valore $sensori 'GpuIntel' 'Load' @('D3D 3D', 'GPU Core') }
    $gpuNome = ($pc.Hardware | Where-Object { $_.HardwareType.ToString() -match 'GpuNvidia|GpuAmd' } | Select-Object -First 1).Name

    # ventole: giri (Fan) e comandi (Control)
    $ventole = @()
    if ($serveVentole -or $manuali.Count -gt 0) {
    foreach ($s in $sensori) {
      if ($s.SensorType.ToString() -eq 'Control' -and $s.Control) {
        $id = $s.Identifier.ToString()
        $giri = $sensori | Where-Object { $_.SensorType.ToString() -eq 'Fan' -and $_.Hardware -eq $s.Hardware -and $_.Index -eq $s.Index } | Select-Object -First 1
        $ventole += @{ id = $id; nome = $s.Name; dove = $s.Hardware.Name; percentuale = $(if ($null -ne $s.Value) { [math]::Round([double]$s.Value) } else { $null })
                      giri = $(if ($giri -and $null -ne $giri.Value) { [math]::Round([double]$giri.Value) } else { $null }); comandabile = $true
                      manuale = $manuali.ContainsKey($id) }
      }
    }
    # ventole che si leggono soltanto (senza comando)
    foreach ($s in $sensori) {
      if ($s.SensorType.ToString() -eq 'Fan' -and -not ($ventole | Where-Object { $_.dove -eq $s.Hardware.Name -and $_.nome -eq $s.Name })) {
        $haComando = $sensori | Where-Object { $_.SensorType.ToString() -eq 'Control' -and $_.Control -and $_.Hardware -eq $s.Hardware -and $_.Index -eq $s.Index }
        if (-not $haComando) { $ventole += @{ id = $s.Identifier.ToString(); nome = $s.Name; dove = $s.Hardware.Name; giri = $(if ($null -ne $s.Value) { [math]::Round([double]$s.Value) } else { $null }); comandabile = $false } }
      }
    }
    }

    # sicurezza: troppo caldo -> tutto in automatico
    $caldo = ($cpuTemp -ge 90) -or ($gpuTemp -ge 85)
    if ($caldo -and $manuali.Count -gt 0) { Ventole-Auto; $manuali.Clear(); Scrivi-Log "troppo caldo (CPU $cpuTemp, GPU $gpuTemp): ventole in automatico" }

    $fps = Leggi-Fps
    if ($cambiato -and $gioco) { Scrivi-Log "gioco riconosciuto: $($gioco.nome) ($($gioco.exe).exe)"; $script:logFps = $true }
    if ($script:logFps -and $null -ne $fps) { Scrivi-Log "FPS: $fps"; $script:logFps = $false }
    $risposta = Manda @{
      gioco = $(if ($gioco) { @{ nome = $gioco.nome; exe = $gioco.exe } } else { $null })
      fps = $fps
      cpu = @{ uso = $cpuUso; temp = $cpuTemp }
      gpu = @{ uso = $gpuUso; temp = $gpuTemp; nome = $gpuNome }
      ventole = $ventole
      sicurezza = $caldo
    }

    if ($risposta) { $serve = [bool]$risposta.serve; $serveVentole = [bool]$risposta.serveVentole }
    # comandi ventole dal notch: [{ id, valore }] (valore null = automatico)
    if ($risposta -and $risposta.ventole) {
      foreach ($c in $risposta.ventole) {
        $s = $sensori | Where-Object { $_.Identifier.ToString() -eq $c.id -and $_.Control } | Select-Object -First 1
        if (-not $s) { continue }
        if ($null -eq $c.valore -or $caldo) { $s.Control.SetDefault(); $manuali.Remove($c.id) }
        else { $v = [math]::Max(20, [math]::Min(100, [double]$c.valore)); $s.Control.SetSoftware([single]$v); $manuali[$c.id] = $v }
        Scrivi-Log "ventola $($s.Hardware.Name) $($s.Name) -> $(if ($null -eq $c.valore) { 'auto' } else { "$($c.valore)%" })"
      }
    }
    Start-Sleep -Milliseconds $(if ($gioco) { 1000 } else { 2000 })
  }
} finally {
  Ventole-Auto
  Ferma-PresentMon
  $pc.Close()
  Scrivi-Log 'chiuso, ventole in automatico'
}
