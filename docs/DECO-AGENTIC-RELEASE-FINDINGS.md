# `deco` Store Release: Agentic Readiness Findings

This note records friction from the Formixa 1.0.0 Store release and concrete
opportunities to make `deco` safer and more autonomous. It separates directly
observed behavior from work that still requires a person. It is not a claim that
every proposed improvement is already supported by `deco`.

## Release context

- Repository: `Fettah010/Formixa`; Store product ID withheld.
- Package: `Releases\Msix\<app>_<version>_multi.msixupload`.
- Submission identifier withheld; publish mode: **Manual**.
- The package was staged on an existing pending submission. The submission
  completed the Portal flow and was observed in `PreProcessing` immediately
  afterward; that is not the same as certification or Store publication.
- Portal verification confirmed the locale descriptions and screenshots, the
  unchanged base price and market overrides, and Manual publish mode.
- WACK reported `OVERALL_RESULT: PASS` while two optional subtests reported
  `FAIL`. Details are recorded below; do not summarize this as every subtest
  passing.

## Friction observed

### 1. WACK path handling depended on the caller's working directory

Commands were attempted from different directories:

```powershell
deco wack --package Releases\Msix\App.msixbundle
```

From `C:\Windows\System32`, the relative path was not found. From the repository
root, the same relative path reached WACK, but `appcert` reported that the
package did not exist. Passing the full absolute package path did run WACK and
produced a report.

**Agentic improvement:** resolve the package path in the CLI, print the
normalized absolute path and current directory before execution, and fail in
preflight with a specific path-resolution error. If possible, accept paths
relative to the project root rather than the shell's incidental current
directory.

### 2. WACK's top-level result obscured failing subtests

The report contained `OVERALL_RESULT="PASS"` but these optional tests failed:

- **General metadata correctness:** WebView2 types referenced by
  `Microsoft.UI.Xaml.winmd` were not found / were reported as non-WinRT types.
- **Blocked executables:** process-launch API references were reported in
  bundled runtime/dependency files and app assemblies, including Kestrel,
  Tesseract, OpenCvSharp, Windows App Runtime, PDFsharp, Sentry, and Formixa.

The output said “WACK PASSED overall” and then printed the failed tests. This
is ambiguous for an agent deciding whether a release gate passed.

**Agentic improvement:** return a structured result with overall status,
required/optional test counts, failed test names, and report path. Offer
explicit policies such as `strict` (any failure blocks), `required-only`, or
`report-only`; never silently treat an optional failure as green. Distinguish
“WACK completed” from “all checks passed” in exit codes and summaries.

### 3. Portal authentication and browser handoff were slow and fragile

The Portal driver initially could not verify the saved profile's session. It
opened a visible login-assist window, then tried three headless handoffs. Each
handoff waited through repeated checks before ultimately continuing in a
visible browser. This added roughly eleven minutes before the release flow
could proceed. Partner Center also intermittently displayed sign-in-only
navigation links even while the submission sections eventually rendered.

**Agentic improvement:** expose an explicit authentication state and a
bounded resumable pause. Tell the operator exactly which window/profile needs
action, wait for a verified signal, then continue with the same submission
state. Avoid repeating long fixed polling cycles when a visible session is
already available. Record whether the active session is headed or headless.

### 4. Partner Center navigation did not consistently follow the expected route

The Store Listings navigation click sometimes returned to the product overview.
The driver recovered through the submission's own navigation and the
submission-specific route, but the flow emitted a long diagnostic inventory
and still encountered sign-in walls during locale transitions.

**Agentic improvement:** before each action, assert the current submission ID
and section; prefer routes discovered from the active submission over
product-level navigation. On a route mismatch, capture the intended/actual
route and offer a bounded recovery rather than silently continuing from an
ambiguous page.

### 5. A driver defect was only discovered at the final gate

