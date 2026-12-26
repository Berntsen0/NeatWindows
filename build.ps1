# Builds NeatWindows.exe with the compiler that ships with Windows. No installs needed.
# -windows 10 or 11 picks the Windows it is built for; by default the one of this PC.
param([string]$out = "$PSScriptRoot\NeatWindows.exe", [ValidateSet(10, 11)][int]$windows = 0)
if (-not $windows) {
    $build = [int](Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion').CurrentBuildNumber
    $windows = if ($build -ge 22000) { 11 } else { 10 }
}
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
# Windows' own descriptions of its media controls, for the Spotify widget.
$md = "$env:WINDIR\System32\WinMetadata"
& "$fw\csc.exe" /nologo /target:winexe /out:"$out" `
    /r:"$fw\WPF\PresentationFramework.dll" /r:"$fw\WPF\PresentationCore.dll" /r:"$fw\WPF\WindowsBase.dll" `
    /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Core.dll /r:System.Security.dll /r:Microsoft.CSharp.dll `
    /r:"$md\Windows.Foundation.winmd" /r:"$md\Windows.Media.winmd" /r:"$md\Windows.Storage.winmd" /r:"$md\Windows.UI.winmd" /r:"$md\Windows.ApplicationModel.winmd" `
    /r:"$fw\System.Runtime.dll" /r:"$fw\System.Runtime.InteropServices.WindowsRuntime.dll" `
    @(Get-ChildItem "$PSScriptRoot\pictures\*.png" | ForEach-Object { "/resource:$($_.FullName),$($_.Name)" }) `
    (Get-ChildItem "$PSScriptRoot\*.cs", "$PSScriptRoot\win$windows\*.cs").FullName
exit $LASTEXITCODE
