#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$OutputDirectory = 'artifacts',
    [switch]$Force,
    [ValidatePattern('^v\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$')]
    [string]$ReleaseTag
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$projectFile = Join-Path $repoRoot 'src\DevCli\DevCli.csproj'
$installerScript = Join-Path $PSScriptRoot 'setup\deco.iss'

if ([System.IO.Path]::IsPathRooted($OutputDirectory))
{
    $finalOutputDirectory = $OutputDirectory
}
else
{
    $finalOutputDirectory = Join-Path $repoRoot $OutputDirectory
}

[xml]$project = Get-Content -LiteralPath $projectFile -Raw
$version = [string]$project.Project.PropertyGroup.Version
if ([string]::IsNullOrWhiteSpace($version))
{
    throw "Could not read Version from $projectFile."
}

$assemblyVersion = [string]$project.Project.PropertyGroup.AssemblyVersion
$fileVersion = [string]$project.Project.PropertyGroup.FileVersion
$informationalVersion = [string]$project.Project.PropertyGroup.InformationalVersion
if ($version -ne $informationalVersion)
{
    throw "Version '$version' does not match InformationalVersion '$informationalVersion'."
}
$numericVersionCore = ($version -split '[-+]', 2)[0]
$expectedNumericVersion = $numericVersionCore
if ($numericVersionCore.Split('.').Count -eq 3) { $expectedNumericVersion += '.0' }
if ($assemblyVersion -ne $expectedNumericVersion)
{
    throw "AssemblyVersion '$assemblyVersion' does not match Version '$version'."
}
if ($fileVersion -ne $expectedNumericVersion)
{
    throw "FileVersion '$fileVersion' does not match Version '$version'."
}
if (-not [string]::IsNullOrWhiteSpace($ReleaseTag))
{
    $tagVersion = $ReleaseTag.TrimStart('v')
    if ($tagVersion -match '-' -or $tagVersion -ne $version)
    {
        throw "ReleaseTag '$ReleaseTag' is not an authorized match for Version '$version'."
    }
}

$numericVersion = ($version -split '[-+]', 2)[0]
if ($numericVersion -notmatch '^\d+\.\d+\.\d+(\.\d+)?$')
{
    throw "Version '$version' cannot be represented in Windows installer metadata."
}
if ($numericVersion.Split('.').Count -eq 3) { $numericVersion += '.0' }

$compiler = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
if (-not $compiler)
{
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
    )
    $compiler = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (-not $compiler)
{
    throw 'Inno Setup 6 is required. Install the free compiler from https://jrsoftware.org/isinfo.php, then rerun this script.'
}

$outputName = "deco-$version-win-x64-setup.exe"
$finalInstaller = Join-Path $finalOutputDirectory $outputName
if ((Test-Path -LiteralPath $finalInstaller) -and -not $Force)
{
    throw "Installer already exists: $finalInstaller. Choose another -OutputDirectory or pass -Force to replace it."
}

$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('deco-installer-' + [Guid]::NewGuid().ToString('N'))
$payloadDirectory = Join-Path $tempRoot 'payload'
$compiledDirectory = Join-Path $tempRoot 'compiled'
New-Item -ItemType Directory -Path $payloadDirectory, $compiledDirectory -Force | Out-Null

try
{
    & dotnet build (Join-Path $repoRoot 'DevCli.slnx') -c Release -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Solution build failed (exit $LASTEXITCODE)." }

    & dotnet test (Join-Path $repoRoot 'DevCli.slnx') -c Release -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Test suite failed (exit $LASTEXITCODE)." }

    & (Join-Path $repoRoot 'tests\packaging\UserPathTests.ps1')

    # ILLinkTargetsPath cleared: the 11.0.0 ILLink package props point at a
    # build\Microsoft.NET.ILLink.targets that no longer ships (MSB4019), and
    # linking is unused here because nothing sets PublishTrimmed.
    & dotnet publish $projectFile -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:ILLinkTargetsPath= `
        -o $payloadDirectory --nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Self-contained publish failed (exit $LASTEXITCODE)." }

    $exe = Join-Path $payloadDirectory 'deco.exe'
    if (-not (Test-Path -LiteralPath $exe)) { throw 'Publish did not produce deco.exe.' }

    $driverSource = Join-Path $repoRoot 'src\DevCli\bin\Release\net11.0\.playwright'
    if (-not (Test-Path -LiteralPath $driverSource))
    {
        throw "Playwright driver files are missing: $driverSource"
    }

    $driverTarget = Join-Path $payloadDirectory '.playwright'
    if (Test-Path -LiteralPath $driverTarget) { Remove-Item -LiteralPath $driverTarget -Recurse -Force }
    Copy-Item -LiteralPath $driverSource -Destination $driverTarget -Recurse -Force

    $helperDirectory = Join-Path $payloadDirectory '_installer'
    New-Item -ItemType Directory -Path $helperDirectory -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'install.ps1') -Destination (Join-Path $helperDirectory 'install.ps1')
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UserPath.ps1') -Destination (Join-Path $helperDirectory 'UserPath.ps1')
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'apply-update.ps1') -Destination (Join-Path $helperDirectory 'apply-update.ps1')

    & $compiler "/DAppVersion=$version" "/DVersionInfoVersion=$numericVersion" `
        "/DPayloadDir=$payloadDirectory" "/DOutputDir=$compiledDirectory" "/DRepoRoot=$repoRoot" `
        $installerScript
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed (exit $LASTEXITCODE)." }

    $compiledInstaller = Join-Path $compiledDirectory $outputName
    if (-not (Test-Path -LiteralPath $compiledInstaller))
    {
        throw "Inno Setup did not produce the expected installer: $compiledInstaller"
    }

    New-Item -ItemType Directory -Path $finalOutputDirectory -Force | Out-Null
    Move-Item -LiteralPath $compiledInstaller -Destination $finalInstaller -Force:$Force
    $sha256 = (Get-FileHash -LiteralPath $finalInstaller -Algorithm SHA256).Hash
    Set-Content -LiteralPath "$finalInstaller.sha256" -Value "$sha256  $outputName" -Encoding ascii
    Write-Output "Installer created: $finalInstaller"
    Write-Output ("Size: {0:N1} MB" -f ((Get-Item -LiteralPath $finalInstaller).Length / 1MB))
    Write-Output "SHA256: $sha256"
}
finally
{
    if (Test-Path -LiteralPath $tempRoot) { Remove-Item -LiteralPath $tempRoot -Recurse -Force }
}
