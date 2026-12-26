# An icon for all users of the PC, put in a folder and taken out again: Windows has to ask for an administrator.
# Run this without administrator rights, with UAC on, and answer each question as it says (also written to -signal).
#   .\build.ps1 -out .\experiments\NeatWindows-test.exe
param([string]$exe = "$PSScriptRoot\NeatWindows-test.exe", [string]$view = "$PSScriptRoot\..\DesktopView.cs", [string]$signal)
$ErrorActionPreference = 'Stop'
Add-Type -Path $view
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class In {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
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
function Config { foreach ($n in 1..20) { try { return Get-Content -LiteralPath $cfg -Raw | ConvertFrom-Json } catch { if ($n -eq 20) { throw }; Start-Sleep -Milliseconds 50 } } }
function Recorded { @((Config).hidden) -contains $pub }
function Filed { @((Config).folders[0].apps) -contains $pub }
function WaitFor($test, $ms = 20000) { $t = [Diagnostics.Stopwatch]::StartNew(); while (-not (& $test) -and $t.ElapsedMilliseconds -lt $ms) { Start-Sleep -Milliseconds 100 }; [bool](& $test) }
function Send($more) { Start-Process $exe -ArgumentList "`"$cfg`" $more" -Wait }
# Waits for the question and for its answer.
function Answer($with) {
  if (-not (WaitFor { Get-Process consent -ErrorAction SilentlyContinue } 15000)) { throw 'Windows did not ask' }
  Write-Host "Answer: $with"; if ($signal) { $with | Set-Content $signal }
  if (-not (WaitFor { -not (Get-Process consent -ErrorAction SilentlyContinue) } 60000)) { throw 'nobody answered' }
}
New-Item -ItemType Directory $work | Out-Null
'{"hotkey":["F24"],"holdMs":300,"visibleSeconds":10,"realIcons":false,"updates":false,"folders":[{"id":"zznw","name":"zz NW folder","x":600,"y":500,"apps":["C:\\Windows\\System32\\notepad.exe"]}]}' | Set-Content -LiteralPath $cfg -Encoding ascii
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($pub); $s.TargetPath = "$env:WINDIR\System32\charmap.exe"; $s.Save()
icacls $pub /inheritance:r /grant '*S-1-5-32-544:F' '*S-1-5-32-545:RX' | Out-Null   # as an installer leaves it
$app = $null
try {
  Show-Icons
  $app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru; Wait-Started $cfg; Send '--folder none'
  $id = (Config).folders[0].id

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
  Check 'no errors' (-not (Test-Path -LiteralPath "$cfg.errors.log"))
} catch { Check "$_ $($_.InvocationInfo.ScriptLineNumber)" $false }
finally {
  [In]::mouse_event(4, 0, 0, 0, 0); Stop-App $app; Restore-Icons; Restore-Windows
  if (Test-Path -LiteralPath $pub) { icacls $pub /reset | Out-Null; if (Hidden) { attrib -h $pub }; Remove-Item -LiteralPath $pub -Force }
  Remove-Item -LiteralPath $work -Recurse -Force
}
if ($failed) { "$failed failed"; exit 1 } else { 'all ok' }
