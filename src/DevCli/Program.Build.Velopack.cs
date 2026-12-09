// Command handlers: Velopack build, GitHub upload, smoke test. Shared helpers stay in Program.Build.cs.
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
    private static int RunBuildVelopack(string? project, string verbosity, string format, bool noAnsi,
        string version, string channel, string runtime, string releaseNotes,
        bool skipBuild, bool download, bool publish, bool preRelease, string tag, string repo, bool dryRun)
    {
        if (InvalidGlobalsExit(verbosity, format) is int exit) return exit;

        format = format.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(version))
        {
            Console.Error.WriteLine("Error: --version is required (e.g. -v 1.0.1).");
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

        if (string.IsNullOrWhiteSpace(ctx.CsprojPath))
        {
            Console.Error.WriteLine($"Error: No .csproj found under {ctx.RepoRoot}.");
            return ExitCodes.Error;
        }

        string repoUrl = string.IsNullOrWhiteSpace(repo)
            ? Environment.GetEnvironmentVariable("VPK_REPO_URL") ?? string.Empty
            : repo;
        string token = Environment.GetEnvironmentVariable("GITHUB_TOKEN") ?? string.Empty;
        string mainExe = ctx.AppId + ".exe";
        string publishDir = VelopackFlow.PublishDirFor(ctx.RepoRoot, "net10.0-windows10.0.19041.0", runtime);
        string releasesDir = Path.Combine(ctx.RepoRoot, "Releases");
        string effTag = VelopackFlow.DefaultTag(version.Trim(), tag.Trim());
        string iconPath = Path.Combine(ctx.RepoRoot, "Assets", "app.ico");
        string? iconArg = File.Exists(iconPath) ? iconPath : null;

        if (!string.IsNullOrWhiteSpace(releaseNotes) && !File.Exists(releaseNotes))
        {
            Console.Error.WriteLine($"Error: Release notes file not found: {releaseNotes}");
            return ExitCodes.Error;
        }

        var steps = new List<string>();
        if (!skipBuild)
        {
            steps.Add("dotnet " + string.Join(" ", VelopackFlow.PublishArgs(ctx.CsprojPath, runtime, "x64", publishDir)));
        }

        if (download && !string.IsNullOrWhiteSpace(token))
        {
            steps.Add("vpk " + string.Join(" ", VelopackFlow.VpkDownloadArgs(repoUrl, releasesDir, channel)));
        }

        steps.Add("vpk " + string.Join(" ", VelopackFlow.VpkPackArgs(
            ctx.AppId, version.Trim(), publishDir, releasesDir, channel, runtime, mainExe,
            ctx.AppId, "Fettah", iconArg, string.IsNullOrWhiteSpace(releaseNotes) ? null : releaseNotes)));

        bool willUpload = !string.IsNullOrWhiteSpace(token);
        if (willUpload)
        {
            steps.Add("vpk " + string.Join(" ", VelopackFlow.VpkUploadArgs(
                repoUrl, releasesDir, channel, $"{ctx.AppId} {version.Trim()}", effTag, publish, preRelease)));
        }

        if (dryRun)
        {
            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "build velopack",
                    dryRun = true,
                    steps,
                    skippedUpload = !willUpload,
                });
                return ExitCodes.Success;
            }

            Console.WriteLine($"[dry-run] would run {steps.Count} step(s):");
            foreach (string s in steps)
            {
                Console.WriteLine("  " + s);
            }

            if (!willUpload)
            {
                Console.WriteLine("GITHUB_TOKEN is not set - upload would be skipped (run deco github upload later).");
            }

            return ExitCodes.Success;
        }

        IProcessRunner runner = new ProcessRunner();
        try
        {
            EnsureTool(runner, "vpk", "Install it: dotnet tool install --global vpk");
            if (!skipBuild)
            {
                DevCli.Commands.CliConsole.Info("==> dotnet publish (self-contained, WinUI + WinAppSDK bundled)", noAnsi);
                RunTool(runner, "dotnet", VelopackFlow.PublishArgs(ctx.CsprojPath, runtime, "x64", publishDir),
                    ctx.RepoRoot, TimeSpan.FromMinutes(20), "dotnet publish");
            }

            if (!File.Exists(Path.Combine(publishDir, mainExe)))
            {
                Console.Error.WriteLine($"Error: Publish output not found: {Path.Combine(publishDir, mainExe)}");
                return ExitCodes.Error;
            }

            if (download && !string.IsNullOrWhiteSpace(token))
            {
                Console.WriteLine("==> vpk download github (previous release for delta generation)");
                try
                {
                    RunTool(runner, "vpk", VelopackFlow.VpkDownloadArgs(repoUrl, releasesDir, channel),
                        null, TimeSpan.FromMinutes(10), "vpk download");
                }
                catch (DecoException ex)
                {
                    DevCli.Commands.CliConsole.Warn($"{ex.Message} - continuing without deltas.", noAnsi);
                }
            }

            Console.WriteLine("==> vpk pack");
            RunTool(runner, "vpk", VelopackFlow.VpkPackArgs(
                ctx.AppId, version.Trim(), publishDir, releasesDir, channel, runtime, mainExe,
                ctx.AppId, "Fettah", iconArg, string.IsNullOrWhiteSpace(releaseNotes) ? null : releaseNotes),
                null, TimeSpan.FromMinutes(20), "vpk pack");

            if (!willUpload)
            {
                Console.WriteLine($"GITHUB_TOKEN is not set - skipping upload. Release is ready in {releasesDir}");
                Console.WriteLine("Run deco github upload after exporting GITHUB_TOKEN.");
                return ExitCodes.Success;
            }

            Console.WriteLine("==> vpk upload github");
            RunTool(runner, "vpk", VelopackFlow.VpkUploadArgs(
                repoUrl, releasesDir, channel, $"{ctx.AppId} {version.Trim()}", effTag, publish, preRelease),
                null, TimeSpan.FromMinutes(60), "vpk upload");
            Console.WriteLine($"Done. Release {version.Trim()} published to {repoUrl}");
            return ExitCodes.Success;
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }
    }

    private static int RunGithubUpload(string? project, string verbosity, string format, bool noAnsi,
        string channel, string tag, string title, string repo, string dir, string[] files,
        string notesFile, bool publish, bool preRelease, bool dryRun)
    {
        if (InvalidGlobalsExit(verbosity, format) is int exit) return exit;

        format = format.Trim().ToLowerInvariant();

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

        if (string.IsNullOrWhiteSpace(repo))
        {
            string? env = Environment.GetEnvironmentVariable("VPK_REPO_URL");
            if (!string.IsNullOrWhiteSpace(env))
            {
                int idx = env.IndexOf("github.com/", StringComparison.OrdinalIgnoreCase);
                repo = idx >= 0 ? env[(idx + "github.com/".Length)..].TrimEnd('/') : env;
            }
        }

        if (string.IsNullOrWhiteSpace(dir))
        {
            dir = Path.Combine(ctx.RepoRoot, "Releases");
        }

        string[] assets = files.Length > 0
            ? files
            : Directory.Exists(dir) ? Directory.GetFiles(dir) : [];

        if (string.IsNullOrWhiteSpace(title))
        {
            title = $"{ctx.AppId} {tag}";
        }

        var plan = new GithubUploader.Plan(tag.Trim(), title, assets, repo.Trim(), notesFile, publish, preRelease);
        try
        {
            GithubUploader.Validate(plan, File.Exists);
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }

        if (dryRun)
        {
            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "github upload",
                    dryRun = true,
                    tag = plan.Tag,
                    repo = plan.Repo,
                    files = plan.Files,
                });
                return ExitCodes.Success;
            }

            Console.WriteLine($"[dry-run] would upload {plan.Files.Length} asset(s) to {plan.Repo}@{plan.Tag}:");
            foreach (string f in plan.Files)
            {
                Console.WriteLine("  " + f);
            }

            return ExitCodes.Success;
        }

        IProcessRunner runner = new ProcessRunner();
        try
        {
            EnsureTool(runner, "gh", "Install it: https://cli.github.com/");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            GithubUploader.Result result = GithubUploader.UploadAsync(
                runner, plan, Console.WriteLine).GetAwaiter().GetResult();
            sw.Stop();
            double totalMb = Math.Round(result.TotalBytes / (1024.0 * 1024.0), 1);
            double rate = sw.Elapsed.TotalSeconds > 0 ? Math.Round(totalMb / sw.Elapsed.TotalSeconds, 2) : 0;
            string totals = $"Upload totals: {totalMb} MB in {Math.Round(sw.Elapsed.TotalMinutes, 1)} min (effective {rate} MB/s).";
            Console.WriteLine($"All {plan.Files.Length} asset(s) uploaded to {plan.Tag}.");
            Console.WriteLine(totals);
            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "github upload",
                    dryRun = false,
                    tag = plan.Tag,
                    uploaded = result.Uploaded,
                    totalMb,
                    rateMbS = rate,
                });
            }

            return ExitCodes.Success;
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }
    }

    private static int RunSmoke(string? project, string verbosity, string format, bool noAnsi,
        string runtime, string baseVersion, bool dryRun)
    {
        if (InvalidGlobalsExit(verbosity, format) is int exit) return exit;

        format = format.Trim().ToLowerInvariant();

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

        if (string.IsNullOrWhiteSpace(ctx.CsprojPath))
        {
            Console.Error.WriteLine($"Error: No .csproj found under {ctx.RepoRoot}.");
            return ExitCodes.Error;
        }

        string updateVersion = BumpPatch(baseVersion.Trim());
        string publishDir = VelopackFlow.PublishDirFor(ctx.RepoRoot, "net10.0-windows10.0.19041.0", runtime);
        string releases = Path.Combine(ctx.RepoRoot, "Releases");
        string releasesLocal = Path.Combine(ctx.RepoRoot, "ReleasesLocal");
        string mainExe = ctx.AppId + ".exe";
        string iconPath = Path.Combine(ctx.RepoRoot, "Assets", "app.ico");
        string? iconArg = File.Exists(iconPath) ? iconPath : null;

        var steps = new List<string>
        {
            "dotnet " + string.Join(" ", VelopackFlow.PublishArgs(ctx.CsprojPath, runtime, "x64", publishDir)),
            "vpk " + string.Join(" ", VelopackFlow.VpkPackArgs(
                ctx.AppId, baseVersion.Trim(), publishDir, releases, "stable", runtime, mainExe,
                ctx.AppId, "Fettah", iconArg, null)),
            "dotnet " + string.Join(" ", VelopackFlow.PublishArgsWithVersion(
                ctx.CsprojPath, runtime, "x64", publishDir, updateVersion)),
            "vpk " + string.Join(" ", VelopackFlow.VpkPackArgs(
                ctx.AppId, updateVersion, publishDir, releasesLocal, "stable", runtime, mainExe,
                ctx.AppId, "Fettah", iconArg, null)),
        };

        if (dryRun)
        {
            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "smoke",
                    dryRun = true,
                    steps,
                });
                return ExitCodes.Success;
            }

            Console.WriteLine("[dry-run] local smoke test would run:");
            foreach (string s in steps)
            {
                Console.WriteLine("  " + s);
            }

            Console.WriteLine($"Then install .\\Releases\\setup.exe and point the app feed at .\\ReleasesLocal\\.");
            return ExitCodes.Success;
        }

        IProcessRunner runner = new ProcessRunner();
        try
        {
            EnsureTool(runner, "vpk", "Install it: dotnet tool install --global vpk");
            Console.WriteLine($"==> publish {baseVersion.Trim()} + vpk pack (Releases/)");
            RunTool(runner, "dotnet", VelopackFlow.PublishArgs(ctx.CsprojPath, runtime, "x64", publishDir),
                ctx.RepoRoot, TimeSpan.FromMinutes(20), "dotnet publish");
            RunTool(runner, "vpk", VelopackFlow.VpkPackArgs(
                ctx.AppId, baseVersion.Trim(), publishDir, releases, "stable", runtime, mainExe,
                ctx.AppId, "Fettah", iconArg, null), null, TimeSpan.FromMinutes(20), "vpk pack");
            Console.WriteLine($"==> publish {updateVersion} + vpk pack (ReleasesLocal/)");
            RunTool(runner, "dotnet", VelopackFlow.PublishArgsWithVersion(
                ctx.CsprojPath, runtime, "x64", publishDir, updateVersion),
                ctx.RepoRoot, TimeSpan.FromMinutes(20), "dotnet publish (update)");
            RunTool(runner, "vpk", VelopackFlow.VpkPackArgs(
                ctx.AppId, updateVersion, publishDir, releasesLocal, "stable", runtime, mainExe,
                ctx.AppId, "Fettah", iconArg, null), null, TimeSpan.FromMinutes(20), "vpk pack (update)");
            Console.WriteLine("Local smoke-test complete.");
            Console.WriteLine("  Install:  .\\Releases\\setup.exe");
            Console.WriteLine("  Update:   .\\ReleasesLocal\\  (point the app feed here for a local update demo)");
            return ExitCodes.Success;
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }
    }

    private static string BumpPatch(string version)
    {
        string plain = version.Split('-', 2)[0];
        string[] parts = plain.Split('.');
        if (parts.Length >= 3 && int.TryParse(parts[2], out int patch))
        {
            parts[2] = (patch + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return string.Join(".", parts);
        }

        return plain + ".1";
    }
}
