# `deco` packaging and installation

## Distribution status

The Windows 11 x64 installer is published in the
[v0.9.0 GitHub release](https://github.com/Fettah010/deco/releases/tag/v0.9.0).
The WinGet package is **not yet upstream-published**; local manifests under
`packaging/winget/` target `0.9.0` and match the release SHA-256. Initial
upstream PR
[microsoft/winget-pkgs#498759](https://github.com/microsoft/winget-pkgs/pull/498759)
(submitted for v0.7.0, where Sandbox validation, install, and upgrade passed)
is awaiting review. The pre-submission package-ID lookup returned no match,
so ID correlation and ID-based uninstall remain unverified.
NuGet publication remains deferred. Files under `packaging/winget/` are
the local manifest set; public availability still depends on upstream
acceptance and discovery in the default source.

The current PowerShell installer is for maintainers installing from a source
checkout. It builds `deco.exe` locally, so it is not the eventual
no-checkout/no-SDK consumer installer. The public distribution design and
verification gates are in the
[distribution plan](../docs/DISTRIBUTION-AND-INSTALLATION-PLAN.md).

## Build the Windows setup executable

The repository includes an Inno Setup 6 installer definition. Inno Setup is
free; install its compiler, then run this from the repository root:

```powershell
.\packaging\build-installer.ps1
```

The script builds the solution, runs all tests, publishes a self-contained
`win-x64` executable, includes the `.playwright` browser-driver files, and
compiles `artifacts\deco-<version>-win-x64-setup.exe` with a matching SHA-256
sidecar. It refuses to overwrite an existing artifact unless `-Force` is
supplied.

The setup wizard installs for the current user without elevation, lets the
user choose an install folder, offers a checked-by-default PATH option, and
offers optional PowerShell completions. Browser drivers are included because
they are required for browser workflows. The uninstaller removes the installed
files and the PATH/profile integrations managed by the installer; it does not
remove project data outside the install folder.

Local builds are unsigned. The published v0.9.0 installer is also unsigned;
the release includes a SHA-256 sidecar (and GitHub Artifact Attestation),
which verifies integrity/provenance but does not Authenticode-sign the
binary. Clean-machine install, first-use, and uninstall checks were verified
on Windows 11 Enterprise 24H2, build 26100 (baseline established at v0.7.0).

An Inno Setup installation supports a CLI update flow:

```powershell
deco update
deco update --check
```

`deco update` checks for a newer stable release and, for a recognized Inno
Setup install, offers to download and apply it after confirmation. v0.6.0
users must run `deco update --install` once to upgrade because their existing
binary has the previous check-only behavior. The updater fetches
the version-matched setup and SHA-256 asset, verifies the installer, then
starts the normal cancelable setup wizard after the running CLI exits.
`--check` remains read-only, `--yes` skips confirmation, and `--install` is
retained for compatibility. There are no automatic checks or forced updates.
The updater does not apply to source, WinGet, or NuGet installations. The
checksum detects corruption; it does not authenticate the currently unsigned
publisher.

## Install from a source checkout

Requirements:

- Windows 11 x64, version 24H2 (build 26100) or later, limited to releases
  currently supported for .NET 11. See Microsoft's
  [Windows support matrix](https://learn.microsoft.com/en-us/dotnet/core/install/windows).
- .NET 11 SDK to publish the CLI and .NET 11 runtime to run the
  framework-dependent executable.
- A successful solution build, including the Playwright driver files.

From the repository root:

```powershell
packaging\install.ps1
```

The script publishes the current checkout, installs `deco.exe` and its
`.playwright` driver directory to `%LOCALAPPDATA%\Programs\deco`, adds that
directory to the current user's PATH, and wires PowerShell completions into
`$PROFILE`. It does not require elevation. Open a new terminal after
installation.

To uninstall this source installation:

```powershell
packaging\install.ps1 -Uninstall
```

The installer removes its own installation directory, user PATH entry, and
completion marker. Keep project files, Store assets, and browser profiles
outside the install directory.

## Developer loop

```powershell
dotnet build DevCli.slnx -c Release
dotnet test DevCli.slnx -c Release
```

The build produces `src\DevCli\bin\Release\net11.0\deco.exe`; browser
workflows also need the adjacent `.playwright` driver tree. A development
alias or shim should target this build output rather than a packaged release.

## Other distribution channels

- **WinGet:** primary Windows install/update route, backed by self-contained,
  versioned Inno Setup installers from GitHub Releases. Users will install,
  update, and remove the package with WinGet after the community manifest is
  accepted.
- **Direct download:** the v0.9.0 Inno Setup installer and SHA-256 sidecar are
  available from the GitHub release linked above.
- **NuGet global tool:** optional channel for .NET developers after package
  contents, runtime requirements, and browser-driver behavior are validated.

Do not use the draft manifests or the old `0.1.0` examples as current install
instructions. The project already has `PackAsTool` metadata and WinGet
manifest scaffolding, but neither proves that a public package is ready.

## Shell completions

For a manual PowerShell setup:

```powershell
deco completions --shell powershell >> $PROFILE
```

The installer manages a marked completion block so repeated source
installations do not duplicate it. Bash and zsh completion output is also
available through `deco completions --shell bash` and
`deco completions --shell zsh`.
