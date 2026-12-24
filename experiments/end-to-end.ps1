# End-to-end test of real-icon mode. Creates a throwaway shortcut and folder on the desktop,
# drags one onto the other with the mouse, then removes both. Run build first:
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

'{"hotkey":["F24"],"holdMs":300,"visibleSeconds":4,"realIcons":true,"folders":[{"name":"zz NW folder","apps":["C:\\Windows\\System32\\notepad.exe"]}]}' | Set-Content $cfg -Encoding ascii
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
$shell = New-Object -ComObject Shell.Application
$minimized = $false
try {
  Start-Sleep 3
  "start: folder file exists=$(Test-Path -LiteralPath $folder) hidden=$(Hidden $folder) on desktop=$([bool](Find $folder))"
  Hold; "hotkey: folder icon appeared after $(WaitFor { Find $folder }) ms"
  "timeout: folder icon gone after $(WaitFor { -not (Find $folder) }) ms"

  $shell.MinimizeAll(); $minimized = $true; Start-Sleep 2
  Hold; WaitFor { Find $folder } | Out-Null

  # Find two neighbouring places with no other icon near, so the drop cannot hit anything else.
  $others = [DesktopView]::Icons() | Where-Object { $_.Path -ne $folder -and $_.Path -ne $dummy }
  $free = $null
  foreach ($y in 200,350,500,650,800) { foreach ($x in 300,500,700,900,1100,1300,1500) {
    if (-not $free -and -not ($others | Where-Object { $_.X -gt $x-150 -and $_.X -lt $x+350 -and [math]::Abs($_.Y-$y) -lt 150 })) { $free = @($x,$y) } } }
  if (-not $free) { throw 'no free space on the desktop' }
  [DesktopView]::Move($folder, $free[0], $free[1]) | Out-Null
  [DesktopView]::Move($dummy, $free[0] + 200, $free[1]) | Out-Null
  Start-Sleep 1
  $from = Spot (Find $dummy); $to = Spot (Find $folder)
  foreach ($p in $from, $to) { if ([DesktopView]::WindowFromPoint($p) -ne [DesktopView]::List()) { throw 'desktop is covered; not dragging' } }

  [In]::SetCursorPos($from.x, $from.y) | Out-Null; Start-Sleep -Milliseconds 200; Button 2
  foreach ($n in 1..20) { [In]::SetCursorPos([int]($from.x + ($to.x-$from.x)*$n/20), $from.y) | Out-Null; Start-Sleep -Milliseconds 40 }
  Start-Sleep -Milliseconds 400; Button 4
  WaitFor { -not (Find $dummy) } | Out-Null
  "drag onto folder: in folder=$((Config).folders[0].apps -contains $dummy) dummy hidden=$(Hidden $dummy) still on desktop=$([bool](Find $dummy)) recorded=$((Config).hidden -contains $dummy)"

  Hold; WaitFor { Find $folder } | Out-Null; Start-Sleep 1
  $at = Spot (Find $folder)
  if ([DesktopView]::WindowFromPoint($at) -ne [DesktopView]::List()) { throw 'desktop is covered; not clicking' }
  [In]::SetCursorPos($at.x, $at.y) | Out-Null; Start-Sleep -Milliseconds 200
  Button 2; Button 4; Start-Sleep -Milliseconds 80; Button 2; Button 4
  Start-Sleep 2
  Add-Type -AssemblyName System.Drawing, System.Windows.Forms
  $b = New-Object Drawing.Bitmap 560, 300
  $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen($at.x - 50, $at.y - 40, 0, 0, $b.Size); $scr = [Windows.Forms.Screen]::FromPoint([Windows.Forms.Cursor]::Position).Bounds; $b.Dispose(); $g.Dispose(); $b = New-Object Drawing.Bitmap $scr.Width, $scr.Height; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen($scr.Location, [Drawing.Point]::Empty, $scr.Size); $b.Save("$work\opened.png"); $g.Dispose(); $b.Dispose()
  [Windows.Forms.SendKeys]::SendWait('{ESC}')
  "monitors: $(([Windows.Forms.Screen]::AllScreens | ForEach-Object { $_.Bounds.ToString() }) -join '  ')"

  Start-Process $exe -ArgumentList "`"$cfg`" --restore" -Wait; Start-Sleep 1
  "restore (app running): dummy hidden=$(Hidden $dummy) on desktop=$([bool](Find $dummy)) still recorded=$((Config).hidden.Count)"

  # Hide again by sending the drop message, then kill the app and restore without it.
  Start-Process $exe -ArgumentList "`"$cfg`" --folder `"zz NW folder`" `"$dummy`"" -Wait; Start-Sleep 2
  "added again: hidden=$(Hidden $dummy)"
  Stop-Process -Id $app.Id; Start-Sleep 1
  Start-Process $exe -ArgumentList "`"$cfg`" --restore" -Wait; Start-Sleep 1
  "restore (app killed): dummy hidden=$(Hidden $dummy)"
} finally {
  Stop-Process -Id $app.Id -ErrorAction SilentlyContinue
  foreach ($f in $dummy, $folder) { if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force } }
  if ($minimized) { $shell.UndoMinimizeALL() }
}
