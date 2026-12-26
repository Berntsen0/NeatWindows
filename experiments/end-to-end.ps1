# Drags a real desktop icon onto a folder. Creates a throwaway shortcut on the desktop,
# then removes it. Run build first:
#   .\build.ps1 -out .\experiments\NeatWindows-test.exe
$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSScriptRoot\..\DesktopView.cs"
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class In {
  [StructLayout(LayoutKind.Sequential)] struct LII { public uint size, time; }
  [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LII i);
  public static double Idle() { var i = new LII { size = 8 }; GetLastInputInfo(ref i); return unchecked((uint)Environment.TickCount - i.time) / 1000.0; }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte s, uint f, IntPtr e);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
}
"@
[In]::SetProcessDPIAware() | Out-Null
Add-Type -AssemblyName System.Windows.Forms
. "$PSScriptRoot\desktop.ps1"
$idle = [Diagnostics.Stopwatch]::StartNew()
while ([In]::Idle() -lt 6) { if ($idle.Elapsed.TotalSeconds -gt 40) { 'SKIPPED: the PC is in use'; exit 2 }; Start-Sleep -Milliseconds 500 }
$exe = "$PSScriptRoot\NeatWindows-test.exe"
$work = Join-Path $env:TEMP 'neatwindows-e2e'; New-Item -ItemType Directory -Force $work | Out-Null
$cfg = "$work\config.json"
$desk = [Environment]::GetFolderPath('Desktop')
$dummy = "$desk\zz NW dummy.lnk"; $folder = "$desk\zz NW folder.lnk"; $second = "$desk\zz NW second.lnk"
foreach ($f in $dummy, $folder, $second) { if (Test-Path -LiteralPath $f) { throw "$f already exists" } }

'{"hotkey":["F24"],"holdMs":300,"visibleSeconds":2,"realIcons":true,"folders":[{"name":"zz NW folder","x":600,"y":500,"apps":["C:\\Windows\\System32\\notepad.exe"]}]}' | Set-Content $cfg -Encoding ascii
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($dummy); $s.TargetPath = "$env:WINDIR\System32\charmap.exe"; $s.Save()
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($second); $s.TargetPath = "$env:WINDIR\System32\charmap.exe"; $s.Save()

