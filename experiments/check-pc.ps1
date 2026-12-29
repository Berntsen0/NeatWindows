# Tells what on this PC can make NeatWindows behave differently than on another one. Only reads, changes nothing,
# and leaves out names, file names and paths, so the answer can be sent to somebody else.
#   powershell -ExecutionPolicy Bypass -File check-pc.ps1
$ErrorActionPreference = 'SilentlyContinue'
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices;
public static class Pc {
  [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
  [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint a, bool i, int id);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr p, uint a, out IntPtr t);
  [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr t, int c, out int v, int n, out int r);
  static int Ask(int id, int what) { IntPtr p = OpenProcess(0x1000, false, id), t; int v, n;
    if (p == IntPtr.Zero || !OpenProcessToken(p, 8, out t)) return -1;
    if (!GetTokenInformation(t, what, out v, 4, out n)) v = -1; CloseHandle(t); CloseHandle(p); return v; }
  public static string Rights(int id) { int v = Ask(id, 20); return v < 0 ? "could not be read" : v == 1 ? "administrator" : "normal"; }
  public static string Account(int id) { int v = Ask(id, 18); return v == 1 ? "not split: a standard user, or UAC is off" : v == 2 || v == 3 ? "administrator, with UAC" : "could not be read"; }
  delegate bool M(IntPtr m, IntPtr dc, IntPtr r, IntPtr d);
  [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, M f, IntPtr d);
  [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int t, out uint x, out uint y);
  [StructLayout(LayoutKind.Sequential)] struct MI { public int size, l, t, r, b, wl, wt, wr, wb, flags; }
  [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MI i);
  public static string Screens() { var s = new StringBuilder(); SetThreadDpiAwarenessContext(new IntPtr(-4));
    EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, dc, r, d) => { uint x, y; GetDpiForMonitor(m, 0, out x, out y); var i = new MI { size = 40 }; GetMonitorInfo(m, ref i);
      s.Append(s.Length > 0 ? ", " : "").Append(i.r - i.l).Append("x").Append(i.b - i.t).Append(" at ").Append(x * 100 / 96).Append("%"); return true; }, IntPtr.Zero); return s.ToString(); }
}
"@
function Say($what, $value) { '{0,-34} {1}' -f $what, $(if ($null -eq $value -or "$value" -eq '') { '-' } else { $value }) }
function Reg($path, $name) { (Get-ItemProperty $path).$name }
$nt = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'; $sys = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'
Say 'Windows' "$((Get-CimInstance Win32_OperatingSystem).Caption) $(Reg $nt DisplayVersion), build $(Reg $nt CurrentBuildNumber).$(Reg $nt UBR), $env:PROCESSOR_ARCHITECTURE"
Say 'Language' (Get-UICulture).Name
Say 'Screens' ([Pc]::Screens())

$explorer = Get-Process explorer | Where-Object SessionId -eq (Get-Process -Id $PID).SessionId | Select-Object -First 1
Say 'UAC' $(if ((Reg $sys EnableLUA) -eq 0) { 'off' } else { "on, prompt type $(Reg $sys ConsentPromptBehaviorAdmin)" })
Say 'Account' ([Pc]::Account($explorer.Id))
Say 'Administrator Protection' $(switch (Reg $sys TypeOfAdminApprovalMode) { 2 { 'on' } 1 { 'off' } default { 'not set' } })
Say 'Rights of Explorer' ([Pc]::Rights($explorer.Id))
$apps = @(Get-Process | Where-Object { $_.Name -like 'NeatWindows*' })
if (-not $apps) { Say 'NeatWindows' 'does not run' }
foreach ($a in $apps) {
  Say 'NeatWindows runs with rights' ([Pc]::Rights($a.Id))
  if ($a.Path) {
    Say '  version' $a.MainModule.FileVersionInfo.FileVersion
    Say '  installed the usual way' ($a.Path -like "$env:LOCALAPPDATA\Programs\NeatWindows\*")
    Say '  marked as downloaded' ([bool](Get-Item -LiteralPath $a.Path -Stream Zone.Identifier))
    Say '  signature' (Get-AuthenticodeSignature $a.Path).Status
    Say '  has written an error log' ([bool](Get-ChildItem (Split-Path $a.Path) -Filter '*.errors.log')) } }
Say 'Taskbar part loaded in Explorer' ([bool]($explorer.Modules | Where-Object ModuleName -like 'NeatWindows*'))

# The desktop. Counts only.
$own = [Environment]::GetFolderPath('DesktopDirectory'); $public = [Environment]::GetFolderPath('CommonDesktopDirectory')
Say 'Desktop' $(if ($own -like '*OneDrive*') { 'in OneDrive' } elseif ($own.StartsWith('\\')) { 'on a network' } elseif ($own -eq "$env:USERPROFILE\Desktop") { 'the usual place' } else { 'moved elsewhere' })
Say 'Icons: own, for all users' "$(@(Get-ChildItem $own -Force).Count), $(@(Get-ChildItem $public -Force).Count)"
$me = [Security.Principal.WindowsIdentity]::GetCurrent()
$mine = @($me.User.Value) + @($me.Groups | ForEach-Object Value | Where-Object { $_ -ne 'S-1-5-32-544' })
$rules = (Get-Acl $public).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
Say 'Public desktop writable by users' ([bool]($rules | Where-Object { $_.AccessControlType -eq 'Allow' -and $_.IdentityReference.Value -in $mine -and ($_.FileSystemRights -band [Security.AccessControl.FileSystemRights]::WriteData) }))
$adv = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
Say 'Desktop icons turned off' ((Reg $adv HideIcons) -eq 1)
Say 'Hidden files are shown' ((Reg $adv Hidden) -eq 1)
$bag = [int](Reg 'HKCU:\Software\Microsoft\Windows\Shell\Bags\1\Desktop' FFlags)
Say 'Icons: arranged by itself, on grid' "$([bool]($bag -band 1)), $([bool]($bag -band 4))"

# What can block a program.
Say 'Smart App Control' $(switch (Reg 'HKLM:\SYSTEM\CurrentControlSet\Control\CI\Policy' VerifiedAndReputablePolicyState) { 0 { 'off' } 1 { 'on' } 2 { 'evaluation: only watches' } default { 'not there' } })
$mp = Get-MpComputerStatus
Say 'Defender' $(if ($mp) { "real-time protection $($mp.RealTimeProtectionEnabled)" } else { 'could not be asked' })
Say 'Controlled folder access' (Get-MpPreference).EnableControlledFolderAccess
Say 'Other virus scanners' (@(Get-CimInstance -Namespace root\SecurityCenter2 AntiVirusProduct | Where-Object displayName -notlike '*Defender*').displayName -join ', ')
$blocked = @(Get-WinEvent -FilterHashtable @{ LogName = 'Microsoft-Windows-CodeIntegrity/Operational'; Id = 3033, 3076, 3077 } | Where-Object Message -like '*NeatWindows*')
Say 'Times Windows blocked NeatWindows' "$(@($blocked | Where-Object Id -ne 3076).Count), and $(@($blocked | Where-Object Id -eq 3076).Count) that it only noted"
$known = 'ExplorerPatcher', 'StartAllBack*', 'Start11*', 'TranslucentTB', 'Windhawk', 'Rainmeter', 'wallpaper32', 'wallpaper64', 'Fences', 'Lively*', 'PowerToys', 'NVIDIA Overlay', 'Nexus'
Say 'Other desktop tools that run' (@(Get-Process $known | Select-Object -Unique -ExpandProperty Name) -join ', ')
