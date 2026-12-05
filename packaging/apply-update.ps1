#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [int]$ParentProcessId,
    [Parameter(Mandatory = $true)]
    [string]$InstallerPath,
    [Parameter(Mandatory = $true)]
    [string]$CleanupDirectory
)

$ErrorActionPreference = 'Stop'

try
{
    $parent = Get-Process -Id $ParentProcessId -ErrorAction SilentlyContinue
    if ($parent)
    {
        try { $parent.WaitForExit() }
        finally { $parent.Dispose() }
    }

    if (-not (Test-Path -LiteralPath $InstallerPath -PathType Leaf))
    {
        throw 'The verified update installer is missing.'
    }

    $setup = Start-Process -FilePath $InstallerPath -PassThru
    $setup.WaitForExit()
    exit $setup.ExitCode
}
catch
{
    $message = "deco could not start the update installer.`r`n`r`n$($_.Exception.Message)"
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show(
        $message,
        'deco update',
        [System.Windows.Forms.MessageBoxButtons]::OK,
        [System.Windows.Forms.MessageBoxIcon]::Error) | Out-Null
    exit 1
}
finally
{
    if (Test-Path -LiteralPath $CleanupDirectory)
    {
        Remove-Item -LiteralPath $CleanupDirectory -Recurse -Force
    }
}
