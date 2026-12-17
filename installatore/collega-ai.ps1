# Fa arrivare al notch gli avvisi di Claude Code e di ChatGPT (Codex): sta lavorando, ti aspetta, ha finito.
# Aggiunge una riga agli "hook" che ci sono gia, senza toglierne nessuno; prima salva una copia del file.
function Ok($t) { Write-Host "OK  $t" -ForegroundColor Green }

# --- Claude Code: hook HTTP in ~/.claude/settings.json ---
$dirC = Join-Path $env:USERPROFILE '.claude'
if (Test-Path $dirC) {
  $f = Join-Path $dirC 'settings.json'
  $j = if (Test-Path $f) { Copy-Item $f "$f.prima-del-notch" -Force; Get-Content $f -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
  if (-not $j.PSObject.Properties['hooks']) { $j | Add-Member hooks ([pscustomobject]@{}) }
  foreach ($ev in 'UserPromptSubmit', 'PreToolUse', 'PostToolUse', 'PermissionRequest', 'Notification', 'Stop', 'StopFailure', 'SessionEnd') {
    $lista = @(); if ($j.hooks.PSObject.Properties[$ev]) { $lista = @($j.hooks.$ev) }
    if (($lista | ConvertTo-Json -Depth 10) -match '47900') { continue }
    $g = [ordered]@{ hooks = @([ordered]@{ type = 'http'; url = 'http://127.0.0.1:47900/claude'; timeout = 2 }) }
    if ($ev -in 'PreToolUse', 'PostToolUse', 'PermissionRequest') { $g.matcher = '*' }
    $lista += [pscustomobject]$g
    $j.hooks | Add-Member -Force $ev $lista
  }
  [IO.File]::WriteAllText($f, ($j | ConvertTo-Json -Depth 20), (New-Object Text.UTF8Encoding $false))
  Ok 'Claude Code collegato al notch'
}

# --- ChatGPT / Codex: hook a comando in ~/.codex/hooks.json ---
$dirX = Join-Path $env:USERPROFILE '.codex'
if (Test-Path $dirX) {
  $f = Join-Path $dirX 'hooks.json'
  $j = if (Test-Path $f) { Copy-Item $f "$f.prima-del-notch" -Force; Get-Content $f -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
  if (-not $j.PSObject.Properties['hooks']) { $j | Add-Member hooks ([pscustomobject]@{}) }
  $cmd = 'curl.exe -s -m 2 --data-binary "@-" "http://127.0.0.1:47900/codex"'
  foreach ($ev in 'UserPromptSubmit', 'PreToolUse', 'PostToolUse', 'PermissionRequest', 'Stop', 'Interrupt', 'SessionEnd') {
    $lista = @(); if ($j.hooks.PSObject.Properties[$ev]) { $lista = @($j.hooks.$ev) }
    if (($lista | ConvertTo-Json -Depth 10) -match '47900') { continue }
    $g = [ordered]@{ hooks = @([ordered]@{ type = 'command'; command = $cmd; timeout = 3 }) }
    if ($ev -in 'PreToolUse', 'PostToolUse', 'PermissionRequest') { $g.matcher = '*' }
    $lista += [pscustomobject]$g
    $j.hooks | Add-Member -Force $ev $lista
  }
  [IO.File]::WriteAllText($f, ($j | ConvertTo-Json -Depth 20), (New-Object Text.UTF8Encoding $false))
  Ok 'ChatGPT (Codex) collegato al notch: chiudi e riapri ChatGPT'
}
