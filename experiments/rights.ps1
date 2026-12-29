# Starts NeatWindows as administrator and drags a dummy icon onto a folder. "test.ps1 rights -vm" does it all.
# By hand: run it as administrator, on a PC where Windows' administrator question (UAC) is on. Elsewhere everything has
# the same rights and nothing is tested.
# -old: a build from before Rights.cs, to see that the drop does fail there.
param([string]$exe = "$PSScriptRoot\NeatWindows-test.exe", [string]$old, [string]$view = "$PSScriptRoot\..\DesktopView.cs")
$ErrorActionPreference = 'Stop'
Add-Type -Path $view
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class In {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte s, uint f, IntPtr e);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint a, bool i, int id);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr p, uint a, out IntPtr t);
  [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr t, int c, out int v, int n, out int r);
  // Has this program administrator rights through UAC?
  public static bool Elevated(int id) {
    IntPtr p = OpenProcess(0x1000, false, id), t; int v, n;
    if (p == IntPtr.Zero || !OpenProcessToken(p, 8, out t)) throw new Exception("cannot read the rights of " + id);
    GetTokenInformation(t, 20, out v, 4, out n); CloseHandle(t); CloseHandle(p); return v != 0; }
}
"@
[In]::SetProcessDPIAware() | Out-Null
. "$PSScriptRoot\desktop.ps1"
# In the VM this is started with ordinary rights, and starts itself again as administrator.
if ($env:NEATWINDOWS_ANSWERS -and -not [In]::Elevated($PID)) {
  $log = "$env:TEMP\neatwindows-rights.txt"; Set-Content $log ''; Expect-Question 'yes'
  $p = Start-Process powershell -Verb RunAs -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile -ExecutionPolicy Bypass -Command `"& '$PSCommandPath' -exe '$exe' -view '$view' *> '$log'`""
  $p.WaitForExit(); $said = @(Get-Content $log); $said; exit $(if ($said -contains 'all ok') { 0 } elseif ($said -like 'SKIPPED*') { 2 } else { 1 })
}
$explorer = (Get-Process explorer | Select-Object -First 1).Id
if (-not [In]::Elevated($PID) -or [In]::Elevated($explorer)) { 'SKIPPED: run this as administrator, with UAC on'; exit 2 }
$desk = [Environment]::GetFolderPath('Desktop'); $dummy = "$desk\zz NW dummy.lnk"
if (Test-Path -LiteralPath $dummy) { throw "$dummy already exists" }
$layers = 'HKCU:\Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers'
$script:failed = 0
function Check($what, $ok) { if ($ok) { "ok    $what" } else { "FAIL  $what"; $script:failed++ } }
function WaitFor($test, $ms = 8000) { $t = [Diagnostics.Stopwatch]::StartNew(); while (-not (& $test) -and $t.ElapsedMilliseconds -lt $ms) { Start-Sleep -Milliseconds 100 }; [bool](& $test) }
function Button($f) { [In]::mouse_event($f, 0, 0, 0, 0) }
function Copies($path) { @(Get-Process ([IO.Path]::GetFileNameWithoutExtension($path)) -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $path }) }
function Filed { try { (Get-Content -LiteralPath $cfg -Raw | ConvertFrom-Json).folders[0].apps -contains $dummy } catch { $false } }

