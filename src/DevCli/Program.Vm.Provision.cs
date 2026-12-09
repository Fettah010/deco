// Command handlers: VM create/protect/provision/RDP trust. Shared helpers stay in Program.Vm.cs.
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
    private static string PsQ(string s) => "'" + s.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static int RunVmNew(string? project, string password, string vm, string dir,
        int memoryGb, int cpu, int diskGb, bool dryRun, bool elevate)
    {
        if (memoryGb <= 0)
        {
            memoryGb = 8;
        }

        if (cpu <= 0)
        {
            cpu = 4;
        }

        if (diskGb <= 0)
        {
            diskGb = 80;
        }

        if (string.IsNullOrWhiteSpace(password) && !dryRun)
        {
            Console.Error.WriteLine("Error: --password is required (travels on your command line only, never written to the repo).");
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
        int code = RequireAdminOrElevate(
            ["vm", "new", "--password", password, "--vm", vm, "--dir", dir,
                "--memory-gb", memoryGb.ToString(), "--cpu", cpu.ToString(), "--disk-gb", diskGb.ToString()],
            elevate, "VM creation");
        if (code != 0)
        {
            return code;
        }

        // Re-resolve after a possible elevation relaunch (the child re-runs fully).
        try
        {
            IProcessRunner runner = new ProcessRunner();
            ProcessResult iso = VmGuest.HostPsAsync(runner,
                $"Get-ChildItem -LiteralPath {PsQ(Path.Combine(dir, "iso"))} -Filter 'Win11_*.iso' -ErrorAction SilentlyContinue "
                + "| Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName",
                TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
            if (string.IsNullOrWhiteSpace(iso.StdOut.Trim()))
            {
                Console.Error.WriteLine($"Error: No Win11 ISO in {dir}\\iso (fetch with Fido.ps1 first).");
                return ExitCodes.Error;
            }

            string isoPath = iso.StdOut.Trim();
            string answerTemplate = Path.Combine(ctx.RepoRoot, "Scripts", "vm", "autounattend.xml");
            if (!File.Exists(answerTemplate))
            {
                Console.Error.WriteLine($"Error: Answer template missing: {answerTemplate}");
                return ExitCodes.Error;
            }

            string template = File.ReadAllText(answerTemplate, Encoding.UTF8);
            if (!template.Contains("%%VM_PASSWORD%%"))
            {
                Console.Error.WriteLine("Error: Answer template lost its password tokens.");
                return ExitCodes.Error;
            }

            string vhdPath = Path.Combine(dir, "VHDs", vm + ".vhdx");
            string answerVhd = Path.Combine(dir, "answer.vhdx");
            if (dryRun)
            {
                Console.WriteLine($"[dry-run] would build '{vm}' (Gen2, {memoryGb}GB, {cpu} vCPU, {diskGb}GB dynamic VHD):");
                Console.WriteLine($"  ISO: {isoPath}");
                Console.WriteLine($"  answer disk: {answerVhd} (autounattend with password tokens)");
                Console.WriteLine($"  VHD: {vhdPath}, switch: Default Switch, boot: DVD then disk");
                return ExitCodes.Success;
            }

            if (File.Exists(vhdPath))
            {
                Console.Error.WriteLine($"Error: {vhdPath} exists (delete it or use another --vm).");
                return ExitCodes.Error;
            }

            var env = new Dictionary<string, string> { [VmGuest.PasswordEnv] = password };
            ProcessResult disk = VmGuest.HostPsAsync(runner,
                $"$answerVhdPath = {PsQ(answerVhd)}\n"
                + "if (Test-Path -LiteralPath $answerVhdPath) {\n"
                + "  try { Dismount-VHD -Path $answerVhdPath -ErrorAction SilentlyContinue } catch { }\n"
                + "  Remove-Item -LiteralPath $answerVhdPath -Force\n"
                + "  Write-Host 'Removed stale answer disk.' }\n"
                + "New-VHD -Path $answerVhdPath -SizeBytes 100MB -Dynamic | Out-Null\n"
                + "Mount-VHD -Path $answerVhdPath | Out-Null\n"
                + "$diskNo = (Get-Disk | Where-Object { $_.Location -like '*answer.vhdx*' } | Select-Object -First 1).Number\n"
                + "if ($null -eq $diskNo) { throw 'Answer VHD did not appear as a disk after mount.' }\n"
                + "Set-Disk -Number $diskNo -IsOffline $false -ErrorAction SilentlyContinue\n"
                + "Set-Disk -Number $diskNo -IsReadOnly $false -ErrorAction SilentlyContinue\n"
                + "$parts = @(Get-Partition -DiskNumber $diskNo -ErrorAction SilentlyContinue)\n"
                + "if ($parts.Count -eq 0) {\n"
                + "  Initialize-Disk -Number $diskNo -PartitionStyle GPT\n"
                + "  $used = @(Get-PSDrive -PSProvider FileSystem | Select-Object -ExpandProperty Name)\n"
                + "  $free = 71..90 | ForEach-Object { [char]$_ } | Where-Object { $used -notcontains [string]$_ } | Select-Object -First 1\n"
                + "  if ([string]::IsNullOrWhiteSpace($free)) { throw 'No free drive letter for the answer disk.' }\n"
                + "  New-Partition -DiskNumber $diskNo -UseMaximumSize -DriveLetter $free | Out-Null\n"
                + "  Start-Sleep -Seconds 3\n"
                + "  $parts = @(Get-Partition -DiskNumber $diskNo -ErrorAction SilentlyContinue) }\n"
                + "$target = $parts | Where-Object { $_.Type -eq 'Basic' } | Select-Object -First 1\n"
                + "if (-not $target) { $target = $parts | Sort-Object Size -Descending | Select-Object -First 1 }\n"
                + "if (-not $target) { throw 'No usable partition on the answer disk.' }\n"
                + "$target | Format-Volume -FileSystem FAT32 -NewFileSystemLabel 'Answer' -Confirm:$false | Out-Null\n"
                + "Start-Sleep -Seconds 3\n"
                + "$target = Get-Partition -DiskNumber $diskNo -PartitionNumber $target.PartitionNumber\n"
                + "$drive = $target.DriveLetter\n"
                + "if ([string]::IsNullOrWhiteSpace($drive)) { throw 'Answer volume got no drive letter.' }\n"
                + "$t = Get-Content -LiteralPath " + PsQ(answerTemplate) + " -Raw -Encoding UTF8\n"
                + "$t.Replace('%%VM_PASSWORD%%', $env:DECO_VM_PASSWORD) | Set-Content -LiteralPath (Join-Path ($drive + ':') 'autounattend.xml') -Encoding UTF8\n"
                + "Dismount-VHD -Path $answerVhdPath\n"
                + $"Write-Host 'Answer disk ready: {answerVhd}'",
                TimeSpan.FromMinutes(15), env).GetAwaiter().GetResult();
            Console.WriteLine(disk.StdOut.Trim());

            ProcessResult created = VmGuest.HostPsAsync(runner,
                $"$vhdPath = {PsQ(vhdPath)}\n"
                + $"$vm = New-VM -Name {PsQ(vm)} -MemoryStartupBytes ({memoryGb}GB) -Generation 2 "
                + $"-NewVHDPath $vhdPath -NewVHDSizeBytes ({diskGb}GB) -SwitchName 'Default Switch'\n"
                + $"Set-VM -VM $vm -ProcessorCount {cpu} -AutomaticStopAction ShutDown -CheckpointType Disabled\n"
                + $"Add-VMDvdDrive -VMName {PsQ(vm)} -ControllerNumber 0 -ControllerLocation 1 -Path {PsQ(isoPath)}\n"
                + $"Add-VMHardDiskDrive -VMName {PsQ(vm)} -Path {PsQ(answerVhd)}\n"
                + $"Set-VMFirmware -VM $vm -BootOrder (Get-VMDvdDrive -VMName {PsQ(vm)}), (Get-VMHardDiskDrive -VMName {PsQ(vm)} | Select-Object -First 1)\n"
                + $"Write-Host 'VM {vm} created.'",
                TimeSpan.FromMinutes(15)).GetAwaiter().GetResult();
            Console.WriteLine(created.StdOut.Trim());
            Console.WriteLine($"VM {vm} created. Start it: Start-VM {vm}, then watch via Virtual Machine Connection.");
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

    private static int RunVmProtect(string? project, string vm, string user, string password, bool dryRun)
    {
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

        string safeUser = user.Replace("'", "", StringComparison.Ordinal);
        string script = $"$u = '{safeUser}'\n" + VmGuestState.ProtectScript()
            + "\n" + VmGuestState.AutologonScript("$u", VmGuest.PasswordEnv)
            + "\nWrite-Host 'Hardened $u (reboot to take effect).'";
        if (dryRun)
        {
            Console.WriteLine($"[dry-run] would harden '{user}@{vm}': WU reboot block, power/sleep off, screensaver+lock off, Europe/Paris timezone, unlimited autologon.");
            return ExitCodes.Success;
        }

        try
        {
            IProcessRunner runner = new ProcessRunner();
            ProcessResult r = VmGuest.InvokeGuestAsync(runner, vm, user, password, script, TimeSpan.FromMinutes(10)).GetAwaiter().GetResult();
            Console.WriteLine(r.StdOut.Trim());
            Console.WriteLine($"Hardened {vm}. Reboot to take effect (autologon signs {user} straight back in).");
            return ExitCodes.Success;
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }
    }

    private static int RunVmProvision(string? project, string vm, string user, string password, string guestScript, bool dryRun)
    {
        ProjectContext ctx;
        try
        {
            ctx = ProjectDiscovery.Discover(project);
            vm = DevCli.Commands.VmConfig.ResolveName(vm, ctx.VmName);
            user = DevCli.Commands.VmConfig.ResolveUser(user, ctx.VmUser);
            if (string.IsNullOrWhiteSpace(guestScript))
            {
                guestScript = Path.Combine(ctx.RepoRoot, "Scripts", "vm", "Install-GuestDeps.ps1");
            }

            if (!File.Exists(guestScript))
            {
                throw new DecoException($"Guest provisioning script not found: {guestScript}", "vm-script-missing");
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

        if (dryRun)
        {
            Console.WriteLine($"[dry-run] would run guest provisioning inside '{vm}': {guestScript}");
            return ExitCodes.Success;
        }

        try
        {
            IProcessRunner runner = new ProcessRunner();
            ProcessResult r = VmGuest.InvokeGuestAsync(runner, vm, user, password,
                File.ReadAllText(guestScript, Encoding.UTF8), TimeSpan.FromMinutes(30)).GetAwaiter().GetResult();
            Console.WriteLine(r.StdOut.Trim());
            return ExitCodes.Success;
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }
    }

    private static int RunVmRdpTrust(string? project, bool dryRun, bool elevate)
    {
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

        string cn = $"CN={ctx.AppId}-VM-Automation";
        if (dryRun)
        {
            Console.WriteLine($"[dry-run] would (ELEVATED): ensure code-signing cert '{cn}' in CurrentUser\\My, "
                + "add to TrustedPublisher + Root, set HKLM trusted-.rdp-publisher policy, sign %TEMP%\\vmcapture-cap.rdp if present.");
            return ExitCodes.Success;
        }

        int admin = RequireAdminOrElevate(
            ["vm", "rdp-trust"], elevate, "RDP trust installation");
        if (admin != 0)
        {
            return admin;
        }

        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("Error: RDP trust requires Windows (cert stores + HKLM policy).");
            return ExitCodes.UsageOrAuthNeeded;
        }

        try
        {
            using System.Security.Cryptography.X509Certificates.X509Store my =
                new(System.Security.Cryptography.X509Certificates.StoreName.My,
                    System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser);
            my.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadWrite);
            System.Security.Cryptography.X509Certificates.X509Certificate2? cert = my.Certificates
                .FirstOrDefault(c => c.Subject == cn);
            if (cert is null)
            {
                using var rsa = System.Security.Cryptography.RSA.Create(2048);
                var req = new System.Security.Cryptography.X509Certificates.CertificateRequest(
                    cn, rsa, System.Security.Cryptography.HashAlgorithmName.SHA256,
                    System.Security.Cryptography.RSASignaturePadding.Pkcs1);
                req.CertificateExtensions.Add(new System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension(false, false, 0, false));
                req.CertificateExtensions.Add(new System.Security.Cryptography.X509Certificates.X509KeyUsageExtension(
                    System.Security.Cryptography.X509Certificates.X509KeyUsageFlags.DigitalSignature, false));
                req.CertificateExtensions.Add(new System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension(
                    new System.Security.Cryptography.OidCollection
                    {
                        new System.Security.Cryptography.Oid("1.3.6.1.5.5.7.3.3"),
                    }, false));
                using var created = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(5));
                var persisted = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(
                    created.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx),
                    null,
                    System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.PersistKeySet
                    | System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.Exportable);
                my.Add(persisted);
                cert = persisted;
                Console.WriteLine($"Created signing cert {cert.Thumbprint}.");
            }
            else
            {
                Console.WriteLine($"Signing cert present ({cert.Thumbprint}).");
            }

            string thumbprint = cert.Thumbprint;
            my.Close();

            using System.Security.Cryptography.X509Certificates.X509Store tp =
                new("TrustedPublisher", System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser);
            tp.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadWrite);
            try
            {
                if (!tp.Certificates.Any(c => c.Thumbprint == thumbprint))
                {
                    using System.Security.Cryptography.X509Certificates.X509Store lookup =
                        new(System.Security.Cryptography.X509Certificates.StoreName.My,
                            System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser);
                    lookup.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadOnly);
                    var found = lookup.Certificates.FirstOrDefault(c => c.Thumbprint == thumbprint);
                    if (found is not null)
                    {
                        tp.Add(found);
                        Console.WriteLine("Added to TrustedPublisher.");
                    }

                    lookup.Close();
                }
                else
                {
                    Console.WriteLine("Already in TrustedPublisher.");
                }
            }
            finally
            {
                tp.Close();
            }

            using System.Security.Cryptography.X509Certificates.X509Store lookupMy =
                new(System.Security.Cryptography.X509Certificates.StoreName.My,
                    System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser);
            lookupMy.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadOnly);
            var signer = lookupMy.Certificates.FirstOrDefault(c => c.Thumbprint == thumbprint);
            if (signer is not null)
            {
                string tmpCer = Path.Combine(Path.GetTempPath(), "deco-vm-auto.cer");
                File.WriteAllBytes(tmpCer, signer.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Cert));
                IProcessRunner runner = new ProcessRunner();
                runner.RunAsync("certutil.exe", ["-addstore", "-user", "-f", "root", tmpCer], timeout: TimeSpan.FromMinutes(2))
                    .GetAwaiter().GetResult();
                try
                {
                    File.Delete(tmpCer);
                }
                catch
                {
                }

                Console.WriteLine("Root trust ensured.");
            }

            lookupMy.Close();

            using Microsoft.Win32.RegistryKey policy = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(
                @"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services");
            policy.SetValue("AllowSignedFiles", 1, Microsoft.Win32.RegistryValueKind.DWord);
            string tpUpper = thumbprint.ToUpperInvariant();
            var cur = (policy.GetValue("TrustedCertThumbprints") as string ?? string.Empty)
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            if (!cur.Contains(tpUpper, StringComparer.OrdinalIgnoreCase))
            {
                cur.Add(tpUpper);
                policy.SetValue("TrustedCertThumbprints", string.Join(";", cur), Microsoft.Win32.RegistryValueKind.String);
            }

            Console.WriteLine($"Policy trust: {tpUpper}.");

        string rdp = Path.Combine(Path.GetTempPath(), VmGuest.CaptureRdpFileName);
            if (File.Exists(rdp))
            {
                IProcessRunner runner2 = new ProcessRunner();
                ProcessResult sign = runner2.RunAsync("rdpsign.exe", ["/sha256", thumbprint, rdp], timeout: TimeSpan.FromMinutes(2))
                    .GetAwaiter().GetResult();
                if (sign.ExitCode != 0)
                {
                    Console.Error.WriteLine("WARNING: rdpsign failed - a publisher warning may appear.");
                }
                else
                {
                    Console.WriteLine("Signed the capture .rdp.");
                }
            }

            Console.WriteLine("RDP trust installed. Future connects are silent - close this window.");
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
}
