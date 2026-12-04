# Regenerates src/DevCli.Commands/SandboxGuest.cs from guest/*.ps1.
# Pin tests (SandboxGuestTests) enforce sync; run this after editing guest scripts.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$nl = "`r`n"

function Const-Block([string]$name, [string]$file, [string]$doc)
{
    $src = [IO.File]::ReadAllText((Join-Path $repo $file))
    $src = $src.TrimEnd("`r", "`n")
    return '    /// <summary>' + $nl `
        + "    /// $doc" + $nl `
        + '    public static readonly string ' + $name + ' = """' + $nl `
        + $src + $nl + '""" + "\n";' + $nl
}

$head = 'namespace DevCli.Commands;' + $nl + $nl `
    + '/// <summary>' + $nl `
    + '/// Sandbox guest scripts. GENERATED - do not hand-edit:' + $nl `
    + '/// edit guest/*.ps1 and re-run guest/emit-const.ps1.' + $nl `
    + '/// </summary>' + $nl `
    + 'public static class SandboxGuest' + $nl `
    + '{' + $nl
$tail = '}' + $nl
$b1 = Const-Block 'Bootstrap' 'guest/capture.ps1' 'FlaUI runner (capture.ps1).'
$b2 = Const-Block 'Diagnose' 'guest/diagnose.ps1' 'Dependency-free probe (diagnose.ps1).'
$body = $b1 + $nl + $b2
[IO.File]::WriteAllText(
    (Join-Path $repo 'src/DevCli.Commands/SandboxGuest.cs'),
    $head + $body + $tail)
Write-Output 'SandboxGuest.cs regenerated.'
