# Folders stay on the desktop, beneath every app, and react only while the desktop is in use.
# Also tests the Windows right-click menu. Uses the real mouse, its own config and files named "zz NW".
param([ValidateSet('layer', 'menu')]$part = 'layer')   # run both, one after the other: they share the mouse
$ErrorActionPreference = 'Stop'; $clock = [Diagnostics.Stopwatch]::StartNew()
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
. "$PSScriptRoot\desktop.ps1"
Add-Type @"
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text;
public static class In {
  delegate bool P(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct PT { public int x, y; }
  [StructLayout(LayoutKind.Sequential)] public struct RC { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PT p);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RC r);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr m);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetMenuString(IntPtr m, uint i, StringBuilder s, int n, uint f);
  [DllImport("user32.dll")] static extern bool GetMenuItemRect(IntPtr h, IntPtr m, uint i, out RC r);
  [DllImport("user32.dll")] static extern IntPtr GetSubMenu(IntPtr m, int i);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte s, uint f, IntPtr e);
  public static uint Pid(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return p; }
  public static uint At(int x, int y) { return Pid(WindowFromPoint(new PT { x=x, y=y })); }
  static string Class(IntPtr h) { var s = new StringBuilder(64); GetClassName(h, s, 64); return s.ToString(); }
  public static List<IntPtr> Of(uint pid) { var l = new List<IntPtr>(); EnumWindows((h, x) => { if (Pid(h) == pid && IsWindowVisible(h)) l.Add(h); return true; }, IntPtr.Zero); return l; }
  public static string Title(IntPtr h) { var s = new StringBuilder(200); GetWindowText(h, s, 200); return s.ToString(); }
  public static bool Dialog(uint pid) { return Of(pid).Exists(h => Class(h) == "#32770"); }
  public static IntPtr[] Menus(uint pid) { return Of(pid).FindAll(h => Class(h) == "#32768").ToArray(); }
  static IntPtr Handle(IntPtr w) { return SendMessage(w, 0x1E1, IntPtr.Zero, IntPtr.Zero); }
  public static string[] Items(IntPtr w) { var m = Handle(w); var l = new List<string>(); for (int i = 0; i < GetMenuItemCount(m); i++) { var s = new StringBuilder(200); GetMenuString(m, (uint)i, s, 200, 0x400); l.Add((GetSubMenu(m, i) != IntPtr.Zero ? "> " : "") + s.ToString().Replace("&", "")); } return l.ToArray(); }
  public static int[] Middle(IntPtr w, int i) { RC r; GetMenuItemRect(IntPtr.Zero, Handle(w), (uint)i, out r); return new[] { (r.L + r.R) / 2, (r.T + r.B) / 2 }; }
}
"@
[In]::SetProcessDPIAware() | Out-Null
if (-not (Wait-Idle 6 50)) { 'SKIPPED: the PC is in use'; exit 2 }
$exe = "$PSScriptRoot\NeatWindows-test.exe"; $work = Join-Path $env:TEMP 'neatwindows-layer'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$work = (New-Item -ItemType Directory $work).FullName; $cfg = "$work\config.json"
$desk = [Environment]::GetFolderPath('Desktop')
if (Get-ChildItem $desk -Force | Where-Object Name -like 'zz NW*') { throw 'leftover zz NW files on the desktop' }
$script:failed = 0
function WaitFor($test, $ms = 5000) { $t = [Diagnostics.Stopwatch]::StartNew(); do { try { $ok = & $test } catch { $ok = $false }; if (-not $ok) { Start-Sleep -Milliseconds 60 } } while (-not $ok -and $t.ElapsedMilliseconds -lt $ms); [bool]$ok }
function Check($what, $test) { $ok = WaitFor $test; if (-not $ok) { $script:failed++ }; "{0}  {1}" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what }
function Name($id) { (Get-Process -Id $id).ProcessName }
function Front { [In]::Pid([Desk]::GetForegroundWindow()) }
function To($p) { [In]::SetCursorPos($p[0], $p[1]) | Out-Null; Start-Sleep -Milliseconds 60 }
# Clicks only if the expected process is under the pointer.
function Click($p, $who, $down = 2, $up = 4) { To $p; $is = [In]::At($p[0], $p[1]); if ($is -ne $who) { throw "not clicking at $p`: $(Name $is) is there" }; [In]::mouse_event($down,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 40; [In]::mouse_event($up,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 60 }
function Key($vk) { [In]::keybd_event($vk,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 80; [In]::keybd_event($vk,0,2,[IntPtr]::Zero); Start-Sleep -Milliseconds 80 }
function Shown { [In]::Of($app.Id).Count }
function First { foreach ($n in 'zz NW doc.txt', 'q.txt', 'outside.txt') { try { return Get-App $n } catch { } }; throw 'no app in the panel' }
function Gone { WaitFor { (Shown) -eq 0 } | Out-Null }
function OpenMenu($p) { Click $p $app.Id 8 16; WaitFor { [In]::Menus($app.Id).Count -eq 1 } | Out-Null; Start-Sleep -Milliseconds 200; $script:menu = [In]::Menus($app.Id)[0]; $script:items = [In]::Items($script:menu) }
# Colours of the wallpaper beside the folder, in a strip without icons or windows.
function Wall { $b = New-Object Drawing.Bitmap 180, 160; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(500, 560, 0, 0, $b.Size); $g.Dispose(); for ($x = 0; $x -lt 180; $x += 6) { for ($y = 0; $y -lt 160; $y += 6) { $b.GetPixel($x, $y).ToArgb() } }; $b.Dispose() }
function Shot($n) { $b = New-Object Drawing.Bitmap 1400, 1000; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(580, 220, 0, 0, $b.Size); $b.Save("$work\$n.png"); $g.Dispose(); $b.Dispose() }

$doc = "$desk\zz NW doc.txt"; $outside = "$work\outside.txt"; 'x' | Set-Content $doc; 'x' | Set-Content $outside
[IO.File]::WriteAllText($cfg, (@{ hotkey=@('F24'); holdMs=0; visibleSeconds=1; realIcons=$false; folders=@(@{ name='zz NW box'; x=700; y=500; apps=@($doc, $outside) }) } | ConvertTo-Json -Depth 5))
# An ordinary window that covers the right half of the folder icon.
$form = "Add-Type -AssemblyName System.Windows.Forms; `$f = New-Object Windows.Forms.Form; `$f.Text = 'zz NW window'; `$f.StartPosition = 'Manual'; `$f.SetBounds(750, 450, 420, 420); [Windows.Forms.Application]::Run(`$f)"
$free = @(720, 540); $covered = @(775, 540); $inForm = @(1000, 700)
$app = $other = $null
try {
  Show-Desktop
  $app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru; Start-Sleep -Milliseconds 1500; Gone
  if ($part -eq 'layer') {
  $other = Start-Process powershell -NoNewWindow -PassThru -ArgumentList '-NoProfile', '-EncodedCommand', ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($form)))
  if (-not (WaitFor { [In]::At($inForm[0], $inForm[1]) -eq $other.Id } 9000)) { throw 'the test window did not appear' }

  Click $inForm $other.Id
  Check 'an app is in front' { (Front) -eq $other.Id }
  [In]::keybd_event(0x87,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 400; $n = Shown
  Check 'hotkey in an app does nothing' { $n -eq 0 }
  $desktop = [In]::At(400, 700); Click @(400, 700) $desktop; Start-Sleep -Milliseconds 300; $n = Shown; [In]::keybd_event(0x87,0,2,[IntPtr]::Zero)
  Check 'nor when the desktop is clicked with the keys still down' { $n -eq 0 }
  Start-Sleep -Milliseconds 100; Check 'the desktop is in front' { Test-DesktopFront }

  Key 0x87
  Check 'hotkey at the desktop shows the folder' { [In]::At($free[0], $free[1]) -eq $app.Id }
  Check 'beneath the window' { [In]::At($covered[0], $covered[1]) -eq $other.Id }
  Click $free $app.Id; Start-Sleep -Milliseconds 300
  Check 'still beneath it after a click on the folder' { (Front) -eq $app.Id -and [In]::At($covered[0], $covered[1]) -eq $other.Id }
  Shot 'folder'
  To @(400, 700); Gone
  Check 'focus goes to the desktop when folders hide' { Test-DesktopFront }

  Key 0x87; Click $free $app.Id; Click $free $app.Id
  Check 'double-click opens the folder' { [bool](Get-Panel) }; Start-Sleep -Milliseconds 600
  $r = Get-PanelRect; $y = [int](($r.T + $r.B) / 2)
  Check 'the opened folder is beneath the window' { $r.L -lt 1100 -and $r.R -gt 1200 -and [In]::At(1000, $y) -eq $other.Id -and [In]::At($r.R - 30, $y) -eq $app.Id }
  if (Get-Process lightpaper -ErrorAction SilentlyContinue) {
    $one = Wall; Start-Sleep -Milliseconds 700; $two = Wall
    Check 'the wallpaper keeps moving around it' { @(0..($one.Count - 1) | Where-Object { $one[$_] -ne $two[$_] }).Count -gt 5 }
  }
  Shot 'view'
  Key 27; Check 'Esc closes it, desktop in front' { -not [bool](Get-Panel) -and (Test-DesktopFront) }
  Gone; Key 0x87; Check 'hotkey works again' { (Shown) -gt 0 }
  Click $free $app.Id; Click $free $app.Id; WaitFor { [bool](Get-Panel) } | Out-Null; Start-Sleep -Milliseconds 500
  Click $inForm $other.Id; Check 'a click on the window closes the opened folder' { -not [bool](Get-Panel) -and (Front) -eq $other.Id }
  Gone
  # Win+D
  [In]::keybd_event(0x5B,0,0,[IntPtr]::Zero); Key 0x44; [In]::keybd_event(0x5B,0,2,[IntPtr]::Zero); Start-Sleep -Milliseconds 700
  Key 0x87; Check 'hotkey works after Win+D' { [In]::At($free[0], $free[1]) -eq $app.Id }
  }
  else {

  # The Windows menu
  Click @(400, 700) ([In]::At(400, 700)); Key 0x87; Click $free $app.Id; Click $free $app.Id; WaitFor { [bool](Get-Panel) } | Out-Null; Start-Sleep -Milliseconds 700
  OpenMenu (First); $mine = $items; "      desktop file: $($mine -join ' | ')"
  Check 'full menu for a desktop file' { $mine.Count -gt 10 }
  $filled = $subs = 0; $last = 0
  for ($i = 0; $i -lt $mine.Count; $i++) {
    if ($mine[$i] -notlike '> *') { continue }
    $subs++; To ([In]::Middle($menu, $i))
    # The submenu of the entry before stays up for a moment, so wait for another one beside this entry.
    $ok = WaitFor { $script:sub = @([In]::Menus($app.Id) | Where-Object { $_ -ne $menu })[0]; $script:text = [In]::Items($sub) -join ' | '; $sub -and $text -and $text -ne $last } 4000
    if ($ok) { $filled++; $last = $text; "      $($mine[$i]): $text" } else { "      $($mine[$i]): NOTHING NEW" }
  }
  Shot 'menu'
  Check "submenus are filled ($filled of $subs)" { $subs -ge 3 -and $filled -eq $subs }
  Key 27; Key 27; WaitFor { [In]::Menus($app.Id).Count -eq 0 } | Out-Null
  Check 'the folder stays open when the menu is dismissed' { [bool](Get-Panel) }
  OpenMenu (Get-App 'outside.txt'); $theirs = $items; "      file elsewhere: $($theirs -join ' | ')"
  "      left out: $(@($mine | Where-Object { $_ -and $theirs -notcontains $_ }) -join ', ')"
  Check 'delete, rename and cut left out for it' { @($mine | Where-Object { $_ -and $theirs -notcontains $_ }).Count -ge 3 }
  Key 27; WaitFor { [In]::Menus($app.Id).Count -eq 0 } | Out-Null

  # Rename and Delete from the menu, on the desktop dummy. Found by position: the last three entries are Rename, a line, Properties.
  function Config { Get-Content $cfg -Raw | ConvertFrom-Json }
  OpenMenu (First); Click ([In]::Middle($menu, $items.Count - 3)) $app.Id; Start-Sleep -Milliseconds 400
  Key 0x51; Key 13
  Check 'Rename in the menu renames the file and keeps it filed' { -not (Test-Path $doc) -and @((Config).folders[0].apps | Where-Object { $_ -like "$desk\q*" }).Count -eq 1 }
  $q = @((Config).folders[0].apps | Where-Object { $_ -like "$desk\q*" })[0]
  if ($q -and (Get-Content -LiteralPath $q) -eq 'x') {
    $bin = "$($desk.Substring(0,3))`$Recycle.Bin\$([Security.Principal.WindowsIdentity]::GetCurrent().User.Value)"
    $before = @(Get-ChildItem -LiteralPath $bin -Force | ForEach-Object Name); Start-Sleep -Milliseconds 300
    OpenMenu (First); Click ([In]::Middle($menu, $items.Count - 4)) $app.Id
    Check 'Delete in the menu deletes it and takes it out' { -not (Test-Path -LiteralPath $q) -and @((Config).folders[0].apps).Count -eq 1 -and @((Config).hidden).Count -eq 0 }
    $new = @(Get-ChildItem -LiteralPath $bin -Force | Where-Object { $before -notcontains $_.Name })
    Check 'it went to the Recycle Bin' { @($new | Where-Object Name -like '$R*').Count -eq 1 }
    $new | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }
  }
  Start-Sleep -Milliseconds 400; OpenMenu (First)
  # Properties is the last entry.
  Click ([In]::Middle($menu, $items.Count - 1)) $app.Id
  Check 'Properties opens' { [In]::Dialog($app.Id) }; Start-Sleep -Milliseconds 500
  Check 'in front, and the folder closed' { -not [bool](Get-Panel) -and [In]::Title([Desk]::GetForegroundWindow()) -like '*outside*' }
  Key 27; Check 'Properties closes' { -not [In]::Dialog($app.Id) }
  Gone; Click @(400, 700) ([In]::At(400, 700)); Key 0x87; Click $free $app.Id; Click $free $app.Id; WaitFor { [bool](Get-Panel) } | Out-Null; Start-Sleep -Milliseconds 700
  Click (First) $app.Id; Click (First) $app.Id
  Check 'an opened file comes to the front' { [In]::Title([Desk]::GetForegroundWindow()) -like '*outside*' }
  $opened = [Desk]::GetForegroundWindow(); if ([In]::Title($opened) -like '*outside*') { [In]::PostMessage($opened, 0x10, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null }
  Check 'the file elsewhere is untouched' { Test-Path $outside }
  }
  Check 'no errors logged' { -not (Test-Path "$cfg.errors.log") }
} finally {
  foreach ($k in 0x87, 0x5B, 0x44) { [In]::keybd_event($k,0,2,[IntPtr]::Zero) }
  if (Test-Path "$cfg.errors.log") { Get-Content "$cfg.errors.log" -TotalCount 20 }
  foreach ($p in $app, $other) { if ($p) { Stop-Process -Id $p.Id -ErrorAction SilentlyContinue } }
  Get-ChildItem $desk -Force | Where-Object Name -like 'zz NW*' | Remove-Item -Force
  Restore-Windows
}
"$($script:failed) failed, $([int]$clock.Elapsed.TotalSeconds) s"
