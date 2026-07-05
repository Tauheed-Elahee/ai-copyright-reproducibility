# Builds and installs aicr (CLI) and aicr-gui (GUI) for the current user.
# No admin required. Requires the .NET 10 SDK.
#
#   Usage:   powershell -ExecutionPolicy Bypass -File scripts\install-windows.ps1 [-Uninstall]
#
# Installs to:
#   %LOCALAPPDATA%\Programs\aicr\{cli,gui}   self-contained publish output
#   Start Menu                                "AI Copyright Reproducibility" shortcut
#   User PATH                                 cli directory (for `aicr`)
#   Add/Remove Programs                       per-user uninstall entry
param([switch]$Uninstall)

$ErrorActionPreference = 'Stop'

$repo        = Split-Path -Parent $PSScriptRoot
$installDir  = Join-Path $env:LOCALAPPDATA 'Programs\aicr'
$cliDir      = Join-Path $installDir 'cli'
$guiDir      = Join-Path $installDir 'gui'
$shortcut    = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\AI Copyright Reproducibility.lnk'
$uninstKey   = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\aicr'

function Remove-CliFromUserPath {
    $path = [Environment]::GetEnvironmentVariable('Path', 'User')
    if ($path) {
        $parts = $path -split ';' | Where-Object { $_ -and $_ -ne $cliDir }
        [Environment]::SetEnvironmentVariable('Path', ($parts -join ';'), 'User')
    }
}

if ($Uninstall) {
    Remove-Item -Recurse -Force $installDir -ErrorAction SilentlyContinue
    Remove-Item -Force $shortcut            -ErrorAction SilentlyContinue
    Remove-Item -Force $uninstKey           -ErrorAction SilentlyContinue
    Remove-CliFromUserPath
    Write-Host 'aicr uninstalled.'
    exit 0
}

$rid = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }

Write-Host "Publishing self-contained builds for $rid (this may take a minute)..."
dotnet publish (Join-Path $repo 'src\cli\AICopyrightReproducibility.csproj') `
    -c Release -r $rid --self-contained -o $cliDir
if ($LASTEXITCODE -ne 0) { throw 'CLI publish failed.' }
dotnet publish (Join-Path $repo 'src\gui\AICopyrightReproducibility.Gui.csproj') `
    -c Release -r $rid --self-contained -o $guiDir
if ($LASTEXITCODE -ne 0) { throw 'GUI publish failed.' }

# Start Menu shortcut (the exe carries the icon via ApplicationIcon).
$shell = New-Object -ComObject WScript.Shell
$lnk = $shell.CreateShortcut($shortcut)
$lnk.TargetPath       = Join-Path $guiDir 'aicr-gui.exe'
$lnk.WorkingDirectory = $guiDir
$lnk.Description      = 'Run and analyse AI copyright reproducibility experiments'
$lnk.Save()

# Put the CLI on the user PATH.
$userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
if (($userPath -split ';') -notcontains $cliDir) {
    [Environment]::SetEnvironmentVariable('Path', "$userPath;$cliDir".Trim(';'), 'User')
}

# Keep a copy of this script alongside the install so the Add/Remove Programs
# uninstall entry works even if the source checkout moves.
Copy-Item $PSCommandPath (Join-Path $installDir 'install-windows.ps1') -Force

# Register in Add/Remove Programs (per-user).
$version = ([xml](Get-Content (Join-Path $repo 'src\gui\AICopyrightReproducibility.Gui.csproj'))).
    Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
New-Item -Path $uninstKey -Force | Out-Null
Set-ItemProperty $uninstKey DisplayName     'AI Copyright Reproducibility (aicr)'
Set-ItemProperty $uninstKey DisplayVersion  "$version"
Set-ItemProperty $uninstKey Publisher       'Tauheed Elahee'
Set-ItemProperty $uninstKey DisplayIcon     (Join-Path $guiDir 'aicr-gui.exe')
Set-ItemProperty $uninstKey InstallLocation $installDir
Set-ItemProperty $uninstKey NoModify        1 -Type DWord
Set-ItemProperty $uninstKey NoRepair        1 -Type DWord
Set-ItemProperty $uninstKey UninstallString `
    "powershell.exe -ExecutionPolicy Bypass -File `"$(Join-Path $installDir 'install-windows.ps1')`" -Uninstall"

Write-Host ''
Write-Host 'Installed:'
Write-Host '  GUI:  Start Menu > AI Copyright Reproducibility'
Write-Host '  CLI:  aicr   (open a new terminal for PATH to take effect)'
