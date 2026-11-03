# Builds the BeBoosted installer: a self-contained win-x64 Release publish wrapped by
# Inno Setup 6 into publish\BeBoosted-Setup-<version>.exe.
#   .\bb package     build the installer
#   .\bb install     build it, then install/update this machine's copy (data is kept)
param([switch]$Install)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'src\BeBoosted.Desktop\BeBoosted.Desktop.csproj'
$publishDir = Join-Path $repo 'publish\win-x64'
$outputDir = Join-Path $repo 'publish'

$iscc = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    throw 'Inno Setup 6 (ISCC.exe) was not found. Install it from https://jrsoftware.org/isdl.php'
}

$version = (& dotnet msbuild $project -getProperty:Version).Trim()
if ($LASTEXITCODE -ne 0 -or -not $version) { throw 'Could not read the app version.' }

Write-Host "Publishing BeBoosted $version (Release, win-x64, self-contained) ..."
if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }
& dotnet publish $project -c Release -r win-x64 --self-contained -o $publishDir
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

Write-Host 'Compiling the installer ...'
& $iscc /Q "/DAppVersion=$version" "/DSourceDir=$publishDir" "/DOutputDir=$outputDir" `
    (Join-Path $PSScriptRoot 'BeBoosted.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed.' }

$setup = Join-Path $outputDir "BeBoosted-Setup-$version.exe"
Write-Host "Installer: $setup"

if ($Install) {
    Write-Host 'Installing (closes a running copy first; your data is backed up and kept) ...'
    $log = Join-Path $outputDir 'install.log'
    $p = Start-Process -FilePath $setup -Wait -PassThru `
        -ArgumentList '/SILENT', '/CLOSEAPPLICATIONS', '/NORESTART', "/LOG=`"$log`""
    if ($p.ExitCode -ne 0) { throw "Setup exited with code $($p.ExitCode); see $log" }
    Write-Host "Installed to $env:LOCALAPPDATA\Programs\BeBoosted. Open it from the Start menu or desktop."
}
