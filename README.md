# deco

### DevEcosystem Commander

**Build, validate, and stage Windows desktop app releases from one CLI.**

`deco` brings build and packaging tools, virtual-machine and Windows Sandbox
screenshots, Microsoft Store workflows, WACK validation, and release evidence
under one consistent command line. It can prepare and submit a Store release;
Microsoft remains responsible for certification and publication.

| Platform | Runtime | Current source version | License |
|---|---|---|---|
| Windows 10 1809+ | .NET 10 | `0.4.0` | MIT |

## What you can do

| Workflow | Commands | Purpose |
|---|---|---|
| Set up a project | `init`, `info`, `doctor` | Create `.devcli.json`, inspect resolved settings, and find environment issues. |
| Build and validate | `build`, `smoke`, `test`, `wack` | Package MSIX or Velopack builds, run checks, and report Windows App Certification Kit results. |
| Capture screenshots | `vm`, `sandbox`, `store shots` | Capture through Hyper-V or Windows Sandbox and prepare Store-ready assets. |
| Prepare Store content | `store listings`, `store pricing`, `store portal-price` | Validate listing content and work with pricing and Partner Center. |
| Submit and monitor | `store submit`, `store portal`, `store cert-watch`, `store evidence`, `release store` | Run staged Store workflows, keep evidence, and monitor certification. |
| Other developer tasks | `version`, `scaffold`, `github`, `msstore` | Manage versions, generate project assets, and use supporting integrations. |

Run `deco <command> --help` for the complete options and examples.

## Requirements

- Windows 10 version 1809 or later.
- [.NET 10 SDK](https://dotnet.microsoft.com/download) to build the project.
  The installed `deco.exe` is framework-dependent and needs the .NET 10 runtime.
- [Microsoft Store Developer CLI](https://aka.ms/msstore-cli) for Store API
  workflows. Install with `winget install "Microsoft Store Developer CLI"`.
- Hyper-V for `deco vm` workflows.
- Windows Sandbox for `deco sandbox` workflows; it is available on supported
  Windows editions with virtualization enabled.

Use `deco doctor` to check the local environment and get actionable guidance.
`deco doctor --full` also runs the live Partner Center login check.

## Install

```powershell
git clone https://github.com/Fettah010/deco.git
Set-Location deco
.\packaging\install.ps1
```

The installer publishes a single-file `deco.exe` to
`%LocalAppData%\Programs\deco`, adds it to the user PATH, and configures shell
completions. Browser commands also receive their required driver files. Run
the installer again to upgrade, then open a new terminal.

For packaging and alternate installation methods, see
[`packaging/README.md`](packaging/README.md). A `winget` package is still on
the roadmap.

## Quick start

From your app repository:

```powershell
deco init --app-id MyApp --locales en-US
deco doctor
deco vm capture --dry-run
deco sandbox diagnose --dry-run
deco store listings --preview
```

These commands onboard the repository, inspect prerequisites, and preview
capture and listing workflows without making release changes. `deco init`
creates `.devcli.json` and a `Scripts/dev.ps1` shim.

## Command guide

| Area | Common commands |
|---|---|
| Project | `deco init`, `deco info`, `deco doctor`, `deco version` |
| Build and test | `deco build msix`, `deco build velopack`, `deco smoke`, `deco test` |
| Windows App Certification Kit | `deco wack --package App.msixbundle` |
| Hyper-V capture | `deco vm credential`, `deco vm protect`, `deco vm provision`, `deco vm capture` |
| Windows Sandbox | `deco sandbox provision`, `deco sandbox capture`, `deco sandbox diagnose`, `deco sandbox status`, `deco sandbox kill` |
| Store assets | `deco store listings`, `deco store shots`, `deco store approve` |
| Store operations | `deco store pricing`, `deco store portal`, `deco store portal-price`, `deco store submit`, `deco store cert-watch` |
| Release and integrations | `deco release store`, `deco store evidence`, `deco msstore`, `deco github` |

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
| [Roadmap](docs/DEVCLI-PLAN.md) | Project plan, milestones, and verification log. |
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
