# Two monitors. Only in the VM, because this turns the second one on and off and changes its scaling. That one is off except
# during this test, so that it is not in the way of the others.
#   off      what is on a monitor that goes away comes to the other one, each in a free place, and goes back with it
#   scaling  the second one shows everything in another size: clicks there still count where the mouse is
param([string]$part = 'off,scaling')
$parts = @($part -split '[, ]+' | Where-Object { $_ })
foreach ($p in $parts) { if ($p -notin 'off', 'scaling') { "unknown part '$p'; use: off, scaling"; exit 1 } }
$ErrorActionPreference = 'Stop'
if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'VirtualBox') { 'SKIPPED: only in a virtual machine'; exit 2 }
Add-Type -Path "$PSScriptRoot\..\DesktopView.cs"
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
. "$PSScriptRoot\desktop.ps1"
Add-Type @"
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Threading;
public static class In {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  [DllImport("user32.dll")] static extern void keybd_event(byte k, byte s, uint f, IntPtr e);
  public static void To(int x, int y) { SetCursorPos(x, y); Thread.Sleep(50); }
  public static void Button(uint f) { mouse_event(f, 0, 0, 0, IntPtr.Zero); Thread.Sleep(40); }
  public static void Click(int x, int y) { To(x, y); Button(2); Button(4); }
  public static void Right(int x, int y) { To(x, y); Button(8); Button(16); }
  public static void Tap(byte k) { keybd_event(k, 0, 0, IntPtr.Zero); Thread.Sleep(60); keybd_event(k, 0, 2, IntPtr.Zero); }

