# Folders stay on the desktop, beneath every app, and react only while the desktop is in use.
# Also tests the right-click menu of files. Uses the real mouse, its own config and files named "zz NW".
param([ValidateSet('layer', 'menu')]$part = 'layer', [ValidateSet('system', 'dark', 'light')]$theme = 'system')   # run both, one after the other: they share the mouse
$ErrorActionPreference = 'Stop'; $clock = [Diagnostics.Stopwatch]::StartNew()
Add-Type -Path "$PSScriptRoot\..\DesktopView.cs"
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
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte s, uint f, IntPtr e);
  public static uint Pid(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return p; }
  public static uint At(int x, int y) { return Pid(WindowFromPoint(new PT { x=x, y=y })); }
  public static string Class(IntPtr h) { var s = new StringBuilder(64); GetClassName(h, s, 64); return s.ToString(); }
  public static List<IntPtr> Of(uint pid) { var l = new List<IntPtr>(); EnumWindows((h, x) => { if (Pid(h) == pid && IsWindowVisible(h)) l.Add(h); return true; }, IntPtr.Zero); return l; }
  public static string Title(IntPtr h) { var s = new StringBuilder(200); GetWindowText(h, s, 200); return s.ToString(); }
  public static bool Dialog(uint pid) { return Of(pid).Exists(h => Class(h) == "#32770"); }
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
function Check($what, $test) { $ok = WaitFor $test; if (-not $ok) { $script:failed++; $what += "  [in front: $([Desk]::Front())]" }; "{0}  {1}" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what }
function Name($id) { (Get-Process -Id $id).ProcessName }
function Front { [In]::Pid([Desk]::GetForegroundWindow()) }
function To($p) { [In]::SetCursorPos($p[0], $p[1]) | Out-Null; Start-Sleep -Milliseconds 60 }
# Clicks only if the expected process is under the pointer.
function Click($p, $who, $down = 2, $up = 4) { To $p; $is = [In]::At($p[0], $p[1]); if ($is -ne $who) { throw "not clicking at $p`: $(Name $is) is there" }; [In]::mouse_event($down,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 40; [In]::mouse_event($up,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 60 }
function Key($vk) { [In]::keybd_event($vk,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 80; [In]::keybd_event($vk,0,2,[IntPtr]::Zero); Start-Sleep -Milliseconds 80 }
function Shown { [In]::Of($app.Id).Count }
function First { foreach ($n in 'zz NW my_doc.txt', 'zz NW doc.txt', 'q.txt', 'outside.txt') { try { return Get-App $n } catch { } }; throw 'no app in the panel' }
function Gone { WaitFor { (Shown) -eq 0 } | Out-Null }
# The right-click menu is drawn by the program itself, so it is read through UI Automation.
$auto = [Windows.Automation.AutomationElement]
$isMenu = New-Object Windows.Automation.PropertyCondition $auto::ControlTypeProperty, ([Windows.Automation.ControlType]::Menu)
$isItem = New-Object Windows.Automation.PropertyCondition $auto::ControlTypeProperty, ([Windows.Automation.ControlType]::MenuItem)
function Menu { foreach ($h in [In]::Of($app.Id)) { $m = $auto::FromHandle($h).FindFirst('Subtree', $isMenu); if ($m) { return $m } } }
function Entries($of) { @($of.FindAll('Children', $isItem)) }
function Names($list) { @($list | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) }
function Middle($e) { $r = $e.Current.BoundingRectangle; @([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) }
function Entry($name, $of = $script:menu) { $e = @(Entries $of | Where-Object { $_.Current.Name -eq $name })[0]; if (-not $e) { throw "no entry '$name': $((Names (Entries $of)) -join ' | ')" }; $e }
function HasSub($e) { @($e.GetSupportedPatterns() | Where-Object { $_.ProgrammaticName -like 'ExpandCollapse*' }).Count -gt 0 }
function OpenMenu($p) { Click $p $app.Id 8 16; if (-not (WaitFor { [bool](Menu) })) { throw 'no menu' }; Start-Sleep -Milliseconds 350; $script:menu = Menu; $script:entries = Entries $script:menu; $script:items = Names $script:entries }
function CloseMenu { foreach ($i in 1..3) { if (-not (Menu)) { break }; Key 27; Start-Sleep -Milliseconds 300 } }
# Points at an entry and returns what its submenu then holds.
function Sub($name) { $e = Entry $name; To (Middle $e); $script:subOf = $e; if (-not (WaitFor { (Names (Entries $script:subOf)).Count -gt 0 } 6000)) { return @() }; Start-Sleep -Milliseconds 250; Names (Entries $e) }
# Colours of the wallpaper beside the folder, in a strip without icons or windows.
function Wall { $b = New-Object Drawing.Bitmap 180, 160; $g = [Drawing.Graphics]::FromImage($b); $at = Px 500 560; $g.CopyFromScreen($at[0], $at[1], 0, 0, $b.Size); $g.Dispose(); for ($x = 0; $x -lt 180; $x += 6) { for ($y = 0; $y -lt 160; $y += 6) { $b.GetPixel($x, $y).ToArgb() } }; $b.Dispose() }
function Shot($n) { $b = New-Object Drawing.Bitmap 1400, 1000; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(580, 220, 0, 0, $b.Size); $b.Save("$work\$n.png"); $g.Dispose(); $b.Dispose() }

$doc = "$desk\$(if ($part -eq 'menu') { 'zz NW my_doc.txt' } else { 'zz NW doc.txt' })"; $outside = "$work\outside.txt"; $second = "$desk\zz NW two.txt"; 'x' | Set-Content $doc; $link = "$work\tool.lnk"; if ($part -eq 'menu') { 'x' | Set-Content $second; $sc = (New-Object -ComObject WScript.Shell).CreateShortcut($link); $sc.TargetPath = "$env:WINDIR\System32\where.exe"; $sc.Save() }; 'x' | Set-Content $outside
[IO.File]::WriteAllText($cfg, (@{ hotkey=@('F24'); holdMs=0; visibleSeconds=1; realIcons=$false; look=@{ theme=$theme }; folders=@(@{ name='zz NW box'; x=700; y=500; apps=@(@($doc, $outside) + @(if ($part -eq 'menu') { $second; $link })) }) } | ConvertTo-Json -Depth 5))
# A window of another program, at a place in units of config.json. PowerShell draws in real pixels on Windows 11, but on
# Windows 10 in units that Windows enlarges. So the window asks for its own scale.
function Start-Window($x, $y, $w, $h, $more = '') {
  $form = "Add-Type -AssemblyName System.Windows.Forms; `$f = New-Object Windows.Forms.Form; `$f.Text = 'zz NW window'; `$f.StartPosition = 'Manual'; `$s = `$f.CreateGraphics().DpiX / 96; `$f.SetBounds($x * `$s, $y * `$s, $w * `$s, $h * `$s); $more [Windows.Forms.Application]::Run(`$f)"
  Start-Process powershell -NoNewWindow -PassThru -ArgumentList '-NoProfile', '-EncodedCommand', ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($form)))
}
# The hotkey shows the folder. The first time after the start that can take a moment, above all in the VM.
function Show-Folder { Key 0x87; if (-not (WaitFor { [In]::At($free[0], $free[1]) -eq $app.Id } 1500)) { throw "the hotkey did not show the folder; in front: $([Desk]::Front())" } }
function Open-Folder { Show-Folder; Click $free $app.Id; Click $free $app.Id; WaitFor { [bool](Get-Panel) } | Out-Null; Start-Sleep -Milliseconds 700 }
$scale = Get-Scale; $free = Px 720 540; $covered = Px 775 540; $inForm = Px 1000 700; $bare = Px 400 700; $inAside = Px 1650 900
$app = $other = $null
try {
  Show-Desktop
  $app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru; Wait-Started $cfg; Start-Sleep -Milliseconds 500; Gone
  if ($part -eq 'layer') {
  $other = Start-Window 750 450 420 420   # over the right half of the folder icon
  if (-not (WaitFor { [In]::At($inForm[0], $inForm[1]) -eq $other.Id } 25000)) { throw 'the test window did not appear' }

  Click $inForm $other.Id
  Check 'an app is in front' { (Front) -eq $other.Id }
  [In]::keybd_event(0x87,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 400; $n = Shown
  Check 'hotkey in an app does nothing' { $n -eq 0 }
  $desktop = [In]::At($bare[0], $bare[1]); Click $bare $desktop; Start-Sleep -Milliseconds 300; $n = Shown; [In]::keybd_event(0x87,0,2,[IntPtr]::Zero)
  Check 'nor when the desktop is clicked with the keys still down' { $n -eq 0 }
  Start-Sleep -Milliseconds 100; Check 'the desktop is in front' { Test-DesktopFront }

  Key 0x87
  Check 'hotkey at the desktop shows the folder' { [In]::At($free[0], $free[1]) -eq $app.Id }
  Check 'beneath the window' { [In]::At($covered[0], $covered[1]) -eq $other.Id }
  Click $free $app.Id; Start-Sleep -Milliseconds 300
  Check 'still beneath it after a click on the folder' { (Front) -eq $app.Id -and [In]::At($covered[0], $covered[1]) -eq $other.Id }
  Shot 'folder'
  To $bare; Gone
  Check 'focus goes to the desktop when folders hide' { Test-DesktopFront }

  $one = Wall; Start-Sleep -Milliseconds 700; $two = Wall; $moves = @(0..($one.Count - 1) | Where-Object { $one[$_] -ne $two[$_] }).Count -gt 5
  Show-Folder; Click $free $app.Id; Click $free $app.Id
  Check 'double-click opens the folder' { [bool](Get-Panel) }; Start-Sleep -Milliseconds 600
  $r = Get-PanelRect; $y = [int](($r.T + $r.B) / 2)
  Check 'the opened folder is beneath the window' { $r.L -lt 1100 * $scale -and $r.R -gt 1200 * $scale -and [In]::At($inForm[0], $y) -eq $other.Id -and [In]::At($r.R - 30, $y) -eq $app.Id }
  if (-not $moves) { 'note  the wallpaper stood still before (Lightpaper pauses when the PC is busy), so whether it keeps moving was not tested' }
  else {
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
  To $bare; Gone; $empty = Get-EmptyTaskbar; Click $empty $desktop
  Check 'the taskbar is in front after a click on it' { [Desk]::FrontClass() -eq 'Shell_TrayWnd' }
  To $bare; Key 0x87; Check 'hotkey works then too' { [In]::At($free[0], $free[1]) -eq $app.Id }
  # Windows' own menu of an icon. On Windows 11 it has the front
  Show-Icons; $icon = "$desk\zz NW icon.txt"; 'x' | Set-Content $icon; $at = New-Object DesktopView+POINT
  if (-not (WaitFor { [DesktopView]::FindOnScreen($icon, [ref]$at) })) { throw 'the icon did not come' }
  To $bare; Gone; Click @(($at.x + 30), ($at.y + 30)) $desktop 8 16; Start-Sleep -Milliseconds 900
  Key 0x87; Check 'and while the menu of an icon is open' { [In]::At($free[0], $free[1]) -eq $app.Id }
  Key 27; Remove-FromDesktop $icon; Restore-Icons
  }
  else {

  # The menu of files
  Click $bare ([In]::At($bare[0], $bare[1])); Open-Folder
  OpenMenu (First); $mine = $items; "      desktop file: $($mine -join ' | ')"
  Check 'full menu for a desktop file' { $mine.Count -gt 10 }
  Check 'drawn by the program, not by Windows' { @([In]::Of($app.Id) | Where-Object { [In]::Class($_) -eq '#32768' }).Count -eq 0 }
  Shot "root-$theme"
  $subNames = @($entries | Where-Object { HasSub $_ } | ForEach-Object { $_.Current.Name })
  $filled = 0; $sevenZip = @()
  foreach ($name in $subNames) {
    $in = @(Sub $name)
    if ($in.Count) { $filled++; "      > ${name}: $($in -join ' | ')" } else { "      > ${name}: NOTHING" }
    if ($name -eq '7-Zip') { $sevenZip = $in }
  }
  Check "submenus are filled ($filled of $($subNames.Count))" { $subNames.Count -ge 2 -and $filled -eq $subNames.Count }
  if ($sevenZip.Count) { Check 'an underscore in a name stays' { @($sevenZip | Where-Object { $_ -like '*zz NW my_doc*' }).Count -ge 1 } }
  Sub 'Send to' | Out-Null; Shot "menu-$theme"
  CloseMenu
  Check 'the folder stays open when the menu is dismissed' { -not (Menu) -and [bool](Get-Panel) }

  if ($sevenZip.Count) {
    OpenMenu (First); Sub '7-Zip' | Out-Null
    To (Middle (Entry 'CRC SHA' (Entry '7-Zip')))
    Check 'a submenu inside a submenu opens' { (Names (Entries (Entry 'CRC SHA' (Entry '7-Zip')))) -contains 'CRC-32' }
    $had = @(Get-Process 7zG -ErrorAction Ignore | ForEach-Object Id)
    Click (Middle (Entry 'CRC-32' (Entry 'CRC SHA' (Entry '7-Zip')))) $app.Id
    Check 'a command of another program runs, and its window comes to the front' { (Name (Front)) -eq '7zG' -and $had -notcontains (Front) }
    Get-Process 7zG -ErrorAction Ignore | Where-Object { $had -notcontains $_.Id } | Stop-Process -Force; Start-Sleep -Milliseconds 700
    if (-not (Get-Panel)) { Gone; Click $bare ([In]::At($bare[0], $bare[1])); Open-Folder }
  }
  OpenMenu (Get-App 'tool'); "      shortcut: $($items -join ' | ')"
  Check 'the menu of a shortcut has its own entries' { $items -contains 'Open file location' -and $items -contains 'Run as administrator' }
  CloseMenu

  # Keyboard only, apart from opening the menu.
  function Focus { $auto::FocusedElement.Current.Name }
  function DownTo($name) { foreach ($i in 1..40) { Key 0x28; if ((Focus) -eq $name) { return $true } }; $false }
  OpenMenu (First); To (Px 400 1000)
  Check 'Down moves through the menu' { DownTo 'Send to' }
  Key 0x27; Check 'Right opens a submenu' { (Names (Entries (Entry 'Send to'))).Count -gt 2 }
  Key 0x25; Start-Sleep -Milliseconds 400
  Check 'Left closes only the submenu' { [bool](Menu) -and (Names (Entries (Entry 'Send to'))).Count -eq 0 -or ([bool](Menu) -and (Focus) -eq 'Send to') }
  Key 0x27; Start-Sleep -Milliseconds 300; $found = (Focus) -eq 'Desktop (create shortcut)' -or (DownTo 'Desktop (create shortcut)'); Key 13
  Check 'Enter carries out an entry' { $found -and @(Get-ChildItem $desk -Filter 'zz NW*.lnk').Count -eq 1 -and -not (Menu) }
  Remove-FromDesktop @(Get-ChildItem $desk -Filter 'zz NW*.lnk' | ForEach-Object FullName)
  CloseMenu; Start-Sleep -Milliseconds 500

  OpenMenu (First); Sub 'Send to' | Out-Null
  Click (Middle (Entry 'Desktop (create shortcut)' (Entry 'Send to'))) $app.Id
  Check 'an entry of a submenu is carried out' { @(Get-ChildItem $desk -Filter 'zz NW*.lnk').Count -eq 1 }
  Remove-FromDesktop @(Get-ChildItem $desk -Filter 'zz NW*.lnk' | ForEach-Object FullName)
  Start-Sleep -Milliseconds 500

  OpenMenu (Get-App 'outside.txt'); $theirs = $items; "      file elsewhere: $($theirs -join ' | ')"
  "      left out: $(@($mine | Where-Object { $theirs -notcontains $_ }) -join ', ')"
  Check 'delete, rename and cut left out for it' { @($mine | Where-Object { $theirs -notcontains $_ }).Count -ge 3 }
  # The menu reaches to the right of the pointer, so the first file stays free.
  Click (First) $app.Id 8 16; Start-Sleep -Milliseconds 700
  if (Menu) { $script:menu = Menu; $after = Names (Entries $menu) } else { $after = @() }
  "      after a right click on the other file: $(if ($after.Count) { $after[0..2] -join ' | ' } else { 'no menu' })"
  Check 'a right click on another file never keeps the old menu' { $after.Count -eq 0 -or $after -contains 'Rename' }
  CloseMenu

  Click (First) $app.Id; [In]::keybd_event(0x11,0,0,[IntPtr]::Zero); Click (Get-App 'outside.txt') $app.Id; [In]::keybd_event(0x11,0,2,[IntPtr]::Zero)
  OpenMenu (First); "      two files: $($items -join ' | ')"
  Check 'two files from different places get the simple menu' { $items -contains 'Open' -and $items -notcontains 'Rename' }
  CloseMenu; Click (Get-App 'outside.txt') $app.Id

  Click (First) $app.Id; [In]::keybd_event(0x11,0,0,[IntPtr]::Zero); Click (Get-App 'zz NW two.txt') $app.Id; [In]::keybd_event(0x11,0,2,[IntPtr]::Zero)
  OpenMenu (First); "      two desktop files: $($items -join ' | ')"
  Check 'the Windows menu for two files, without Rename' { $items -contains 'Cut' -and $items -contains 'Delete' -and $items -contains 'Send to' -and $items -notcontains 'Rename' -and $items -notcontains 'Show in Explorer' }
  CloseMenu; Click (Get-App 'outside.txt') $app.Id

  [In]::keybd_event(0x10,0,0,[IntPtr]::Zero); OpenMenu (First); [In]::keybd_event(0x10,0,2,[IntPtr]::Zero)
  Check "Shift adds the extended entries ($($items.Count) against $($mine.Count))" { $items.Count -ge $mine.Count }
  CloseMenu

  Key 0x7A; Start-Sleep -Milliseconds 900
  OpenMenu (First); Check 'a menu opens in a full-screen folder' { $items.Count -gt 10 }; Shot "full-$theme"
  CloseMenu; Check 'and leaves it open' { [bool](Get-Panel) }
  Key 0x7A; Start-Sleep -Milliseconds 900

  $other = Start-Window 1500 780 300 220 '$f.TopMost = $true;'
  if (-not (WaitFor { [In]::At($inAside[0], $inAside[1]) -eq $other.Id } 25000)) { throw 'the test window did not appear' }
  Click $free $app.Id; Start-Sleep -Milliseconds 300
  if (-not (Get-Panel)) { Gone; Click $bare ([In]::At($bare[0], $bare[1])); Open-Folder }
  OpenMenu (First); Click $inAside $other.Id
  Check 'a click on another program closes the menu and the folder' { -not (Menu) -and -not [bool](Get-Panel) -and (Front) -eq $other.Id }
  Stop-Process -Id $other.Id; $other = $null; Gone
  Show-Desktop; Open-Folder

  # Rename and Delete from the menu, on the desktop dummy.
  OpenMenu (First); Click (Middle (Entry 'Rename')) $app.Id; Start-Sleep -Milliseconds 400
  Key 0x51; Key 13
  Check 'Rename in the menu renames the file and keeps it filed' { -not (Test-Path $doc) -and @((Config).folders[0].apps | Where-Object { $_ -like "$desk\q*" }).Count -eq 1 }
  $q = @((Config).folders[0].apps | Where-Object { $_ -like "$desk\q*" })[0]
  if ($q -and (Get-Content -LiteralPath $q) -eq 'x') {
    $bin = "$($desk.Substring(0,3))`$Recycle.Bin\$([Security.Principal.WindowsIdentity]::GetCurrent().User.Value)"
    $before = @(Get-ChildItem -LiteralPath $bin -Force | ForEach-Object Name); Start-Sleep -Milliseconds 300
    OpenMenu (First); Click (Middle (Entry 'Delete')) $app.Id
    Check 'Delete in the menu deletes it and takes it out' { -not (Test-Path -LiteralPath $q) -and @((Config).folders[0].apps).Count -eq 3 -and @((Config).hidden).Count -eq 0 }
    $new = @(Get-ChildItem -LiteralPath $bin -Force | Where-Object { $before -notcontains $_.Name })
    Check 'it went to the Recycle Bin' { @($new | Where-Object Name -like '$R*').Count -eq 1 }
    $new | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }
  }
  Start-Sleep -Milliseconds 400; OpenMenu (First)
  Click (Middle (Entry 'Properties')) $app.Id
  Check 'Properties opens' { [In]::Dialog($app.Id) }; Start-Sleep -Milliseconds 500
  Check 'in front, and the folder closed' { -not [bool](Get-Panel) -and [In]::Title([Desk]::GetForegroundWindow()) -like '*outside*' }
  Key 27; Check 'Properties closes' { -not [In]::Dialog($app.Id) }
  Gone; Click $bare ([In]::At($bare[0], $bare[1])); Open-Folder
  Click (First) $app.Id; Click (First) $app.Id
  # Notepad of Windows 11 can be in front for seconds before its title names the file, the first time after a start of Windows.
  WaitFor { [In]::Title([Desk]::GetForegroundWindow()) -like '*outside*' } 15000 | Out-Null
  Check 'an opened file comes to the front' { [In]::Title([Desk]::GetForegroundWindow()) -like '*outside*' }
  $opened = [Desk]::GetForegroundWindow(); if ([In]::Title($opened) -like '*outside*') { [In]::PostMessage($opened, 0x10, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null }
  Check 'the file elsewhere is untouched' { Test-Path $outside }
  }
  Check 'no errors logged' { -not (Test-Path "$cfg.errors.log") }
} finally {
  foreach ($k in 0x87, 0x5B, 0x44) { [In]::keybd_event($k,0,2,[IntPtr]::Zero) }
  if (Test-Path "$cfg.errors.log") { Get-Content "$cfg.errors.log" -TotalCount 20 }
  Stop-App $app; if ($other) { Stop-Process -Id $other.Id -ErrorAction SilentlyContinue }
  Remove-TestFiles; Restore-Icons
  Restore-Windows
}
"$($script:failed) failed, $([int]$clock.Elapsed.TotalSeconds) s"
exit [int]($script:failed -gt 0)
