# Our own Start menu: the Windows key and the Start button open it in each look, shortcuts such as
# Win+R still work, and typing finds apps and what is in the folders. Build the test copy first. Pictures go to %TEMP%\neatwindows-start.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
. "$PSScriptRoot\desktop.ps1"
Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text;
public static class Keys2 {
  [DllImport("user32.dll")] public static extern void keybd_event(byte k, byte s, uint f, IntPtr e);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
  [StructLayout(LayoutKind.Sequential)] struct RC { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RC r);
  // The middle of the Start button: on the left on Windows 10, mostly in the middle on Windows 11.
  public static int StartX() { RC r; GetWindowRect(FindWindowEx(FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null), IntPtr.Zero, "Start", null), out r); return (r.L + r.R) / 2; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  public static string Front() { var s = new StringBuilder(100); GetWindowText(GetForegroundWindow(), s, 100); return s.ToString(); }
  public static void Down(byte k) { keybd_event(k, 0, 0, IntPtr.Zero); }
  public static void Up(byte k) { keybd_event(k, 0, 2, IntPtr.Zero); }
  public static void Tap(byte k) { Down(k); System.Threading.Thread.Sleep(40); Up(k); }
  public static void Click(int x, int y) { SetCursorPos(x, y); System.Threading.Thread.Sleep(80); mouse_event(2, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(40); mouse_event(4, 0, 0, 0, IntPtr.Zero); }
}
"@
[Keys2]::SetProcessDPIAware() | Out-Null
if (-not (Wait-Idle 5 25)) { 'SKIPPED: the PC is in use'; exit 2 }
$exe = "$PSScriptRoot\NeatWindows-test.exe"
# Not in the folder of the program: that would make these the normal settings.
$work = (New-Item -ItemType Directory -Force (Join-Path $env:TEMP 'neatwindows-start')).FullName
$screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
$failed = 0
function Wait($ms = 900) { Start-Sleep -Milliseconds $ms }
function Check($what, $open) {
  if (([Keys2]::Front() -eq 'NeatWindows Start menu') -eq $open) { "ok    $what" } else { "FAIL  $what; in front: $([Keys2]::Front())"; $script:failed++ }
}
function Shot($name) { $b = New-Object Drawing.Bitmap $screen.Width, 800; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0, $screen.Height - 800, 0, 0, $b.Size); $b.Save("$work\$name.png"); $g.Dispose(); $b.Dispose() }
# What the menu in front lists.
function Found { try { $c = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty), ([Windows.Automation.ControlType]::ListItem)
  foreach ($e in [Windows.Automation.AutomationElement]::FromHandle([Desk]::GetForegroundWindow()).FindAll('Descendants', $c)) { $e.Current.Name } } catch { } }
function Check-Started($what) {
  $why = Show-Toast; if ($why) { "SKIPPED  $what`: $why"; return }
  [Keys2]::Tap(0x5B); Wait
  if ([Keys2]::Front() -eq 'NeatWindows Start menu') { foreach ($c in 'N', 'U', 'M', 'B') { [Keys2]::Tap([byte][char]$c); Wait 100 } }
  $t = [Diagnostics.Stopwatch]::StartNew(); while (@(Found)[0] -ne 'Numbat' -and $t.ElapsedMilliseconds -lt 4000) { Wait 100 }
  if (@(Found)[0] -eq 'Numbat') { [Keys2]::Tap(13) }
  $t.Restart(); while (-not (Test-NumbatFront) -and $t.ElapsedMilliseconds -lt 5000) { Wait 60 }
  if (Test-NumbatFront) { "ok    $what" } else { "FAIL  $what; in front: $([Desk]::Front())"; $script:failed++; Shot 'numbat' }
}
Set-Content "$work\Lonely quagga.txt" 'x'; New-Numbat $work
$env:NEATWINDOWS_TEST_START = '1'
Show-Desktop
try {
  foreach ($style in 'clear', 'blur', 'glass') {
    $cfg = "$work\$style.json"
    [IO.File]::WriteAllText($cfg, (@{ hotkey=@('F24'); folders=@(@{ name='zz NW one'; x=768; y=246; apps=@("$work\Lonely quagga.txt", "$work\Numbat.lnk") }); taskbar=@{ start=$style } } | ConvertTo-Json -Depth 5))
    $app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru
    try {
      Wait 5000
      [Keys2]::Tap(0x5B); Wait 4000; Check "$style`: the Windows key opens it" $true; Shot $style
      if ([Keys2]::Front() -ne 'NeatWindows Start menu') { throw 'the menu does not have the keyboard: typing would go to another window' }
      foreach ($c in 'Q', 'U', 'A', 'G') { [Keys2]::Tap([byte][char]$c); Wait 100 }
      $t = [Diagnostics.Stopwatch]::StartNew(); while (@(Found)[0] -ne 'Lonely quagga.txt' -and $t.ElapsedMilliseconds -lt 4000) { Wait 100 }
      if (@(Found)[0] -eq 'Lonely quagga.txt') { "ok    $style`: typing finds a file in a folder" } else { "FAIL  $style`: typing finds a file in a folder; found: $((Found) -join ', ')"; $failed++ }
      Shot "$style-search"
      if ($style -eq 'clear') {   # the same in each look
        foreach ($e in [Windows.Automation.AutomationElement]::FromHandle([Desk]::GetForegroundWindow()).FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty), 'Lonely quagga.txt'))) { $r = $e.Current.BoundingRectangle }
        [Keys2]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null; Wait 80; [Keys2]::mouse_event(8, 0, 0, 0, [IntPtr]::Zero); Wait 40; [Keys2]::mouse_event(16, 0, 0, 0, [IntPtr]::Zero); Wait 1000
        if (Find-Entry 'Open file location') { Check "$style`: a right-click on it opens its menu, and ours stays" $true } else { "FAIL  $style`: a right-click on it opens its menu"; $failed++ }
        Shot "$style-row-menu"; [Keys2]::Tap(0x1B); Wait 400
      }
      [Keys2]::Tap(0x1B); Wait 300; Check "$style`: Esc first clears the search" $true
      [Keys2]::Tap(0x1B); Wait; Check "$style`: Esc again closes it" $false
      [Keys2]::SetCursorPos([Keys2]::StartX(), $screen.Height - 1) | Out-Null; Wait 1200   # a hidden taskbar comes up
      [Keys2]::Click([Keys2]::StartX(), $screen.Height - 20); Wait 1200; Check "$style`: the Start button opens it" $true
      [Keys2]::Click([Keys2]::StartX(), $screen.Height - 20); Wait; Check "$style`: and closes it" $false
      [Keys2]::Down(0x5B); [Keys2]::Tap(0x52); [Keys2]::Up(0x5B); Wait; Check "$style`: Win+R is left to Windows" $false; [Keys2]::Tap(0x1B); Wait
      [Keys2]::Tap(0x5B); Wait; [Keys2]::Tap(0x5B); Wait; Check "$style`: a second tap closes it" $false
      if ($style -eq 'clear') { Check-Started "$style`: what is started comes to the front, also while a notification is on screen" }   # the same in each look
    } finally { Clear-Toasts; Stop-Numbat; Stop-App $app; $app.WaitForExit(3000) | Out-Null }
    if (Test-Path "$cfg.errors.log") { "FAIL  errors logged"; Get-Content "$cfg.errors.log" -TotalCount 8; $failed++ }
  }
} finally { $env:NEATWINDOWS_TEST_START = $null; Restore-Windows }
"$failed failed; pictures in $work"
if ($failed) { exit 1 }