  delegate bool P(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RC { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RC r);
  [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; }
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PT p);
  // Whose window is at this place?
  public static uint At(int x, int y) { uint p; GetWindowThreadProcessId(WindowFromPoint(new PT { x = x, y = y }), out p); return p; }
  // The windows of a program that are on screen now.
  public static List<RC> Shown(uint pid) { var all = new List<RC>();
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) { RC r; GetWindowRect(h, out r); all.Add(r); } return true; }, IntPtr.Zero); return all; }

  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Device { public int Size; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text; public int Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id, Key; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string of, uint n, ref Device d, uint flags);
  // The name of the monitor that is not the main one, also when it is off.
  public static string Second() { for (uint i = 0; i < 8; i++) { var d = new Device { Size = Marshal.SizeOf(typeof(Device)) }; if (!EnumDisplayDevices(null, i, ref d, 0)) return null;
      if ((d.Flags & 4 /* PRIMARY */) == 0) return d.Name; } return null; }
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Mode {
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public short Spec, Driver, Size, Extra; public int Fields, X, Y, Turned, Fixed; public short Color, Duplex, YRes, TT, Collate;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form; public short LogPixels; public int Bits, Width, Height, Flags, Hz, A, B, C, D, E, F, G, H; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string device, ref Mode mode, IntPtr h, uint flags, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string device, IntPtr mode, IntPtr h, uint flags, IntPtr l);
  // Puts it at this place in real pixels. Width 0 turns it off.
  public static int Turn(string device, int x, int y, int w, int h) {
    var m = new Mode { Size = (short)Marshal.SizeOf(typeof(Mode)), Fields = 0x20 | 0x80000 | 0x100000 | (w > 0 ? 0x40000 : 0), X = x, Y = y, Width = w, Height = h, Bits = 32 };
    int e = ChangeDisplaySettingsEx(device, ref m, IntPtr.Zero, 0x10000001 /* NORESET | UPDATEREGISTRY */, IntPtr.Zero);
    return e != 0 ? e : ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero); }

  // What the slider "Scale" in Windows' settings does. Windows counts in steps from what it recommends for the monitor.
  [StructLayout(LayoutKind.Sequential)] struct Luid { public uint Low; public int High; }
  [StructLayout(LayoutKind.Sequential)] struct PathInfo { public Luid Adapter; public uint Id, A, B; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 52)] public byte[] Rest; }
  [StructLayout(LayoutKind.Sequential)] struct ModeInfo { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)] public byte[] All; }
  [StructLayout(LayoutKind.Sequential)] struct Header { public int Type, Size; public Luid Adapter; public uint Id; }
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct NameOf { public Header H; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
  [StructLayout(LayoutKind.Sequential)] struct Steps { public Header H; public int Least, Now, Most; }
  [StructLayout(LayoutKind.Sequential)] struct Step { public Header H; public int To; }
  [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
  [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] PathInfo[] p, ref uint modes, [Out] ModeInfo[] m, IntPtr top);
  [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref NameOf n);
  [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref Steps s);
  [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref Step s);
  public static int Scale(string device, int percent) {
    uint paths, modes; GetDisplayConfigBufferSizes(2, out paths, out modes); var all = new PathInfo[paths]; int e = QueryDisplayConfig(2 /* ACTIVE */, ref paths, all, ref modes, new ModeInfo[modes], IntPtr.Zero); if (e != 0) return e;
    for (int i = 0; i < paths; i++) {
      var n = new NameOf { H = new Header { Type = 1, Size = Marshal.SizeOf(typeof(NameOf)), Adapter = all[i].Adapter, Id = all[i].Id } }; DisplayConfigGetDeviceInfo(ref n); if (n.Device != device) continue;
      var now = new Steps { H = new Header { Type = -3, Size = Marshal.SizeOf(typeof(Steps)), Adapter = all[i].Adapter, Id = all[i].Id } }; e = DisplayConfigGetDeviceInfo(ref now); if (e != 0) return e;
      var to = new Step { H = new Header { Type = -4, Size = Marshal.SizeOf(typeof(Step)), Adapter = all[i].Adapter, Id = all[i].Id }, To = Array.IndexOf(new[] { 100, 125, 150, 175, 200 }, percent) + now.Least }; return DisplayConfigSetDeviceInfo(ref to); }
    return -1; }
}
"@
[In]::SetProcessDPIAware() | Out-Null
if (-not (Wait-Idle 5 25)) { 'SKIPPED: the PC is in use'; exit 2 }
$second = [In]::Second(); if (-not $second) { 'SKIPPED: the VM has one monitor. While it is off: VBoxManage modifyvm <its name> --monitorcount 2'; exit 2 }
$exe = "$PSScriptRoot\NeatWindows-test.exe"; $work = Join-Path $env:TEMP 'neatwindows-monitors'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$work = (New-Item -ItemType Directory $work).FullName; $cfg = "$work\config.json"; Set-Content "$work\Lonely quagga.txt" 'x'
$failed = 0; $app = $null; $s = Get-Scale; $main = [Windows.Forms.Screen]::PrimaryScreen.Bounds
# A check is tried until it holds, for at most 6 seconds: Windows needs some of those to rearrange everything.
function Check($what, $test) {
  $t = [Diagnostics.Stopwatch]::StartNew(); do { try { $ok = & $test } catch { $ok = $false }; if (-not $ok) { Start-Sleep -Milliseconds 100 } } while (-not $ok -and $t.ElapsedMilliseconds -lt 6000)
  if ($ok) { "ok    $what" } else { "FAIL  $what  [windows: $(Tell (Boxes)); in front: $([Desk]::Front())]"; $script:failed++ } }
function Tell($boxes) { @($boxes | ForEach-Object { "$($_.L),$($_.T) $($_.R - $_.L)x$($_.B - $_.T)" }) -join '; ' }
# Where the second monitor is for a program, in its pixels; nothing if it is off. Windows Forms remembers the monitors.
function Get-Second { [Windows.Forms.Screen].GetField('screens', 'NonPublic, Static').SetValue($null, $null)
  [Windows.Forms.Screen]::AllScreens | Where-Object { -not $_.Primary } | Select-Object -First 1 -ExpandProperty Bounds }
function Turn-On($percent) {
  $e = [In]::Turn($second, $main.Width, 0, 1920, 1080); if ($e) { throw "the second monitor does not go on: $e" }
  $t = [Diagnostics.Stopwatch]::StartNew(); while (-not (Get-Second)) { if ($t.ElapsedMilliseconds -gt 8000) { throw 'the second monitor does not come on' }; Start-Sleep -Milliseconds 100 }
  $e = [In]::Scale($second, $percent); if ($e) { throw "its scaling cannot be set: $e" }
  $wide = [int](1920 * $s * 100 / $percent); while ((Get-Second).Width -ne $wide) { if ($t.ElapsedMilliseconds -gt 12000) { throw "the second monitor is $(Get-Second), not $wide wide" }; Start-Sleep -Milliseconds 100 } }
