# The quick panel: it opens in front by command and by its icon, and closes by Esc, a click elsewhere and its icon (-part open).
# The lock of the keyboard layout in it (-part lock): only in a virtual machine, because Windows gets a second layout for it.
# Without a city for the weather, so nothing is sent. The icon can only be clicked where a script may pin it to the taskbar,
# so on Windows 11. Its settings and pictures are in %TEMP%\neatwindows-panel.
param([ValidateSet('open', 'lock')][string]$part = 'open', [string]$exe = "$PSScriptRoot\NeatWindows-test.exe")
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
  public static void Click(int x, int y) { SetCursorPos(x, y); System.Threading.Thread.Sleep(80); mouse_event(2, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(120); mouse_event(4, 0, 0, 0, IntPtr.Zero); }
  static void Key(byte k, bool up) { keybd_event(k, 0, up ? 2u : 0u, IntPtr.Zero); System.Threading.Thread.Sleep(40); }
  public static void Esc() { Key(27, false); Key(27, true); }
  public static void WinSpace() { Key(0x5B, false); Key(0x20, false); Key(0x20, true); Key(0x5B, true); }
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
  // The keyboard layout of the window in front, and asking it to take another one, as Windows does.
  public static long Layout() { uint p; return GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), out p)).ToInt64(); }
  public static void Ask(long layout) { PostMessage(GetForegroundWindow(), 0x50, IntPtr.Zero, new IntPtr(layout)); }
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
$app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru
try {
  Wait-Started $cfg; Show-Desktop
  $x, $y = [int]($screen.Bounds.Width * 0.3), [int]($screen.Bounds.Height * 0.55)   # bare desktop
  foreach ($n in 1..3) { Command; Check "--panel opens it in front ($n)" { Front }; if ($n -eq 1) { Start-Sleep -Milliseconds 400; Shot 'panel' }; [In]::Esc(); Check "Esc closes it ($n)" { -not (Open) } }
  Command; Check 'it opens again' { Front }
  $r = [In]::Place($app.Id); $edge = [int](24 * (Get-Scale)); $a = $screen.WorkingArea   # its window is larger, for the shadow
  Check 'it lies by the clock, above the taskbar' ($r[2] - $edge -le $a.Right -and $r[2] - $edge -gt $a.Right - 40 -and $r[3] - $edge -le $a.Bottom -and $r[3] - $edge -gt $a.Bottom - 40)
  [In]::Click($x, $y); Check 'a click elsewhere closes it' { -not (Open) }

  # The icon, pinned: Windows puts a new one in the hidden part.
  $icon = $null; $t = [Diagnostics.Stopwatch]::StartNew()
  while (-not $icon -and $t.ElapsedMilliseconds -lt 6000) {
    foreach ($k in Get-ChildItem 'HKCU:\Control Panel\NotifyIconSettings' -ErrorAction Ignore) { if ($k.GetValue('ExecutablePath') -like '*\NeatWindows-test.exe' -and $k.GetValue('IsPromoted') -ne 1) { Set-ItemProperty $k.PSPath IsPromoted 1 -Type DWord } }
    $bar = [Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ClassNameProperty), 'Shell_TrayWnd'))
    foreach ($e in $bar.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty), 'Quick panel'))) { $q = $e.Current.BoundingRectangle; if ($q.Width -gt 0) { $icon = @([int]($q.X + $q.Width / 2), [int]($q.Y + $q.Height / 2)) } }
    Start-Sleep -Milliseconds 300
  }
  $mine = @(Get-Process NeatWindows -ErrorAction Ignore).Count   # its icon has the same name
  if (-not $icon -or $mine) { "SKIPPED  its icon: $(if ($mine) { 'close the running NeatWindows first' } else { 'it is not on the taskbar' })" }
  else {
    Start-Sleep -Milliseconds 700
    [In]::Click($icon[0], $icon[1]); Check 'a click on its icon opens it' { Open }; Start-Sleep -Milliseconds 700
    [In]::Click($icon[0], $icon[1]); Start-Sleep -Milliseconds 700; Check 'a second click closes it' (-not (Open))
    [In]::Click($icon[0], $icon[1]); Check 'and a third opens it' { Open }; Start-Sleep -Milliseconds 700
    [In]::Esc(); Check 'Esc closes it then too' { -not (Open) }
  }
  Check 'no errors logged' (-not (Test-Path "$cfg.errors.log"))
} finally { Stop-App $app; Restore-Windows; if (Test-Path "$cfg.errors.log") { Get-Content "$cfg.errors.log" -TotalCount 6 } }
"$failed failed; a picture in $work"
if ($failed) { exit 1 }
