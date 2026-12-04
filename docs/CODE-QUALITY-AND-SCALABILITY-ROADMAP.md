# Code Quality and Scalability Roadmap

- **Prepared:** 2026-12-05
- **Scope:** `deco` CLI code quality, architecture, maintainability, and measured performance
- **Status:** Incremental implementation in progress; each step is gated on validation
- **Baseline commit:** `779fb32`

## 1. Executive summary

`deco` already has a useful foundation: a pure `DevCli.Core` project, separate
command and infrastructure projects, nullable reference types, analyzer
warnings treated as errors, and 377 passing tests in the last full run. The
best path is to strengthen those boundaries incrementally, not replace the
working CLI with a new framework or split every large file mechanically.

The strongest evidence points to four improvement areas:

1. **Large workflow handlers:** several files exceed 1,000 lines, including
   Store, VM, Sandbox, release, and Partner Center workflows.
2. **Dependency direction:** the initial graph had `DevCli.Commands`
   referencing `DevCli.Infrastructure`. Step 4 removed that edge; command
   contracts now live in Core and adapters remain in Infrastructure.
3. **Synchronous waits:** a source search found 214 `.GetAwaiter().GetResult()`,
   `.Wait()`, or `.Result` occurrences. Their behavior is not automatically
   wrong in a CLI, but they make cancellation, composition, and testing less
   direct.
4. **Repeated JSON handling:** a source search found 152 `TryGetProperty`
   occurrences. These are candidates for focused, schema-specific helpers;
   the count alone does not prove that every use should be abstracted.

Performance work should follow profiling. Browser, process, network, and
filesystem operations are likely to dominate many workflows; optimizing small
in-memory code without a baseline risks complexity without user-visible gain.

## 2. Current-state baseline

### Solution and dependency shape

The solution currently has four production projects and three test projects:

```text
DevCli.Core
  Pure models, project discovery, constants, process contracts, and path contracts

DevCli.Commands -> DevCli.Core
  Domain logic, validation, plans, and command-facing services

DevCli.Infrastructure -> DevCli.Core
  Process, browser, Store API, and host integrations

DevCli executable -> DevCli.Core, DevCli.Commands, DevCli.Infrastructure
  System.CommandLine tree, composition, and command handlers; supplies the
  portal-login probe to command policy

Tests: Core, Commands, and Infrastructure
```

The executable composes both command policy and infrastructure adapters.
`IProcessRunner` and `ProcessResult` are pure contracts in Core; process
execution remains implemented in Infrastructure. The Commands project no
longer references Infrastructure.

### Size and complexity signals

The following are source-file line counts measured in the current checkout.
File size is a prioritization signal, not proof that a file is defective.

| File | Approx. lines |
|---|---:|
| `src/DevCli/Program.Store.cs` | 1,831 |
| `src/DevCli/Program.cs` | 1,705 |
| `src/DevCli/Program.Vm.cs` | 1,546 |
| `src/DevCli/Program.Sandbox.cs` | 1,122 |
| `src/DevCli.Infrastructure/PortalSubmission.cs` | 1,118 |
| `src/DevCli/Program.Build.cs` | 1,039 |
| `src/DevCli.Infrastructure/PortalPricing.cs` | 1,012 |
| `src/DevCli/Program.Release.cs` | 969 |
| `src/DevCli.Commands/StoreShots.cs` | 718 |

`Program.cs` contains roughly 104 command-creation/action-binding sites. Keep
its command tree as the documented composition point; reduce handler weight
by extracting domain behavior rather than moving registrations indiscriminately.

### Quality and test baseline

- `Directory.Build.props` enables nullable analysis and .NET analyzers, sets
  `AnalysisLevel` to `latest`, and treats warnings as errors.
- `EnforceCodeStyleInBuild` is currently `false`; no `.editorconfig` was found
  in the repository scan.
- The last full test run passed **377 tests**: 42 Core, 267 Commands, and 68
  Infrastructure. The Infrastructure test project took about 50 seconds in
  that run; profile its slow tests before attempting to speed them up.
- The solution has no dedicated benchmark or architecture-test project.
- The parser, review-workflow, dependency-boundary, and first async-lifecycle
  slices are implemented as focused changes, separate from release work.

### Executed baseline (2026-12-05)

