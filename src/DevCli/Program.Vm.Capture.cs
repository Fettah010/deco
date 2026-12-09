// Command handlers: VM capture preflight, session/RDP plumbing, and screenshot capture.
using System.CommandLine;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using DevCli.Commands;
using DevCli.Core;
using DevCli.Infrastructure;
using Spectre.Console;

static partial class Program
{
    private static VmPreflight VmTestPreflight(
        IProcessRunner runner, ProjectContext ctx, string vm, string user, string password,
        string phase, string? knownBoot, bool noAnsi)
    {
        GuestProbeResult? st = null;
        for (int i = 0; i < 3; i++)
        {
            if (i > 0)
            {
                Thread.Sleep(10000);
            }

            try
            {
                st = ProbeGuest(runner, vm, user, password, TimeSpan.FromMinutes(3));
                if (st.Sid is not null)
                {
                    break;
                }
            }
            catch
            {
                st = null;
            }
        }

        if (st is null)
        {
            throw new DecoException($"[{phase}] guest unreachable over PowerShell Direct (3 attempts).", "vm-guest-down");
        }

        if (st.Sid is null)
        {
            DevCli.Commands.CliConsole.Info($"[{phase}] no session - trying a fresh RDP logon.", noAnsi);
            int sid = VmRdpConnect(runner, ctx, vm, user, password, noAnsi).Sid;
            st = ProbeGuest(runner, vm, user, password, TimeSpan.FromMinutes(3));
            if (st.Sid is null || st.Locked || !st.Explorer)
            {
                throw new DecoException($"[{phase}] {user} is not logged on (reboot the VM; autologon signs in).", "vm-no-session");
            }
        }

        if (st.Locked || string.Equals(st.State, "Disc", StringComparison.OrdinalIgnoreCase))
        {
            string why = string.Equals(st.State, "Disc", StringComparison.OrdinalIgnoreCase) ? "disconnected" : "locked";
            DevCli.Commands.CliConsole.Warn($"[{phase}] session {st.Sid} ({st.SessionName}) {why} - logging off for a fresh auto-logon.", noAnsi);
            VmGuest.InvokeGuestAsync(runner, vm, user, password,
                $"logoff {st.Sid}", TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
            VmGuest.StopViewersForRdpAsync(runner, VmGuest.CaptureRdpFileName, TimeSpan.FromMinutes(1)).GetAwaiter().GetResult();
            int sid = VmRdpConnect(runner, ctx, vm, user, password, noAnsi).Sid;
            st = ProbeGuest(runner, vm, user, password, TimeSpan.FromMinutes(3));
            if (st.Sid is null || st.Locked || !st.Explorer)
            {
                throw new DecoException($"[{phase}] session did not come back unlocked after logoff recovery.", "vm-no-session");
            }
        }

        if (!st.Explorer)
        {
            throw new DecoException($"[{phase}] no explorer in session {st.Sid} (desktop not up yet).", "vm-no-session");
        }

        if (!st.HasDotnet)
        {
            throw new DecoException($"[{phase}] guest dotnet SDK missing (run deco vm provision).", "vm-no-dotnet");
        }

        if (st.FreeGB < 15)
        {
            throw new DecoException($"[{phase}] only {st.FreeGB} GB free on guest C: (need 15).", "vm-disk");
        }

        if (knownBoot is not null && st.Boot != knownBoot)
        {
            throw new DecoException($"[{phase}] VM rebooted mid-run (boot changed).", "vm-rebooted");
        }

        string size = VmSessionSize(runner, vm, user, password, st.Sid.Value);
        bool big = VmGuestState.IsBigEnough(size);
        int sessionId = st.Sid.Value;
        if (!big)
        {
            if (st.SessionName == "console")
            {
                DevCli.Commands.CliConsole.Info($"[{phase}] console is {size} (too small) - opening a 1920x1080 RDP session.", noAnsi);
                sessionId = VmRdpConnect(runner, ctx, vm, user, password, noAnsi).Sid;
                size = VmSessionSize(runner, vm, user, password, sessionId);
            }
            else
            {
                throw new DecoException($"[{phase}] session {st.Sid} is {size} (too small) - reconnect RDP at 1920x1080.", "vm-too-small");
            }
        }

        if (OperatingSystem.IsWindows())
        {
            // Host-safe: only deco's own viewer (tracked by its .rdp file) is hidden.
            try
            {
                int viewer = VmGuest.FindViewerPidOnceAsync(runner, VmGuest.CaptureRdpFileName).GetAwaiter().GetResult();
                VmGuest.HideViewerPid(viewer);
            }
            catch
            {
            }
        }

        DevCli.Commands.CliConsole.Success($"[{phase}] preflight ok (boot {st.Boot}Z, session {sessionId} {size}, C: {st.FreeGB} GB free).", noAnsi);
        return new VmPreflight(st.Boot, sessionId, size);
    }

    private static string VmSessionSize(IProcessRunner runner, string vm, string user, string password, int sid)
    {
        string probe = "Add-Type -AssemblyName System.Windows.Forms; $b=[System.Windows.Forms.Screen]::PrimaryScreen.Bounds; "
            + "[System.IO.File]::WriteAllText('C:\\Windows\\Temp\\sess-size.txt', ($b.Width.ToString() + 'x' + $b.Height.ToString()))";
        string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(probe));
        try
        {
            VmGuest.InvokeGuestAsync(runner, vm, user, password,
                "$pst = 'C:\\Windows\\Temp\\PSTools'\n"
                + "if (-not (Test-Path -LiteralPath (Join-Path $pst 'PsExec64.exe'))) {\n"
                + "  New-Item -ItemType Directory -Path $pst -Force | Out-Null\n"
                + "  Invoke-WebRequest -Uri 'https://download.sysinternals.com/files/PSTools.zip' -OutFile (Join-Path $pst 'pst.zip') -UseBasicParsing\n"
                + "  Expand-Archive -LiteralPath (Join-Path $pst 'pst.zip') -DestinationPath $pst -Force }\n"
                + $"& (Join-Path $pst 'PsExec64.exe') -accepteula -i {sid} -s powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {b64} 2>$null | Out-Null\n"
                + "$txt = Join-Path $env:TEMP 'vm-sess-size.txt'\n"
                + "Remove-Item -LiteralPath $txt -Force -ErrorAction SilentlyContinue\n"
                + "Copy-Item -FromSession $null -LiteralPath 'x' -Destination $txt -ErrorAction SilentlyContinue",
                TimeSpan.FromMinutes(3));
        }
        catch
        {
        }

        // The size file travels through a host temp copy (Copy-Item -FromSession
        // needs a live session handle, so fetch it with a dedicated snippet).
        try
        {
            ProcessResult r = VmGuest.HostPsAsync(runner,
                $"$sec = ConvertTo-SecureString $env:{VmGuest.PasswordEnv} -AsPlainText -Force\n"
                + $"$c = New-Object System.Management.Automation.PSCredential('{user.Replace("'", "", StringComparison.Ordinal)}', $sec)\n"
                + $"$s = New-PSSession -VMName '{vm.Replace("'", "", StringComparison.Ordinal)}' -Credential $c -ErrorAction Stop\n"
                + "try { Copy-Item -FromSession $s -LiteralPath 'C:\\Windows\\Temp\\sess-size.txt' "
                + "-Destination '" + Path.Combine(Path.GetTempPath(), "vm-sess-size.txt") + "' -Force -ErrorAction Stop } finally { Remove-PSSession -Session $s }",
                TimeSpan.FromMinutes(2),
                new Dictionary<string, string> { [VmGuest.PasswordEnv] = password }).GetAwaiter().GetResult();
            if (r.ExitCode == 0)
            {
                string txt = Path.Combine(Path.GetTempPath(), "vm-sess-size.txt");
                if (File.Exists(txt))
                {
                    return File.ReadAllText(txt, Encoding.UTF8).Trim();
                }
            }
        }
        catch
        {
        }

