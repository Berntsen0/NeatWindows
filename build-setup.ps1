# Builds the installers, one for Windows 10 and one for Windows 11:
# NeatWindows-Setup-Windows10.exe and -Windows11.exe. Each installs for the current user.
param([string]$folder = $PSScriptRoot)
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
# The program is built apart, so that a copy running from this folder does not stand in the way.
$work = Join-Path ([IO.Path]::GetTempPath()) "NeatWindows-build-$PID"
New-Item -ItemType Directory -Force $work | Out-Null
try {
    foreach ($windows in 10, 11) {
        & "$PSScriptRoot\build.ps1" -out "$work\NeatWindows.exe" -windows $windows
        if ($LASTEXITCODE) { exit $LASTEXITCODE }
        # x64: Windows asks for administrator rights for a 32-bit program with "Setup" in its name.
        & "$fw\csc.exe" /nologo /target:winexe /platform:x64 /out:"$folder\NeatWindows-Setup-Windows$windows.exe" /r:System.Windows.Forms.dll /r:System.Core.dll `
            /resource:"$work\NeatWindows.exe,NeatWindows.exe" "$PSScriptRoot\setup\Setup.cs"
        if ($LASTEXITCODE) { exit $LASTEXITCODE }
    }
} finally {
    Remove-Item -Recurse -Force $work
}
