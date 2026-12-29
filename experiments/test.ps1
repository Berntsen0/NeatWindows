# Builds a test copy and runs tests with it, on this PC or in the Windows 11 VM. Prints one line for each test,
# and under it only what went wrong.
#   .\experiments\test.ps1 regress settings            on this PC, one after the other
#   .\experiments\test.ps1 widgets:cases layer:menu    one part of a test; more parts: widgets:show+cases
#   .\experiments\test.ps1 use grid -vm                in the VM, which is started if it is off
#   .\experiments\test.ps1 -list                       the tests, what they check and how long they take
#   .\experiments\test.ps1 -clean                      after a test that was cut off: ends its copy, removes its files.
#                                                      With -vm it does that there, and ends what still runs there
#   .\experiments\test.ps1 -vmOff                      shuts the VM down
# -noBuild     uses the test copy that is there
# -closeLive   closes this PC's own NeatWindows during the tests and starts it again. Some tests need that
# -all         prints everything the tests say. It is always kept in %TEMP%\neatwindows-tests
# Ends with 0 if everything passed, 1 if something failed, 2 if something was skipped: skipped is not tested.
# Tests share the mouse, so run one of these at a time on a desktop. This PC and the VM can work at the same time.
# -alone is for the VM only, which uses it itself: every window that a test leaves open is closed before the next one.
param([Parameter(Position = 0, ValueFromRemainingArguments = $true)][string[]]$names, [switch]$vm, [switch]$noBuild,
    [switch]$closeLive, [switch]$all, [switch]$list, [switch]$clean, [switch]$vmOff, [switch]$alone)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$logs = Join-Path $env:TEMP 'neatwindows-tests'; New-Item -ItemType Directory -Force $logs | Out-Null
$exe = "$PSScriptRoot\NeatWindows-test.exe"

# Seconds it takes, whether this PC's own NeatWindows must be closed, and what it checks. Not here: looks (makes pictures to
# look at), check-pc and hide-icon.
$tests = [ordered]@{
    'regress'     = 25, $false, 'hiding, following and restoring files, settings changed in the file, the Recycle Bin'
    'use'         = 50, $false, 'folders with the mouse and keyboard: open, search, sort, resize, rename, delete, launch'
    'layer'       = 45, $false, 'folders stay beneath apps, the hotkey only works at the desktop. layer:menu is the right-click menu of files'
    'search'      = 60, $false, 'searching all folders and apps from the desktop, and with ! all files'
    'assistant'   = 130, $false, 'the AI assistant with pretend AIs: its small box, chat, settings page, hotkey, stopping, full access'
    'settings'    = 30, $false, 'the settings window, and going back to earlier settings'
    'end-to-end'  = 30, $false, 'dragging real desktop icons into a closed and an opened folder'
    'grid'        = 45, $false, 'the grid, selecting by dragging, the desktop menu'
    'doubleclick' = 45, $false, 'showing the folders by double-clicking the desktop'
    'start'       = 60, $false, 'our Start menu in each look: Windows key, Start button, Win+R, search'
    'dots'        = 45, $true, 'the notification dots, with a pretend Codex and Claude Code and a pretend editor'
    'panel'       = 30, $true, 'the quick panel by the clock: opening and closing it. panel:icon is the main icon and its menu, panel:lock the lock of the keyboard layout: only in the VM'
    'banners'     = 20, $true, 'real notifications of a program: a dot instead of Windows'' banner, and putting that back'
    'network'     = 90, $false, 'files on a mapped drive and in a shared folder, and a server that stops answering. Uses the WebClient service'
    'widgets'     = 220, $true, 'widgets. Parts: show, content, cases, follow, bad, gallery, sets'
    'taskbar'     = 60, $true, 'the clear and blurred taskbar, and putting it back. taskbar:shell restarts Explorer: only in the VM'
    'monitors'    = 60, $false, 'a second monitor that goes off and on or has another scaling: only in the VM. Parts: off, scaling'
    'ask'         = 90, $false, 'icons for all users, which need an administrator: only in the VM. Parts: move, delete'
    'rights'      = 40, $false, 'started as administrator, a folder still takes icons: only in the VM'
    'updates'     = 60, $true, 'the updater against a pretend GitHub. First: updates.ps1 -prepare'
}

if ($list) { foreach ($t in $tests.Keys) { '{0,-12} {1,4} s  {2}{3}' -f $t, $tests[$t][0], $tests[$t][2], $(if ($tests[$t][1]) { ' (needs -closeLive)' }) }; exit 0 }

