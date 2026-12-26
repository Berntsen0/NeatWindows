# Shared by the tests: folders only react while the desktop is in front, so the open windows are
# minimized first and brought back at the end.
Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text;
public static class Desk {
  [StructLayout(LayoutKind.Sequential)] struct LII { public uint size, time; }
  [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LII i);
  public static double Idle() { var i = new LII { size = 8 }; GetLastInputInfo(ref i); return unchecked((uint)Environment.TickCount - i.time) / 1000.0; }
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  static string Class(IntPtr h) { var s = new StringBuilder(64); GetClassName(h, s, 64); return s.ToString(); }
  public static string FrontClass() { return Class(GetForegroundWindow()); }
  [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; }
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PT p);
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  // Clicks the desktop, only if nothing covers it there.
  public static bool Click(int x, int y) {
    string under = Class(WindowFromPoint(new PT { x = x, y = y }));
    if (under != "SysListView32" && under != "SHELLDLL_DefView") return false;   // the second: icons turned off
    SetCursorPos(x, y); mouse_event(2, 0, 0, 0, IntPtr.Zero); mouse_event(4, 0, 0, 0, IntPtr.Zero); return true; }
}
"@
function Wait-Idle($seconds, $limit) {
  $t = [Diagnostics.Stopwatch]::StartNew()
  while ([Desk]::Idle() -lt $seconds) { if ($t.Elapsed.TotalSeconds -gt $limit) { return $false }; Start-Sleep -Milliseconds 500 }
  $true
}
function Test-DesktopFront { [Desk]::FrontClass() -in 'WorkerW', 'Progman' }
function Show-Desktop {
  $script:shellApp = New-Object -ComObject Shell.Application
  $script:shellApp.MinimizeAll()
  Start-Sleep -Milliseconds 500
  $t = [Diagnostics.Stopwatch]::StartNew()
  while (-not (Test-DesktopFront)) { if ($t.ElapsedMilliseconds -gt 4000) { throw "the desktop did not get the focus; in front: $([Desk]::FrontClass())" }
    # The first free spot: the search window of Windows can lie over the desktop, even unseen.
    foreach ($spot in @(400, 700), @(1500, 700), @(1200, 950), @(1700, 300)) { if ([Desk]::Click($spot[0], $spot[1])) { break } }
    Start-Sleep -Milliseconds 300 }   # the minimized window can keep the focus
  Start-Sleep -Milliseconds 400
}
# Turns the desktop icons on for a test that drags them; Restore-Icons turns them off again if they were.
Add-Type 'using System; using System.Runtime.InteropServices; public static class IconList { [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); }'
function Test-Icons { [IconList]::IsWindowVisible([DesktopView]::List()) }
function Switch-Icons($on) {
  if ((Test-Icons) -eq $on) { return }
  [DesktopView]::ToggleIcons()
  $t = [Diagnostics.Stopwatch]::StartNew(); while ((Test-Icons) -ne $on -and $t.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 100 }
  if ((Test-Icons) -ne $on) { throw 'the desktop icons could not be turned on or off' }
}
function Show-Icons { $script:iconsWere = Test-Icons; Switch-Icons $true }
function Restore-Icons { if ($script:iconsWere -eq $false) { Switch-Icons $false } }

function Restore-Windows { if ($script:shellApp) { $script:shellApp.UndoMinimizeALL(); $script:shellApp = $null } }

# ---- The opened folder: a window with the folder's name as its title. Apps in it are found by their name on screen.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text;
public static class Panel {
  delegate bool P(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RC { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RC r);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
  public static IntPtr Of(uint pid) {
    IntPtr found = IntPtr.Zero;
    EnumWindows((h, l) => {
      uint p; GetWindowThreadProcessId(h, out p);
      if (p != pid || !IsWindowVisible(h) || (GetWindowLong(h, -20) & 0x80) == 0) return true;
      var c = new StringBuilder(200); GetClassName(h, c, 200);
      if (!c.ToString().StartsWith("HwndWrapper") || GetWindowText(h, c, 200) == 0) return true;
      if (c.ToString().StartsWith("NeatWindows ")) return true;   // such as the count of unread notifications
      found = h; return false; }, IntPtr.Zero);
    return found; }
  public static RC Rect(IntPtr h) { RC r; GetWindowRect(h, out r); return r; }
}
"@
function Get-Panel { $h = [Panel]::Of($app.Id); if ($h -ne [IntPtr]::Zero) { $h } }
function Get-PanelRect { [Panel]::Rect((Get-Panel)) }
# Screen place of a text or, by automation ID, of a control in the panel.
function Find-InPanel($name, $id) {
  $e = [Windows.Automation.AutomationElement]::FromHandle((Get-Panel))
  $c = if ($id) { New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty), $id }
    else { New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty), $name }
  foreach ($x in $e.FindAll([Windows.Automation.TreeScope]::Descendants, $c)) { $r = $x.Current.BoundingRectangle; if ($r.Width -gt 0 -and -not $x.Current.IsOffscreen) { return $r } }
}
# The middle of an app's icon in the grid: above its name.
function Get-App($name) { $r = Find-InPanel $name; if (-not $r) { throw "'$name' is not in the panel" }; @([int]($r.X + $r.Width / 2), [int]($r.Y - 26)) }
function Get-Control($id) { $r = Find-InPanel $null $id; if (-not $r) { throw "no control '$id'" }; @([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) }

# Waits until a copy that was just started holds its mutex (Program.IdFor). Before that a second start, such as
# one with --settings, can take its place, and then waiting for that one never ends.
function Wait-Started($config) {
  $md5 = [Security.Cryptography.MD5]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($config.ToLowerInvariant()))
  $name = "NeatWindows.$((Get-Process -Id $PID).SessionId).$([BitConverter]::ToString($md5).Replace('-', ''))"
  $t = [Diagnostics.Stopwatch]::StartNew(); $m = $null
  while (-not [Threading.Mutex]::TryOpenExisting($name, [ref]$m)) { if ($t.Elapsed.TotalSeconds -gt 30) { throw 'the program did not start' }; Start-Sleep -Milliseconds 100 }
  $m.Dispose()
}

# Ends the test copy the normal way: a killed one leaves its tray icon behind until the mouse passes over it.
function Stop-App($p) {
  if (-not $p -or $p.HasExited) { return }
  Start-Process $exe -ArgumentList "`"$cfg`" --exit" -Wait
  if (-not $p.WaitForExit(5000)) { Stop-Process -Id $p.Id -ErrorAction SilentlyContinue }
}
