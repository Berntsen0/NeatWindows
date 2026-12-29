# The updater, against a pretend GitHub on this PC: refusing what is not signed or is another version, a real
# update, and an update that fails halfway. It installs into a folder of its own in %TEMP%, and uninstalls again.
# Not on a PC where NeatWindows is installed. Close the running NeatWindows first.
#   .\experiments\updates.ps1 -prepare     builds this version and a pretend 99.0.0 (needs the signing key)
#   .\experiments\updates.ps1              the test, with what -prepare made
param([switch]$prepare, [string]$files = (Join-Path $env:TEMP 'neatwindows-updates'))
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
if ($prepare) {
    if (Test-Path $files) { Remove-Item $files -Recurse -Force }
    $copy = "$files\source"; New-Item -ItemType Directory $copy | Out-Null
    foreach ($f in 'win10', 'win11', 'setup', 'pictures', 'voices', 'assistant') { Copy-Item "$repo\$f" $copy -Recurse }
    Copy-Item "$repo\*.cs", "$repo\build.ps1", "$repo\build-setup.ps1" $copy
    $main = [IO.File]::ReadAllText("$copy\NeatWindows.cs") -replace 'AssemblyVersion\("[\d.]+"\)', 'AssemblyVersion("99.0.0.0")'
    [IO.File]::WriteAllText("$copy\NeatWindows.cs", $main)
    & "$repo\release.ps1" -to "$files\now"
    & "$repo\release.ps1" -to "$files\next" -source $copy
    foreach ($w in 10, 11) { & powershell -NoProfile -ExecutionPolicy Bypass -File "$repo\build.ps1" -windows $w -out "$files\built-for-$w.exe"; if ($LASTEXITCODE) { throw 'the build failed' } }
    Remove-Item $copy -Recurse -Force
    return
}
. "$PSScriptRoot\desktop.ps1"
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\NeatWindows'
if (Test-Path $key) { 'SKIPPED: NeatWindows is installed here'; exit 2 }
if (Get-Process NeatWindows -ErrorAction Ignore) { 'SKIPPED: close the running NeatWindows first'; exit 2 }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type 'using System; using System.Runtime.InteropServices; public static class Mouse { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, int d, IntPtr e); }'
[Mouse]::SetProcessDPIAware() | Out-Null
$windows = if ([int](Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion').CurrentBuildNumber -ge 22000) { 11 } else { 10 }
$name = "NeatWindows-Setup-Windows$windows.exe"
$now = [Reflection.AssemblyName]::GetAssemblyName("$files\now\$name").Version.ToString(3)
$to = "$files\installed"; $exe = "$to\NeatWindows.exe"; $cfg = "$to\config.json"; $serve = "$files\serve"
foreach ($d in $to, $serve) { if (Test-Path $d) { Remove-Item $d -Recurse -Force }; New-Item -ItemType Directory $d | Out-Null }
$script:failed = 0
function WaitFor($test, $seconds = 10) { $t = [Diagnostics.Stopwatch]::StartNew(); do { try { $ok = & $test } catch { $ok = $false }; if (-not $ok) { Start-Sleep -Milliseconds 150 } } while (-not $ok -and $t.Elapsed.TotalSeconds -lt $seconds); [bool]$ok }
function Check($what, $test, $seconds = 10) { $ok = WaitFor $test $seconds; if (-not $ok) { $script:failed++ }; "{0}  {1}{2}" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what, $(if (-not $ok) { "   (the page says: $(Says))" }) }

# The pretend GitHub: it serves the files in one folder, and writes down what was asked for.
$port = 48731; $site = "http://localhost:$port"
$listener = New-Object Net.HttpListener; $listener.Prefixes.Add("$site/"); $listener.Start()
$server = [PowerShell]::Create().AddScript({ param($l, $folder)
    while ($l.IsListening) {
        try { $c = $l.GetContext() } catch { return }
        $file = Join-Path $folder $c.Request.Url.AbsolutePath.Trim('/')
        [IO.File]::AppendAllText("$folder\asked.log", $c.Request.Url.AbsolutePath + "`r`n")
        try { if (Test-Path $file) { $b = [IO.File]::ReadAllBytes($file); $c.Response.ContentLength64 = $b.Length; $c.Response.OutputStream.Write($b, 0, $b.Length) } else { $c.Response.StatusCode = 404 } } catch { }
        try { $c.Response.Close() } catch { }
    } }).AddArgument($listener).AddArgument($serve)
$server.BeginInvoke() | Out-Null
function Release($version, $setup, $sig) {
    Copy-Item $setup "$serve\setup.exe" -Force; Copy-Item $sig "$serve\setup.sig" -Force
    $r = @{ tag_name = "v$version"; assets = @(@{ name = $name; browser_download_url = "$site/setup.exe" }, @{ name = "$name.sig"; browser_download_url = "$site/setup.sig" }) }
    [IO.File]::WriteAllText("$serve\latest", ($r | ConvertTo-Json -Depth 5))
}
function Asked { if (Test-Path "$serve\asked.log") { @(Get-Content "$serve\asked.log") -contains '/latest' } else { $false } }

$A = [Windows.Automation.AutomationElement]
function Running { @(Get-Process NeatWindows -ErrorAction Ignore | Where-Object { $_.Path -eq $exe })[0] }
function Page { $A::RootElement.FindFirst('Children', (New-Object Windows.Automation.AndCondition (New-Object Windows.Automation.PropertyCondition $A::ProcessIdProperty, (Running).Id), (New-Object Windows.Automation.PropertyCondition $A::NameProperty, 'NeatWindows settings'))) }
function Texts { (Page).FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } }
function Says { try { @(Texts | Where-Object { $_ -match 'version|updated|GitHub|Downloading' }) -join ' / ' } catch { 'no window' } }
function Named($n) { (Page).FindFirst('Descendants', (New-Object Windows.Automation.PropertyCondition $A::NameProperty, $n)) }
function Press($n) { if (-not (WaitFor { (Named $n).Current.IsEnabled })) { throw "no button '$n'; the page says: $(Says)" }; (Named $n).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function About {
    Wait-Started $cfg   # also after an update, which starts it
    Start-Process $exe '--settings' -Wait
    if (-not (WaitFor { Page })) { throw 'the settings did not open' }
    (Named 'About').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
}
function Setup($arguments) { $p = Start-Process "$files\now\$name" $arguments -PassThru; if (-not $p.WaitForExit(40000)) { throw 'the installer did not end' }; $p.ExitCode }
function Start-Installed { Start-Process $exe -WorkingDirectory $to; Wait-Started $cfg; WaitFor { Running } | Out-Null }
function Stop-Installed { if (Running) { Start-Process $exe '--exit' -Wait; WaitFor { -not (Running) } | Out-Null } }
# A text in the windows of the dots, and a real click on it.
function Dots($like) {
    foreach ($w in $A::RootElement.FindAll('Children', (New-Object Windows.Automation.AndCondition (New-Object Windows.Automation.PropertyCondition $A::ProcessIdProperty, (Running).Id), (New-Object Windows.Automation.PropertyCondition $A::NameProperty, 'NeatWindows notifications')))) {
        foreach ($e in $w.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)) { if ($e.Current.Name -match $like -and -not $e.Current.IsOffscreen) { return $e.Current.BoundingRectangle } } }
}
function Click-At($r) { [Mouse]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null; Start-Sleep -Milliseconds 300; [Mouse]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); [Mouse]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 500 }
# The box in which the installer says what went wrong.
function Box { $A::RootElement.FindFirst('Children', (New-Object Windows.Automation.AndCondition (New-Object Windows.Automation.PropertyCondition $A::ClassNameProperty, '#32770'), (New-Object Windows.Automation.PropertyCondition $A::NameProperty, 'NeatWindows'))) }

