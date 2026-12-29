# Changes settings in the real settings window through UI Automation, and checks config.json.
# Does not touch "Start with Windows": that would replace the entry of the installed copy.
$ErrorActionPreference = 'Stop'; $clock = [Diagnostics.Stopwatch]::StartNew()
Add-Type -Path "$PSScriptRoot\..\DesktopView.cs"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
. "$PSScriptRoot\desktop.ps1"
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class In {
  delegate bool P(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RC { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RC r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte s, uint f, IntPtr e);
  public static RC Rect(IntPtr h) { RC r; GetWindowRect(h, out r); return r; }
  public static int Windows(uint pid) { int n = 0; EnumWindows((h,l) => { uint p; GetWindowThreadProcessId(h, out p); if (p==pid && IsWindowVisible(h)) n++; return true; }, IntPtr.Zero); return n; }
}
"@
[In]::SetProcessDPIAware() | Out-Null
[Windows.Forms.Cursor]::Position = New-Object Drawing.Point 300, 700   # folders stay while the mouse is over them
if (-not (Wait-Idle 5 25)) { 'SKIPPED: the PC is in use'; exit 2 }
$exe = "$PSScriptRoot\NeatWindows-test.exe"; $work = Join-Path $env:TEMP 'neatwindows-settings'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$work = (New-Item -ItemType Directory $work).FullName; $cfg = "$work\config.json"; $desk = [Environment]::GetFolderPath('Desktop')
if (Get-ChildItem $desk -Force | Where-Object Name -like 'zz NW*') { throw 'leftover zz NW files on the desktop' }
$script:failed = 0
function WaitFor($test) { $t = [Diagnostics.Stopwatch]::StartNew(); do { try { $ok = & $test } catch { $ok = $false }; if (-not $ok) { Start-Sleep -Milliseconds 80 } } while (-not $ok -and $t.ElapsedMilliseconds -lt 5000); [bool]$ok }
function Check($what, $test) { $ok = WaitFor $test; if (-not $ok) { $script:failed++; $what += "  [in front: $([Desk]::Front())]" }; "{0}  {1}" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what }
$A = [Windows.Automation.AutomationElement]; $all = [Windows.Automation.TreeScope]::Descendants
function Window { $A::RootElement.FindFirst('Children', (New-Object Windows.Automation.AndCondition (New-Object Windows.Automation.PropertyCondition $A::ProcessIdProperty, $app.Id), (New-Object Windows.Automation.PropertyCondition $A::NameProperty, 'NeatWindows settings'))) }
function Named($name, $in = (Window), $type) { $c = New-Object Windows.Automation.PropertyCondition $A::NameProperty, $name; if ($type) { $c = New-Object Windows.Automation.AndCondition $c, (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::$type)) }; $e = $in.FindFirst($all, $c); if (-not $e) { throw "no control '$name'" }; $e }
function Pick($list, $item) { (Named $item (Named $list (Window) List) ListItem).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 150 }
function Press($name) { (Named $name (Window) Button).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 150 }
function Slide($name, $to) { (Named $name (Window) Slider).GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).SetValue($to) }
function Flip($name) { (Named $name (Window) CheckBox).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep -Milliseconds 150 }
function Enter-Text($name, $text) { $e = Named $name (Window) Edit; $e.SetFocus(); $e.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($text); Key 13; Key 13 $true; Start-Sleep -Milliseconds 150 }
function Key($vk, $up) { [In]::keybd_event($vk, 0, $(if ($up) { 2 } else { 0 }), [IntPtr]::Zero); Start-Sleep -Milliseconds 30 }
function Shot($n) { Start-Sleep -Milliseconds 250; $h = [IntPtr](Window).Current.NativeWindowHandle; $r = [In]::Rect($h); $b = New-Object Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T); $g = [Drawing.Graphics]::FromImage($b); $dc = $g.GetHdc(); [In]::PrintWindow($h, $dc, 2) | Out-Null; $g.ReleaseHdc($dc); $b.Save("$work\$n.png"); $g.Dispose(); $b.Dispose() }

