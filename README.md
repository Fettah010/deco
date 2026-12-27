# `deco` — DevEcosystem Commander

> **Build, validate, and stage Windows desktop app releases from one CLI.**

[![Latest release](https://img.shields.io/github/v/release/Fettah010/deco?sort=semver)](https://github.com/Fettah010/deco/releases/latest)
[![License](https://img.shields.io/github/license/Fettah010/deco)](LICENSE)

`deco` brings build and packaging tools, virtual-machine and Windows Sandbox
screenshots, Microsoft Store workflows, WACK validation, and release evidence
under one consistent command line. It can prepare and submit a Store release;
Microsoft remains responsible for certification and publication.

| Supported distribution | Self-contained runtime | Source version | Latest published installer |
|---|---|---|---|
| Windows 11 x64 | .NET 11 included | `0.9.0` | [`v0.9.0`](https://github.com/Fettah010/deco/releases/tag/v0.9.0) |

> **Release status:** v0.9.0 is the current `.NET 11` self-contained release on GitHub Releases.
> WinGet is not yet available from the default source (upstream PR #498759 remains under review).

## What you can do

| Workflow | Commands | Purpose |
|---|---|---|
| Set up a project | `init`, `info`, `doctor` | Create `.devcli.json`, inspect resolved settings, and find environment issues. |
| Build and validate | `build`, `smoke`, `test`, `wack` | Package MSIX or Velopack builds, run checks, and report Windows App Certification Kit results. |
| Capture screenshots | `vm`, `sandbox`, `store shots` | Capture through Hyper-V or Windows Sandbox and prepare Store-ready assets. |
| Prepare Store content | `store listings`, `store pricing`, `store portal-price` | Validate listing content and work with pricing and Partner Center. |
| Submit and monitor | `store inspect`, `store submit`, `store portal`, `store cert-watch`, `store evidence`, `release store` | Inspect remote Store drafts, run staged Store workflows, keep evidence, and monitor certification. |
| Other developer tasks | `update`, `version`, `scaffold`, `github`, `msstore` | Check and apply direct-installer updates, manage versions, generate project assets, and use supporting integrations. |
| Interactive shell & MCP | `ui`, `mcp` | Open a keyboard-first full-screen TUI for every command, or run `deco` as an MCP stdio server for AI agents. |

Run `deco <command> --help` for the complete options and examples.

## Interactive TUI

`deco ui` opens a full-screen terminal UI over the same CLI (it is a
presentation layer, not a second command engine):

```powershell
deco ui                              # dashboard for the discovered project
deco ui --project D:\Code\MyApp      # start with a specific repo
```

- **Ctrl+K** (or `/`) opens the command palette: type a command, see live suggestions
  (then that command's options when you type `--`), and read the risk badge
  before running it.
- **Ctrl+P** switches project, **Ctrl+R** refreshes the current screen,
  **Ctrl+H** opens history, **F1** shows keys, **Ctrl+Q** quits. Sections are
  Dashboard, Projects, Health, Build, VM & Sandbox, Store, Release, History and
  Settings; below 74 columns the nav pane collapses and **1**–**9** switch
  sections.
- Child commands stream stdout/stderr into the output window through
  `--format table --no-ansi`, so JSON or ANSI escapes can never corrupt the
  view. Mutating commands ask first, and cancelling a run is reported as
  **interrupted, not rolled back**.
- Commands that need a browser sign-in, a password prompt, or the terminal
  itself (for example `store price`, `store portal-auth`, `msstore configure`,
  `update`, `mcp`) are refused with a note to run them in your own terminal.
- History and preferences live under `%LocalAppData%\deco\tui`; they are
  bounded, redacted on write, and never contain secrets or command output
  beyond what the log file you explicitly save shows.

`deco ui` refuses to start when stdin or stdout is redirected, so scripts and
CI keep using the regular commands. Bare `deco` is unchanged.

## Requirements

- Windows 11 x64, version 24H2 (build 26100) or later, limited to releases
  currently supported for .NET 11. See Microsoft's
  [Windows support matrix](https://learn.microsoft.com/en-us/dotnet/core/install/windows).
- The direct Windows x64 installer is self-contained and does not require
  .NET. The .NET 11 SDK and runtime are needed only to install from source or
  develop `deco`.
- [Microsoft Store Developer CLI](https://aka.ms/msstore-cli) for Store API
  workflows; it is not required for basic CLI use. Install with
  `winget install "Microsoft Store Developer CLI"`.
- Hyper-V for `deco vm` workflows.
- Windows Sandbox for `deco sandbox` workflows; it is available on supported
  Windows editions with virtualization enabled.

Start with `deco onboard` for the read-only app-to-Store path. `deco doctor`
defaults to project configuration only; choose `--workflow build`,
`store-portal`, `store-api`, `hyperv`, or `sandbox` to check prerequisites for
that task. `--full` is an explicit live portal-login check and requires
`--workflow store-portal` or `--workflow all`.

## Install from GitHub Releases

Download the latest published setup from
[GitHub Releases](https://github.com/Fettah010/deco/releases/latest).
Currently that is [`deco-0.9.0-win-x64-setup.exe`](https://github.com/Fettah010/deco/releases/download/v0.9.0/deco-0.9.0-win-x64-setup.exe).
The per-user wizard lets you choose an install folder, add `deco` to your
current-user PATH, and optionally enable PowerShell completions. No .NET
runtime or elevation is required for basic CLI use.

The installer is unsigned. Verify its SHA-256 against the `.sha256` sidecar
from the same release before running it; this detects corruption but does not
authenticate the publisher. For example, from the download folder:

```powershell
$expected = (Get-Content .\deco-0.9.0-win-x64-setup.exe.sha256).Split(' ')[0]
$actual = (Get-FileHash .\deco-0.9.0-win-x64-setup.exe -Algorithm SHA256).Hash
if ($actual -ne $expected) { throw 'Installer SHA-256 mismatch.' }
```

The initial v0.7.0 WinGet submission is open as
[microsoft/winget-pkgs#498759](https://github.com/microsoft/winget-pkgs/pull/498759);
review and acceptance are pending (local manifests under `packaging/winget/`
target `0.9.0`). The pre-submission `winget list --id` check
returned no match, so ID-based correlation and uninstall remain unverified.
Do not claim the package is available until
`winget search DevEcosystem.Deco` succeeds against the default source.

For direct Inno Setup installs, `deco update` checks for a newer stable
release and offers to download and apply it after confirmation. It verifies
the version-matched installer checksum and opens the cancelable setup wizard
after `deco` exits. Use `deco update --check` for a read-only check;
`--install` remains a compatibility option, and `--yes` skips the prompt.
There are no background checks. Source, WinGet, and NuGet installs must use
their own update methods. Because a v0.6.0 binary still uses the old
check-only behavior, upgrade it once with `deco update --install`; subsequent
updates from v0.6.1 onward use the default prompt.

## Install from source (maintainers)

The source installer builds from a repository checkout and requires the
.NET 11 SDK and runtime:

```powershell
git clone https://github.com/Fettah010/deco.git
Set-Location deco
.\packaging\install.ps1
```

The source installer publishes a single-file `deco.exe` to
`%LocalAppData%\Programs\deco`, adds it to the user PATH, and configures shell
completions. Browser commands also receive their required driver files. Run
the installer again from the checkout to rebuild and upgrade, then open a new
terminal.

Maintainers can also build a self-contained Windows setup executable with the
free Inno Setup 6 compiler:

```powershell
.\packaging\build-installer.ps1
```

The script builds the solution, runs its tests, and writes
`artifacts\deco-<version>-win-x64-setup.exe`. The wizard offers an install
folder, a current-user PATH option, and optional PowerShell completions. This
locally built installer is unsigned; the published v0.9.0 installer is
available from the release link above.

For packaging details, see [`packaging/README.md`](packaging/README.md). The
distribution channels and remaining release gates are described in the
[distribution plan](docs/DISTRIBUTION-AND-INSTALLATION-PLAN.md).

## Quick start

From your app repository:

```powershell
deco onboard
deco doctor --workflow basic
deco init --interactive
deco info
```

The wizard previews the manifest and files before writing. It refuses to
replace existing files unless `--force` is supplied and the replacement is
confirmed. For scripts and CI, keep using explicit flags, for example
`deco init --app-id MyApp --locales en-US`. Neither onboarding command signs
in or contacts Partner Center. See the [getting-started
guide](docs/GETTING-STARTED.md) for the full first-repository journey.

## Command guide

| Area | Common commands |
|---|---|
| Project | `deco init`, `deco info`, `deco doctor`, `deco version` |
| Build and test | `deco build msix`, `deco build velopack`, `deco smoke`, `deco test` |
| Windows App Certification Kit | `deco wack --package App.msixbundle` |
| Hyper-V capture | `deco vm credential`, `deco vm protect`, `deco vm provision`, `deco vm capture` |
| Windows Sandbox | `deco sandbox provision`, `deco sandbox capture`, `deco sandbox diagnose`, `deco sandbox status`, `deco sandbox kill` |
| Store assets | `deco store listings`, `deco store shots`, `deco store approve` |
| Store operations | `deco store pricing`, `deco store price`, `deco store portal`, `deco store portal-setup`, `deco store portal-price`, `deco store fill-listing`, `deco store upload-shots`, `deco store submit`, `deco store cert-watch` |
| Release and integrations | `deco release store`, `deco store evidence`, `deco msstore`, `deco github`, `deco mcp`, `deco ui` |

### WACK policies

`deco wack` reports the overall result and individual required, optional, and
unclassified subtests. The default `required-only` policy gates on WACK's
overall result while still reporting optional failures.

```powershell
deco wack --package Releases\Msix\MyApp.msixbundle --failure-policy required-only
deco wack --package Releases\Msix\MyApp.msixbundle --failure-policy strict
deco wack --package Releases\Msix\MyApp.msixbundle --parse-only --format json
```

- `required-only` (default): fail when `OVERALL_RESULT` is not `PASS`.
- `strict`: fail on any failed or unknown-result subtest, or a non-PASS overall result.
- `report-only`: report the result without failing the command.

Relative package paths are resolved from the current directory first, then the
project root. Pass `--project <repo>` when invoking `deco` outside the app
repository. JSON output includes the policy, report path, test counts, and
failed test details.

## Project configuration

Repositories can opt in with a `.devcli.json`. Only `appId` is required;
paths, locales, Store identifiers, and capture settings are optional.

```json
{
  "appId": "MyApp",
  "locales": ["en-US"],
  "storeAppId": "9ABCDEF12345",
  "paths": {
    "msixDir": "Releases/Msix",
    "storeDir": "Releases/Store",
    "listingSourceDir": "Store/ListingSource"
  },
  "capture": {
    "vmName": "MyApp-Capture",
    "vmUser": "capture"
  }
}
```

For project settings, explicit command flags take precedence over manifest
values and built-in defaults. Store credentials are read from supported
environment variables or explicit inputs; `deco` does not print secret values.

## Release safety

- Use `--dry-run` to inspect supported mutating workflows before applying them.
- Use `--format json` for automation and `--verbosity` to control detail.
- A silent Sandbox boot may be retried; a guest that produced output is not
  retried automatically.
- `deco sandbox status` can report a completed run after temporary stage
  cleanup.
- A successful Store submission is not proof of certification or publication.
  Check the submission status and handle any Store action requests.

## Documentation

| Guide | Description |
|---|---|
| [Getting started](docs/GETTING-STARTED.md) | Install, inspect prerequisites, initialize a repository, and validate locally. |
| [Store release walkthrough](docs/STORE-RELEASE-WALKTHROUGH.md) | Separate local preparation from Partner Center owner decisions and tester distribution. |
| [Troubleshooting](docs/TROUBLESHOOTING.md) | Map common problems to scoped diagnostics and safe next steps. |
| [Command reference](docs/COMMANDS.md) | Summarize command purpose and side effects; use executable help for exact options. |
| [TUI implementation notes](docs/DECO-TUI-IMPLEMENTATION.md) | Interactive shell design, Terminal.Gui v2 rules, screens, and as-built status. |
| [Roadmap](docs/DEVCLI-PLAN.md) | Project plan, milestones, and verification log. |
| [Distribution plan](docs/DISTRIBUTION-AND-INSTALLATION-PLAN.md) | Research and phases for public installation, updates, and onboarding. |
| [Cutover guide](docs/CUTOVER.md) | Migrate a script-based repository to `deco`. |
| [Packaging guide](packaging/README.md) | Install, package, and configure shell completions. |
| [Agent and contributor rules](AGENTS.md) | Repository-specific development guidance. |
| [Changelog](CHANGELOG.md) | Version history and release notes. |

## Build and test

```powershell
dotnet build DevCli.slnx -c Release
dotnet test DevCli.slnx -c Release
```

Build the solution explicitly: `dotnet test` does not compile the `deco`
executable project.

## License

MIT. See [LICENSE](LICENSE).
