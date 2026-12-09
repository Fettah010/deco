# Getting started with deco

This guide takes a Windows app repository from a fresh `deco` install to a
local, app-specific validation plan. Store account decisions and submissions
remain with the app owner; `deco` does not publish an app as a side effect of
onboarding.

## 1. Install and confirm

For ordinary use, install the self-contained Windows x64 setup from the
[latest GitHub release](https://github.com/Fettah010/deco/releases/latest).
It does not require the .NET runtime or SDK. Verify the command in a new
PowerShell terminal:

```powershell
deco --version
deco --help
```

The supported OS list is Windows 11 x64, version 24H2 (build 26100) or later,
limited to releases listed in Microsoft's current [.NET 10 Windows support
matrix](https://learn.microsoft.com/en-us/dotnet/core/install/windows).

Maintainers installing from a source checkout need the .NET 10 SDK:

```powershell
git clone https://github.com/Fettah010/deco.git
Set-Location deco
.\packaging\install.ps1
```

See the [packaging guide](../packaging/README.md) for installer details and
the [distribution plan](DISTRIBUTION-AND-INSTALLATION-PLAN.md) for release
channels and update behavior.

## 2. Inspect the repository and choose a workflow

From the app repository, run the read-only onboarding guide:

```powershell
deco onboard
```

It checks project configuration and explains the ordered Store journey; it
does not probe system tools, open a browser, sign in, contact Partner Center,
or change project files. Use the scoped doctor report for the work you
actually plan to do:

```powershell
deco doctor --workflow basic
deco doctor --workflow build
deco doctor --workflow store-portal
deco doctor --workflow store-api
deco doctor --workflow hyperv
deco doctor --workflow sandbox
```

`basic` checks project configuration only. SDK/runtime, Store, Hyper-V, and
Sandbox checks are workflow-specific; their absence should not prevent using
the self-contained CLI for unrelated tasks. `deco doctor --workflow all`
shows the broad local matrix. Add `--full` only to `store-portal` or `all` to
start the explicit live portal-login check.

## 3. Initialize the app repository

The scriptable form remains suitable for CI and repeatable setup:

```powershell
deco init --app-id MyApp --locales en-US,de-DE
```

Or use the optional guided wizard:

```powershell
deco init --interactive
```

The wizard presents `.csproj` candidates when there is more than one, asks
before choosing optional values, previews the proposed manifest, and requires
confirmation before writing. It creates `.devcli.json` and
`Scripts/dev.ps1`. Existing files are protected; to replace them, supply
`--force` and confirm the exact replacement in the wizard. `--dry-run` shows
the plan without writing.

Review the resolved configuration:

```powershell
deco info
Get-Content .\.devcli.json
```

Only `appId` is essential to project identification. Store product IDs,
locales, output paths, and capture settings should come from the app owner;
leave optional settings unset until they are known. `deco init` does not ask
for Store credentials. The generated manifest intentionally has no public
JSON Schema URL because this repository does not currently host one.

## 4. Build and validate locally

Follow the help for the app's packaging type and use preview/validation
options before any release operation:

```powershell
deco build msix --help
deco smoke --help
deco wack --help
deco store listings --help
deco store shots --help
```

MSIX packaging requires the app's Windows packaging toolchain and applicable
Windows SDK components. WACK is a separate Windows validation step.
Hyper-V and Windows Sandbox are optional screenshot backends, not basic
`deco` installation requirements. The [command reference](COMMANDS.md)
summarizes each command's intended effects; exact options are always shown by
`deco <command> --help`.

### Explore the same commands in a TUI

Prefer browsing to typing? `deco ui` opens a keyboard-first full-screen shell
for the same CLI, with a live command palette and streamed output:

```powershell
deco ui
```

Type to search, **Ctrl+K** for the palette (type `--` to see that command's
options), **Enter** to run, **Esc** to close, **F1** for keys, **Ctrl+Q** to
quit. Read-only checks such as `doctor` are safe to run; anything that mutates
files, system state, or Partner Center asks for confirmation first, and a
cancelled run is reported as interrupted rather than rolled back. Commands
that need a browser sign-in or your own terminal (`store price`,
`store portal-auth`, `msstore configure`, `update`, `mcp`) refuse to run here
and point you back to PowerShell. The TUI never stores secrets and only writes
bounded, redacted history under `%LocalAppData%\deco\tui`.

## 5. Prepare Store work with the app owner

First publication, product naming, age-rating and policy answers, pricing,
availability, listing content, and audience visibility are owner-controlled
Partner Center decisions. The Store Developer CLI cannot create the app and
does not replace the first Partner Center publication. For an unpublished
app, investigate Partner Center's private-audience process; package flights
are for apps that have already been published.

Continue with the [Store release walkthrough](STORE-RELEASE-WALKTHROUGH.md)
only after the owner has confirmed the app identity and intended tester path.
Certification and publication are external Microsoft decisions, not results
that a successful local command can guarantee.

## Related guides

- [Store release walkthrough](STORE-RELEASE-WALKTHROUGH.md)
- [Troubleshooting](TROUBLESHOOTING.md)
- [Command reference](COMMANDS.md)
- [Cutover from legacy scripts](CUTOVER.md)
- [Distribution and installation](DISTRIBUTION-AND-INSTALLATION-PLAN.md)
