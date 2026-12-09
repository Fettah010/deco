using DevCli.Core;

namespace DevCli.Infrastructure;

public interface IAttestationVerifier
{
    Task<AttestationVerifier.Result> VerifyAsync(
        string artifactPath,
        string repoSlug,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Verifies GitHub Artifact Attestations (Sigstore build provenance) for a
/// downloaded release binary using the <c>gh</c> CLI when available.
/// </summary>
public sealed class AttestationVerifier : IAttestationVerifier
{
    public sealed record Result(bool Verified, bool Skipped, string Detail);

    private readonly IProcessRunner _runner;
    private readonly string[] _pathDirs;

    public AttestationVerifier(IProcessRunner? runner = null, string[]? pathDirs = null)
    {
        _runner = runner ?? new ProcessRunner();
        _pathDirs = pathDirs ?? (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator);
    }

    public static List<string> BuildGhVerifyArgs(string artifactPath, string repoSlug) =>
        ["attestation", "verify", artifactPath, "--repo", repoSlug];

    public async Task<Result> VerifyAsync(
        string artifactPath,
        string repoSlug,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(artifactPath) || !File.Exists(artifactPath))
        {
            return new Result(false, false, $"Artifact not found: {artifactPath}");
        }

        string? gh = FindGh(_pathDirs);
        if (gh is null)
        {
            return new Result(false, true, "gh CLI not installed; skipping artifact attestation verification.");
        }

        ProcessResult r = await _runner.RunAsync(
            gh,
            BuildGhVerifyArgs(artifactPath, repoSlug),
            timeout: TimeSpan.FromMinutes(2),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (r.ExitCode == 0)
        {
            return new Result(true, false, $"Attestation verified for {Path.GetFileName(artifactPath)} ({repoSlug}).");
        }

        string msg = (r.StdErr + "\n" + r.StdOut).Trim();
        return new Result(false, false, string.IsNullOrWhiteSpace(msg)
            ? $"gh attestation verify failed (exit {r.ExitCode})."
            : msg);
    }

    internal static string? FindGh(string[] pathDirs)
    {
        foreach (string dir in pathDirs)
        {
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }

            string candidate = Path.Combine(dir.Trim(), OperatingSystem.IsWindows() ? "gh.exe" : "gh");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
