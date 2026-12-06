#Requires -Version 5.1
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\..\packaging\UserPath.ps1')

$tests = @(
    @{ Name = 'preserve trailing separator'; Path = 'C:\deco;C:\WindowsApps;'; Entry = 'C:\deco'; Expected = 'C:\WindowsApps;' }
    @{ Name = 'preserve empty interior segments'; Path = 'C:\deco;;C:\Tools;'; Entry = 'C:\deco'; Expected = ';C:\Tools;' }
    @{ Name = 'remove entry at end'; Path = 'C:\Tools;C:\deco'; Entry = 'C:\deco'; Expected = 'C:\Tools' }
    @{ Name = 'ignore path casing'; Path = 'c:\DECO;C:\Tools;'; Entry = 'C:\deco'; Expected = 'C:\Tools;' }
    @{ Name = 'leave unrelated paths unchanged'; Path = 'C:\Tools;;'; Entry = 'C:\deco'; Expected = 'C:\Tools;;' }
    @{ Name = 'add to empty path'; Path = ''; Entry = 'C:\deco'; Expected = 'C:\deco' }
    @{ Name = 'add and preserve separators'; Path = 'C:\Tools;;'; Entry = 'C:\deco'; Expected = 'C:\deco;C:\Tools;;' }
)

foreach ($test in $tests)
{
    $actual = if ($test.Name -like 'add*') {
        Add-UserPathEntryValue $test.Path $test.Entry
    }
    else {
        Remove-UserPathEntryValue $test.Path $test.Entry
    }

    if ($actual -cne $test.Expected)
    {
        throw "$($test.Name) failed. Expected '$($test.Expected)', got '$actual'."
    }
}

Write-Output "User PATH tests passed: $($tests.Count)"
