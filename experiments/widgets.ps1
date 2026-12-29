# Widgets on the real desktop: both ways of showing, staying above the desktop and below apps, every
# preset, typing, dragging, restarts and bad settings. Leaves pictures in the work folder.
# -part runs only some of it, such as -part cases or -part "show,content". The parts do not need each other,
# but they share the mouse, so never run two at once.
#   show     showing and hiding, staying on the desktop, typing, dragging, a restart
#   content  timer, stopwatch, to-do list, followed file, the menu, a folder dropped on a widget
#   cases    what went wrong once: hanging scripts, pictures, a very long note, removing, the launcher
#   follow   a launcher follows a renamed file, the corner mark resizes
#   bad      values that make no sense
#   gallery  the settings window: searching, every preset, the Discord guide, own presets
#   sets     the sets of widgets, and the light theme
param([string]$part = 'all')
$parts = 'show', 'content', 'cases', 'follow', 'bad', 'gallery', 'sets'
$wanted = if ($part -eq 'all') { $parts } else { @($part -split '[, ]+' | Where-Object { $_ }) }
foreach ($p in $wanted) { if ($p -notin $parts) { "unknown part '$p'; use: $($parts -join ', ')"; exit 1 } }
if (-not $wanted) { 'no part given'; exit 1 }
$ErrorActionPreference = 'Stop'; $clock = [Diagnostics.Stopwatch]::StartNew()
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
. "$PSScriptRoot\desktop.ps1"
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class In {
  delegate bool P(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct PT { public int x, y; }
  [StructLayout(LayoutKind.Sequential)] public struct RC { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PT p);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RC r);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte s, uint f, IntPtr e);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  public static RC Rect(IntPtr h) { RC r; GetWindowRect(h, out r); return r; }
  public static int Windows(uint pid) { int n = 0; EnumWindows((h,l) => { uint p; GetWindowThreadProcessId(h, out p); if (p==pid && IsWindowVisible(h)) n++; return true; }, IntPtr.Zero); return n; }
  public static RC[] Rects(uint pid) { var all = new System.Collections.Generic.List<RC>(); EnumWindows((h,l) => { uint p; GetWindowThreadProcessId(h, out p); if (p==pid && IsWindowVisible(h)) all.Add(Rect(h)); return true; }, IntPtr.Zero); return all.ToArray(); }
  public static uint At(int x, int y) { uint p; GetWindowThreadProcessId(WindowFromPoint(new PT { x=x, y=y }), out p); return p; }
}
"@
[In]::SetProcessDPIAware() | Out-Null
# Every place in this script is in the units of config.json, not in pixels: at 125% they differ.
$scale = Get-Scale; $units = [Windows.Forms.Screen]::PrimaryScreen.Bounds
if ($units.Width / $scale -lt 1900 -or $units.Height / $scale -lt 1050) {
  $small = @($wanted | Where-Object { $_ -notin 'show', 'gallery' })
  if ($small) { "SKIPPED: at this scaling the screen is too small for: $($small -join ', ')"; $wanted = @($wanted | Where-Object { $_ -notin $small }) }
  if (-not $wanted) { exit 2 }
}
if (-not (Wait-Idle 8 60)) { 'SKIPPED: the PC is in use'; exit 2 }
$exe = "$PSScriptRoot\NeatWindows-test.exe"; $work = Join-Path $env:TEMP 'neatwindows-widgets'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$work = (New-Item -ItemType Directory $work).FullName; $cfg = "$work\config.json"
$script:failed = 0
function WaitFor($test, $ms = 8000) { $t = [Diagnostics.Stopwatch]::StartNew(); do { try { $ok = & $test } catch { $ok = $false }; if (-not $ok) { Start-Sleep -Milliseconds 100 } } while (-not $ok -and $t.ElapsedMilliseconds -lt $ms); [bool]$ok }
# Passes as soon as the test is true. So before a check that something did NOT happen, first wait for a sign
# that it could have, or a fixed time.
function Check($what, $test, $ms = 8000) { $ok = WaitFor $test $ms; if (-not $ok) { $script:failed++; $what += "  [in front: $([Desk]::Front())]" }; "{0}  {1}" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what }
function WidgetOf($id) { (Config).widgets | Where-Object id -eq $id }
function Key($vk, $up) { [In]::keybd_event($vk, 0, $(if ($up) { 2 } else { 0 }), [IntPtr]::Zero); Start-Sleep -Milliseconds 30 }
function Tap($vk) { Key $vk; Key $vk $true }
function To($x, $y) { [In]::SetCursorPos([int]($x * $scale), [int]($y * $scale)) | Out-Null; Start-Sleep -Milliseconds 60 }
function Btn($f) { [In]::mouse_event($f, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 80 }
function Click($x, $y) { To $x $y; Btn 2; Btn 4; Start-Sleep -Milliseconds 250 }
function Drag($x, $y, $x2, $y2) { To $x $y; Btn 2; foreach ($n in 1..12) { To ([int]($x + ($x2 - $x) * $n / 12)) ([int]($y + ($y2 - $y) * $n / 12)) }; Start-Sleep -Milliseconds 200; Btn 4; Start-Sleep -Milliseconds 400 }
function Reveal { Tap 0x87; Start-Sleep -Milliseconds 500 }
function Shot($n) { Start-Sleep -Milliseconds 300; $s = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $b = New-Object Drawing.Bitmap $s.Width, $s.Height; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0,0,0,0,$b.Size); $b.Save("$work\$n.png"); $g.Dispose(); $b.Dispose() }
function Ours($x, $y) { [In]::At([int]($x * $scale), [int]($y * $scale)) -eq $script:app.Id }
# Waits until the program runs and has this many windows on screen.
function Start-Copy($windows = 0) { $script:app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru; Wait-Started $cfg
  if (-not (WaitFor { [In]::Windows($script:app.Id) -ge $windows } 20000)) { "      only $([In]::Windows($script:app.Id)) of $windows windows came up" }
  Start-Sleep -Milliseconds 400 }
