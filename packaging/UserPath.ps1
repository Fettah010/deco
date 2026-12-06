function Add-UserPathEntryValue([string]$path, [string]$entry)
{
    if ([string]::IsNullOrEmpty($path)) { return $entry }
    return "$entry;$path"
}

function Remove-UserPathEntryValue([string]$path, [string]$entry)
{
    if ($null -eq $path) { return $null }

    $removed = $false
    $remaining = @()
    foreach ($segment in $path.Split(';', [System.StringSplitOptions]::None))
    {
        $value = $segment.Trim().Trim('"')
        if (-not $removed -and [string]::Equals($value, $entry, [System.StringComparison]::OrdinalIgnoreCase))
        {
            $removed = $true
            continue
        }

        $remaining += $segment
    }

    if (-not $removed) { return $path }
    return $remaining -join ';'
}
