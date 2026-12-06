#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^v\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$')]
    [string]$ReleaseTag,

    [string]$InstallerDirectory = 'artifacts',
    [switch]$AllowPrerelease
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not [System.IO.Path]::IsPathRooted($InstallerDirectory))
{
    $InstallerDirectory = Join-Path $repoRoot $InstallerDirectory
}
if ($ReleaseTag -match '-' -and -not $AllowPrerelease)
{
    throw "Prerelease $ReleaseTag is not an authorized distribution artifact."
}

$version = $ReleaseTag.TrimStart('v')
$installerName = "deco-$version-win-x64-setup.exe"
$installerPath = Join-Path $InstallerDirectory $installerName
$checksumPath = "$installerPath.sha256"

foreach ($required in @($installerPath, $checksumPath))
{
    if (-not (Test-Path -LiteralPath $required -PathType Leaf))
    {
        throw "Distribution validation is missing required artifact: $required"
    }
}

$projectFile = Join-Path $repoRoot 'src\DevCli\DevCli.csproj'
[xml]$project = Get-Content -LiteralPath $projectFile -Raw
$properties = @{}
foreach ($propertyName in @('Version', 'AssemblyVersion', 'FileVersion', 'InformationalVersion'))
{
    $properties[$propertyName] = [string]$project.Project.PropertyGroup.$propertyName
}
foreach ($propertyName in @('Version', 'AssemblyVersion', 'FileVersion', 'InformationalVersion'))
{
    if ([string]::IsNullOrWhiteSpace($properties[$propertyName]))
    {
        throw "Missing $propertyName in $projectFile."
    }
}
if ($properties.Version -ne $version)
{
    throw "Tag $ReleaseTag does not match Version=$($properties.Version)."
}
$normalized = @{
    Assembly = ($properties.AssemblyVersion -split '[-+]', 2)[0]
    File = ($properties.FileVersion -split '[-+]', 2)[0]
}
$expectedNumericVersion = [string]($properties.Version -split '[-+]', 2)[0]
if ($expectedNumericVersion.Split('.').Count -eq 3) { $expectedNumericVersion += '.0' }
if ($normalized.Assembly -ne $expectedNumericVersion -or
    $normalized.File -ne $expectedNumericVersion)
{
    throw 'AssemblyVersion and FileVersion do not match the product version core.'
}
if ($properties.InformationalVersion -ne $properties.Version)
{
    throw 'InformationalVersion does not match Version.'
}

$installerItem = Get-Item -LiteralPath $installerPath
if ($installerItem.Length -le 0)
{
    throw "Installer is empty: $installerPath"
}
$checksumFields = (Get-Content -LiteralPath $checksumPath -Raw).Trim().Split(
    ([char[]]@(' ', "`t", "`r", "`n")),
    [System.StringSplitOptions]::RemoveEmptyEntries)
if ($checksumFields.Count -ne 2 -or $checksumFields[1].TrimStart('*') -ne $installerName)
{
    throw "Checksum sidecar is malformed or names a different installer."
}
if ($checksumFields[0] -notmatch '^[0-9A-Fa-f]{64}$')
{
    throw "Checksum sidecar does not contain a SHA-256 digest."
}
$actualHash = (Get-FileHash -LiteralPath $installerPath -Algorithm SHA256).Hash
if (-not [string]::Equals($actualHash, $checksumFields[0], [System.StringComparison]::OrdinalIgnoreCase))
{
    throw "Installer checksum mismatch: $installerName"
}

Write-Output "Distribution validation passed: $installerName"
Write-Output "Version: $version"
Write-Output "SHA256: $($actualHash.ToLowerInvariant())"
