using DevCli.Commands;

namespace DevCli.Commands.Tests;

public sealed class DoctorChecksTests : IDisposable
{
    private readonly string _tmp;

    public DoctorChecksTests()
    {
        _tmp = Path.Combine(Path.GetTempPath(), "deco-doctor-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tmp);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tmp, recursive: true);
        }
        catch
        {
        }
    }

    private sealed class FakeProc : Core.IProcessRunner
    {
        private readonly Func<string, string, Core.ProcessResult> _respond;

        public FakeProc(Func<string, string, Core.ProcessResult> respond) => _respond = respond;

        public Task<Core.ProcessResult> RunAsync(string exe, IReadOnlyList<string> args, string? workingDirectory = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default, IReadOnlyDictionary<string, string>? env = null)
        {
            return Task.FromResult(_respond(exe, string.Join(" ", args)));
        }
    }

    private sealed class CancelingProc : Core.IProcessRunner
    {
        public Task<Core.ProcessResult> RunAsync(
            string exe,
            IReadOnlyList<string> args,
            string? workingDirectory = null,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default,
            IReadOnlyDictionary<string, string>? env = null) =>
            Task.FromCanceled<Core.ProcessResult>(cancellationToken);
    }

    private static Core.ProcessResult Ok(string stdout) =>
        new(0, stdout, string.Empty, TimeSpan.FromMilliseconds(5));

    private static Core.ProcessResult Fail(string stderr) =>
        new(1, string.Empty, stderr, TimeSpan.FromMilliseconds(5));

    private Core.ProjectContext Ctx(
        bool manifest = true, string[]? locales = null, string? vmName = null, string appId = "SampleApp") =>
        new(
            _tmp, appId, null, null, null, null, manifest,
            locales ?? ["en-US"],
            Path.Combine(_tmp, "Msix"), Path.Combine(_tmp, "Store"), Path.Combine(_tmp, "Listing"),
            vmName, null);

    private static Dictionary<string, string?> EnvOf(params (string K, string? V)[] pairs) =>
        pairs.ToDictionary(p => p.K, p => p.V);

    [Fact]
    public async Task DotnetSdk_PassFailError()
    {
        var ok = new FakeProc((exe, args) => Ok("10.0.100 [C:\\dotnet]\n8.0.400 [C:\\dotnet]\n"));
        Assert.Equal("pass", (await DoctorChecks.DotnetSdkAsync(ok)).Status);

        var ok11 = new FakeProc((exe, args) => Ok("11.0.100 [C:\\dotnet]\n"));
        Assert.Equal("pass", (await DoctorChecks.DotnetSdkAsync(ok11)).Status);

        var missing = new FakeProc((exe, args) => Ok("8.0.400 [C:\\dotnet]\n"));
        var miss = await DoctorChecks.DotnetSdkAsync(missing);
        Assert.Equal("fail", miss.Status);
        Assert.Contains("winget", miss.Fix, StringComparison.OrdinalIgnoreCase);

        var dead = new FakeProc((exe, args) => throw new InvalidOperationException("nope"));
        Assert.Equal("fail", (await DoctorChecks.DotnetSdkAsync(dead)).Status);
    }

    [Fact]
    public async Task DotnetRuntime_PassFail()
    {
        var ok = new FakeProc((exe, args) => Ok("Microsoft.NETCore.App 10.0.0 [C:\\dotnet]\n"));
        Assert.Equal("pass", (await DoctorChecks.DotnetRuntimeAsync(ok)).Status);

        var ok11 = new FakeProc((exe, args) => Ok("Microsoft.NETCore.App 11.0.0 [C:\\dotnet]\n"));
        Assert.Equal("pass", (await DoctorChecks.DotnetRuntimeAsync(ok11)).Status);

        var missing = new FakeProc((exe, args) => Ok("Microsoft.NETCore.App 8.0.0 [C:\\dotnet]\n"));
        Assert.Equal("fail", (await DoctorChecks.DotnetRuntimeAsync(missing)).Status);
    }