function Find($p) { [DesktopView]::Icons() | Where-Object { $_.Path -eq $p } }
function Hidden($p) { [bool]((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::Hidden) }
function Hold { foreach ($k in 0x87) { [In]::keybd_event($k,0,0,0) }; Start-Sleep -Milliseconds 700; foreach ($k in 0x87) { [In]::keybd_event($k,0,2,0) } }
function WaitFor($test) { $t = [Diagnostics.Stopwatch]::StartNew(); while (-not (& $test) -and $t.ElapsedMilliseconds -lt 15000) { Start-Sleep -Milliseconds 100 }; $t.ElapsedMilliseconds }
# Screen point in the middle of the icon picture.
function Spot($i) { if (-not $i) { throw 'the icon is not on the desktop' }; $p = New-Object DesktopView+POINT; $p.x = $i.X + 24; $p.y = $i.Y + 24; [DesktopView]::ClientToScreen([DesktopView]::List(), [ref]$p) | Out-Null; $p }
# Puts a dummy icon on an empty part of the desktop and returns its middle. Real icons must never be dragged.
function Put-Free($path) {
  $o = New-Object DesktopView+POINT; [DesktopView]::ClientToScreen([DesktopView]::List(), [ref]$o) | Out-Null
  $others = @([DesktopView]::Icons() | Where-Object { $_.Path -ne $path } | ForEach-Object { ,@(($_.X + $o.x), ($_.Y + $o.y)) })
  $w = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
  function Near($x, $y) { foreach ($i in $others) { if ([Math]::Abs($i[0] - $x) -lt 90 -and [Math]::Abs($i[1] - $y) -lt 115) { return $true } }; $false }
  $tries = 0
  for ($x = 850; $x -lt $w.Right - 120; $x += 40) { for ($y = 690; $y -lt $w.Bottom - 140; $y += 40) {
    if (Near $x $y) { continue }
    [DesktopView]::MoveToScreen($path, $x, $y) | Out-Null; Start-Sleep -Milliseconds 700
    $now = Find $path; $at = Spot $now
    if (-not (Near ($now.X + $o.x) ($now.Y + $o.y)) -and [DesktopView]::WindowFromPoint($at) -eq [DesktopView]::List()) { return $at }
    $why = "asked $x,$y got $($now.X),$($now.Y) near $(Near ($now.X + $o.x) ($now.Y + $o.y))"; if (++$tries -eq 6) { break }
  } }
  throw "no empty place on the desktop; not dragging ($why)"
}
# Presses the button on a dummy. Icons that were still selected would be dragged along, so only when it is the only one.
function Choose($at) { [In]::SetCursorPos($at.x, $at.y) | Out-Null; Start-Sleep -Milliseconds 150; Button 2; Button 4; Start-Sleep -Milliseconds 800 }
function Grab($path, $at) {
  [In]::SetCursorPos($at.x, $at.y) | Out-Null; Start-Sleep -Milliseconds 150
  if ([DesktopView]::OnlySelected() -ne $path) { throw 'other icons are selected; not dragging' }
  Button 2; Start-Sleep -Milliseconds 60
  if ([DesktopView]::OnlySelected() -ne $path) { Button 4; throw 'other icons are selected; not dragging' }
}
function Button($flags) { [In]::mouse_event($flags,0,0,0,0) }
# The program may be replacing the file at this instant.
function Config { foreach ($n in 1..20) { try { return Get-Content $cfg -Raw | ConvertFrom-Json } catch { if ($n -eq 20) { throw }; Start-Sleep -Milliseconds 50 } } }

$app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru
$shell = New-Object -ComObject Shell.Application; $minimized = $false
try {
  Show-Icons
  # Until it has started: dragging before that drops the icon on the desktop. A second start waits for the first
  # one to answer, but only once the first one holds its mutex (Program.IdFor); before that it would take its place.
  $start = [Diagnostics.Stopwatch]::StartNew()
  $md5 = [Security.Cryptography.MD5]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($cfg.ToLowerInvariant()))
  $id = "NeatWindows.$((Get-Process -Id $PID).SessionId).$([BitConverter]::ToString($md5).Replace('-', ''))"
  $m = $null; WaitFor { [Threading.Mutex]::TryOpenExisting($id, [ref]$m) } | Out-Null
  if (-not $m) { throw 'the program did not start' }; $m.Dispose()
  Start-Process $exe -ArgumentList "`"$cfg`" --folder none" -Wait
  "ready after $($start.ElapsedMilliseconds) ms"; Start-Sleep -Milliseconds 500
  WaitFor { Find $dummy } | Out-Null
  $shell.MinimizeAll(); $minimized = $true; Start-Sleep 1
  # Drop target: the folder at 600,500.
  $from = Put-Free $dummy; Choose $from
  Hold; Start-Sleep -Milliseconds 200
  Grab $dummy $from
  # Slower than the time after which folders hide, to see that they stay while something is dragged.
  foreach ($n in 1..30) { [In]::SetCursorPos([int]($from.x + (646-$from.x)*$n/30), [int]($from.y + (542-$from.y)*$n/30)) | Out-Null; Start-Sleep -Milliseconds 100 }
  Start-Sleep -Milliseconds 300; Button 4
  "drop took effect after $(WaitFor { (Config).folders[0].apps -contains $dummy }) ms"
  $good = (Config).folders[0].apps -contains $dummy -and (Hidden $dummy) -and (Test-Path -LiteralPath $dummy)
  "in folder=$((Config).folders[0].apps -contains $dummy) hidden=$(Hidden $dummy) recorded=$((Config).hidden -contains $dummy) file still exists=$(Test-Path -LiteralPath $dummy)"
  "icon gone from desktop after another $(WaitFor { -not (Find $dummy) }) ms"
  # The same into the opened folder: it must stay open while something is dragged to it, and close on a click elsewhere.
  WaitFor { Find $second } | Out-Null; $from = Put-Free $second; Choose $from
  $id = (Config).folders[0].id; Start-Process $exe -ArgumentList "`"$cfg`" --folder $id" -Wait; Start-Sleep -Milliseconds 700
  $r = Get-PanelRect; $to = @([int](($r.L + $r.R) / 2), [int]($r.B - 60))
  if ([DesktopView]::WindowFromPoint($from) -ne [DesktopView]::List()) { throw 'the folder opened over the icon; not dragging' }
  Grab $second $from
  foreach ($n in 1..20) { [In]::SetCursorPos([int]($from.x + ($to[0]-$from.x)*$n/20), [int]($from.y + ($to[1]-$from.y)*$n/20)) | Out-Null; Start-Sleep -Milliseconds 40 }
  "panel open during the drag=$([bool](Get-Panel))"
  Start-Sleep -Milliseconds 300; Button 4; WaitFor { (Config).folders[0].apps -contains $second } | Out-Null
  $good = $good -and (Config).folders[0].apps -contains $second -and (Hidden $second) -and (Get-Panel)
  "in opened folder=$((Config).folders[0].apps -contains $second) hidden=$(Hidden $second) panel still open=$([bool](Get-Panel))"
  [In]::SetCursorPos(1700, 300) | Out-Null; Start-Sleep -Milliseconds 100; Button 2; Button 4
  "panel closed by a click elsewhere after $(WaitFor { -not (Get-Panel) }) ms"
  Start-Process $exe -ArgumentList "`"$cfg`" --exit" -Wait; Start-Sleep 1
  $good = $good -and -not (Get-Panel)
  "after exit: folder shortcut hidden=$(Hidden $folder)"
  Start-Process $exe -ArgumentList "`"$cfg`" --restore" -Wait
  "restore: dummy hidden=$(Hidden $dummy)"
  "errors logged: $(Test-Path "$cfg.errors.log")"
  $good = $good -and -not (Hidden $folder) -and -not (Hidden $dummy) -and -not (Test-Path "$cfg.errors.log")
  if ($good) { 'ok    everything went as it should' } else { 'FAIL  see the lines above' }
} finally {
  Button 4; Stop-App $app
  Start-Process $exe -ArgumentList "`"$cfg`" --restore" -Wait   # also after a failure
  foreach ($f in $dummy, $folder, $second) { if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force } }
  if ($minimized) { $shell.UndoMinimizeALL() }
  Restore-Icons
}
if (-not $good) { exit 1 }