function Turn-Off { [In]::Turn($second, 0, 0, 0, 0) | Out-Null; $t = [Diagnostics.Stopwatch]::StartNew(); while ((Get-Second) -and $t.ElapsedMilliseconds -lt 8000) { Start-Sleep -Milliseconds 100 } }
# The folders and widgets, also while they are hidden, from left to right.
function Boxes { @([Panel]::All($app.Id) | Where-Object { $_.R - $_.L -gt 60 -and $_.R - $_.L -lt 330 -and $_.B - $_.T -gt 40 -and $_.B - $_.T -lt 330 } | Sort-Object L, T) }
function Test-Inside($b, $area) { $b.L -ge $area.X - 1 -and $b.T -ge $area.Y - 1 -and $b.R -le $area.X + $area.Width + 1 -and $b.B -le $area.Y + $area.Height + 1 }
function Test-Apart($all) { for ($i = 0; $i -lt $all.Count; $i++) { for ($n = 0; $n -lt $i; $n++) { $a = $all[$i]; $b = $all[$n]; if ($a.L -lt $b.R - 2 -and $b.L -lt $a.R - 2 -and $a.T -lt $b.B - 2 -and $b.T -lt $a.B - 2) { return $false } } }; $true }
function Start-Copy($folders, $widgets) {
  [IO.File]::WriteAllText($cfg, (@{ hotkey=@('F24'); holdMs=0; visibleSeconds=60; look=@{ fadeMs=0 }; folders=$folders; widgets=$widgets; taskbar=@{ city='' }; notifications=@{ on=$false } } | ConvertTo-Json -Depth 5))
  $script:app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru; Wait-Started $cfg }