After successfully saving and reading back listings, screenshots, and prices,
the run stopped at the publish-mode stage with `ensureSession is not defined`.
The helper had been replaced by `ensurePortalSession`, but two call sites had
not been updated. A code fix and regression test were needed before retrying.
The retry then completed.

**Agentic improvement:** add a no-browser static validation/lint step for
undefined identifiers and run it before opening Partner Center. Exercise the
full stage sequence against a mocked Portal or recorded fixture, including
publish-mode and submit stages, before release-day execution.

### 6. The final submission was a separate, consequential boundary

The workflow required exact draft selection, package reuse, price verification,
locale read-back, publish-mode verification, a final review checkpoint, and a
submission action. The release was intentionally configured as **Manual**.
After submission, the observed state was only `PreProcessing`; certification
and publication were not finished in this run.

**Agentic improvement:** represent each boundary explicitly in CLI output and
machine-readable state: `draft-edited`, `ready-for-review`, `submitted`,
`preprocessing`, `certification`, and `published`. Require a human decision
only at policy-defined boundaries, persist the exact submission ID and checks
already completed, and provide a safe status/resume command that does not
replay completed writes.

## Work that still needed a person

These are observed or inherent human handoffs, not claims that `deco` has no
automation for them:

1. **Microsoft sign-in and MFA:** the operator must authenticate in the visible
   Microsoft window. Credentials and second factor should remain user-entered.
2. **Screenshot approval:** capture/review/approval is a human quality gate.
   The release used the already-prepared v1.0.0 locale screenshot sets; this run
   did not recapture or visually approve them.
3. **Store copy and publication decisions:** descriptions, release notes,
   price, and whether publishing is Immediate or Manual are product-owner
   decisions. Automation can validate presence/consistency, not invent consent.
4. **WACK failure disposition:** a human must decide whether optional failures
   are acceptable for a particular release. A top-level PASS alone is not
   enough evidence to make that decision.
5. **Certification and rollout monitoring:** submitting the package does not
   certify or publish it. The submission was observed in `PreProcessing`;
   someone or a reliable poller must continue checking until a terminal
   certification/publication state and surface any Store requests.
6. **Exceptional recovery:** if browser state, price data, or asset read-back
   differs from the expected baseline, the safe action is to stop and request
   review rather than guess or retry a destructive edit.

## Suggested `deco` agent-facing contract

For a release command to be dependable in unattended agent workflows, it should
provide:

- A project-root-aware `--dry-run` that resolves every input path and reports
  the exact package, version, submission ID, locales, screenshot counts, price
  policy, publish mode, and actions that would write to Partner Center.
- A machine-readable result (JSON) alongside concise human output, with
  stable stage names, evidence paths, explicit skipped/failed/blocked states,
  and a nonzero exit code for failed required gates.
- A resumable state file keyed by the exact Store submission ID; completed
  stages should be verified before reuse, and retries must not duplicate
  uploads or overwrite a different draft.
- A clear separation between reversible draft edits and irreversible or
  externally consequential actions such as submitting, selecting Immediate
  publication, or publishing.
- Bounded authentication waits and actionable instructions when user sign-in
  is required, without logging credentials, tokens, or sensitive browser
  storage.
- A policy-driven WACK verdict that reports optional failures instead of
  collapsing them into an unexplained PASS.
- A final status command that polls the exact submission and distinguishes
  pending, preprocessing, certification, rejected/action-required, certified,
  and published states.

## Evidence and follow-up

The observed Portal failure was fixed and committed as `19d3e16`
(`fix: harden Store Portal submission`). The fix replaced stale
`ensureSession` calls with the declared session-refresh helper and added a
regression assertion. The repository build, unit tests, portal self-test, and
Portal Pester tests passed before the release retry.

The WACK XML report used for the findings was stored in the user's local
temporary directory. The submission manifest is
`Releases\Msix\portal-manifest.json`; it records the exact submission and
gates completed by the driver.