        return string.Empty;
    }

    private static VmSession VmRdpConnect(IProcessRunner runner, ProjectContext ctx, string vm, string user, string password, bool noAnsi)
    {
        try
        {
            GuestProbeResult st = ProbeGuest(runner, vm, user, password, TimeSpan.FromMinutes(2));
            if (st.Sid is not null && st.SessionName.StartsWith("rdp-tcp#", StringComparison.Ordinal) && !st.Locked)
            {
                string size = VmSessionSize(runner, vm, user, password, st.Sid.Value);
                if (VmGuestState.IsBigEnough(size))
                {
                    DevCli.Commands.CliConsole.Success($"Reusing RDP session {st.Sid} ({size}).", noAnsi);
                    int reused = 0;
                    if (OperatingSystem.IsWindows())
                    {
                        try
                        {
                            reused = VmGuest.FindViewerPidOnceAsync(runner, VmGuest.CaptureRdpFileName).GetAwaiter().GetResult();
                            VmGuest.HideViewerPid(reused);
                        }
                        catch
                        {
                        }
                    }

                    return new VmSession(st.Sid.Value, reused);
                }
            }
        }
        catch
        {
        }

        string? ip = VmGuest.GetVmIpv4Async(runner, vm, TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
        if (string.IsNullOrWhiteSpace(ip))
        {
            throw new DecoException($"No IPv4 address on {vm} (Default Switch DHCP?).", "vm-no-ip");
        }

        VmGuest.InvokeGuestAsync(runner, vm, user, password,
            "Set-ItemProperty -LiteralPath 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Terminal Server' -Name fDenyTSConnections -Value 0\n"
            + "Enable-NetFirewallRule -DisplayGroup 'Remote Desktop' -ErrorAction SilentlyContinue | Out-Null",
            TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();

        string target = ip;
        if (OperatingSystem.IsWindows())
        {
            VmImportRdpCertTrust(runner, vm, user, password, noAnsi);
        }

        // Stored password for silent logon (no prompt on the hidden viewer).
        // Parity note: the password briefly appears on the cmdkey command
        // line (same as the ps1 kit); scoped to the VM's address only.
        VmGuest.CmdkeySetAsync(runner, target, user, password, TimeSpan.FromMinutes(1)).GetAwaiter().GetResult();

        string rdp = Path.Combine(Path.GetTempPath(), VmGuest.CaptureRdpFileName);
        string[] content = VmGuestState.RdpFileContent(target, user);
        bool needWrite = true;
        if (File.Exists(rdp))
        {
            needWrite = VmGuestState.NeedsRewrite(File.ReadAllText(rdp, Encoding.UTF8), content);
        }

        if (needWrite)
        {
            File.WriteAllLines(rdp, content, new UTF8Encoding(false));
        }

        if (OperatingSystem.IsWindows())
        {
            VmSignRdp(rdp, ctx.AppId, noAnsi);
        }

        VmGuest.StopViewersForRdpAsync(runner, VmGuest.CaptureRdpFileName, TimeSpan.FromMinutes(1)).GetAwaiter().GetResult();
        Thread.Sleep(2000);
        int viewerPid = VmGuest.MstscConnectAsync(rdp).GetAwaiter().GetResult();
        DevCli.Commands.CliConsole.Info($"RDP session opening ({target}, 1920x1080).", noAnsi);
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMinutes(2);
        while (DateTimeOffset.UtcNow < deadline)
        {
            Thread.Sleep(10000);
            try
            {
                GuestProbeResult st2 = ProbeGuest(runner, vm, user, password, TimeSpan.FromMinutes(2));
                if (st2.Sid is not null && st2.SessionName.StartsWith("rdp-tcp#", StringComparison.Ordinal))
                {
                    string size2 = VmSessionSize(runner, vm, user, password, st2.Sid.Value);
                    if (VmGuestState.IsBigEnough(size2))
                    {
                        DevCli.Commands.CliConsole.Success($"RDP session {st2.Sid} Active ({size2}).", noAnsi);
                        Thread.Sleep(8000);
                        if (OperatingSystem.IsWindows())
                        {
                            VmGuest.HideViewerPid(viewerPid);
                        }

                        DevCli.Commands.CliConsole.Success("Viewer hidden - nothing to click, nothing to watch, impossible to close by accident.", noAnsi);
                        return new VmSession(st2.Sid.Value, viewerPid);
                    }
                }
            }
            catch
            {
            }
        }

        throw new DecoException("RDP session did not go Active at 1920x1080. Run deco vm rdp-trust ELEVATED once, then retry.", "vm-rdp");
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void VmImportRdpCertTrust(IProcessRunner runner, string vm, string user, string password, bool noAnsi)
    {
        try
        {
            ProcessResult r = VmGuest.InvokeGuestAsync(runner, vm, user, password,
                "$c = Get-ChildItem 'Cert:\\LocalMachine\\Remote Desktop' -ErrorAction SilentlyContinue | Select-Object -First 1\n"
                + "if ($c) { [Convert]::ToBase64String($c.Export('Cert')) } else { '' }",
                TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
            string cer = r.StdOut.Trim();
            if (string.IsNullOrWhiteSpace(cer))
            {
                return;
            }

            string tmp = Path.Combine(Path.GetTempPath(), "vmcapture-rdp.cer");
            File.WriteAllBytes(tmp, Convert.FromBase64String(cer));
            try
            {
                runner.RunAsync("certutil.exe", ["-addstore", "-user", "-f", "root", tmp], timeout: TimeSpan.FromMinutes(2))
                    .GetAwaiter().GetResult();
                DevCli.Commands.CliConsole.Success("RDP cert trust ensured.", noAnsi);
            }
            finally
            {
                try
                {
                    File.Delete(tmp);
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void VmSignRdp(string rdp, string appId, bool noAnsi)
    {
        string cn = $"CN={appId}-VM-Automation";
        using System.Security.Cryptography.X509Certificates.X509Store my =
            new(System.Security.Cryptography.X509Certificates.StoreName.My,
                System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser);
        my.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadOnly);
        var cert = my.Certificates.FirstOrDefault(c => c.Subject == cn);
        my.Close();
        if (cert is null)
        {
            DevCli.Commands.CliConsole.Warn("no signing cert - run deco vm rdp-trust once (a publisher warning may appear).", noAnsi);
            return;
        }

        bool signed = File.ReadAllText(rdp, Encoding.UTF8).Contains("signature:s:");
        // Rewritten files re-trigger consent: sign only when unsigned.
        if (signed)
        {
            return;
        }

        IProcessRunner runner = new ProcessRunner();
        try
        {
            ProcessResult r = runner.RunAsync("rdpsign.exe", ["/sha256", cert.Thumbprint, rdp], timeout: TimeSpan.FromMinutes(2))
                .GetAwaiter().GetResult();
            if (r.ExitCode == 0)
            {
                DevCli.Commands.CliConsole.Success("Signed the .rdp.", noAnsi);
            }
            else
            {
                DevCli.Commands.CliConsole.Warn("rdpsign failed - a publisher warning may appear.", noAnsi);
            }
        }
        catch
        {
            DevCli.Commands.CliConsole.Warn("rdpsign failed - a publisher warning may appear.", noAnsi);
        }
    }

    private static int RunVmCapture(string? project, string verbosity, string format, bool noAnsi,
        string version, string vm, string user, string password, bool preflightOnly, bool noClean,
        bool noReboot, int syncMin, int buildMin, int captureMin, bool dryRun)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        if (syncMin <= 0)
        {
            syncMin = 15;
        }

        if (buildMin <= 0)
        {
            buildMin = 20;
        }

        if (captureMin <= 0)
        {
            captureMin = 30;
        }

        ProjectContext ctx;
        try
        {
            ctx = ProjectDiscovery.Discover(project);
            vm = DevCli.Commands.VmConfig.ResolveName(vm, ctx.VmName);
            user = DevCli.Commands.VmConfig.ResolveUser(user, ctx.VmUser);
            if (string.IsNullOrWhiteSpace(version))
            {
                version = ctx.InformationalVersion ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(version))
            {
                throw new DecoException("InformationalVersion missing; pass --version.", "vm-no-version", ExitCodes.UsageOrAuthNeeded);
            }

            if (!dryRun)
            {
                password = ResolveVmPassword(ctx, password, vm);
            }
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }

        string guestRoot = $"C:\\{ctx.AppId}";
        string guestCsproj = $"{guestRoot}\\{Path.GetFileName(ctx.CsprojPath ?? ctx.AppId + ".csproj")}";
        if (dryRun)
        {
            Console.WriteLine($"[dry-run] would capture {version} on '{vm}': ensure running -> preflight console "
                + $"-> tar-sync tree -> guest build -> PsExec capture on the interactive desktop -> copy shots back to Releases\\Store\\{version}.");
            Console.WriteLine($"  clean={(!noClean).ToString().ToLowerInvariant()}, preflight-only={preflightOnly.ToString().ToLowerInvariant()}, reboot-heal={(!noReboot).ToString().ToLowerInvariant()}");
            Console.WriteLine("  host-safe: only deco's own RDP viewer is hidden/closed; guest Edge is closed for clean shots (inside the VM only).");
            return ExitCodes.Success;
        }

        IProcessRunner runner = new ProcessRunner();
        try
        {
            if (OperatingSystem.IsWindows())
            {
                // Host-safe: only deco's own viewer (tracked by its .rdp file) is hidden.
                try
                {
                    int stale = VmGuest.FindViewerPidOnceAsync(runner, VmGuest.CaptureRdpFileName).GetAwaiter().GetResult();
                    VmGuest.HideViewerPid(stale);
                }
                catch
                {
                }
            }

            string state = VmGuest.GetVmStateAsync(runner, vm, TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
            if (state == "Missing")
            {
                throw new DecoException($"VM {vm} not found (build it with deco vm new first).", "vm-missing");
            }

            if (!string.Equals(state, "Running", StringComparison.OrdinalIgnoreCase))
            {
            DevCli.Commands.CliConsole.Info($"Starting {vm}...", noAnsi);
            VmGuest.HostPsAsync(runner, $"Start-VM -Name '{vm}'", TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
                DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMinutes(5);
                do
                {
                    Thread.Sleep(10000);
                    state = VmGuest.GetVmStateAsync(runner, vm, TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
                }
                while (!string.Equals(state, "Running", StringComparison.OrdinalIgnoreCase) && DateTimeOffset.UtcNow < deadline);

                if (!string.Equals(state, "Running", StringComparison.OrdinalIgnoreCase))
                {
                    throw new DecoException("VM did not reach Running state.", "vm-not-running");
                }
            }

            string? bootUtc = null;
            try
            {
                VmPreflight pre = VmTestPreflight(runner, ctx, vm, user, password, "preflight", null, noAnsi);
                bootUtc = pre.BootUtc;
            }
            catch (Exception ex) when (!preflightOnly && !noReboot)
            {
                Console.WriteLine(ex.Message);
                DevCli.Commands.CliConsole.Warn($"Self-heal: rebooting {vm} through autologon and retrying once.", noAnsi);
                VmGuest.HostPsAsync(runner, $"Restart-VM -Name '{vm}' -Force", TimeSpan.FromMinutes(5)).GetAwaiter().GetResult();
                int wcode = RunVmWaitUnlocked(null, vm, user, password, 8, noAnsi);
                if (wcode != 0)
                {
                    throw new DecoException("VM did not come back after reboot.", "vm-reboot");
                }

                VmPreflight pre2 = VmTestPreflight(runner, ctx, vm, user, password, "preflight-retry", null, noAnsi);
                bootUtc = pre2.BootUtc;
            }

            if (preflightOnly)
            {
                DevCli.Commands.CliConsole.Success($"READY ({vm}, {version}).", noAnsi);
                VmGuest.StopViewersForRdpAsync(runner, VmGuest.CaptureRdpFileName, TimeSpan.FromMinutes(1)).GetAwaiter().GetResult();
                return ExitCodes.Success;
            }

            if (bootUtc is null)
            {
                throw new DecoException("Preflight did not complete.", "vm-preflight");
            }

            try
            {
                // --- sync: single tarball over the VM bus ---
                DevCli.Commands.CliConsole.Rule($"phase: sync (timeout {syncMin}m)", noAnsi);
                VmTestPreflight(runner, ctx, vm, user, password, "sync", bootUtc, noAnsi);
                string tgz = "sync.tgz";
                string tmpTgz = Path.Combine(Path.GetTempPath(), "deco-vmsync-" + Guid.NewGuid().ToString("N") + ".tgz");
                ProcessResult tar = runner.RunAsync("tar.exe",
                    ["-czf", tmpTgz, "--exclude", "bin", "--exclude", "obj", "--exclude", "Releases",
                        "--exclude", ".vs", "--exclude", "TestResults", "--exclude", "node_modules",
                        "-C", ctx.RepoRoot, "."],
                    ctx.RepoRoot, TimeSpan.FromMinutes(syncMin)).GetAwaiter().GetResult();
                if (tar.ExitCode != 0)
                {
                    throw new DecoException("Host tar failed.", "vm-sync");
                }

                DevCli.Commands.CliConsole.Info($"Tarball: {Math.Round(new FileInfo(tmpTgz).Length / 1048576.0, 1)} MB.", noAnsi);
                try
                {
                    VmGuest.InvokeGuestAsync(runner, vm, user, password,
                        $"$boot = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime.ToUniversalTime().ToString('o')\n"
                        + $"if ($boot -ne '{bootUtc}') {{ throw 'VM rebooted mid-run.' }}\n"
                        + $"New-Item -ItemType Directory -Path '{guestRoot}' -Force | Out-Null\n"
                        + $"Remove-Item -LiteralPath {guestRoot}\\*.txt, {guestRoot}\\*.log, {guestRoot}\\*.tgz, {guestRoot}\\*.zip -Force -ErrorAction SilentlyContinue\n"
                        + $"$t = [System.IO.Path]::Combine($env:TEMP, '{tgz}')\n"
                        + $"if (Test-Path -LiteralPath $t) {{ Remove-Item -LiteralPath $t -Force }}\n"
                        + $"'Guest slot ready.'",
                        TimeSpan.FromMinutes(syncMin)).GetAwaiter().GetResult();
                    // Copy the tarball through a host-side session (Copy-Item -ToSession).
                    VmGuest.HostPsAsync(runner,
                        $"$sec = ConvertTo-SecureString $env:{VmGuest.PasswordEnv} -AsPlainText -Force\n"
                        + $"$c = New-Object System.Management.Automation.PSCredential('{user.Replace("'", "", StringComparison.Ordinal)}', $sec)\n"
                        + $"$s = New-PSSession -VMName '{vm.Replace("'", "", StringComparison.Ordinal)}' -Credential $c -ErrorAction Stop\n"
                        + "try {\n"
                        + $"  Copy-Item -ToSession $s -LiteralPath '{tmpTgz}' -Destination '{guestRoot}\\{tgz}' -Force -ErrorAction Stop\n"
                        + "} finally { Remove-PSSession -Session $s }\n",
                        TimeSpan.FromMinutes(syncMin),
                        new Dictionary<string, string> { [VmGuest.PasswordEnv] = password }).GetAwaiter().GetResult();
                    VmGuest.InvokeGuestAsync(runner, vm, user, password,
                        $"& tar -xzf '{guestRoot}\\{tgz}' -C {guestRoot}; if ($LASTEXITCODE -ne 0) {{ throw 'guest expand failed.' }}\n"
                        + $"Remove-Item -LiteralPath '{guestRoot}\\{tgz}' -Force -ErrorAction SilentlyContinue\n"
                        + "'Tree synced.'",
                        TimeSpan.FromMinutes(syncMin)).GetAwaiter().GetResult();
                    DevCli.Commands.CliConsole.Success("Tree synced.", noAnsi);
                }
                finally
                {
                    try
                    {
                        File.Delete(tmpTgz);
                    }
                    catch
                    {
                    }
                }

                DevCli.Commands.CliConsole.Success("-- phase done: sync", noAnsi);

                // --- build in guest ---
                DevCli.Commands.CliConsole.Rule($"phase: build (timeout {buildMin}m)", noAnsi);
                VmTestPreflight(runner, ctx, vm, user, password, "build", bootUtc, noAnsi);
                string guestDotnet = $"C:\\Users\\{user}\\AppData\\Local\\Microsoft\\dotnet\\dotnet.exe";
                VmGuest.InvokeGuestAsync(runner, vm, user, password,
                    $"$boot = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime.ToUniversalTime().ToString('o')\n"
                    + $"if ($boot -ne '{bootUtc}') {{ throw 'VM rebooted mid-run.' }}\n"
                    + $"& '{guestDotnet}' build '{guestCsproj}' -c Release -p:Platform=x64 --nologo -v minimal\n"
                    + "if ($LASTEXITCODE -ne 0) { throw \"guest build failed (exit $LASTEXITCODE).\" }\n"
                    + "'Guest build green.'",
                    TimeSpan.FromMinutes(buildMin)).GetAwaiter().GetResult();
                DevCli.Commands.CliConsole.Success("-- phase done: build", noAnsi);

                // --- capture on the interactive desktop ---
                DevCli.Commands.CliConsole.Rule($"phase: capture (timeout {captureMin}m)", noAnsi);
                VmPreflight cap = VmTestPreflight(runner, ctx, vm, user, password, "capture", bootUtc, noAnsi);
                int captureViewer = 0;
                try
                {
                    captureViewer = VmGuest.FindViewerPidOnceAsync(runner, VmGuest.CaptureRdpFileName).GetAwaiter().GetResult();
                }
                catch
                {
                }

                using (var hideCts = new CancellationTokenSource())
                {
                    var hideTask = Task.Run(async () =>
                    {
                        while (!hideCts.Token.IsCancellationRequested)
                        {
                            try
                            {
                                if (OperatingSystem.IsWindows())
                                {
                                    // Scoped: only deco's own viewer PID, never other windows.
                                    VmGuest.HideViewerPid(captureViewer);
                                }

                                await Task.Delay(30000, hideCts.Token);
                            }
                            catch (OperationCanceledException)
                            {
                                break;
                            }
                            catch
                            {
                            }
                        }
                    });
                    try
                    {
                        string inner = BuildGuestCaptureInner(ctx.AppId, version, !noClean, guestDotnet);
                        string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(inner));
                        VmGuest.InvokeGuestAsync(runner, vm, user, password,
                            "$pst = 'C:\\Windows\\Temp\\PSTools'\n"
                            + "if (-not (Test-Path -LiteralPath (Join-Path $pst 'PsExec64.exe'))) {\n"
                            + "  New-Item -ItemType Directory -Path $pst -Force | Out-Null\n"
                            + "  Invoke-WebRequest -Uri 'https://download.sysinternals.com/files/PSTools.zip' -OutFile (Join-Path $pst 'pst.zip') -UseBasicParsing\n"
                            + "  Expand-Archive -LiteralPath (Join-Path $pst 'pst.zip') -DestinationPath $pst -Force }\n"
                            + $"$ErrorActionPreference='Continue'\n"
                            + $"& (Join-Path $pst 'PsExec64.exe') -accepteula -i {cap.SessionId} -s -h -w {guestRoot} powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {b64} 2>$null\n"
                            + "$px=$LASTEXITCODE\n"
                            + "$ErrorActionPreference='Stop'\n"
                            + "if ($px -ne 0) { throw \"Guest capture failed (exit $px).\" }\n"
                            + "'Guest capture finished (exit 0).'",
                            TimeSpan.FromMinutes(captureMin)).GetAwaiter().GetResult();
                    }
                    finally
                    {
                        hideCts.Cancel();
                        try
                        {
                            hideTask.Wait(TimeSpan.FromSeconds(10));
                        }
                        catch
                        {
                        }
                    }
                }

                DevCli.Commands.CliConsole.Success("-- phase done: capture", noAnsi);

                ProcessResult count = VmGuest.InvokeGuestAsync(runner, vm, user, password,
                    $"(Get-ChildItem -LiteralPath '{guestRoot}\\Releases\\Store\\{version}\\screenshots' -Filter *.png -Recurse -File -ErrorAction SilentlyContinue | Measure-Object).Count",
                    TimeSpan.FromMinutes(5)).GetAwaiter().GetResult();
                if (count.StdOut.Trim() == "0")
                {
                    try
                    {
                        ProcessResult tail = VmGuest.InvokeGuestAsync(runner, vm, user, password,
                            $"Get-Content -LiteralPath 'C:\\Windows\\Temp\\capture-{version}.log' | Select-Object -Last 30",
                            TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
                        DevCli.Commands.CliConsole.Rule("guest capture log tail", noAnsi);
                        Console.WriteLine(tail.StdOut.Trim());
                    }
                    catch
                    {
                        DevCli.Commands.CliConsole.Info("(no guest capture log to show)", noAnsi);
                    }

                    throw new DecoException("Capture exited 0 but produced no screenshots.", "vm-no-shots");
                }

                DevCli.Commands.CliConsole.Success($"Guest produced {count.StdOut.Trim()} screenshots.", noAnsi);
                string shotsLocal = Path.Combine(ctx.StoreDir, version, "screenshots");
                string storeLocal = Path.Combine(ctx.StoreDir, version);
                Directory.CreateDirectory(shotsLocal);
                VmGuest.HostPsAsync(runner,
                    $"$sec = ConvertTo-SecureString $env:{VmGuest.PasswordEnv} -AsPlainText -Force\n"
                    + $"$c = New-Object System.Management.Automation.PSCredential('{user.Replace("'", "", StringComparison.Ordinal)}', $sec)\n"
                    + $"$s = New-PSSession -VMName '{vm.Replace("'", "", StringComparison.Ordinal)}' -Credential $c -ErrorAction Stop\n"
                    + "try {\n"
                    + $"  Copy-Item -FromSession $s -LiteralPath '{guestRoot}\\Releases\\Store\\{version}\\screenshots\\*' -Destination '{shotsLocal}' -Recurse -Force\n"
                    + $"  Copy-Item -FromSession $s -LiteralPath '{guestRoot}\\Releases\\Store\\{version}\\screenshot-manifest.json' -Destination '{storeLocal}' -Force -ErrorAction SilentlyContinue\n"
                    + $"  Copy-Item -FromSession $s -LiteralPath '{guestRoot}\\Releases\\Store\\{version}\\review' -Destination '{storeLocal}' -Recurse -Force -ErrorAction SilentlyContinue\n"
                    + "} finally { Remove-PSSession -Session $s }",
                    TimeSpan.FromMinutes(15),
                    new Dictionary<string, string> { [VmGuest.PasswordEnv] = password }).GetAwaiter().GetResult();
                DevCli.Commands.CliConsole.Success($"Shots copied to {shotsLocal}", noAnsi);
                DevCli.Commands.CliConsole.Info("Next: review the gallery, then deco store approve --reviewer '<name>'.", noAnsi);
                return ExitCodes.Success;
            }
            finally
            {
                // Host-safe teardown: stop only deco's own viewer; if that
                // fails, re-show it so no hidden window is ever left behind.
                try
                {
                    int stopped = VmGuest.StopViewersForRdpAsync(runner, VmGuest.CaptureRdpFileName, TimeSpan.FromMinutes(1)).GetAwaiter().GetResult();
                    if (stopped == 0 && OperatingSystem.IsWindows())
                    {
                        int leftover = VmGuest.FindViewerPidOnceAsync(runner, VmGuest.CaptureRdpFileName).GetAwaiter().GetResult();
                        VmGuest.ShowViewerPid(leftover);
                    }
                }
                catch
                {
                }
            }
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ExitCodes.Error;
        }
    }

    private static string BuildGuestCaptureInner(string appId, string version, bool clean, string guestDotnet)
    {
        var sb = new StringBuilder();
        sb.Append("$env:PATH='").Append(guestDotnet.Replace("dotnet.exe", "", StringComparison.Ordinal)).Append(";'")
            .Append("+$env:PATH; $ConfirmPreference='None'; ");
        sb.Append("Start-Transcript -LiteralPath 'C:\\Windows\\Temp\\capture-").Append(version).Append(".log'; ");
        sb.Append("& 'C:\\").Append(appId).Append("\\Scripts\\capture-store-shots.ps1'");
        if (clean)
        {
            sb.Append(" -Clean");
        }

        sb.Append("; $ok=$?; $c=$LASTEXITCODE; Stop-Transcript; ");
        sb.Append("if ($c -ne 0) { exit $c }; if (-not $ok) { exit 1 }");
        return sb.ToString();
    }
}
