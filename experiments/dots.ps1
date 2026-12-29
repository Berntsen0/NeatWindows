# The dots for Claude Code and Codex: a turn that finished, a question, its answer, going to the editor, a click.
# Codex is a pretend one: this script writes its logs, in %TEMP%\neatwindows-dots. Claude Code's signals have one fixed
# place (%LOCALAPPDATA%\NeatWindows\agents), so that part is skipped where a real one has left some.
param([string]$exe = "$PSScriptRoot\NeatWindows-test.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
. "$PSScriptRoot\desktop.ps1"
Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text;
public static class In {
  delegate bool P(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RC { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RC r);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  public static RC Rect(IntPtr h) { RC r; GetWindowRect(h, out r); return r; }
  // The window with the dots of a program, if it shows any.
  public static IntPtr Dots(uint pid) { IntPtr found = IntPtr.Zero; EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); var s = new StringBuilder(80); GetWindowText(h, s, 80); if (p == pid && IsWindowVisible(h) && s.ToString() == "NeatWindows notifications") found = h; return true; }, IntPtr.Zero); return found; }
  [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);
  public static void Restore(IntPtr h) { if (IsIconic(h)) ShowWindow(h, 9); }
  public static void To(int x, int y) { SetCursorPos(x, y); }
  public static void Click(int x, int y) { SetCursorPos(x, y); System.Threading.Thread.Sleep(80); mouse_event(2, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(40); mouse_event(4, 0, 0, 0, IntPtr.Zero); }
}
"@
[In]::SetProcessDPIAware() | Out-Null
if (-not (Wait-Idle 6 50)) { 'SKIPPED: the PC is in use'; exit 2 }
$script:failed = 0
# What the dots say, such as "Co blue": the letters in them and the colours that are there. Nothing if there are none.
function Dots {
  $h = [In]::Dots($app.Id); if ($h -eq [IntPtr]::Zero) { return '' }
  $c = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ClassNameProperty), 'TextBlock'
  $says = @([Windows.Automation.AutomationElement]::FromHandle($h).FindAll('Descendants', $c) | ForEach-Object { $_.Current.Name })
  $r = [In]::Rect($h); $b = New-Object Drawing.Bitmap ([Math]::Max(1, $r.R - $r.L)), ([Math]::Max(1, $r.B - $r.T)); $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen($r.L, $r.T, 0, 0, $b.Size); $g.Dispose()
  $blue = $amber = 0
  for ($x = 0; $x -lt $b.Width; $x += 2) { for ($y = 0; $y -lt $b.Height; $y += 2) { $p = $b.GetPixel($x, $y)
    if ([Math]::Abs($p.R - 62) + [Math]::Abs($p.G - 140) + [Math]::Abs($p.B - 250) -lt 30) { $blue++ }; if ([Math]::Abs($p.R - 245) + [Math]::Abs($p.G - 166) + [Math]::Abs($p.B - 35) -lt 30) { $amber++ } } }
  $b.Dispose(); (@($says) + @(if ($blue -gt 9) { 'blue' }) + @(if ($amber -gt 9) { 'amber' })) -join ' '
}
# The dots become this within so many milliseconds.
function Check($what, $wanted, $ms) {
  $t = [Diagnostics.Stopwatch]::StartNew(); while (($is = Dots) -ne $wanted -and $t.ElapsedMilliseconds -lt $ms) { Start-Sleep -Milliseconds 50 }
  $ok = $is -eq $wanted; if (-not $ok) { $script:failed++; $what += "  [shown: '$is', wanted: '$wanted', in front: $([Desk]::Front())]" }
  '{0}  {1}  ({2} ms)' -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what, $t.ElapsedMilliseconds }
# For what must not change: looks once, after the time in which it would have.
function Still($what, $wanted, $ms) { Start-Sleep -Milliseconds $ms; Check $what $wanted 0 }

$work = Join-Path $env:TEMP 'neatwindows-dots'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$sessions = (New-Item -ItemType Directory "$work\codex\sessions\2026\01\01").FullName; $work = (Get-Item $work).FullName; $cfg = "$work\config.json"
function Line($type, $payload) { (@{ timestamp = '2026-01-01T00:00:00Z'; type = $type; payload = $payload } | ConvertTo-Json -Compress -Depth 5) + "`n" }
function Log($name, $lines) { [IO.File]::AppendAllText("$sessions\$name.jsonl", $lines -join '') }
function Session($from) { Line 'session_meta' @{ id = 'x'; cwd = 'C:\work\Quagga'; thread_source = $from } }
$begins = Line 'event_msg' @{ type = 'task_started' }; $finishes = Line 'event_msg' @{ type = 'task_complete' }
$asks = Line 'response_item' @{ type = 'function_call'; name = 'request_user_input' }; $answer = Line 'event_msg' @{ type = 'user_message' }
Log 'old' (Session 'user'), $begins, $finishes
# A program with the name of an editor. A copy of one of Windows' own does not do: without its file with texts it ends at once.
Add-Type -OutputType WindowsApplication -OutputAssembly "$work\Cursor.exe" -ReferencedAssemblies System.Windows.Forms, System.Drawing -TypeDefinition @"
using System.Drawing; using System.Windows.Forms;
static class Editor { [System.STAThread] static void Main() { Application.Run(new Form { Text = "Pretend editor", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(500, 300, 500, 300) }); } }
"@
$editor = $null
function To-Editor { if (-not $script:editor) { $script:editor = Start-Process "$work\Cursor.exe" -PassThru }
  $t = [Diagnostics.Stopwatch]::StartNew(); $clicks = 0; while ([Desk]::Front() -notlike '* of Cursor*') {
    $script:editor.Refresh(); $h = $script:editor.MainWindowHandle
    if ($script:editor.HasExited -or $t.ElapsedMilliseconds -gt 12000) {
      $r = [In]::Rect($h); $s = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $b = New-Object Drawing.Bitmap $s.Width, $s.Height; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0, 0, 0, 0, $b.Size); $b.Save("$work\no-editor.png")
      throw "the pretend editor did not come to the front (ended: $($script:editor.HasExited), window: $h at $($r.L),$($r.T), clicks: $clicks, picture: $work\no-editor.png); there is: $([Desk]::Front())" }
    if ($h -ne 0) { $clicks++; [In]::Restore($h); Start-Sleep -Milliseconds 300; $r = [In]::Rect($h); [In]::Click($r.L + 120, $r.T + 12) }   # its title bar
    Start-Sleep -Milliseconds 300 } }