# ---- The VM. Its name and user are in vm.json, its password in vm-password.txt, both outside the repository.
$vbox = "$env:ProgramFiles\Oracle\VirtualBox\VBoxManage.exe"
$vmFolder = Join-Path $env:LOCALAPPDATA 'NeatWindows-tests'
if ($vm -or $vmOff) {
    if (-not (Test-Path "$vmFolder\vm.json") -or -not (Test-Path $vbox)) { "There is no test VM on this PC ($vmFolder\vm.json, $vbox)."; exit 1 }
    $guest = Get-Content "$vmFolder\vm.json" -Raw | ConvertFrom-Json
}
function Vbox { $ErrorActionPreference = 'Continue'; & $vbox @args 2>&1 | ForEach-Object { "$_" } }
function Get-VmState { ((Vbox showvminfo $guest.vm --machinereadable) -match '^VMState=') -replace '.*"(.*)"', '$1' }
# Runs code in the VM with ordinary rights, but not on its desktop.
function Invoke-Guest($code, $seconds = 60) {
    $code = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes("`$ProgressPreference = 'SilentlyContinue'; $code"))
    Vbox guestcontrol $guest.vm --username $guest.user --passwordfile "$vmFolder\vm-password.txt" run --timeout ($seconds * 1000) --exe 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe' --wait-stdout --wait-stderr '--' powershell -NoProfile -EncodedCommand $code   # a bare -- would be lost on the way
}
function Copy-ToGuest($from, $to) {
    $said = Vbox guestcontrol $guest.vm copyto --username $guest.user --passwordfile "$vmFolder\vm-password.txt" $from $to
    if ($LASTEXITCODE) { throw "nothing could be copied to the VM: $said" }
}
$stuck = 'VirtualBox does not let go of the VM. A VBoxManage that was cut off can hang and hold on to it: end that one, and if no other VM is running also VBoxHeadless and VBoxSVC'
function Start-Guest {
    if ((Get-VmState) -ne 'running') {
        $said = Vbox startvm $guest.vm --type headless
        if ($LASTEXITCODE) { throw "the VM does not start: $said$(if ("$said" -match 'already locked') { ". $stuck" })" }
    }
    $t = [Diagnostics.Stopwatch]::StartNew()
    # A task gets a low priority by default, for the disk too: then every test stands still while Windows Update is at work.
    while (-not ((Invoke-Guest 'if (Get-Process explorer -ErrorAction Ignore) { $a = Get-ScheduledTask agent
        if ($a.Settings.Priority -gt 6) { $a.Settings.Priority = 5; Set-ScheduledTask -InputObject $a | Out-Null; Stop-ScheduledTask agent }
        Start-ScheduledTask agent; "UP" }' 20) -match 'UP')) {
        if ($t.Elapsed.TotalSeconds -gt 180) { throw 'the desktop of the VM did not come up' }
        Start-Sleep 3
    }
    if ($t.Elapsed.TotalSeconds -gt 15) { Start-Sleep 8 }   # just started: Windows is still busy with itself
    Vbox controlvm $guest.vm setvideomodehint 2560 1440 32 | Out-Null   # widgets needs this much room at 125%
}
$busy = @'
Set-Location C:\t
function Busy { @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -like '*File C:\t\running.ps1*' }) }
function End-Job { Busy | ForEach-Object { taskkill /T /F /PID $_.ProcessId 2>&1 | Out-Null } }

