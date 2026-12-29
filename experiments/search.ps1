# Searching all folders and apps, with the real keyboard and mouse: typing at the desktop, the menu entry, --search, and
# from an opened folder. Also "!", which searches all files of the PC. Its files are in %TEMP%\neatwindows-search, with one on the desktop to rename. Pictures go there too.
$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSScriptRoot\..\DesktopView.cs"
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
. "$PSScriptRoot\desktop.ps1"
Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text;
public static class In {
  [DllImport("user32.dll")] static extern void keybd_event(byte k, byte s, uint f, IntPtr e);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; }
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PT p);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  static void Pause(int ms) { if (ms > 0) System.Threading.Thread.Sleep(ms); }
  public static uint At(int x, int y) { uint p; GetWindowThreadProcessId(WindowFromPoint(new PT { x = x, y = y }), out p); return p; }
  public static void Key(int k, bool up) { keybd_event((byte)k, 0, up ? 2u : 0u, IntPtr.Zero); }
  public static void Tap(int k) { Key(k, false); Pause(15); Key(k, true); Pause(15); }
  // As fast as the keys can be sent, or with a pause after each. Letters and spaces only.
  public static void Type(string text, int pause) { foreach (char c in text) {
    bool shift = char.IsUpper(c); if (shift) Key(0x10, false);
    int k = char.ToUpper(c); Key(k, false); Pause(pause / 2); Key(k, true); if (shift) Key(0x10, true); Pause(pause / 2); } }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScan(char c);
  // Whether a sign needs Shift on this keyboard, and its key.
  public static object[] Sign(char c) { int k = VkKeyScan(c); return new object[] { (k & 0x100) != 0, k & 0xFF }; }
  public static void To(int x, int y) { SetCursorPos(x, y); }
  public static void Click(int x, int y, bool right) { SetCursorPos(x, y); Pause(60); mouse_event(right ? 8u : 2u, 0, 0, 0, IntPtr.Zero); Pause(30); mouse_event(right ? 16u : 4u, 0, 0, 0, IntPtr.Zero); }
  // The search window, if it is there.
  public static IntPtr Search(uint pid) { IntPtr h = FindWindow(null, "NeatWindows search"); uint p; GetWindowThreadProcessId(h, out p); return p == pid && IsWindowVisible(h) ? h : IntPtr.Zero; }
  public static bool SearchFront(uint pid) { IntPtr h = Search(pid); return h != IntPtr.Zero && h == GetForegroundWindow(); }
}
"@
[In]::SetProcessDPIAware() | Out-Null
$exe = "$PSScriptRoot\NeatWindows-test.exe"
$script:failed = 0
# A block is tried until it holds, for at most 5 seconds or the time given. A value is taken as it is: for what must not happen.
function Check($what, $ok, $ms = 5000) {
  if ($ok -is [scriptblock]) { $try = $ok; $t = [Diagnostics.Stopwatch]::StartNew()
    do { try { $ok = & $try } catch { $ok = $false }; if (-not $ok) { Start-Sleep -Milliseconds 60 } } while (-not $ok -and $t.ElapsedMilliseconds -lt $ms) }
  if (-not $ok) { $script:failed++; Shot "failed-$script:failed"; $what += "  [in front: $([Desk]::Front()); typed: '$(Typed)'; found: $((Found) -join ', ')]" }
  '{0}  {1}' -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what }

# ---- How names are matched. Needs no desktop.
$program = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))   # not from the file, which would stay in use
$inside = [Reflection.BindingFlags]'Public, NonPublic, Static, Instance'
$rank = $program.GetType('NeatWindows.Finder').GetMethod('Rank', $inside)
$wrong = foreach ($c in @(
    @('Zebra notes', 'zeb', 0), @('Blue zebra', 'ZEB', 1), @('Blue-zebra', 'zeb', 1), @('BlueZebra', 'zeb', 1), @('Room101', '101', 1),
    @('Visual Studio Code', 'code vis', 2), @('Grand Theft Auto V', 'gta', 3), @('Grand Theft Auto V', 'gtav', 3), @('Grand Theft Auto V', 'gt x', -1),
    @('Blue zebra', 'ebr', 4), @('Blue zebra', 'bra lue', 5), @('Blue zebra', 'zebras', -1), @("Caf$([char]0xE9) list", 'cafe', 0), @('A', 'a', 0), @('Blue', 'bl zz', -1))) {
  $is = $rank.Invoke($null, @($c[0], $c[1])); if ($is -ne $c[2]) { "'$($c[1])' in '$($c[0])' is $is, not $($c[2])" } }
