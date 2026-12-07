# `deco` & Release Pipeline — Agent Feedback and Improvement Spec

Context: Formixa `1.0.2` (`1.0.2.0`) Microsoft Store release (`9P6W3CDKNPMH`, submission `1152921505702629214`, commit `721cd72`), executed on Windows with `deco`, `msstore`, `pwsh` 7, and `Scripts/portal/submit.mjs`.

This document is written for AI agents and `deco` maintainers: concrete friction points encountered during a real Store release, why `deco` had to be bypassed in places, and specific changes that would make future releases single-tool, resumable, and agent-safe.

---

## 1. Blockers & Friction Faced

### 1.1 `deco store portal` lacks `--engine` and `--submission-id`
- **What happened**: `Scripts/portal/submit.mjs` supports `--engine edge|cloak` and `--submission-id <id>`, but `deco store portal --help` does not expose either flag.
- **Impact**: An agent cannot use `deco store portal` to:
  1. Switch engines when `cloak` fails on Partner Center's workspace (`--engine edge`), or
  2. Resume an existing `PendingCommit` draft (`--submission-id <id> --skip-packages`).
- **Result**: Both the release handoff and execution had to bypass `deco` and invoke `node Scripts/portal/submit.mjs` directly.

### 1.2 `deco store portal --help` contradicts `submit.mjs` on `--auto-confirm`
- **What happened**: `deco store portal --help` states:
  `--auto-confirm: Auto-confirm checkpoints (final review still prompts).`
  In reality, `Scripts/portal/lib.mjs` (`checkpoint(..., { autoConfirm, final: true })`) auto-passes the final review when `--auto-confirm` is set, and omits `process.stdin.isTTY` failure only when `--auto-confirm` is passed.
- **Impact**: Agents running in non-TTY tool shells cannot interactively type `YES` at `FINAL REVIEW`. The `--help` text misleads an agent into thinking `--auto-confirm` will still pause for human review.

### 1.3 `submit.mjs` did not verify/restore `DevStudio` ("Developed by")
- **What happened**: `msstore submission get` revealed `en-us` `BaseListing.DevStudio` was `"Fully local: you control saving, originals never change implicitly."` (product feature #8's text from an earlier run), while `es-es` and `fr-fr` were `"fettah"`. `submit.mjs` verified `Description`, `ShortDescription`, `ReleaseNotes`, `Features`, and `Images`, but ignored `DevStudio`.
- **Impact**: Without manual `msstore` inspection, `en-us` would have certified with a feature bullet in the **Developed by** field.
- **Fix applied locally**: `Scripts/portal/submit.mjs` now checks/restores `Developed by` to `fettah` and asserts `cur.devStudio === 'fettah'` in `verifyLocaleViaApi`.

### 1.4 Submission Options `Save` redirects to `/overview`, breaking `readMode()`
- **What happened**: After clicking `Save` on `/submissions/<id>/options` to switch `TargetPublishMode` to `Immediate`, Partner Center redirected to `/overview`. `submit.mjs` then ran `readMode()` on `/overview`, found no radio buttons, and aborted at step `9/11` (`Publish mode unreadable`) after ~24 minutes of listing/screenshot work.
- **Fix applied locally**: `submit.mjs` now reloads `optionsUrl` if `!/options/i.test(page.url())` before calling `readMode()`.

### 1.5 `Test-StoreShotManifest` / `deco store shots` fails on untracked docs
- **What happened**: `StoreShots.psm1` (`Get-StoreShotContext`) hashes `git status --porcelain --untracked-files=all` and all untracked file hashes into `gitStatusSha256`. Adding `docs/V1.0.2-RELEASE-HANDOFF.md` after capturing screenshots caused `Test-StoreShotManifest` to throw `Screenshot provenance is stale: commit, worktree, plan, harness, or app binary changed.`
- **Impact**: Any post-capture handoff note, log, or doc in the repo invalidates the approved screenshot manifest even though no app code, binary, listing, or screenshot changed.

### 1.6 `StoreShots.Tests.ps1` fails under Windows PowerShell 5.1
- **What happened**: Running `Scripts\Test-ReleasePipeline.ps1` under `powershell.exe` (5.1) failed 2 tests in `StoreShots.Tests.ps1` because `ConvertTo-Json @()` returns `$null` in PS 5.1 (`Get-StoreShotJsonSha256` -> `ArgumentNullException`). Under `pwsh` (7+), all 152/152 tests pass.
- **Impact**: Agents defaulting to `powershell` see false test failures.

### 1.7 No single structured status/preflight view of the remote draft
- **What happened**: `deco` had no single command to inspect the full remote `PendingCommit` draft (`Id`, `Status`, `TargetPublishMode`, `ApplicationPackages`, per-locale `DevStudio`/`ReleaseNotes`/`Images` IDs & filenames, `LastPublishedApplicationSubmission`).
- **Impact**: Had to run `msstore submission status`, `msstore apps get`, `msstore submission get`, and `msstore submission getListingAssets` separately and parse 400-line JSON dumps.

---

## 2. High-Value Improvements for `deco` (Agent-Optimized)

1. **Full CLI parity in `deco store portal`**:
   - Forward `--engine <edge|cloak>`, `--submission-id <id>`, and `--locales <csv>` (e.g. `--locales es-ES,fr-FR` for resuming partial multi-locale runs).
   - Fix `--auto-confirm` help text to accurately state that it passes `FINAL REVIEW` too, and add a `--stop-before-submit` flag for agents/humans who want a dry-commit review without TTY prompts.
2. **Add `deco store inspect --store-id <id> --format json`**:
   - Aggregate `msstore apps get` + `msstore submission get` into one compact, deterministic JSON summary:
     - `pendingSubmissionId`, `status`, `targetPublishMode`, `lastPublishedId`
     - `packages[]` (`fileName`, `version`, `architecture`, `fileStatus`)
     - `locales[tag]` (`descLen`, `shortLen`, `featuresCount`, `releaseNotesPrefix`, `devStudio`, `images[]`)
     - `diffAgainstLocal`: boolean/list of mismatches vs `Store/ListingSource` and `Releases/Store/<version>/screenshots`.
3. **Make `submit.mjs` truly idempotent & resumable per locale**:
   - Emit per-locale and per-screenshot JSONL events in `--progress-json` (not a single 20-minute `listing text` event).
   - Add `--skip-matching-locales` or check `apiBaseline` before editing: if a locale's text + `DevStudio` + ordered screenshot filenames already match the approved local source (and weren't flagged for replacement), allow skipping re-upload safely.
   - Read `DevStudio` / publisher display name from config (`.devcli.json` / `publish-release.config.json`) rather than hardcoding, and always verify it in `verifyLocaleViaApi`.
   - Always verify `optionsUrl` after `Save` by reloading `optionsUrl` if Partner Center redirects to `/overview`.
