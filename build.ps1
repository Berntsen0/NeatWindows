# Builds NeatWindows.exe with the compiler that ships with Windows. No installs needed.
# -windows 10 or 11 picks the Windows it is built for; by default the one of this PC.
param([string]$out = "$PSScriptRoot\NeatWindows.exe", [ValidateSet(10, 11)][int]$windows = 0)
if (-not $windows) {
    $build = [int](Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion').CurrentBuildNumber
    $windows = if ($build -ge 22000) { 11 } else { 10 }
}
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
# On Windows 11 the taskbar can only be changed from inside Explorer. The DLL for that is made here and
# carried in the program. See win11\ExplorerTaskbar.cs.
$carried = @()
$work = Join-Path ([IO.Path]::GetTempPath()) "NeatWindows-taskbar-$PID"
try {
    if ($windows -eq 11) {
        New-Item -ItemType Directory -Force $work | Out-Null
        $md = "$env:WINDIR\System32\WinMetadata"
        & "$fw\csc.exe" /nologo /target:library /platform:x64 /optimize /out:"$work\inside.dll" `
            /r:"$md\Windows.Foundation.winmd" /r:"$md\Windows.UI.winmd" /r:"$md\Windows.UI.Xaml.winmd" `
            /r:"$fw\System.Runtime.dll" /r:"$fw\System.Runtime.InteropServices.WindowsRuntime.dll" /r:"$fw\System.Runtime.WindowsRuntime.dll" /r:"$fw\System.Runtime.WindowsRuntime.UI.Xaml.dll" `
            "$PSScriptRoot\win11\explorer\Inside.cs"
        if ($LASTEXITCODE) { exit $LASTEXITCODE }
        # The assembler looks for inside.dll beside its source.
        Copy-Item "$PSScriptRoot\win11\explorer\Door.il" $work
        & "$fw\ilasm.exe" /nologo /quiet /dll /pe64 /x64 /out:"$work\NeatWindowsTaskbar.dll" "$work\Door.il"
        if ($LASTEXITCODE) { exit $LASTEXITCODE }
        $carried = "/resource:$work\NeatWindowsTaskbar.dll,NeatWindowsTaskbar.dll"
    }
    # Windows' own descriptions of its media controls, for the Spotify widget.
    $md = "$env:WINDIR\System32\WinMetadata"
    & "$fw\csc.exe" /nologo /target:winexe /out:"$out" `
        /r:"$fw\WPF\PresentationFramework.dll" /r:"$fw\WPF\PresentationCore.dll" /r:"$fw\WPF\WindowsBase.dll" /r:"$fw\WPF\System.Speech.dll" `
        /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Core.dll /r:System.Security.dll /r:"$fw\System.IO.Compression.dll" /r:Microsoft.CSharp.dll `
        /r:"$md\Windows.Foundation.winmd" /r:"$md\Windows.Media.winmd" /r:"$md\Windows.Storage.winmd" /r:"$md\Windows.UI.winmd" /r:"$md\Windows.ApplicationModel.winmd" /r:"$md\Windows.Globalization.winmd" `
        /r:"$fw\System.Runtime.dll" /r:"$fw\System.Runtime.InteropServices.WindowsRuntime.dll" `
        $carried "/resource:$PSScriptRoot\assistant\AGENTS.md,AGENTS.md" `
        @(Get-ChildItem "$PSScriptRoot\pictures\*.png", "$PSScriptRoot\voices\*.wav" | ForEach-Object { "/resource:$($_.FullName),$($_.Name)" }) `
        (Get-ChildItem "$PSScriptRoot\*.cs", "$PSScriptRoot\win$windows\*.cs").FullName
    exit $LASTEXITCODE
} finally { if (Test-Path $work) { Remove-Item -Recurse -Force $work } }