$signals = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'NeatWindows\agents'; $claude = -not (Test-Path "$signals\claude-*.txt")
# What Claude Code does at such a moment: it runs this command and gives it a description.
function Hook($what, $tool) {
  $i = New-Object Diagnostics.ProcessStartInfo $exe, '--agent claude'; $i.UseShellExecute = $false; $i.RedirectStandardInput = $true; $p = [Diagnostics.Process]::Start($i)
  $p.StandardInput.Write((@{ session_id = 'zz-test'; hook_event_name = $what; cwd = 'C:\work\Zebra'; tool_name = "$tool" } | ConvertTo-Json -Compress)); $p.StandardInput.Close(); $p.WaitForExit(10000) | Out-Null }

[IO.File]::WriteAllText($cfg, (@{ hotkey = @('F24'); folders = @(); notifications = @{ on = $true; claude = $claude; codex = $true; others = $false; hideBanners = $false; sound = $false } } | ConvertTo-Json -Depth 5))
$app = $null; $homeWas = $env:CODEX_HOME
try {
  Show-Desktop; [In]::To(300, 700)
  $env:CODEX_HOME = "$work\codex"; $app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru; $env:CODEX_HOME = $homeWas; Wait-Started $cfg
  Still 'what finished before the start is not shown' '' 2500
  Log 'old' $begins, $finishes; Check 'Codex finishes: a blue dot' 'Co blue' 12000
  Log 'old' $begins; Check '... which goes when it works again' '' 2500
  Log 'old' $finishes; Check '... and comes back soon, as this session is in use now' 'Co blue' 2500
  To-Editor; Check 'going to the editor takes it away' '' 2500
  Show-Desktop
  Log 'helper' (Session 'subagent'), $begins, $finishes; Log 'new' (Session 'user'), $begins, $asks
  Check 'a question in a new session: an amber dot, and none for the helper of an agent' 'Co amber' 13000
  To-Editor; Still 'going to the editor leaves the question' 'Co amber' 1800
  Log 'new' $answer; Check 'the answer takes it away' '' 2500
  Show-Desktop
  Log 'new' $finishes; Log 'old' $begins, $finishes; Check 'two that finished are one dot with a number' 'Co2 blue' 2500
  $h = [In]::Dots($app.Id); if ($h -eq [IntPtr]::Zero) { throw 'there is no dot to click' }
  $r = [In]::Rect($h); [In]::Click([int](($r.L + $r.R) / 2), [int](($r.T + $r.B) / 2)); Check 'a click takes them away' '' 1500
  $t = [Diagnostics.Stopwatch]::StartNew(); while ((Test-DesktopFront) -and $t.ElapsedMilliseconds -lt 2000) { Start-Sleep -Milliseconds 50 }
  if (Test-DesktopFront) { $script:failed++; "FAIL  ... and opens the editor, which was minimized; in front: $([Desk]::Front())" } else { 'ok    ... and opens the editor, which was minimized' }
  if ($claude) {
    Show-Desktop
    Hook 'Stop'; Check 'Claude Code finishes: a blue dot' 'C blue' 2500
    Hook 'UserPromptSubmit'; Check '... which goes with the next prompt' '' 2500
    Hook 'PermissionRequest' 'Bash'; Check 'it asks for permission: an amber dot' 'C amber' 2500
    Hook 'PostToolUse' 'Read'; Still '... which stays when another tool ends' 'C amber' 1800
    Hook 'PostToolUse' 'Bash'; Check '... and goes when that one ran' '' 2500
  } else { 'note  Claude Code has left signals on this PC, so its dots were not tested' }
  '{0}  no errors logged' -f $(if (Test-Path "$cfg.errors.log") { $script:failed++; 'FAIL' } else { 'ok  ' })
} finally {
  $env:CODEX_HOME = $homeWas
  Stop-App $app; if ($editor) { Stop-Process -Id $editor.Id -Force -ErrorAction Ignore }
  if ($claude) { Remove-Item "$signals\claude-zz-test.txt" -ErrorAction Ignore }
  Restore-Windows
  if (Test-Path "$cfg.errors.log") { Get-Content "$cfg.errors.log" -TotalCount 10 }
  "failed: $script:failed"
}
exit [int]($script:failed -gt 0)