4. **Fix screenshot provenance scope in `StoreShots.psm1` & `deco store shots`**:
   - Exclude non-build/non-listing docs (e.g. `docs/*.md` or untracked markdown handoffs) or scope `gitStatusSha256` to build/app/listing/harness paths (`Formixa.csproj`, `Pages/`, `Services/`, `ViewModels/`, `Assets/`, `Store/`, `Tests/UI/StoreShotsTests.cs`).
   - Fix `Get-StoreShotJsonSha256` for PS 5.1 (`if ($null -eq $json) { $json = '[]' }`) or require/re-exec in `pwsh` inside `Test-ReleasePipeline.ps1`.
   - Resolve the `deco store shots` wrapper stale-provenance mismatch with `StoreShots.psm1`.
5. **Pre-submit `deco release store --check` gate**:
   - One read-only command returning exit code `0` or structured JSON diagnostics covering: git/version sync, build/test status, `deco store listings --require-approval`, screenshot manifest + approval receipt, `.msixupload` presence, and remote Partner Center draft state (`PendingCommit` vs `Certification` vs none).

---

## 3. Agent Quick-Reference (Current Reality)

- **Always use `pwsh`**, not `powershell`, for `Scripts\Test-ReleasePipeline.ps1` and `StoreShots.psm1`.
- **Inspect before touching Partner Center**: run `msstore submission status <storeId>` and `msstore submission get <storeId> --output-stream stderr` first; verify `Status == PendingCommit`, `TargetPublishMode`, `DevStudio`, and per-locale `Images` / `ReleaseNotes`.
- **Never use `msstore submission update`** for Formixa (advanced pricing model; use Partner Center Portal via `submit.mjs` / `deco store portal`).
- **Resuming a draft**: pass `--submission-id <id> --skip-packages` (and `--skip-shots` only if `msstore submission get` confirms all 3 locales already have the exact 8 approved filenames in order).
- **Publish mode**: verify user intent (`Immediate` = auto-publish after certification; `Manual` = hold for manual "Publish now").