function Write-Config($o) { [IO.File]::WriteAllText($cfg, ($o | ConvertTo-Json -Depth 6)) }

$A = [Windows.Automation.AutomationElement]; $all = [Windows.Automation.TreeScope]::Descendants
# Waits for it: it can take seconds to come up on a slow PC.
function Window { $t = [Diagnostics.Stopwatch]::StartNew(); while (-not ($e = $A::RootElement.FindFirst('Children', (New-Object Windows.Automation.AndCondition (New-Object Windows.Automation.PropertyCondition $A::ProcessIdProperty, $script:app.Id), (New-Object Windows.Automation.PropertyCondition $A::NameProperty, 'NeatWindows settings')))) -and $t.ElapsedMilliseconds -lt 10000) { Start-Sleep -Milliseconds 50 }; $e }
function Named($name, $in = (Window), $type) { $c = New-Object Windows.Automation.PropertyCondition $A::NameProperty, $name; if ($type) { $c = New-Object Windows.Automation.AndCondition $c, (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::$type)) }; $t = [Diagnostics.Stopwatch]::StartNew(); while (-not ($e = $in.FindFirst($all, $c)) -and $t.ElapsedMilliseconds -lt 3000) { Start-Sleep -Milliseconds 50 }; if (-not $e) { throw "no control '$name'" }; $e }
function Pick($list, $item) { (Named $item (Named $list (Window) List) ListItem).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 300 }
function Press($name) { (Named $name (Window) Button).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 100 }
function Close-Settings { (Window).GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close(); Start-Sleep -Milliseconds 400 }
function Shot-Window($n) { Start-Sleep -Milliseconds 400; $h = [IntPtr](Window).Current.NativeWindowHandle; $r = [In]::Rect($h); $b = New-Object Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T); $g = [Drawing.Graphics]::FromImage($b); $dc = $g.GetHdc(); [In]::PrintWindow($h, $dc, 2) | Out-Null; $g.ReleaseHdc($dc); $b.Save("$work\$n.png"); $g.Dispose(); $b.Dispose() }

# What is in the widgets, by the names a screen reader gets.
function Widgets-Named($name) {
  foreach ($w in $A::RootElement.FindAll('Children', (New-Object Windows.Automation.PropertyCondition $A::ProcessIdProperty, $script:app.Id))) {
    $e = $w.FindFirst($all, (New-Object Windows.Automation.PropertyCondition $A::NameProperty, $name)); if ($e) { return $e } } }
function Invoke-Named($name) { (Widgets-Named $name).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 300 }
function Middle($name) { $r = (Widgets-Named $name).Current.BoundingRectangle; @([int](($r.X + $r.Width / 2) / $scale), [int](($r.Y + $r.Height / 2) / $scale)) }
function Pixel($x, $y) { $b = New-Object Drawing.Bitmap 1, 1; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen([int]($x * $scale), [int]($y * $scale), 0, 0, $b.Size); $c = $b.GetPixel(0, 0); $g.Dispose(); $b.Dispose(); "$($c.R),$($c.G),$($c.B)" }
function Pings { @(Get-CimInstance Win32_Process -Filter "Name='PING.EXE'" | Where-Object CommandLine -like '*-n 97 *').Count }

# Two widgets, one of each way of showing. The note is for typing in.
$look = @{ theme = 'dark' }
$base = @{ hotkey = @('F24'); holdMs = 0; visibleSeconds = 1.5; folders = @(); look = $look; taskbar = @{ city = '' }
  widgets = @(
    @{ id = 'stays'; kind = 'note'; x = 400; y = 300; show = 'always' },
    @{ id = 'hides'; kind = 'date'; x = 800; y = 300; show = 'folders' }) }
