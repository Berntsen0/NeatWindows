# Builds the installers, one for Windows 10 and one for Windows 11:
# NeatWindows-Setup-Windows10.exe and -Windows11.exe. Each installs for the current user.
param([string]$folder = $PSScriptRoot, [int[]]$windows = @(10, 11))
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
# The program is built apart, so that a copy running from this folder does not stand in the way.
$work = Join-Path ([IO.Path]::GetTempPath()) "NeatWindows-build-$PID"
New-Item -ItemType Directory -Force $work | Out-Null
try {
    # The installers get the version of the program: the updater compares it (see Updates.cs).
    $version = [regex]::Match([IO.File]::ReadAllText("$PSScriptRoot\NeatWindows.cs"), 'AssemblyVersion\("[\d.]+"\)').Value
    [IO.File]::WriteAllText("$work\Version.cs", "[assembly: System.Reflection.$version]")
    foreach ($w in $windows) {
        & "$PSScriptRoot\build.ps1" -out "$work\NeatWindows.exe" -windows $w
        if ($LASTEXITCODE) { exit $LASTEXITCODE }
        # x64: Windows asks for administrator rights for a 32-bit program with "Setup" in its name.
        & "$fw\csc.exe" /nologo /target:winexe /platform:x64 /out:"$folder\NeatWindows-Setup-Windows$w.exe" /r:System.Windows.Forms.dll /r:System.Core.dll `
            /resource:"$work\NeatWindows.exe,NeatWindows.exe" "$PSScriptRoot\setup\Setup.cs" "$work\Version.cs"
        if ($LASTEXITCODE) { exit $LASTEXITCODE }
    }
} finally {
    Remove-Item -Recurse -Force $work
}
