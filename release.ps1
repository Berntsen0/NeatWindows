# Prepares a version for other people: builds both installers, signs them and packs the .zip.
#   .\release.ps1                      everything into release\v<version>\. Nothing is uploaded.
#   .\release.ps1 -publish -notes "What is new"    also puts it on GitHub, where installed copies find it
#   .\release.ps1 -newKey              once: makes the signing key and prints the public half for Updates.cs
#   .\release.ps1 -saveKey E:\key.xml  a copy of the key WITHOUT protection, to keep somewhere safe
#   .\release.ps1 -loadKey E:\key.xml  puts that copy back, on a new PC for example
# The version is the AssemblyVersion in NeatWindows.cs. Raise it for every release: a copy only
# updates to a higher one. Without the signing key installed copies cannot be updated any more.
param([switch]$publish, [string]$notes, [switch]$newKey, [string]$saveKey, [string]$loadKey,
    [string]$source = $PSScriptRoot, [string]$to, [int[]]$windows = @(10, 11))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security, System.IO.Compression, System.IO.Compression.FileSystem
# Only this Windows user can read it. Never in the repository.
$keyFile = "$env:LOCALAPPDATA\NeatWindows-release\signing-key.dat"

function New-Rsa($xml) {
    $rsa = if ($xml) { New-Object Security.Cryptography.RSACryptoServiceProvider } else { New-Object Security.Cryptography.RSACryptoServiceProvider 3072 }
    $rsa.PersistKeyInCsp = $false
    if ($xml) { $rsa.FromXmlString($xml) }
    $rsa
}
function Save-Key($xml) {
    if (Test-Path $keyFile) { throw "There is a key already: $keyFile. Replacing it would cut off every installed copy." }
    New-Item -ItemType Directory -Force (Split-Path $keyFile) | Out-Null
    [IO.File]::WriteAllBytes($keyFile, [Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($xml), $null, 'CurrentUser'))
}
function Read-Key {
    if (-not (Test-Path $keyFile)) { throw "No signing key in $keyFile. Use -loadKey, or -newKey if there never was one." }
    [Text.Encoding]::UTF8.GetString([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($keyFile), $null, 'CurrentUser'))
}

if ($newKey) { $rsa = New-Rsa; Save-Key $rsa.ToXmlString($true); $rsa.ToXmlString($false); return }
if ($loadKey) { $xml = [IO.File]::ReadAllText((Resolve-Path $loadKey)); (New-Rsa $xml).ToXmlString($true) | Out-Null; Save-Key $xml; 'The key is in place.'; return }
if ($saveKey) {
    if (Test-Path $saveKey) { throw "$saveKey exists already" }
    [IO.File]::WriteAllText($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($saveKey), (Read-Key))
    "Saved. Whoever has $saveKey can make updates that every copy of NeatWindows trusts: keep it off the internet."; return
}

$version = [regex]::Match([IO.File]::ReadAllText("$source\NeatWindows.cs"), 'AssemblyVersion\("(\d+\.\d+\.\d+)\.0"\)').Groups[1].Value
if (-not $version) { throw 'No version found in NeatWindows.cs' }
$tag = "v$version"
$repo = 'Berntsen0/NeatWindows'
if ($publish) {
    # Everything that can go wrong is checked before anything is built or sent.
    if (-not $notes) { throw 'Say what is new with -notes' }
    # A command that fails says nothing on its output, which would look like a good answer: hence Ask.
    function Ask($what, $command) { $answer = & $command; if ($LASTEXITCODE) { throw "$what did not work, so nothing is published. Try again later" }; $answer }
    if (Ask 'git status' { git -C $source status --porcelain }) { throw 'There are changes that are not committed' }
    Ask 'Asking GitHub for the newest code' { git -C $source fetch -q origin }
    if ((Ask 'git rev-parse' { git -C $source rev-parse HEAD }) -ne (Ask 'git rev-parse' { git -C $source rev-parse origin/main })) { throw 'This is not what is on GitHub: push first' }
    if ((Ask 'Asking GitHub about the repository' { gh repo view $repo --json visibility --jq .visibility }) -ne 'PUBLIC') { throw 'The repository is private, so nobody could download it' }
    if (Ask 'Asking GitHub for the tags' { git -C $source ls-remote --tags origin "refs/tags/$tag" }) { throw "$tag exists already: raise the version in NeatWindows.cs" }
}

$rsa = New-Rsa (Read-Key)
$public = $rsa.ToXmlString($false)
if (-not [IO.File]::ReadAllText("$source\Updates.cs").Contains($public)) { throw 'Updates.cs holds another public key, so installed copies would refuse this' }
if (-not $to) { $to = "$PSScriptRoot\release\$tag" }
New-Item -ItemType Directory -Force $to | Out-Null
$to = (Resolve-Path $to).Path
& "$source\build-setup.ps1" -folder $to -windows $windows
if ($LASTEXITCODE) { throw 'The build failed' }

$files = @()
foreach ($w in $windows) {
    $exe = "$to\NeatWindows-Setup-Windows$w.exe"
    if ([Reflection.AssemblyName]::GetAssemblyName($exe).Version.ToString(3) -ne $version) { throw "$exe has another version" }
    $bytes = [IO.File]::ReadAllBytes($exe)
    $signature = $rsa.SignData($bytes, 'SHA256')
    if (-not (New-Rsa $public).VerifyData($bytes, 'SHA256', $signature)) { throw 'The signature does not fit' }
    [IO.File]::WriteAllText("$exe.sig", [Convert]::ToBase64String($signature))
    $files += $exe, "$exe.sig"
}
$zip = "$to\NeatWindows-Setup-$version.zip"
if (Test-Path $zip) { Remove-Item $zip }
$readme = [Text.Encoding]::UTF8.GetBytes([IO.File]::ReadAllText("$source\setup\README.txt").Replace('{version}', $version))
$pack = [IO.Compression.ZipFile]::Open($zip, 'Create')
foreach ($f in $files | Where-Object { $_ -like '*.exe' }) { [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($pack, $f, (Split-Path $f -Leaf)) | Out-Null }
$entry = $pack.CreateEntry('README.txt').Open(); $entry.Write($readme, 0, $readme.Length); $entry.Dispose(); $pack.Dispose()
$files += $zip
"NeatWindows $version is ready in $to"

if ($publish) {
    # As a file: Windows PowerShell breaks an argument with double quotes in it into pieces.
    $notesFile = [IO.Path]::GetTempFileName()
    try {
        [IO.File]::WriteAllText($notesFile, $notes)
        gh release create $tag @files --repo $repo --title "NeatWindows $version" --notes-file $notesFile
        if ($LASTEXITCODE) { throw 'GitHub did not take it' }
    } finally { Remove-Item $notesFile }
}