- Environment: .NET SDK `11.0.100`, building `net10.0` projects.
- `dotnet build DevCli.slnx -c Release`: passed, 0 warnings and 0 errors;
  measured wall time 0.9 seconds (single run).
- `dotnet test DevCli.slnx -c Release`: passed, 377/377 tests; measured wall
  time 52.65 seconds (single run).
- CLI contracts: `deco --version` exited 0 and printed
  `0.4.0+779fb32d7d3a836b675c99d12fdc6e0ece8f062d`; root, Store, and screenshot
  help exited 0. `deco version` without a subcommand exited 1 with a usage
  message.
- Screenshot fixture workflow: `StoreShotsFlowTests` passed 3/3 tests in a
  1.44-second test-host run (193 ms reported test duration).
- Offline Store-plan fixture workflow: `StoreContractPlanTests` passed 1/1
  test in a 1.37-second test-host run (103 ms reported test duration).
- The read-only `store listings` smoke command exited 1 because this CLI
  repository has no `Store/ListingSource` directory. This is a project-input
  limitation, not evidence of a command regression. No browser capture,
  Partner Center access, or release-candidate mutation was attempted.
- These are one-time local baselines, not performance claims. Fixture timings
  do not represent end-to-end UI capture or live Store submission latency.

### Step 1 validation (2026-12-05)

- Added screenshot-plan characterization cases for missing, null, and
  wrong-kind launch strings; filtering non-string environment values; and
  invalid or non-string step fields.
- The focused `ShotPlanV2Tests` run passed 16/16 tests.
- Reviewed existing coverage for retry behavior, timeout handling,
  cleanup-surviving status data, and canonical JSON output; those cases
  remain covered by the full suite.
- Release solution build passed with 0 warnings and 0 errors; the full suite
  passed 383/383 tests.

The Step 2 parser pilot's identical optional-string semantics are now
centralized in `StoreJson.ReadString` and reused by `StoreShots` and the
review workflow. The characterization tests cover valid, absent, null, and
wrong-kind values; broader cleanup remains limited to proven duplicates.

### Step 3 validation (2026-12-05)

- Extracted Store review input-gathering and artifact creation from
  `Program.Store.cs` into `StoreReviewWorkflow`, leaving the CLI handler as
  orchestration and output.
- Added a temp-repository test covering listing and release-note loading,
  unreadable-baseline skipping, latest usable baseline selection, matching
  pipeline-manifest inclusion, and generated review files.
- The focused parser/review test run passed 17/17; the Release solution build
  passed with 0 warnings and 0 errors; the full suite passed 384/384 tests.
- No live Store or current release files were used or changed.

### Step 4 dependency audit (2026-12-05)

- Moved the process-runner contract and result record to Core; the concrete
  process runner remains in Infrastructure.
- Moved pure SDK-tool discovery into Commands, centralized shared host paths
  in Core, and injected the portal-login probe from the executable.
- Removed the Commands project reference to Infrastructure. The executable
  still composes both projects; no new abstractions project was needed.
- Added portal-probe success/failure tests and moved SDK discovery tests with
  the code. Added architecture tests pinning the Core/Commands dependency
  direction. Focused seam tests passed 94/94 and architecture tests 2/2; the
  Release build passed with 0 warnings and 0 errors; the full suite passed
  388/388 tests.
- `dotnet list ... reference` confirms Commands references only Core, and a
  source scan found no remaining Infrastructure references in Commands.

### Step 5 async lifecycle pilot (2026-12-05)

- Converted `deco doctor` process probes and its optional portal-login probe
  to async calls. The command cancellation token now flows to process execution
  and portal polling; cancellation is not converted into a warning or browser
  fallback.
- `ProcessRunner` kills the full child-process tree on caller cancellation as
  well as timeout. Added focused cancellation tests for doctor probes and
  long-running child processes.
- Focused doctor/discovery tests passed 17/17 and process-runner tests passed
  6/6. The Release solution build passed with 0 warnings and 0 errors; the
  full suite passed 392/392 tests (283 Commands, 42 Core, 67 Infrastructure).
- A read-only `deco doctor --format json` smoke emitted all 10 checks and the
  existing status summary. It exited 1 because this machine's doctor probe
  reports no .NET 10 SDK; the runtime and other checks ran normally. No
  `--full` browser login or Store/release operation was run.

## 3. Prioritized findings

