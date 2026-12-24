# Builds NeatWindows.exe with the compiler that ships with Windows. No installs needed.
param([string]$out = "$PSScriptRoot\NeatWindows.exe")
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$fw\csc.exe" /nologo /target:winexe /out:"$out" `
    /r:"$fw\WPF\PresentationFramework.dll" /r:"$fw\WPF\PresentationCore.dll" /r:"$fw\WPF\WindowsBase.dll" `
    /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Core.dll /r:Microsoft.CSharp.dll `
    (Get-ChildItem "$PSScriptRoot\*.cs").FullName
exit $LASTEXITCODE
