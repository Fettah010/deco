# Distribution, Installation, Updates, and UX Plan

- **Prepared:** 2026-12-06
- **Status (reviewed 2026-12-07):** the final v0.7.0 candidate passed install,
  first-use, and uninstall smoke checks on Windows 11 Enterprise 24H2/build
  26100, the declared minimum, and was published at v0.7.0. The v0.7.0 plan
  reports a completed post-publication update that installed and launched
  v0.7.0; `CHANGELOG.md` says the harness did not record the final installed
  version. Reconcile this evidence before treating the updater gate as settled.
  Local WinGet manifest validation, install, and upgrade are reported as
  passed; ID correlation and upstream acceptance remain pending.
- **Product:** `deco` (DevEcosystem Commander), Windows CLI, source version `0.7.0`

## Executive recommendation

Make **WinGet the primary end-user installation and update channel**, backed by
versioned GitHub Releases. Publish a **self-contained Windows x64 Inno Setup
executable** so installation does not require a Git checkout, the .NET SDK, or
a preinstalled .NET runtime. Preserve the existing PowerShell installer for
maintainers installing from source. Keep a NuGet global tool as an optional
channel for .NET developers after its package contents and runtime requirements
are proven.

Keep package managers authoritative for their installations:
`winget upgrade` for WinGet installs and `dotnet tool update` for global-tool
installs. Direct Inno Setup installs get an explicit `deco update` flow: the command
checks for a stable update and offers to install after confirmation; `--check`
is read-only. The normal setup wizard remains cancelable. There are no
automatic checks and source, WinGet, and NuGet installations are not updated
by this command. A release must include the Playwright driver files required
by browser workflows; a lone `deco.exe` is not a complete payload.

