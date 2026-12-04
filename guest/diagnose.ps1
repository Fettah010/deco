# deco sandbox diagnose guest probe (v0.4.0).
# Runs INSIDE Windows Sandbox (or on the host): reports session environment,
# screen resolution and the top-level window census WITHOUT any dependencies
# (no FlaUI — pure Add-Type user32). With -AppExe it also launches the app
# and reports its main window; with -Tree it dumps the FlaUI automation tree
# (needs provisioned flaui\ in the stage).
#
#   powershell -ExecutionPolicy Bypass -File diagnose.ps1 -StageDir C:\stage
#   powershell -ExecutionPolicy Bypass -File diagnose.ps1 -StageDir C:\stage -AppExe "C:\app\MyApp.exe" -Tree
#
# Stage contract: in: (flaui\*.dll for -Tree); out: manifest.json, [tree.json],
# progress.log, guest.log, done | failed (+ error.txt). Sentinel is truth.
[CmdletBinding()]
param(
    [string]$StageDir = '',
    [string]$AppExe = '',
    [string]$AppArgs = '',
    [switch]$Tree,
    [int]$TimeoutSec = 300
)

$ErrorActionPreference = 'Stop'

$stage = $StageDir.TrimEnd('\')
$outDir = Join-Path $stage 'out'
$logPath = Join-Path $stage 'guest.log'

function Write-Sentinel([string]$name, [string]$text = '') {
    $p = Join-Path $outDir $name
    if ($text -eq '') { New-Item -ItemType File -Path $p -Force | Out-Null }
    else { Set-Content -LiteralPath $p -Value $text -Encoding utf8 -NoNewline }
}

function Log([string]$message) {
    $line = "$([DateTime]::UtcNow.ToString('o')) $message"
    Write-Host $line
    try { Add-Content -LiteralPath (Join-Path $outDir 'progress.log') -Value $line -Encoding utf8 } catch { }
}

function Fail([string]$message) {
    try {
        Log "GUEST-FAIL: $message"
        Set-Content -LiteralPath (Join-Path $outDir 'error.txt') -Value $message -Encoding utf8
        Write-Sentinel 'failed' $message
        try { Stop-Transcript | Out-Null } catch { }
    }
    catch { }
    exit 1
}

try {
    if ([string]::IsNullOrWhiteSpace($StageDir)) { throw '-StageDir is required.' }
    if (-not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }
    foreach ($stale in @('done', 'failed', 'error.txt', 'manifest.json', 'tree.json')) {
        Remove-Item -LiteralPath (Join-Path $outDir $stale) -Force -ErrorAction SilentlyContinue
    }
    try { Start-Transcript -LiteralPath $logPath -Append | Out-Null }
    catch { Write-Host 'transcript unavailable, continuing on progress.log' }

    $started = [DateTime]::UtcNow
    Log 'diagnose starting'
    $elev = $false
    try {
        $elev = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
            [Security.Principal.WindowsBuiltInRole]::Administrator)
    }
    catch { }
    Add-Type -AssemblyName System.Windows.Forms
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $screens = @([System.Windows.Forms.Screen]::AllScreens).Count

    $winSrc = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class DecoWin {
    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    public static List<object[]> TopLevels() {
        var list = new List<object[]>();
        EnumWindows((h, p) => {
            try {
                if (!IsWindowVisible(h)) return true;
                var sb = new StringBuilder(512);
                GetWindowText(h, sb, 512);
                RECT r;
                GetWindowRect(h, out r);
                uint pid = 0;
                GetWindowThreadProcessId(h, out pid);
                list.Add(new object[] { h.ToInt64(), sb.ToString(), r.Left, r.Top, r.Right, r.Bottom, pid });
            } catch { }
            return true;
        }, IntPtr.Zero);
        return list;
    }
}
'@
    Add-Type -TypeDefinition $winSrc -Language CSharp | Out-Null
    $tops = @([DecoWin]::TopLevels() | ForEach-Object {
        @{ hwnd = $_[0]; title = $_[1]; x = $_[2]; y = $_[3]; w = ($_ [4] - $_[2]); h = ($_ [5] - $_[3]); pid = $_[6] }
    })
    Log "census: $($tops.Count) visible top-level windows"

    $appInfo = $null
    $treeFile = $null
    if (-not [string]::IsNullOrWhiteSpace($AppExe)) {
        $proc = $null
        if ([string]::IsNullOrWhiteSpace($AppArgs)) { $proc = Start-Process -FilePath $AppExe -PassThru }
        else { $proc = Start-Process -FilePath $AppExe -ArgumentList $AppArgs -PassThru }
        Log "launched pid=$($proc.Id)"
        $found = $null
        $deadline = (Get-Date).AddSeconds($TimeoutSec)
        while ((Get-Date) -lt $deadline -and $null -eq $found) {
            Start-Sleep -Seconds 2
            try {
                if ($proc.HasExited) { throw 'app exited during diagnose (exit ' + $proc.ExitCode + ')' }
                $hwnds = @([DecoWin]::TopLevels() | Where-Object { $_[6] -eq [uint32]$proc.Id })
                foreach ($w in $hwnds) {
                    $ww = $w[4] - $w[2]
                    $hh = $w[5] - $w[3]
                    if ($ww -ge 50 -and $hh -ge 50) { $found = $w; break }
                }
            }
            catch { if ($_.Exception.Message -like 'app exited*') { throw } }
        }
        if ($null -eq $found) { throw 'app main window never appeared' }
        $appInfo = @{ pid = $proc.Id; hwnd = $found[0]; title = $found[1]; w = ($found[4] - $found[2]); h = ($found[5] - $found[3]) }
        Log "app window: $($appInfo.title) $($appInfo.w)x$($appInfo.h)"
        if ($Tree) {
            $flauiDir = Join-Path $stage 'flaui'
            if (-not (Test-Path -LiteralPath (Join-Path $flauiDir 'FlaUI.Core.dll'))) {
                throw "tree needs provisioned flaui\ (host must stage it)"
            }
            foreach ($dll in @('Interop.UIAutomationClient.dll', 'FlaUI.Core.dll', 'FlaUI.UIA3.dll')) {
                [System.Reflection.Assembly]::LoadFrom((Join-Path $flauiDir $dll)) | Out-Null
            }
            Add-Type -Path (Join-Path $flauiDir 'FlaUI.Core.dll')
            Add-Type -Path (Join-Path $flauiDir 'FlaUI.UIA3.dll')
            $auto = New-Object FlaUI.UIA3.UIA3Automation
            try {
                $root = $null
                foreach ($el in $auto.GetDesktop().FindAllChildren()) {
                    try {
                        if ($el.Properties.NativeWindowHandle.ValueOrDefault -eq $found[0]) { $root = $el; break }
                    }
                    catch { }
                }
                if ($null -eq $root) { throw 'UIA element for app window not found' }
                function Dump-El($el, [int]$depth) {
                    if ($depth -gt 8) { return @{ truncated = $true } }
                    $kids = @()
                    if ($depth -lt 8) {
                        $n = 0
                        foreach ($k in $el.FindAllChildren()) {
                            $n++
                            if ($n -gt 200) { break }
                            try { $kids += Dump-El $k ($depth + 1) } catch { }
                        }
                    }
                    $r = $null
                    try { $rr = $el.BoundingRectangle; $r = @{ x = $rr.X; y = $rr.Y; w = $rr.Width; h = $rr.Height } } catch { }
                    $aid = ''
                    $nm = ''
                    $ct = ''
                    try { $aid = $el.AutomationId } catch { }
                    try { $nm = $el.Name } catch { }
                    try { $ct = $el.ControlType.ToString() } catch { }
                    return @{ automationId = $aid; name = $nm; controlType = $ct; rect = $r; children = $kids }
                }
                $tree = Dump-El $root 0
                $treeFile = Join-Path $outDir 'tree.json'
                ($tree | ConvertTo-Json -Depth 10) | Set-Content -LiteralPath $treeFile -Encoding utf8
                Log 'tree dumped'
            }
            finally { try { $auto.Dispose() } catch { } }
        }
        try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch { }
    }

    $m = [ordered]@{
        mode = 'diagnose'
        startedUtc = $started.ToString('o')
        finishedUtc = ([DateTime]::UtcNow).ToString('o')
        user = $env:USERNAME
        elevated = $elev
        os = [Environment]::OSVersion.VersionString
        resolution = "$($bounds.Width)x$($bounds.Height)"
        screens = $screens
        windows = @($tops | ForEach-Object { @{ hwnd = $_.hwnd; title = $_.title; w = $_.w; h = $_.h; pid = $_.pid } })
        app = $appInfo
        tree = if ($null -ne $treeFile) { Split-Path -Leaf $treeFile } else { $null }
    }
    ($m | ConvertTo-Json -Depth 6) | Set-Content -LiteralPath (Join-Path $outDir 'manifest.json') -Encoding utf8
    Write-Sentinel 'done' (Join-Path $outDir 'manifest.json')
    Log 'DIAGNOSE: green'
}
catch {
    Fail($_.Exception.Message)
}
try { Stop-Transcript | Out-Null } catch { }
