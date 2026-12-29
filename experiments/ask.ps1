# An icon for all users of the PC: Windows has to ask for an administrator. "test.ps1 ask -vm" answers the questions itself.
# By hand: run it without administrator rights, with UAC on, and answer each question as it says.
#   move     put in a folder and taken out again
#   delete   deleted in the folder
param([string]$exe = "$PSScriptRoot\NeatWindows-test.exe", [string]$view = "$PSScriptRoot\..\DesktopView.cs", [string]$part = 'move,delete')
$ErrorActionPreference = 'Stop'
$parts = @($part -split '[, ]+' | Where-Object { $_ })
foreach ($p in $parts) { if ($p -notin 'move', 'delete') { "unknown part '$p'; use: move, delete"; exit 1 } }
if ($parts.Count -gt 1) { $code = 0; foreach ($p in $parts) { & $PSCommandPath -exe $exe -view $view -part $p; if ($LASTEXITCODE) { $code = $LASTEXITCODE } }; exit $code }
Add-Type -Path $view
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class In {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte s, uint f, IntPtr e);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
}
"@
[In]::SetProcessDPIAware() | Out-Null
. "$PSScriptRoot\desktop.ps1"
$me = New-Object Security.Principal.WindowsPrincipal ([Security.Principal.WindowsIdentity]::GetCurrent())
if ($me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { 'SKIPPED: run this without administrator rights, with UAC on'; exit 2 }
$pub = "$([Environment]::GetFolderPath('CommonDesktopDirectory'))\zz NW public.lnk"
$work = "$env:TEMP\neat windows ask"; $cfg = "$work\config.json"
foreach ($f in $pub, $work) { if (Test-Path -LiteralPath $f) { throw "$f already exists" } }
$script:failed = 0
function Check($what, $ok) { if ($ok) { "ok    $what" } else { "FAIL  $what"; $script:failed++ } }
function Hidden { [bool]((Get-Item -LiteralPath $pub -Force).Attributes -band [IO.FileAttributes]::Hidden) }
function Recorded { @((Config).hidden) -contains $pub }
function Filed { @((Config).folders[0].apps) -contains $pub }
function WaitFor($test, $ms = 20000) { $t = [Diagnostics.Stopwatch]::StartNew(); while (-not (& $test) -and $t.ElapsedMilliseconds -lt $ms) { Start-Sleep -Milliseconds 100 }; [bool](& $test) }
function Send($more) { Start-Process $exe -ArgumentList "`"$cfg`" $more" -Wait }
# Waits for the question and for its answer.
function Answer($with) {   # yes or no
  if (-not (WaitFor { Get-Process consent -ErrorAction SilentlyContinue } 15000)) { throw 'Windows did not ask' }
  Expect-Question $with
  if (-not (WaitFor { -not (Get-Process consent -ErrorAction SilentlyContinue) } 60000)) { throw 'nobody answered' }
}
New-Item -ItemType Directory $work | Out-Null
'{"hotkey":["F24"],"holdMs":300,"visibleSeconds":10,"realIcons":false,"updates":false,"folders":[{"id":"zznw","name":"zz NW folder","x":600,"y":500,"apps":["C:\\Windows\\System32\\notepad.exe"]}]}' | Set-Content -LiteralPath $cfg -Encoding ascii
# Making and removing the icon needs an administrator too.
function As-Administrator($code) {
  $p = Start-Process powershell -Verb RunAs -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile -EncodedCommand $([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($code)))"
  $p.WaitForExit(30000) | Out-Null
}
# Start-Process only returns after the answer, so that is asked for beforehand.
$make = "`$s = (New-Object -ComObject WScript.Shell).CreateShortcut('$pub'); `$s.TargetPath = `"`$env:WINDIR\System32\charmap.exe`"; `$s.Save()"
Expect-Question 'yes'; As-Administrator $make
if (-not (Test-Path -LiteralPath $pub)) { throw 'the icon was not made' }
$app = $null; $trash = @()
function In-Bin { (New-Object -ComObject Shell.Application).Namespace(10).Items() | Where-Object { $_.Name -like 'zz NW public*' } | ForEach-Object { $_.Path } }
$before = @(In-Bin)
try {
  Show-Icons
  $app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru; Wait-Started $cfg; Send '--folder none'
  $id = (Config).folders[0].id

  if ($part -eq 'move') {
  Send "--folder $id `"$pub`""; Answer 'no'; Start-Sleep 1
  Check 'no: in the folder, still on the desktop, not recorded as hidden' ((Filed) -and -not (Hidden) -and (WaitFor { -not (Recorded) }))

  Send "--folder $id `"$pub`""; Answer 'yes'
  Check 'yes: hidden' (WaitFor { Hidden }); Check 'and recorded' (Recorded)

  Show-Desktop; Send "--folder $id"; if (-not (WaitFor { Get-Panel })) { throw 'the folder did not open' }; Start-Sleep 1
  $at = Get-App 'zz NW public'
  [In]::SetCursorPos($at[0], $at[1]) | Out-Null; Start-Sleep -Milliseconds 200; [In]::mouse_event(2, 0, 0, 0, 0)
  foreach ($n in 1..30) { [In]::SetCursorPos([int]($at[0] + (1500 - $at[0]) * $n / 30), [int]($at[1] + (800 - $at[1]) * $n / 30)) | Out-Null; Start-Sleep -Milliseconds 30 }
  Start-Sleep -Milliseconds 300; [In]::mouse_event(4, 0, 0, 0, 0); Answer 'yes'
  Check 'dragged out: shown again' (WaitFor { -not (Hidden) }); Check 'no longer in the folder or on record' (WaitFor { -not (Filed) -and -not (Recorded) })
  $near = { $p = New-Object DesktopView+POINT; [DesktopView]::FindOnScreen($pub, [ref]$p) -and [math]::Abs($p.x + 24 - 1500) -lt 100 -and [math]::Abs($p.y + 24 - 800) -lt 100 }
  Check 'it lies where it was dropped' (WaitFor $near 8000)

  Send "--folder $id `"$pub`""; Answer 'yes'; WaitFor { Hidden } | Out-Null
  Send '--exit'; $app.WaitForExit(8000) | Out-Null
  $r = Start-Process $exe -ArgumentList "`"$cfg`" --restore" -PassThru; Answer 'yes'; $r.WaitForExit(10000) | Out-Null
  Check 'restored while it does not run' (-not (Hidden) -and -not (Recorded))
  } else {
    # In the Recycle Bin it must not be hidden, or it stays unseen when somebody restores it.
    Send "--folder $id `"$pub`""; Answer 'yes'; WaitFor { Hidden } | Out-Null
    Show-Desktop; Send "--folder $id"; if (-not (WaitFor { Get-Panel })) { throw 'the folder did not open' }; Start-Sleep 1
    $at = Get-App 'zz NW public'
    [In]::SetCursorPos($at[0], $at[1]) | Out-Null; Start-Sleep -Milliseconds 200
    [In]::keybd_event(0x11, 0, 0, 0); [In]::mouse_event(2, 0, 0, 0, 0); [In]::mouse_event(4, 0, 0, 0, 0); [In]::keybd_event(0x11, 0, 2, 0)   # Ctrl+click selects
    Start-Sleep -Milliseconds 500; [In]::keybd_event(0x2E, 0, 0, 0); [In]::keybd_event(0x2E, 0, 2, 0); Answer 'yes'
    Check 'deleted' (WaitFor { -not (Test-Path -LiteralPath $pub) }); Check 'out of the folder and off the record' (WaitFor { -not (Filed) -and -not (Recorded) })
    Start-Sleep 1; Check 'only one question' (-not (Get-Process consent -ErrorAction SilentlyContinue))
    $bin = @(In-Bin | Where-Object { $_ -notin $before })
    Check 'it is in the Recycle Bin of this user' ($bin.Count -eq 1)
    foreach ($b in $bin) {
      Check 'and not hidden there' (-not ((Get-Item -LiteralPath $b -Force).Attributes -band [IO.FileAttributes]::Hidden))
      $trash += $b, $b.Replace('\$R', '\$I')
    }
  }

  Check 'no errors' (-not (Test-Path -LiteralPath "$cfg.errors.log"))
} catch { Check "$_ $($_.InvocationInfo.ScriptLineNumber)" $false }
finally {
  [In]::mouse_event(4, 0, 0, 0, 0); Stop-App $app; Restore-Icons; Restore-Windows
  $trash = @(@($pub) + $trash | Where-Object { Test-Path -LiteralPath $_ })
  if ($trash) { Expect-Question 'yes'; As-Administrator "Remove-Item -Force -LiteralPath '$($trash -join "','")'" }
  if (Test-Path -LiteralPath $pub) { Check 'the icon of the test is removed' $false }
  Remove-Item -LiteralPath $work -Recurse -Force
}
if ($failed) { "$failed failed"; exit 1 } else { 'all ok' }
