# Headless Partner Center API Reversal — Live Implementation Tracker

**Plan:** [`HEADLESS-API-REVERSAL-PLAN.md`](./HEADLESS-API-REVERSAL-PLAN.md)  
**Target Release:** `deco v0.10.0+` (`.NET 11` / `net11.0`, baseline `v0.9.0`)  
**Discovery Tool:** `reverse-api-engineer` `v0.19.0` (dev-time only — **never** shipped or invoked by `deco` at runtime)  
**Last Updated:** `2026-12-28`

---

> [!IMPORTANT]
> **AGENT / HUMAN HANDOFF BRIEF — START HERE**
>
> **Current Status:** **Phase 0 complete**, **Phase 1 & Core/Commands/Infrastructure foundations built & tested (`626/626` green, `0` warnings)**. **Capture `93b730767147`** (read-only sweep) and **Capture `033c0c39a14c`** (write trace) analyzed; `portal-trace-1798423038082.zip` (live `portal-price --apply` trace) also analyzed. Read endpoints for submissions/draft-create/validate, pricing/availability, languages/listings/screenshots, and packages are implemented in `PartnerPortalClient` with sanitized fixtures/tests; `store portal-auth` populates the DPAPI session-cookie cache and silently renews it from the persistent browser profile; `store inspect --engine api|auto` reads the draft headlessly through the portal API (zero browser windows) and was verified live on store `9P6W3CDKNPMH` / submission `1152921505702854178`. Implemented writes: **options save** (`PUT …/submissions/{id}/properties`), **package upload/commit** (xfus create → `upload.xboxlive.com` initialize → Azure block PUTs → continue → commit → package poll), and **base-price save via the browser driver** (`store portal-price --apply` verified live: `EUR - France` / `€ 2,99`, `saved: true`; the save is `POST …/availability/api/product/{storeId}/submissions/{submissionId}?version=2` with the full availability model). The pricing save was captured in the live portal trace; listing save, screenshot upload/delete/reorder, package delete and submit remain uncaptured and still fail loudly with `partner-api-not-captured`.  
> **Blocked Only On:** Interactive authenticated browser HAR capture of the **remaining write mutations** (listing save, shots upload/delete/reorder, package delete, submit). `rae engineer` still fails with `Not logged in · Please run /login`; HAR analysis is performed directly from the captured files.  
> **Do NOT guess Partner Center internal URLs, OAuth client IDs, or write JSON schemas before capturing real HARs.**
>
> **What's Left (in order):**
> 1. **Unblocked client work (no new capture needed):**
>    - Implement `GetPriceTierCatalogAsync` from the captured `GET /en-us/dashboard/availability/api/products/{storeId}/pricerdropdownselections?collection={PriceTable}&marketCode={cc}&scheduleDateTime=…` response (393 tiers; `Tier` = base/wholesale, `Retail` = localized tax-inclusive retail, `Vat`) with a sanitized fixture; this supersedes the unverified `priceoptions` route.
>    - Implement `SetPricingDraftAsync` from the live trace's save body (full availability model with `PricingV3.PriceGroups[].Schedules[]`: `RevisionTierId`, `RetailPrice`, `LocalizedRetailPrice`) + sanitized fixture + tests.
>    - Tighten `PortalPricing.SaveAsync` saved-signal detection (last live run logged `no saved toast seen` even though read-back confirmed the save; success is currently verified only by read-back).
>    - Extend `PortalSession`/routing so `--engine api` is the default once the above methods exist, keeping `cloak`/`edge` explicit fallbacks (`store portal-price`/`price`/`pricing` → `IPartnerPortalClient`).
>    - Phase 5 gates: full offline `MockHttpMessageHandler` suite, live read-only canary with zero browser windows, controlled draft canary (`--stop-before-submit`), `docs/DEVCLI-PLAN.md` verification log, version bump `v0.10.0`, tag + CI release workflows.
> 2. **Human capture (one follow-up write HAR on a discardable test draft):** click **Save on Store listings (en-US + fr-FR)**, **delete/upload/reorder screenshots**, **delete a stale package**, and **Submit for certification**; keep the browser open until `capture saved`.
>    - Unblocks `UpdateLocaleListingAsync` (`POST nonjaguarlistings`), `UploadScreenshotAsync`/`DeleteScreenshotAsync`/`ReorderScreenshotsAsync` (`listingasset` + `files/fileupload`), `DeleteStalePackageAsync` (package DELETE), and `SubmitDraftAsync` (submit POST + response states).
> 3. **Next Agent after capture:** extract the remaining write endpoints/payloads into sanitized fixtures under `tests/DevCli.Infrastructure.Tests/Fixtures/PartnerCenter/`, implement the remaining `PartnerPortalClient` mutations, then wire `--engine api` default and run the live read-only/controlled-draft canaries.

---

## 1. Phase Progress Overview

| Phase | Scope | Status | Progress | Blocking Dependency |
|---|---|---|---|---|
| **Phase 0** | Install `rae`, configure `.gitignore` & fixture isolation | **DONE** | `100%` | None |
| **Phase 1** | Core models, redaction, remediation, DPAPI cache, HTTP auth handler, `portal-auth --status`, Capture 0 analyzed | **IN PROGRESS** | `85%` | Live refresh implementation (`AuthContext` + `Msal`/cookie wiring) |
| **Phase 2** | Capture Partner Center workflows (`Draft`, `Options`, `Pricing`, `Listings`, `Shots`, `Packages`) | **PARTIAL (read sweep + options/package write trace captured)** | `55%` | Follow-up write HAR capture (pricing/listing save, shots, delete, submit) |
| **Phase 3** | Generate C# DTOs via `rae engineer` & save sanitized offline fixtures | **PARTIAL (read + options/package fixtures + tests)** | `55%` | Follow-up write HAR capture for remaining mutation schemas |
| **Phase 4** | Implement `PartnerPortalClient`, silent refresh, and wire `--engine api` default (`--engine cloak\|edge` fallback) | **PARTIAL (read client + options/package writes + refresh)** | `55%` | Remaining write endpoints + CLI routing |
| **Phase 5** | Full `MockHttpMessageHandler` suite, read-only canary, controlled draft canary, release gate | **PARTIAL (foundation + read client tests green)** | `35%` | Phase 4 completion |

