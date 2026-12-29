# The taskbar looks, on Windows 10 and 11: clear and blurred change it, normal, an exit and a killed program
# put it back (-part look); it survives a restart of Explorer and a change between light and dark (-part shell:
# this disturbs the whole desktop). The settings must lie beside the program for this, so it runs its own copy in a
# folder of its own. Close the running NeatWindows first. Pictures go to %TEMP%\neatwindows-taskbar.
param([ValidateSet('look', 'shell')][string]$part = 'look', [string]$exe = "$PSScriptRoot\NeatWindows-test.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
. "$PSScriptRoot\desktop.ps1"
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Bar {
  [StructLayout(LayoutKind.Sequential)] public struct RC { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RC r);
  [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out uint pid);
  public static IntPtr Window() { return FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null); }
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  public static RC Place() { RC r; GetWindowRect(Window(), out r); return r; }
  [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint how);
  // Right behind the taskbar. Windows itself puts a window of a script behind the window in front, which is the desktop.
  public static void PutBehind(IntPtr h, int x, int y, int w, int t) { SetWindowPos(h, Window(), x, y, w, t, 0x10 /* NOACTIVATE */); }
  public static uint Explorer() { uint p; GetWindowThreadProcessId(Window(), out p); return p; }
}
"@
[Bar]::SetProcessDPIAware() | Out-Null
if (Get-Process NeatWindows -ErrorAction Ignore) { 'SKIPPED: close the running NeatWindows first'; exit 2 }
$work = Join-Path $env:TEMP 'neatwindows-taskbar'
New-Item -ItemType Directory -Force $work | Out-Null
Get-ChildItem $work -File | Remove-Item
$copy = "$work\NeatWindows-bar.exe"; $cfg = "$work\config.json"
Copy-Item $exe $copy
$failed = 0
function Check($what, $ok, $more) { if ($ok) { "ok    $what" } else { "FAIL  $what  $more"; $script:failed++ } }
# Waits until the taskbar is there. A new Explorer makes it without a size at first. One that hides itself comes up while
# the mouse is at the edge of the screen.
function Show-Bar {
  $s = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $t = [Diagnostics.Stopwatch]::StartNew()
  while ($true) {
    $r = [Bar]::Place(); $size = $r.B -gt $r.T -and $r.R -gt $r.L; if ($size -and $r.B -le $s.Bottom) { return }
    if ($t.Elapsed.TotalSeconds -gt 8) { throw "the taskbar does not come up: $($r.L) $($r.T) $($r.R) $($r.B)" }
    if (-not $size) { Start-Sleep -Milliseconds 100; continue }
    [Bar]::SetCursorPos($s.X + [int]($s.Width * 0.6), $s.Bottom - 5) | Out-Null; Start-Sleep -Milliseconds 100
    [Bar]::SetCursorPos($s.X + [int]($s.Width * 0.6), $s.Bottom - 1) | Out-Null; Start-Sleep -Milliseconds 500
  }
}
# The taskbar where it is empty: a few columns of pixels at the left of the middle and right of it.
function Look($name) {
  Show-Bar
  $r = [Bar]::Place(); $h = $r.B - $r.T; $w = $r.R - $r.L
  $i = New-Object Drawing.Bitmap $w, $h; $g = [Drawing.Graphics]::FromImage($i)
  $g.CopyFromScreen($r.L, $r.T, 0, 0, $i.Size); $g.Dispose(); $i.Save("$work\$name.png")
  $p = foreach ($x in 0.14, 0.2, 0.24, 0.28, 0.7, 0.74, 0.78) { foreach ($y in 0.1, 0.5, 0.9) { $c = $i.GetPixel([int]($w * $x), [int]($h * $y)); ,@($c.R, $c.G, $c.B) } }
  $i.Dispose(); ,$p
}
function Far($a, $b) { $d = 0; for ($i = 0; $i -lt $a.Count; $i++) { foreach ($k in 0..2) { $d += [Math]::Abs($a[$i][$k] - $b[$i][$k]) } }; $d / $a.Count }
# How sharp the saved picture is where the taskbar is empty: the steps from pixel to pixel, along three lines.
# On Windows 11 the buttons are in the middle, on Windows 10 at the left.
function Sharp($name) {
  $i = New-Object Drawing.Bitmap "$work\$name.png"; $sum = 0
  foreach ($y in 0.25, 0.5, 0.75) { foreach ($part in @(0.23, 0.3), @(0.68, 0.8)) { $row = [int]($i.Height * $y); $was = $null
    for ($x = [int]($i.Width * $part[0]); $x -lt $i.Width * $part[1]; $x++) { $c = $i.GetPixel($x, $row); $v = $c.R + $c.G + $c.B; if ($null -ne $was) { $sum += [Math]::Pow($v - $was, 2) }; $was = $v } } }
  $i.Dispose(); [Math]::Round($sum)
}
# Black and white stripes behind the taskbar during the whole test. Without them the wallpaper decides: one that moves makes
# every picture different, and where it is smooth, clear and blurred are equally sharp.
function Show-Stripes {
  Show-Bar; $r = [Bar]::Place(); $one = New-Object Drawing.Bitmap 8, 8; $g = [Drawing.Graphics]::FromImage($one)
  $g.Clear([Drawing.Color]::Black); $g.FillRectangle([Drawing.Brushes]::White, 0, 0, 4, 8); $g.Dispose()
  $script:stripes = New-Object Windows.Forms.Form; $stripes.FormBorderStyle = 'None'; $stripes.ShowInTaskbar = $false; $stripes.BackgroundImage = $one
  $stripes.Show(); [Bar]::PutBehind($stripes.Handle, $r.L, $r.T - 8, $r.R - $r.L, $r.B - $r.T + 8); [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 500
}
# Are there buttons in the saved picture, so something with a colour? A new Explorer needs seconds to draw its taskbar, and
# the stripes that are seen until then look like a clear one.
function Drawn($name) {
  $i = New-Object Drawing.Bitmap "$work\$name.png"; $n = 0
  for ($x = 0; $x -lt $i.Width; $x += 3) { $c = $i.GetPixel($x, [int]($i.Height / 2)); if ([Math]::Abs($c.R - $c.B) -gt 40) { $n++ } }
  $i.Dispose(); $n -ge 5
}
# Waits until the taskbar looks as asked, and returns the last look.
function Until($name, $test, $seconds = 20) {
  $t = [Diagnostics.Stopwatch]::StartNew()
  do { Start-Sleep -Milliseconds 400; $now = Look $name; $good = & $test $now } until ($good -or $t.Elapsed.TotalSeconds -gt $seconds)
  Start-Sleep -Milliseconds 600; ,(Look $name)
}
function Set-Style($style) {
  $c = if (Test-Path $cfg) { Config } else { @{ hotkey = @('F24'); folders = @(); taskbar = @{ style = 'normal' }; notifications = @{ on = $false } } }
  $c.taskbar.style = $style
  [IO.File]::WriteAllText($cfg, ($c | ConvertTo-Json -Depth 9))
}
function Start-Copy { Start-Process $copy -PassThru }
function Stop-Copy { Start-Process $copy '--exit' -Wait; $script:app.WaitForExit(8000) | Out-Null }
Show-Desktop; Start-Sleep 1
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
$light = (Get-ItemProperty $key -ErrorAction Ignore).SystemUsesLightTheme
$explorer = [Bar]::Explorer()
$app = $null
try {
  Show-Stripes; $normal = Look 'normal-before'
  $isNormal = { param($n) (Far $n $normal) -lt 6 }; $notNormal = { param($n) (Far $n $normal) -gt 25 }
  Set-Style 'clear'; $app = Start-Copy
  $clear = Until 'clear' $notNormal; Check 'clear changes the taskbar' (& $notNormal $clear) "difference $(Far $clear $normal)"
  if ($part -eq 'look') {
    $sharp = Sharp 'clear'; Check 'a window behind it shows through clear' ($sharp -gt 1e6) "sharpness $sharp"
    Set-Style 'blur'; $blur = Until 'blur' { (Sharp 'blur') -lt $sharp / 2 } 10
    Check 'blur is softer than clear, and not normal' ((Sharp 'blur') -lt $sharp / 2 -and (Far $blur $normal) -gt 5) "sharpness $(Sharp 'blur') against $sharp, from normal $(Far $blur $normal)"
    "      sharpness: clear $sharp, blur $(Sharp 'blur'); from normal: clear $(Far $clear $normal), blur $(Far $blur $normal)"
    Set-Style 'normal'
    $now = Until 'normal-again' $isNormal; Check 'normal puts it back' (& $isNormal $now) "difference $(Far $now $normal)"
    Set-Style 'clear'; $now = Until 'clear-again' $notNormal; Check 'clear works a second time' ((& $notNormal $now) -and (Far $now $clear) -lt 6) "difference from the first $(Far $now $clear), from normal $(Far $now $normal)"
    Stop-Copy; $now = Until 'after-exit' $isNormal; Check 'an exit puts it back' (& $isNormal $now) "difference $(Far $now $normal)"
    $app = Start-Copy; $now = Until 'started-again' $notNormal; Check 'a second start works in the same Explorer' (& $notNormal $now)
    if ([Environment]::OSVersion.Version.Build -ge 22621 -or (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion').CurrentBuildNumber -ge 22621) {
      Stop-Process $app -Force; $now = Until 'after-kill' $isNormal; Check 'killing it puts it back' (& $isNormal $now) "difference $(Far $now $normal)"
      $app = Start-Copy; $now = Until 'after-kill-started' $notNormal; Check 'and it starts again' (& $notNormal $now)
    }
    Check 'Explorer did not restart' ([Bar]::Explorer() -eq $explorer)
  } else {
    Stop-Process -Id ([Bar]::Explorer()) -Force
    $t = [Diagnostics.Stopwatch]::StartNew(); while ((-not [Bar]::Explorer() -or [Bar]::Explorer() -eq $explorer) -and $t.Elapsed.TotalSeconds -lt 20) { Start-Sleep -Milliseconds 300 }
    $now = Until 'explorer-restarted' { param($n) (Drawn 'explorer-restarted') -and (Far $n $clear) -lt 6 } 40
    Check 'clear returns after Explorer restarts' ((Drawn 'explorer-restarted') -and (Far $now $clear) -lt 6) "difference $(Far $now $clear)"
    "      after $([Math]::Round($t.Elapsed.TotalSeconds, 1)) s"
    Add-Type 'using System; using System.Runtime.InteropServices; public static class Tell { [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, string l, int f, int t, out IntPtr r); public static void Theme() { IntPtr r; SendMessageTimeout(new IntPtr(0xffff), 0x1A, IntPtr.Zero, "ImmersiveColorSet", 2, 2000, out r); } }'
    $other = if ($light -eq 0) { 1 } else { 0 }
    Set-ItemProperty $key SystemUsesLightTheme $other; [Tell]::Theme(); Start-Sleep 3
    $now = Look 'other-theme'; Check 'clear stays after a change of light or dark' ((Far $now $clear) -lt 12) "difference $(Far $now $clear)"
    Set-Style 'normal'; Start-Sleep 3; $a = Look 'other-theme-normal'
    Check 'normal is then the new theme' ((Far $a $normal) -gt 25) "difference from the old theme $(Far $a $normal)"
    Set-ItemProperty $key SystemUsesLightTheme $light; [Tell]::Theme()
    # The new Explorer can draw its normal taskbar a shade darker than the first one did: a difference of 22. Clear is above 250.
    $now = Until 'theme-back' { param($n) (Far $n $normal) -lt 60 }; Check 'and Windows can change it again' ((Far $now $normal) -lt 60) "difference $(Far $now $normal)"
  }
} finally {
  if ($null -ne $light) { Set-ItemProperty $key SystemUsesLightTheme $light }
  if ($app -and -not $app.HasExited) { Stop-Copy }
  if ($app -and -not $app.HasExited) { Stop-Process $app -Force }
  if ($stripes) { $stripes.Close() }; Restore-Windows
}
foreach ($log in "$cfg.errors.log", "$env:LOCALAPPDATA\NeatWindows\taskbar\errors.log") { if (Test-Path $log) { "FAIL  errors in $log"; Get-Content $log -TotalCount 12; $failed++ } }
"$failed failed; pictures in $work"
if ($failed) { exit 1 }
