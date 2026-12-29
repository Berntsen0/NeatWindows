# Grid snapping, selecting by dragging and the desktop menu, with the real mouse.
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
function Key($vk, $up) { [In]::keybd_event($vk, [In]::MapVirtualKey($vk, 0), $(if ($up) { 2 } else { 0 }), [IntPtr]::Zero); Start-Sleep -Milliseconds 15 }
$exe = "$PSScriptRoot\NeatWindows-test.exe"
$work = Join-Path $env:TEMP 'neatwindows-grid'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$work = (New-Item -ItemType Directory $work).FullName; $cfg = "$work\config.json"
$script:failed = 0
function WaitFor($test) { $t = [Diagnostics.Stopwatch]::StartNew(); do { try { $ok = & $test } catch { $ok = $false }; if (-not $ok) { Start-Sleep -Milliseconds 80 } } while (-not $ok -and $t.ElapsedMilliseconds -lt 4000); [bool]$ok }
function Check($what, $test) { $ok = WaitFor $test; if (-not $ok) { $script:failed++; $what += "  [in front: $([Desk]::Front())]" }; "{0}  {1}" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what }
# Every place in this script is in the units of config.json, not in pixels.
$scale = Get-Scale
function To($pt) { [In]::SetCursorPos([int]($pt[0] * $scale), [int]($pt[1] * $scale)) | Out-Null; Start-Sleep -Milliseconds 40 }
function Btn($f) { [In]::mouse_event($f,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 80 }
function Drag($a, $b) { To $a; Btn 2; foreach ($n in 1..12) { To @([int]($a[0]+($b[0]-$a[0])*$n/12), [int]($a[1]+($b[1]-$a[1])*$n/12)) }; Start-Sleep -Milliseconds 200; Btn 4; Start-Sleep -Milliseconds 300 }
function Reveal { [In]::keybd_event(0x87,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 80; [In]::keybd_event(0x87,0,2,[IntPtr]::Zero); Start-Sleep -Milliseconds 500 }
function Shot($n) { $s = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $b = New-Object Drawing.Bitmap $s.Width, $s.Height; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0,0,0,0,$b.Size); $b.Save("$work\$n.png"); $g.Dispose(); $b.Dispose() }
# Within one unit: at 125% whole pixels do not fall on whole units.
function Near($a, $b) { [Math]::Abs($a - $b) -lt 1 }
function OnGrid($f) { (Near $f.x (96 * [Math]::Round($f.x / 96))) -and (Near $f.y (123 * [Math]::Round($f.y / 123))) }
function Ours($pt) { [In]::At([int]($pt[0] * $scale), [int]($pt[1] * $scale)) -eq $app.Id }
[IO.File]::WriteAllText($cfg, (@{ hotkey=@('F24'); holdMs=0; visibleSeconds=30; realIcons=$false; folders=@(@{ name='zz NW one'; x=803; y=311; apps=@() }, @{ name='zz NW two'; x=1003; y=311; apps=@() }) } | ConvertTo-Json -Depth 5))
$app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru
try {
  Wait-Started $cfg; Show-Desktop; Start-Sleep -Milliseconds 500
  # Until the hotkey works: on a slow PC that takes a while after the start.
  if (-not (WaitFor { Reveal; Ours @(849, 353) })) { throw 'the folders did not come up' }
  Shot 'start'
  Drag @(849, 353) @(870, 420)
  Check "a moved folder snaps to the grid ($((Config).folders[0].x), $((Config).folders[0].y))" { OnGrid (Config).folders[0] }
  Reveal; Drag @(1049, 353) @(1070, 420)
  Check "and the second ($((Config).folders[1].x), $((Config).folders[1].y))" { OnGrid (Config).folders[1] }
  $a = (Config).folders[0]; $b = (Config).folders[1]
  Reveal; To @([int]($a.x - 40), [int]($a.y - 30)); Btn 2; To @([int]($b.x + 110), [int]($b.y + 130)); Start-Sleep -Milliseconds 300; Shot "selected"; Btn 4; Start-Sleep -Milliseconds 300
  Drag @([int]($a.x + 46), [int]($a.y + 42)) @([int]($a.x + 46), [int]($a.y + 42 + 123))
  Check "dragging over the desktop selects both, and they move together" { $c = Config; (Near $c.folders[0].y ($a.y + 123)) -and (Near $c.folders[1].y ($b.y + 123)) }
  $a = (Config).folders[0]; $b = (Config).folders[1]
  Reveal; Drag @([int]($a.x + 46), [int]($a.y + 42)) @([int]($b.x + 46), [int]($b.y + 42)); Start-Sleep -Milliseconds 300
  Check "two folders never share a cell" { $c = Config; $c.folders[0].x -ne $c.folders[1].x -or $c.folders[0].y -ne $c.folders[1].y }
  $spot = @(1200, 300)
  To $spot; Btn 8; Btn 16; Start-Sleep -Milliseconds 500; Shot 'menu'
  Check 'right-click on the desktop shows our menu' { Ours @(1260, 320) }
  Key 27; Key 27 $true; Start-Sleep -Milliseconds 400
  Check 'Esc closes it' { -not (Ours @(1260, 320)) }
  To $spot; Btn 8; Btn 16; Start-Sleep -Milliseconds 500; To @(600, 700); Btn 2; Btn 4; Start-Sleep -Milliseconds 400
  Check 'a click elsewhere closes it' { -not (Ours @(1260, 320)) }
  Key 0x10; To $spot; Btn 8; Btn 16; Start-Sleep -Milliseconds 700; Key 0x10 $true; Shot 'windows-menu'
  Check 'Shift+right-click is left to Windows' { -not (Ours @(1260, 320)) }
  Key 27; Key 27 $true; Start-Sleep -Milliseconds 400
  To $spot; Btn 8; Btn 16; Start-Sleep -Milliseconds 500; To @(1280, ($spot[1] + 240)); Shot 'menu-more'
  Check 'no errors logged' { -not (Test-Path "$cfg.errors.log") }
  Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
  # The middle of an entry of our menu, by its text; $null if it is not there.
  function Entry($name) {
    $root = [Windows.Automation.AutomationElement]::RootElement
    $mine = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty), $app.Id
    $named = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty), $name
    foreach ($w in $root.FindAll('Children', $mine)) { $e = $w.FindFirst('Descendants', $named); if ($e) { $r = $e.Current.BoundingRectangle; return @([int](($r.X + $r.Width / 2) / $scale), [int](($r.Y + $r.Height / 2) / $scale)) } }
  }
  function Menu { To $spot; Btn 8; Btn 16; WaitFor { Entry 'NeatWindows settings' } | Out-Null; Start-Sleep -Milliseconds 200 }
  function Press($name) { $at = Entry $name; if (-not $at) { $script:failed++; "FAIL  no entry '$name'"; return }; To $at; Start-Sleep -Milliseconds 600; Btn 2; Btn 4; Start-Sleep -Milliseconds 600 }
  Key 27; Key 27 $true; Start-Sleep -Milliseconds 400
  $shown = Test-Icons; Save-Icons
  try {
    Menu; Press 'Show desktop icons'
    Check 'Show desktop icons turns them over' { (Test-Icons) -ne $shown }
    Menu; Shot 'menu-toggled'; Press 'Show desktop icons'
    Check 'and back' { (Test-Icons) -eq $shown }
  } finally { Restore-Icons }
  if ($shown) {
    $desk = [Environment]::GetFolderPath('Desktop'); $before = @(Get-ChildItem $desk -Name)
    Menu; To (Entry 'New file'); Start-Sleep -Milliseconds 900; Shot 'new-file'
    To @(600, 700); Btn 2; Btn 4; Start-Sleep -Milliseconds 400
    Check 'a click elsewhere closes the menu and its submenu' { -not (Entry 'New file') -and -not (Entry 'Text Document') }
    Menu; To (Entry 'New file'); Start-Sleep -Milliseconds 900; Press 'Text Document'; Start-Sleep 1
    $made = @(Get-ChildItem $desk -Name | Where-Object { $before -notcontains $_ })
    Check "New file makes a text document ($($made -join ', '))" { $made.Count -eq 1 -and $made[0] -like 'New Text Document*.txt' }
    foreach ($m in $made) { if ($m -like 'New Text Document*.txt') { Remove-FromDesktop (Join-Path $desk $m) } }
    Check 'the menu closed after it' { -not (Entry 'New file') }
  }
  Check 'no errors from the new entries' { -not (Test-Path "$cfg.errors.log") }
} finally {
  [In]::mouse_event(4,0,0,0,[IntPtr]::Zero); foreach ($k in 0x87, 0x10) { [In]::keybd_event($k,0,2,[IntPtr]::Zero) }
  Start-Process $exe -ArgumentList "`"$cfg`" --exit" -Wait
  Restore-Windows
  "work: $work"; "failed: $script:failed"
}
if ($script:failed) { exit 1 }
