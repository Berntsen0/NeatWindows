# Builds NeatWindows-Setup.exe, which installs NeatWindows for the current user.
param([string]$out = "$PSScriptRoot\NeatWindows-Setup.exe")
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
# The program is built apart, so that a copy running from this folder does not stand in the way.
$work = Join-Path ([IO.Path]::GetTempPath()) "NeatWindows-build-$PID"
New-Item -ItemType Directory -Force $work | Out-Null
try {
    & "$PSScriptRoot\build.ps1" -out "$work\NeatWindows.exe"
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    # x64: Windows asks for administrator rights for a 32-bit program with "Setup" in its name.
    & "$fw\csc.exe" /nologo /target:winexe /platform:x64 /out:"$out" /r:System.Windows.Forms.dll /r:System.Core.dll `
        /resource:"$work\NeatWindows.exe,NeatWindows.exe" "$PSScriptRoot\setup\Setup.cs"
    exit $LASTEXITCODE
} finally {
    Remove-Item -Recurse -Force $work
}