$cover = $null
try {
  if ('show' -in $wanted) {
    Write-Config $base
    Show-Desktop
    Start-Copy 1
    Check 'an always-shown widget is there at start' { Ours 500 380 }
    Check 'a folder widget is not' { -not (Ours 880 370) }
    Reveal
    Check 'the hotkey shows the folder widget' { Ours 880 370 }
    To 100 900
    Check 'and it hides again with the folders' { -not (Ours 880 370) }
    Check 'while the other stays' { Ours 500 380 }

    # Staying above the desktop.
    Click 500 380; Click 1100 700; Start-Sleep -Milliseconds 300
    Check 'clicking the widget and then the desktop leaves it in front' { Ours 500 380 }
    $shellApp.ToggleDesktop(); Start-Sleep -Milliseconds 900
    Check 'after Win+D' { Ours 500 380 }
    $shellApp.ToggleDesktop(); Start-Sleep -Milliseconds 900
    Show-Desktop
    Check 'and after Win+D again' { Ours 500 380 }
    # An app window covers it.
    $cover = New-Object Windows.Forms.Form
    $cover.Text = 'zz NW cover'; $cover.StartPosition = 'Manual'; $cover.Location = New-Object Drawing.Point 300, 200; $cover.Size = New-Object Drawing.Size 500, 400
    $cover.Show(); $cover.Activate(); [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 600; [Windows.Forms.Application]::DoEvents()
    Check 'an app window covers it' { [Windows.Forms.Application]::DoEvents(); -not (Ours 500 380) }
    $cover.Close(); $cover = $null
    Show-Desktop

    # Typing.
    Click 500 380
    foreach ($c in 0x48, 0x45, 0x4A) { Tap $c }
    Check 'typing in a note is saved' { (WidgetOf 'stays').options.text -eq 'hej' }
    Check 'and survives a reload of the file' { $o = Config; $o.visibleSeconds = 2; Write-Config $o; Start-Sleep -Milliseconds 2500; (WidgetOf 'stays').options.text -eq 'hej' }
    Click 1100 700
    Check 'the folder widget still follows after that' { Reveal; (Ours 880 370) }
    To 100 900; WaitFor { -not (Ours 880 370) } | Out-Null

    # Dragging: by the edge of the note, past the text.
    $before = WidgetOf 'stays'
    Drag 500 310 506 710
    Check "dragging moves it and remembers the place ($((WidgetOf 'stays').x), $((WidgetOf 'stays').y))" { (WidgetOf 'stays').y -gt $before.y + 200 }
    $moved = WidgetOf 'stays'
    Stop-App $app
    Start-Copy 1; Show-Desktop
    Check 'it is there again after a restart' { $w = WidgetOf 'stays'; $w.y -eq $moved.y -and (Ours ([int]$w.x + 100) ([int]$w.y + 80)) }
    Check 'no errors logged' { -not (Test-Path "$cfg.errors.log") }
    Stop-App $app
  }

  if ('content' -in $wanted) {
    # What is in the widgets: a timer that runs while hidden, a to-do list, a followed file and the menu.
    $note = "$work\followed.txt"; [IO.File]::WriteAllText($note, "first line")
    Write-Config @{ hotkey = @('F24'); visibleSeconds = 30; folders = @(@{ name = 'zz NW one'; x = 1500; y = 700; apps = @() }); look = $look; taskbar = @{ city = 'Oslo'; panel = $true }
      widgets = @(
        @{ id = 'tea'; kind = 'timer'; x = 1700; y = 900; show = 'folders'; options = @{ state = 'running'; end = "$([DateTime]::UtcNow.AddSeconds(8).Ticks)"; sound = 'False' } },
        @{ id = 'watch'; kind = 'timer'; x = 400; y = 300; options = @{ mode = 'stopwatch' } },
        @{ id = 'list'; kind = 'todo'; x = 700; y = 300 },
        @{ id = 'file'; kind = 'textfile'; x = 1000; y = 300; options = @{ path = $note } }) }
    Start-Copy 3; Show-Desktop
    Check 'the followed file is shown' { Widgets-Named 'first line' }
    [IO.File]::WriteAllText($note, "second line")
    Check 'and its changes' { Widgets-Named 'second line' }
    Check "a timer that ran out while hidden is reset" { -not (WidgetOf 'tea').options.state } 15000
    $p = Middle 'Start or pause'; Click $p[0] $p[1]
    Check 'the stopwatch starts' { (WidgetOf 'watch').options.state -eq 'running' }
    Start-Sleep 2; Click $p[0] $p[1]
    Check "and pauses with the time counted ($((WidgetOf 'watch').options.counted))" { $o = (WidgetOf 'watch').options; $o.state -eq 'paused' -and [double]$o.counted -ge 1.5 }
    $p = Middle 'New task'; Click $p[0] $p[1]
    foreach ($c in 0x41, 0x42) { Tap $c }; Tap 13
    Check 'a task is added' { (WidgetOf 'list').options.items -eq '0 ab' }
    $p = Middle 'Done: ab'; Click $p[0] $p[1]
    Check 'and ticked off' { (WidgetOf 'list').options.items -eq '1 ab' }
    # The menu of a widget.
    To 1150 320; Btn 8; Btn 16; Start-Sleep -Milliseconds 500
    Shot 'widget-menu'
    $p = Middle 'Size'; To $p[0] $p[1]; Start-Sleep -Milliseconds 700
    $p = Middle 'Large'; Click $p[0] $p[1]
    Check 'its menu changes the size' { (WidgetOf 'file').scale -eq 130 }
    # A folder dropped on a widget moves beside it.
    Reveal; Drag 1546 742 500 340
    Check "a folder is not left on a widget ($((Config).folders[0].x), $((Config).folders[0].y))" {
      $f = (Config).folders[0]; $w = WidgetOf 'watch'
      -not ($f.x + 91 -gt $w.x -and $f.x -lt $w.x + 211 -and $f.y + 112 -gt $w.y -and $f.y -lt $w.y + 151) }
    $before = [In]::Windows($app.Id)
    Start-Process $exe -ArgumentList "`"$cfg`" --panel" -Wait; WaitFor { [In]::Windows($app.Id) -gt $before } 3000 | Out-Null; Start-Sleep -Milliseconds 700
    Shot 'quick-panel'; Tap 27
    Check 'no errors logged' { -not (Test-Path "$cfg.errors.log") }
    Stop-App $app
  }

  if ('cases' -in $wanted) {
    # Cases that went wrong once: clicking a picture, Alt+F4, a very long note, removing, the menu of a
    # text field, a timer changed while running, scripts, the launcher and drops from a folder.
    $pics = "$work\pics"; New-Item -ItemType Directory $pics | Out-Null
    foreach ($c in @{ n = 'a'; c = [Drawing.Color]::Red }, @{ n = 'b'; c = [Drawing.Color]::Blue }) {
      $b = New-Object Drawing.Bitmap 260, 190; $g = [Drawing.Graphics]::FromImage($b); $g.Clear($c.c); $g.Dispose(); $b.Save("$pics\$($c.n).png"); $b.Dispose() }
    [IO.File]::WriteAllText("$work\say.ps1", "'from the script'")
    # One that hangs, with a program of its own running.
    [IO.File]::WriteAllText("$work\hang.bat", "@echo started`r`n@ping -n 97 127.0.0.1 >nul`r`n")
    [IO.File]::WriteAllText("$work\run.bat", "@echo ran> `"$work\launched.txt`"")
    $long = 'x' * 2500000
    Write-Config @{ hotkey = @('F24'); visibleSeconds = 30; look = $look; taskbar = @{ city = '' }
      folders = @(@{ id = 'f1'; name = 'zz NW one'; x = 100; y = 700; apps = @("$env:WINDIR\System32\notepad.exe", "$env:WINDIR\System32\calc.exe") })
      widgets = @(
        @{ id = 'pic'; kind = 'photos'; x = 400; y = 100; options = @{ folder = $pics; shuffle = 'False'; seconds = '600' } },
        @{ id = 'long'; kind = 'note'; x = 800; y = 100; options = @{ text = $long } },
        @{ id = 'say'; kind = 'script'; x = 1100; y = 100; options = @{ script = "$work\say.ps1" } },
        @{ id = 'dock'; kind = 'launcher'; x = 1500; y = 100; options = @{ items = "$work\run.bat" } },
        @{ id = 'turn'; kind = 'timer'; x = 1800; y = 100; options = @{ mode = 'timer'; for = 'stopwatch'; state = 'running'; since = "$([DateTime]::UtcNow.Ticks)" } },
        @{ id = 'cal'; kind = 'calendar'; x = 400; y = 500 },
        @{ id = 'hang'; kind = 'script'; x = 1100; y = 500; options = @{ script = "$work\hang.bat"; seconds = '600' } }) }
    Start-Copy 7; Show-Desktop
    Check 'a script that hangs has started its program' { (Pings) -eq 1 }
    $hung = [Diagnostics.Stopwatch]::StartNew()   # looked at again below, after its 20 seconds
    Check 'a note of 2.5 million characters loads and saves' { -not $app.HasExited -and (WidgetOf 'long').options.text.Length -eq 2500000 }
    Check 'a script is run and its words shown' { Widgets-Named 'from the script' }
    Check 'a stopwatch turned into a timer does not ring' { (Widgets-Named 'Start or pause') -and (Widgets-Named '25:00') }
    Check 'the photo frame shows the first picture' { (Pixel 530 195) -eq '255,0,0' }
    Click 530 195
    Check "a click shows the next one ($(Pixel 530 195))" { (Pixel 530 195) -eq '0,0,255' }
    Invoke-Named 'Next month'
    $next = [DateTime]::Today.AddMonths(1).ToString('MMMM yyyy', [Globalization.CultureInfo]::CurrentCulture)
    Check 'the calendar goes to the next month' { Widgets-Named $next }
    Click 530 195
    Key 0x12; Tap 0x73; Key 0x12 $true; Start-Sleep -Milliseconds 700
    Check 'Alt+F4 does not close a widget' { [In]::Windows($app.Id) -eq 7 -and (Ours 530 195) }
    Invoke-Named $(if (Widgets-Named 'run') { 'run' } else { 'run.bat' })
    Check 'the launcher starts its file' { Test-Path "$work\launched.txt" }
    # The menu of a text field, then removing what holds text.
    Show-Desktop
    To 900 180; Btn 8; Btn 16; Start-Sleep -Milliseconds 600
    Check 'right-clicking text gives editing entries and the widget menu' { (Widgets-Named 'Paste') -and (Widgets-Named 'Remove widget') }
    $p = Middle 'Remove widget'; To $p[0] $p[1]; Start-Sleep -Milliseconds 700
    Check 'removing a written note asks once more' { (WidgetOf 'long') -and (Widgets-Named 'Remove it and what is in it') }
    $p = Middle 'Remove it and what is in it'; Click $p[0] $p[1]
    Check 'and then removes it' { -not (WidgetOf 'long') }
    # From an opened folder onto the launcher: the app stays in the folder too.
    Reveal; To 146 742; Btn 2; Btn 4; Btn 2; Btn 4; Start-Sleep 1
    $icon = Get-App 'Notepad' | ForEach-Object { [int]($_ / $scale) }
    Drag $icon[0] $icon[1] 1640 180
    Check 'an app dragged onto a launcher is added to it' { (WidgetOf 'dock').options.items -like '*notepad.exe*' }
    Check 'and stays in its folder' { (Config).folders[0].apps.Count -eq 2 }
    Check 'after 20 seconds the program the script started is ended' { (Pings) -eq 0 } ([Math]::Max(3000, 26000 - $hung.ElapsedMilliseconds))
    Check 'and the widget says it was stopped' { Widgets-Named "started`n(stopped after 20 seconds)" }
    Shot 'fixes'
    Check 'no errors logged' { -not (Test-Path "$cfg.errors.log") }
    Tap 27; Start-Sleep -Milliseconds 600   # the file is not reloaded while a folder is open
    $o = Config; ($o.widgets | Where-Object id -eq 'say').options.script = 'C:\logs\a|b<c>.ps1'; ($o.widgets | Where-Object id -eq 'hang').options.seconds = '5'; Write-Config $o
    Check 'the hanging one runs again' { (Pings) -eq 1 }
    Start-Process $exe -ArgumentList "`"$cfg`" --settings" -Wait
    Pick 'Pages' 'Widgets'
    Check 'the bad path was loaded' { Widgets-Named 'a|b<c>.ps1' }
    Check 'a path with characters no file can have still lists the widgets' { (Named 'Your widgets' (Window) List) -and -not (Test-Path "$cfg.errors.log") }
    Stop-App $app
    Check 'closing NeatWindows ends a running script and its program' { (Pings) -eq 0 }
  }

  if ('follow' -in $wanted) {
    # A launcher follows a file renamed in a folder, and the corner mark resizes.
    $desk = [Environment]::GetFolderPath('Desktop')
    if (Get-ChildItem $desk -Force | Where-Object Name -like 'zz NW*') { throw 'leftover zz NW files on the desktop' }
    [IO.File]::WriteAllText("$desk\zz NW ren.txt", '')
    Write-Config @{ hotkey = @('F24'); visibleSeconds = 30; look = $look; taskbar = @{ city = '' }
      folders = @(@{ id = 'f1'; name = 'zz NW one'; x = 100; y = 700; apps = @("$desk\zz NW ren.txt", "$env:WINDIR\System32\calc.exe") })
      widgets = @(
        @{ id = 'dock'; kind = 'launcher'; x = 1500; y = 100; options = @{ items = "$desk\zz NW ren.txt" } },
        @{ id = 'size'; kind = 'note'; x = 800; y = 300 }) }
    Start-Copy 2; Show-Desktop
    $r = [In]::Rect([IntPtr](Widgets-Named 'Widget: Note' | ForEach-Object { [Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($_).Current.NativeWindowHandle }))
    if ($r.R -eq 0) { $r = [In]::Rects($app.Id) | Where-Object { $_.L -eq [int](800 * $scale) } | Select-Object -First 1 }
    $right = $r.R / $scale; $bottom = $r.B / $scale
    To ($right - 14) ($bottom - 14); Start-Sleep -Milliseconds 300
    Drag ($right - 14) ($bottom - 14) ($right + 106) ($bottom + 66)
    Check "dragging the corner mark resizes a note ($((WidgetOf 'size').width) x $((WidgetOf 'size').height))" { $w = WidgetOf 'size'; $w.width -ge 340 -and $w.height -ge 250 -and $w.x -eq 800 }
    Reveal; To 146 742; Btn 2; Btn 4; Btn 2; Btn 4; Start-Sleep 1
    $icon = Get-App $(if (Find-InPanel 'zz NW ren') { 'zz NW ren' } else { 'zz NW ren.txt' }) | ForEach-Object { [int]($_ / $scale) }
    Click $icon[0] $icon[1]; Tap 0x71; Start-Sleep -Milliseconds 300
    foreach ($c in 0x5A, 0x32) { Tap $c }; Tap 13
    Check 'a launcher follows a file renamed in a folder' { (WidgetOf 'dock').options.items -like '*\z2.txt' }
    Tap 27; Start-Sleep -Milliseconds 500
    Check 'no errors logged' { -not (Test-Path "$cfg.errors.log") }
    Start-Process $exe -ArgumentList "`"$cfg`" --restore" -Wait; Start-Sleep -Milliseconds 500
    Stop-App $app
    Remove-FromDesktop "$desk\z2.txt", "$desk\zz NW ren.txt"
  }

  if ('bad' -in $wanted) {
    # Values that make no sense, and a kind from a later version.
    Write-Config @{ hotkey = @('F24'); visibleSeconds = 1.5; folders = @(); look = $look
      widgets = @(
        @{ id = 'x'; kind = 'clock'; x = 99999; y = -5000; show = 'sometimes'; scale = 9000; back = 'velvet'; opacity = 700; color = 'red' },
        @{ id = 'x'; kind = 'from-the-future'; x = 10; y = 10; options = @{ keep = 'me' } },
        $null,
        @{ kind = 'countdown'; x = 500; y = 500; options = @{ date = 'soon' } },
        @{ kind = 'timer'; x = 700; y = 500; options = @{ state = 'running'; end = 'abc'; minutes = '-4' } },
        @{ kind = 'system'; x = 900; y = 500; options = @{ cpu = 'maybe' } },
        @{ kind = 'textfile'; x = 1100; y = 500; options = @{ path = 'Q:\nowhere\x.txt' } },
        @{ kind = 'photos'; x = 1400; y = 500; options = @{ folder = 'Q:\nowhere' } },
        @{ kind = 'worldclock'; x = 1700; y = 500; options = @{ cities = 'Atlantis, Oslo' } }) }
    Start-Copy 7; Show-Desktop; Start-Sleep -Milliseconds 1500   # time to go wrong
    Check 'bad values do not stop it' { -not $app.HasExited -and [In]::Windows($app.Id) -eq 7 }
    Check 'they are put right in the file' { $w = (Config).widgets[0]; $w.show -eq 'always' -and $w.scale -eq 250 -and $w.back -eq 'card' -and $w.opacity -eq 100 -and -not $w.color }
    Check 'an unknown kind is kept' { ((Config).widgets | Where-Object kind -eq 'from-the-future').options.keep -eq 'me' }
    Check 'and two widgets never share an id' { $ids = (Config).widgets.id; ($ids | Select-Object -Unique).Count -eq $ids.Count }
    Shot 'bad'
    Check 'no errors logged' { -not (Test-Path "$cfg.errors.log") }
    Stop-App $app
  }

  if ('gallery' -in $wanted) {
    # Every preset, added through the settings window.
    Write-Config @{ hotkey = @('F24'); visibleSeconds = 1.5; folders = @(); look = $look; taskbar = @{ city = 'Oslo' } }
    Start-Copy
    Start-Process $exe -ArgumentList "`"$cfg`" --settings" -Wait
    Check 'the settings window opens' { Window }
    Pick 'Pages' 'Widgets'
    Shot-Window 'gallery-dark'
    # Searching, and the groups that drop down.
    function Has($name) { [bool](Window).FindFirst($all, (New-Object Windows.Automation.PropertyCondition $A::NameProperty, $name)) }
    # A card that is hidden is still listed, but as off the screen.
    function Visible($name) { $e = (Window).FindFirst($all, (New-Object Windows.Automation.PropertyCondition $A::NameProperty, $name)); [bool]$e -and -not $e.Current.IsOffscreen }
    function Search($text) { (Named 'Search widgets' (Window) Edit).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($text); Start-Sleep -Milliseconds 200 }
    Check 'the groups start closed' { (Visible 'Category Time') -and -not (Visible 'Add Digital clock') }
    Search 'sticky'
    Check 'a search finds a preset in a closed group' { (Visible 'Add Sticky note') -and -not (Visible 'Add Digital clock') -and -not (Visible 'Category Time') }
    Shot-Window 'search-dark'
    Press 'Add Sticky note'
    Check 'and keeps the search after adding it' { (Named 'Search widgets' (Window) Edit).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -eq 'sticky' -and (Visible 'Add Sticky note') }
    Search 'todo'
    Check 'other words for a widget find it' { Visible 'Add To-do list' }
    Search 'music'
    Check 'such as music' { (Visible 'Add Spotify') -and (Visible 'Add Media controls') }
    Search 'zzzz'
    Check 'a search with no match says so' { (Visible 'No widgets match. Try another word.') -and -not (Visible 'Add Sticky note') }
    Search ''
    Check 'clearing it closes the groups again' { (Visible 'Category Time') -and -not (Visible 'Add Sticky note') -and -not (Visible 'Add Digital clock') }
    Write-Config @{ hotkey = @('F24'); visibleSeconds = 1.5; folders = @(); look = $look; taskbar = @{ city = 'Oslo' } }
    Start-Sleep -Milliseconds 2500
    foreach ($c in 'Time', 'Weather', 'Performance', 'Notes', 'Media', 'Apps and messages', 'Other') { Press "Category $c" }
    Shot-Window 'groups-dark'
    $names = (Window).FindAll($all, (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::Button))) |
      ForEach-Object { $_.Current.Name } | Where-Object { $_ -like 'Add *' -and $_ -notlike 'Add set*' -and $_ -ne 'Add widgets' }
    "presets in the gallery: $($names.Count)"
    foreach ($n in $names) { Press $n }
    Check "every preset makes a widget ($($names.Count))" { (Config).widgets.Count -eq $names.Count -and $names.Count -ge 25 }
    Start-Sleep 4
    Check 'no errors logged' { -not (Test-Path "$cfg.errors.log") }
    Pick 'Widgets tab' "Your widgets ($($names.Count))"
    Shot-Window 'yours-dark'
    # Every widget has a settings page.
    $items = (Named 'Your widgets' (Window) List).FindAll($all, (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::ListItem)))
    $i = 0
    foreach ($item in $items) { $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 50; if ($i++ -eq 0) { Shot-Window 'detail-dark' } }
    Check 'and every one can be opened there' { -not (Test-Path "$cfg.errors.log") }
    # The guide that connects Discord, up to the last step, which would talk to the real app.
    $rows = (Named 'Your widgets' (Window) List).FindAll($all, (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::ListItem)))
    ($rows | Where-Object { $_.Current.Name -like 'Discord*' } | Select-Object -First 1).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 400
    Press 'Set up Discord'
    function Guide { $A::RootElement.FindFirst($all, (New-Object Windows.Automation.AndCondition (New-Object Windows.Automation.PropertyCondition $A::ProcessIdProperty, $script:app.Id), (New-Object Windows.Automation.PropertyCondition $A::NameProperty, 'Connect Discord'))) }
    function In-Guide($name) { Named $name (Guide) }
    function Do-Guide($name) { (In-Guide $name).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 400 }
    function Type-Guide($name, $text) { (In-Guide $name).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($text); Start-Sleep -Milliseconds 400 }
    function People { ((Config).widgets | Where-Object kind -eq 'discord' | Select-Object -First 1).options.people }
    function Type-Page($name, $text) { (Named $name (Window) Edit).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($text); Start-Sleep -Milliseconds 200 }
    function To-View($name) { (Named $name).SetFocus(); Start-Sleep -Milliseconds 200 }
    function Shot-Guide($n) { Start-Sleep -Milliseconds 400; $h = [IntPtr](Guide).Current.NativeWindowHandle; $r = [In]::Rect($h); $b = New-Object Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T); $g = [Drawing.Graphics]::FromImage($b); $dc = $g.GetHdc(); [In]::PrintWindow($h, $dc, 2) | Out-Null; $g.ReleaseHdc($dc); $b.Save("$work\$n.png"); $g.Dispose(); $b.Dispose() }
    Check 'the guide opens' { Guide }
    foreach ($n in 1..4) { Shot-Guide "guide-$n"; Do-Guide 'Next' }
    Check 'it waits for an application ID' { -not (In-Guide 'Next').Current.IsEnabled }
    Type-Guide 'Application ID' 'abc'
    Check 'and refuses a wrong one' { -not (In-Guide 'Next').Current.IsEnabled }
    Type-Guide 'Application ID' '123456789012345678'
    Check 'and takes a right one' { (In-Guide 'Next').Current.IsEnabled -and ((Config).widgets | Where-Object kind -eq 'discord').options.app -eq '123456789012345678' }
    Shot-Guide 'guide-5'; Do-Guide 'Next'
    Shot-Guide 'guide-developer'; Do-Guide 'Next'
    Type-Guide 'Message link' 'https://discord.com/channels/111111111111111111/222222222222222222'
    Check 'a link from a server is refused' { -not (In-Guide 'Add person').Current.IsEnabled }
    Type-Guide "Person's name" 'Alex'
    Type-Guide 'Message link' 'https://discord.com/channels/@me/333333333333333333/444444444444444444'
    Do-Guide 'Add person'
    Check 'a person is added' { (In-Guide 'Next').Current.IsEnabled -and ((Config).widgets | Where-Object kind -eq 'discord').options.people -like 'Alex = *333333333333333333*' }
    Shot-Guide 'guide-6'
    Do-Guide 'Next'; Start-Sleep 3
    Shot-Guide 'guide-7'
    Check 'the last step does not claim success for a made-up ID' { -not (Guide).FindFirst($all, (New-Object Windows.Automation.PropertyCondition $A::NameProperty, 'Connected. You are done.')) }
    Do-Guide 'Back'
    Do-Guide 'Remove Alex'
    Check 'and removed' { -not (In-Guide 'Next').Current.IsEnabled }
    Do-Guide 'Undo remove'
    Check 'and put back' { (People) -like 'Alex = *333333333333333333' }
    Do-Guide 'Remove Alex'
    Type-Guide 'Message link' 'https://discord.com/channels/@me/333333333333333333/444444444444444444'
    Do-Guide 'Next'
    Check 'a link that was not added yet is kept by Next, with the name from the library' { (People) -like 'Alex = *333333333333333333' }
    Do-Guide 'Back'; Do-Guide 'Remove Alex'
    Do-Guide 'Add Alex from library'; Check 'somebody who was removed is added again from the library' { (People) -like 'Alex = *333333333333333333' }
    Shot-Guide 'guide-library'; Do-Guide 'Remove Alex'
    (Guide).GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close(); Start-Sleep -Milliseconds 500
    # The same list on the page of the widget.
    Type-Page "Person's name" 'Sam'; Type-Page 'Message link' '555555555555555555'
    Press 'Add person'
    Check 'a person is added on the page of the widget' { (People) -like 'Sam = *555555555555555555' }
    Type-Page 'Name of Sam' 'Sam, my = friend'; To-View 'Message link'
    Check 'a new name is saved when the field is left' { (People) -like 'Sam  my   friend = *555555555555555555' }
    Type-Page 'Name of Sam  my   friend' 'Sam'; To-View 'Message link'
    foreach ($n in 1..9) { Type-Page "Person's name" $(if ($n -eq 4) { 'Somebody with a very long name that does not fit in the field at all, whatever the width' } else { "Person $n" }); Type-Page 'Message link' "https://discord.com/channels/@me/60000000000000000$n/1"; Press 'Add person' }
    Check 'ten people fit' { ((People) -split ',').Count -eq 10 -and (Named '10 of 10') }
    Check 'with ten, nobody can be added from the library' { -not (Named 'Add Alex from library').Current.IsEnabled }
    Type-Page 'Message link' '777777777777777777'
    Check 'and no more' { -not (Named 'Add person').Current.IsEnabled }
    Shot-Window 'people-ten-dark'
    Type-Page 'Message link' ''
    foreach ($n in 1..9) { Press $(if ($n -eq 4) { 'Remove Somebody with a very long name that does not fit in the field at all  whatever the width' } else { "Remove Person $n" }) }
    Check 'and they are removed again' { (People) -like 'Sam = *' -and (People) -notlike '*,*' }
    Check 'and all stay in the library' { ((Config).discordPeople -split ',').Count -eq 11 }
    To-View 'Add Person 1 from library'; Shot-Window 'people-library-dark'
    Press 'Forget Person 2'; Check 'the library forgets one' { ((Config).discordPeople -split ',').Count -eq 10 -and -not (Window).FindFirst($all, (New-Object Windows.Automation.PropertyCondition $A::NameProperty, 'Add Person 2 from library')) }
    Press 'Undo remove'; Check 'and Undo brings that one back' { ((Config).discordPeople -split ',').Count -eq 11 -and (Named 'Add Person 2 from library') }
    Press 'Add Person 1 from library'; Check 'one is added from it' { (People) -like 'Sam = *, Person 1 = *600000000000000001' }
    Press 'Remove Person 1'
    Press 'How do I get the link?'; To-View 'How do I get the link?'
    Shot-Window 'people-help-dark'
    # And on the page of the notifications, which shows the list of the widget.
    Pick 'Pages' 'Notifications'
    Check 'the notifications page has the guide too' { Named 'Set up Discord' }
    To-View 'Message link'; Shot-Window 'people-notifications-dark'
    Press 'Remove Sam'
    Check 'removing the last one there removes them from the widget' { -not (People) -and -not (Config).notifications.people }
    To-View 'Message link'; Shot-Window 'people-none-dark'
    Press 'Undo remove'
    Check 'and Undo puts them back in the widget' { (People) -like 'Sam = *' -and -not (Config).notifications.people }
    Press 'Use a separate list'; Press 'Remove Sam'; Start-Sleep -Milliseconds 400
    Check 'a separate list leaves the widget alone' { (People) -like 'Sam = *' }
    Pick 'Pages' 'Appearance'; Pick 'Theme' 'Light'; Pick 'Pages' 'Notifications'; To-View 'Message link'; Shot-Window 'people-light'
    Pick 'Pages' 'Appearance'; Pick 'Theme' 'Dark'
    Pick 'Pages' 'Widgets'
    $items = (Named 'Your widgets' (Window) List).FindAll($all, (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::ListItem)))
    $items[0].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 300
    $first = (Config).widgets[0].id
    Pick 'Show' 'With the folders'
    Check 'a widget is switched to hide with the folders' { (WidgetOf $first).show -eq 'folders' }
    Pick 'Background' 'None'; Check 'its background' { (WidgetOf $first).back -eq 'none' }
    Press 'Save as preset'; Check 'save as a preset' { (Config).presets.Count -eq 1 -and (Config).presets[0].back -eq 'none' }
    Pick 'Widgets tab' 'Add widgets'
    $n = (Config).widgets.Count; $mine = (Config).presets[0].name
    Press "Add preset: $mine"; Check 'and add from it' { (Config).widgets.Count -eq $n + 1 }
    Press "Delete preset: $mine"; Check 'and delete it' { (Config).presets.Count -eq 0 }
    Pick 'Widgets tab' "Your widgets ($($n + 1))"
    $last = (Named 'Your widgets' (Window) List).FindAll($all, (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::ListItem)))
    $last[$last.Count - 1].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 300
    Press 'Remove widget'; Press 'Confirm: Remove widget'
    Check 'all rows of the list read differently' { $r = (Named 'Your widgets' (Window) List).FindAll($all, (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::ListItem))) | ForEach-Object { $_.Current.Name }; ($r | Select-Object -Unique).Count -eq $r.Count }
    $items[0].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 300
    $count = (Config).widgets.Count
    Press 'Duplicate widget'; Check 'duplicate' { (Config).widgets.Count -eq $count + 1 }
    Press 'Remove widget'; Press 'Confirm: Remove widget'; Check 'remove' { (Config).widgets.Count -eq $count }
    Close-Settings
    Show-Desktop; To 100 900; WaitFor { [In]::Windows($app.Id) -eq $count - 1 } | Out-Null
    Shot 'presets-dark'
    Check 'the switched one hides with the folders' { [In]::Windows($app.Id) -eq $count - 1 }
    Reveal; Check "and shows with them ($([In]::Windows($app.Id)) of $count, in front: $([Desk]::Front()))" { [In]::Windows($app.Id) -eq $count }
    Stop-App $app
  }

  if ('sets' -in $wanted) {
    # The sets, and the light theme.
    Write-Config @{ hotkey = @('F24'); visibleSeconds = 1.5; folders = @(); look = @{ theme = 'light' }; taskbar = @{ city = 'Oslo' } }
    Start-Copy
    Start-Process $exe -ArgumentList "`"$cfg`" --settings" -Wait
    Check 'the settings window opens again' { Window }
    Pick 'Pages' 'Widgets'
    Press 'Category Time'
    Shot-Window 'gallery-light'
    foreach ($s in 'Everyday', 'Focus', 'Computer', 'Calm') { Press "Add set: $s" }
    Check 'the sets add their widgets' { (Config).widgets.Count -eq 10 }
    Close-Settings; Show-Desktop; To 100 900; Start-Sleep 4
    Shot 'sets-light'
    Check 'none of them overlap' {
      $r = @([In]::Rects($app.Id)); $hit = 0
      foreach ($i in 0..($r.Count - 1)) { foreach ($j in 0..($r.Count - 1)) { if ($i -lt $j -and $r[$i].L -lt $r[$j].R - 1 -and $r[$j].L -lt $r[$i].R - 1 -and $r[$i].T -lt $r[$j].B - 1 -and $r[$j].T -lt $r[$i].B - 1) { $hit++ } } }
      $r.Count -eq 10 -and $hit -eq 0 }
    Check 'no errors logged' { -not (Test-Path "$cfg.errors.log") }
  }

} finally {
  Key 0x87 $true; [In]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero)
  if ($cover) { $cover.Close() }
  if (Test-Path "$cfg.errors.log") { Get-Content "$cfg.errors.log" -TotalCount 30 }
  Stop-App $app
  Restore-Windows
}
"work: $work"
"$($wanted -join ', '): $($script:failed) failed, $([int]$clock.Elapsed.TotalSeconds) s"
if ($script:failed) { exit 1 }
