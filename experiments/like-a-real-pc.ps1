# Gives the test VM the rights and the look of an ordinary PC. Run it as administrator in the VM, never on a PC in use.
# Earlier the test user got full rights to the desktop for all users, which hides the problems other people have.
# -scale 125 or 150 sets the size of everything on screen; it needs a new sign-in. Laptops often come with 125 or 150.
param([ValidateSet(100, 125, 150)][int]$scale = 100)
$ErrorActionPreference = 'Stop'
if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'VirtualBox') { 'SKIPPED: this is not the VM'; exit 2 }
$public = [Environment]::GetFolderPath('CommonDesktopDirectory')
$me = "$env:COMPUTERNAME\$env:USERNAME"
# Windows itself gives the user who installed it the second entry: deleting icons there, but not hiding them.
icacls $public /remove:g $me /q | Out-Null
if (-not $LASTEXITCODE) { icacls $public /grant "${me}:(OI)(CI)(IO)(DE,DC)" /q | Out-Null }
if ($LASTEXITCODE) { "the rights could not be changed ($LASTEXITCODE)"; exit 1 }
$desk = 'HKCU:\Control Panel\Desktop'
Set-ItemProperty $desk LogPixels ([int]($scale * 96 / 100)) -Type DWord
Set-ItemProperty $desk Win8DpiScaling ([int]($scale -ne 100)) -Type DWord
icacls $public
"scale $scale% from the next sign-in"