---

## 2. Detailed Checklist (For Multi-Agent Execution)

### Phase 0 — Tooling & Hygiene
- [x] Install `reverse-api-engineer[manual]` (`v0.19.0`, schema version `1`, `playwright 1.66.1`, `playwright-stealth 2.0.3`) at `D:\Users\Morgan\.local\bin\reverse-api-engineer.exe`.
- [x] Harden [`.gitignore`](../.gitignore) to exclude `*.har`, `*.har.json`, `.reverse-api/`, and `reverse-api-captures/`.
- [x] Create redacted fixture placeholder [`tests/DevCli.Infrastructure.Tests/Fixtures/PartnerCenter/.gitkeep`](../tests/DevCli.Infrastructure.Tests/Fixtures/PartnerCenter/.gitkeep).
- [x] Added `D:\Users\Morgan\.local\bin` to Windows user `PATH` via `uv tool update-shell`.

### Phase 1 — Pure Contracts, Security Redaction, DPAPI Cache & Auth Capture
- [x] **Pure Core models & guards** in [`src/DevCli.Core/PartnerPortalModels.cs`](../src/DevCli.Core/PartnerPortalModels.cs):
  - `PartnerApiSurface` + `PortalVsApiBoundary.EnsureNotSplitBrain(...)` (`AGENTS.md` Rule 9 enforcement)
  - `PartnerAuthMethod`, `PartnerAuthState` (non-secret status with 2-min expiry skew)
  - `PartnerPublishMode`, `PartnerPriceTier`, `PartnerPriceTierCatalog`, `PartnerMarketOverride`, `PartnerPricingDraft`
  - `PartnerLocaleListingPatch` (explicit `DevStudio`), `PartnerRemoteAsset`, `PartnerShotPlan`, `PartnerSubmissionOverview`, `PartnerPackageStatus`
  - `PartnerSecretRedactor.Redact(...)` (`Bearer`, `Cookie`, `Set-Cookie`, Azure SAS params, JSON secrets)
  - Added `CliPaths.DefaultPartnerAuthCachePath(appId)` in [`src/DevCli.Core/CliPaths.cs`](../src/DevCli.Core/CliPaths.cs).
- [x] **Pure Command planners & remediation** in [`src/DevCli.Commands/Portal/PartnerPortalPlanning.cs`](../src/DevCli.Commands/Portal/PartnerPortalPlanning.cs), [`PortalRemediation.cs`](../src/DevCli.Commands/Portal/PortalRemediation.cs), and [`DoctorChecks.cs`](../src/DevCli.Commands/DoctorChecks.cs):
  - `PartnerPriceCatalogMatcher.TryParseAmount` / `MatchTier` (comma/dot decimals + `--allow-free` block)
  - `PartnerShotPlanner.BuildPlan` (filename + SHA-256 diff -> keep/delete/upload/reorder)
  - `PartnerListingPlanner.LocalesMatch` / `ComputeFieldChanges` (normalized text, `Features[]`, and `DevStudio` verification)
  - `DoctorChecks.PortalProfile` recognizes both DPAPI API auth cache (`partner-auth.dat`) and legacy browser `portal-profile`
  - Added remediation keys: `partner-auth-expired`, `partner-auth-interactive-blocked`, `partner-api-drift`, `portal-api-split-brain`, `partner-tier-not-found`, `partner-rate-limited`.
- [x] **Infrastructure cache, resilience, auth handler & blob upload** in `src/DevCli.Infrastructure/PartnerPortal/`:
  - [`PartnerAuthContracts.cs`](../src/DevCli.Infrastructure/PartnerPortal/PartnerAuthContracts.cs) (`PartnerAuthSecretPayload`, `IPartnerAuthProvider`)
  - [`DpapiPartnerAuthCache.cs`](../src/DevCli.Infrastructure/PartnerPortal/DpapiPartnerAuthCache.cs) (`ProtectedData.Protect` CurrentUser encryption, fast-fail `<1s` exit `2` when missing/expired, zero browser popups)
  - [`PartnerAuthHttpHandler.cs`](../src/DevCli.Infrastructure/PartnerPortal/PartnerAuthHttpHandler.cs) (`DelegatingHandler` injecting Bearer / Cookies / CSRF headers per request from `IPartnerAuthProvider`)
  - [`PartnerHttpResilience.cs`](../src/DevCli.Infrastructure/PartnerPortal/PartnerHttpResilience.cs) (`429 Retry-After` + `502/503/504` backoff, `404/410/422` -> `partner-api-drift`, scrubbed errors)
  - [`PartnerBlobUploader.cs`](../src/DevCli.Infrastructure/PartnerPortal/PartnerBlobUploader.cs) (`PUT` BlockBlob streaming upload with `x-ms-blob-type: BlockBlob`)
  - [`IPartnerPortalClient.cs`](../src/DevCli.Infrastructure/PartnerPortal/IPartnerPortalClient.cs) (`CancellationToken`-aware interface for all Phase 4 portal operations)
- [x] **CLI `--status` & `--logout` cache wiring** in [`Program.Tree.Store.cs`](../src/DevCli/Program.Tree.Store.cs) and [`Program.Store.Portal.cs`](../src/DevCli/Program.Store.Portal.cs):
  - `deco store portal-auth --status [--format json]` checks both DPAPI API cache and legacy browser profile without launching any browser.
  - `deco store portal-auth --logout [--dry-run]` wipes both legacy profile and `partner-auth.dat`.
- [x] **Unit test coverage for Phase 1 foundations:**
  - [`PartnerPortalModelsTests.cs`](../tests/DevCli.Core.Tests/PartnerPortalModelsTests.cs)
  - [`PartnerPortalPlanningTests.cs`](../tests/DevCli.Commands.Tests/PartnerPortalPlanningTests.cs)
  - [`PartnerPortalInfrastructureTests.cs`](../tests/DevCli.Infrastructure.Tests/PartnerPortalInfrastructureTests.cs)
