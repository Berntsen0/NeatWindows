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
  "elevated: test=$(([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators'))"
  Reveal
  $t = WaitFor { -not (Find $folder) }; "A hide delay after release with 5s setting: $([int](($t+500)/1000)) s"

  Reveal
  $others = [DesktopView]::Icons() | Where-Object { $_.Path -notlike '*zz NW*' }
  $free = $null
  foreach ($y in 200,350,500,650,800) { foreach ($x in 300,500,700,900,1100,1300,1500) {
    if (-not $free -and -not ($others | Where-Object { $_.X -gt $x-150 -and $_.X -lt $x+450 -and $_.Y -gt $y-150 -and $_.Y -lt $y+300 })) { $free = @($x,$y) } } }
  if (-not $free) { throw 'no free space' }
  [DesktopView]::Move($folder, $free[0], $free[1]) | Out-Null
  [DesktopView]::Move($dummy, $free[0]+200, $free[1]) | Out-Null
  [DesktopView]::Move($d2, $free[0]+200, $free[1]+130) | Out-Null
  Start-Sleep 1; $placed = Pos $folder

  # B: select two icons and drag both onto the folder.
  $a = Spot (Find $dummy); $b = Spot (Find $d2); $to = Spot (Find $folder)
  foreach ($p in $a,$b,$to) { if ([DesktopView]::WindowFromPoint($p) -ne [DesktopView]::List()) { throw 'desktop covered' } }
  [In]::SetCursorPos($a.x,$a.y) | Out-Null; Button 2; Button 4; Start-Sleep -Milliseconds 700
  [In]::keybd_event(0x11,0,0,0); [In]::SetCursorPos($b.x,$b.y) | Out-Null; Button 2; Button 4; [In]::keybd_event(0x11,0,2,0); Start-Sleep -Milliseconds 700
  Button 2; foreach ($n in 1..20) { [In]::SetCursorPos([int]($b.x+($to.x-$b.x)*$n/20), [int]($b.y+($to.y-$b.y)*$n/20)) | Out-Null; Start-Sleep -Milliseconds 40 }
  Start-Sleep -Milliseconds 400; Button 4; Start-Sleep 4
  "B two-icon drag: first hidden=$(Hidden $dummy) second hidden=$(Hidden $d2) apps=$((Config).folders[0].apps.Count)"
  Reveal; "C folder position after its icon changed: was $placed now $(Pos $folder)"

  Stop-Process -Id $app.Id; Start-Sleep 1; Start-App
  Reveal; "D position after app restart: $(Pos $folder)"

  # E: user renames the folder shortcut in Explorer.
  Rename-Item -LiteralPath $folder 'zz NW renamed.lnk'; Start-Sleep 2; Reveal
  "E after rename: original recreated=$(Test-Path $folder) renamed still there=$(Test-Path $renamed)"
  WaitFor { -not (Find $folder) } | Out-Null; Start-Sleep 3
  "E after timeout: renamed copy still visible=$([bool](Find $renamed))"
  if (Test-Path $renamed) { Remove-Item -LiteralPath $renamed -Force }

  # F: user deletes the folder shortcut.
  Reveal; $before = Pos $folder; Remove-Item -LiteralPath $folder -Force; Start-Sleep 2; Reveal
  "F after delete: recreated=$(Test-Path $folder) position was $before now $(Pos $folder)"

  # G: a filed desktop file is renamed or moved away.
  Move-Item -LiteralPath $d2 "$work\moved.txt" -Force
  Send '--restore'
  "G restore after a filed file was moved: still recorded=$(@((Config).hidden).Count) moved file hidden=$(Hidden "$work\moved.txt") apps still listing old path=$((Config).folders[0].apps -contains $d2)"
  Move-Item -LiteralPath "$work\moved.txt" $d2 -Force; (Get-Item $d2 -Force).Attributes = 'Normal'

  # H: a Public Desktop icon is added.
  $pub = (Get-ChildItem ([Environment]::GetFolderPath('CommonDesktopDirectory')) -Filter *.lnk | Select-Object -First 1).FullName
  Send "--folder `"zz NW folder`" `"$pub`""
  "H public desktop icon: added=$((Config).folders[0].apps -contains $pub) still visible=$(-not (Hidden $pub))"

  # I: exit, then open the folder while the app is not running.
  Stop-Process -Id $app.Id; Start-Sleep 1
  $sw = [Diagnostics.Stopwatch]::StartNew()
  Send '--folder "zz NW folder"'
  $script:app = Get-Process NeatWindows-test -ErrorAction SilentlyContinue | Select-Object -First 1
  "I started by folder: running=$([bool]$app) folder visible on desktop=$([bool](Find $folder))"
  "stale icon files: $((Get-ChildItem $work\icons).Count)"
} finally {
  Get-Process NeatWindows-test -ErrorAction SilentlyContinue | Stop-Process
  foreach ($f in $dummy,$folder,$renamed,$d2) { if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force } }
  $shell.UndoMinimizeALL()
}
