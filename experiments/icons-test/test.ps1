# Builds and runs the icon test; writes sheet90.png and sheet180.png next to it.
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$fw\csc.exe" /nologo /out:"$PSScriptRoot\IconsTest.exe" `
    /r:"$fw\WPF\PresentationFramework.dll" /r:"$fw\WPF\PresentationCore.dll" /r:"$fw\WPF\WindowsBase.dll" `
    /r:System.Xaml.dll /r:System.Core.dll /r:Microsoft.CSharp.dll `
    "$PSScriptRoot\..\..\Icons.cs" "$PSScriptRoot\IconsTest.cs"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& "$PSScriptRoot\IconsTest.exe"
exit $LASTEXITCODE