function Folder($n, $x, $y) { @{ name="zz NW $n"; x=[int]$x; y=[int]$y; apps=@("$work\Lonely quagga.txt") } }
function Reveal { [In]::Tap(0x87); Start-Sleep -Milliseconds 500 }
# The picture of a folder at this place, in pixels.
function Picture($x, $y) { [int](($x + 46) * $s), [int](($y + 44) * $s) }
function Open($x, $y) { $px = Picture $x $y; [In]::Click($px[0], $px[1]); [In]::Click($px[0], $px[1]) }
try {
  Show-Desktop
  if ('off' -in $parts) {
    Turn-On ([int]($s * 100)); $w = $main.Width / $s   # where the second one begins, in units of config.json
    # Two lie at the same height, so both would be pulled to the same place at the edge, where another one is already.
    Start-Copy @((Folder 1 200 200), (Folder 2 ($w + 300) 200), (Folder 3 ($w + 500) 200), (Folder 4 ($w + 300) 400), (Folder 5 ($w - 150) 200)) @(@{ id='far'; kind='date'; x=[int]($w + 700); y=400; show='folders' })
    Check 'folders and a widget start on both monitors' { @(Boxes).Count -eq 6 -and @(Boxes | Where-Object { Test-Inside $_ (Get-Second) }).Count -eq 4 }
    $start = Tell (Boxes); $here = @(Boxes | Where-Object { Test-Inside $_ $main }); $saved = (Config).folders | ForEach-Object { "$($_.x),$($_.y)" }
    Turn-Off
    Check 'what was on a monitor that goes away comes to the other one' { @(Boxes).Count -eq 6 -and -not (Boxes | Where-Object { -not (Test-Inside $_ $main) }) }
    Check 'nothing lies on top of something else' { Test-Apart (Boxes) }
    Check 'the ones that were there stay where they are' { $now = Tell (Boxes); -not ($here | Where-Object { $now -notlike "*$(Tell $_)*" }) }
    Turn-On ([int]($s * 100))
    Check 'everything goes back when the monitor is on again' { (Tell (Boxes)) -eq $start }
    Check 'and the saved places were never changed' { "$((Config).folders | ForEach-Object { "$($_.x),$($_.y)" })" -eq "$saved" }
    Reveal; Open ($w + 300) 200
    Check 'a folder on the second monitor opens there' { (Get-Panel) -and (Test-Inside (Get-PanelRect) (Get-Second)) }
    Turn-Off
    Check 'and closes when that monitor goes away' { -not (Get-Panel) }
    Stop-App $app
  }
  if ('scaling' -in $parts) {
    $other = if ($s -eq 1) { 150 } else { 100 }; Turn-On $other; $far = Get-Second; $w = $far.X / $s
    Start-Copy @((Folder 1 200 200), (Folder 2 ($w + 300) 200)) @()
    # Something of ours comes on screen after a right-click. Returns its place.
    function Get-Menu($x, $y) { $before = Tell ([In]::Shown($app.Id)); [In]::Right($x, $y); Start-Sleep -Milliseconds 900; [In]::Shown($app.Id) | Where-Object { $before -notlike "*$(Tell $_)*" } | Select-Object -First 1 }
    # Windows' own menu takes long the first time. An Esc that comes before it leaves something unseen in front, until a click.
    function Close-Menu { [In]::Tap(0x1B); Start-Sleep -Milliseconds 400; if (-not (Test-DesktopFront)) { [Desk]::Click(1500, 700) | Out-Null; Start-Sleep -Milliseconds 400 } }
    foreach ($at in @(($far.X + 1300), 700), @(($far.X + 200), 950)) {
      $m = Get-Menu $at[0] $at[1]; Close-Menu
      Check "a right-click on the desktop at $($at -join ',') opens our menu at the mouse ($(if ($m) { Tell $m } else { 'no menu' }))" { $m -and [Math]::Abs($m.L - $at[0]) -le 3 -and ([Math]::Abs($m.T - $at[1]) -le 3 -or [Math]::Abs($m.B - $at[1]) -le 3) } }
    Show-Icons; $file = "$([Environment]::GetFolderPath('Desktop'))\zz NW far.txt"; Set-Content $file 'x'; $at = New-Object DesktopView+POINT; $x = $far.X + 1000
    Check 'an icon is put where it was asked for' { if ([DesktopView]::FindOnScreen($file, [ref]$at) -and [Math]::Abs($at.x - $x) -gt 70) { [DesktopView]::MoveToScreen($file, $x, 400) | Out-Null }
      [DesktopView]::FindOnScreen($file, [ref]$at) -and [Math]::Abs($at.x - $x) -le 70 -and [Math]::Abs($at.y - 400) -le 70 }
    [DesktopView]::FindOnScreen($file, [ref]$at) | Out-Null
    $m = Get-Menu ($at.x + 40) ($at.y + 30); Close-Menu; Check 'a right-click on it is left to Windows' { -not $m }
    $m = Get-Menu ($at.x + 170) ($at.y + 30); Close-Menu; Check 'and one beside it is ours' { $m }
    Remove-FromDesktop $file; Restore-Icons
    Reveal; $px = Picture ($w + 300) 200; Check 'the hotkey shows a folder there' { [In]::At($px[0], $px[1]) -eq $app.Id }
    Open ($w + 300) 200
    Check 'a folder there opens with a double-click' { (Get-Panel) -and (Test-Inside (Get-PanelRect) (Get-Second)) }
    [In]::Click(($far.X + 1500), 1100); Check 'and closes with a click beside it' { -not (Get-Panel) }
    Reveal; $from = [int](246 * $s), [int](244 * $s); $to = ($far.X + 900), 800
    [In]::To($from[0], $from[1]); [In]::Button(2); foreach ($n in 1..16) { [In]::To([int]($from[0] + ($to[0] - $from[0]) * $n / 16), [int]($from[1] + ($to[1] - $from[1]) * $n / 16)) }; Start-Sleep -Milliseconds 200; [In]::Button(4)
    # It goes to the nearest place of the grid, so half a cell from the mouse at most.
    Check 'a folder is dragged there to where the mouse is' { @(Boxes | Where-Object { [Math]::Abs(($_.L + 46 * $s) - $to[0]) -le 75 * $s -and [Math]::Abs(($_.T + 44 * $s) - $to[1]) -le 80 * $s }).Count -eq 1 }
  }
  Check 'no error was logged' { -not (Test-Path "$cfg.errors.log") }
} finally {
  [Desk]::LetGo(); Stop-App $app; Remove-TestFiles; Restore-Icons
  if (Get-Second) { [In]::Scale($second, [int]($s * 100)) | Out-Null; Turn-Off }
  Restore-Windows
}
if ($failed) { "$failed failed"; exit 1 }
