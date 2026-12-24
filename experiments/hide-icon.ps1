# Experiment: can one real desktop icon be hidden and brought back in place?
# Uses a throwaway shortcut that is deleted at the end. No other icon is changed.
Add-Type -Path "$PSScriptRoot\..\DesktopView.cs"
$name = 'zz NeatWindows test'
$path = Join-Path ([Environment]::GetFolderPath('Desktop')) "$name.lnk"
if (Test-Path -LiteralPath $path) { throw "$path already exists" }

function Find { [DesktopView]::Icons() | Where-Object { $_.Path -eq $path } }
function State($label) {
  $mine = Find
  $where = if ($mine) { "at $($mine.X),$($mine.Y)" } else { 'not shown' }
  "{0,-28} icons={1}  test icon {2}" -f $label, [DesktopView]::Icons().Count, $where
}

"auto-arrange: $([DesktopView]::AutoArrange())"
State 'before'
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($path)
$s.TargetPath = "$env:WINDIR\System32\notepad.exe"; $s.Save()
try {
  Start-Sleep 3; State 'created'
  # Put it somewhere distinctive, to see whether hiding loses the place.
  $home0 = Find
  [DesktopView]::Move($path, $home0.X + 300, $home0.Y + 200) | Out-Null
  Start-Sleep 1; State 'moved by NeatWindows'
  $spot = Find
  foreach ($round in 1..2) {
    (Get-Item -LiteralPath $path).Attributes = 'Hidden'
    $t = [Diagnostics.Stopwatch]::StartNew()
    while ((Find) -and $t.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 100 }
    State "hidden ($($t.ElapsedMilliseconds) ms)"
    "  file still at its path: $(Test-Path -LiteralPath $path)"
    (Get-Item -LiteralPath $path -Force).Attributes = 'Normal'
    $t.Restart()
    while (-not (Find) -and $t.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 100 }
    State "unhidden ($($t.ElapsedMilliseconds) ms)"
    [DesktopView]::Move($path, $spot.X, $spot.Y) | Out-Null
    Start-Sleep 1; State 'position restored'
  }
} finally {
  Remove-Item -LiteralPath $path -Force
  Start-Sleep 2; State 'deleted'
}