- [x] **Capture 0 (Auth HAR — `d74603fefbf1`):** Recorded full sign-in to `https://partner.microsoft.com/dashboard`:
  - Entry gateway: `GET /en-us/aad?action=signin&resource=797f4846-ba00-4fd7-ba43-dac1f8f63013&returnPath=/en-us/dashboard`
  - OIDC `form_post` client `fabfbdc4-5751-471c-ac43-3826fa1afc31` → `POST /aad/authPostGateway` sets `.AspNetCore.Cookies`, `.AspNetCore.CookiesC1`, `.AspNetCore.CookiesC2`
  - `GET /api/user/authworkspaceinfo[?sellerID=...]` returns workspaces (incl. `/en-us/dashboard/apps-and-games/overview`)
  - `GET /en-us/api/user/AuthContext` mints 4 bearer JWTs (~77–90 min TTL): `msGraphToken`, `partnerCenterAppToken` (`aud=fa3d9a0c-3fb0-42cc-9193-47c7ecd2edbd`), `partnerApiToken` (`aud=https://api.partner.microsoft.com`), `armToken` (`aud=https://management.azure.com/`).
  - Internal `/dashboard/.../api/...` XHRs observed in Capture `93b730767147` authenticate with the `.AspNetCore.Cookies*` session cookies (no `Authorization` header); stable headers include `Accept: application/json, text/plain, */*` and, on product APIs, `x-product-type: Application` + `x-product-features: ""` (`ms-contract-version: 1.0` on packageset APIs).
- [x] **DPAPI cache population from interactive login:** `deco store portal-auth` now captures the `partner.microsoft.com` session cookies (`.AspNetCore.Cookies*`, `SellerId`, …) plus `/api/user/AuthContext` via `PortalSession` → `PartnerAuthSession.PayloadFromLogin(...)` → DPAPI-protected `partner-auth.dat` (`PartnerAuthMethod.SessionCookies`; `ExpiresAtUtc` stays `null` because the short-lived AuthContext bearer JWTs are not used for internal XHRs — no artificial 80-minute expiry). `store portal-auth --format json` reports `apiCacheSaved`/`apiCachePath`/`apiCacheError`. Covered by `PartnerAuthSession_*` tests.
- [x] **Silent session renewal (no repeated logins):** `PartnerAuthRefresh.RefreshFromProfileAsync` reuses the persistent `portal-profile` headlessly to re-capture cookies (`PortalSession` checks login immediately and fails fast on a login wall in headless mode); `RefreshingPartnerAuthProvider` wraps the DPAPI cache, refreshes once under a semaphore when cache is missing/expired, and saves the fresh payload; `PartnerAuthHttpHandler` detects 401/403 **and** login-page HTML redirects, refreshes once, and retries the request. `deco store portal-auth` first tries a headless silent refresh when the profile exists instead of reopening a visible login window. Covered by `RefreshingPartnerAuthProvider_*` and `PartnerAuthHttpHandler_*` tests.
- [x] **Wire the refreshing provider into a CLI API transport:** `PartnerPortalClientFactory.CreateForApp(appId)` builds `RefreshingPartnerAuthProvider.ForApp` + `PartnerAuthHttpHandler` + `PartnerPortalClient`; `deco store inspect` now supports `--engine api` / `--engine auto` (auto prefers the cached/refreshable Portal API and falls back to msstore only when no portal auth exists), using headless `GetSubmissionOverviewAsync`/`GetListingsAsync`/`GetScreenshotsAsync`/`GetPackageStatusAsync` and the pure `StoreInspect.FromPartnerApi` builder. Covered by `Factory_WiresAuthCookiesAndResilienceIntoPortalClient` and `FromPartnerApi_BuildsSummaryAndDiffsFromHeadlessPortalReads`.
- [ ] **Add a `doctor --workflow store-portal` cache/silent-refresh check** (non-refreshable `DpapiPartnerAuthCache` still fails fast with `partner-auth-expired` exit `2`).

### Phase 2 — Partner Center Workflow Captures
- [x] **Capture 93b730767147 (read-only sweep — 81,661,884-byte HAR, 1,439 entries):** Product nav, submissions list/detail, draft create (`invoke?linkRel=update`), validate POST/GET polling, availability/pricing GET, manage languages, `nonjaguarlistings` GET, and `packagesets` GET captured. Fixtures sanitized and read parsers implemented. **No save/upload/delete mutations were emitted by the SPA during this capture** (only POSTs were auth gateway, cookie beacon, `validate`, `invoke?linkRel=update`, and copilot searchterms).
- [x] **Capture 033c0c39a14c (write trace — 66,842,654-byte HAR, 1,265 entries):** Options save (`PUT /en-us/dashboard/product/api/{storeId}/submissions/{submissionId}/properties`), formalwarning check (`POST …/storelistinglocalization/formalwarning`), package create (`POST /dashboard/product/packages/api/v2.0/packages?packageSetId=PS-{submissionId}&storage=xfus`), upload initialize/continue (`upload.xboxlive.com/api/v2/assets/{xfusId}/…`), Azure block PUTs (`comp=block&blockid=…`), package commit (`POST …/packages/{packageId}/commit`), and package status polling (`GET …/packages/{packageId}`) captured. Also `nonjaguarlistings` GETs for 3 language IDs. Pricing save, listing save, screenshot mutations, package delete and submit were not triggered.
- [ ] **Capture 1 (Draft & Options):** *Partial via `93b730767147` + `033c0c39a14c`* — submissions list/detail, draft creation, validation polling and `Submission options` (`Immediate`/`Manual`) **save** captured; `Submit for certification` POST still pending.
- [ ] **Capture 2 (Pricing & Tiers):** *Partial via `93b730767147` + live `portal-price --apply` trace (`portal-trace-1798423038082.zip`)* — availability GET (`?version=2`) captured (default price group, `PricingV3`, `DomainData.Markets` → currency mapping, `IsAdvancedFeatureEnabled`); **Save draft** captured as `POST /en-us/dashboard/availability/api/product/{storeId}/submissions/{submissionId}?version=2` with the full availability model (`PricingV3.PriceGroups[].Schedules[].RevisionTierId/RetailPrice/LocalizedRetailPrice`) plus `POST …/products/{storeId}/pricegrouppreview/{availabilityId}?version=2`; currency/tier catalog endpoint (`priceoptions`) still unverified — the live UI reads tiers from `GET /en-us/dashboard/availability/api/products/{storeId}/pricerdropdownselections?collection=Agency&marketCode={cc}&scheduleDateTime=…` (393 tiers, `Tier` = wholesale, `Retail` = localized retail, `Vat`).
- [ ] **Capture 3 (Listings & DevStudio):** *Partial via `93b730767147` + `033c0c39a14c`* — `managelanguages` + `nonjaguarlistings` GETs captured for 3 locales (`description`, `shortDescription`, `releaseNotes`, `features[]`, `devStudio`, `title`, `listingAssets`); listing save mutation not triggered.
- [ ] **Capture 4 (Screenshots & SAS):** *Partial via `93b730767147`* — remote screenshot list parsed from listing GET `listingAssets` (`assetType: 10`, `id`, `fileName`, `displayOrder`); delete/upload/reorder not triggered.
- [ ] **Capture 5 (Packages):** *Partial via `93b730767147` + `033c0c39a14c`* — `packagesets?select=Validations` GET, xfus package create/initialize/block upload/continue/commit, and package processing poll (`PendingUpload` → `InProcessing` → `Processed`) captured; delete stale package not triggered.
- [ ] **Capture 6 (Read-Only Telemetry):** *Partial via `93b730767147`* — `POST /validate` + `GET /validate?token=...` polling captured; certification sub-stage views not captured.