    [Fact]
    public async Task MsstoreCli_FoundAndMissing()
    {
        File.WriteAllText(Path.Combine(_tmp, "MSStore.exe"), "x");
        var ok = new FakeProc((exe, args) => Ok("0.4.3"));
        var found = await DoctorChecks.MsstoreCliAsync(ok, [_tmp]);
        Assert.Equal("pass", found.Status);
        Assert.Contains("MSStore.exe", found.Detail, StringComparison.OrdinalIgnoreCase);

        var missing = await DoctorChecks.MsstoreCliAsync(ok, [Path.Combine(_tmp, "empty")]);
        Assert.Equal("warn", missing.Status);
        Assert.Contains("winget", missing.Fix);
    }

    [Fact]
    public void EntraEnv_PassAndWarn()
    {
        var full = EnvOf(("DECO_STORE_TENANT_ID", "t"), ("DECO_STORE_SELLER_ID", "s"), ("DECO_STORE_CLIENT_ID", "c"), ("DECO_STORE_CLIENT_SECRET", "sh"));
        var pass = DoctorChecks.EntraEnv(k => full.TryGetValue(k, out string? v) ? v : null);
        Assert.Equal("pass", pass.Status);

        var none = DoctorChecks.EntraEnv(k => null);
        Assert.Equal("warn", none.Status);
        Assert.Contains("TenantId", none.Detail);
        Assert.Contains("DECO_STORE_TENANT_ID", none.Fix);
    }

    [Fact]
    public void Manifest_FoundAndMissing()
    {
        var found = DoctorChecks.Manifest(Ctx(manifest: true, locales: ["en-US", "de-DE"], vmName: "Lab"));
        Assert.Equal("pass", found.Status);
        Assert.Contains("en-US, de-DE", found.Detail);

        var missing = DoctorChecks.Manifest(Ctx(manifest: false));
        Assert.Equal("warn", missing.Status);
        Assert.Contains("deco init", missing.Fix);
    }

    [Fact]
    public void CaptureVm_LegacyWarnsPinnedPasses()
    {
        var legacy = DoctorChecks.CaptureVm(Ctx(vmName: null), string.Empty, string.Empty);
        Assert.Equal("warn", legacy.Status);
        Assert.Contains("Formixa-Capture", legacy.Detail);

        var pinned = DoctorChecks.CaptureVm(Ctx(vmName: "Lab"), string.Empty, string.Empty);
        Assert.Equal("pass", pinned.Status);

        var flagged = DoctorChecks.CaptureVm(Ctx(vmName: "Lab"), "Flag", string.Empty);
        Assert.Equal("pass", flagged.Status);
        Assert.Contains("Flag", flagged.Detail);
    }

    [Fact]
    public async Task HyperV_EnabledDisabledUnknown()
    {
        var on = new FakeProc((exe, args) => Ok("Enabled"));
        Assert.Equal("pass", (await DoctorChecks.HyperVAsync(on)).Status);

        var off = new FakeProc((exe, args) => Ok("Disabled"));
        var offCheck = await DoctorChecks.HyperVAsync(off);
        Assert.Equal("warn", offCheck.Status);
        Assert.Contains("vm backend", offCheck.Fix);

        var dead = new FakeProc((exe, args) => throw new InvalidOperationException("denied"));
        Assert.Equal("warn", (await DoctorChecks.HyperVAsync(dead)).Status);

        var elevated = new FakeProc((exe, args) => Fail("Get-WindowsOptionalFeature : The requested operation requires elevation."));
        var elevCheck = await DoctorChecks.HyperVAsync(elevated);
        Assert.Equal("warn", elevCheck.Status);
        Assert.Contains("needs elevation", elevCheck.Detail);
        Assert.DoesNotContain("\n", elevCheck.Detail);
    }