'@
# Runs a script on the VM's desktop through its agent: a loop that starts C:\t\job.ps1 and writes out.txt and done.
# What the script says is passed on as it comes, so that a test that hangs is seen. The waiting is done on this side,
# with short looks at the files: a program that is waited for with "guestcontrol run" keeps most of a core busy in the VM.
function Invoke-GuestJob($text, $seconds) {
    [IO.File]::WriteAllText("$logs\job.ps1", $text); Copy-ToGuest "$logs\job.ps1" 'C:\t\job.tmp'
    $script:jobCode = 1
    $said = @(Invoke-Guest ($busy + @'
$c = [Diagnostics.Stopwatch]::StartNew()
while ((Busy).Count -and $c.Elapsed.TotalSeconds -lt 60) { Start-Sleep -Milliseconds 500 }
if ((Busy).Count) { 'FAIL  the VM is still busy with an earlier job. If nobody is using it: test.ps1 -clean -vm'; exit }
Remove-Item job.ps1 -ErrorAction Ignore
Move-Item job.tmp job.ps1; $c.Restart()
while (Test-Path job.ps1) {
  if ($c.Elapsed.TotalSeconds -gt 25) { Remove-Item job.ps1; 'FAIL  the job agent does not run in the VM'; exit }
  Start-Sleep -Milliseconds 30
}
Remove-Item done -ErrorAction Ignore   # of the job before this one, which may have ended only just now
'started'
'@) 120)
    if ($said[-1] -ne 'started') { $said; return }
    $login = '--username', $guest.user, '--passwordfile', "$vmFolder\vm-password.txt"
    $out = "$logs\vm-out.txt"; $shown = 0; $t = [Diagnostics.Stopwatch]::StartNew()
    do {
        Start-Sleep 2
        Vbox guestcontrol $guest.vm stat @login 'C:\t\done' | Out-Null; $ended = $LASTEXITCODE -eq 0
        # Windows asks for an administrator, and only keys from outside the VM can answer (Expect-Question in desktop.ps1).
        if ($names -match '^(ask|rights)\b') {
            Vbox guestcontrol $guest.vm copyfrom @login 'C:\t\answer' "$logs\answer" | Out-Null
            if ($LASTEXITCODE -eq 0) {
                $key = if ((Get-Content "$logs\answer") -eq 'no') { '31', 'b1' } else { '15', '95' }   # N or Y, with Alt
                Vbox controlvm $guest.vm keyboardputscancode 38 $key[0] $key[1] b8 | Out-Null; Remove-Item "$logs\answer"
            }
        }
        # Without the old copy: an empty file does not replace it, and is no error either.
        if (Test-Path $out) { Remove-Item $out }; Vbox guestcontrol $guest.vm copyfrom @login 'C:\t\out.txt' $out | Out-Null
        if (Test-Path $out) {
            $lines = [IO.File]::ReadAllText($out) -split "`r?`n"   # the last one is not finished
            for (; $shown -lt $lines.Count - 1; $shown++) { $lines[$shown] }
        }
        if (-not $ended -and $t.Elapsed.TotalSeconds -gt $seconds) { Invoke-Guest ($busy + 'End-Job') | Out-Null; 'FAIL  the job took too long and was ended'; return }
    } until ($ended)
    Vbox guestcontrol $guest.vm copyfrom @login 'C:\t\done' "$logs\vm-done.txt" | Out-Null
    $script:jobCode = [int]([IO.File]::ReadAllText("$logs\vm-done.txt").Trim())
}

if ($vmOff) {
    $state = Get-VmState   # empty if VirtualBox does not say
    if ($state -and $state -ne 'running') { 'The VM is off.'; exit 0 }
    if ($state) {
        Vbox guestcontrol $guest.vm closesession --all | Out-Null   # one that hangs would hold on to the VM
        Invoke-Guest 'shutdown /s /t 0' | Out-Null
    }
    $t = [Diagnostics.Stopwatch]::StartNew(); while ((Get-VmState) -ne 'poweroff' -and $t.Elapsed.TotalSeconds -lt 90) { Start-Sleep 1 }
    $state = Get-VmState
    if ($state -eq 'poweroff') { 'The VM is off.'; exit 0 }
    "FAIL  the VM is not off: $(if ($state) { $state } else { $stuck })"; exit 1
}

# ---- Cleaning up after a test that was cut off. Only test copies, their settings, files named "zz NW", keys and mouse
# buttons that are still down, and the desktop icons if they were turned on or off.
function Clear-Leftovers {
    Add-Type -Path "$repo\DesktopView.cs"; . "$PSScriptRoot\desktop.ps1"
    [Desk]::LetGo()
    foreach ($p in Get-CimInstance Win32_Process -Filter "Name like 'NeatWindows-test%'") {
        if ($p.CommandLine -match '"([^"]+\.json)"') { Start-Process $p.ExecutablePath -ArgumentList "`"$($Matches[1])`" --exit" -Wait }
        $left = Get-Process -Id $p.ProcessId -ErrorAction Ignore
        if ($left -and -not $left.WaitForExit(4000)) { Stop-Process -Id $p.ProcessId -Force }
    }
    foreach ($c in Get-ChildItem "$env:TEMP\neatwindows-*\config.json" -ErrorAction Ignore) {
        # A broken file, which some tests leave on purpose, or a hidden icon that is gone makes the program ask. Then there is nothing to restore.
        try { $hidden = @((Get-Content $c.FullName -Raw -Encoding UTF8 | ConvertFrom-Json).hidden | Where-Object { $_ -and (Test-Path -LiteralPath $_) }).Count } catch { continue }
        if (-not $hidden -or -not (Test-Path $exe)) { continue }
        $p = Start-Process $exe -ArgumentList "`"$($c.FullName)`" --restore" -PassThru
        if (-not $p.WaitForExit(15000)) { Stop-Process -Id $p.Id -Force; "FAIL  files stay hidden: $($c.FullName)"; exit 1 }
    }
    Get-ChildItem ([Environment]::GetFolderPath('Desktop')) -Force | Where-Object Name -like 'zz NW*' | ForEach-Object { "removed: $($_.Name)" }
    Remove-TestFiles
    if (Test-Path $iconsNote) { Restore-Icons; 'the desktop icons are on or off again as they were' }
}
if ($clean -and -not $vm) {
    Clear-Leftovers
    if (-not $names) { 'clean'; exit 0 }
}

$names = @($names | Where-Object { $_ })
if (-not $names -and -not $clean) { "Which tests? $($tests.Keys -join ', '). -list says what they check."; exit 1 }
foreach ($n in $names) { if (($n -split ':')[0] -notin $tests.Keys) { "There is no test '$n'. Use: $($tests.Keys -join ', ')."; exit 1 } }

# ---- Building
if (-not $noBuild) {
    if ($vm) { $exe = "$PSScriptRoot\NeatWindows-test11.exe" }
    & "$repo\build.ps1" -out $exe -windows $(if ($vm) { 11 } elseif ([Environment]::OSVersion.Version.Build -ge 22000) { 11 } else { 10 })
    if ($LASTEXITCODE) { 'FAIL  it does not build'; exit 1 }
}

if ($vm) {
    Start-Guest
    if ($clean) {
        Vbox guestcontrol $guest.vm closesession --all | Out-Null   # those of runs that were cut off on this side
        Invoke-Guest ($busy + 'End-Job') | Out-Null
    }
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $zip = "$logs\vm.zip"; if (Test-Path $zip) { Remove-Item $zip }
    $z = [IO.Compression.ZipFile]::Open($zip, 'Create')
    try {
        $put = { param($file, $as) [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $file, $as) | Out-Null }
        & $put "$repo\DesktopView.cs" 'DesktopView.cs'
        & $put "$PSScriptRoot\NeatWindows-test11.exe" 'experiments/NeatWindows-test.exe'
        foreach ($f in Get-ChildItem "$PSScriptRoot\*.ps1") { & $put $f.FullName "experiments/$($f.Name)" }
    } finally { $z.Dispose() }
    Copy-ToGuest $zip 'C:\t\nw.zip'
    $limit = 30; foreach ($n in $names) { $limit += $tests[($n -split ':')[0]][0] * 3 + 60 }
    $run = if ($names) { "& C:\t\nw\experiments\test.ps1 '" + ($names -join "' '") + "' -noBuild -alone -all:`$$all; `$code = `$LASTEXITCODE; if (`$code -eq 1) { Say-Updating }; exit `$code" }
    # What a cut-off test left there is in the way of every other one, and nothing in the VM belongs to anybody.
    Invoke-GuestJob @"
function Say-Updating { if (Get-Process TiWorker -ErrorAction Ignore) { 'NOTE  Windows in the VM is installing updates. Until that is done tests are slow, and one that fails says nothing.' } }
Say-Updating
`$env:NEATWINDOWS_ANSWERS = 'C:\t\answer'
Get-Process NeatWindows-test -ErrorAction Ignore | Stop-Process -Force; Start-Sleep -Milliseconds 500
Expand-Archive C:\t\nw.zip C:\t\nw -Force
# Windows looks a new program over at its first start, which can take many seconds. Not during a test.
(Start-Process C:\t\nw\experiments\NeatWindows-test.exe -ArgumentList 'C:\t\none.json --exit' -PassThru).WaitForExit(60000) | Out-Null
& C:\t\nw\experiments\test.ps1 -clean
$run
"@ $limit | Where-Object { $_ -ne 'clean' }
    if ($jobCode -eq 1) { Vbox controlvm $guest.vm screenshotpng "$logs\vm.png" | Out-Null; "the VM's screen: $logs\vm.png" }
    exit $jobCode
}

# ---- Running
$live = $null
$needs = @($names | Where-Object { $tests[($_ -split ':')[0]][1] })
if ($needs) {
    $live = Get-Process NeatWindows -ErrorAction Ignore | Where-Object { $_.Path -and $_.Path -notlike "$env:TEMP\*" } | Select-Object -First 1
    if ($live -and -not $closeLive) { "SKIPPED  $($needs -join ', '): add -closeLive, the running NeatWindows is in the way"; $names = @($names | Where-Object { $_ -notin $needs }); $live = $null; $skippedAny = $true }
}
$failedAny = $false
# The programs with a window, without those that are part of Windows' desktop: the taskbar, notifications, the Start menu.
function Get-Windowed { @(Get-Process | Where-Object { $_.MainWindowHandle -ne 0 -and $_.Name -ne 'explorer' -and $_.Path -notlike "$env:SystemRoot\SystemApps\*" }) }
$before = (Get-Windowed).Id
try {
    if ($live) {
        $livePath = $live.Path
        Start-Process $livePath -ArgumentList '--exit' -Wait
        if (-not $live.WaitForExit(10000)) { throw 'the running NeatWindows did not close' }
        Start-Sleep 2   # Explorer shows its shortcuts again
    }
    foreach ($n in $names) {
        # Such as a program that keys opened which were meant for a window that did not come. It would stay in front.
        if ($alone) {
            Get-Windowed | Where-Object { $_.Id -notin $before } | ForEach-Object { "    closed what was left open: $($_.Name)"; Stop-Process -Id $_.Id -Force -ErrorAction Ignore }
            foreach ($w in @((New-Object -ComObject Shell.Application).Windows())) { '    closed what was left open: a folder window'; try { $w.Quit() } catch { } }
        }
        $test, $part = $n -split ':', 2
        $log = "$logs\$($n -replace '[:+]', '-').txt"; $clock = [Diagnostics.Stopwatch]::StartNew()
        $run = "powershell -NoProfile -ExecutionPolicy Bypass -File `"$PSScriptRoot\$test.ps1`""
        if ($part) { $run += ' -part "' + $part.Replace('+', ',') + '"' }
        $p = Start-Process cmd -ArgumentList "/c $run > `"$log`" 2>&1" -NoNewWindow -PassThru
        $null = $p.Handle   # else its exit code is lost
        $late = -not $p.WaitForExit(($tests[$test][0] * 3 + 60) * 1000)
        if ($late) { $ErrorActionPreference = 'Continue'; taskkill /T /F /PID $p.Id 2>&1 | Out-Null; $ErrorActionPreference = 'Stop' }
        $lines = @(Get-Content $log); $time = [int]$clock.Elapsed.TotalSeconds
        $ok = @($lines -match '^\s*ok\b').Count; $bad = @($lines -match '^\s*FAIL\b'); $skipped = @($lines -match '^\s*SKIPPED\b')
        # The exit code alone is not to be trusted, nor is a test that checked nothing.
        $state = if ($late -or $bad -or $p.ExitCode -notin 0, 2) { 'FAIL' } elseif ($skipped) { 'SKIPPED' } elseif (-not $ok) { 'FAIL' } else { 'PASS' }
        if ($state -eq 'SKIPPED' -and $ok) { $state = 'PASS' }
        if ($state -eq 'FAIL') { $failedAny = $true }; if ($skipped) { $skippedAny = $true }
        '{0,-8} {1,-22} {2} ok, {3} failed{4}, {5} s' -f $state, $n, $ok, $bad.Count, $(if ($skipped) { ", $($skipped.Count) skipped" }), $time
        if ($all) { $lines | ForEach-Object { "    $_" } }
        else {
            $bad + $skipped | ForEach-Object { "    $_" }
            if ($late) { '    it took too long and was ended'; Clear-Leftovers | ForEach-Object { "    $_" } }   # or they are in the way of the next test
            if ($state -eq 'FAIL') { if (-not $bad) { $lines | Select-Object -Last 14 | ForEach-Object { "    $_" } }; "    everything it said: $log" }
        }
    }
} finally {
    # By Explorer: from here it would pass the environment variables of this window on to every program opened with it.
    if ($live) { Start-Process explorer.exe -ArgumentList "`"$livePath`"" }
}
if ($failedAny) { exit 1 }
if ($skippedAny) { exit 2 }
exit 0
