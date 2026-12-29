# Regression test for the bugs found on 2026-12-24. No mouse needed. Uses dummy files and its own config;
# every file it makes starts with "zz NW". Build first: .\build.ps1 -out .\experiments\NeatWindows-test.exe
$ErrorActionPreference = 'Stop'; $clock = [Diagnostics.Stopwatch]::StartNew()
Add-Type -Path "$PSScriptRoot\..\DesktopView.cs"
. "$PSScriptRoot\desktop.ps1"
if (-not (Wait-Idle 6 40)) { 'SKIPPED: the PC is in use'; exit 2 }   # it needs the desktop in front
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class In {
  delegate bool P(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte s, uint f, IntPtr e);
  public static int Windows(uint pid) { int n = 0; EnumWindows((h,l) => { uint p; GetWindowThreadProcessId(h, out p); if (p==pid && IsWindowVisible(h)) n++; return true; }, IntPtr.Zero); return n; }
}
"@
$exe = "$PSScriptRoot\NeatWindows-test.exe"
$work = Join-Path $env:TEMP 'neatwindows-regress'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory "$work\elsewhere" -Force | Out-Null
$work = (Get-Item $work).FullName
$cfg = "$work\config.json"
$desk = [Environment]::GetFolderPath('Desktop'); $public = [Environment]::GetFolderPath('CommonDesktopDirectory')
if (Get-ChildItem $desk, $public -Force | Where-Object Name -like 'zz NW*') { throw 'leftover zz NW files on a desktop' }
$script:failed = 0
# Tests given as a script block are retried until they hold, for at most 8 seconds.
function Check($what, $ok) {
  if ($ok -is [scriptblock]) { $try = $ok; $t = [Diagnostics.Stopwatch]::StartNew()
    do { try { $ok = & $try } catch { $ok = $false }; if (-not $ok) { Start-Sleep -Milliseconds 100 } } while (-not $ok -and $t.ElapsedMilliseconds -lt 8000) }
  if (-not $ok) { $script:failed++; $what += " (in front: $([Desk]::Front()))" }; "{0}  {1}" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what }
