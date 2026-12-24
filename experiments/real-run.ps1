# Checks a cold start from a folder, then starts the real app and photographs its folder icons.
Add-Type -Path "$PSScriptRoot\..\DesktopView.cs"
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class W {
  delegate bool P(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte s, uint f, IntPtr e);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  public static int Count(uint pid) { int n = 0; EnumWindows((h,l) => { uint p; GetWindowThreadProcessId(h, out p); if (p==pid && IsWindowVisible(h)) n++; return true; }, IntPtr.Zero); return n; }
}
"@
[W]::SetProcessDPIAware() | Out-Null
$root = Split-Path $PSScriptRoot
$work = Join-Path $env:TEMP 'neatwindows-cold'; New-Item -ItemType Directory -Force $work | Out-Null
'{"realIcons":true,"folders":[{"name":"zz NW cold","apps":["C:\\Windows\\System32\\notepad.exe"]}]}' | Set-Content "$work\c.json" -Encoding ascii
Start-Process "$PSScriptRoot\NeatWindows-test.exe" -ArgumentList "`"$work\c.json`" --folder `"zz NW cold`""
Start-Sleep 4
$p = Get-Process NeatWindows-test
"cold start from folder: visible windows=$([W]::Count($p.Id))"
$p | Stop-Process
Remove-Item -LiteralPath (Join-Path ([Environment]::GetFolderPath('Desktop')) 'zz NW cold.lnk') -Force

$shell = New-Object -ComObject Shell.Application
$shell.MinimizeAll(); Start-Sleep 2
Start-Process "$root\NeatWindows.exe"; Start-Sleep 4
foreach ($k in 0x11,0x10) { [W]::keybd_event($k,0,0,0) }; Start-Sleep -Milliseconds 700; foreach ($k in 0x11,0x10) { [W]::keybd_event($k,0,2,0) }
Start-Sleep 2
foreach ($n in 'Tools','System') {
  $i = [DesktopView]::Icons() | Where-Object { $_.Path -like "*\Desktop\$n.lnk" }
  if (-not $i) { "$n : not on desktop"; continue }
  $pt = New-Object DesktopView+POINT; $pt.x = $i.X; $pt.y = $i.Y
  [DesktopView]::ClientToScreen([DesktopView]::List(), [ref]$pt) | Out-Null
  "$n : at $($i.X),$($i.Y)"
  $b = New-Object Drawing.Bitmap 120,110; $g = [Drawing.Graphics]::FromImage($b)
  $g.CopyFromScreen($pt.x-30, $pt.y-10, 0, 0, $b.Size); $b.Save("$work\$n.png"); $g.Dispose(); $b.Dispose()
}
Start-Sleep 7
$shell.UndoMinimizeALL()
