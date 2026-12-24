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
$idle = [Diagnostics.Stopwatch]::StartNew()
while ([In]::Idle() -lt 6) { if ($idle.Elapsed.TotalSeconds -gt 40) { 'SKIPPED: the PC is in use'; exit 2 }; Start-Sleep -Milliseconds 500 }
$exe = "$PSScriptRoot\NeatWindows-test.exe"
$work = Join-Path $env:TEMP 'neatwindows-e2e'; New-Item -ItemType Directory -Force $work | Out-Null
$cfg = "$work\config.json"
$desk = [Environment]::GetFolderPath('Desktop')
$dummy = "$desk\zz NW dummy.lnk"; $folder = "$desk\zz NW folder.lnk"
foreach ($f in $dummy, $folder) { if (Test-Path -LiteralPath $f) { throw "$f already exists" } }

'{"hotkey":["F24"],"holdMs":300,"visibleSeconds":2,"realIcons":true,"folders":[{"name":"zz NW folder","x":600,"y":500,"apps":["C:\\Windows\\System32\\notepad.exe"]}]}' | Set-Content $cfg -Encoding ascii
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($dummy); $s.TargetPath = "$env:WINDIR\System32\charmap.exe"; $s.Save()

function Find($p) { [DesktopView]::Icons() | Where-Object { $_.Path -eq $p } }
function Hidden($p) { [bool]((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::Hidden) }
function Hold { foreach ($k in 0x87) { [In]::keybd_event($k,0,0,0) }; Start-Sleep -Milliseconds 700; foreach ($k in 0x87) { [In]::keybd_event($k,0,2,0) } }
function WaitFor($test) { $t = [Diagnostics.Stopwatch]::StartNew(); while (-not (& $test) -and $t.ElapsedMilliseconds -lt 15000) { Start-Sleep -Milliseconds 100 }; $t.ElapsedMilliseconds }
# Screen point in the middle of the icon picture.
function Spot($i) { $p = New-Object DesktopView+POINT; $p.x = $i.X + 24; $p.y = $i.Y + 24; [DesktopView]::ClientToScreen([DesktopView]::List(), [ref]$p) | Out-Null; $p }
function Button($flags) { [In]::mouse_event($flags,0,0,0,0) }
function Config { Get-Content $cfg -Raw | ConvertFrom-Json }

$app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru
$shell = New-Object -ComObject Shell.Application; $minimized = $false
try {
  WaitFor { Find $dummy } | Out-Null
  $shell.MinimizeAll(); $minimized = $true; Start-Sleep 1
  # Drop target: the folder at 600,500. Bring the icon near it, to a place where nothing covers it.
  [DesktopView]::MoveToScreen($dummy, 1000, 500) | Out-Null; Start-Sleep -Milliseconds 700
  $from = Spot (Find $dummy)
  if ([DesktopView]::WindowFromPoint($from) -ne [DesktopView]::List()) { throw 'desktop is covered; not dragging' }
  Hold; Start-Sleep -Milliseconds 200
  [In]::SetCursorPos($from.x, $from.y) | Out-Null; Start-Sleep -Milliseconds 150; Button 2
  # Slower than the time after which folders hide, to see that they stay while something is dragged.
  foreach ($n in 1..30) { [In]::SetCursorPos([int]($from.x + (646-$from.x)*$n/30), [int]($from.y + (542-$from.y)*$n/30)) | Out-Null; Start-Sleep -Milliseconds 100 }
  Start-Sleep -Milliseconds 300; Button 4
  "drop took effect after $(WaitFor { (Config).folders[0].apps -contains $dummy }) ms"
  "in folder=$((Config).folders[0].apps -contains $dummy) hidden=$(Hidden $dummy) recorded=$((Config).hidden -contains $dummy) file still exists=$(Test-Path -LiteralPath $dummy)"
  "icon gone from desktop after another $(WaitFor { -not (Find $dummy) }) ms"
  Start-Process $exe -ArgumentList "`"$cfg`" --exit" -Wait; Start-Sleep 1
  "after exit: folder shortcut hidden=$(Hidden $folder)"
  Start-Process $exe -ArgumentList "`"$cfg`" --restore" -Wait
  "restore: dummy hidden=$(Hidden $dummy)"
  "errors logged: $(Test-Path "$cfg.errors.log")"
} finally {
  Button 4; Stop-Process -Id $app.Id -ErrorAction SilentlyContinue
  foreach ($f in $dummy, $folder) { if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force } }
  if ($minimized) { $shell.UndoMinimizeALL() }
}