    [Fact]
    public async Task HyperV_FallsBackToRunningHypervisor()
    {
        var runner = new FakeProc((exe, args) => exe == "sc.exe"
            ? Ok("SERVICE_NAME: vmcompute\n        STATE              : 4  RUNNING")
            : Fail("requires elevation"));
        var check = await DoctorChecks.HyperVAsync(runner);
        Assert.Equal("pass", check.Status);
        Assert.Contains("hypervisor active", check.Detail);
    }

    [Fact]
    public async Task Sandbox_FallsBackToInstalledLauncher()
    {
        var runner = new FakeProc((exe, args) => Fail("requires elevation"));
        var found = await DoctorChecks.SandboxAsync(runner, path => true);
        Assert.Equal("pass", found.Status);
        Assert.Contains("installed", found.Detail);

        var missing = await DoctorChecks.SandboxAsync(runner, path => false);
        Assert.Equal("warn", missing.Status);
        Assert.Contains("needs elevation", missing.Detail);
    }

    [Fact]
    public async Task VmExists_SkipPassWarn()
    {
        var runner = new FakeProc((exe, args) => Ok("Lab"));
        Assert.Equal("skip", (await DoctorChecks.VmExistsAsync(
            Ctx(vmName: "Lab"), runner, string.Empty, hyperVOn: false)).Status);
        Assert.Equal("pass", (await DoctorChecks.VmExistsAsync(
            Ctx(vmName: "Lab"), runner, string.Empty, hyperVOn: true)).Status);

        var gone = new FakeProc((exe, args) => Ok(string.Empty));
        var miss = await DoctorChecks.VmExistsAsync(Ctx(vmName: "Lab"), gone, string.Empty, hyperVOn: true);
        Assert.Equal("warn", miss.Status);
        Assert.Contains("vm new", miss.Fix);
    }

    [Fact]
    public void PortalProfile_MissingWarns()
    {
        var check = DoctorChecks.PortalProfile(Ctx(appId: "deco-test-" + Guid.NewGuid().ToString("N")));
        Assert.Equal("warn", check.Status);
        Assert.Contains("portal-auth", check.Fix);
    }

