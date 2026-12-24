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
    if (Class(WindowFromPoint(new PT { x = x, y = y })) != "SysListView32") return false;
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
  if (-not (Test-DesktopFront)) { [Desk]::Click(400, 700) | Out-Null }   # the minimized window can keep the focus
  $t = [Diagnostics.Stopwatch]::StartNew()
  while (-not (Test-DesktopFront)) { if ($t.ElapsedMilliseconds -gt 4000) { throw "the desktop did not get the focus; in front: $([Desk]::FrontClass())" }; Start-Sleep -Milliseconds 50 }
  Start-Sleep -Milliseconds 400
}
function Restore-Windows { if ($script:shellApp) { $script:shellApp.UndoMinimizeALL(); $script:shellApp = $null } }