function Hidden($p) { [bool]((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::Hidden) }
function Shown($p) { [bool]([DesktopView]::Icons() | Where-Object { $_.Path -eq $p }) }
function WriteConfig($o) { [IO.File]::WriteAllText($cfg, ($o | ConvertTo-Json -Depth 6)) }
function Key($vk, $up) { [In]::keybd_event($vk, 0, $(if ($up) { 2 } else { 0 }), [IntPtr]::Zero) }
function Reveal { Key 0x87; Start-Sleep -Milliseconds 450; Key 0x87 $true }
function Send($more) { Start-Process $exe -ArgumentList "`"$cfg`" $more" -Wait }
function Start-App { $script:app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru; WaitFor { Test-Path "$desk\zz NW box (2).lnk" } }
function WaitFor($test) { $t = [Diagnostics.Stopwatch]::StartNew(); while (-not (& $test) -and $t.ElapsedMilliseconds -lt 8000) { Start-Sleep -Milliseconds 50 } }
function Box { Get-ChildItem $desk -Force -Filter 'zz NW box*.lnk' | Where-Object Name -ne 'zz NW box.lnk' }
function Ours { @(Get-ChildItem $desk -Force -Filter 'zz NW box*.lnk') }
function Dummy($p) { $s = (New-Object -ComObject WScript.Shell).CreateShortcut($p); $s.TargetPath = "$env:WINDIR\System32\charmap.exe"; $s.Save() }
$mine = @(Get-ChildItem $desk -Force -Filter *.lnk | Where-Object Name -notlike 'zz NW*' | ForEach-Object Name)

$a = "$desk\zz NW a.lnk"; $b = "$desk\zz NW b.lnk"; $c = "$desk\zz NW c.lnk"; $p = "$public\zz NW public.lnk"
# On an ordinary PC only an administrator can write there, and hiding it brings up a question: ask.ps1 tests that.
$open = $true; try { [IO.File]::WriteAllText("$public\zz NW try.txt", ''); Remove-Item "$public\zz NW try.txt" } catch { $open = $false; $p = "$desk\zz NW public.lnk" }
try {
  Show-Desktop
  Dummy $a; Dummy $b; Dummy $c; Dummy $p; Dummy "$desk\zz NW box.lnk"     # the last one is "the user's own" shortcut
  WriteConfig @{ hotkey=@('F24'); holdMs=300; visibleSeconds=1; realIcons=$true; folders=@(@{ name='zz NW box'; apps=@("$env:WINDIR\System32\notepad.exe") }) }
  Start-App
  $foreign = (New-Object -ComObject WScript.Shell).CreateShortcut("$desk\zz NW box.lnk").TargetPath
  Check 'existing shortcut with the same name is left alone' { $foreign -like '*charmap.exe' }
  Check 'folder gets a free name instead' { Test-Path "$desk\zz NW box (2).lnk" }
  Send "--folder `"zz NW box`" `"$a`" `"$b`" `"$c`" `"$p`""
  Check 'desktop files hidden' { (Hidden $a) -and (Hidden $b) -and (Hidden $c) }
  if ($open) { Check 'Public Desktop file hidden' { Hidden $p } } else { 'SKIPPED  Public Desktop file hidden: not writable here, see ask.ps1' }

  Move-Item -LiteralPath $a "$work\elsewhere\moved.lnk" -Force
  Rename-Item -LiteralPath $b 'zz NW b2.lnk' -Force
  Reveal
  Check 'moved file: folder follows it' { (Config).folders[0].apps -contains "$work\elsewhere\moved.lnk" }
  Check 'moved file: visible again in its new place' { -not (Hidden "$work\elsewhere\moved.lnk") }
  Check 'renamed file: followed and still hidden' { ((Config).folders[0].apps -contains "$desk\zz NW b2.lnk") -and (Hidden "$desk\zz NW b2.lnk") }
  Check 'old paths are gone' { -not ((Config).folders[0].apps -contains $a) -and -not ((Config).folders[0].apps -contains $b) }

  Remove-Item -LiteralPath $c -Force; Dummy $c; WaitFor { -not (Hidden (Box).FullName) }; Reveal
  WaitFor { [In]::Windows($app.Id) -eq 0 }; Reveal; Check 'shortcut remade by an updater is hidden again' { Hidden $c }

  Stop-App $app; WaitFor { $app.HasExited }
  Rename-Item -LiteralPath (Box).FullName 'zz NW box renamed.lnk'
  $script:app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru
  Check 'folder icon renamed while not running: folder takes the name' { (Config).folders[0].name -eq 'zz NW box renamed' }
  Check 'and there is no duplicate' { (Ours).Count -eq 2 }      # it and the user's own
  Check 'shortcut is hidden while running' { Hidden "$desk\zz NW box renamed.lnk" }
  WaitFor { [In]::Windows($app.Id) -eq 0 }
  Key 0x87; Check 'hotkey reveals' { [In]::Windows($app.Id) -gt 0 }
  Key 0x86; Check 'another key with the hotkey hides them again' { [In]::Windows($app.Id) -eq 0 }
  Key 0x86 $true; Key 0x87 $true
  Key 0x86; Key 0x87; Start-Sleep -Milliseconds 500; $n = [In]::Windows($app.Id); Key 0x87 $true; Key 0x86 $true
  Check 'hotkey as part of another shortcut does not reveal' { $n -eq 0 }
  Check 'one icon file per folder' { @(Get-ChildItem "$work\icons").Count -eq 1 }

  # Recycle Bin: the file must come back visible if the user restores it.
  Add-Type -AssemblyName Microsoft.VisualBasic
  $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
  $bin = "$($desk.Substring(0,3))`$Recycle.Bin\$sid"
  $before = @(Get-ChildItem -LiteralPath $bin -Force | ForEach-Object Name)
  [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile("$desk\zz NW b2.lnk", 'OnlyErrorDialogs', 'SendToRecycleBin')
  Start-Sleep -Milliseconds 300
  $new = @(Get-ChildItem -LiteralPath $bin -Force | Where-Object { $before -notcontains $_.Name })
  Reveal; Start-Sleep 1
  Check 'recycled file: folder does not point into the bin' { -not ((Config).folders[0].apps -like '*Recycle*') }
  Send '--restore'
  $r = $new | Where-Object Name -like '$R*'
  Check 'recycled file: unhidden inside the bin' { $r -and -not ((Get-Item -LiteralPath $r.FullName -Force).Attributes -band [IO.FileAttributes]::Hidden) }
  $new | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }
  Check 'restore: rest visible, nothing left on record' { -not (Hidden $c) -and -not (Hidden $p) -and @((Config).hidden).Count -eq 0 }

  $omega = "zz NW $([char]0x3A9)mega $([char]0x6F22)"; Dummy "$desk\zz NW Omega.lnk"
  $o = Config; $o.folders += [pscustomobject]@{ name=$omega; apps=@("$env:WINDIR\notepad.exe") }; $o.folders += [pscustomobject]@{ name='zz NW a?b'; apps=@() }; $o.folders += [pscustomobject]@{ name='zz NW a_b'; apps=@() }; WriteConfig $o
  Check 'Unicode folder name works' { Test-Path -LiteralPath "$desk\$omega.lnk" }
  Check 'and leaves the look-alike shortcut alone' { (New-Object -ComObject WScript.Shell).CreateShortcut("$desk\zz NW Omega.lnk").TargetPath -like '*charmap.exe' }
  Check 'names that clean up to the same file get two icons' { (Test-Path "$desk\zz NW a_b.lnk") -and (Test-Path "$desk\zz NW a_b (2).lnk") }

  # Edit the config while it runs: a bad hotkey and real icons off.
  $o = Config; $o.realIcons = $false; $o.hotkey = @('NoSuchKey'); WriteConfig $o
  Check 'real icons off: folder shortcut removed' { -not (Test-Path "$desk\zz NW box renamed.lnk") }
  Check 'real icons off: user''s own shortcut kept' { Test-Path "$desk\zz NW box.lnk" }
  Start-Sleep 1
  Check 'survives an invalid hotkey' { -not $app.HasExited }
  [IO.File]::WriteAllText($cfg, '{ broken'); Start-Sleep 2
  Check 'survives a broken config edit' { -not $app.HasExited }
  Check 'keeps a backup of the config' { Test-Path "$cfg.bak" }
  Check 'and one for today' { (Get-Content "$work\backups\config-$(Get-Date -Format yyyy-MM-dd).json" -Raw | ConvertFrom-Json).folders.Count -gt 0 }
  Send '--exit'
  Check '--exit stops the app' { $app.HasExited }
  $still = @(Get-ChildItem $desk -Force -Filter *.lnk | Where-Object Name -notlike 'zz NW*' | ForEach-Object Name)
  Check 'no other shortcut on the desktop was added or removed' { -not (Compare-Object $mine $still) }
  if (Test-Path "$cfg.errors.log") { Check 'no errors logged' $false; Get-Content "$cfg.errors.log" -TotalCount 15 }
} finally {
  Key 0x87 $true; Key 0x86 $true; Restore-Windows
  if ($app -and -not $app.HasExited) { Stop-App $app }
  Remove-FromDesktop @(Get-ChildItem $public -Force | Where-Object Name -like 'zz NW*' | ForEach-Object FullName); Remove-TestFiles
}
"$($script:failed) failed, $([int]$clock.Elapsed.TotalSeconds) s"
exit [int]($script:failed -gt 0)