$env:NEATWINDOWS_TEST_UPDATES = "$site/latest"
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'; $runBefore = (Get-ItemProperty $run).NeatWindows
try {
    # Settings that touch nothing outside: they must survive the update.
    [IO.File]::WriteAllText($cfg, '{"hotkey":["F24"],"holdMs":120,"visibleSeconds":1,"realIcons":false,"doubleClick":false,"updates":false,"taskbar":{"style":"normal","start":"normal"},"notifications":{"on":false},"folders":[{"name":"zz NW keep","x":600,"y":500,"apps":["C:\\Windows\\System32\\notepad.exe"]}]}')
    $code = Setup "--quiet --no-autostart --to `"$to`""
    Check "version $now installs" { $code -eq 0 -and (Get-ItemProperty $key).DisplayVersion -eq $now }
    Stop-Installed; Start-Installed; Start-Sleep 5
    Check 'turned off, it does not look by itself' { -not (Asked) }
    About; Press 'Check for updates'
    Check 'no release yet: says so' { (Says) -match 'no version to download yet' }
    Release $now "$files\now\$name" "$files\now\$name.sig"; Press 'Check for updates'
    Check 'the same version: nothing to do' { (Says) -match 'You have the newest version' }

    $id = (Running).Id; $hash = (Get-FileHash $exe).Hash
    function Unharmed { (Running).Id -eq $id -and (Get-FileHash $exe).Hash -eq $hash }
    Release '99.0.0' "$files\next\$name" "$files\now\$name.sig"; Press 'Check for updates'; Press 'Update now'
    Check 'a signature of another file is refused' { (Says) -match 'not signed' -and (Unharmed) }
    $bytes = [IO.File]::ReadAllBytes("$files\next\$name"); $bytes[$bytes.Length - 5000] = $bytes[$bytes.Length - 5000] -bxor 1; [IO.File]::WriteAllBytes("$files\changed.exe", $bytes)
    Release '99.0.0' "$files\changed.exe" "$files\next\$name.sig"; Press 'Update now'
    Check 'one changed byte is refused' { (Says) -match 'not signed' -and (Unharmed) }
    Release '99.0.1' "$files\now\$name" "$files\now\$name.sig"; Stop-Installed; Start-Installed; $id = (Running).Id
    About; Press 'Check for updates'; Press 'Update now'
    Check 'an old installer passed off as new is refused' { (Says) -match 'another version' -and (Unharmed) }

    # By itself, once it is allowed to.
    Release '99.0.0' "$files\next\$name" "$files\next\$name.sig"; Stop-Installed; Remove-Item "$serve\asked.log" -ErrorAction Ignore
    [IO.File]::WriteAllText($cfg, [IO.File]::ReadAllText($cfg).Replace('"updates": false', '"updates": true'))
    Start-Installed
    Check 'turned on, it looks by itself' { Asked }
    About; Check 'and finds the new version' { (Says) -match 'Version 99.0.0 is available' }

    # The program file cannot be replaced: the old copy must come back.
    $id = (Running).Id; $lock = [IO.File]::Open($exe, 'Open', 'Read', 'Read')
    try { Press 'Update now'; Check 'a failed update says so' { Box } 40 } finally { $lock.Dispose() }
    Check 'and the old version runs again' { (Running) -and (Running).Id -ne $id -and (Get-FileHash $exe).Hash -eq $hash }
    $b = Box; if ($b) { $b.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
    Check 'nothing half finished is left' { -not (Test-Path "$exe.new") }

    About; Check 'it finds the new version again' { (Says) -match 'Version 99.0.0 is available' }
    $id = (Running).Id; Press 'Update now'
    Check 'the update installs' { (Get-ItemProperty $key).DisplayVersion -eq '99.0.0' -and [Reflection.AssemblyName]::GetAssemblyName($exe).Version.Major -eq 99 } 40
    Check 'and the new version runs' { (Running) -and (Running).Id -ne $id }
    Start-Sleep 2; $c = Get-Content $cfg -Raw | ConvertFrom-Json
    Check 'the settings are kept' { $c.holdMs -eq 120 -and $c.updates -and $c.folders[0].name -eq 'zz NW keep' }
    Check 'starting with Windows is as it was' { (Get-ItemProperty $run).NeatWindows -eq $runBefore }
    # A PC that went from Windows 10 to 11 still has the other build: it must get the one for the Windows it has now.
    $right = (Get-FileHash $exe).Hash; $other = if ($windows -eq 11) { 10 } else { 11 }
    Stop-Installed; Start-Sleep 1; Copy-Item "$files\built-for-$other.exe" $exe -Force; Start-Installed
    About; Press 'Update now'
    Check "a build for Windows $other updates to the one for Windows $windows" { (Running) -and (Get-FileHash $exe).Hash -eq $right } 40
    About; Press 'Check for updates'; Check 'and now it is the newest' { (Says) -match 'You have the newest version' }

    # Its own message, in the list behind the grey dot: a click opens the settings, not some window of the program.
    Stop-Installed; $c = Get-Content $cfg -Raw | ConvertFrom-Json; $n = $c.notifications
    $n.on = $n.others = $true; $n.claude = $n.codex = $n.hideBanners = $n.sound = $false
    [IO.File]::WriteAllText($cfg, ($c | ConvertTo-Json -Depth 9)); Start-Installed; Start-Sleep 5
    Start-Process $exe '--updated' -Wait
    if (WaitFor { Dots '^\d+$' } 15) {
        Click-At (Dots '^\d+$'); $entry = WaitFor { Dots 'is updated to version' }
        if ($entry) { Click-At (Dots 'is updated to version') }
        Check 'a click on our own message opens the settings' { $entry -and (Page) }
    } else { 'note  no dot came up, so clicking our own message was not tested (may NeatWindows read notifications here?)' }
    Check 'no errors logged' { -not (Test-Path "$cfg.errors.log") }
} finally {
    $env:NEATWINDOWS_TEST_UPDATES = $null
    $listener.Close()   # or this script would never end
    if (Test-Path $key) { Start-Process $exe '--uninstall --quiet' -Wait; Check 'uninstalling leaves only the settings' { -not (Test-Path $key) -and -not (Test-Path $exe) } 15 }
    Get-Process NeatWindows -ErrorAction Ignore | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
}
"$($script:failed) failed"
if ($script:failed) { exit 1 }
exit 0
