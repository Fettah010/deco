# Deco Interactive TUI — Implementation Specification

**Repository:** [Fettah010/deco](https://github.com/Fettah010/deco)  
**TUI framework:** [Terminal.Gui](https://github.com/tui-cs/Terminal.Gui) v2  
**Document type:** Implementation brief for a coding agent  
**Prepared:** 2026-12-08

---

## 1. Mission

Build a polished, keyboard-first, full-screen terminal user interface for **Deco (DevEcosystem Commander)**. The TUI should make Deco approachable as a small developer-operations control center while preserving its existing CLI as a complete, scriptable, first-class interface.

The TUI is a new presentation layer over Deco's existing capabilities. It is **not** a replacement CLI, a rewrite of the command handlers, or a second implementation of build, Store, VM, Sandbox, packaging, or release logic.

The result should feel like a focused developer tool:

- Clear dashboard and project context on launch.
- Guided workflows instead of requiring users to memorize long commands.
- Searchable command palette and quick actions.
- Live command output, execution state, and useful error reporting.
- Safe previews and explicit confirmations for operations with side effects.
- Fast keyboard navigation, with mouse support where practical.
- Existing command-line workflows, flags, exit codes, JSON output, and CI behavior remain unchanged.

**First entry point:** `deco ui`  
Do not change the behavior of bare `deco` in the first implementation. Consider automatic dashboard launch only as a later, opt-in enhancement.

## 2. Repository facts — preserve these

The current repository already has a useful architecture. Inspect the current checkout before making changes; these facts are the baseline observed while preparing this specification, not a substitute for checking the latest source.

| Area | Existing design |
|---|---|
| Target framework | `net11.0` |
| Solution | `DevCli.slnx` |
| Executable | `src/DevCli` — assembly/command name `deco` |
| Core logic | `src/DevCli.Core` |
| Shared command helpers | `src/DevCli.Commands` |
| External integrations | `src/DevCli.Infrastructure` |
| CLI parser | `System.CommandLine` 2.0.0 |
| Existing console UI | `Spectre.Console` 0.57.2 |
| Tests | xUnit projects under `tests/` |
| Agent rules | Root `AGENTS.md` |

Important repository rules from `AGENTS.md`:

1. `DevCli.Core` must not launch processes. Keep it limited to pure logic and permitted filesystem reads.
2. External operations belong behind interfaces in `DevCli.Infrastructure`.
3. Mutating CLI workflows must retain their established `--dry-run`, `--format json`, and `--verbosity` behavior where supported.
4. Never print secrets. Redact sensitive data, including during dry-run and diagnostic output.
5. Keep the existing `static partial class Program` command organization. `Program*.cs` files are split by command domain; the root command tree and shared entry-point wiring live in `Program.cs`.
6. New cross-cutting, testable helpers belong in `DevCli.Commands` unless their responsibility is an external operation, in which case use `DevCli.Infrastructure`.
7. Maintain the repository's **zero warnings** build policy. Build the solution explicitly; `dotnet test` alone does not compile the executable project.
8. Keep release and Microsoft Store safety rules in the root `AGENTS.md`. The TUI must not bypass them or introduce a second implementation of those workflows.

### Current command areas to expose

Use the live command tree and current command help as the source of truth. The README currently groups Deco's work into these areas:

- Project setup and context: `init`, `onboard`, `info`, `doctor`.
- Build and validation: `build msix`, `build velopack`, `smoke`, `test`, `wack`.
- VM and Windows Sandbox: `vm ...`, `sandbox ...`.
- Microsoft Store: listing/assets, pricing, portal, inspect, submit, certification monitoring, and evidence workflows.
- Release orchestration: `release ...`.
- Other developer utilities: `update`, `version`, `scaffold`, `github`, `msstore`, and completions.

Do not assume every command or option listed in older documentation still exists. Enumerate the current `System.CommandLine` tree and inspect each command's current description and options before building the menu catalog.

## 3. Framework and package requirements

Use **Terminal.Gui v2**, not the old v1 API.

At the time this document was prepared, NuGet lists **`Terminal.Gui 2.6.0` as the stable package**. It targets `net10.0`, which NuGet marks compatible with .NET 10 and higher, so it can be referenced from Deco's `net11.0` project. Confirm the stable version and target-framework compatibility again when implementation begins. Pin a stable version; do not silently use a `develop`, beta, or other prerelease build.

Recommended package reference in the new TUI project:

```xml
<PackageReference Include="Terminal.Gui" Version="2.6.0" />
```

**Check transitive dependency alignment before committing to 2.6.0.** The current 2.6.0 package declares minimum dependencies on several `Microsoft.Extensions.*` packages at `11.0.0`. Deco's executable currently has direct `Microsoft.Extensions.Configuration`, `Microsoft.Extensions.Configuration.Json`, `Microsoft.Extensions.DependencyInjection`, and `Microsoft.Extensions.Logging` references at `10.0.12`. That combination may cause NuGet downgrade warnings (which this repository treats as errors) or require a coordinated dependency update. Inspect the resolved graph first. If you choose 2.6.0, align the relevant package versions deliberately and run the full build/test suite; do not suppress `NU1605` or other dependency warnings. If upgrading the shared Microsoft.Extensions packages is not appropriate for this release, evaluate stable `Terminal.Gui 2.5.0` as a fallback; its listed Microsoft.Extensions minimums are compatible with Deco's current `10.0.12` references. Pin the version that passes the actual solution build, and document the decision.

Optional: `Terminal.Gui.Templates` can be installed in a scratch directory to inspect or generate a minimal v2 sample. Do not create a second standalone executable or restructure the solution just to use a template.

### Mandatory v2 documentation pass

Before writing UI code, read:

1. [Terminal.Gui v2 AI primer](https://github.com/tui-cs/Terminal.Gui/blob/develop/ai-v2-primer.md)
2. [Getting started](https://tui-cs.github.io/Terminal.Gui/docs/getting-started.html)
3. [Application architecture](https://tui-cs.github.io/Terminal.Gui/docs/application-architecture.html)
4. [Views overview](https://tui-cs.github.io/Terminal.Gui/api/Terminal.Gui.Views.html)
5. [Keyboard deep dive](https://tui-cs.github.io/Terminal.Gui/docs/keyboard.html)
6. [Layout deep dive](https://tui-cs.github.io/Terminal.Gui/docs/layout.html)
7. [Configuration and themes](https://tui-cs.github.io/Terminal.Gui/docs/configuration.html)

Verify exact APIs against the installed package version. Terminal.Gui v2 is a substantial rewrite; old examples commonly found online are not compatible.

### v2 API rules

Use the v2 application model and namespaces, for example:

```csharp
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

using IApplication app = Application.Create();
app.Init();

using Window window = new() { Title = "Deco" };
Label label = new()
{
    Text = "DevEcosystem Commander",
    X = Pos.Center(),
    Y = Pos.Center()
};
window.Add(label);
app.Run(window);
```

This is only a minimal v2 startup illustration. Follow the actual v2 docs for lifecycle, dialogs, nested runnables, event handling, and disposal.

**Do not use old v1 patterns**, including:

- `Application.Init()` / static global `Application.Run()` / `Application.Shutdown()`.
- `Application.Top` or `Toplevel`.
- `Clicked` event handlers; use the current v2 `Accepted` / `Accepting` and command model as appropriate.
- `Bounds`, old `ColorScheme` APIs, old `RadioGroup`, or old namespace imports copied from v1 samples.
- Direct view mutations from background worker threads.

Use declarative `Pos` / `Dim` layout, correct ownership/disposal, and current v2 input bindings. Do not invent APIs from memory; compile small examples against the pinned package.

## 4. Proposed solution architecture

Keep the TUI isolated from business logic and from the executable's large `Program.cs` command tree.

### Preferred project layout

Add a class library:

```text
src/
  DevCli/
    Program.cs
    Program.Ui.cs                 # `ui` command handler; follow existing split-file convention
  DevCli.Tui/
    DevCli.Tui.csproj
    DecoTuiApplication.cs
    Navigation/
      TuiScreenId.cs
      NavigationService.cs
    Screens/
      DashboardScreen.cs
      ProjectsScreen.cs
      DoctorScreen.cs
      BuildScreen.cs
      CaptureScreen.cs
      StoreScreen.cs
      ReleaseScreen.cs
      HistoryScreen.cs
      SettingsScreen.cs
      CommandPaletteDialog.cs
      ExecutionScreen.cs
    Components/
      AppHeader.cs
      NavigationPane.cs
      StatusBarView.cs
      ConfirmOperationDialog.cs
      LogViewer.cs
    Commands/
      TuiCommandCatalog.cs
      TuiCommandDescriptor.cs
      CommandRequestFactory.cs
    Execution/
      CommandOutputLine.cs
      CommandExecutionState.cs
    History/
      ExecutionHistoryStore.cs
    Configuration/
      TuiPreferences.cs
      TuiPreferencesStore.cs
```

This is a suggested organization, not a requirement to create empty files or over-engineer every screen. Keep components small and create them when needed.

Project references:

- `DevCli` references `DevCli.Tui`.
- `DevCli.Tui` may reference `DevCli.Core` for read-only project discovery and domain models.
- `DevCli.Tui` may reference `DevCli.Infrastructure` for the command-process execution abstraction.
- Reference `DevCli.Commands` only when a concrete reusable helper is needed; avoid creating circular or backwards dependencies.
- `DevCli.Core` must not reference Terminal.Gui or any UI framework.
- Existing CLI dependencies and command handlers remain in place.

Add `tests/DevCli.Tui.Tests` if the amount of UI logic warrants a dedicated project. Keep pure command-building, settings, history, redaction, and navigation logic independently testable without launching an interactive terminal.

### UI entry point

- Add a root `ui` subcommand to the existing `System.CommandLine` root command.
- Put its handler in `Program.Ui.cs`, following the current partial-class convention.
- Pass the resolved project path and only the options the TUI genuinely needs.
- `deco ui --project <path>` should select a project context; otherwise use existing project discovery from the current directory.
- Refuse to start the full-screen UI when standard input or output is redirected. Print a useful plain-text message and exit cleanly. Do not hijack CI, pipes, scripts, or JSON automation.
- Keep all existing commands and their parser behavior unchanged.
- The TUI must shut down cleanly and restore the terminal even after an exception or failed command.

### Command metadata and drift control

The TUI needs friendly names, categories, descriptions, and safe parameter forms. Do not duplicate all command implementations or build a second command engine.

Create a small, testable UI catalog for **curated workflows**. Each descriptor should include at least:

- Stable ID and command path.
- Category and friendly display name.
- One-sentence explanation.
- Whether it is read-only, local-mutating, system-mutating, or remotely-mutating.
- Whether the command supports `--dry-run` or a dedicated validate/preview option.
- Whether it needs explicit confirmation.
- Whether a custom wizard/form exists or it should be exposed as an advanced command.

Where possible, derive command names/descriptions/options from the actual `System.CommandLine` tree or reuse the existing command-completion metadata (`CompletionsService.BuildEntries`). If the current command tree is not accessible outside `Program`, expose a narrow read-only catalog or snapshot rather than moving or duplicating the entire command tree. Add tests that catch catalog entries pointing to commands that no longer exist.

For the initial version, implement polished forms only for a few high-value workflows. Let advanced commands remain available through a searchable command browser and a safe argument composer, or simply display the exact CLI command and a copy action where a complete form would be too complex.

## 5. Command execution and live output

This is a critical architectural decision: **Terminal.Gui must own the terminal while the dashboard is open.** Do not let Spectre.Console or a child `deco` process independently render over the same terminal surface.

### Preferred execution model

Use the existing CLI as the single source of command behavior. From the TUI, launch the same Deco executable as a child process through a testable abstraction in `DevCli.Infrastructure` (or extend an existing process abstraction there).

The process runner must:

- Resolve the current apphost / `dotnet` launch mode robustly, including single-file published installs. Reuse the repository's tested self-launch logic where dependency direction permits; otherwise extract a shared, tested resolver instead of copying it.
- Use `ProcessStartInfo.ArgumentList`, not a concatenated shell command string.
- Set `UseShellExecute = false`, redirect stdout and stderr, and set the selected project as the working directory.
- Append `--no-ansi` to child invocations so ANSI escape sequences do not corrupt the log viewer. Use normal/table output for commands whose output needs to stream line by line.
- Read stdout and stderr asynchronously and preserve their source/severity.
- Return the real exit code, start/end times, cancellation state, and a concise result summary.
- Support `CancellationToken` and controlled process-tree termination.
- Avoid writing child output directly to the terminal; deliver it to the TUI's log model.
- Avoid deadlocks by draining stdout and stderr concurrently.
- Handle process-start failures, missing executables, timeouts, cancellation, and unexpected exit cleanly.

Do not call `Console.SetOut` / `Console.SetError` globally while the TUI is running. Do not use `cmd.exe /c` or PowerShell string concatenation to execute commands. Keep external process creation behind the Infrastructure abstraction in accordance with `AGENTS.md`.

### UI-thread safety

Process output arrives from background tasks. Never update Terminal.Gui views from those worker threads. Use the current Terminal.Gui v2 UI-thread dispatch mechanism for the pinned package, or a bounded thread-safe queue that the UI thread drains. Verify the correct mechanism in the official docs and test it.

Keep the UI responsive while commands run. The execution screen should continue accepting navigation, scroll, and cancel input where safe.

### Progress and logs

- Show the command name, target project, elapsed time, current state, and exit status.
- Stream stdout/stderr into a scrollable log viewer with clear severity distinction.
- Auto-scroll only while the user is already at the bottom; preserve their position when inspecting earlier output.
- Provide copy-log and open-log-file actions if clipboard/file support is available.
- Show an indeterminate spinner when the command is running but has no structured progress events.
- Only display a percentage when the underlying command provides a real, measurable percentage. Never invent progress such as “73%” based on elapsed time.
- Provide a compact final summary and offer retry or return-to-dashboard actions.
- Keep detailed output available; do not replace useful command diagnostics with vague “Something went wrong” messages.

### Cancellation semantics

Killing a child process is not the same as rolling back an operation. The UI must say so.

- Offer cancellation only through the process runner's supported cancellation path.
- Before terminating a mutating operation, show a confirmation if termination could leave partial local state or an ambiguous remote state.
- After termination, clearly label the outcome as **interrupted/unknown**, not “rolled back”.
- For operations that may have reached Partner Center or another remote service, tell the user to inspect the remote state before retrying.
- Do not automatically retry non-idempotent Store submissions, pricing writes, or other remote mutations.

## 6. Product experience and screens

Create a consistent application shell: header, navigation, content area, and bottom status/help bar. Use Terminal.Gui native views rather than drawing the entire interface manually.

### 6.1 Dashboard — default screen

Show useful information without overwhelming the user:

- Deco name and version.
- Selected project name and path.
- App ID, `.devcli.json` status, main project file, and app version when discoverable.
- A small environment summary (unknown / healthy / warnings / errors).
- Last execution summary from local history.
- A short list of quick actions.
- A visible indication of the selected project and whether it is fully initialized.

Do not run expensive or remote checks automatically on startup. Load local project context first. Let the user explicitly refresh or start the appropriate `doctor` workflow.

### 6.2 Navigation

Suggested top-level sections:

1. Dashboard
2. Projects
3. Health / Doctor
4. Build & Validate
5. VM & Sandbox
6. Microsoft Store
7. Release Center
8. Command Palette / Browse Commands
9. History
10. Settings

The navigation should work with keyboard alone. Mouse interaction is an enhancement, not a requirement.

### 6.3 Project picker

- Show the active project and recent projects.
- Allow browsing to another directory and selecting a repository.
- Resolve `.devcli.json`, `.git`, and project files using existing discovery logic.
- Preview the selected project context before switching.
- Store recent project paths locally, with a clear-history option.
- Pass the project path to each command invocation; do not silently change the user's shell working directory.

### 6.4 Health / Doctor

Provide friendly buttons for the existing supported doctor scopes, such as basic, build, Store portal/API, Hyper-V, Sandbox, and all.

- Explain that doctor is read-only where the underlying command says it is.
- Display each check with status, detail, and suggested fix.
- Make live portal sign-in checks explicit; never trigger `--full` without user action.
- Link a failure to its next actionable step or relevant Deco command.

### 6.5 Build & Validate

Provide guided workflows for supported build types and validation actions:

- MSIX build / preflight / validate.
- Velopack build.
- Smoke checks and tests.
- WACK validation and failure policy selection.

Forms should use detected project defaults where valid and clearly label values that are inferred. Show the final command/options and supported dry-run or validate plan before execution. Do not silently sign, publish, overwrite, or upload artifacts.

Never collect certificate passwords in a way that exposes them in process command lines, logs, history, or saved settings. If the current CLI has no safe secret-input path for a particular operation, do not add that secret field to the TUI; show how to run that operation through the existing supported secure path instead.

### 6.6 VM & Sandbox

Organize common actions around the commands that exist today:

- VM credentials/protection/provisioning/capture/status as supported.
- Sandbox provision/capture/diagnose/status/kill as supported.
- Display VM/Sandbox names, last known status, and recent run identifiers when available.
- Make resource-consuming or destructive actions explicit.
- Respect the existing detach/foreground behavior and timeouts.
- Do not claim a detached run has completed until its status command confirms it.

### 6.7 Microsoft Store

Provide separate areas for read-only inspection and mutating operations:

- Inspect app and submission state.
- View listing/content readiness.
- Inspect current pricing before any pricing changes.
- Prepare portal workflows and evidence.
- Submit only after a clear preview and a second confirmation.
- Display certification status and required owner action.

**Preserve every Store safety rule in the current root `AGENTS.md` and command implementation.** In particular:

- Never guess a pricing tier or assume the product is Free. Read live pricing first.
- Do not confuse base price with market-specific overrides.
- Require the existing explicit authorization flag for pricing migrations where applicable.
- Do not overwrite API pricing data after portal selections have been saved; preserve the existing portal/API split-brain safeguards.
- A successful submission is not proof of certification or publication.
- Do not long-poll certification in the TUI. Provide the existing status/evidence view and hand off long-running certification monitoring to the user as documented.

The UI must call the existing Store commands; it must not implement its own pricing API or browser automation.

### 6.8 Release Center

Show stages and results from existing release workflows, with clear distinction between:

- Not started.
- Running.
- Completed successfully.
- Failed.
- Waiting for an explicit owner decision.
- Submitted / awaiting Microsoft certification.

Show links or paths to local evidence/logs. Never describe a staged or submitted release as published unless the authoritative status confirms it.

### 6.9 Command palette

Provide a searchable palette, ideally opened by `Ctrl+K` or `/` when focus is not inside a text field.

- Search by command name, category, and description.
- Include recently used and optionally pinned actions.
- Show a readable description and required options before execution.
- Distinguish read-only from mutating actions.
- Route supported workflows to their guided forms.
- For advanced commands, build arguments as a list and validate through the existing CLI parser when feasible.
- Never interpret user-provided command text through a shell.

### 6.10 History

Store a bounded local history of executions:

- Command path, selected project, start/end timestamps, duration, exit code, and final state.
- Optional log-file path and short non-sensitive summary.
- Retry action that reopens the form with previous non-secret values for user review.
- Search/filter by command, project, date, and outcome.
- Clear-history action.

Never store passwords, tokens, certificates, authentication material, or secret environment variables. Apply redaction before writing history, not only when displaying it. Prefer a small, versioned JSON/JSONL format in the existing Deco per-user data location; inspect existing path conventions before choosing a new folder.

### 6.11 Settings

Keep settings intentionally small:

- Theme (dark/light or supported Terminal.Gui schemes).
- Refresh behavior for the dashboard.
- Recent project history management.
- Optional default project folder.
- Keybinding/help reference.

Persist user preferences in the existing per-user Deco data location if one exists; otherwise use a versioned file under `%LocalAppData%\deco`. Do not store project secrets or credentials in TUI settings.

## 7. Visual and interaction design

Aim for a modern, restrained developer-tool aesthetic — useful density, strong hierarchy, no visual noise.

- Dark theme by default, with a clear selected/focused state.
- One accent color for navigation/active controls; use status colors consistently for success, warning, and failure.
- Clear section titles, compact cards/panels, readable tables, and concise status labels.
- Use Unicode box drawing only where terminal support is reliable; provide a plain fallback. Do not require a Nerd Font or emoji rendering.
- Never use color as the only status indicator; pair it with text or a symbol.
- Keep line lengths and column widths adaptable to terminal dimensions.
- Support narrow terminals with a compact layout or clear minimum-size message. Do not let panels overlap or truncate critical action labels.
- Use sensible spacing and consistent focus traversal.
- Mouse support may be enabled, but every core task must be possible with keyboard navigation.
- Avoid animations that distract from output or make remote/slow terminals feel sluggish.

### Suggested keybindings

Use Terminal.Gui v2's key-binding system and check for conflicts with focused text inputs. Display shortcuts in menus/status bar.

| Key | Action |
|---|---|
| `Ctrl+K` | Open command palette |
| `Ctrl+P` | Open project picker |
| `Ctrl+R` | Refresh current screen |
| `Ctrl+H` | Open history |
| `F1` | Help / shortcuts |
| `Esc` | Close dialog or go back |
| `Tab` / `Shift+Tab` | Move focus |
| `Enter` | Select / confirm focused action |
| `Q` | Quit when focus is not in a text-entry control |

Do not steal standard text-editing shortcuts while a text box or log search field is focused.

## 8. Responsive behavior and terminal compatibility

Deco currently targets Windows 11, but Terminal.Gui is cross-platform. Do not introduce Windows-only assumptions into the UI layer unless the underlying Deco command requires them.

Test at least:

- Windows Terminal with PowerShell 7 and Windows PowerShell 5.1.
- A plain console host where supported.
- Standard 80x24-ish dimensions and a larger terminal.
- ANSI-capable and reduced-color/plain environments.
- Unicode paths, spaces in paths, and non-ASCII project names.
- Resizing during navigation and during command output.
- Redirected stdin/stdout detection.

Prefer Terminal.Gui's automatic driver selection unless a verified platform issue requires a documented override. Fall back gracefully when a capability such as clipboard or mouse reporting is unavailable.

## 9. Implementation phases

Deliver in small, buildable phases. Do not attempt to create every screen in one large change.

### Phase 0 — Repository and framework verification

- Read root `AGENTS.md` and the current README/command reference.
- Inspect current command tree, global options, project discovery, process abstractions, and per-user data paths.
- Read the Terminal.Gui v2 AI primer and current docs.
- Verify/pin the latest stable Terminal.Gui v2 package compatible with `net11.0`.
- Build a throwaway minimal v2 window against the exact package version to confirm namespaces and lifecycle APIs.
- Write a short architecture note before changing project references.

**Exit criteria:** exact package builds under the solution's target framework; chosen architecture respects repository layering.

### Phase 1 — TUI shell and safe entry point

- Add `DevCli.Tui` and the project references.
- Add `deco ui` command and `Program.Ui.cs` handler.
- Implement application startup/shutdown and a navigable shell with placeholder screens.
- Add header, left navigation, content region, and status/help bar.
- Handle redirected terminals and exceptions without leaving the terminal in a broken state.

**Exit criteria:** `deco ui` opens/exits reliably; all old commands and `--help` behavior are unchanged.

### Phase 2 — Project context and dashboard

- Reuse existing project discovery and context data.
- Implement dashboard, project picker, and refresh behavior.
- Add a curated command catalog and catalog drift tests.
- Add command palette search/navigation.

**Exit criteria:** user can identify/select a project and navigate to supported command workflows without typing a full command.

### Phase 3 — Command runner and execution screen

- Add or extend the Infrastructure streaming process interface.
- Run child Deco commands with safe argument construction, redirected output, cancellation, and real exit-code reporting.
- Add execution/log viewer and final result summary.
- Add bounded, redacted local history.

**Exit criteria:** a real non-mutating command (for example `info` or a scoped `doctor`) runs from the TUI, streams logs without freezing the UI, and is recorded without secrets.

### Phase 4 — Guided workflows

Implement and test in this order:

1. `onboard`, `info`, and scoped `doctor`.
2. `init` wizard with manifest preview and confirmation.
3. Build/validation workflows.
4. VM/Sandbox workflows.
5. Store inspection and read-only workflows.
6. Store mutations and release orchestration with their explicit safety gates.

Keep advanced commands discoverable even when they do not yet have a dedicated form.

**Exit criteria:** each exposed action maps to an existing command, uses its real options, displays side effects, and handles failures without hiding diagnostics.

### Phase 5 — Polish, accessibility, packaging, and docs

- Responsive layouts, keyboard help, theme settings, and clipboard fallback.
- Verify no ANSI or logging conflicts.
- Verify cancellation and disposal on success, failure, and app exit.
- Add tests for process arguments, output, error handling, history redaction, settings, command catalog, and UI navigation.
- Update README, command reference, and getting-started guide with `deco ui`.
- Ensure the installer/self-contained publish includes the Terminal.Gui dependency.
- Update CI as appropriate and test the actual published artifact, not only `dotnet run`.

**Exit criteria:** release build and test suite pass with zero warnings; the published installer opens the TUI on a supported Windows terminal and existing command workflows still work.

## 10. Testing requirements

Use the repository's xUnit conventions and existing test projects.

### Unit tests

- Command descriptors map to valid current command paths.
- Command argument builder handles paths with spaces, repeated options, omitted optional values, and boolean flags correctly.
- Process start resolver works for apphost and `dotnet`-hosted development runs.
- stdout and stderr are drained concurrently and preserve ordering as well as practical.
- Exit codes and start/end statuses are reported correctly.
- Cancellation kills only the intended child process tree and records an interrupted outcome.
- Secret redaction happens before logs/history are persisted.
- History is bounded, versioned, and robust to malformed/corrupt prior data.
- Preferences load defaults and tolerate missing/invalid optional settings.
- Navigation and search/filter logic work independently of the real terminal.

### Terminal/UI tests

Use Terminal.Gui v2's current testing/input-injection facilities where practical. Do not rely only on screenshots. Test:

- Main navigation and focus traversal.
- Escape/back behavior and quit behavior.
- Command palette opening/search/selection.
- Confirmation dialogs and cancellation.
- Resizing and compact layout behavior.
- No UI updates occur from background threads.
- UI exits cleanly after child process success, failure, cancellation, or startup exceptions.

### Integration/regression tests

- `deco ui` starts only in an interactive terminal.
- Existing CLI commands still parse and execute normally.
- `--help`, `--format json`, `--no-ansi`, and shell completions remain usable.
- `dotnet build DevCli.slnx -c Release` passes with zero warnings and zero errors.
- `dotnet test DevCli.slnx -c Release` is green.
- Publish and test the self-contained Windows x64 distribution and installer.

## 11. Non-goals for the first release

Do not expand the scope into these areas unless a separate plan is approved:

- Rewriting or replacing `System.CommandLine`.
- Replacing Spectre.Console in existing CLI command output.
- Rewriting command handlers or domain services for UI-only reasons.
- Implementing a new Store API, Partner Center browser automation, signing pipeline, or packaging engine.
- A general-purpose terminal shell or PowerShell replacement.
- A plugin marketplace, remote dashboard, telemetry, cloud account, or background agent.
- A separate web UI or desktop GUI.
- Automatic retries for non-idempotent remote operations.

## 12. Definition of done

The feature is complete only when all of the following are true:

- [x] `deco ui` opens a stable, usable full-screen dashboard.
- [x] Existing command-line usage remains fully functional and backward compatible.
- [x] Navigation and every primary task work without a mouse.
- [x] Dashboard shows the selected project and real, correctly sourced context.
- [x] User can find commands through search and launch the supported guided workflows.
- [x] Long-running commands stream stdout/stderr into the UI without freezing it.
- [x] Progress is truthful; no fabricated percentages or statuses.
- [x] Side effects are visible before execution and confirmations are enforced.
- [x] Cancellation is reported as interruption, never as rollback.
- [x] Store pricing/submission/certification safeguards from `AGENTS.md` remain intact.
- [x] Secrets never enter UI logs, history, settings, or unsafe process arguments.
- [x] History and preferences are local, bounded, and recover gracefully from invalid files.
- [x] UI behaves correctly in small/resized terminals and when ANSI/color capabilities are limited.
- [x] All new code follows repository layer boundaries and is covered by tests.
- [x] Release build and tests pass with zero warnings; published installer is tested.
- [x] README and command documentation explain how to launch and exit the TUI.

## 12a. As-built status

Implemented in `src/DevCli.Tui` (library) with `src/DevCli/Program.Ui.cs` as the
only executable-side adapter. `deco ui` builds the command snapshot from
`CompletionsService.BuildEntries(root)`, so the palette cannot drift from the
real tree.

Verified:

- `dotnet build DevCli.slnx -c Release` and `dotnet test DevCli.slnx -c Release`
  are green with zero warnings (571 tests at the time of writing, including 75
  for the TUI).
- `tests/DevCli.Tui.Tests` covers the tokenizer (quotes, `\"`/`\\`, Windows
  paths, shell metacharacters stay literal), the curated catalog and risk
  defaults, argument assembly (`--format table --no-ansi`, TUI-owned globals
  stripped, flags never swallow the next option), redaction, bounded/corrupt
  history, preferences recovery, and a headless render test.
- The headless render test drives the real shell through the ANSI driver at
  120x40, captures the actual cell buffer (header, nav, dashboard, quick
  actions), resizes to 54x20, and re-captures to prove the nav collapses and
  the dashboard stacks.
- Redirected stdin/stdout is refused with exit code 2 before any terminal mode
  is entered; bare `deco` and every existing command are unchanged.

Deliberate deviations and limits:

- Terminal.Gui is pinned to **2.5.0** (v2 API, `Microsoft.Extensions` 10.0.x).
  2.6.0 moves to `Microsoft.Extensions` 11.0.0 and would force a downgrade
  warning against the executable's 10.0.12 references.
- `TextView` is obsolete in 2.5.0, so the log viewer is a `ListView` with
  `RowRender` severity colors instead.
- Terminal.Gui 2.5.0 exposes no public `AddCommand`, so shortcuts are wired
  through `KeyDown` handlers on the shell window plus a `StatusBar`.
- Interactive-only commands (`store price`, `store portal-auth`,
  `msstore configure`, `update`, `mcp`, credential prompts) are refused with an
  explanation rather than run with hidden prompts. The palette's own `ui`
  entry is likewise refused ("Already running") instead of nesting a second
  TUI inside the first.
- Redraw latency after a programmatic resize inside a timer-driven test loop is
  handled by forcing `LayoutAndDraw`; a real terminal delivers input that wakes
  the loop, so no production workaround was added.
- No real interactive session was recorded in this environment; visual claims
  rest on the captured cell buffers, and a human pass (`deco ui`) is still the
  right final check before calling the visuals finished.
- Spec-gap fill (2026-12-09): History gained text/outcome filtering
  (`TuiHistoryFilter`, pure and tested); the execution window gained Copy log
  (`TuiClipboard` redacts before the clipboard, with the saved-log path as
  fallback); Projects gained a folder browse button (`FileDialog`,
  `OpenMode.Directory`); Settings gained an optional default project folder
  (precedence: `--project` argument, then the setting, then cwd discovery —
  recents never override discovery); `/` opens the palette outside text
  fields — this required disabling ListView type-ahead
  (`KeystrokeNavigator = null`), which otherwise swallows printable keys
  before they bubble to the shell; Release leads with the real
  `release store --list-stages` action instead of an invented status view.
  Verified live under ConPTY: `/` opens the composer, Esc closes it, Ctrl+Q
  exits 0.
- Phase 5 publish proof (2026-12-09): `packaging/build-installer.ps1` produced
  `artifacts/deco-0.8.0-win-x64-setup.exe` (90.0 MB, installed and uninstalled
  silently with exit 0). The self-contained single-file payload and the
  installed `deco.exe` were both launched under a ConPTY pseudo-terminal
  (120x40): the dashboard, brand header, navigation and quick actions rendered,
  and Ctrl+Q exited 0. Redirected `deco ui` still refuses with exit 2 before
  entering terminal mode. Two publish fixes were needed on SDK 11.0.100: the
  11.0.0 ILLink package props point at a `build\Microsoft.NET.ILLink.targets`
  that no longer ships (MSB4019), so both publish invocations clear
  `ILLinkTargetsPath` (linking is unused — nothing sets `PublishTrimmed`).

## 13. Reference links

### Deco

- [Deco repository](https://github.com/Fettah010/deco)
- [Deco root agent instructions](https://github.com/Fettah010/deco/blob/main/AGENTS.md)
- [Deco README](https://github.com/Fettah010/deco/blob/main/README.md)
- [Command reference](https://github.com/Fettah010/deco/blob/main/docs/COMMANDS.md)

### Terminal.Gui

- [Terminal.Gui repository](https://github.com/tui-cs/Terminal.Gui)
- [NuGet package](https://www.nuget.org/packages/Terminal.Gui)
- [Terminal.Gui v2 AI primer](https://github.com/tui-cs/Terminal.Gui/blob/develop/ai-v2-primer.md)
- [Getting started](https://tui-cs.github.io/Terminal.Gui/docs/getting-started.html)
- [Application architecture](https://tui-cs.github.io/Terminal.Gui/docs/application-architecture.html)
- [Views/API overview](https://tui-cs.github.io/Terminal.Gui/api/Terminal.Gui.Views.html)
- [Keyboard deep dive](https://tui-cs.github.io/Terminal.Gui/docs/keyboard.html)
- [Layout documentation](https://tui-cs.github.io/Terminal.Gui/docs/layout.html)
- [Configuration documentation](https://tui-cs.github.io/Terminal.Gui/docs/configuration.html)

---

**Instruction to the implementation agent:** Work from the current repository state, not assumptions in this brief. Read `AGENTS.md` first, verify every command against the current command tree, validate Terminal.Gui v2 APIs against the pinned package, and implement incrementally. Do not remove, weaken, or silently change existing Deco behavior to make the TUI easier to build.
