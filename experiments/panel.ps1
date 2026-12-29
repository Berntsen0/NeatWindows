# The quick panel: it opens in front by command and by its icon, and closes by Esc, a click elsewhere and its icon (-part open).
# The lock of the keyboard layout in it (-part lock): only in a virtual machine, because Windows gets a second layout for it.
# Both icons of the program by the clock (-part icon): a click on the main one opens the settings, what its menu does, the one of
# the panel stays where the user put it, and in a virtual machine both come back when Explorer is restarted.
# Without a city for the weather, so nothing is sent. In a virtual machine the first part is done a second time with a taskbar
# that hides itself. Its settings and pictures are in %TEMP%\neatwindows-panel.
param([ValidateSet('open', 'lock', 'icon')][string]$part = 'open', [string]$exe = "$PSScriptRoot\NeatWindows-test.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
. "$PSScriptRoot\desktop.ps1"
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class In {
  [StructLayout(LayoutKind.Sequential)] struct RC { public int L, T, R, B; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RC r);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  [DllImport("user32.dll")] static extern void keybd_event(byte k, byte s, uint f, IntPtr e);
  static IntPtr Panel(uint pid) { IntPtr h = FindWindow(null, "NeatWindows quick panel"); uint p; GetWindowThreadProcessId(h, out p); return p == pid && IsWindowVisible(h) ? h : IntPtr.Zero; }
  public static bool Open(uint pid) { return Panel(pid) != IntPtr.Zero; }
  public static int[] Place(uint pid) { RC r; GetWindowRect(Panel(pid), out r); return new[] { r.L, r.T, r.R, r.B }; }
  // Held as long as a person does.
  static void Click(int x, int y, uint button) { SetCursorPos(x, y); System.Threading.Thread.Sleep(80); mouse_event(button, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(120); mouse_event(2 * button, 0, 0, 0, IntPtr.Zero); }
  public static void Click(int x, int y) { Click(x, y, 2); }
  public static void RightClick(int x, int y) { Click(x, y, 8); }
  delegate bool Each(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(Each each, IntPtr l);
  public static int Windows(uint pid) { int n = 0; EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) n++; return true; }, IntPtr.Zero); return n; }
  public static void Drag(int x, int y, int toX, int toY) {
    SetCursorPos(x, y); System.Threading.Thread.Sleep(200); mouse_event(2, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(250);
    for (int i = 1; i <= 30; i++) { SetCursorPos(x + (toX - x) * i / 30, y + (toY - y) * i / 30); mouse_event(1, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(20); }
    System.Threading.Thread.Sleep(500); mouse_event(4, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(900); }
  static void Key(byte k, bool up) { keybd_event(k, 0, up ? 2u : 0u, IntPtr.Zero); System.Threading.Thread.Sleep(40); }
  public static void Esc() { Key(27, false); Key(27, true); }
  public static void WinSpace() { Key(0x5B, false); Key(0x20, false); Key(0x20, true); Key(0x5B, true); }
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
  // The keyboard layout of the window in front, and asking it to take another one, as Windows does.
  public static long Layout() { uint p; return GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), out p)).ToInt64(); }
  public static void Ask(long layout) { PostMessage(GetForegroundWindow(), 0x50, IntPtr.Zero, new IntPtr(layout)); }
  [StructLayout(LayoutKind.Sequential)] struct Bar { public int Size; public IntPtr Window; public uint Message, Edge; public RC Area; public IntPtr State; }
  [DllImport("shell32.dll")] static extern IntPtr SHAppBarMessage(uint what, ref Bar b);
  // The setting that the taskbar hides itself.
  public static bool Hides {
    get { var b = new Bar { Size = Marshal.SizeOf(typeof(Bar)) }; return (SHAppBarMessage(4, ref b).ToInt64() & 1) != 0; }
    set { var b = new Bar { Size = Marshal.SizeOf(typeof(Bar)), Window = FindWindow("Shell_TrayWnd", null), State = new IntPtr(value ? 1 : 0) }; SHAppBarMessage(10, ref b); } }
}
"@
[In]::SetProcessDPIAware() | Out-Null
if (-not (Wait-Idle 5 25)) { 'SKIPPED: the PC is in use'; exit 2 }
$work = Join-Path $env:TEMP 'neatwindows-panel'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$work = (New-Item -ItemType Directory $work).FullName; $cfg = "$work\config.json"
$failed = 0; $screen = [Windows.Forms.Screen]::PrimaryScreen
# A block is tried until it holds, for at most 4 seconds.
function Check($what, $ok) {
  if ($ok -is [scriptblock]) { $try = $ok; $t = [Diagnostics.Stopwatch]::StartNew(); do { $ok = & $try; if (-not $ok) { Start-Sleep -Milliseconds 40 } } while (-not $ok -and $t.ElapsedMilliseconds -lt 4000) }
  if ($ok) { "ok    $what" } else { "FAIL  $what  [open: $([In]::Open($app.Id)); in front: $([Desk]::Front())]"; $script:failed++ } }
