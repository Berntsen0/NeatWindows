# Stress test of real-icon mode: looks for breakage. Creates a throwaway shortcut and folder on the desktop,
# drags one onto the other with the mouse, then removes both. Run build first:
#   .\build.ps1 -out .\experiments\NeatWindows-test.exe
$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSScriptRoot\..\DesktopView.cs"
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class In {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte s, uint f, IntPtr e);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
}
"@
[In]::SetProcessDPIAware() | Out-Null
$exe = "$PSScriptRoot\NeatWindows-test.exe"
$work = Join-Path $env:TEMP 'neatwindows-e2e'; New-Item -ItemType Directory -Force $work | Out-Null
$cfg = "$work\config.json"
$desk = [Environment]::GetFolderPath('Desktop')
$dummy = "$desk\zz NW dummy.lnk"; $folder = "$desk\zz NW folder.lnk"
foreach ($f in $dummy, $folder) { if (Test-Path -LiteralPath $f) { throw "$f already exists" } }

'{"visibleSeconds":5,"realIcons":true,"folders":[{"name":"zz NW folder","apps":["C:\\Windows\\System32\\notepad.exe"]}]}' | Set-Content $cfg -Encoding ascii
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($dummy); $s.TargetPath = "$env:WINDIR\System32\charmap.exe"; $s.Save()

function Find($p) { [DesktopView]::Icons() | Where-Object { $_.Path -eq $p } }
function Hidden($p) { [bool]((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::Hidden) }
function Hold { foreach ($k in 0x11,0x10,0x20) { [In]::keybd_event($k,0,0,0) }; Start-Sleep -Milliseconds 700; foreach ($k in 0x11,0x10,0x20) { [In]::keybd_event($k,0,2,0) } }
function WaitFor($test) { $t = [Diagnostics.Stopwatch]::StartNew(); while (-not (& $test) -and $t.ElapsedMilliseconds -lt 15000) { Start-Sleep -Milliseconds 100 }; $t.ElapsedMilliseconds }
# Screen point in the middle of the icon picture.
function Spot($i) { $p = New-Object DesktopView+POINT; $p.x = $i.X + 24; $p.y = $i.Y + 24; [DesktopView]::ClientToScreen([DesktopView]::List(), [ref]$p) | Out-Null; $p }
function Button($flags) { [In]::mouse_event($flags,0,0,0,0) }
function Config { Get-Content $cfg -Raw | ConvertFrom-Json }


$d2 = "$desk\zz NW second.txt"; 'x' | Set-Content $d2
$renamed = "$desk\zz NW renamed.lnk"
function Start-App { $script:app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru; Start-Sleep 3 }
function Send($more) { Start-Process $exe -ArgumentList "`"$cfg`" $more"; Start-Sleep 2 }
function Pos($p) { $i = Find $p; if ($i) { "$($i.X),$($i.Y)" } else { 'not shown' } }
function Reveal { Hold; WaitFor { Find $folder } | Out-Null; Start-Sleep -Milliseconds 500 }
$shell = New-Object -ComObject Shell.Application
$shell.MinimizeAll(); Start-Sleep 2
Start-App
try {
  Reveal; Remove-Item -LiteralPath $folder -Force
  WaitFor { $false } | Out-Null    # 15 s, well past the hide time
  Hold; Start-Sleep 3; "F2 delete, then next hotkey: recreated=$(Test-Path $folder)"

  # J: drag while the hotkey is still held.
  Reveal
  $others = [DesktopView]::Icons() | Where-Object { $_.Path -notlike '*zz NW*' }
  $free = $null
  foreach ($y in 200,350,500,650,800) { foreach ($x in 300,500,700,900,1100,1300,1500) {
    if (-not $free -and -not ($others | Where-Object { $_.X -gt $x-150 -and $_.X -lt $x+450 -and [math]::Abs($_.Y-$y) -lt 150 })) { $free = @($x,$y) } } }
  [DesktopView]::Move($folder, $free[0], $free[1]) | Out-Null
  [DesktopView]::Move($dummy, $free[0]+200, $free[1]) | Out-Null
  Start-Sleep 1
  $from = Spot (Find $dummy); $to = Spot (Find $folder)
  foreach ($p in $from,$to) { if ([DesktopView]::WindowFromPoint($p) -ne [DesktopView]::List()) { throw 'desktop covered' } }
  $linksBefore = @(Get-ChildItem $desk -Force).Count
  [In]::SetCursorPos($from.x,$from.y) | Out-Null; Start-Sleep -Milliseconds 200; Button 2
  [In]::keybd_event(0x11,0,0,0); [In]::keybd_event(0x10,0,0,0)
  foreach ($n in 1..20) { [In]::SetCursorPos([int]($from.x+($to.x-$from.x)*$n/20), $from.y) | Out-Null; Start-Sleep -Milliseconds 40 }
  Start-Sleep -Milliseconds 400; Button 4
  [In]::keybd_event(0x10,0,2,0); [In]::keybd_event(0x11,0,2,0); Start-Sleep 4
  "J drag with Ctrl+Shift held: added=$((Config).folders[0].apps -contains $dummy) hidden=$(Hidden $dummy) new desktop files=$(@(Get-ChildItem $desk -Force).Count - $linksBefore)"

  # K: app not running, open a folder through its shortcut.
  Stop-Process -Id $app.Id; Start-Sleep 1
  Send '--folder "zz NW folder"'; Start-Sleep 1
  $p = Get-Process NeatWindows-test; "K cold start from folder: window title handle=$($p.MainWindowHandle -ne 0)"
} finally {
  Get-Process NeatWindows-test -ErrorAction SilentlyContinue | Stop-Process
  foreach ($f in $dummy,$folder,$renamed,$d2) { if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force } }
  $shell.UndoMinimizeALL()
}
