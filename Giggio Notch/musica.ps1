# Giggio Notch - legge cosa suona in Windows (Spotify, Chrome, YouTube...) e riceve i comandi play/pausa/avanti/indietro.
# Stampa una riga JSON quando cambia qualcosa. Legge i comandi da stdin: play | next | prev
$ErrorActionPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$asTaskGen = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
  $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Await-Op($op, [Type]$tipo) {
  $t = $asTaskGen.MakeGenericMethod($tipo).Invoke($null, @($op))
  if ($t.Wait(2000)) { return $t.Result } else { return $null }
}
[void][Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows.Media.Control, ContentType = WindowsRuntime]
$tipoMgr = [Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager]
$tipoProp = [Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties]
[void][Windows.Storage.Streams.IRandomAccessStreamWithContentType, Windows.Storage.Streams, ContentType = WindowsRuntime]
$tipoStream = [Windows.Storage.Streams.IRandomAccessStreamWithContentType]
# PowerShell non vede i metodi dello stream WinRT: si chiamano per riflessione
$metodoStream = [System.IO.WindowsRuntimeStreamExtensions].GetMethod('AsStreamForRead', [type[]]@([Windows.Storage.Streams.IInputStream]))
$propTipo = [Windows.Storage.Streams.IContentTypeProvider].GetProperty('ContentType')
# copertina della canzone come immagine base64 (data URL)
function Leggi-Copertina($p) {
  try {
    if (-not $p -or -not $p.Thumbnail) { return '' }
    $s = Await-Op ($p.Thumbnail.OpenReadAsync()) $tipoStream
    if (-not $s) { return '' }
    $net = $metodoStream.Invoke($null, @($s))
    $ms = New-Object System.IO.MemoryStream
    $net.CopyTo($ms); $net.Dispose()
    if ($ms.Length -lt 200) { return '' }
    $ct = "$($propTipo.GetValue($s))"; if (-not $ct -or $ct -notmatch '^image/') { $ct = 'image/jpeg' }
    return "data:$ct;base64," + [Convert]::ToBase64String($ms.ToArray())
  } catch { return '' }
}
$mgr = Await-Op ($tipoMgr::RequestAsync()) $tipoMgr
if (-not $mgr) { '{"errore":"musica non disponibile"}'; exit 1 }

$inp = New-Object System.IO.StreamReader([Console]::OpenStandardInput())
$lettura = $inp.ReadLineAsync()
$ultimo = ''
$giri = 0
$copChiave = $null; $copertina = ''; $copTentativi = 0
while ($true) {
  # comandi in arrivo
  if ($lettura.IsCompleted) {
    $cmd = $lettura.Result
    if ($null -eq $cmd) { exit 0 }
    $s = $mgr.GetCurrentSession()
    if ($s) {
      switch ($cmd.Trim()) {
        'play' { [void]$s.TryTogglePlayPauseAsync() }
        'next' { [void]$s.TrySkipNextAsync() }
        'prev' { [void]$s.TrySkipPreviousAsync() }
      }
    }
    $lettura = $inp.ReadLineAsync()
    Start-Sleep -Milliseconds 300
    $ultimo = ''
  }
  $giri++
  if ($giri % 3 -eq 0 -or $ultimo -eq '') {
    $s = $mgr.GetCurrentSession()
    $o = @{ c = $false }
    if ($s) {
      $p = Await-Op ($s.TryGetMediaPropertiesAsync()) $tipoProp
      $info = $s.GetPlaybackInfo()
      $app = $s.SourceAppUserModelId
      if ($app -match '\\([^\\]+)\.exe$') { $app = $Matches[1] } elseif ($app -match '!') { $app = ($app -split '!')[-1] }
      $app = ($app -replace '\.exe$', '')
      $chiave = "$app|$($p.Title)|$($p.Artist)"
      if ($chiave -ne $copChiave) { $copChiave = $chiave; $copertina = ''; $copTentativi = 0 }
      # Spotify a volte da la copertina un attimo dopo il cambio canzone: riprova qualche volta
      if (-not $copertina -and $copTentativi -lt 6) { $copTentativi++; $copertina = Leggi-Copertina $p }
      $o = @{ c = $true; titolo = "$($p.Title)"; artista = "$($p.Artist)"; album = "$($p.AlbumTitle)"
              suona = ($info.PlaybackStatus.ToString() -eq 'Playing'); app = "$app"; copertina = $copertina }
    }
    $j = $o | ConvertTo-Json -Compress
    if ($j -ne $ultimo) { [Console]::Out.WriteLine($j); [Console]::Out.Flush(); $ultimo = $j }
  }
  Start-Sleep -Milliseconds 400
}