### P1 - Reduce workflow-handler responsibility

**Evidence:** multiple `Program.*.cs` handlers and infrastructure workflows
are 1,000-1,900 lines. Long files make stage ordering, failure handling, and
test seams harder to see.

**Direction:** retain the repository's partial `Program` organization and
public command tree. Move pure planning, parsing, and validation into small,
domain-named `DevCli.Commands` types. Keep orchestration explicit and split
large workflows only at real responsibility boundaries, such as a submission
stage or a discrete capture lifecycle.

**Avoid:** mechanical file splitting, generic "manager" classes, or rewriting
working workflows without characterization tests.

### P1 - Make integration boundaries easier to substitute

**Evidence (initial assessment):** the command project referenced
Infrastructure through four command modules; `IProcessRunner` was the only
production interface declaration found by the source scan.

**Step 4 result:** the project edge is removed. Process contracts are in Core,
the process and browser implementations remain in Infrastructure, and the
executable injects the portal-login probe. Pure SDK discovery now lives in
Commands.

**Maintain:** keep command-policy tests runnable with fakes and avoid adding
concrete infrastructure references back into Commands. Add new ports only
when a real external capability and a test seam require them.

### P2 - Make async work and cancellation explicit

**Evidence:** 214 synchronous wait-pattern matches were found in source,
concentrated in workflow handlers and integrations.

**Direction:** map each wait to its operation before changing it. Convert
long-running process, browser, and polling workflows in small slices to
async handlers; thread cancellation and timeouts through the operation and
process runner. Preserve command exit codes, progress output, and cleanup
semantics.

**Do not:** replace every synchronous call just to reduce a search count.
Some short, synchronous file or pure operations do not benefit from async.

### P2 - Consolidate repeated parsing at domain boundaries

**Evidence:** 152 `JsonElement.TryGetProperty` occurrences were found. Some
are repeated string/number conversions; others express different schema
rules and should remain explicit.

**Direction:** extract narrow helpers such as typed optional-string reads
only where call sites have identical missing, null, and wrong-type behavior.
Keep schema validation and error messages close to their domain. Add tests
for absent, wrong-kind, null, and valid values before widening a helper's use.

The `StoreJson.ReadString` helper is the current pilot: validate its behavior,
then apply the pattern only to other proven duplicates.

### P2 - Enforce a consistent style and architecture baseline

**Evidence:** compiler and analyzer warnings are already errors, but
code-style enforcement is disabled in build and no repository `.editorconfig`
was found. Dependency-direction tests now live in `DevCli.Commands.Tests`;
there is no separate architecture-test project.

**Direction:** establish formatting rules in `.editorconfig`, run
`dotnet format DevCli.slnx --verify-no-changes` in CI, and add architectural
dependency checks only for rules the team intends to preserve (for example,
Core must not reference Infrastructure). Introduce rules gradually and
baseline existing violations instead of mass-formatting the repository.

### P3 - Optimize only after measuring representative workflows

**Evidence:** there is no benchmark project or recorded performance
baseline. Many user-visible operations wait on external processes,
Partner Center, browsers, or file I/O.

**Direction:** measure end-to-end time and identify the slow stage first. Use
runtime diagnostics for CPU, allocations, and waits; use microbenchmarks only
for pure code shown to be material, such as large manifest processing or
image hashing. Keep benchmark dependencies out of production projects.

## 4. Staged implementation plan