### Phase 3 — C# Generation & Sanitized Fixtures
- [x] Attempted `rae engineer 93b730767147` — blocked by `Not logged in · Please run /login` (Claude SDK auth). Endpoint extraction/fixture generation was completed by direct HAR inspection instead (no secrets copied).
- [x] Populate [Section 4 (Endpoint Discovery Matrix)](#4-endpoint-discovery-matrix) for all captured read endpoints/headers/shapes and captured write endpoints (options save, package upload/commit).
- [x] Added scrubbed fixture JSONs (zero tokens/cookies/SAS/`SellerId`/`TenantId`, real store/app/publisher IDs replaced) under `tests/DevCli.Infrastructure.Tests/Fixtures/PartnerCenter/`: `auth-context.sample.json`, `product-and-focus-nav.sample.json`, `submissions-list.sample.json`, `submission-draft-created.sample.json`, `availability-pricing.sample.json`, `manage-languages.sample.json`, `listing-locale.sample.json`, `packagesets.sample.json`, `validate-report.sample.json`, plus write fixtures `submission-properties-saved.sample.json`, `package-create.sample.json`, `package-upload-initialize.sample.json`, `package-upload-continue.sample.json`, `package-commit.sample.json`, `package-processed.sample.json`, `package-failed.sample.json`.
- [ ] Add sanitized fixtures for the remaining uncaptured write requests/responses (pricing save, listing save, screenshot mutations, package delete, submit).

### Phase 4 — Pure-HTTP Implementation (`--engine api`)
- [x] Implement **read-only** `PartnerPortalClient : IPartnerPortalClient` methods using `PartnerHttpResilience`, captured stable headers, and sanitized shapes: `GetSubmissionOverviewAsync`, `CreateDraftSubmissionAsync`, `GetPublishOptionsAsync` (reads `isManualPublish`), `GetPricingAsync`, `GetListingsAsync`, `GetScreenshotsAsync`, `GetPackageStatusAsync`, and `ValidateSubmissionAsync` (captured `POST …/validate` + token poll `GET …/validate?token=`). All uncaptured write methods throw `partner-api-not-captured` directing to `--engine edge`.
- [x] Implement captured mutations: `SetPublishOptionsAsync` (`PUT …/properties`, preserving all other `submissionProperties` fields, setting `pageState: Updated`, and verifying the persisted `isManualPublish` flag) and `UploadPackageAsync` (package create → upload initialize → Azure block PUTs with streamed segments → continue rounds → commit → poll `GET …/packages/{id}` until `Processed`/failed). `PartnerAuthHttpHandler` now scopes cookies/refresh/snapshot buffering to `partner.microsoft.com` only so upload hosts never receive session cookies or buffered payloads; `PartnerBlobUploader.UploadBlockAsync` streams block ranges. Covered by fixtures/tests.
- [ ] Implement remaining `PartnerPortalClient` mutations (`SubmitDraftAsync`, `GetPriceTierCatalogAsync`, `SetPricingDraftAsync`, `UpdateLocaleListingAsync`, screenshot upload/reorder/delete, package delete) after the follow-up capture.
- [ ] Extend `PortalSession.BrowserEngine` / transport parsing so `--engine api` is the default (`auto` / `cloak` / `edge` remain intact as explicit browser fallbacks).
- [ ] Route Store commands cleanly to `IPartnerPortalClient` when engine is `api`:
  - `store portal-price` & `store price` (using `GetPriceTierCatalogAsync` + `PartnerPriceCatalogMatcher` + read-back verification)
  - `store pricing` (augment tier ID discovery via catalog)
  - `store fill-listing` (`UpdateLocaleListingAsync` with `DevStudio` verification & `--dry-run` field diff)
  - `store upload-shots` (`PartnerShotPlanner.BuildPlan` + `UploadScreenshotAsync` / `DeleteScreenshotAsync` / `ReorderScreenshotsAsync`)
  - `store portal` & `release store` (full 11-step HTTP orchestration, `--stop-before-submit`, `--skip-matching-locales`, JSONL progress)
  - `store inspect` & `store cert-watch` (enriched HTTP telemetry)
- [ ] Ensure `PortalVsApiBoundary.EnsureNotSplitBrain(...)` blocks any accidental mixing of portal draft state and public DevCenter API PUT/commit.

### Phase 5 — Verification & Release Gates (`v0.10.0`)
- [ ] Full offline `MockHttpMessageHandler` suite in `DevCli.Infrastructure.Tests` against all Partner Center JSON fixtures.
- [ ] Read-only live canary (`deco store inspect --format json`, `deco store portal-price`, `deco release store --check`) with **zero browser windows opened**.
- [ ] Controlled draft mutation test on a `PendingCommit` draft (`--stop-before-submit`, listing `en-US`/`fr-FR` + `DevStudio`, pricing draft + read-back, shots upload).
- [ ] `dotnet build DevCli.slnx -c Release` (`0` warnings, `0` errors) + `dotnet test DevCli.slnx -c Release` all green.
- [ ] Update `docs/DEVCLI-PLAN.md` verification log, version bump `v0.10.0`, tag, CI release candidate + publish workflows.

---

## 3. Interactive Capture Checklist (User + `rae`)

> Keep all HAR files and `rae` run directories outside the repo (default: `%USERPROFILE%\.reverse-api\`). Never paste raw tokens, cookies, or SAS URLs into tracked files.

### Option A — Interactive `reverse-api-engineer` TUI (`manual` mode)
Run in a normal Windows PowerShell terminal (outside agents so you can sign in with Passkey/MFA cleanly):

```powershell
$env:PATH = "D:\Users\Morgan\.local\bin;$env:PATH"
reverse-api-engineer
```

Inside the TUI, choose `manual` mode with URL `https://partner.microsoft.com/dashboard` and perform **one clean capture per workflow**:

| Capture # | Name | Actions to Perform in Browser Before Closing |
|---|---|---|
| **Capture 0** | `pc-auth` | Start from signed-out state, complete Microsoft/MFA login to Dashboard, click into an app, switch 2 tabs so any token refresh fires. |
| **Capture 1** | `pc-draft-options` | Open target app → `Start update` (or open existing draft) → `Submission options` → toggle `Immediate`/`Manual` → `Save` → view readiness scan. |
| **Capture 2** | `pc-pricing` | Open `Pricing and availability` → wait for Currency & Price tiers to finish loading → pick Currency & Price → inspect `FR` override → `Save draft`. |
| **Capture 3** | `pc-listings` | Open `Store listings` → edit `en-US` (`Description`, `ShortDescription`, `ReleaseNotes`, `Features`, `DevStudio`) → `Save` → edit `fr-FR` → `Save`. |
| **Capture 4** | `pc-shots` | On `en-US` listing → delete 1 old screenshot → upload `01-*.png` + `02-*.png` → reorder → `Save`. |
| **Capture 5** | `pc-packages` | Open `Packages` → delete any failed/stale row → upload `.msixupload` → wait until validation status updates. |

List captured runs afterwards with:

```powershell
D:\Users\Morgan\.local\bin\reverse-api-engineer.exe list --json
```

### Option B — Fallback Manual HAR Export (No Extra Auth/API Key Required)
If `rae` TUI browser mode cannot launch Chrome/Edge or you do not configure an Anthropic key for `rae engineer`:
1. Open Edge/Chrome DevTools (`F12`) → **Network** tab → enable **Preserve log** + **Disable cache**.
2. Complete each capture workflow above one tab/session at a time.
3. Click **Export HAR (with content)** and save **outside the repo** under `%USERPROFILE%\.reverse-api\manual-hars\pc-<workflow>.har`.
4. Point the next agent at those `.har` file paths; the agent can extract every endpoint/header/schema directly into redacted fixtures without leaving any secret in Git.

---

## 4. Endpoint Discovery Matrix

*(Populate during Phase 2/3 — record path templates and field names only, NEVER commit real tenant IDs, seller IDs, SAS tokens, cookies, or bearer tokens.)*

| Workflow | Logical Operation | HTTP Method & Route Template | Auth Type & Required Headers | Request / Response Shape Notes | Fixture File | Implemented? |
|---|---|---|---|---|---|---|
| Auth | Session Gateway + Workspace + Multi-Token Mint (`AuthContext`) | `POST /aad/authPostGateway` → `GET /api/user/authworkspaceinfo` → `GET /en-us/api/user/AuthContext` | `.AspNetCore.Cookies*` + `SellerId` cookie → returns `partnerCenterAppToken` (`fa3d9a0c-...`) + `partnerApiToken` (`api.partner.microsoft.com`) JWTs | `AuthContext` returns `{ msGraphToken, partnerCenterAppToken, partnerApiToken, armToken }` (~77–90m TTL); used only for expiry/account metadata, XHRs use cookies | `Fixtures/PartnerCenter/auth-context.sample.json` | [x] *(DPAPI cache populate; silent refresh pending)* |
| Discovery | Product & Active Draft Lookup | `GET /en-us/dashboard/product/api/products/{storeId}/productAndFocusNav` (`→ product.id` numeric bigId) + `GET /en-us/dashboard/product/api/{storeId}/submissions?loadwitherrors=true` | Cookies; `Accept: application/json, text/plain, */*`; `x-product-type: Application`; `x-product-features: ""` | Resolves numeric product ID and picks `InProgress` → `Published` → first submission | `product-and-focus-nav.sample.json`, `submissions-list.sample.json` | [x] `GetSubmissionOverviewAsync` |
| Draft | Submission Detail (`overview`) | `GET /en-us/dashboard/product/api/{storeId}/submissions/{submissionId}?expand=properties,workflowDetails,pagestate&isArchived=true&includeLinks=true` | Same as above | `submissionType`, `workflowStatus`, `statusStringKey`, `submissionProperties.isManualPublish`, `isEditable` | `submissions-list.sample.json` | [x] `GetSubmissionOverviewAsync` |
| Draft | Create Draft (`Start update`) | `POST /en-us/dashboard/product/api/{numericProductId}/submissions/{baseSubmissionId}/invoke?linkRel=update` (empty JSON body) | Same as above | Reuses existing `InProgress` submission if present; returns created submission | `submission-draft-created.sample.json` | [x] `CreateDraftSubmissionAsync` |
| Options | Read Publish Mode | _via Submission Detail_ `submissionProperties.isManualPublish` | Same as above | `true` → `Manual`, `false` → `Immediate` | `submissions-list.sample.json` | [x] `GetPublishOptionsAsync` |
| Options | Update Publish Mode (`Immediate`/`Manual`) | `GET …/submissions/{submissionId}?expand=properties,…` then `PUT /en-us/dashboard/product/api/{storeId}/submissions/{submissionId}/properties` | Cookies; `Accept: application/json, text/plain, */*`; `Content-Type: application/json`; `x-product-type: Application`; `x-product-features: ""` | Body = current `submissionProperties` object with `isManualPublish` toggled + `pageState: "Updated"`; response = updated properties object (`pageState` e.g. `Optional`); client verifies persisted `isManualPublish` | `submission-properties-saved.sample.json` | [x] `SetPublishOptionsAsync` |
| Listings | Store Listing Localization Warning Check | `POST /en-us/dashboard/product/api/products/{storeId}/storelistinglocalization/formalwarning` | Cookies + product headers; `Content-Type: application/json` | `{submissionId, listingSubmissionId, availabilitySubmissionId, destinationSandbox: "RETAIL", surface: "Certify"}` → `{shouldShow, reason, …}` — captured, not yet needed by a command | — | [ ] *(not integrated)* |
| Validation | Pre-Submit Scan (`validate`) | `POST /en-us/dashboard/product/api/{storeId}/submissions/{submissionId}/validate` → poll `GET …/validate?token={pendingUpdate.token}` | Cookies; `Accept: application/json, text/plain, */*`; `Content-Type: application/json`; `x-product-type: Application`; `x-product-features: ""` | `pendingUpdate.status` (`Running` → `Completed`), `hasValidationErrors`, `hasModuleFailures`, `validations[].resource` → `validationItems[]` (`errorCode`, `errorMessage`, `type`) | `validate-report.sample.json` | [x] `ValidateSubmissionAsync` |
| Pricing | Get Availability & Pricing | `GET /en-us/dashboard/availability/api/product/{storeId}/submissions/{submissionId}?version=2` | Cookies; `Accept: application/json, text/plain, */*` | `DomainData.Markets[]` (`Code`→`CurrencyCode`), `IsAdvancedFeatureEnabled`, `PricingV3.PriceGroups[].MarketOfSelection/Schedules[].RevisionTierId/RetailPrice`; `PriceTable` (e.g. `Agency`) | `availability-pricing.sample.json` | [x] `GetPricingAsync` |
| Pricing | Currency & Tier Catalog (`TierId` map) | `GET /{locale}/dashboard/availability/api/product/{bigId}/submissions/{submissionId}/priceoptions?parentId={parentId}` (SPA route from `main.3ba46cf55a2017e0.js`; `NewOpenPriceMode=true` products call `…/pricerecommendations?parentId=&priceTable=`) | Cookies | **Route mapped from captured SPA JS bundle; response schema (`PriceTierValues.CurrencyPriceTierMap`, `CurrencyCodes`) not yet HAR-captured** — no fixture yet | — | [ ] *(awaits Capture 2)* |
| Pricing | Save Base Price & Overrides (`Save draft`) | `POST /en-us/dashboard/availability/api/product/{storeId}/submissions/{submissionId}?version=2` (full availability model as GET returns it, with `PricingV3.PriceGroups[].Schedules[]` carrying the chosen `RevisionTierId`, `RetailPrice`, `LocalizedRetailPrice`); preview via `POST /en-us/dashboard/availability/api/products/{storeId}/pricegrouppreview/{availabilityId}?version=2` | Cookies; `Accept: application/json, text/plain, */*`; `Accept-Language`; `Content-Type: application/json` (live trace showed no `X-From-JS` header on the POST) | Captured live 2026-12-28 (`portal-trace-1798423038082.zip`): 73,649-byte availability model body → 200 empty response; persisted price reads back via availability GET (`RetailPrice: 2.99`, `LocalizedRetailPrice: "2,99"`). `store portal-price --apply` drives the browser UI; `PartnerPortalClient.SetPricingDraftAsync` still not implemented (fixture pending) | — (live trace) | [ ] *(client method pending; portal driver verified live)* |
| Pricing | Retail Tier Dropdown | `GET /en-us/dashboard/availability/api/products/{storeId}/pricerdropdownselections?collection={PriceTable}&marketCode={marketCode}&scheduleDateTime={iso}` | Cookies; `Accept: application/json, text/plain, */*` | `{PriceTable, Market, Currency, Tiers[{RevisionTierId, Tier, Retail, Wholesale, Vat}]}` — the UI treats `Tier` as the base/wholesale amount and `Retail` as tax-inclusive retail | — (live trace) | [ ] |
| Listings | Manage Languages Index | `GET /en-us/dashboard/product/api/products/{numericProductId}/submissions/{submissionId}/managelanguages?productType=Application` | Cookies + product headers | `supportedLanguages[]` (`id`, `code`, `selected`, `displayName`), `optionalLanguages[]` | `manage-languages.sample.json` | [x] `GetSelectedLanguageIdsAsync` |
| Listings | Update Languages | `POST /dashboard/product/api/products/{numericProductId}/submissions/{submissionId}/managelanguages?productType=Application` | Cookies + product headers | **Route mapped from captured SPA JS; body awaits Capture 2B** | — | [ ] |
| Listings | Get Locale Listing (`DevStudio`) | `GET /en-us/dashboard/product/api/nonjaguarlistings/products/{storeId}/submissions/{submissionId}/listings?languageId={languageId}` | Cookies + product headers | `listingModels[0].listing.{description,shortDescription,releaseNotes,features[],devStudio,title}`; flat `listingAssets[]` (`assetType: 10` = screenshot) + legacy `windowsScreenshots[]` mirror | `listing-locale.sample.json` | [x] `GetListingsAsync`, `GetScreenshotsAsync` |
| Listings | Save Listings (`Save`/`Save draft`) | `POST /dashboard/product/api/nonjaguarlistings/products/{storeId}/submissions/{submissionId}/listings` | Cookies + product headers | **Route mapped from captured SPA JS (`postListings` posts the full listing model returned by GET); body awaits Capture 2B** | — | [ ] *(awaits Capture 2B)* |
| Shots | Upload / Update / Delete / Reorder Assets | `POST …/nonjaguarlistings/products/{storeId}/submissions/{submissionId}/listingasset?listingId={listingId}` · `PUT …/listingasset?languageId=&listingId=&listingAssetId=` · `DELETE …/listingasset?listingId=&listingAssetId=` · `POST …/listingasset/swap?listingId=&listingAssetId1=&listingAssetId2=` | Cookies + product headers | **Routes mapped from captured SPA JS**; underlying file upload uses `/dashboard/product/api/products/{productId}/files/fileupload/…` (`storage=xfus`, Azure block-blob PUT); payloads await Capture 4/2B | — | [ ] *(awaits Capture 4/2B)* |
| Packages | Status Poll | `GET /dashboard/product/packages/api/v2.0/packagesets?productId={storeId}&submissionId={submissionId}&select=Validations` | Cookies; `ms-contract-version: 1.0`; `Accept: application/json, text/plain, */*` | Array of package sets → `Packages[]` (`Id`, `FileName`, `ProcessingState`, `ValidationItems[].Message/Description`) | `packagesets.sample.json` | [x] `GetPackageStatusAsync` |
| Packages | Upload & Commit `.msixupload` | `POST /dashboard/product/packages/api/v2.0/packages?packageSetId=PS-{submissionId}&storage=xfus` → `POST https://upload.xboxlive.com/api/v2/assets/{XfusId}/initialize` → block `PUT {sasUri}&comp=block&blockid={base64}` → `POST …/assets/{XfusId}/continue` (`UploadMethod: 2`) → `POST …/packages/{packageId}/commit` → poll `GET …/packages/{packageId}` | Cookies + `ms-contract-version: 1.0` on partner calls; upload service uses `Tenant: DCE`, `X-MS-ClientType: js-xfusuploader`, `X-MS-ClientVersion: 2.4.9`, `X-MS-EnableDeltaUploads: true`; block PUTs use `x-ms-version: 2026-06-06` + `x-ms-client-request-id` (no Partner cookies) | Create body `{FileName, MarketGroupId: null}` → `{Id, UploadInfo.{XfusId, SasUrl}, …}`; initialize `{fileProperties:{name,size}}` → `{pendingBlocks[{id,blockIdBase64,offset,size}], directUploadParameters.sasUri, …}`; continue `"\"\""` → `{pendingBlocks:[], uploadedBytes, status:2}`; commit `{Id}` → `{ProcessingState: "InProcessing"}`; poll until `Processed` / `ProcessFailed` | `package-create.sample.json`, `package-upload-initialize.sample.json`, `package-upload-continue.sample.json`, `package-commit.sample.json`, `package-processed.sample.json`, `package-failed.sample.json` | [x] `UploadPackageAsync` |
| Packages | Delete Stale Package | `DELETE` package set (route mapped from captured SPA JS only) | Cookies; `ms-contract-version: 1.0` | **Not triggered in Capture 2B; exact route/body awaits capture** | — | [ ] *(fails loudly `partner-api-not-captured`)* |
| Submit | Submit Draft for Certification | _TBD (Capture 1/6)_ — SPA submit link/endpoint not triggered | _TBD_ | _TBD_ | — | [ ] *(awaits follow-up capture)* |

> **SPA JS route discoveries (from captured bundle `AvailabilityFD/static/build/main.3ba46cf55a2017e0.js` and `productweb/static/build/main.2edfb1f6589ca573.js`):** the routes above marked *mapped from captured SPA JS* are read directly from the shipped Angular services (`saveSubmissionAvailability`, `GetPriceOptionsResource`, `postListings`, `postListingAsset`/`putListingAsset`/`deleteListingAsset`/`swapAssets`, `updateLanguages`, `createPackage`/`commitPackage`). They are **not guesses**, but write payloads/params and the priceoptions response schema still require a real HAR capture (`Capture 2B` / `Capture 2`) before implementation; client mutations keep throwing `partner-api-not-captured`.

---

## 5. Architecture & `AGENTS.md` Rules (Must Not Break)

1. **Pure `DevCli.Core`:** Never launch processes or touch network inside `DevCli.Core`.
2. **Infrastructure isolation (`ArchitectureTests.cs` enforces this):** Neither `DevCli.Core` nor `DevCli.Commands` may reference `DevCli.Infrastructure`. Put shared pure sanitization (`PartnerSecretRedactor`) and DTOs in `DevCli.Core`; put diffing/matching (`PartnerShotPlanner`, `PartnerPriceCatalogMatcher`, `PortalRemediation`) in `DevCli.Commands`; put HTTP/DPAPI/auth implementations in `DevCli.Infrastructure`.
3. **No dead private code:** `AGENTS.md` Rule 8 strictly forbids unused private members; build with `dotnet build DevCli.slnx -c Release` (`TreatWarningsAsErrors=true`, `WarningLevel=9999`) so the `DevCli` exe project is always compiled alongside tests.
4. **Split-Brain protection (`AGENTS.md` Rule 9):** Always call `PortalVsApiBoundary.EnsureNotSplitBrain(...)` before touching submissions across surfaces; never `PUT`/`commit` a portal-edited draft through `StoreApiClient`.
5. **Secret redaction:** Pass any logged URL, HTTP error body, or `--dry-run` diagnostic through `PartnerSecretRedactor.Redact(...)`.
6. **Zero-popup CI/agent guarantee:** Default silent path fails fast (<1s, exit code `2`, `"partner-auth-expired"`) rather than popping a visible browser window unless interactive login was explicitly requested.
7. **Keep browser fallback intact:** Keep `--engine cloak` and `--engine edge` working via `PortalDriver` until every workflow is proven in live Stage/Prod canaries.

---

## 6. Verification Log

| Date (UTC/Local) | Scope | Command | Result |
|---|---|---|---|
| `2026-12-27` | Phase 0 `rae` install | `uv tool install reverse-api-engineer` | Passed (`reverse-api-engineer 0.19.0` installed at `D:\Users\Morgan\.local\bin\reverse-api-engineer.exe`, `--json-schema-version` = `1`). |
| `2026-12-27` | Phase 1 foundation build & tests | `dotnet build DevCli.slnx -c Release; dotnet test DevCli.slnx -c Release --no-build` | Passed (`0` warnings, `0` errors; Core `58/58`, Commands `347/347`, TUI `75/75`, Infrastructure `114/114` — **594/594 green**). |
| `2026-12-27` | CLI auth status & logout dry-run smoke check | `deco store portal-auth --status --format json` & `--logout --dry-run` | Passed (exit `0`; zero browser spawned; reports DPAPI cache path + legacy profile status cleanly). |
| `2026-12-27` | Phase 0 `rae[manual]` + `PATH` update | `uv tool install --reinstall --python D:\Python314\python.exe "reverse-api-engineer[manual]"` + `playwright install chromium` + `uv tool update-shell` | Passed (`RAE_REPL_AND_MANUAL_OK`; `playwright 1.66.1`, `chromium-1260` installed; pinned to `D:\Python314\python.exe` because `uv`-managed Pythons lacked `xml.dom.xmlbuilder` / `csv`). |
| `2026-12-27` | Phase 1 expansion (`DoctorChecks`, `PartnerListingPlanner`, `PartnerAuthHttpHandler`) | `dotnet build DevCli.slnx -c Release; dotnet test DevCli.slnx -c Release --no-build` | Passed (`0` warnings, `0` errors; Core `58/58`, Commands `349/349`, TUI `75/75`, Infrastructure `115/115` — **597/597 green**). |
| `2026-12-27` | Capture 0 HAR analysis (`d74603fefbf1`, 24.3 MB) | `inspect_har.py` + `inspect_auth.py` on `d74603fefbf1\recording.har` | Mapped OIDC `authPostGateway` cookie session + `GET /en-us/api/user/AuthContext` multi-token response (`partnerCenterAppToken`, `partnerApiToken`). |
| `2026-12-27` | Phase 1.1 DPAPI cache population + SPA write-route mapping | `dotnet build DevCli.slnx -c Release; dotnet test DevCli.slnx -c Release --no-build` | Passed (`0` warnings, `0` errors; Core `58`, Commands `349`, TUI `75`, Infrastructure `133` — **615/615 green**). `deco store portal-auth` now saves `SessionCookies` payload (cookies + JWT `exp`/`upn`) to DPAPI `partner-auth.dat`; endpoint matrix updated with SPA-JS route discoveries (`priceoptions`, availability POST save, nonjaguarlistings save/assets, managelanguages POST, packages create/commit). |
| `2026-12-27` | Phase 1.1 silent renewal (no repeated auth) | `dotnet build DevCli.slnx -c Release; dotnet test DevCli.slnx -c Release --no-build` | Passed (`0` warnings, `0` errors; Core `58`, Commands `349`, TUI `75`, Infrastructure `137` — **619/619 green**). Session-cookie payload no longer expires on unused 80-min bearer JWTs; `RefreshingPartnerAuthProvider` + `PartnerAuthRefresh` renew cookies headlessly from the persistent profile; `PartnerAuthHttpHandler` refreshes/retries once on 401/403/login HTML; `store portal-auth` silently reuses a valid profile before opening a headed login window. |
| `2026-12-27` | Phase 1.1/4 headless read path | `dotnet build DevCli.slnx -c Release; dotnet test DevCli.slnx -c Release --no-build` | Passed (`0` warnings, `0` errors; Core `58`, Commands `350`, TUI `75`, Infrastructure `140` — **623/623 green**). Added captured `ValidateSubmissionAsync` (`POST …/validate` + token poll) with fixture/tests, `PartnerPortalClientFactory` wiring refreshing auth + handler, `store inspect --engine api|auto` (headless Portal API read + `StoreInspect.FromPartnerApi` local diff; auto falls back to msstore only when no portal auth exists), and 401/403 → `partner-auth-expired` mapping; hardened the MCP stdio test to match responses by JSON-RPC id. |
| `2026-12-28` | Capture `033c0c39a14c` analysis + options/package write implementation | `dotnet build DevCli.slnx -c Release; dotnet test DevCli.slnx -c Release --no-build` | Passed (`0` warnings, `0` errors; Core `58`, Commands `350`, TUI `75`, Infrastructure `143` — **626/626 green**). Implemented `SetPublishOptionsAsync` and `UploadPackageAsync` (xfus create → initialize → streamed block PUTs → continue → commit → processing poll) from the real capture with sanitized fixtures; scoped `PartnerAuthHttpHandler` auth/snapshot to `partner.microsoft.com` and added `PartnerBlobUploader.UploadBlockAsync`. Remaining mutations still fail loudly pending the next write capture. |
| `2026-12-28` | Live headless API inspect (`store inspect --engine api`) | `deco store inspect --store-id 9P6W3CDKNPMH --engine api --format json` | Passed end-to-end against Partner Center: submission `1152921505702854178` (`InProgress`, `Manual`), both packages `Processed` (`Formixa_1.1.0.0_multi.msixupload`, `Formixa_1.1.1.0_multi.msixupload`), locale/screenshot data read (en-us 8 screenshots). |
| `2026-12-28` | Live `store portal-price` diagnose + apply | `deco store portal-price --store-id 9P6W3CDKNPMH --submission-id 1152921505702854178 --currency "EUR - France" --price "€ 2.99" --apply --auto-confirm --format json` | Diagnose passed (baseline `EUR - France` / `€ 0`). First apply saved correctly (server POST `...?version=2` body carried `RetailPrice: 2.99`, HTTP 200) but read-back returned price `''` because the collapsed `he-select` after save exposes the value only in its `value` attribute (`value="2,99"`, `he-option aria-selected="false"`); fixed `PortalPricing.ReadBasePriceJs` to fall back to the `value` attribute (and option-by-value for currency). Re-run passed: baseline/read-back `EUR - France` / `€ 2,99`, `saved: true`, steps `login-ok -> pricing-open -> baseline-read -> currency-set -> price-set -> saved -> verified`. Build `0` warnings/`0` errors; `dotnet test` **626/626 green** (Core `58`, Commands `350`, TUI `75`, Infrastructure `143`). |