'{0}  names are ranked as they should{1}' -f $(if ($wrong) { $script:failed++; 'FAIL' } else { 'ok  ' }), $(if ($wrong) { ": $($wrong -join '; ')" })

# ---- Reading and finding all files, in a small tree of its own. Needs no desktop.
$tree = Join-Path $env:TEMP 'neatwindows-search-tree'
if (Test-Path $tree) { cmd /c rmdir "$tree\loop" 2>$null; [IO.Directory]::Delete("\\?\$tree", $true) }
foreach ($d in 'Zebra', 'AppData', "deep\$('a' * 120)\$('b' * 120)") { [IO.Directory]::CreateDirectory("\\?\$tree\$d") | Out-Null }   # the last is longer than 260
foreach ($f in 'zebra.txt', 'my zebra.txt', 'xzebra.txt', 'hidden zebra.txt', "Z$([char]0xC9)BRA list.txt", 'AppData\zebra.log', 'big striped.txt', "deep\$('a' * 120)\$('b' * 120)\far zebra.txt") { [IO.File]::WriteAllText("\\?\$tree\$f", 'x') }
(Get-Item "$tree\hidden zebra.txt").Attributes = 'Hidden'; cmd /c mklink /J "$tree\loop" "$tree" | Out-Null
$index = $program.GetType('NeatWindows.FileIndex'); $driveType = $index.GetNestedType('Drive', $inside); $placeType = $index.GetNestedType('Place', $inside)
$drive = [Activator]::CreateInstance($driveType, $true); $driveType.GetField('Root', $inside).SetValue($drive, "$tree\")
$index.GetMethod('Read', $inside).Invoke($null, @($drive)) | Out-Null
$places = [Activator]::CreateInstance([Collections.Generic.List``1].MakeGenericType($placeType.MakeArrayType())); $places.Add($driveType.GetField('All', $inside).GetValue($drive))
$wish = $index.GetNestedType('Wish', $inside)
function Look-Up($wanted) { $wanted = [Activator]::CreateInstance($wish, @($wanted)); $r = $index.GetMethod('Best', $inside).Invoke($null, @($places, $wanted, [Func[bool]]{ $false })); @($r | ForEach-Object { $_.GetType().GetField('Path', $inside).GetValue($_).Substring($tree.Length + 1) }) }
$wrong = @(
  $is = (Look-Up 'ZEBRA') -join ', '; $want = "Zebra, zebra.txt, Z$([char]0xC9)BRA list.txt, my zebra.txt, deep\$('a' * 120)\$('b' * 120)\far zebra.txt, hidden zebra.txt, AppData\zebra.log, xzebra.txt"
  if ($is -ne $want) { "'ZEBRA' finds $is" }
  $is = (Look-Up 'txt striped') -join ', '; if ($is -ne 'big striped.txt') { "'txt striped' finds $is" }
  $is = (Look-Up 'loop') -join ', '; if ($is -ne 'loop') { "'loop' finds $is" }
  $far = "deep\$('a' * 120)\$('b' * 120)\far zebra.txt"
  foreach ($c in @(
      @('zebra\', 'Zebra'), @('\ zebra', 'Zebra'), @('*.log', 'AppData\zebra.log'), @("$tree\deep\ zebra", $far), @("zebra $tree\DEE", $far), @("$tree\dee\ zebra", ''),
      @("$tree\deep\ zebra\", ''), @("`"$tree\deep\`" zebra", $far), @("`"far z`"", $far), @('b: zebra', ''), @("$tree\ zebra\", 'Zebra'), @("$tree\deep\", ''))) {
    $is = (Look-Up $c[0]) -join ', '; if ($is -ne $c[1]) { "'$($c[0])' finds '$is'" } }
  if (@(Look-Up 'zqxzqx').Count -or @(Look-Up ' ').Count) { 'what is not there is found' })
'{0}  all files are read once and found, the best first: hidden, with accents, in long paths, in one folder, only folders{1}' -f $(if ($wrong) { $script:failed++; 'FAIL' } else { 'ok  ' }), $(if ($wrong) { ": $($wrong -join '; ')" })
cmd /c rmdir "$tree\loop"; [IO.Directory]::Delete("\\?\$tree", $true)

# Its settings window keeps its folders on screen, and then it takes what is typed.
foreach ($p in Get-Process NeatWindows -ErrorAction Ignore) { if ($p.MainWindowTitle -eq 'NeatWindows settings') { "SKIPPED: the settings of this PC's own NeatWindows are open"; exit 2 } }
if (-not (Wait-Idle 6 50)) { 'SKIPPED: the PC is in use'; exit 2 }
$work = Join-Path $env:TEMP 'neatwindows-search'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$work = (New-Item -ItemType Directory $work).FullName; $cfg = "$work\config.json"
$desk = [Environment]::GetFolderPath('Desktop'); New-Item -ItemType Directory "$work\far" | Out-Null
if (Get-ChildItem $desk -Force | Where-Object Name -like 'zz NW*') { throw 'leftover zz NW files on the desktop' }
Set-Content "$work\Zebra notes.txt" 'x'; Set-Content "$work\Lonely quagga.txt" 'x'
Set-Content "$work\Blue zebra.cmd" '@cd > "%~dp0ran.txt"'
$place = Get-FreePlace; $scale = Get-Scale
$bx, $by = [int](1300 * $scale), [int](640 * $scale)   # bare desktop
function Write-Settings($extra) {
  $c = @{ hotkey=@('F24'); holdMs=0; visibleSeconds=2; realIcons=$false; look=@{ fadeMs=0 }; folders=@(
    @{ name='zz NW one'; x=$place.x; y=$place.y; apps=@("$work\Zebra notes.txt", "$work\Blue zebra.cmd") },
    @{ name='zz NW two'; x=$place.x; y=$place.y + 130; apps=@("$work\Lonely quagga.txt", "$work\Numbat.lnk", 'C:\zz|okapi.txt') }) } + $extra   # the last one is no path
  [IO.File]::WriteAllText($cfg, ($c | ConvertTo-Json -Depth 5)) }
function Shown { [In]::At($place.px, $place.py) -eq $app.Id }
function Reveal { [In]::Key(0x87, $false); Start-Sleep -Milliseconds 60; [In]::Key(0x87, $true) }   # a shorter press can fall between two looks at the keys
function Gone { $t = [Diagnostics.Stopwatch]::StartNew(); while ((Shown) -and $t.ElapsedMilliseconds -lt 6000) { Start-Sleep -Milliseconds 50 }; Start-Sleep -Milliseconds 200 }
function Open { [In]::Search($app.Id) -ne [IntPtr]::Zero }
function Inside($what, $value) {
  $h = [In]::Search($app.Id); if ($h -eq [IntPtr]::Zero) { return }
  $c = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::$what), $value
  [Windows.Automation.AutomationElement]::FromHandle($h).FindAll('Descendants', $c) }
function Typed { try { foreach ($e in Inside 'AutomationIdProperty' 'find') { return $e.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value } } catch { } }
function Found { try { foreach ($e in Inside 'ControlTypeProperty' ([Windows.Automation.ControlType]::ListItem)) { $e.Current.Name } } catch { } }
function Shot($name) { $s = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $b = New-Object Drawing.Bitmap $s.Width, $s.Height; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0, 0, 0, 0, $b.Size); $b.Save("$work\$name.png"); $g.Dispose(); $b.Dispose() }
function Close-Search { [In]::Tap(27); $t = [Diagnostics.Stopwatch]::StartNew(); while ((Open) -and $t.ElapsedMilliseconds -lt 3000) { Start-Sleep -Milliseconds 40 } }
# An installed app of this PC with a plain name, to look for.
$apps = $program.GetType('NeatWindows.StartApps').GetProperty('Known', $inside); $flat = $program.GetType('NeatWindows.StartApps').GetMethod('Flat', $inside)
$program.GetType('NeatWindows.StartApps').GetProperty('All', $inside).GetValue($null, $null) | Out-Null
$name = $program.GetType('NeatWindows.StartApp').GetField('Name', $inside)
$here = @($flat.Invoke($null, @(, $apps.GetValue($null, $null))) | ForEach-Object { $name.GetValue($_) })
$installed = @($here | Where-Object { $_ -cmatch '^[A-Za-z]{6,}( [A-Za-z]+)*$' -and $_ -notmatch 'install' })[0]
New-Numbat $work   # not earlier: once this thread has made a shortcut, reading the list of apps waits for it, and it waits for the list

Write-Settings @{}
$app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru
try {
  Wait-Started $cfg; Show-Icons; Show-Desktop
  [In]::To($bx, $by)   # a folder with the mouse over it stays
  $t = [Diagnostics.Stopwatch]::StartNew(); while (-not (Shown) -and $t.ElapsedMilliseconds -lt 15000) { Reveal; Start-Sleep -Milliseconds 300 }
  if (-not (Shown)) { throw 'the folders did not come up' }
  Start-Sleep -Milliseconds 800; Gone   # its first press can still be under way
  [In]::Type('zebra', 0); Start-Sleep -Milliseconds 700
  Check 'typing while the folders are hidden is left to the desktop' (-not (Open))

  Reveal; Check 'the folders show' { Shown }
  [In]::Type('Zebra', 0)
  Check 'typing at the desktop opens the search, and no key is lost' { (Typed) -ceq 'Zebra' }
  Check 'it finds what is in a folder, the best first' { @(Found)[0] -eq 'Zebra notes.txt' -and (Found) -contains 'Blue zebra.cmd' }
  Shot 'found'
  Start-Sleep -Milliseconds 2600
  Check 'the folders and the search stay while it is used' ((Shown) -and (Open))
  if ([In]::SearchFront($app.Id)) { [In]::Tap(40); [In]::Tap(13) }   # else Enter would open an icon of the desktop
  Check 'Down and Enter open the second, in its own folder' { (Get-Content "$work\ran.txt").Trim() -eq $work }
  Check 'and then all of it goes away' { -not (Open) -and -not (Shown) }
  $t.Restart(); while (-not (Test-DesktopFront) -and $t.ElapsedMilliseconds -lt 3000) { Start-Sleep -Milliseconds 100 }   # the console it opened
  if (-not (Test-DesktopFront)) { [Desk]::Click($bx, $by) | Out-Null; Start-Sleep -Milliseconds 300 }

  Reveal; Start-Sleep -Milliseconds 250; [In]::Type('quagga', 90)
  Check 'typing slowly works too' { (Typed) -ceq 'quagga' -and @(Found)[0] -eq 'Lonely quagga.txt' }
  [In]::Tap(8); Check 'Backspace edits it' { (Typed) -ceq 'quagg' }
  Close-Search; Check 'Esc closes it' (-not (Open))
  Check 'and the desktop is in front again' { Test-DesktopFront }
  Gone; Check 'the folders hide as usual' (-not (Shown))

  $empty = Get-EmptyTaskbar; [In]::Click($empty[0], $empty[1], $false); [In]::To($bx, $by); Start-Sleep -Milliseconds 300
  $bar = [Desk]::FrontClass(); Reveal; Start-Sleep -Milliseconds 250; [In]::Type('zebra', 0)
  Check "typing works while the taskbar has the front ($bar)" { $bar -eq 'Shell_TrayWnd' -and (Typed) -ceq 'zebra' }
  Close-Search; Check 'and Esc then gives it to the desktop' { Test-DesktopFront }; Gone

  Reveal; Start-Sleep -Milliseconds 250; [In]::Key(0x11, $false); [In]::Tap(0x42); [In]::Key(0x11, $true); Start-Sleep -Milliseconds 600
  Check 'a shortcut such as Ctrl+B is left alone' (-not (Open))
  Gone

  Set-Content "$desk\zz NW rename.txt" 'x'; $icon = New-Object DesktopView+POINT; $t.Restart()
  while (-not [DesktopView]::FindOnScreen("$desk\zz NW rename.txt", [ref]$icon) -and $t.ElapsedMilliseconds -lt 6000) { Start-Sleep -Milliseconds 100 }
  # Away from the corner, where a widget of the PC's own NeatWindows can lie over it.
  [DesktopView]::MoveToScreen("$desk\zz NW rename.txt", $bx, $by) | Out-Null; Start-Sleep -Milliseconds 400; [DesktopView]::FindOnScreen("$desk\zz NW rename.txt", [ref]$icon) | Out-Null
  [In]::Click([int]($icon.x + 30 * $scale), [int]($icon.y + 24 * $scale), $false); Start-Sleep -Milliseconds 400; [In]::Tap(0x71); Start-Sleep -Milliseconds 600; Shot 'renaming'
  Reveal; Start-Sleep -Milliseconds 300; [In]::Type('zz nw quagga', 10); Start-Sleep -Milliseconds 500
  Check 'a new name typed for an icon does not open it' (-not (Open))
  [In]::Tap(13); Check '... and the icon gets that name' { Test-Path "$desk\zz nw quagga.txt" }
  Remove-TestFiles; Gone

  Reveal; Start-Sleep -Milliseconds 250; [In]::Click($place.px, $place.py, $false); [In]::Type('zebra', 0)
  Check 'typing after a click on a folder searches as well' { (Typed) -ceq 'zebra' }
  [In]::Click($bx, $by, $false); Check 'a click elsewhere closes it' { -not (Open) }
  Gone

  [In]::Click($bx, $by, $true); Start-Sleep -Milliseconds 100
  $entry = $null; $t.Restart(); while (-not $entry -and $t.ElapsedMilliseconds -lt 4000) { $entry = Find-Entry 'Search...' }
  Shot 'menu'
  if ($entry) { [In]::Click([int]($entry.X + $entry.Width / 2), [int]($entry.Y + $entry.Height / 2), $false) }
  Check 'the menu of the desktop opens it, empty' { [In]::SearchFront($app.Id) -and (Typed) -eq '' }
  if ($installed) {
    if ([In]::SearchFront($app.Id)) { [In]::Type($installed.ToLower(), 10) }
    Check "installed apps are found too ($installed)" { (Found) -contains $installed }; Shot 'installed'
  } elseif ($here) { 'SKIPPED  installed apps are found too: none here has a plain name' } else { Check 'the list of installed apps can be read' $false }
  if ([In]::SearchFront($app.Id)) { foreach ($n in 1..60) { [In]::Tap(8) }; [In]::Type('zqxzqx', 0) }
  Check 'what is not there is said' { (Found) -contains 'Nothing found' }
  Close-Search

  # All files. The first time all drives are read, which can take a while.
  Set-Content "$work\far\nwquokka one.cmd" '@cd > "%~dp0ran.txt"'; Set-Content "$work\far\nwquokka two.txt" 'x'
  if (-not (Test-DesktopFront)) { [Desk]::Click($bx, $by) | Out-Null; Start-Sleep -Milliseconds 300 }
  Reveal; Start-Sleep -Milliseconds 250; $shift, $one = [In]::Sign('!')
  if ($shift) { [In]::Key(0x10, $false) }; [In]::Tap($one); if ($shift) { [In]::Key(0x10, $true) }
  Check '! typed at the desktop opens the search too, and says what it is for' { (Typed) -ceq '!' -and "$(Found)" -like 'Type part of*' }
  if ([In]::SearchFront($app.Id)) { [In]::Type('nwquokka', 0) }
  $t.Restart(); Check 'after ! it finds files that are in no folder' { (Found) -contains 'nwquokka one.cmd' -and (Found) -contains 'nwquokka two.txt' } 90000
  "      found after $($t.ElapsedMilliseconds) ms"
  Check 'and it says when it has read everything' { (Found) -notcontains 'Searching...' } 90000
  "      all read after $($t.ElapsedMilliseconds) ms; the program uses $([int]((Get-Process -Id $app.Id).PrivateMemorySize64 / 1MB)) MB"
  Shot 'all-files'
  if ([In]::SearchFront($app.Id)) { [In]::Type(' two', 0) }
  Check 'more words find fewer' { "$(Found)" -eq 'nwquokka two.txt' }
  if ([In]::SearchFront($app.Id)) { foreach ($n in 1..3) { [In]::Tap(8) }; [In]::Type('one', 0) }
  Check '... and others' { "$(Found)" -eq 'nwquokka one.cmd' }
  if ([In]::SearchFront($app.Id)) { [In]::Tap(13) }
  Check 'Enter opens it, in its own folder' { (Get-Content "$work\far\ran.txt").Trim() -eq "$work\far" }
  Check 'and the search closes' { -not (Open) }
  $t.Restart(); while (-not (Test-DesktopFront) -and $t.ElapsedMilliseconds -lt 3000) { Start-Sleep -Milliseconds 100 }   # the console it opened
  $drive, $other = $work.Substring(0, 2), 'b:'
  Start-Process $exe -ArgumentList "`"$cfg`" --search !$drive\ nwquokka two" -Wait
  Check '!c:\ looks on that drive' { "$(Found)" -eq 'nwquokka two.txt' } 90000
  Close-Search
  Start-Process $exe -ArgumentList "`"$cfg`" --search !$other\ nwquokka two" -Wait
  Check 'and not on another' { "$(Found)" -eq 'Nothing found' }; Close-Search
  Start-Process $exe -ArgumentList "`"$cfg`" --search !$work\ far\ " -Wait
  Check 'a \ after the name finds only folders, here in one folder' { "$(Found)" -eq 'far' } 90000; Shot 'filters'; Close-Search
  Start-Process $exe -ArgumentList "`"$cfg`" --search !zqxzqxzqx" -Wait
  Check 'what is nowhere on the PC is said' { "$(Found)" -eq 'Nothing found' } 90000
  if ([In]::SearchFront($app.Id)) { foreach ($n in 1..12) { [In]::Tap(8) }; [In]::Type('zebra', 0) }
  Check 'without the ! it searches the folders again' { @(Found)[0] -eq 'Zebra notes.txt' -and (Found) -notcontains 'Searching...' }
  Close-Search; Gone

  Start-Process $exe -ArgumentList "`"$cfg`" --search blue zeb" -Wait
  Check '--search opens it with the words given' { [In]::SearchFront($app.Id) -and (Typed) -eq 'blue zeb' -and @(Found)[0] -eq 'Blue zebra.cmd' }
  $row = @(Inside 'ControlTypeProperty' ([Windows.Automation.ControlType]::ListItem))[0]
  if ($row) { $r = $row.Current.BoundingRectangle; [In]::Click([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2), $true) }
  Start-Sleep -Milliseconds 900; $entry = Find-Entry 'Open folder "zz NW one"'; Shot 'row-menu'
  Check 'a right-click on a result opens its menu, and the search stays' ($entry -and (Open))
  if ($entry) { [In]::Click([int]($entry.X + $entry.Width / 2), [int]($entry.Y + $entry.Height / 2), $false) }
  Check 'and from there the folder it is in' { (Get-Panel) -and -not (Open) }
  if (Get-Panel) { [In]::Tap(27); $t.Restart(); while ((Get-Panel) -and $t.ElapsedMilliseconds -lt 3000) { Start-Sleep -Milliseconds 40 } }
  Close-Search
  $why = Show-Toast; $what = 'what is started comes to the front, also while a notification is on screen'
  if ($why) { "SKIPPED  $what`: $why" } else {
    Start-Process $exe -ArgumentList "`"$cfg`" --search numbat" -Wait
    $t.Restart(); while (@(Found)[0] -ne 'Numbat' -and $t.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 60 }
    if ([In]::SearchFront($app.Id)) { [In]::Tap(13) }
    Check $what { Test-NumbatFront }; Clear-Toasts; Stop-Numbat; Start-Sleep -Milliseconds 400
  }
  $why = Show-Toast; $what = 'the hotkey works while a notification has the front'
  Start-Process $exe -ArgumentList "`"$cfg`" --search okapi" -Wait; if ([In]::SearchFront($app.Id)) { [In]::Tap(13) }
  Check 'a message says so if something cannot be started' { [Desk]::Front() -like "#32770 'NeatWindows' of NeatWindows*" }
  if ([Desk]::Front() -like '#32770*') { [In]::Tap(13) }   # Windows then gives the front to a notification, and nobody but the user can take it back
  if ($why) { "SKIPPED  $what`: $why" } else {
    $t.Restart(); while ([Desk]::Front() -like '#32770*' -and $t.ElapsedMilliseconds -lt 3000) { Start-Sleep -Milliseconds 40 }; Start-Sleep -Milliseconds 200
    $has = [Desk]::Front(); Reveal; Check "$what ($has)" { $has -like '*ShellExperienceHost*' -and (Shown) }
    Clear-Toasts; [In]::Click($bx, $by, $false); Gone }

  Start-Process $exe -ArgumentList "`"$cfg`" --folder `"zz NW two`"" -Wait
  $t.Restart(); while (-not (Get-Panel) -and $t.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 60 }; Start-Sleep -Milliseconds 500
  if ([Desk]::GetForegroundWindow() -eq (Get-Panel)) { [In]::Type('zebra', 10); Start-Sleep -Milliseconds 300; Shot 'not-in-folder'; [In]::Tap(13) }
  Check 'from an opened folder, Enter searches everywhere' { (Typed) -ceq 'zebra' -and @(Found)[0] -eq 'Zebra notes.txt' }
  Check 'and that folder closes' { -not (Get-Panel) }
  Close-Search; Gone

  Write-Settings @{ typeToSearch = $false }; Start-Sleep -Milliseconds 1700   # it looks at the file every second
  Reveal; Start-Sleep -Milliseconds 250; [In]::Type('zebra', 0); Start-Sleep -Milliseconds 700
  Check 'turned off in the settings, typing is left to the desktop' ((Shown) -and -not (Open))

  # Going to another program with the keyboard. Last, because on a PC in use it could bring up a window of somebody.
  Gone; Start-Process $exe -ArgumentList "`"$cfg`" --search numbat" -Wait
  $t.Restart(); while (@(Found)[0] -ne 'Numbat' -and $t.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 60 }
  if ([In]::SearchFront($app.Id)) { [In]::Tap(13) }
  Check 'a program that is started comes to the front' { Test-NumbatFront }
  if (Test-NumbatFront) {
    # From the desktop: opened over a program, the search was always told that it lost the front. From the desktop it never was.
    foreach ($spot in @($bx, $by), @(400, 700), @(1500, 300), @(1200, 950)) { if (-not (Test-DesktopFront)) { [Desk]::Click($spot[0], $spot[1]) | Out-Null; Start-Sleep -Milliseconds 300 } }
    if (-not (Test-DesktopFront)) { throw 'the desktop did not come to the front' }
    Start-Process $exe -ArgumentList "`"$cfg`" --search zebra" -Wait; Check 'the search opens while a program is open' { [In]::SearchFront($app.Id) }
    Start-Sleep -Milliseconds 700   # in its first half second it holds on to the keyboard
    [In]::Key(0x12, $false); Start-Sleep -Milliseconds 40; [In]::Tap(9); Start-Sleep -Milliseconds 200; [In]::Key(0x12, $true)
    Check 'Alt+Tab to another window closes it' { -not (Open) -and (Test-NumbatFront) }
  }
  Stop-Numbat
  Check 'no errors logged' (-not (Test-Path "$cfg.errors.log"))
} finally {
  foreach ($k in 0x87, 0x10, 0x11, 0x12) { [In]::Key($k, $true) }
  Clear-Toasts; Stop-Numbat; Stop-App $app
  Remove-TestFiles; Restore-Icons; Restore-Windows
  if (Test-Path "$cfg.errors.log") { Get-Content "$cfg.errors.log" -TotalCount 6 }
  "failed: $script:failed; pictures in $work"
}
exit [int]($script:failed -gt 0)
