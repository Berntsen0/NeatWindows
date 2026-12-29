# Notifications of other programs, with real ones: Windows shows no banner and plays no sound, a dot comes instead, and when the program has
# ended every setting of Windows is as it was. They are sent as PowerShell, whose ID is a path like that of many programs.
# The settings must lie beside the program for this, so it runs its own copy in %TEMP%\neatwindows-banners. Close the
# running NeatWindows first. A PC on which PowerShell may not show notifications cannot test this.
param([string]$exe = "$PSScriptRoot\NeatWindows-test.exe")
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\desktop.ps1"
Add-Type 'using System; using System.Runtime.InteropServices; public static class Dots { [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string t); [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h); public static bool Shown() { IntPtr h = FindWindow(null, "NeatWindows notifications"); return h != IntPtr.Zero && IsWindowVisible(h); } }'
if (Get-Process NeatWindows -ErrorAction Ignore) { 'SKIPPED: close the running NeatWindows first'; exit 2 }
$why = Show-Toast; Clear-Toasts
if ($why) { "SKIPPED: $why"; exit 2 }
$failed = 0
function Check($what, $ok, $more) { if ($ok) { "ok    $what" } else { "FAIL  $what  $more"; $script:failed++ } }
# For every key there, so for every program: are its banners off?
$settings = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings'
function Banners { $all = @{}; foreach ($k in Get-ChildItem $settings -Recurse) { $all[$k.Name -replace '^.*\\Settings\\', ''] = $k.GetValue('ShowBanner') }; $all }
$work = Join-Path $env:TEMP 'neatwindows-banners'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$work = (New-Item -ItemType Directory $work).FullName; $cfg = "$work\config.json"; $copy = "$work\NeatWindows-banners.exe"
Copy-Item $exe $copy
[IO.File]::WriteAllText($cfg, (@{ hotkey=@('F24'); folders=@(); notifications=@{ on=$true; others=$true; hideBanners=$true; muteWindows=$true; claude=$false; codex=$false; sound=$false } } | ConvertTo-Json -Depth 5))
$before = Banners
$soundName = 'NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND'
function Sound { (Get-Item $settings).GetValue($soundName) }
$soundWas = Sound
$app = Start-Process $copy -PassThru
try {
  Wait-Started $cfg; Start-Sleep 3   # what is in Windows' list at the start gives no dot, and nothing tells when that was read
  foreach ($n in 'first', 'second') {
    $banner = $dot = -1; Send-Toast; $t = [Diagnostics.Stopwatch]::StartNew()
    while ($t.ElapsedMilliseconds -lt 4000) {
      if ($banner -lt 0 -and [Desk]::Toast()) { $banner = $t.ElapsedMilliseconds }; if ($dot -lt 0 -and [Dots]::Shown()) { $dot = $t.ElapsedMilliseconds }
      Start-Sleep -Milliseconds 30 }
    Check "the $n notification after the start: Windows shows no banner" ($banner -lt 0) "it came after $banner ms"
    Check "the $n notification after the start: a dot comes" ($dot -ge 0)
    Clear-Toasts; $t.Restart(); while ([Dots]::Shown() -and $t.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 50 }
    Check "the $n notification after the start: the dot goes when Windows' list is cleared" (-not [Dots]::Shown())
  }
  Check 'the sounds of notifications are off' ((Sound) -eq 0) "the value is '$(Sound)'"
  Check 'no errors logged' (-not (Test-Path "$cfg.errors.log")) "$(Get-Content "$cfg.errors.log" -TotalCount 4 -ErrorAction Ignore)"
} finally {
  Start-Process $copy '--exit' -Wait; if (-not $app.WaitForExit(8000)) { Stop-Process $app -Force }
  $soundNow = Sound
  if ($null -eq $soundWas) { Remove-ItemProperty $settings $soundName -ErrorAction Ignore } else { Set-ItemProperty $settings $soundName $soundWas -Type DWord }
  $now = Banners; $other = @($now.Keys | Where-Object { $now[$_] -ne $before[$_] })
  foreach ($n in $other) { if ($null -eq $before[$n]) { Remove-ItemProperty "$settings\$n" ShowBanner } else { Set-ItemProperty "$settings\$n" ShowBanner $before[$n] -Type DWord } }
}
Check 'when the program has ended, every setting is as it was' (-not $other) ($other -join ', ')
Check 'and the sounds are as they were' ("$soundNow" -eq "$soundWas") "'$soundNow', was '$soundWas'"
$why = Show-Toast; Check 'and Windows shows banners again' (-not $why) $why; Clear-Toasts
"$failed failed"
if ($failed) { exit 1 }