# Drags the dummy onto the folder at 600,500. True if the folder took it.
function Drop {
  $s = (New-Object -ComObject WScript.Shell).CreateShortcut($dummy); $s.TargetPath = "$env:WINDIR\System32\charmap.exe"; $s.Save()
  if (-not (WaitFor { [DesktopView]::Icons() | Where-Object { $_.Path -eq $dummy } })) { throw 'the dummy is not on the desktop' }
  [DesktopView]::MoveToScreen($dummy, 1000, 700) | Out-Null; Start-Sleep -Milliseconds 700
  $i = [DesktopView]::Icons() | Where-Object { $_.Path -eq $dummy }
  $p = New-Object DesktopView+POINT; $p.x = $i.X + 24; $p.y = $i.Y + 24
  [DesktopView]::ClientToScreen([DesktopView]::List(), [ref]$p) | Out-Null
  [In]::SetCursorPos($p.x, $p.y) | Out-Null; Start-Sleep -Milliseconds 150; Button 2; Button 4; Start-Sleep -Milliseconds 800
  [In]::keybd_event(0x87, 0, 0, 0); Start-Sleep -Milliseconds 700; [In]::keybd_event(0x87, 0, 2, 0); Start-Sleep -Milliseconds 300
  $to = New-Object DesktopView+POINT; $to.x, $to.y = Px 646 542
  if ([DesktopView]::WindowFromPoint($to) -eq [DesktopView]::List()) { throw 'the folder is not shown' }
  if ([DesktopView]::OnlySelected() -ne $dummy) { throw 'other icons are selected; not dragging' }
  Button 2
  foreach ($n in 1..30) { [In]::SetCursorPos([int]($p.x + ($to.x - $p.x) * $n / 30), [int]($p.y + ($to.y - $p.y) * $n / 30)) | Out-Null; Start-Sleep -Milliseconds 40 }
  Start-Sleep -Milliseconds 300; Button 4
  WaitFor { Filed } 4000
}

# One start as administrator. -where: the folder of the settings; the space in it tests the arguments too.
function Try-Copy($name, $program, $where, $elevated, $drop) {
  "--- $name"
  New-Item -ItemType Directory -Force $where | Out-Null
  $script:cfg = "$where\config.json"
  '{"hotkey":["F24"],"holdMs":300,"visibleSeconds":10,"realIcons":false,"updates":false,"folders":[{"name":"zz NW folder","x":600,"y":500,"apps":["C:\\Windows\\System32\\notepad.exe"]}]}' | Set-Content -LiteralPath $cfg -Encoding ascii
  try {
    Start-Process $program -ArgumentList "`"$cfg`""
    Wait-Started $cfg
    Start-Process $program -ArgumentList "`"$cfg`" --folder none" -Wait   # answers once the first has started
    Check "one copy of $([IO.Path]::GetFileName($program)) runs" (WaitFor { (Copies $program).Count -eq 1 })
    Check "it has administrator rights: $elevated" ([In]::Elevated((Copies $program)[0].Id) -eq $elevated)
    if ($null -ne $drop) { Show-Desktop; $took = Drop; Check "the folder takes the icon: $drop" ($took -eq $drop) }
  } catch { Check "$_" $false }
  finally {
    Button 4
    Start-Process $program -ArgumentList "`"$cfg`" --exit" -Wait
    Check 'it exits when asked' (WaitFor { (Copies $program).Count -eq 0 } 10000)
    Copies $program | Stop-Process -Force
    Start-Process $program -ArgumentList "`"$cfg`" --restore" -Wait
    if (Test-Path -LiteralPath $dummy) { Remove-Item -LiteralPath $dummy -Force }
    if (Test-Path -LiteralPath "$cfg.errors.log") { Check "no errors: $(Get-Content -LiteralPath "$cfg.errors.log" -Raw)" $false }
    Remove-Item -LiteralPath $where -Recurse -Force
  }
}

$work = "$env:TEMP\neat windows rights"; $locked = "$env:ProgramFiles\neat windows rights"
foreach ($f in $work, $locked) { if (Test-Path -LiteralPath $f) { throw "$f already exists" } }
Show-Icons
try {
  if ($old) { Try-Copy 'old build' $old $work $true $false }
  Try-Copy 'as administrator' $exe $work $false $true
  if (-not (Test-Path $layers)) { New-Item $layers | Out-Null }   # -Force would empty a key that is there
  Set-ItemProperty $layers $exe '~ RUNASADMIN'
  try { Try-Copy '"Run this program as administrator" in its properties' $exe $work $false $true }
  finally { Remove-ItemProperty $layers $exe }
  # It could not save there without administrator rights, so it keeps them.
  Try-Copy 'settings that only administrators can change' $exe $locked $true $null
} finally { Restore-Icons; Restore-Windows }
if ($failed) { "$failed failed"; exit 1 } else { 'all ok' }
