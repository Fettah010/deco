# Command reference

The executable help is the source of truth for current options and examples:

```powershell
deco --help
deco <command> --help
deco <group> <command> --help
```

Global options are `--project PATH`, `--verbosity
quiet|minimal|normal|detailed`, `--format table|json`, and `--no-ansi`.
Global options may be supplied on commands; check each command's help for
options, defaults, and exact side effects. `--dry-run` is available on
mutating commands where shown by help. A dry-run is a preview, not a
substitute for owner approval.

## Interactive shell

| Command | Purpose and effects |
|---|---|
| `deco ui` | Open the full-screen TUI (Terminal.Gui v2) for the discovered project: dashboard, command palette, live output, and local history. |
| `deco ui --project PATH` | Same, with an explicit repo folder or `.csproj`, without touching your saved recent list first. |
| `deco mcp` | Run `deco` as a Model Context Protocol (MCP) stdio server for AI agents. |

`deco ui` is a presentation layer over the same commands, never a second
command engine: its command list is a live snapshot of this tree, and it runs
each action as a child `deco` process. Notes:

- Requires an interactive terminal; it refuses to start when stdin or stdout is
  redirected, and restores the console on exit or failure.
- Keys: **Ctrl+K** palette, **Ctrl+P** project, **Ctrl+R** refresh, **Ctrl+H**
  history, **F1** help, **Ctrl+Q** quit; **1**–**9** switch sections when the
  terminal is narrower than 74 columns.
- Child output is forced to `--format table --no-ansi` with the TUI's project
  and verbosity, so machine formats never leak into the log view.
- Mutating commands show their risk and require confirmation; cancelling is
  reported as interrupted, never as a rollback.
- Commands needing a browser sign-in, a password prompt, or exclusive terminal
  use (`store price`, `store portal-auth`, `msstore configure`, `update`, `mcp`)
  are refused with a pointer back to your own terminal.
- History and preferences are local to `%LocalAppData%\deco\tui`, bounded, and
  redacted before writing. No secret is stored or echoed.

## Project setup and diagnostics

| Command | Purpose and effects |
|---|---|
| `deco info` | Read resolved project and version information. |
| `deco init` | Create `.devcli.json` and `Scripts/dev.ps1`; explicit flags remain scriptable. |
| `deco init --interactive` | Guide configuration and confirm before creating files; existing files require `--force` and a second confirmation. |
| `deco onboard` | Read-only project-configuration check and ordered Store path; no system probes, browser, sign-in, or Partner Center request. |
| `deco doctor --workflow basic` | Check project configuration only; default workflow. |
| `deco doctor --workflow build` | Check the .NET SDK/runtime prerequisites. |
| `deco doctor --workflow store-portal` | Check local portal profile; `--full` explicitly starts a live browser check. |
| `deco doctor --workflow store-api` | Check Store CLI and Entra environment-variable readiness; never prints secret values. |
| `deco doctor --workflow hyperv` | Check Hyper-V and configured VM prerequisites. |
| `deco doctor --workflow sandbox` | Check Windows Sandbox prerequisites. |
| `deco doctor --workflow all` | Run the broad local prerequisite matrix. |
| `deco completions --shell powershell\|bash\|zsh` | Print shell completion code. |
| `deco update` | Check for and offer to install a newer stable release; `--check` is read-only; `--require-attestation` verifies GitHub Artifact Attestation via `gh attestation verify`. |

## Build, packaging, and project assets

| Command | Purpose and effects |
|---|---|
| `deco build msix` | Build/package an MSIX; may write package artifacts. |
| `deco build velopack` | Build and package a Velopack release; upload/publish behavior is option-dependent. |
| `deco smoke` | Run a local Velopack install/update smoke test in its managed test area. |
| `deco version bump` | Update the app version files; use `--dry-run` to preview. |
| `deco version weight` | Publish to a temporary directory and compare output size. |
| `deco scaffold listing` | Generate draft Store listing files. |
| `deco scaffold protocol` | Register or remove a per-user URI protocol; changes HKCU. |
| `deco scaffold icon` | Generate icon assets from a source image. |
| `deco scaffold shortcut` | Create desktop shortcuts. |
| `deco scaffold splash` | Generate Velopack setup splash assets. |
| `deco wack` | Run or parse Windows App Certification Kit results; may require elevation. |

