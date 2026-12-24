# Pictures of closed and opened folders with 3, 12, 40 and 100 files, each in another look.
# Only NeatWindows' own windows are captured. The pictures go to %TEMP%\neatwindows-looks.
$ErrorActionPreference = 'Stop'; $clock = [Diagnostics.Stopwatch]::StartNew()
Add-Type -AssemblyName System.Drawing
. "$PSScriptRoot\desktop.ps1"
Add-Type @"
using System; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class In {
  delegate bool P(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  public static IntPtr[] Of(uint pid) { var r = new List<IntPtr>(); EnumWindows((h,l) => { uint p; GetWindowThreadProcessId(h, out p); if (p==pid && IsWindowVisible(h)) r.Add(h); return true; }, IntPtr.Zero); return r.ToArray(); }
}
"@
[In]::SetProcessDPIAware() | Out-Null
if (-not (Wait-Idle 5 25)) { 'SKIPPED: the PC is in use'; exit 2 }
$exe = "$PSScriptRoot\NeatWindows-test.exe"; $work = Join-Path $env:TEMP 'neatwindows-looks'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$work = (New-Item -ItemType Directory $work).FullName
$files = @(Get-ChildItem "$env:WINDIR\System32\*.exe" | Select-Object -First 100 -ExpandProperty FullName)
$looks = @(
  @{ n=3; look=@{ theme='dark'; tileStyle='folder' } },
  @{ n=12; look=@{ theme='light'; tileStyle='stack' } },
  @{ n=40; look=@{ theme='dark'; tileStyle='card'; accent='#D9923B' } },
  @{ n=100; look=@{ theme='light'; tileStyle='minimal'; view='list' } },
  @{ n=100; look=@{ theme='dark'; tileStyle='folder' } })
function Shot($h, $file) { $r = [Panel]::Rect($h); $b = New-Object Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T); $g = [Drawing.Graphics]::FromImage($b); $dc = $g.GetHdc(); [In]::PrintWindow($h, $dc, 2) | Out-Null; $g.ReleaseHdc($dc); $b.Save("$work\$file.png"); $g.Dispose(); $b.Dispose() }
Show-Desktop
try {
  $i = 0
  foreach ($l in $looks) {
    $i++; $cfg = "$work\c$i.json"
    [IO.File]::WriteAllText($cfg, (@{ hotkey=@('F24'); visibleSeconds=1; look=$l.look; folders=@(@{ id="look$i"; name="zz NW $($l.n) files"; x=300; y=400; apps=@($files[0..($l.n - 1)]) }) } | ConvertTo-Json -Depth 5))
    $app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru
    try {
      Start-Sleep -Milliseconds 1200; $t = [Diagnostics.Stopwatch]::StartNew()
      Start-Process $exe -ArgumentList "`"$cfg`" --folder look$i" -Wait
      while (-not (Get-Panel) -and $t.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 20 }
      $ms = $t.ElapsedMilliseconds; Start-Sleep -Milliseconds 1800
      $p = Get-Panel
      if (-not $p) { "FAIL  $($l.n) files: no panel" } else {
        $r = [Panel]::Rect($p); "ok    $($l.n) files, $($l.look.theme) $($l.look.view): $($r.R - $r.L) x $($r.B - $r.T), window after $ms ms"
        Shot $p "open$i"
        foreach ($h in [In]::Of($app.Id)) { if ($h -ne $p) { Shot $h "closed$i" } }
      }
      if (Test-Path "$cfg.errors.log") { "FAIL  errors logged"; Get-Content "$cfg.errors.log" -TotalCount 8 }
    } finally { Stop-Process -Id $app.Id -ErrorAction SilentlyContinue; $app.WaitForExit(3000) | Out-Null }
  }
} finally { Restore-Windows }
"$([int]$clock.Elapsed.TotalSeconds) s; pictures in $work"