| Step | Work | Validation and exit criteria | Status |
|---|---|---|---|
| **0. Baseline** | Record the current dependency graph, build/test results, CLI output/exit-code contracts, and representative timings for build, screenshot, and Store workflows. Keep the current `StoreShots.cs` edit isolated. | Baseline is reproducible; 0-warning Release build and all tests pass. No performance claim is made without a measurement. | **Complete**; actual listing smoke unavailable because this repo has no listing-source input. |
| **1. Characterization tests** | Add focused tests around high-risk workflow boundaries: parse/validation failures, retries, cancellation/timeout, cleanup, and stable JSON output. Prefer existing test projects and fixtures. | Tests fail before a regression and pass after it; tests do not require live Store access unless explicitly marked as integration tests. | **Complete**; parser edge cases added, existing retry/timeout/cleanup/JSON cases verified in the full suite. |
| **2. Small duplication cleanup** | Consolidate only identical JSON conversion, path resolution, and process-result handling. Keep helpers private or domain-local first; promote them only after a second real caller exists. | Behavior, error wording, and exit codes remain stable; no generic helper grows a large option surface. | **Pilot complete**; `StoreJson.ReadString` now serves two domain callers; broader cleanup pending evidence. |
| **3. Workflow decomposition** | Extract pure plans/validators and stage-specific collaborators from the largest Store, release, VM, and Sandbox handlers. Preserve `Program` as the composition/command-registration layer required by repository guidance. | Each extracted unit has narrow inputs/outputs and focused tests; command behavior remains covered by end-to-end or fixture tests. | **First Store review slice complete**; further decomposition remains incremental. |
| **4. Dependency seams** | Audit `Commands -> Infrastructure`; introduce ports for genuinely external capabilities and inject adapters at the executable boundary. Add dependency-direction tests for the agreed rules. | Core remains pure; command-domain tests use fakes; no abstraction is added without multiple meaningful consumers or a needed test seam. | **Complete**; Commands now references Core only, with architecture tests guarding the boundary. |
| **5. Async lifecycle** | Convert long waits and process/browser orchestration incrementally; propagate cancellation, timeouts, and cleanup through each path. | Cancellation and timeout tests prove child processes/sessions are handled safely; command exit codes and output remain compatible. | **First slice complete** for `deco doctor`; broader workflows remain pending. |
| **6. Performance pass** | Profile representative commands, optimize the measured bottleneck, and add isolated benchmarks for stable CPU-bound code only. | Before/after results include workload, hardware/runtime, mean/variance, and allocations where relevant; no broad "faster" claim without evidence. | Pending |
| **7. Continuous guardrails** | Add format verification, architecture checks, and test timing/reporting to CI. Continue zero-warning builds and full tests before release. | A clean checkout passes the same commands locally and in CI; live external tests remain opt-in and clearly labeled. | Dependency guard added in Step 4; formatting and CI integration pending. |

## 5. Recommended PR sequence

1. **Quality baseline:** formatting configuration, test boundaries, and a
   dependency map; no runtime changes.
2. **Parser pilot:** complete and test the current `StoreShots` extraction;
   apply only to adjacent schema readers with identical semantics.
3. **One workflow slice:** extract one pure plan/validator from the largest
   command handler; compare text/JSON output and exit codes.
4. **One integration seam:** inject one external dependency through a small
   port and test with a fake; use the result to decide whether an abstractions
   project is justified.
5. **Async/performance work:** only after workflow tests exist and profiling
   identifies a measurable bottleneck.

Keep each PR narrow enough to review, build, and revert independently. Do not
combine a version/release change with unrelated architecture movement.

## 6. Success measures

- Zero warnings and errors from `dotnet build DevCli.slnx -c Release`.
- All tests pass from `dotnet test DevCli.slnx -c Release`; test categories
  clearly distinguish pure unit tests from host/integration tests.
- No command behavior changes without explicit approval and updated contract
  tests.
- Core stays free of process, browser, network, and host side effects.
- Large workflows become stage-oriented and testable without one giant method;
  line count alone is not the success metric.
- Repeated parsing and orchestration are centralized only when semantics are
  genuinely shared.
- Performance changes include reproducible before/after evidence.
- The repository remains understandable to a contributor who only needs to
  work on one command domain.

## 7. Research references

- [Common .NET application architectures](https://learn.microsoft.com/en-us/dotnet/architecture/modern-web-apps-azure/common-web-application-architectures)
  - Supports logical separation of concerns as applications grow. This plan
    applies the layering principle, not the web-app or microservices structure.
- [.NET code analysis overview](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/overview)
  - Documents SDK analyzers for code quality, design, performance, and style;
    analyzer severity can be configured incrementally.
- [`dotnet format`](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-format)
  - Formats and analyzes using repository style settings and supports
    `--verify-no-changes` for CI checks.
- [.NET diagnostics tools overview](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/)
  - Recommends profilers and runtime instrumentation for CPU, memory, logs,
    metrics, and traces rather than guessing at bottlenecks.
- [BenchmarkDotNet getting started](https://benchmarkdotnet.org/articles/guides/getting-started.html)
  - Recommends running benchmarks in Release and provides repeatable
    measurements and diagnosers for allocations and other costs.