## Store and release workflows

| Command | Purpose and effects |
|---|---|
| `deco store listings` | Validate or preview listing content (`--grammar-check` runs LanguageTool copy checks). |
| `deco store shots` | Validate screenshot evidence or create/update its manifest. |
| `deco store approve` | Record a human review/approval receipt. |
| `deco store evidence` | Assemble a local release-evidence bundle. |
| `deco store review` | Create a local read-only review gallery. |
| `deco store plan` | Build an offline submission contract and payload files. |
| `deco store pricing` | Read or set per-market submission pricing; never guess tier IDs or base-price decisions. |
| `deco store portal-auth` | Start an explicit Partner Center sign-in flow and persist a local browser profile. |
| `deco store portal-setup` | Install or verify CloakBrowser and Playwright browser dependencies. |
| `deco store portal` | Drive a checkpointed Partner Center workflow (`--engine`, `--submission-id`, `--locales`, `--skip-matching-locales`, `--stop-before-submit`, `--auto-confirm`); review every proposed action. |
| `deco store portal-price` | Diagnose by default; `--apply` changes and verifies draft pricing, and `--submit` submits it. |
| `deco store price` | Set Partner Center base currency and retail price directly (auto-discovers store/submission IDs; `--engine <auto|cloak|edge>`). |
| `deco store upload-shots` | Upload ordered screenshots from language-named folders (`<folder>/<lang>/01-shot.png`) directly to Partner Center. |
| `deco store fill-listing` | Fill Partner Center listing fields directly or from `ListingSource`. |
| `deco store inspect` | Read-only summary of the remote Partner Center submission draft (`--format json`, `--dry-run`) and diff against local `ListingSource` / screenshots. |
| `deco store submit` | Create/upload/commit a Store submission through the API. |
| `deco store cert-watch` | Read submission certification status (`--notify-topic` / `DECO_NOTIFY_TOPIC` sends terminal alerts); long waits should be handled outside an agent session. |
| `deco release store` | Orchestrate release stages (`--check` for read-only pre-submit gate diagnostics; `--dry-run` to preview). |
| `deco msstore configure` | Configure the Store Developer CLI from flags/environment; secrets are redacted. |
| `deco msstore publish` | Publish using the Store Developer CLI; external Store state may change. |

First app creation and first publication are Partner Center owner tasks.
Private audiences and package flights are distinct distribution paths; see
the [Store walkthrough](STORE-RELEASE-WALKTHROUGH.md).

## Capture, integrations, and repository checks

| Command | Purpose and effects |
|---|---|
| `deco vm credential` | Verify a guest password and store it using the current-user DPAPI store. |
| `deco vm reset-password` | Rotate guest/autologon credentials; changes the VM. |
| `deco vm wait-unlocked` | Wait for a usable guest session. |
| `deco vm resolution` | Change guest display resolution. |
| `deco vm new` | Create a capture VM; elevated host operation. |
| `deco vm protect` | Change guest update, sleep, lock, timezone, and autologon settings. |
| `deco vm provision` | Provision guest capture dependencies. |
| `deco vm rdp-trust` | Configure RDP trust; elevated host operation. |
| `deco vm capture` | Capture screenshots through the configured Hyper-V guest. |
| `deco sandbox provision` | Download/version Sandbox guest dependencies locally. |
| `deco sandbox capture` | Run a disposable Windows Sandbox capture. |
| `deco sandbox status` | Read the status and evidence for a capture run. |
| `deco sandbox diagnose` | Probe Sandbox environment and windows; app/tree probes are explicit options. |
| `deco sandbox kill` | Close a running Sandbox session; host state changes. |
| `deco github upload` | Upload prepared release assets to GitHub Releases. |
| `deco test parity` | Compare app/template files without modifying them. |
| `deco test pipeline` | Run the repository build/test quality gate. |

Commands that modify Store, Windows, VM, repository, or release state are not
made safe merely by succeeding locally. Review command help, use previews
where offered, and get the relevant app owner's authorization before any
external release or visibility change.