$sys = "$env:WINDIR\System32"
[IO.File]::WriteAllText($cfg, (@{ hotkey=@('F24'); holdMs=0; visibleSeconds=1; folders=@(@{ name='zz NW one'; x=700; y=500; apps=@("$sys\notepad.exe","$sys\calc.exe","$sys\mspaint.exe") }, @{ name='zz NW two'; x=850; y=500; apps=@("$sys\cmd.exe","$desk\zz NW old.txt"); color='#D9923B' }) } | ConvertTo-Json -Depth 5))
[IO.File]::WriteAllText("$desk\zz NW old.txt", ''); [IO.File]::WriteAllText("$desk\zz NW new.txt", '')
function Hidden($n) { [bool]((Get-Item "$desk\$n" -Force).Attributes -band 'Hidden') }
$app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru
try {
  Start-Sleep -Milliseconds 1200
  Start-Process $exe -ArgumentList "`"$cfg`" --settings" -Wait
  Check 'the settings window opens' { Window }
  Check 'and the folders show while it is open' { [In]::Windows($app.Id) -ge 3 }
  Shot 'general'
  Slide 'Hold time' 200; Slide 'Folders stay for' 3
  Check 'hold time and staying time are saved' { (Config).holdMs -eq 200 -and (Config).visibleSeconds -eq 3 }
  Slide 'Hold time' 0; Slide 'Folders stay for' 1
  # The hotkey: F23 and F22 together.
  (Window).SetFocus(); Press 'Hotkey'; Key 0x86; Key 0x85; Key 0x85 $true; Key 0x86 $true
  Check 'a new hotkey is recorded' { ((Config).hotkey -join '+') -eq 'F23+F22' }
  Press 'Hotkey'; Key 27; Key 27 $true; Check 'Esc keeps the old one' { ((Config).hotkey -join '+') -eq 'F23+F22' }
  Press 'Hotkey'; Key 0x87; Key 0x87 $true; Check 'and back again' { ((Config).hotkey -join '+') -eq 'F24' }

  Pick 'Pages' 'Appearance'; Shot 'appearance'
  Pick 'Theme' 'Light'; Check 'theme' { (Config).look.theme -eq 'light' }; Shot 'light'
  Pick 'Theme' 'Dark'; Enter-Text 'Accent colour' '#7A6FD0'; Check 'accent colour' { (Config).look.accent -eq '#7A6FD0' }
  Enter-Text 'Accent colour' 'nonsense'; Start-Sleep -Milliseconds 700; Check 'an invalid colour is not saved' { (Config).look.accent -eq '#7A6FD0' }
  foreach ($s in 'Stack','Card','Minimal','Folder') { Pick 'Closed folder style' $s; Check "closed folder style $s" { (Config).look.tileStyle -eq $s } }
  Slide 'Size' 96; Flip 'Labels'; Slide 'Opacity' 80; Slide 'Corner rounding' 4; Slide 'Fade time' 100
  Check 'size, labels, opacity, corners and fade' { $l = (Config).look; $l.tileSize -eq 96 -and $l.labels -eq $false -and $l.opacity -eq 80 -and $l.corner -eq 4 -and $l.fadeMs -eq 100 }
  Pick 'Icon size' 'Large'; Pick 'View' 'List'; Check 'icon size and view' { (Config).look.iconSize -eq 64 -and (Config).look.view -eq 'list' }
  Press 'Reset appearance'; Press 'Confirm: Reset appearance'
  Check 'reset appearance' { $l = (Config).look; $l.tileSize -eq 72 -and $l.labels -and $l.accent -eq '#3FA7A0' }

  Pick 'Pages' 'Folders'; Shot 'folders'
  Enter-Text 'Name' 'zz NW renamed'; Check 'rename a folder' { (Config).folders[0].name -eq 'zz NW renamed' }
  Enter-Text 'Colour' '#C0609A'; Check 'its own colour' { (Config).folders[0].color -eq '#C0609A' }
  Pick 'Folder view' 'List'; Pick 'Sorting' 'Name'; Check 'its view and sorting' { (Config).folders[0].view -eq 'list' -and (Config).folders[0].sort -eq 'name' }
  Press 'New folder'; Check 'new folder' { (Config).folders.Count -eq 3 }; Check 'without covering the settings' { Window }
  Press 'Remove folder'; Press 'Confirm: Remove folder'; Check 'remove it again' { (Config).folders.Count -eq 2 -and -not ((Config).folders | Where-Object name -like 'Folder*') }
  # An edit of the file while the window is open.
  $o = Config; $o.folders[1].name = 'zz NW edited'; $o.folders[1].apps = @("$desk\zz NW new.txt"); $o.hidden = @("$desk\zz NW new.txt"); (Get-Item "$desk\zz NW new.txt").Attributes = 'Hidden'; [IO.File]::WriteAllText($cfg, ($o | ConvertTo-Json -Depth 6))
  Check 'an edited file is shown at once' { Named 'zz NW edited' }
  Pick 'Pages' 'Notifications'; Flip 'Turn off Windows notification sounds'; Check 'turn off Windows notification sounds' { (Config).notifications.muteWindows }; Shot 'notifications'
  Pick 'Pages' 'About'; Shot 'about'
  # Go back to the copy made at the start: only the files in its folders are hidden afterwards.
  $first = (Get-ChildItem "$work\backups")[0].LastWriteTime.ToString('d MMMM yyyy, HH:mm', [Globalization.CultureInfo]::CurrentCulture)
  Press $first; Press "Confirm: $first"
  Check 'going back restores the folders' { ((Config).folders.name -join ',') -eq 'zz NW one,zz NW two' -and (Config).look.theme -eq 'system' }
  Check 'a file only the newer settings had is on the desktop again' { -not (Hidden 'zz NW new.txt') }
  Check 'a file in the older folder is put away' { (Hidden 'zz NW old.txt') -and (Config).hidden.Count -eq 1 }
  Press 'Before you last went back'; Press 'Confirm: Before you last went back'
  Check 'and forth again' { (Config).folders[1].name -eq 'zz NW edited' -and (Hidden 'zz NW new.txt') -and -not (Hidden 'zz NW old.txt') }
  (Window).GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
  Check 'folders hide after it closes' { [In]::Windows($app.Id) -eq 0 }
  Check 'no errors logged' { -not (Test-Path "$cfg.errors.log") }
} finally {
  foreach ($k in 0x85, 0x86, 0x87) { Key $k $true }
  if (Test-Path "$cfg.errors.log") { Get-Content "$cfg.errors.log" -TotalCount 20 }
  Stop-App $app
  Remove-TestFiles
}
"$($script:failed) failed, $([int]$clock.Elapsed.TotalSeconds) s"
exit [int]($script:failed -gt 0)