function Open { [In]::Open($app.Id) }
function Front { [Desk]::Front() -like "*'NeatWindows quick panel'*" }
function Shot($name) { $b = New-Object Drawing.Bitmap 700, 1000; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen($screen.Bounds.Right - 700, $screen.Bounds.Bottom - 1000, 0, 0, $b.Size); $b.Save("$work\$name.png"); $g.Dispose(); $b.Dispose() }
# The middle of the first part that has this name or class.
function Find-Middle($in, $property, $value) {
  $found = $in.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::$property), $value))
  foreach ($e in $found) { $q = $e.Current.BoundingRectangle; if ($q.Width -gt 0) { return [int]($q.X + $q.Width / 2), [int]($q.Y + $q.Height / 2) } }
}
function Find-Window($property, $value) { $a = [Windows.Automation.AutomationElement]; $a::RootElement.FindFirst('Children', (New-Object Windows.Automation.PropertyCondition $a::$property, $value)) }
$x, $y = [int]($screen.Bounds.Width * 0.3), [int]($screen.Bounds.Height * 0.55)   # bare desktop
# Windows 11 calls an icon by its first text and the one it has now. The main icon has none at first, which leaves a space.
function Get-Icon($name = 'Quick panel') { $bar = Get-Taskbar; foreach ($n in $name, " $name") { $at = Find-Middle $bar NameProperty $n; if ($at) { return $at } } }
# Windows puts an icon in the hidden part, and this takes it out. Windows 11 has a list for that in the registry. On Windows 10
# a script can only drag it, as a person does.
function Show-Icon($name = 'Quick panel') {
  $list = 'HKCU:\Control Panel\NotifyIconSettings'; $t = [Diagnostics.Stopwatch]::StartNew()
  while ((Test-Path $list) -and -not (Get-Icon $name) -and $t.ElapsedMilliseconds -lt 6000) {
    foreach ($k in Get-ChildItem $list -ErrorAction Ignore) { if ($k.GetValue('ExecutablePath') -like '*\NeatWindows-test.exe' -and $k.GetValue('IsPromoted') -ne 1) { Set-ItemProperty $k.PSPath IsPromoted 1 -Type DWord } }
  }
  if ((Test-Path $list) -or (Get-Icon $name)) { return }
  $arrow = Find-Middle (Get-Taskbar) ClassNameProperty 'Button'; if (-not $arrow) { return }
  [In]::Click($arrow[0], $arrow[1]); Start-Sleep -Milliseconds 800; $hidden = Find-Window ClassNameProperty 'NotifyIconOverflowWindow'
  if ($hidden) { $icon = Find-Middle $hidden NameProperty $name; if ($icon) { [In]::Drag($icon[0], $icon[1], $arrow[0] + 14, $arrow[1]) } }
  [In]::Click($x, $y); Start-Sleep -Milliseconds 500   # closes the hidden part
}
# While the mouse is at the taskbar, one that hides itself is on screen too.
function Test-Taskbar {
  $on = if ([In]::Hides) { ' (a taskbar that hides itself)' }; $top = (Get-Taskbar).Current.BoundingRectangle.Top; Command; Start-Sleep -Milliseconds 700
  $r = [In]::Place($app.Id); Shot 'taskbar'; Check "it does not lie on the taskbar ($($r[3]), $top)$on" ((Front) -and $r[3] -gt 0 -and $r[3] -le $top); [In]::Esc()
  $icon = Get-Icon; if (-not $icon -or $mine) { "SKIPPED  its icon$on`: $(if ($mine) { 'close the running NeatWindows first' } else { 'it is not on the taskbar' })"; return }
  [In]::Click($icon[0], $icon[1]); Check "a click on its icon opens it$on" { Open }; Start-Sleep -Milliseconds 700
  [In]::Click($icon[0], $icon[1]); Start-Sleep -Milliseconds 700; Check "a second click closes it$on" (-not (Open))
  [In]::Click($icon[0], $icon[1]); Check "and a third opens it$on" { Open }; Start-Sleep -Milliseconds 700
  [In]::Esc(); Check "Esc closes it then too$on" { -not (Open) }
}
function Command { Start-Process $exe -ArgumentList "`"$cfg`" --panel" -Wait }
[IO.File]::WriteAllText($cfg, (@{ hotkey=@('F24'); folders=@(); taskbar=@{ panel=$true }; notifications=@{ on=$false } } | ConvertTo-Json -Depth 5))

if ($part -eq 'lock') {
  if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'VirtualBox') { 'SKIPPED: only in a virtual machine'; exit 2 }
  $toggle = 'HKCU:\Keyboard Layout\Toggle'   # Windows' own shortcuts for changing the layout. 3 is none
  function Shortcuts { $k = Get-Item $toggle -ErrorAction Ignore; (@('Hotkey', 'Language Hotkey', 'Layout Hotkey') | ForEach-Object { if ($k) { "$($k.GetValue($_))" } else { '' } }) -join ',' }
  function Pump($ms) { $t = [Diagnostics.Stopwatch]::StartNew(); while ($t.ElapsedMilliseconds -lt $ms) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 10 } }
  function To-Form { [In]::Click($f.Left + 200, $f.Top + 12); Pump 400 }   # its title bar
  # A click on the lock in the panel.
  function Click-Lock {
    Command; Pump 900; $name = [Windows.Automation.AutomationElement]::NameProperty
    $h = [Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', (New-Object Windows.Automation.PropertyCondition $name, 'NeatWindows quick panel'))
    $q = $h.FindFirst('Descendants', (New-Object Windows.Automation.PropertyCondition $name, 'Lock keyboard')).Current.BoundingRectangle
    [In]::Click([int]($q.X + $q.Width / 2), [int]($q.Y + $q.Height / 2)); Pump 600; Shot "lock-$($script:clicks++)"; To-Form
  }
  # The settings must lie beside the program, or it leaves the layout alone.
  $copy = "$work\NeatWindows-panel.exe"; Copy-Item $exe $copy; $exe = $copy; $clicks = 1
  $languages = Get-WinUserLanguageList; $before = Shortcuts
  $f = New-Object Windows.Forms.Form -Property @{ Text='zz NW typing'; StartPosition='Manual'; Location=(New-Object Drawing.Point 300, 300); Width=500; Height=300 }
  try {
    $two = New-WinUserLanguageList en-US; $two.Add('de-DE'); Set-WinUserLanguageList $two -Force -WarningAction Ignore; Start-Sleep 3
    Show-Desktop; $app = Start-Process $copy -PassThru; Wait-Started $cfg; $f.Show(); Pump 500; To-Form
    $first = [In]::Layout(); [In]::WinSpace(); Pump 1200; $second = [In]::Layout()
    Check 'without the lock Win+Space changes the layout' ($second -ne $first)
    Click-Lock; Check "the lock turns off Windows' own shortcuts" ((Shortcuts) -eq '3,3,3')
    [In]::WinSpace(); Pump 1200; Check 'with it Win+Space does nothing' ([In]::Layout() -eq $second)
    [In]::Ask($first); $changed = $false; $t = [Diagnostics.Stopwatch]::StartNew(); while ($t.ElapsedMilliseconds -lt 1500) { Pump 1; if ([In]::Layout() -eq $first) { $changed = $true } }
    Check 'a window that changes its layout is changed back' ($changed -and [In]::Layout() -eq $second)
    Click-Lock; Check 'unlocking puts the shortcuts back' ((Shortcuts) -eq $before)
    [In]::WinSpace(); Pump 1200; Check 'and Win+Space changes the layout again' ([In]::Layout() -eq $first)
    Click-Lock; $on = Shortcuts; Start-Process $copy '--exit' -Wait; $app.WaitForExit(8000) | Out-Null
    Check 'an exit while it is locked puts them back too' ($on -eq '3,3,3' -and (Shortcuts) -eq $before)
    Check 'no errors logged' (-not (Test-Path "$cfg.errors.log"))
  } finally {
    $f.Close(); if ($app -and -not $app.HasExited) { Start-Process $copy '--exit' -Wait; $app.WaitForExit(8000) | Out-Null }
    Set-WinUserLanguageList $languages -Force -WarningAction Ignore; Restore-Windows
  }
  "$failed failed; pictures in $work"; exit [int]($failed -gt 0)
}
if ($part -eq 'icon') {
  $place = Get-FreePlace; $main = 'NeatWindows - hold F24'
  [IO.File]::WriteAllText($cfg, (@{ hotkey=@('F24'); visibleSeconds=2; folders=@(@{ id='a1'; name='zz NW icon'; x=$place.x; y=$place.y; apps=@() }); taskbar=@{ panel=$true }; notifications=@{ on=$false } } | ConvertTo-Json -Depth 5))
  function In-Front($title) { [Desk]::Front() -like "*'$title'*" }
  # A right-click on the icon, and then on an entry of its menu.
  function Choose($entry) {
    $at = Get-Icon $main; [In]::RightClick($at[0], $at[1]); $t = [Diagnostics.Stopwatch]::StartNew()
    do { Start-Sleep -Milliseconds 100; $menu = Find-Window ClassNameProperty '#32768' } while (-not $menu -and $t.ElapsedMilliseconds -lt 3000)
    if (-not $menu) { throw 'its menu did not open' }
    if (-not $script:seen) { Shot 'icon-menu'; $script:seen = $true }
    $at = Find-Middle $menu NameProperty $entry; if (-not $at) { throw "'$entry' is not in its menu" }; [In]::Click($at[0], $at[1])
  }
  function Gone { [In]::Windows($app.Id) -eq 0 }
  $app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru
  try {
    Wait-Started $cfg; Show-Desktop; Show-Icon $main
    $at = Get-Icon $main; if (-not $at) { throw 'the main icon is not on the taskbar' }
    [In]::Click($at[0], $at[1]); Check 'a click on the main icon opens the settings' { In-Front 'NeatWindows settings' }
    (Find-Window NameProperty 'NeatWindows settings').GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close(); Check 'which can be closed' { Gone }
    Choose 'Settings...'; Check '"Settings..." in its menu opens them too' { In-Front 'NeatWindows settings' }
    (Find-Window NameProperty 'NeatWindows settings').GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close(); Check 'which can be closed (2)' { Gone }
    Choose 'Search...'; Check '"Search..." opens the search' { In-Front 'NeatWindows search' }; [In]::Esc(); Check 'which Esc closes' { Gone }
    Choose 'Show folders'; Check '"Show folders" shows them' { -not (Gone) }; Check 'and they go by themselves' { Gone }
    Choose 'New folder'; Check '"New folder" makes one and opens it' { @((Config).folders).Count -eq 2 -and (Get-Panel) }; [In]::Esc(); Start-Sleep -Milliseconds 500
    Choose 'Exit'; Check '"Exit" ends the program' { $app.HasExited }
    foreach ($n in 1..3) {
      $app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru; Wait-Started $cfg; Start-Sleep 1
      if ($n -eq 1) { Show-Icon; if (-not (Get-Icon)) { throw 'the icon of the panel is not on the taskbar' } } else { Check "the icon of the panel is still there at start $n" { [bool](Get-Icon) } }
      if ($n -lt 3) { Stop-App $app }
    }
    if ((Get-CimInstance Win32_ComputerSystem).Model -eq 'VirtualBox') {
      Stop-Process -Name explorer -Force; Start-Sleep 5; Check 'both icons come back when Explorer is restarted' { (Get-Icon) -and (Get-Icon $main) }
      $at = Get-Icon; if ($at) { [In]::Click($at[0], $at[1]) }; Check 'and a click on the one of the panel opens it' { Front }; [In]::Esc()
    }
    Check 'no errors logged' (-not (Test-Path "$cfg.errors.log"))
  } finally { Stop-App $app; Restore-Windows; if (Test-Path "$cfg.errors.log") { Get-Content "$cfg.errors.log" -TotalCount 6 } }
  "$failed failed; pictures in $work"; exit [int]($failed -gt 0)
}
$app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru
try {
  Wait-Started $cfg; Show-Desktop
  [Windows.Forms.Cursor]::Position = New-Object Drawing.Point $x, $y; Start-Sleep -Milliseconds 800   # or a taskbar that hides itself is on screen
  foreach ($n in 1..3) { Command; Check "--panel opens it in front ($n)" { Front }; if ($n -eq 1) { Start-Sleep -Milliseconds 400; Shot 'panel' }; [In]::Esc(); Check "Esc closes it ($n)" { -not (Open) } }
  Command; Check 'it opens again' { Front }
  $r = [In]::Place($app.Id); $a = $screen.WorkingArea
  Check 'it lies by the clock, above the taskbar' ([Math]::Abs($r[2] - $a.Right) -le 1 -and [Math]::Abs($r[3] - $a.Bottom) -le 1)
  [In]::Click($x, $y); Check 'a click elsewhere closes it' { -not (Open) }

  $mine = @(Get-Process NeatWindows -ErrorAction Ignore).Count   # its icon has the same name
  if (-not $mine) { Show-Icon }
  Test-Taskbar
  if (-not [In]::Hides -and (Get-CimInstance Win32_ComputerSystem).Model -eq 'VirtualBox') { [In]::Hides = $true; try { [In]::Click($x, $y); Start-Sleep 2; Test-Taskbar } finally { [In]::Hides = $false } }
  Check 'no errors logged' (-not (Test-Path "$cfg.errors.log"))
} finally { Stop-App $app; Restore-Windows; if (Test-Path "$cfg.errors.log") { Get-Content "$cfg.errors.log" -TotalCount 6 } }
"$failed failed; a picture in $work"
if ($failed) { exit 1 }
