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
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  // For the message of a failed check: which window was in the way, and whether somebody used the PC meanwhile.
  public static string Front() { IntPtr h = GetForegroundWindow(); var s = new StringBuilder(100); GetWindowText(h, s, 100); uint p; GetWindowThreadProcessId(h, out p); string of = "";
    try { of = System.Diagnostics.Process.GetProcessById((int)p).ProcessName; } catch (ArgumentException) { }
    return Class(h) + " '" + s + "' of " + of + Person.Said(); }
  [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern void SHChangeNotify(int ev, uint flags, string path, string other);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool WaitNamedPipe(string name, int ms);
  public static bool Pipe(string name) { return WaitNamedPipe(@"\\.\pipe\" + name, 1); }   // does not connect to it
  public static void Gone(string path) { SHChangeNotify(4 /* DELETE */, 0x1005 /* PATHW | FLUSH */, path, null); }
  [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; }
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PT p);
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
  [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint f, IntPtr e);
  static bool Down(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }
  // Lets go of what a test that was cut off still held down. Esc first: it ends a drag, or the file would be dropped here.
  public static void LetGo() {
    if (Down(1)) { keybd_event(27, 1, 0, IntPtr.Zero); System.Threading.Thread.Sleep(80); keybd_event(27, 1, 2, IntPtr.Zero); System.Threading.Thread.Sleep(200); mouse_event(4, 0, 0, 0, IntPtr.Zero); }
    if (Down(2)) mouse_event(16, 0, 0, 0, IntPtr.Zero);
    foreach (byte key in new byte[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, 0x87 /* F24 */ }) if (Down(key)) keybd_event(key, 0, 2, IntPtr.Zero); }
  [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint which);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
  // Does the desktop lie above the windows of programs, as after Win+D?
  public static bool Raised() { IntPtr icons = IntPtr.Zero;
    for (IntPtr h = GetWindow(GetForegroundWindow(), 0 /* the first */); h != IntPtr.Zero; h = GetWindow(h, 2 /* the next */)) {
      if (icons == IntPtr.Zero) { if (FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) icons = h; }
      else if (IsWindowVisible(h)) { string c = Class(h); if (c != "WorkerW" && c != "Progman" && c != "Windows.UI.Core.CoreWindow" && c != "ApplicationFrameWindow") return true; } }
    return false; }
  [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int what, out int value, int size);
  [StructLayout(LayoutKind.Sequential)] struct RC { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RC r);
  // Is a banner of Windows on screen? Its window is always there: without one it is hidden in another way and has no height,
  // and if the banners of that program are turned off it is an empty edge, 38 pixels high at 125%.
  public static bool Toast() {
    for (IntPtr h = IntPtr.Zero; (h = FindWindowEx(IntPtr.Zero, h, "Windows.UI.Core.CoreWindow", null)) != IntPtr.Zero; ) {
      uint p; GetWindowThreadProcessId(h, out p); int hidden; RC r; GetWindowRect(h, out r);
      if (r.B - r.T < 70 || DwmGetWindowAttribute(h, 14 /* CLOAKED */, out hidden, 4) != 0 || hidden != 0) continue;
      try { if (System.Diagnostics.Process.GetProcessById((int)p).ProcessName == "ShellExperienceHost") return true; } catch (ArgumentException) { } }
    return false; }
  [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int how);
  static readonly System.Collections.Generic.List<IntPtr> open = new System.Collections.Generic.List<IntPtr>();   // the first is in front
  // Remembers which windows are open, and opens those again that were minimized since. Windows' own "undo" forgets them after Win+D.
  public static void Remember() { for (IntPtr h = GetWindow(GetForegroundWindow(), 0); h != IntPtr.Zero; h = GetWindow(h, 2)) if (IsWindowVisible(h) && !IsIconic(h) && !open.Contains(h)) open.Add(h); }
  public static void Reopen() { for (int i = open.Count - 1; i >= 0; i--) if (IsIconic(open[i])) { ShowWindowAsync(open[i], 9 /* RESTORE */); System.Threading.Thread.Sleep(40); } open.Clear(); }
  // Moves the mouse as a person does. Windows 11 does not always bring up a hidden taskbar when the mouse is just put there.
  public static void Nudge() { foreach (int x in new[] { 2, 2, -2 }) { System.Threading.Thread.Sleep(20); mouse_event(1, x, 0, 0, IntPtr.Zero); } }
  // Clicks the desktop, only if nothing covers it there.
  public static bool Click(int x, int y) {
    string under = Class(WindowFromPoint(new PT { x = x, y = y }));
    if (under != "SysListView32" && under != "SHELLDLL_DefView") return false;   // the second: icons turned off
    SetCursorPos(x, y); mouse_event(2, 0, 0, 0, IntPtr.Zero); mouse_event(4, 0, 0, 0, IntPtr.Zero); return true; }
}
// When somebody last used the mouse or keyboard. What a test sends itself is marked by Windows and does not count.
public static class Person {
  delegate IntPtr Hook(int code, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int type, Hook hook, IntPtr module, int thread);
  [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern int GetMessage(IntPtr m, IntPtr h, uint from, uint to);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
  static volatile int at; static volatile bool seen, on;
  static readonly Hook mouse = (c, w, l) => Look(c, w, l, 12, 1), keys = (c, w, l) => Look(c, w, l, 8, 16);
  static IntPtr Look(int code, IntPtr w, IntPtr l, int flags, int sent) {
    if (code >= 0 && (Marshal.ReadInt32(l, flags) & sent) == 0) { at = Environment.TickCount; seen = true; }
    return CallNextHookEx(IntPtr.Zero, code, w, l); }
  public static void Watch() { if (on) return; on = true; new System.Threading.Thread(() => {
      SetWindowsHookEx(14 /* WH_MOUSE_LL */, mouse, GetModuleHandle(null), 0); SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, keys, GetModuleHandle(null), 0);
      IntPtr m = Marshal.AllocHGlobal(64); while (GetMessage(m, IntPtr.Zero, 0, 0) > 0) { } }) { IsBackground = true }.Start(); }
  public static string Said() { int ms = unchecked(Environment.TickCount - at); return seen && ms < 20000 ? "; A PERSON USED THE MOUSE OR KEYBOARD " + ms / 1000 + " s before" : ""; }
}
"@
[Person]::Watch()
# Screen pixels per unit of config.json: 1.25 when Windows shows everything at 125%. Call it after SetProcessDPIAware.
function Get-Scale { Add-Type -AssemblyName System.Drawing; $g = [Drawing.Graphics]::FromHwnd([IntPtr]::Zero); try { $g.DpiX / 96 } finally { $g.Dispose() } }
# A place in units of config.json as pixels on the screen.
function Px($x, $y) { $s = Get-Scale; @([int]($x * $s), [int]($y * $s)) }
function Wait-Idle($seconds, $limit) {
  $t = [Diagnostics.Stopwatch]::StartNew()
  while ([Desk]::Idle() -lt $seconds) { if ($t.Elapsed.TotalSeconds -gt $limit) { return $false }; Start-Sleep -Milliseconds 500 }
  $true
}
function Test-DesktopFront { [Desk]::FrontClass() -in 'WorkerW', 'Progman' }
# Ends what Win+D did. Until then the desktop lies above all windows: one that a script opens stays behind it, unseen, and
# those that were minimized do not come back.
function Lower-Desktop { for ($n = 0; [Desk]::Raised() -and $n -lt 3; $n++) { $script:shellApp.ToggleDesktop(); Start-Sleep -Milliseconds 700 } }
function Show-Desktop {
  $script:shellApp = New-Object -ComObject Shell.Application
  Lower-Desktop; [Desk]::Remember()
  $script:shellApp.MinimizeAll()
  Start-Sleep -Milliseconds 500
  $t = [Diagnostics.Stopwatch]::StartNew()
  while (-not (Test-DesktopFront)) { if ($t.ElapsedMilliseconds -gt 4000) { throw "the desktop did not get the focus; in front: $([Desk]::FrontClass())" }
    # The first free spot: the search window of Windows can lie over the desktop, even unseen.
    foreach ($spot in @(400, 700), @(1500, 700), @(1200, 950), @(1700, 300)) { if ([Desk]::Click($spot[0], $spot[1])) { break } }
    Start-Sleep -Milliseconds 300 }   # the minimized window can keep the focus
  Start-Sleep -Milliseconds 400
}
# Deletes files from the desktop. One that was renamed just before can leave its icon there for good, so Explorer is told:
# a click on such an icon opens an error message. Files that are made within a second after this can get no icon at all.
# Windows can still be reading one that was made just now, so it is tried for five seconds.
function Remove-FromDesktop($files) { foreach ($f in $files) {
  for ($n = 1; Test-Path -LiteralPath $f; $n++) { try { Remove-Item -LiteralPath $f -Recurse -Force -ErrorAction Stop } catch { if ($n -eq 20) { throw }; Start-Sleep -Milliseconds 250 } }
  [Desk]::Gone($f) } }
# Everything that tests made there, and icons that are left of it.
function Remove-TestFiles {
  $on = [Environment]::GetFolderPath('Desktop')
  Remove-FromDesktop @(Get-ChildItem $on -Force | Where-Object Name -like 'zz NW*' | ForEach-Object FullName)
  if ('DesktopView' -as [type]) { Remove-FromDesktop @([DesktopView]::Icons() | Where-Object { $_.Path -like "$on\zz NW*" } | ForEach-Object Path) }
}
# Turns the desktop icons on for a test that drags them; Restore-Icons puts them back as they were. How they were is kept
# in a file, so that after a run that was cut off the next test or "test.ps1 -clean" can still do it.
$iconsNote = Join-Path $env:TEMP 'neatwindows-icons.txt'
Add-Type 'using System; using System.Runtime.InteropServices; public static class IconList { [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); }'
function Test-Icons { [IconList]::IsWindowVisible([DesktopView]::List()) }
function Switch-Icons($on) {
  if ((Test-Icons) -eq $on) { return }
  [DesktopView]::ToggleIcons()
  $t = [Diagnostics.Stopwatch]::StartNew(); while ((Test-Icons) -ne $on -and $t.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 100 }
  if ((Test-Icons) -ne $on) { throw 'the desktop icons could not be turned on or off' }
}
function Save-Icons {
  $old = Get-Item $iconsNote -ErrorAction Ignore
  if (-not $old -or $old.LastWriteTime -lt (Get-Date).AddHours(-12)) { Set-Content $iconsNote "$(Test-Icons)" }
}
function Show-Icons { Save-Icons; Switch-Icons $true }
function Restore-Icons { if (Test-Path $iconsNote) { Switch-Icons ((Get-Content $iconsNote) -eq 'True'); Remove-Item $iconsNote } }

function Restore-Windows { if ($script:shellApp) { Lower-Desktop; $script:shellApp.UndoMinimizeALL(); Start-Sleep -Milliseconds 400; [Desk]::Reopen(); $script:shellApp = $null } }

# ---- The opened folder: a window with the folder's name as its title. Apps in it are found by their name on screen.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
# Loads what makes old-style buttons visible, such as those on the taskbar of Windows 10. Left to the first search, that can
# fail without a message: .NET looks at who called it, and code that PowerShell made itself has no class.
[Windows.Automation.ClientSettings].GetMethod('RegisterClientSideProviders').Invoke($null, @(,[Windows.Automation.ClientSideProviderDescription[]]@()))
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
  // Every folder, widget and other small window of a program, also the ones that are hidden now.
  public static RC[] All(uint pid) {
    var all = new System.Collections.Generic.List<RC>();
    EnumWindows((h, l) => {
      uint p; GetWindowThreadProcessId(h, out p); if (p != pid || (GetWindowLong(h, -20) & 0x80) == 0) return true;
      var c = new StringBuilder(200); GetClassName(h, c, 200);
      if (c.ToString().StartsWith("HwndWrapper")) all.Add(Rect(h));
      return true; }, IntPtr.Zero);
    return all.ToArray(); }
}
"@
# The taskbar, for UI Automation, after pointing at it: one that hides itself comes up then.
function Get-Taskbar {
  $s = [Windows.Forms.Screen]::PrimaryScreen.Bounds
  [Windows.Forms.Cursor]::Position = New-Object Drawing.Point ([int]($s.Width / 2)), ($s.Bottom - 1); [Desk]::Nudge(); Start-Sleep -Milliseconds 900
  $all = [Windows.Automation.AutomationElement]
  $all::RootElement.FindFirst('Children', (New-Object Windows.Automation.PropertyCondition $all::ClassNameProperty, 'Shell_TrayWnd'))
}
# The middle of its widest empty part. A click there gives it the front, as Windows itself does when the last window is
# closed or minimized.
function Get-EmptyTaskbar {
  $bar = Get-Taskbar; $s = [Windows.Forms.Screen]::PrimaryScreen.Bounds
  $button = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty), ([Windows.Automation.ControlType]::Button)
  $r = @($bar.FindAll('Descendants', $button) | ForEach-Object { $_.Current.BoundingRectangle } | Where-Object { $_.Width -gt 0 } | Sort-Object X); $most = 0
  for ($i = 1; $i -lt $r.Count; $i++) { $gap = $r[$i].X - $r[$i - 1].Right; if ($gap -gt $most) { $most = $gap; $x = [int]($r[$i].X - $gap / 2) } }
  if ($most -lt 40) { throw 'no empty place on the taskbar' }
  @($x, ($s.Bottom - 15))
}
# A place for a test folder where the PC's own NeatWindows has none: that one shows its folders on a double-click too,
# and they would cover it. Returns config.json's x and y, and the middle of the folder's picture in pixels.
function Get-FreePlace {
  $s = Get-Scale
  $taken = @(foreach ($p in Get-Process NeatWindows -ErrorAction Ignore) { [Panel]::All($p.Id) })
  foreach ($y in 246, 396, 546, 126, 696) { foreach ($x in 768, 968, 568, 1168, 368) {
    $l = ($x - 10) * $s; $t = ($y - 10) * $s; $r = ($x + 130) * $s; $b = ($y + 130) * $s
    if (-not ($taken | Where-Object { $_.L -lt $r -and $_.R -gt $l -and $_.T -lt $b -and $_.B -gt $t })) {
      return [pscustomobject]@{ x = $x; y = $y; px = [int](($x + 46) * $s); py = [int](($y + 44) * $s) } } } }
  throw 'no free place for a test folder'
}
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