The v0.7.0 direct installer is the latest published release. The exact
published asset passed install, first-use, PATH-preservation, and uninstall
checks on Windows 11 Enterprise 24H2/build 26100, the declared minimum. The
v0.7.0 WinGet manifests match the published asset; local validation and
install/upgrade are reported as passed. The v0.7.0 plan records a completed
v0.6.1-to-v0.7.0 update that installed and launched v0.7.0, while
`CHANGELOG.md` says the harness did not record the final version; reconcile
this evidence before treating the updater gate as settled. The pre-submission
package-ID lookup returned no match, so ID correlation and ID-based uninstall
remain unverified. Upstream PR
[microsoft/winget-pkgs#498759](https://github.com/microsoft/winget-pkgs/pull/498759)
is open and requires review as of 2026-12-07; WinGet is not publicly available
until its manifest is accepted and discoverable in the default source.

## 0. Distribution contract

These are the implementation defaults derived from the repository and the
research. Phase 1 may revisit the artifact format only if clean-machine tests,
dependency compatibility, or measured size make it unsuitable.

- **Product identity:** package ID `DevEcosystem.Deco`, command `deco`,
  canonical repository `Fettah010/deco`.
- **Platform:** Windows 11 desktop x64, version 24H2 (build 26100) or later,
  limited to releases currently listed for .NET 10 by Microsoft; supported
  releases must be rechecked against the [current support
  matrix](https://learn.microsoft.com/en-us/dotnet/core/install/windows).
  Windows 10 and other architectures are outside the v0.7.0 support contract.
- **Install scope:** current user, no elevation for installation or basic CLI
  use. Hyper-V, Sandbox, and other feature-specific elevation stays separate.
- **Primary channel:** stable WinGet Community Repository package, updated by
  submitting a manifest for each stable release.
- **Canonical artifacts and fallback:** immutable, versioned GitHub Release
  assets; a self-contained Inno Setup EXE provides direct installation where
  WinGet is unavailable.
- **Initial payload:** self-contained `win-x64` application and required
  `.playwright` files, wrapped in a per-user Inno Setup wizard. The wizard
  offers install-folder selection, PATH integration, and optional PowerShell
  completions.
- **Update policy:** WinGet and NuGet users update through their package
  managers. Direct Inno Setup users run `deco update` to check and confirm an
  installer handoff; `deco update --check` remains read-only. Downloads are
  SHA-256 verified and the setup never replaces the running executable. No
  background checks or forced updates.
- **Optional channel:** NuGet global tool remains secondary for .NET users and
  is not considered public until package and runtime requirements pass
  clean-user tests.
- **Release policy:** SemVer tags and synchronized project versions; stable
  builds only in the default WinGet source. Prereleases remain GitHub-only.

## Goals and non-goals

### Goals

- A new Windows user can install without cloning the repository or installing
  developer tooling.
- Installation and upgrades are per-user by default and do not require
  elevation.
- The package manager can identify, upgrade, and uninstall the package
  predictably.
- Direct-installer users can initiate updates themselves without automatic
  checks, silent replacement, or changes to other installation channels.
- Releases are reproducible, versioned, checksummed, and smoke-tested on a
  clean Windows machine.
- First-run guidance clearly separates install requirements from optional
  workflow prerequisites such as Store credentials, Hyper-V, Windows Sandbox,
  Edge, and the Microsoft Store Developer CLI.
- Maintain a direct-download fallback for machines without WinGet.

### Non-goals for the first distribution milestone

- Supporting Linux or macOS; the product is explicitly Windows-oriented.
- Shipping every optional Windows capability as part of the installer.
- Adding a background updater, update service, or telemetry.
- Enabling machine-wide installation or requiring administrator access.
- Publishing x86 or ARM64 builds before the full dependency and browser stack
  is validated for those architectures.

## Current-state assessment

| Area | Current state | Consequence |
|---|---|---|
| Application | `net10.0`, `AssemblyName=deco`, version `0.7.0`; Windows workflows and Playwright integrations. | Windows x64 only; the OS support statement follows Microsoft's current .NET 10 matrix. |
| Local installer | `packaging/install.ps1` publishes from the repository, checks the .NET 10 runtime, then copies the executable and `.playwright` driver tree into `%LOCALAPPDATA%\Programs\deco`. | It is a maintainer/source-checkout installer, not yet a consumer installer; publishing also requires an SDK, which the current preflight does not state. |
| WinGet | The three manifests under `packaging/winget/` target v0.7.0 and match the published installer URL and SHA-256. | Validation, local install, and upgrade are reported as passed; PR #498759 is open and requires review as of 2026-12-07; package-ID correlation, ID-based uninstall, and acceptance remain pending. |
| NuGet tool | `PackAsTool=true`, `ToolCommandName=deco`, and package ID `DevEcosystem.Deco` are set. | Packaging support exists, but public publication and clean-machine install/update tests are not evidenced. |
| CI/release | Least-privilege Windows workflows stage a tag-built candidate and separately promote the same validated artifact. | v0.7.0 was published from the exact successful tag-push candidate run. |
| Docs | README and `packaging/README.md` document the direct v0.7.0 installer; WinGet and NuGet remain unpublished. | Install/first-use/uninstall pass on the declared Windows 11 minimum; the updater result needs evidence reconciliation; WinGet validation/install/upgrade are reported as passed, while ID correlation and upstream acceptance remain pending. |
| Browser payload | The installer explicitly copies `src/DevCli/bin/Release/net10.0/.playwright`. Portal flows also rely on the installed Edge channel. | Release packaging must preserve the driver directory next to `deco.exe`; a ZIP containing only the EXE will break portal flows. |
| Platform floor | Inno Setup and the v0.7.0 WinGet manifest use minimum Windows build 26100. | This maps to Windows 11 24H2; the exact build-26100 Sandbox install/uninstall check passed. |

The distribution identifier to standardize is **`DevEcosystem.Deco`**. The
canonical repository and release host are `Fettah010/deco`; do not copy the
stale `DevEcosystem/DevCli` URL. The current version must come from the
repository's synchronized version fields and tag, not from the old manifests.

## Channel comparison

| Channel | Strengths | Tradeoffs | Recommendation |
|---|---|---|---|
| **WinGet Community Repository** | Familiar Windows install, upgrade, and uninstall commands; version discovery; package metadata and hashes reviewed through the public manifest process. | WinGet/App Installer must be available; every release needs a valid manifest update and accepted repository submission. It does not silently update every package by default. | **Primary** for ordinary Windows users. |
| **Inno Setup EXE** | Familiar wizard, per-user install without elevation, install-folder choice, PATH and shell-completion options, and a standard uninstaller. The same setup supports direct download and WinGet silent mode. | Unsigned builds may trigger SmartScreen; direct CLI updates require a published setup and matching checksum asset. | **Selected** direct-download installer and WinGet payload. |
| **Source-checkout PowerShell installer** | Keeps the maintainer build-from-source workflow available. | Requires Git/source, the .NET SDK/runtime, and careful handling of user integrations. | **Maintainers only**, not a public release channel. |
| **NuGet global tool** | Natural install/update model for .NET developers; package ID and command name are already configured. | A framework-dependent tool needs a compatible .NET runtime; requires NuGet publishing and package validation. Not the simplest route for general Windows users. | **Secondary** channel after release validation. |
| **MSIX** | Native Windows package identity and managed install/uninstall. | Requires signing/trust setup and is less natural for PATH-integrated CLI use; adds package-specific constraints. | Not selected for the initial CLI installer. |
| **CLI-initiated direct-installer update** | Lets direct-download users check and update without a package manager; explicit confirmation and standard cancelable setup. | Applies only to a matching Inno Setup install; GitHub release must publish both the setup and checksum; checksum is integrity, not publisher authentication. | **Implemented as an optional fallback**; never replaces WinGet or NuGet updates. |

Use WinGet's Inno installer type and silent switches for the same setup
executable used by direct downloads. Validate that PATH integration, silent
upgrade, and uninstall behave as intended before submitting the manifest.

## Recommended user experience

### Primary: WinGet

Once the package is accepted into the community source, document:

```powershell
winget install --id DevEcosystem.Deco --exact
deco --version
deco doctor
```

Updates and removal should use the same package identity:

```powershell
winget upgrade --id DevEcosystem.Deco --exact
winget uninstall --id DevEcosystem.Deco --exact
```

State clearly that users initiate upgrades with WinGet (or their configured
WinGet update policy); do not imply that installing the package enables
automatic background updates.

### Fallback: direct release download

Offer the versioned Inno Setup executable and its SHA-256 checksum from the
canonical GitHub Release. Users download and run the setup wizard; the wizard
installs per-user, verifies the bundled `deco.exe` through its normal startup
path, and provides a standard uninstaller. Document upgrade and uninstall
commands, checksum verification, and the unsigned-build warning until
publisher signing is available. Preserve the source-checkout installer for
maintainers; end users must not need a repository clone or SDK. For a matching
Inno Setup installation, users may also run:

```powershell
deco update
deco update --check
```

The first command checks for a newer stable release and offers to download
and apply it on supported Inno Setup installs after explicit confirmation.
`--check` only reports availability. The updater is not available for source,
WinGet, or NuGet installations.

### Optional: NuGet global tool

If publishing `DevEcosystem.Deco` to nuget.org:

```powershell
dotnet tool install --global DevEcosystem.Deco
dotnet tool update --global DevEcosystem.Deco
dotnet tool uninstall --global DevEcosystem.Deco
```

Document the .NET runtime prerequisite for this channel. Do not treat
`PackAsTool=true` as proof that a package is ready: test the packed `.nupkg`,
command shim, transitive dependencies, browser driver layout, upgrade, and
uninstall from a clean user profile. Keep the NuGet channel optional unless
this complete path is at least as reliable as WinGet.

## Artifact and release design

### Initial release target

- Build a **self-contained `win-x64`** package first so users do not need the
  .NET SDK or runtime merely to run the CLI.
- Publish as a single-file app where compatible, but treat the `.playwright`
  driver as a required sidecar directory. Include both in the versioned Inno
  Setup executable.
- Keep Edge, Hyper-V, Windows Sandbox, Store credentials, and the Store
  Developer CLI as separately diagnosed capabilities, not installer
  prerequisites for basic `deco --help`, `deco --version`, or project setup.
- Measure the real installer size and startup time before setting download-size
  expectations. Self-contained deployment is larger and must be rebuilt for
  .NET security servicing updates.
- If the self-contained installer is unacceptably large, compare a
  framework-dependent build plus a documented .NET 10 runtime dependency.
  Choose based on clean-machine onboarding, not build size alone.
- Do not enable trimming, Native AOT, or ReadyToRun by default without
  published-artifact tests across reflection, System.CommandLine, Spectre,
  Playwright, and all current command surfaces. ReadyToRun can increase
  artifact size; optimize only if measured startup data justifies it.

### Versioned release assets

Each stable tag should produce:

- `deco-vX.Y.Z-win-x64-setup.exe` with `deco.exe`, `.playwright`, and the
  license page.
- `SHA256SUMS.txt` (or equivalent per-asset checksum).
- Release notes with added/changed behavior, prerequisites, upgrade notes,
  known limitations, and the exact installation/update commands.
- A generated SBOM and build provenance/attestation where the selected GitHub
  Actions capabilities support them.
- An optional Authenticode signature when publisher identity and certificate
  management are ready. Checksums detect corruption but do not by themselves
  authenticate the publisher if both the installer and checksum are replaced.

Use the existing version-bump machinery to synchronize `Version`,
`AssemblyVersion`, `FileVersion`, `InformationalVersion`, tag, artifact names,
and package manifests. Never edit or repurpose the old `0.1.0` manifest
version for a different build.

### CI and publication

Create a tag-triggered Windows release workflow that:

1. Checks out the tagged source and installs the supported .NET 10 SDK.
2. Runs `dotnet build DevCli.slnx -c Release` and
   `dotnet test DevCli.slnx -c Release`.
3. Publishes the self-contained x64 payload into a clean staging directory and
   compiles the Inno Setup executable.
4. Verifies the driver files, expected executable, version agreement, and
   absence of secrets or developer-machine paths.
5. Produces the setup executable and checksum, then runs smoke checks against
   the installed output—not only `bin` output.
6. Creates a GitHub Release from that exact tag and uploads immutable,
   versioned assets.
7. Updates the WinGet manifest to the new version and checksum and opens a
   contribution PR to `microsoft/winget-pkgs`; do not silently publish
   unreviewed metadata or require a broad personal access token in CI.

Keep stable releases and prereleases distinct. Submit only stable versions to
the default WinGet source unless a separate preview channel is deliberately
designed.

## Phased implementation plan

| Phase | Work | Exit criteria |
|---|---|---|
| **0. Distribution contract** | Record the package identity, canonical repository, initial OS/RID/install scope, channel roles, update model, and self-contained x64 candidate. Reconcile the README, roadmap, and packaging guide. | **Complete:** defaults and current-vs-public install status are documented; Inno Setup is selected for the direct installer and WinGet payload. |
| **1. Package proof of concept** | Publish `win-x64` self-contained output; include `.playwright`; build and measure the Inno Setup EXE; verify wizard tasks and silent install/uninstall in a disposable Windows VM. Compare framework-dependent runtime prerequisite only if needed. | On clean Windows editions currently supported by .NET 10, basic commands work without an SDK/runtime; browser driver resolves; install/uninstall leaves user data intact. |
| **2. Release automation** | Add a Windows GitHub Actions workflow for build, tests, artifact staging, smoke checks, checksums, release notes, and GitHub Release upload. Pin actions and grant only required permissions. | A test tag yields the same installer and payload; package version equals the tag; smoke checks operate on the setup executable. |
| **3. WinGet publication** | Replace stale `0.1.0` manifests, use the Inno installer type and silent switches, correct repository URLs, validate with `winget validate`, and submit the package to the community repository. | `winget search DevEcosystem.Deco` finds the accepted package; clean-machine install, upgrade, version selection, and uninstall pass without elevation. |
| **4. Direct-download release UX** | Publish the setup executable and checksum; document upgrade, uninstall, offline, and troubleshooting behavior. Preserve the source installer for maintainers. | **Initial v0.4.0 installer published.** Clean-machine install, upgrade, uninstall, and recovery validation remain. |
| **5. NuGet channel** | Test `dotnet pack`, inspect package contents, publish to a test feed, then decide whether nuget.org publication is worth maintaining. Document the runtime requirement and channel-specific update command. | Clean-user install/update/uninstall works; no undocumented runtime or Playwright payload dependency. |
| **6. First-run UX and support** | Rewrite README install section around WinGet; add fallback, upgrade, uninstall, offline, and troubleshooting steps. Improve `deco doctor` grouping and actionable fix text so required, optional, and command-specific prerequisites are obvious. | A non-maintainer completes install → `deco --version` → `deco doctor` → `deco init` using only public docs; no SDK is requested for the self-contained route. |
| **7. Trust and maintenance** | Add signing if feasible, preserve release checksums/provenance, document support window and security-update cadence, and exercise an emergency rollback. | Release authenticity and recovery steps are documented; a .NET servicing update can be shipped without changing project data or install identity. |

### Phase 1 local package proof

- Built `artifacts\deco-0.4.0-win-x64-setup.exe` with Inno Setup 6.7.3. The
  setup is **86.2 MB**, self-contained, per-user, and includes the 339-file
  `.playwright` driver tree. Its wizard offers folder selection, a checked
  PATH option, and optional PowerShell completions; it includes the project
  license and a matching SHA-256 sidecar.
- Silent install/uninstall in a disposable folder succeeded with integrations
  unchecked. The installed `--version` and `--help` commands passed with
  `dotnet` absent from `PATH` and `DOTNET_ROOT` pointed at an empty directory.
  The test confirmed the driver files were installed, PATH and the existing
  PowerShell profile were unchanged, and unrelated user data survived.
- Separate isolated tests confirmed the optional PATH and PowerShell
  completion integrations are added and removed, and that uninstall preserves
  integrations the installer did not create. A profile-cleanup edge case was
  fixed after a smoke test exposed a hang on a completion-only profile.
- Release solution build: 0 warnings/errors; all 401 tests passed (42 Core,
  283 Commands, 76 Infrastructure). Inno Setup compilation completed without
  warnings.
- Earlier payload measurements: `deco.exe` is 171.6 MB; the equivalent ZIP
  was 130.4 MB. Local first-launch time was 1.79 s and the median of four
  warm launches was 102 ms; these are smoke timings, not a benchmark.
- **Still required before Phase 1 is complete:** test the interactive wizard,
  real browser workflow, and WinGet silent install/upgrade/uninstall on clean
  Windows editions currently supported by .NET 10. The local install cycle is
  not a substitute for those clean-machine gates. The published setup is
  unsigned.
- **Updater follow-up:** v0.6.1 changes `deco update` to offer installation by
  default for supported Inno Setup installs; `--check` is explicitly
  read-only. Checksums are verified before launching the cancelable installer.
  Clean-machine end-to-end update validation remains pending.

Phases 1–4 are the minimum public distribution milestone. NuGet publication,
custom UI installers, extra RIDs, and a background update service remain
optional until real users demonstrate the need. The opt-in CLI update flow
applies only when a newer stable release publishes the expected setup and
checksum assets.

## UX and support requirements

- README begins with the preferred install command and a concise quick-start;
  source-build instructions belong in the contributor section.
- Show install, verify, upgrade, uninstall, and fallback commands together.
- `deco doctor` separates:
  - **Required to run `deco`** (only what the selected deployment mode truly
    needs).
  - **Optional by command** (Store CLI/credentials, Edge/Playwright, Hyper-V,
    Sandbox, WACK, and elevation).
  - **Project setup** (`.devcli.json`, app ID, paths, and capture settings).
- Every failed or warned check gives a concrete next action and states whether
  it affects all commands or only one feature.
- Preserve `--help`, `--version`, stable exit codes, JSON contracts, and
  shell completion behavior across release packaging.
- Installer operations are idempotent and user-scoped. Updates do not remove
  browser profiles, project manifests, release evidence, or user-generated
  files.
- The release must be usable from a path containing spaces and under a
  non-ASCII Windows user profile.
- Do not claim every feature is available after installing the CLI; explicitly
  call out OS edition, virtualization, Edge, network, Store account, and
  credential requirements where relevant.

## Risks and decisions to resolve

1. **Playwright payload and portability:** verify the installer retains the full
   driver tree and that the browser channel is available on supported Windows
   editions. This is the main packaging-specific unknown.
2. **Artifact size:** self-contained deployment removes the runtime
   prerequisite but increases downloads and requires servicing releases.
   Record actual size before deciding whether to publish a framework-dependent
   alternative.
3. **WinGet availability:** WinGet itself supports Windows 10 1809 and later,
   but the v0.7.0 package is restricted to Windows 11 24H2/build 26100 or
   later; App Installer may still be absent or unavailable on managed
   machines. Keep the direct release fallback.
4. **Trust warnings:** an unsigned EXE may still trigger SmartScreen warnings.
   A repository checksum is not an Authenticode signature; be transparent
   until publisher signing is established.
5. **Architecture:** do not list ARM64 just because other packaging code can
   target it. Validate all native/browser dependencies and VM integrations
   first.
6. **Channel drift:** WinGet, GitHub Releases, NuGet, and README metadata must
   derive from one release version. Automate consistency checks.
7. **Migration:** keep current source installation available to maintainers
   while external users move to binaries; avoid deleting the existing path
   until its replacement passes the clean-machine gate.

## Success measures

- A clean supported Windows machine with no repository checkout, .NET SDK, or
  .NET runtime can install the primary package and run `deco --version`,
  `deco --help`, and `deco doctor`.
- Installation and upgrade require no elevation by default.
- WinGet can install, identify, upgrade, and uninstall without orphaned PATH
  entries or lost user data.
- Browser commands have their driver payload; optional integrations report
  actionable missing prerequisites rather than failing mysteriously.
- A release is traceable from tag → tested workflow → checksummed artifact →
  WinGet manifest.
- Public installation docs match the behavior tested on a clean Windows VM.

## Research references

Research checked on 2026-12-05. Product-specific conclusions above are based
on the repository state; platform behavior should be revalidated when
implementing each phase.

- [.NET tools: global, tool-path, and local install/update behavior](https://learn.microsoft.com/en-us/dotnet/core/tools/global-tools)
- [Create and package a .NET tool](https://learn.microsoft.com/en-us/dotnet/core/tools/global-tools-how-to-create)
- [`dotnet tool install`](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-tool-install)
- [`dotnet pack`](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-pack)
- [Single-file deployment](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview)
- [ReadyToRun deployment and size/startup tradeoffs](https://learn.microsoft.com/en-us/dotnet/core/deploying/ready-to-run)
- [WinGet overview and supported Windows versions](https://learn.microsoft.com/en-us/windows/package-manager/winget/)
- [WinGet package manifest creation](https://learn.microsoft.com/en-us/windows/package-manager/package/manifest)
- [WinGet community repository submission and validation](https://learn.microsoft.com/en-us/windows/package-manager/package/repository)
- [WinGet upgrade command](https://learn.microsoft.com/en-us/windows/package-manager/winget/upgrade)
- [Current WinGet installer-manifest schema (1.12.0)](https://github.com/microsoft/winget-cli/blob/master/schemas/JSON/manifests/v1.12.0/manifest.installer.1.12.0.json)
- [Publish packages to NuGet.org](https://learn.microsoft.com/en-us/nuget/nuget-org/publish-a-package)
- [GitHub Actions artifact attestations and build provenance](https://docs.github.com/en/actions/security-for-github-actions/using-artifact-attestations)
