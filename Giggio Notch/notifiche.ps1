# Giggio Notch - legge le notifiche di Windows (WhatsApp, Chrome, Outlook...) e le passa al notch.
# Stampa una riga JSON per ogni notifica nuova. Spegne i banner in basso a destra delle app che notificano
# (la notifica resta nel Centro notifiche) e li riaccende con:  notifiche.ps1 -Ripristina
# Le notifiche di sicurezza di Windows (Defender, Sicurezza e manutenzione) non si toccano.
param([string]$FileBanner = '', [switch]$Ripristina, [switch]$Prova)
$ErrorActionPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$CHIAVE = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings'
$INTOCCABILI = '^(Windows\.Defender|Windows\.SystemToast\.(SecurityAndMaintenance|WindowsDefender|Winlogon|BdeUnlock)|Microsoft\.Windows\.Defender|Windows\.ActionCenter\.)|SecHealthUI|Giggio\.Notch'
if (-not $FileBanner) { $FileBanner = Join-Path $env:APPDATA 'giggio-notch\banner-spenti.json' }

# ---------- banner: chi abbiamo spento e com'era prima ----------
function Leggi-Registro { try { $h = @{}; (Get-Content $FileBanner -Raw -Encoding UTF8 | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $h[$_.Name] = $_.Value }; $h } catch { @{} } }
function Scrivi-Registro($h) {
  New-Item -ItemType Directory -Force (Split-Path $FileBanner) | Out-Null
  [IO.File]::WriteAllText($FileBanner, ($h | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))
}
if ($Ripristina) {
  $h = Leggi-Registro
  foreach ($k in $h.Keys) {
    $p = Join-Path $CHIAVE $k
    if ("$($h[$k])" -eq 'assente') { Remove-ItemProperty -LiteralPath $p -Name ShowBanner -ErrorAction SilentlyContinue }
    else { Set-ItemProperty -LiteralPath $p -Name ShowBanner -Value ([int]$h[$k]) -Type DWord }
  }
  Remove-Item $FileBanner -ErrorAction SilentlyContinue
  "ripristinati $($h.Count)"
  exit 0
}
$spenti = Leggi-Registro
function Spegni-Banner([string]$aumid) {
  if (-not $aumid -or $aumid -match $INTOCCABILI -or $spenti.ContainsKey($aumid)) { return }
  $p = Join-Path $CHIAVE $aumid
  if (-not (Test-Path -LiteralPath $p)) { New-Item -Path $p -Force | Out-Null }
  $prima = (Get-ItemProperty -LiteralPath $p -Name ShowBanner -ErrorAction SilentlyContinue).ShowBanner
  $spenti[$aumid] = if ($null -eq $prima) { 'assente' } else { [int]$prima }
  Set-ItemProperty -LiteralPath $p -Name ShowBanner -Value 0 -Type DWord
  Scrivi-Registro $spenti
}
# all'avvio: tutte le app gia note a Windows
if (-not $Prova) { Get-ChildItem $CHIAVE | ForEach-Object { Spegni-Banner $_.PSChildName } }

# ---------- lettura delle notifiche ----------
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$asTaskGen = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
  $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Await-Op($op, [Type]$tipo) { $t = $asTaskGen.MakeGenericMethod($tipo).Invoke($null, @($op)); if ($t.Wait(3000)) { $t.Result } else { $null } }
$L = [Windows.UI.Notifications.Management.UserNotificationListener, Windows.UI.Notifications, ContentType = WindowsRuntime]::Current
if ("$($L.GetAccessStatus())" -ne 'Allowed') { '{"errore":"Windows non permette di leggere le notifiche"}'; exit 1 }
$tipoLista = [System.Collections.Generic.IReadOnlyList[Windows.UI.Notifications.UserNotification]]
[void][Windows.Storage.Streams.IRandomAccessStreamWithContentType, Windows.Storage.Streams, ContentType = WindowsRuntime]
$tipoStream = [Windows.Storage.Streams.IRandomAccessStreamWithContentType]
$metodoStream = [System.IO.WindowsRuntimeStreamExtensions].GetMethod('AsStreamForRead', [type[]]@([Windows.Storage.Streams.IInputStream]))
$generico = [Windows.UI.Notifications.KnownNotificationBindings]::ToastGeneric
$icone = @{}
function Icona($info) {
  $id = $info.AppUserModelId
  if ($icone.ContainsKey($id)) { return $icone[$id] }
  $url = ''
  try {
    $rif = $info.DisplayInfo.GetLogo((New-Object Windows.Foundation.Size 64, 64))
    $s = Await-Op ($rif.OpenReadAsync()) $tipoStream
    if ($s) {
      $net = $metodoStream.Invoke($null, @($s)); $ms = New-Object IO.MemoryStream; $net.CopyTo($ms); $net.Dispose()
      if ($ms.Length -gt 100) { $url = 'data:image/png;base64,' + [Convert]::ToBase64String($ms.ToArray()) }
    }
  } catch {}
  $icone[$id] = $url
  $url
}
function Leggi-Tutte { Await-Op ($L.GetNotificationsAsync([Windows.UI.Notifications.NotificationKinds]::Toast)) $tipoLista }

$viste = New-Object 'System.Collections.Generic.HashSet[uint32]'
foreach ($n in (Leggi-Tutte)) { [void]$viste.Add($n.Id) }   # quelle gia presenti non si mostrano
if ($Prova) { "notifiche gia presenti: $($viste.Count)" }
'{"pronto":true}'
while ($true) {
  Start-Sleep -Milliseconds 900
  $lista = Leggi-Tutte
  if (-not $lista) { continue }
  foreach ($n in $lista) {
    if (-not $viste.Add($n.Id)) { continue }
    $info = $n.AppInfo; $aumid = "$($info.AppUserModelId)"
    if ($aumid -match 'Giggio\.Notch') { continue }
    if (-not $Prova) { Spegni-Banner $aumid }
    $testi = @()
    try { $b = $n.Notification.Visual.GetBinding($generico); if ($b) { $testi = @($b.GetTextElements() | ForEach-Object { "$($_.Text)" } | Where-Object { $_ }) } } catch {}
    $o = [ordered]@{
      id = $n.Id; app = "$($info.DisplayInfo.DisplayName)"; aumid = $aumid
      titolo = if ($testi.Count) { $testi[0] } else { '' }
      testo = if ($testi.Count -gt 1) { ($testi[1..($testi.Count - 1)] -join "`n") } else { '' }
      ora = $n.CreationTime.LocalDateTime.ToString('HH:mm'); icona = (Icona $info)
    }
    $o | ConvertTo-Json -Compress
  }
  # si dimenticano gli id spariti dal Centro notifiche
  if ($viste.Count -gt 2000) { $viste.Clear(); foreach ($n in $lista) { [void]$viste.Add($n.Id) } }
}