# The place on screen of an entry in one of the program's own menus, by its name.
function Find-Entry($name) {
  $mine = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty), $app.Id
  $named = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty), $name
  foreach ($w in [Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $mine)) { $e = $w.FindFirst('Descendants', $named); if ($e) { return $e.Current.BoundingRectangle } }
}

# Waits until a copy that was just started takes commands: it opens its pipe (Program.Listen) once its windows are made.
# Before that it does not see the hotkey, and a second start, such as one with --settings, can take its place.
# A folder's window can still be there for a moment, unseen: it is drawn once in advance (Tile.WarmUp).
function Wait-Started($config) {
  $md5 = [Security.Cryptography.MD5]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($config.ToLowerInvariant()))
  $name = "NeatWindows.$((Get-Process -Id $PID).SessionId).$([BitConverter]::ToString($md5).Replace('-', ''))"
  $t = [Diagnostics.Stopwatch]::StartNew()
  while (-not [Desk]::Pipe($name)) { if ($t.Elapsed.TotalSeconds -gt 30) { throw 'the program did not start' }; Start-Sleep -Milliseconds 50 }
}

# ---- A program that is started while a notification of Windows is on screen. When a window closes and Windows chooses the
# next one, the notification gets the keyboard, and then the program stays behind. Only a real one does that, not a window
# that looks like it. Both functions say why there is none, or nothing when it was sent or is on screen.
$toaster = '{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe'
function Send-Toast {
  [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] | Out-Null
  [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] | Out-Null
  $to = [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($toaster)
  if ("$($to.Setting)" -ne 'Enabled') { return "Windows shows no notifications of PowerShell here ($($to.Setting))" }
  $x = New-Object Windows.Data.Xml.Dom.XmlDocument
  $x.LoadXml("<toast duration='long'><visual><binding template='ToastGeneric'><text>NeatWindows test</text></binding></visual><audio silent='true'/></toast>")
  $to.Show((New-Object Windows.UI.Notifications.ToastNotification $x))
}
function Show-Toast {
  $why = Send-Toast; if ($why) { return $why }
  $t = [Diagnostics.Stopwatch]::StartNew(); while (-not [Desk]::Toast() -and $t.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 50 }
  if (-not [Desk]::Toast()) { Clear-Toasts; 'the notification did not come on screen' }   # one that comes later takes the front from the next checks
}
function Clear-Toasts { if ('Windows.UI.Notifications.ToastNotificationManager' -as [type]) { [Windows.UI.Notifications.ToastNotificationManager]::History.Clear($toaster) } }
# What the tests start for this: a shortcut to a program with a window. Its name is not that of an app of Windows.
function New-Numbat($folder) { $l = (New-Object -ComObject WScript.Shell).CreateShortcut("$folder\Numbat.lnk"); $l.TargetPath = "$env:SystemRoot\System32\charmap.exe"; $l.Save(); $script:notNumbat = @(Get-Process charmap -ErrorAction Ignore).Id }
function Test-NumbatFront { [Desk]::Front() -like '* of charmap*' }
function Stop-Numbat { Get-Process charmap -ErrorAction Ignore | Where-Object { $_.Id -notin $notNumbat } | Stop-Process -Force }

# ---- Windows asks for an administrator, now or in a moment. Only a person can answer, or keys from outside a virtual machine.
# There this writes the answer to a file for test.ps1, when the question has been there for 2 seconds: keys that come sooner are lost.
function Expect-Question($answer) {
  Write-Host "Answer: $answer"; $file = $env:NEATWINDOWS_ANSWERS; if (-not $file) { return }
  $code = "`$n = 0; while (-not (Get-Process consent -ErrorAction Ignore) -and `$n++ -lt 300) { Start-Sleep -Milliseconds 100 }; Start-Sleep 2; Set-Content '$file' '$answer'; while (Get-Process consent -ErrorAction Ignore) { Start-Sleep -Milliseconds 100 }; Remove-Item '$file'"
  Start-Process powershell -WindowStyle Hidden -ArgumentList "-NoProfile -EncodedCommand $([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($code)))"
}

# The settings of the test copy. It can be writing them at this moment, so this tries for a second.
function Config { foreach ($n in 1..20) { try { return Get-Content -LiteralPath $cfg -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json } catch { if ($n -eq 20) { throw }; Start-Sleep -Milliseconds 50 } } }

# Ends the test copy the normal way: a killed one leaves its tray icon behind until the mouse passes over it.
function Stop-App($p) {
  if (-not $p -or $p.HasExited) { return }
  Start-Process $exe -ArgumentList "`"$cfg`" --exit" -Wait
  if (-not $p.WaitForExit(5000)) { Stop-Process -Id $p.Id -ErrorAction SilentlyContinue }
}