    [Fact]
    public void PortalProfile_PresentPasses()
    {
        string appId = "deco-test-" + Guid.NewGuid().ToString("N");
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), appId, "portal-profile");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Cookies"), "x");
        try
        {
            var check = DoctorChecks.PortalProfile(Ctx(appId: appId));
            Assert.Equal("pass", check.Status);
        }
        finally
        {
            try
            {
                Directory.Delete(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), appId), recursive: true);
            }
            catch
            {
            }
        }
    }

    [Fact]
    public void PortalProfile_PassesWhenApiAuthCachePresent()
    {
        string appId = "deco-test-" + Guid.NewGuid().ToString("N");
        string cachePath = Core.CliPaths.DefaultPartnerAuthCachePath(appId);
        Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
        File.WriteAllBytes(cachePath, [1, 2, 3]);
        try
        {
            var check = DoctorChecks.PortalProfile(Ctx(appId: appId));
            Assert.Equal("pass", check.Status);
            Assert.Contains("DPAPI API", check.Detail);
        }
        finally
        {
            try
            {
                Directory.Delete(Path.GetDirectoryName(cachePath)!, recursive: true);
            }
            catch
            {
            }
        }
    }

    [Fact]
    public async Task RunAll_HasTenChecksElevenWhenFull()
    {
        var runner = new FakeProc((exe, args) => Ok(string.Empty));
        var slim = await DoctorChecks.RunAllAsync(
            Ctx(manifest: false), runner, string.Empty, string.Empty, full: false, k => null, () => []);
        Assert.Equal(10, slim.Count);
        Assert.Equal(slim.Count, slim.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(slim, c => Assert.Contains(c.Status, new[] { "pass", "warn", "fail", "skip" }));

        var full = await DoctorChecks.RunAllAsync(
            Ctx(manifest: false), runner, string.Empty, string.Empty, full: true, k => null, () => [],
            loginProbe: _ => Task.FromResult(new DoctorChecks.Check("portal-login", "pass", "stub", string.Empty)));
        Assert.Equal(11, full.Count);
        Assert.Contains(full, c => c.Id == "portal-login");
    }

    [Fact]
    public async Task RunAll_BasicWorkflowDoesNotProbeOptionalTools()
    {
        var runner = new FakeProc((_, _) => throw new InvalidOperationException("unexpected process probe"));

        List<DoctorChecks.Check> checks = await DoctorChecks.RunAllAsync(
            Ctx(manifest: false), runner, string.Empty, string.Empty, full: false,
            workflow: "basic");

        Assert.Collection(checks, check =>
        {
            Assert.Equal("manifest", check.Id);
            Assert.Equal(DoctorChecks.Warn, check.Status);
        });
    }

    [Fact]
    public async Task RunAll_WorkflowSelectsOnlyRelevantPrerequisites()
    {
        var runner = new FakeProc((exe, args) => exe == "dotnet"
            ? Ok("10.0.100 [C:\\dotnet]\n")
            : throw new InvalidOperationException("unexpected process probe"));

        List<DoctorChecks.Check> checks = await DoctorChecks.RunAllAsync(
            Ctx(), runner, string.Empty, string.Empty, full: false,
            workflow: "build");

        Assert.Equal(["manifest", "dotnet-sdk", "dotnet-runtime"], checks.Select(check => check.Id));
    }

    [Fact]
    public async Task RunAll_MissingRequiredWorkflowToolsFailButBasicDoesNotProbeThem()
    {
        var runner = new FakeProc((_, _) => Ok(string.Empty));

        List<DoctorChecks.Check> checks = await DoctorChecks.RunAllAsync(
            Ctx(), runner, string.Empty, string.Empty, full: false,
            pathDirs: () => [], envLookup: _ => null, workflow: "store-api");

        Assert.Equal(DoctorChecks.Fail, checks.Single(check => check.Id == "msstore-cli").Status);
        Assert.Equal(DoctorChecks.Fail, checks.Single(check => check.Id == "entra-env").Status);
    }

    [Fact]
    public async Task RunAll_RejectsUnknownWorkflow()
    {
        var runner = new FakeProc((_, _) => Ok(string.Empty));

        var ex = await Assert.ThrowsAsync<Core.DecoException>(() => DoctorChecks.RunAllAsync(
            Ctx(), runner, string.Empty, string.Empty, full: false, workflow: "unknown"));

        Assert.Equal("doctor-workflow", ex.Reason);
    }

    [Fact]
    public async Task PortalLogin_UsesInjectedProbe()
    {
        DoctorChecks.Check check = await DoctorChecks.PortalLoginAsync(
            _ => Task.FromResult((true, "cloak")));

        Assert.Equal(DoctorChecks.Pass, check.Status);
        Assert.Equal("engine cloak.", check.Detail);
    }

    [Fact]
    public async Task PortalLogin_ReportsProbeFailure()
    {
        DoctorChecks.Check check = await DoctorChecks.PortalLoginAsync(
            _ => Task.FromException<(bool, string)>(new InvalidOperationException("probe unavailable")));

        Assert.Equal(DoctorChecks.Warn, check.Status);
        Assert.Contains("probe unavailable", check.Detail);
    }

    [Fact]
    public async Task PortalLogin_PropagatesCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DoctorChecks.PortalLoginAsync(
                token => Task.FromCanceled<(bool, string)>(token), cts.Token));
    }

    [Fact]
    public async Task RunAll_PropagatesProcessCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DoctorChecks.RunAllAsync(
                Ctx(), new CancelingProc(), string.Empty, string.Empty, full: false,
                cancellationToken: cts.Token));
    }
}
