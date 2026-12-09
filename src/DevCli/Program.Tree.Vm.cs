// Command-tree builders extracted from Main (Program.cs).
// Each Add* method registers one domain's commands on the root;
// handlers themselves live in the Program.<Domain>.cs files.
using System.CommandLine;
using DevCli.Core;

static partial class Program
{
    private static void AddVmCommands(RootCommand root, GlobalOptions globals)
    {
        var vm = new Command("vm", "Hyper-V capture-VM lab (screenshot host). Host-safe: only deco's own RDP viewer is ever hidden/closed. E.g. deco vm capture --dry-run");
        root.Subcommands.Add(vm);
        var vmName = new Option<string>("--vm") { Description = "VM name (default: manifest capture.vmName or Formixa-Capture)." };
        var vmUser = new Option<string>("--user") { Description = "Guest local user (default: manifest capture.vmUser or cap)." };
        var vmPassword = new Option<string>("--password") { Description = "Guest password (else the DPAPI store; never logged)." };
        var vmDryRun = new Option<bool>("--dry-run") { Description = "Validate + print the plan, change nothing." };

        var credential = new Command("credential", "Verify the guest password, then store it DPAPI-encrypted. E.g. deco vm credential --vm Formixa-Capture");
        var cStoreDir = new Option<string>("--store-dir") { Description = "Credential store dir (default: %APPDATA%/<App>)." };
        credential.Options.Add(vmName);
        credential.Options.Add(vmUser);
        credential.Options.Add(vmPassword);
        credential.Options.Add(cStoreDir);
        credential.Options.Add(vmDryRun);
        vm.Subcommands.Add(credential);
        credential.SetAction((ParseResult pr) => RunVmCredential(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(vmName) ?? string.Empty,
            pr.GetValue(vmUser) ?? string.Empty,
            pr.GetValue(vmPassword) ?? string.Empty,
            pr.GetValue(cStoreDir) ?? string.Empty,
            pr.GetValue(vmDryRun)));

        var resetPw = new Command("reset-password", "Rotate the guest + autologon + store password. E.g. deco vm reset-password --dry-run");
        var rCurrent = new Option<string>("--current") { Description = "Current password (else the DPAPI store)." };
        var rNew = new Option<string>("--new") { Description = "New password (default: random 20-char, never printed)." };
        resetPw.Options.Add(vmName);
        resetPw.Options.Add(vmUser);
        resetPw.Options.Add(rCurrent);
        resetPw.Options.Add(rNew);
        resetPw.Options.Add(vmDryRun);
        vm.Subcommands.Add(resetPw);
        resetPw.SetAction((ParseResult pr) => RunVmResetPassword(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(vmName) ?? string.Empty,
            pr.GetValue(vmUser) ?? string.Empty,
            pr.GetValue(rCurrent) ?? string.Empty,
            pr.GetValue(rNew) ?? string.Empty,
            pr.GetValue(vmDryRun)));

        var waitUnlocked = new Command("wait-unlocked", "Poll until the user session is usable (exit 0) or timeout (exit 1). E.g. deco vm wait-unlocked --timeout-min 8");
        var vmWaitTimeout = new Option<int>("--timeout-min") { Description = "Poll timeout minutes (default: 6)." };
        waitUnlocked.Options.Add(vmName);
        waitUnlocked.Options.Add(vmUser);
        waitUnlocked.Options.Add(vmPassword);
        waitUnlocked.Options.Add(vmWaitTimeout);
        vm.Subcommands.Add(waitUnlocked);
        waitUnlocked.SetAction((ParseResult pr) => RunVmWaitUnlocked(
            pr.GetValue(globals.Project),
            pr.GetValue(vmName) ?? string.Empty,
            pr.GetValue(vmUser) ?? string.Empty,
            pr.GetValue(vmPassword) ?? string.Empty,
            pr.GetValue(vmWaitTimeout),
            pr.GetValue(globals.NoAnsi)));

        var resolution = new Command("resolution", "Set the guest console resolution (needs a console desktop). E.g. deco vm resolution --width 1920 --height 1080");
        var resW = new Option<int>("--width") { Description = "Target width (default: 1920)." };
        var resH = new Option<int>("--height") { Description = "Target height (default: 1080)." };
        resolution.Options.Add(vmName);
        resolution.Options.Add(vmUser);
        resolution.Options.Add(vmPassword);
        resolution.Options.Add(resW);
        resolution.Options.Add(resH);
        resolution.Options.Add(vmDryRun);
        vm.Subcommands.Add(resolution);
        resolution.SetAction((ParseResult pr) => RunVmResolution(
            pr.GetValue(globals.Project),
            pr.GetValue(vmName) ?? string.Empty,
            pr.GetValue(vmUser) ?? string.Empty,
            pr.GetValue(vmPassword) ?? string.Empty,
            pr.GetValue(resW),
            pr.GetValue(resH),
            pr.GetValue(vmDryRun)));

        var vmNew = new Command("new", "One-time build of the capture VM (ELEVATED). E.g. deco vm new --dry-run");
        var nPassword = new Option<string>("--password") { Description = "VMLocalPassword (required; travels on your command line only)." };
        var nDir = new Option<string>("--dir") { Description = "Hyper-V base dir (default: E:\\Hyper-V)." };
        var nMem = new Option<int>("--memory-gb") { Description = "Startup RAM GB (default: 8)." };
        var nCpu = new Option<int>("--cpu") { Description = "vCPU count (default: 4)." };
        var nDisk = new Option<int>("--disk-gb") { Description = "Dynamic VHD GB (default: 80)." };
        var nElevate = new Option<bool>("--elevate") { Description = "Re-launch elevated on UAC (one click)." };
        vmNew.Options.Add(nPassword);
        vmNew.Options.Add(vmName);
        vmNew.Options.Add(nDir);
        vmNew.Options.Add(nMem);
        vmNew.Options.Add(nCpu);
        vmNew.Options.Add(nDisk);
        vmNew.Options.Add(vmDryRun);
        vmNew.Options.Add(nElevate);
        vm.Subcommands.Add(vmNew);
        vmNew.SetAction((ParseResult pr) => RunVmNew(
            pr.GetValue(globals.Project),
            pr.GetValue(nPassword) ?? string.Empty,
            pr.GetValue(vmName) ?? string.Empty,
            pr.GetValue(nDir) ?? @"E:\Hyper-V",
            pr.GetValue(nMem),
            pr.GetValue(nCpu),
            pr.GetValue(nDisk),
            pr.GetValue(vmDryRun),
            pr.GetValue(nElevate)));

        var protect = new Command("protect", "Harden the guest (WU, sleep, lock, timezone, unlimited autologon). E.g. deco vm protect --dry-run");
        protect.Options.Add(vmName);
        protect.Options.Add(vmUser);
        protect.Options.Add(vmPassword);
        protect.Options.Add(vmDryRun);
        vm.Subcommands.Add(protect);
        protect.SetAction((ParseResult pr) => RunVmProtect(
            pr.GetValue(globals.Project),
            pr.GetValue(vmName) ?? string.Empty,
            pr.GetValue(vmUser) ?? string.Empty,
            pr.GetValue(vmPassword) ?? string.Empty,
            pr.GetValue(vmDryRun)));

        var provision = new Command("provision", "Run the guest provisioning script inside the VM. E.g. deco vm provision --dry-run");
        var pScript = new Option<string>("--guest-script") { Description = "Guest script path (default: <repo>/Scripts/vm/Install-GuestDeps.ps1)." };
        provision.Options.Add(vmName);
        provision.Options.Add(vmUser);
        provision.Options.Add(vmPassword);
        provision.Options.Add(pScript);
        provision.Options.Add(vmDryRun);
        vm.Subcommands.Add(provision);
        provision.SetAction((ParseResult pr) => RunVmProvision(
            pr.GetValue(globals.Project),
            pr.GetValue(vmName) ?? string.Empty,
            pr.GetValue(vmUser) ?? string.Empty,
            pr.GetValue(vmPassword) ?? string.Empty,
            pr.GetValue(pScript) ?? string.Empty,
            pr.GetValue(vmDryRun)));

        var rdpTrust = new Command("rdp-trust", "One-time silent-RDP trust (ELEVATED). E.g. deco vm rdp-trust --dry-run");
        rdpTrust.Options.Add(vmDryRun);
        rdpTrust.Options.Add(nElevate);
        vm.Subcommands.Add(rdpTrust);
        rdpTrust.SetAction((ParseResult pr) => RunVmRdpTrust(
            pr.GetValue(globals.Project),
            pr.GetValue(vmDryRun),
            pr.GetValue(nElevate)));

        var capture = new Command("capture", "Host-driven screenshot capture in the VM. E.g. deco vm capture --preflight-only");
        var capVersion = new Option<string>("--version") { Description = "Capture version (default: csproj InformationalVersion)." };
        var capPreflight = new Option<bool>("--preflight-only") { Description = "Probe readiness only (READY or throw)." };
        var capNoClean = new Option<bool>("--no-clean") { Description = "Keep a previous in-guest candidate." };
        var capNoReboot = new Option<bool>("--no-reboot") { Description = "Disable self-heal reboot." };
        var capSyncMin = new Option<int>("--sync-min") { Description = "Tree-sync timeout minutes (default: 15)." };
        var capBuildMin = new Option<int>("--build-min") { Description = "Guest-build timeout minutes (default: 20)." };
        var capCaptureMin = new Option<int>("--capture-min") { Description = "Capture timeout minutes (default: 30)." };
        capture.Options.Add(capVersion);
        capture.Options.Add(vmName);
        capture.Options.Add(vmUser);
        capture.Options.Add(vmPassword);
        capture.Options.Add(capPreflight);
        capture.Options.Add(capNoClean);
        capture.Options.Add(capNoReboot);
        capture.Options.Add(capSyncMin);
        capture.Options.Add(capBuildMin);
        capture.Options.Add(capCaptureMin);
        capture.Options.Add(vmDryRun);
        vm.Subcommands.Add(capture);
        capture.SetAction((ParseResult pr) => RunVmCapture(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(capVersion) ?? string.Empty,
            pr.GetValue(vmName) ?? string.Empty,
            pr.GetValue(vmUser) ?? string.Empty,
            pr.GetValue(vmPassword) ?? string.Empty,
            pr.GetValue(capPreflight),
            pr.GetValue(capNoClean),
            pr.GetValue(capNoReboot),
            pr.GetValue(capSyncMin),
            pr.GetValue(capBuildMin),
            pr.GetValue(capCaptureMin),
            pr.GetValue(vmDryRun)));
    }
}
