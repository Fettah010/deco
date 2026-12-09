// Command handlers: VM credentials, wait, resolution. Shared helpers, types, Main, and the command tree stay in Program.cs.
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
    private static string ReadPasswordMasked(string prompt)
    {
        Console.Write($"{prompt}: ");
        var sb = new StringBuilder();
        while (true)
        {
            ConsoleKeyInfo k = Console.ReadKey(intercept: true);
            if (k.Key == ConsoleKey.Enter)
            {
                break;
            }

            if (k.Key == ConsoleKey.Backspace && sb.Length > 0)
            {
                sb.Length--;
            }
            else if (!char.IsControl(k.KeyChar))
            {
                sb.Append(k.KeyChar);
            }
        }

        Console.WriteLine();
        return sb.ToString();
    }

    private static int RelaunchSelfElevated(string[] decoArgs)
    {
        string self = Environment.ProcessPath ?? string.Empty;
        if (string.IsNullOrWhiteSpace(self))
        {
            Console.Error.WriteLine("Error: Cannot determine own executable for elevation.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        static string Q(string s) => "\"" + s.Replace("\"", "", StringComparison.Ordinal) + "\"";
        string fileName = self;
        string arguments = string.Join(" ", decoArgs.Select(Q));
        if (self.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            fileName = "dotnet";
            arguments = $"{Q(self)} {arguments}";
        }

        Console.WriteLine("Re-launching elevated (UAC prompt)...");
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    Verb = "runas",
                    UseShellExecute = true,
                },
            };
            proc.Start();
            proc.WaitForExit();
            return proc.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Elevation was declined or failed: {ex.Message}");
            return ExitCodes.UsageOrAuthNeeded;
        }
    }

    private static int RequireAdminOrElevate(string[] decoArgs, bool elevate, string what)
    {
        if (IsCurrentUserAdmin())
        {
            return 0;
        }

        if (!elevate)
        {
            Console.Error.WriteLine($"Error: {what} requires elevation. Re-run with --elevate (one UAC click) or from an admin shell.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        return RelaunchSelfElevated(decoArgs);
    }

    private static string ResolveVmPassword(ProjectContext ctx, string flag, string vm)
    {
        // Throws DecoException (callers print it once).
        return VmCredentialStore.ResolvePassword(flag, ctx.AppId, vm);
    }

    private static GuestProbeResult ProbeGuest(
        IProcessRunner runner, string vm, string user, string password, TimeSpan timeout)
    {
        var env = new Dictionary<string, string> { ["DECO_VM_USER"] = user };
        ProcessResult r = VmGuest.InvokeGuestAsync(runner, vm, user, password, GuestProbePs, timeout, env)
            .GetAwaiter().GetResult();
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(r.StdOut.Trim());
            var root = doc.RootElement;
            int? sid = root.TryGetProperty("Sid", out var se) && se.ValueKind == System.Text.Json.JsonValueKind.Number
                ? se.GetInt32() : (int?)null;
            return new GuestProbeResult(
                Str(root, "Q"), Str(root, "Boot"), sid,
                Str(root, "SName"), Str(root, "State"),
                Bool(root, "Locked"), Bool(root, "Explorer"),
                root.TryGetProperty("FreeGB", out var fe) && fe.TryGetDouble(out double f) ? f : 0,
                Bool(root, "HasDotnet"));
        }
        catch (Exception ex)
        {
            throw new DecoException($"Guest probe returned unreadable data: {ex.Message}", "vm-probe");
        }

        static string Str(System.Text.Json.JsonElement e, string n) =>
            e.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
        static bool Bool(System.Text.Json.JsonElement e, string n) =>
            e.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.True;
    }

    private static int RunVmCredential(string? project, string verbosity, string format, bool noAnsi,
        string vm, string user, string password, string storeDir, bool dryRun)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        ProjectContext ctx;
        try
        {
            ctx = ProjectDiscovery.Discover(project);
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }

        vm = DevCli.Commands.VmConfig.ResolveName(vm, ctx.VmName);
        user = DevCli.Commands.VmConfig.ResolveUser(user, ctx.VmUser);
        string storePath = VmCredentialStore.StorePath(ctx.AppId, vm,
            string.IsNullOrWhiteSpace(storeDir) ? null : storeDir);
        if (dryRun)
        {
            Console.WriteLine($"[dry-run] would prompt for '{user}' on '{vm}', verify against the guest, store DPAPI at {storePath}.");
            return ExitCodes.Success;
        }

        if (string.IsNullOrWhiteSpace(password))
        {
            if (!Environment.UserInteractive)
            {
                Console.Error.WriteLine("Error: No --password and no interactive console for the secure prompt.");
                return ExitCodes.UsageOrAuthNeeded;
            }

            password = ReadPasswordMasked($"Password for '{user}' on '{vm}'");
        }

        try
        {
            IProcessRunner runner = new ProcessRunner();
            ProcessResult r = VmGuest.InvokeGuestAsync(runner, vm, user, password,
                "\"$env:COMPUTERNAME\\$env:USERNAME\"", TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
            Console.WriteLine($"Guest accepted the password ({r.StdOut.Trim()}).");
            VmCredentialStore.SavePassword(password, ctx.AppId, vm,
                string.IsNullOrWhiteSpace(storeDir) ? null : storeDir);
            Console.WriteLine("Stored. From now on run the vm commands with no password argument.");
            return ExitCodes.Success;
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

    private static int RunVmResetPassword(string? project, string verbosity, string format, bool noAnsi,
        string vm, string user, string current, string next, bool dryRun)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        ProjectContext ctx;
        try
        {
            ctx = ProjectDiscovery.Discover(project);
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }

        vm = DevCli.Commands.VmConfig.ResolveName(vm, ctx.VmName);
        user = DevCli.Commands.VmConfig.ResolveUser(user, ctx.VmUser);
        if (dryRun)
        {
            Console.WriteLine($"[dry-run] would rotate '{user}@{vm}': guest account + autologon + host store (new value never printed).");
            return ExitCodes.Success;
        }

        try
        {
            current = ResolveVmPassword(ctx, current, vm);
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }

        if (string.IsNullOrWhiteSpace(next))
        {
            next = VmCredentialStore.RandomPassword();
        }

        try
        {
            string safeUser = user.Replace("'", "", StringComparison.Ordinal);
            string rotateScript =
                $"$u = '{safeUser}'\n"
                + "net user $u $env:DECO_VM_NEW | Out-Null; if ($LASTEXITCODE -ne 0) { throw 'net user failed.' }\n"
                + VmGuestState.AutologonScript("$u", "DECO_VM_NEW");
            IProcessRunner runner = new ProcessRunner();
            var extra = new Dictionary<string, string> { ["DECO_VM_NEW"] = next };
            VmGuest.InvokeGuestAsync(runner, vm, user, current, rotateScript,
                TimeSpan.FromMinutes(5), extra).GetAwaiter().GetResult();
            ProcessResult r = VmGuest.InvokeGuestAsync(runner, vm, user, next,
                "\"$env:COMPUTERNAME\\$env:USERNAME\"", TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
            Console.WriteLine($"Verified ({r.StdOut.Trim()}).");
            string? ip = VmGuest.GetVmIpv4Async(runner, vm, TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
            foreach (string t in new[] { vm, "CAPTURE", ip }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).Distinct())
            {
                try
                {
                    runner.RunAsync("cmdkey.exe", [$"/delete:TERMSRV/{t}"], timeout: TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
                }
                catch
                {
                }
            }

            VmCredentialStore.SavePassword(next, ctx.AppId, vm);
            Console.WriteLine("Rotated: guest account + autologon + host store all agree. RDP re-saves creds on next connect.");
            return ExitCodes.Success;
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

    private static int RunVmWaitUnlocked(string? project, string vm, string user, string password, int timeoutMin, bool noAnsi)
    {
        if (timeoutMin <= 0)
        {
            timeoutMin = 6;
        }

        ProjectContext ctx;
        try
        {
            ctx = ProjectDiscovery.Discover(project);
            vm = DevCli.Commands.VmConfig.ResolveName(vm, ctx.VmName);
            user = DevCli.Commands.VmConfig.ResolveUser(user, ctx.VmUser);
            password = ResolveVmPassword(ctx, password, vm);
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }

        IProcessRunner runner = new ProcessRunner();
        DateTimeOffset dead = DateTimeOffset.UtcNow.AddMinutes(timeoutMin);
        while (DateTimeOffset.UtcNow < dead)
        {
            Thread.Sleep(15000);
            string stamp = DateTime.Now.ToString("HH:mm:ss");
            try
            {
                GuestProbeResult p = ProbeGuest(runner, vm, user, password, TimeSpan.FromMinutes(2));
                DevCli.Commands.CliConsole.Info($"{stamp} boot={p.Boot} session={p.SessionName} locked={p.Locked} explorer={p.Explorer}", noAnsi);
                if (p.Sid is not null && !p.Locked && p.Explorer)
                {
                    DevCli.Commands.CliConsole.Success("READY.", noAnsi);
                    return ExitCodes.Success;
                }
            }
            catch
            {
                DevCli.Commands.CliConsole.Info($"{stamp} (guest not up yet)", noAnsi);
            }
        }

        DevCli.Commands.CliConsole.Fail($"TIMEOUT - session still locked or {user} not logged on.", noAnsi);
        return ExitCodes.Error;
    }

    private static int RunVmResolution(string? project, string vm, string user, string password, int width, int height, bool dryRun)
    {
        if (width <= 0)
        {
            width = 1920;
        }

        if (height <= 0)
        {
            height = 1080;
        }

        ProjectContext ctx;
        try
        {
            ctx = ProjectDiscovery.Discover(project);
            vm = DevCli.Commands.VmConfig.ResolveName(vm, ctx.VmName);
            user = DevCli.Commands.VmConfig.ResolveUser(user, ctx.VmUser);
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

        string script =
            "Add-Type -TypeDefinition '\n"
            + "using System; using System.Runtime.InteropServices;\n"
            + "public static class DecoDisp { [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Ansi)]\n"
            + "public struct DEVMODE { [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string dmDeviceName;\n"
            + "public short dmSpecVersion; public short dmDriverVersion; public short dmSize; public short dmDriverExtra;\n"
            + "public int dmFields; public int dmPositionX; public int dmPositionY; public int dmDisplayOrientation; public int dmDisplayFixedOutput;\n"
            + "public short dmColor; public short dmDuplex; public short dmYResolution; public short dmCollate;\n"
            + "[MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string dmFormName;\n"
            + "public short dmLogPixels; public short dmBitsPerPel; public int dmPelsWidth; public int dmPelsHeight;\n"
            + "public int dmDisplayFlags; public int dmDisplayFrequency; }\n"
            + "[DllImport(\"user32.dll\")] public static extern int ChangeDisplaySettings(ref DEVMODE d, int f);\n"
            + "[DllImport(\"user32.dll\")] public static extern bool EnumDisplaySettings(string n, int m, ref DEVMODE d); }'\n"
            + "$sz = [Runtime.InteropServices.Marshal]::SizeOf((New-Object DecoDisp+DEVMODE))\n"
            + "$dm = New-Object DecoDisp+DEVMODE; $dm.dmSize = $sz\n"
            + "[void][DecoDisp]::EnumDisplaySettings($null, -1, [ref]$dm)\n"
            + $"$dm.dmPelsWidth = {width}; $dm.dmPelsHeight = {height}; $dm.dmFields = 0x80000 -bor 0x100000\n"
            + "$rc = [DecoDisp]::ChangeDisplaySettings([ref]$dm, 0)\n"
            + "Start-Sleep -Seconds 2\n"
            + "$dm2 = New-Object DecoDisp+DEVMODE; $dm2.dmSize = $sz\n"
            + "[void][DecoDisp]::EnumDisplaySettings($null, -1, [ref]$dm2)\n"
            + "\"rc=$rc now=$($dm2.dmPelsWidth)x$($dm2.dmPelsHeight)\"\n"
            + "if ($dm2.dmPelsWidth -lt 1366 -or $dm2.dmPelsHeight -lt 768) { throw 'Resolution stuck (need >= 1366x768).' }";

        if (dryRun)
        {
            Console.WriteLine($"[dry-run] would set guest {vm} resolution to {width}x{height} (needs a console desktop; remote sessions reject mode changes).");
            return ExitCodes.Success;
        }

        try
        {
            IProcessRunner runner = new ProcessRunner();
            ProcessResult r = VmGuest.InvokeGuestAsync(runner, vm, user, password, script, TimeSpan.FromMinutes(5)).GetAwaiter().GetResult();
            Console.WriteLine(r.StdOut.Trim());
            return ExitCodes.Success;
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message} Maximize the VMConnect window once - the console follows it.");
            return ex.ExitCode;
        }
    }
}
