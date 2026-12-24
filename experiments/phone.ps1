# Drives the phone-style folder view with the real mouse. Uses its own config and dummy files named "zz NW".
$ErrorActionPreference = 'Stop'; $clock = [Diagnostics.Stopwatch]::StartNew()
Add-Type -Path "$PSScriptRoot\..\DesktopView.cs"
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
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
  public static int Windows(uint pid) { int n = 0; EnumWindows((h,l) => { uint p; GetWindowThreadProcessId(h, out p); if (p==pid && IsWindowVisible(h)) n++; return true; }, IntPtr.Zero); return n; }
  [StructLayout(LayoutKind.Sequential)] struct LII { public uint size, time; }
  [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LII i);
  public static double Idle() { var i = new LII { size = 8 }; GetLastInputInfo(ref i); return unchecked((uint)Environment.TickCount - i.time) / 1000.0; }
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
if (Get-ChildItem $desk -Force | Where-Object Name -like 'zz NW*') { throw 'leftover zz NW files on the desktop' }
$script:failed = 0
function WaitFor($test) { $t = [Diagnostics.Stopwatch]::StartNew(); do { try { $ok = & $test } catch { $ok = $false }; if (-not $ok) { Start-Sleep -Milliseconds 80 } } while (-not $ok -and $t.ElapsedMilliseconds -lt 6000); [bool]$ok }
function Check($what, $test) { $ok = WaitFor $test; if (-not $ok) { $script:failed++ }; "{0}  {1}" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what }
function Config { Get-Content $cfg -Raw | ConvertFrom-Json }
function Apps { @((Config).folders[0].apps | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) }) }
function Hidden($p) { [bool]((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::Hidden) }
function IconAt($p) { $q = New-Object DesktopView+POINT; if ([DesktopView]::FindOnScreen($p, [ref]$q)) { $q } }
function IsOpen { [In]::Windows($app.Id) -gt 0 }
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
function Drag($a, $b) { To $a; Down; foreach ($n in 1..12) { To @([int]($a[0]+($b[0]-$a[0])*$n/12), [int]($a[1]+($b[1]-$a[1])*$n/12)) }; Start-Sleep -Milliseconds 150; Up }
function Open { To $home0; Start-Process $exe -ArgumentList "`"$cfg`" --folder $($script:id)" -Wait; WaitFor { IsOpen } | Out-Null; Start-Sleep -Milliseconds 500; if ([In]::Front() -ne $app.Id) { Click $gap }; if (-not (WaitFor { (IsOpen) -and [In]::Front() -eq $app.Id })) { throw "view did not open: open=$(IsOpen) front=$((Get-Process -Id ([In]::Front())).ProcessName)" }; Start-Sleep -Milliseconds 600 }
function Shot($n) { $b = New-Object Drawing.Bitmap $s.Width, $s.Height; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen($s.Location, [Drawing.Point]::Empty, $s.Size); $r = New-Object Drawing.Rectangle ([int]($s.Width/2-420)), ([int]($s.Height/2-330)), 840, 660; $c = $b.Clone($r, $b.PixelFormat); $c.Save("$work\$n.png"); $g.Dispose(); $b.Dispose(); $c.Dispose() }

# Where things are in the view (100 % scaling).
$s = [Windows.Forms.Screen]::PrimaryScreen.Bounds
$home0 = @(($s.X + 500), ($s.Y + 400))
$left = $s.X + ($s.Width - 394) / 2; $top = $s.Y + ($s.Height - 530) / 2
function Cell($i) { @([int]($left + 23 + ($i % 3) * 116 + 58), [int]($top + 83 + [math]::Floor($i / 3) * 122 + 46)) }
function Badge($i) { $c = Cell $i; @(($c[0] - 34), ($c[1] - 34)) }
$titleAt = @([int]($left + 60), [int]($top + 23)); $gap = @([int]($left + 10), [int]($top + 270))   # the edge of the panel: does nothing but focus
$away = @([int]($left - 250), [int]($top + 250))

$a = "$desk\zz NW a.lnk"; $b = "$desk\zz NW b.lnk"
$sh = New-Object -ComObject WScript.Shell
foreach ($p in $a, $b) { $l = $sh.CreateShortcut($p); $l.TargetPath = "$env:WINDIR\System32\charmap.exe"; $l.Save() }
$sys = "$env:WINDIR\System32"
$apps = 'notepad','calc','mspaint','charmap','cmd','Taskmgr','write','control','osk','magnify' | ForEach-Object { "$sys\$_.exe" }
[IO.File]::WriteAllText($cfg, (@{ hotkey=@('F24'); holdMs=300; visibleSeconds=30; realIcons=$true; folders=@(@{ name='zz NW box'; apps=$apps }) } | ConvertTo-Json -Depth 5))
$app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru
try {
  Check 'starts' { (Config).folders[0].id }
  $script:id = (Config).folders[0].id
  Start-Process $exe -ArgumentList "`"$cfg`" --folder $id `"$a`" `"$b`"" -Wait
  Check 'files added and hidden' { (Apps).Count -eq 12 -and (Hidden $a) -and (Hidden $b) }
  Check 'folder icon on desktop' { IconAt "$desk\zz NW box.lnk" }

  Open; Shot 'page1'
  [In]::mouse_event(0x800,0,0,-120,[IntPtr]::Zero); Start-Sleep -Milliseconds 500; Shot 'page2'
  Drag (Cell 0) @(((Cell 0)[0] + 150), (Cell 0)[1]); Start-Sleep -Milliseconds 400    # swipe back

  To (Cell 0); Down; Start-Sleep -Milliseconds 700; Up; Start-Sleep -Milliseconds 300; Shot 'edit'
  Check 'holding an app does not launch it' { IsOpen }
  Drag (Cell 0) (Cell 2)
  Check 'dragging reorders' { ((Apps)[0..3] -join ',') -eq 'calc,mspaint,notepad,charmap' }
  Click (Badge 1)
  Check 'badge removes' { (Apps) -notcontains 'mspaint' -and (Apps).Count -eq 11 }

  # Drag to the right edge to reach page 2, then bring that app back: a page flip while dragging.
  $edge = @([int]($left + 394 - 20), [int]($top + 250))
  To (Cell 0); Down; To @(((Cell 0)[0] + 20), (Cell 0)[1]); To $edge; Start-Sleep -Milliseconds 1000; To (Cell 1); Start-Sleep -Milliseconds 200; Up
  Check 'dragging to the edge moves to the next page' { [array]::IndexOf((Apps), 'calc') -ge 9 }

  # a and b are on page 2 now; drag one of them out onto the desktop.
  $n = [array]::IndexOf((Apps), 'zz NW b') - 9
  Drag (Cell $n) $away
  Check 'dragged out: gone from folder, visible' { (Apps) -notcontains 'zz NW b' -and -not (Hidden $b) }
  Check 'dragged out: lands where it was dropped' { $q = IconAt $b; [math]::Abs($q.x + 24 - $away[0]) -lt 80 -and [math]::Abs($q.y + 24 - $away[1]) -lt 80 }
  SendText '{ESC}'; Start-Sleep -Milliseconds 200; Check 'Esc ends edit mode first' { IsOpen }
  SendText '{ESC}'; Check 'Esc again closes' { -not (IsOpen) }

  $was = IconAt "$desk\zz NW box.lnk"
  Open; $old = 'zz NW box'
  foreach ($name in 'zz NW one', 'zz NW two', 'zz NW three', 'zz NW new name') {
    Click $titleAt; Start-Sleep -Milliseconds 200; SendText "$name{ENTER}"
    Check "rename to '$name'" { (Config).folders[0].name -eq $name -and (Test-Path "$desk\$name.lnk") -and -not (Test-Path "$desk\$old.lnk") }
    Start-Sleep -Milliseconds 2500   # Explorer can still move it after a while
    $q = IconAt "$desk\$name.lnk"
    Check "  icon keeps its place ($($was.x),$($was.y) / $($q.x),$($q.y))" { $q.x -eq $was.x -and $q.y -eq $was.y }
    $old = $name
  }
  Click $away; Check 'clicking outside closes' { -not (IsOpen) }

  $before = @(Get-Process charmap -ErrorAction SilentlyContinue | ForEach-Object Id)
  Open; Click (Cell ([array]::IndexOf((Apps), 'charmap')))
  Check 'clicking launches' { @(Get-Process charmap | Where-Object { $before -notcontains $_.Id }).Count -eq 1 }
  Get-Process charmap | Where-Object { $before -notcontains $_.Id } | Stop-Process
  Check 'and closes the folder' { -not (IsOpen) }

  # New folder from a desktop icon, then empty it.
  $spot = IconAt $b
  To $home0; Start-Process $exe -ArgumentList "`"$cfg`" --new `"$b`"" -Wait
  Check 'new folder made from an icon' { (Config).folders.Count -eq 2 -and (Hidden $b) }
  $f = (Config).folders[1]; "      suggested name: $($f.name)"
  Check 'new folder takes the icon''s place' { $q = IconAt $f.shortcut; [math]::Abs($q.x - $spot.x) -lt 80 -and [math]::Abs($q.y - $spot.y) -lt 80 }
  Check 'and opens' { IsOpen }; Start-Sleep -Milliseconds 600
  To (Cell 0); Down; Start-Sleep -Milliseconds 700; Up; Click (Badge 0)
  Check 'folder disappears with its last app' { (Config).folders.Count -eq 1 -and -not (Test-Path -LiteralPath $f.shortcut) -and -not (Hidden $b) -and -not (IsOpen) }
  Open; To $titleAt; [In]::mouse_event(8,0,0,0,[IntPtr]::Zero); [In]::mouse_event(16,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 500; Shot 'menu'
  Key 0x26; Key 0x26 $true; Start-Sleep -Milliseconds 100; SendText '{ENTER}'      # Up: the last item
  Check 'removing a folder brings its hidden icons back' { (Config).folders.Count -eq 0 -and -not (Hidden $a) -and -not (Test-Path "$desk\zz NW new name.lnk") }
  Check 'no errors logged' { -not (Test-Path "$cfg.errors.log") }
} finally {
  [In]::mouse_event(4,0,0,0,[IntPtr]::Zero)
  if (Test-Path "$cfg.errors.log") { Get-Content "$cfg.errors.log" -TotalCount 20 }
  if ($f -and (Test-Path -LiteralPath $f.shortcut)) { Remove-Item -LiteralPath $f.shortcut -Force }
  Stop-Process -Id $app.Id -ErrorAction SilentlyContinue
  Get-ChildItem $desk -Force | Where-Object Name -like 'zz NW*' | Remove-Item -Force
}
"$($script:failed) failed, $([int]$clock.Elapsed.TotalSeconds) s"
