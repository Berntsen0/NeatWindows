# Drives the folder icons and the opened folder with the real mouse. Uses its own config and dummy files named "zz NW".
$ErrorActionPreference = 'Stop'; $clock = [Diagnostics.Stopwatch]::StartNew()
Add-Type -Path "$PSScriptRoot\..\DesktopView.cs"
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
. "$PSScriptRoot\desktop.ps1"
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class In {
  delegate bool P(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct PT { public int x, y; }
  [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PT p);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern short VkKeyScan(char c);
  [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code, uint type);
  public static byte MapVirtualKey(uint code, uint type) { return (byte)MapVirtualKeyW(code, type); }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte s, uint f, IntPtr e);
  [StructLayout(LayoutKind.Sequential)] struct RC { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RC r);
  // Is a full-screen window (the opened folder) showing?
  public static bool Big(uint pid) { bool big = false; EnumWindows((h,l) => { uint p; GetWindowThreadProcessId(h, out p); if (p==pid && IsWindowVisible(h)) { RC r; GetWindowRect(h, out r); if (r.R - r.L > 800) big = true; } return true; }, IntPtr.Zero); return big; }
  public static int Windows(uint pid) { int n = 0; EnumWindows((h,l) => { uint p; GetWindowThreadProcessId(h, out p); if (p==pid && IsWindowVisible(h)) n++; return true; }, IntPtr.Zero); return n; }
  [StructLayout(LayoutKind.Sequential)] struct LII { public uint size, time; }
  [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LII i);
  public static double Idle() { var i = new LII { size = 8 }; GetLastInputInfo(ref i); return unchecked((uint)Environment.TickCount - i.time) / 1000.0; }
  [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
  [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
  [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
  public static uint Pixel(int x, int y) { IntPtr dc = GetDC(IntPtr.Zero); uint c = GetPixel(dc, x, y); ReleaseDC(IntPtr.Zero, dc); return c; }
  // Milliseconds from pressing a key until the picture at a place changes.
  public static double KeyToPixel(byte vk, int x, int y) {
    uint before = Pixel(x, y); var t = System.Diagnostics.Stopwatch.StartNew(); keybd_event(vk, 0, 0, IntPtr.Zero);
    while (Pixel(x, y) == before && t.ElapsedMilliseconds < 4000) { }
    double ms = t.Elapsed.TotalMilliseconds; keybd_event(vk, 0, 2, IntPtr.Zero); return ms; }
  public static uint At(int x, int y) { uint p; GetWindowThreadProcessId(WindowFromPoint(new PT { x=x, y=y }), out p); return p; }
  public static uint Front() { uint p; GetWindowThreadProcessId(GetForegroundWindow(), out p); return p; }
}
"@
[In]::SetProcessDPIAware() | Out-Null
# This takes over the mouse for half a minute, so start only when nobody is using the PC.
while ([In]::Idle() -lt 6) { if ($clock.Elapsed.TotalSeconds -gt 50) { 'SKIPPED: the PC is in use'; exit 2 }; Start-Sleep -Milliseconds 500 }
$exe = "$PSScriptRoot\NeatWindows-test.exe"
$work = Join-Path $env:TEMP 'neatwindows-phone'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$work = (New-Item -ItemType Directory $work).FullName; $cfg = "$work\config.json"
$desk = [Environment]::GetFolderPath('Desktop')
if (Get-ChildItem $desk -Force | Where-Object { $_.Name -like 'zz NW*' -or $_.Name -like 'outside*.lnk' }) { throw 'leftover zz NW files on the desktop' }
$script:failed = 0; $began = Get-Date
function WaitFor($test) { $t = [Diagnostics.Stopwatch]::StartNew(); do { try { $ok = & $test } catch { $ok = $false }; if (-not $ok) { Start-Sleep -Milliseconds 80 } } while (-not $ok -and $t.ElapsedMilliseconds -lt 6000); [bool]$ok }
function Check($what, $test) { $ok = WaitFor $test; if (-not $ok) { $script:failed++ }; "{0}  {1}" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what }
function Config { Get-Content $cfg -Raw | ConvertFrom-Json }
function Apps { @((Config).folders[0].apps | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) }) }
function Hidden($p) { [bool]((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::Hidden) }
function IconAt($p) { $q = New-Object DesktopView+POINT; if ([DesktopView]::FindOnScreen($p, [ref]$q)) { $q } }
function IsOpen { [bool](Get-Panel) }
function To($pt) { [In]::SetCursorPos($pt[0], $pt[1]) | Out-Null; Start-Sleep -Milliseconds 40 }
function Down { $c = [Windows.Forms.Cursor]::Position; if ([In]::At($c.X, $c.Y) -ne $app.Id) { Shot 'blocked'; throw "not over the test window; not clicking. open=$(IsOpen) at $($c.X),$($c.Y) is $((Get-Process -Id ([In]::At($c.X, $c.Y))).ProcessName), front is $((Get-Process -Id ([In]::Front())).ProcessName)" }; [In]::mouse_event(2,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 40 }
function Up { [In]::mouse_event(4,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 40 }
function Click($pt) { To $pt; Down; Up }
# Types with real scan codes. SendKeys sends Shift with a wrong one, which WPF reads as Escape.
function Key($vk, $up) { [In]::keybd_event($vk, [In]::MapVirtualKey($vk, 0), $(if ($up) { 2 } else { 0 }), [IntPtr]::Zero); Start-Sleep -Milliseconds 15 }
function SendText($text) {
  if ([In]::Front() -ne $app.Id) { throw 'test window not in front; not typing' }
  $enter = $text.EndsWith('{ENTER}'); $esc = $text -eq '{ESC}'
  foreach ($ch in $(if ($esc) { @() } else { $text.Replace('{ENTER}', '').ToCharArray() })) {
    $k = [In]::VkKeyScan($ch); $shift = $k -band 0x100
    if ($shift) { Key 0x10 }; Key ($k -band 0xFF); Key ($k -band 0xFF) $true; if ($shift) { Key 0x10 $true }
  }
  if ($enter) { Key 13; Key 13 $true }; if ($esc) { Key 27; Key 27 $true }
}
function Double($pt) { To $pt; Down; Up; Down; Up }
function Reveal { [In]::keybd_event(0x87,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 80; [In]::keybd_event(0x87,0,2,[IntPtr]::Zero); Start-Sleep -Milliseconds 80 }
function Drag($a, $b) { To $a; Down; foreach ($n in 1..12) { To @([int]($a[0]+($b[0]-$a[0])*$n/12), [int]($a[1]+($b[1]-$a[1])*$n/12)) }; Start-Sleep -Milliseconds 150; Up }
function Open { To $home0; Start-Process $exe -ArgumentList "`"$cfg`" --folder $($script:id)" -Wait; WaitFor { IsOpen } | Out-Null; Start-Sleep -Milliseconds 500; if (-not (WaitFor { (IsOpen) -and [In]::Front() -eq $app.Id })) { throw "view did not open: open=$(IsOpen) front=$((Get-Process -Id ([In]::Front())).ProcessName)" }; Start-Sleep -Milliseconds 600 }
function Shot($n) { if (-not (Get-Panel)) { return }; $r = Get-PanelRect; $b = New-Object Drawing.Bitmap ($r.R - $r.L + 260), ($r.B - $r.T + 60); $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen($r.L - 230, $r.T - 30, 0, 0, $b.Size); $b.Save("$work\$n.png"); $g.Dispose(); $b.Dispose() }
$s = [Windows.Forms.Screen]::PrimaryScreen.Bounds
$home0 = @(($s.X + 500), ($s.Y + 400))

$a = "$desk\zz NW a.lnk"; $b = "$desk\zz NW b.lnk"
$sh = New-Object -ComObject WScript.Shell
foreach ($p in $a, $b) { $l = $sh.CreateShortcut($p); $l.TargetPath = "$env:WINDIR\System32\charmap.exe"; $l.Save() }
$sys = "$env:WINDIR\System32"
$apps = 'notepad','calc','resmon','charmap','cmd','Taskmgr','control','magnify' | ForEach-Object { "$sys\$_.exe" }
[IO.File]::WriteAllText($cfg, (@{ hotkey=@('F24'); holdMs=0; visibleSeconds=1; realIcons=$false; folders=@(@{ name='zz NW box'; x=700; y=500; apps=$apps }) } | ConvertTo-Json -Depth 5))
$doc = "$desk\zz NW doc.txt"; $outside = "$work\outside.txt"; 'x' | Set-Content $doc; 'x' | Set-Content $outside
$tile = @(746, 542)   # middle of the folder icon at 700,500
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value; $bin = "$($desk.Substring(0,3))`$Recycle.Bin\$sid"
$app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru
try {
  Show-Desktop
  Check 'starts' { (Config).folders[0].id }
  $script:id = (Config).folders[0].id
  Start-Sleep 1
  $ms = foreach ($n in 1..4) { [math]::Round([In]::KeyToPixel(0x87, $tile[0] - 30, $tile[1])); WaitFor { [In]::Windows($app.Id) -eq 0 } | Out-Null; Start-Sleep -Milliseconds 200 }
  Check "hotkey to screen within 100 ms ($($ms -join ', ') ms)" { ($ms | Measure-Object -Maximum).Maximum -lt 100 }
  Start-Process $exe -ArgumentList "`"$cfg`" --folder $id `"$a`" `"$b`" `"$doc`" `"$outside`"" -Wait
  Check 'files added, desktop ones hidden' { (Apps).Count -eq 12 -and (Hidden $a) -and (Hidden $b) -and (Hidden $doc) -and -not (Hidden $outside) }

  # The folder icon
  Reveal; Click $tile; Start-Sleep -Milliseconds 700
  Check 'one click on a folder does not open it' { -not (IsOpen) }
  Drag $tile @(($tile[0] + 200), ($tile[1] + 60))
  Check 'dragging a folder moves it, onto the grid' { (Config).folders[0].x -eq 864 -and (Config).folders[0].y -eq 615 }
  $tile = @([int]((Config).folders[0].x + 46), [int]((Config).folders[0].y + 42)); Double $tile
  Check 'double-click opens it' { IsOpen }; Start-Sleep -Milliseconds 700
  $r = Get-PanelRect
  Check "sized for a PC: $($r.R - $r.L) x $($r.B - $r.T)" { ($r.R - $r.L) -lt $s.Width * 0.6 -and ($r.B - $r.T) -lt $s.Height * 0.65 -and ($r.R - $r.L) -gt ($r.B - $r.T) }
  Check 'beside its icon, not over it' { $r.L + 14 -gt $tile[0] + 36 }
  Shot 'open'

  # Selecting and sorting by hand
  Click (Get-App 'Notepad'); Start-Sleep -Milliseconds 700; Check 'one click on an app does not launch it' { IsOpen }
  Drag (Get-App 'Notepad') (Get-App 'Resource Monitor'); Start-Sleep -Milliseconds 400
  Check 'dragging sorts' { ((Apps)[0..3] -join ',') -eq 'calc,resmon,notepad,charmap' }
  Click (Get-App 'Windows Calculator'); Key 0x11; Click (Get-App 'Resource Monitor'); Key 0x11 $true
  Drag (Get-App 'Windows Calculator') (Get-App 'Character Map'); Start-Sleep -Milliseconds 400
  Check 'two selected apps move together' { $n = Apps; [array]::IndexOf($n, 'resmon') -eq [array]::IndexOf($n, 'calc') + 1 -and $n[0] -eq 'notepad' }
  $r = Get-PanelRect; $from = @(($r.L + 30), ($r.T + 70)); $to = @(($r.L + 250), ($r.T + 120))

  # Search
  SendText 'char'; Start-Sleep -Milliseconds 300; Shot 'search'
  Check 'typing searches' { (Find-InPanel 'Character Map') -and -not (Find-InPanel 'Resource Monitor') }
  SendText '{ESC}'; Check 'Esc ends the search first' { (IsOpen) -and (Find-InPanel 'Resource Monitor') }

  # View and sorting
  Click (Get-Control 'view'); Start-Sleep -Milliseconds 300; Shot 'list'
  Check 'list view' { (Config).folders[0].view -eq 'list' }
  Click (Get-Control 'view'); Check 'and back' { (Config).folders[0].view -eq 'grid' }; Start-Sleep -Milliseconds 300

  # Resizing
  $r = Get-PanelRect; $corner = @(($r.R - 15), ($r.B - 15)); Drag $corner @(($corner[0] + 150), ($corner[1] + 90)); Start-Sleep -Milliseconds 700
  Check 'dragging the corner resizes it' { $q = Get-PanelRect; [math]::Abs($q.R - $r.R - 150) -lt 6 -and [math]::Abs($q.B - $r.B - 90) -lt 6 -and (Config).folders[0].width -gt 0 }

  # Rename and delete a desktop file
  Click (Get-App 'zz NW doc.txt'); Key 0x71; Key 0x71 $true; Start-Sleep -Milliseconds 200; SendText 'zz NW Letter{ENTER}'
  Check 'F2 renames the file' { (Test-Path "$desk\zz NW Letter.txt") -and -not (Test-Path $doc) -and (Apps) -contains 'zz NW Letter' -and (Hidden "$desk\zz NW Letter.txt") }
  $inBin = @(Get-ChildItem -LiteralPath $bin -Force | ForEach-Object Name)
  Start-Sleep -Milliseconds 300; Key 0x2E; Key 0x2E $true
  Check 'Delete deletes it' { -not (Test-Path "$desk\zz NW Letter.txt") -and (Apps) -notcontains 'zz NW Letter' -and @((Config).hidden | Where-Object { $_ -like '*Letter*' }).Count -eq 0 }
  $new = @(Get-ChildItem -LiteralPath $bin -Force | Where-Object { $inBin -notcontains $_.Name }); $r = $new | Where-Object Name -like '$R*'
  Check 'it is in the Recycle Bin, and visible if restored' { $r -and -not ((Get-Item -LiteralPath $r.FullName -Force).Attributes -band [IO.FileAttributes]::Hidden) }
  $new | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }
  # A file that is not on the desktop must survive the Delete key.
  Click (Get-App 'outside.txt'); Key 0x2E; Key 0x2E $true; Start-Sleep 1
  Check 'Delete leaves files elsewhere alone' { (Test-Path $outside) -and (Apps) -contains 'outside' }
  Check 'and the folder stays open' { IsOpen }

  # Out to the desktop
  $away = @(500, 900)
  Drag (Get-App 'zz NW b') $away
  Check 'dragged out: gone from folder, visible' { (Apps) -notcontains 'zz NW b' -and -not (Hidden $b) }
  Check 'folder closes to show the desktop' { -not (IsOpen) }
  Check 'lands where it was dropped' { $q = IconAt $b; [math]::Abs($q.x + 24 - $away[0]) -lt 80 -and [math]::Abs($q.y + 24 - $away[1]) -lt 80 }
  Open; Drag (Get-App 'outside.txt') @(300, 900)
  $made = "$desk\outside.txt.lnk", "$desk\outside.lnk"
  Check 'a file from elsewhere becomes a shortcut' { (Test-Path $outside) -and @($made | Where-Object { Test-Path $_ }).Count -eq 1 }

  # Rename the folder, launch
  Open; $r = Find-InPanel 'zz NW box'; Click @([int]($r.X + 20), [int]($r.Y + 8)); Start-Sleep -Milliseconds 200; SendText 'zz NW New name{ENTER}'
  Check 'click on the title renames the folder' { (Config).folders[0].name -ceq 'zz NW New name' }
  $had = @(Get-Process charmap -ErrorAction SilentlyContinue | ForEach-Object Id)
  Double (Get-App 'Character Map')
  Check 'double-click launches once and closes' { @(Get-Process charmap | Where-Object { $had -notcontains $_.Id }).Count -eq 1 -and -not (IsOpen) }
  Get-Process charmap -ErrorAction SilentlyContinue | Where-Object { $had -notcontains $_.Id } | Stop-Process

  # New folder from a desktop icon; move an app into it; then empty it
  Start-Sleep -Milliseconds 500; $spot = IconAt $b; To $home0; Start-Process $exe -ArgumentList "`"$cfg`" --new `"$b`"" -Wait
  Check 'new folder made from an icon' { (Config).folders.Count -eq 2 -and (Hidden $b) }
  Check 'in the place of that icon' { $f = (Config).folders[1]; [math]::Abs($f.x + 46 - $spot.x - 24) -lt 10 -and [math]::Abs($f.y + 42 - $spot.y - 24) -lt 10 }
  Check 'and opens' { IsOpen }; Start-Sleep -Milliseconds 700; SendText '{ESC}'; WaitFor { -not (IsOpen) } | Out-Null
  Open; $f = (Config).folders[1]; Drag (Get-App 'Notepad') @([int]($f.x + 46), [int]($f.y + 42)); Start-Sleep -Milliseconds 300
  Check 'an app dragged onto another folder moves there' { $c = Config; $c.folders[1].apps.Count -eq 2 -and @($c.folders[0].apps | Where-Object { $_ -like '*notepad*' }).Count -eq 0 }
  Check 'and the folder stays open' { IsOpen }
  SendText '{ESC}'; WaitFor { -not (IsOpen) } | Out-Null
  $script:id = $f.id; Open; Click (Get-App 'Notepad'); Key 0x11; Key 0x41; Key 0x41 $true; Key 0x11 $true; Start-Sleep -Milliseconds 600
  Drag (Get-App 'Notepad') @(300, 700)
  Check 'folder disappears with its last app' { (Config).folders.Count -eq 1 -and -not (Hidden $b) -and -not (IsOpen) }
  Check 'no errors logged' { -not (Test-Path "$cfg.errors.log") }
} finally {
  [In]::mouse_event(4,0,0,0,[IntPtr]::Zero); foreach ($k in 0x87, 0x11) { [In]::keybd_event($k,0,2,[IntPtr]::Zero) }
  if (Test-Path "$cfg.errors.log") { Get-Content "$cfg.errors.log" -TotalCount 20 }
  Stop-App $app
  Restore-Windows
  Get-ChildItem $desk -Force | Where-Object Name -like 'zz NW*' | Remove-Item -Force
  foreach ($m in Get-ChildItem $desk -Filter *.lnk) { if ($m.CreationTime -gt $began -and $sh.CreateShortcut($m.FullName).TargetPath -in @($outside) + $apps) { Remove-Item -LiteralPath $m.FullName } }
}
"$($script:failed) failed, $([int]$clock.Elapsed.TotalSeconds) s"
