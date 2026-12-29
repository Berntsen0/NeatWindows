# Showing the folders by double-clicking the desktop, with the real mouse.
$ErrorActionPreference = 'Stop'
$head = Get-Content "$PSScriptRoot\grid.ps1" -Raw
# The mouse and keyboard helpers of grid.ps1.
Invoke-Expression ([regex]::Match($head, '(?s)Add-Type @".*?\r?\n"@\r?\n').Value)
Add-Type -Path "$PSScriptRoot\..\DesktopView.cs"
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
. "$PSScriptRoot\desktop.ps1"
[In]::SetProcessDPIAware() | Out-Null
if (-not (Wait-Idle 6 50)) { 'SKIPPED: the PC is in use'; exit 2 }
$exe = "$PSScriptRoot\NeatWindows-test.exe"
$work = Join-Path $env:TEMP 'neatwindows-doubleclick'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$work = (New-Item -ItemType Directory $work).FullName; $cfg = "$work\config.json"
$script:failed = 0
function Check($what, $ok) { if (-not $ok) { $script:failed++; "      in front: $([Desk]::Front())" }; "{0}  {1}" -f $(if ($ok) { "ok  " } else { "FAIL" }), $what }
function To($x, $y) { [In]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 40 }
function Btn($f) { [In]::mouse_event($f,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 30 }
function Click { Btn 2; Btn 4 }
function Twice($x, $y) { To $x $y; Click; Click; Start-Sleep -Milliseconds 500 }
function Shown { [In]::At($tx, $ty) -eq $app.Id }
function Gone { Start-Sleep -Milliseconds 2200 }   # they stay for 1 s, then fade
# F24, as the hotkey.
function Hotkey { [In]::keybd_event(0x87,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 80; [In]::keybd_event(0x87,0,2,[IntPtr]::Zero); Start-Sleep -Milliseconds 500 }
function Write-Settings($extra) {
  $c = @{ hotkey=@('F24'); holdMs=0; visibleSeconds=1; realIcons=$false; folders=@(@{ name='zz NW one'; x=$place.x; y=$place.y; apps=@() }) } + $extra
  [IO.File]::WriteAllText($cfg, ($c | ConvertTo-Json -Depth 5)); Start-Sleep -Milliseconds 1800
}
function Saved { (Config).doubleClick }
$place = Get-FreePlace; $tx = $place.px; $ty = $place.py   # on the folder
$x, $y = foreach ($n in 1200, 500) { [int]($n * (Get-Scale)) }   # bare desktop
Write-Settings @{}
$app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru
try {
  Show-Desktop; Start-Sleep 2
  Check 'a file without the setting gets it, on' ((Saved) -eq $true)
  Gone; To $x $y; Click; Start-Sleep -Milliseconds 700
  Check 'one click does not show them' (-not (Shown))
  Click; Start-Sleep -Milliseconds 700
  Check 'nor do two slow clicks' (-not (Shown))
  To $x $y; Click; To ($x + 60) $y; Click; Start-Sleep -Milliseconds 700
  Check 'nor two clicks far apart' (-not (Shown))
  Twice $x $y
  Check 'a double-click shows them, on top' (Shown)
  Gone; Check 'and they go away again' (-not (Shown))
  Start-Sleep -Milliseconds 500; Twice $tx $ty
  Check 'a double-click where a hidden folder is shows them' (Shown)
  Check '... without opening that folder' (-not [In]::Big($app.Id))
  Gone; Hotkey; Check 'the hotkey still works' (Shown)
  Gone
  # Time from the second press until the folder is drawn.
  $ms = foreach ($n in 1..3) {
    To $x $y; Click; $before = [In]::Pixel($tx, $ty); $t = [Diagnostics.Stopwatch]::StartNew(); Btn 2
    while ([In]::Pixel($tx, $ty) -eq $before -and $t.ElapsedMilliseconds -lt 3000) { }
    $t.Elapsed.TotalMilliseconds; Btn 4; Gone }
  "delay until drawn, ms: $(($ms | ForEach-Object { '{0:0}' -f $_ }) -join ', ')"
  # How long a press is held up by the mouse hooks, on and off.
  function HookTime { $all = foreach ($n in 1..7) { To $x $y; $t = [Diagnostics.Stopwatch]::StartNew(); [In]::mouse_event(2,0,0,0,[IntPtr]::Zero); $t.Elapsed.TotalMilliseconds; Btn 4; Start-Sleep -Milliseconds 600 }; ($all | Sort-Object)[3] }
  "median press time, on: {0:0.00} ms" -f (HookTime)
  Write-Settings @{ doubleClick = $false }
  "median press time, off: {0:0.00} ms" -f (HookTime)
  Gone; Twice $x $y
  Check 'turned off, a double-click does nothing' (-not (Shown))
  Hotkey; Check '... and the hotkey works' (Shown)
  Check 'off is kept when saved' ((Saved) -eq $false)
  Check 'no errors logged' (-not (Test-Path "$cfg.errors.log"))
} finally {
  [In]::mouse_event(4,0,0,0,[IntPtr]::Zero); [In]::keybd_event(0x87,0,2,[IntPtr]::Zero)
  Start-Process $exe -ArgumentList "`"$cfg`" --exit" -Wait
  Restore-Windows
  "failed: $script:failed"
}
exit [int]($script:failed -gt 0)
