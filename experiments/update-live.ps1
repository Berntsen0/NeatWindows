# Gives this PC the program as the code is now: builds it, closes the running copy, replaces it, starts it again
# and checks that no folder, item, widget or hidden file got lost. If the new one does not run, the old one comes back.
# Run the tests first. The program and settings from before are kept in %LOCALAPPDATA%\NeatWindows-tests\before.
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot; $live = "$repo\NeatWindows.exe"; $cfg = "$repo\config.json"
$keep = Join-Path $env:LOCALAPPDATA "NeatWindows-tests\before\$(Get-Date -Format yyyy-MM-dd-HHmmss)"
. "$PSScriptRoot\desktop.ps1"   # for Wait-Started
function Read-Counts {
    $c = Get-Content $cfg -Raw -Encoding UTF8 | ConvertFrom-Json
    [pscustomobject]@{ Folders = @($c.folders).Count; Items = @($c.folders | ForEach-Object { $_.apps }).Count; Widgets = @($c.widgets).Count
        Hidden = @($c.hidden).Count; ReallyHidden = @($c.hidden | Where-Object { (Test-Path -LiteralPath $_) -and (Get-Item -LiteralPath $_ -Force).Attributes -band [IO.FileAttributes]::Hidden }).Count }
}
function Get-Live { Get-Process NeatWindows -ErrorAction Ignore | Where-Object Path -eq $live | Select-Object -First 1 }
# By Explorer, as Windows does. Started from here it would get the environment variables of this window, and pass them on
# to every program that the user opens with it.
function Start-Live { Start-Process explorer.exe -ArgumentList "`"$live`""; Wait-Started $cfg; Start-Sleep 2 }   # it can still save its settings
# The file can be in use for a moment after the program has ended.
function Set-Live($from) { for ($n = 1; ; $n++) { try { Copy-Item $from $live -Force; return } catch { if ($n -eq 20) { throw }; Start-Sleep -Milliseconds 250 } } }

New-Item -ItemType Directory -Force $keep | Out-Null
& "$repo\build.ps1" -out "$keep\new.exe"
if ($LASTEXITCODE) { 'FAIL  it does not build; nothing was changed'; exit 1 }
$before = Read-Counts
foreach ($f in $live, $cfg) { if (Test-Path $f) { Copy-Item $f $keep } }
$p = Get-Live
if ($p) {
    Start-Process $live -ArgumentList '--exit' -Wait
    if (-not $p.WaitForExit(15000)) {
        # It was told to end and still will. So wait for that and start it again, or the user is left without it.
        if ($p.WaitForExit(90000)) { Start-Live; "FAIL  the running copy took too long to close. Nothing was replaced, and it runs again: $([bool](Get-Live))" }
        else { 'FAIL  the running copy does not close, although it was told to. Nothing was replaced. End it in Task Manager and start it again' }
        exit 1
    }
}
$after = $null
try { Set-Live "$keep\new.exe"; Remove-Item "$keep\new.exe"; Start-Live; $after = Read-Counts } catch { "      $_" }
if (-not (Get-Live)) {
    'FAIL  the new program does not run'
    if (Test-Path "$keep\NeatWindows.exe") { Set-Live "$keep\NeatWindows.exe"; Start-Live; "      the one from before is running again: $([bool](Get-Live))" }
    exit 1
}
if ($after -and -not (Compare-Object ($before.PSObject.Properties.Value) ($after.PSObject.Properties.Value) -SyncWindow 0)) {
    "ok    running: $((Get-Item $live).VersionInfo.FileVersion), $($after.Folders) folders, $($after.Items) items, $($after.Widgets) widgets, $($after.Hidden) hidden files"
    "from before: $keep"; exit 0
}
"FAIL  before: $before"; "      after:  $after"; "The program and settings from before are in $keep"
exit 1
