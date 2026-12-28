# Fully Headless, Zero-Popup Partner Center Automation Plan

**Target:** `deco` (`v0.10.0+`, `.NET 11` / Windows 11 x64)  
**Discovery Engine:** [`kalil0321/reverse-api-engineer`](https://github.com/kalil0321/reverse-api-engineer) (`rae`, dev-time only)  
**Scope:** Architecture & execution plan (no code changes made here)  
**Prepared:** 2026-12-27

---

## 1. Why the Current System Struggles (Observed Root Causes)

Today, `deco` uses two completely separate paths for Microsoft Store operations:

1. **Official Public Submission API (`StoreApiClient`, `msstore` CLI):**
   - Uses Entra client-credentials (`MSSTORE_*` / `DEVCLOUD_*`) against `https://manage.devcenter.microsoft.com`.
   - Fast and headless, **but** cannot discover pricing tier IDs, cannot manage Partner Center's advanced pricing model, and triggers `InvalidState` / `CommitFailed` split-brain errors when mixed with portal-edited drafts (`AGENTS.md` Rule 9).
2. **Browser DOM Automation (`PortalDriver`, `PortalSession`, `PortalSubmission`, `PortalPricing`):**
   - Launches CloakBrowser or Playwright (`msedge`/Chromium) and drives Partner Center's Angular SPA directly.
   - **Causes of sign-in friction, visible browser tabs, and fragility:**
     - **Headed popups on auth walls:** `PortalDriver.EnsureAuthenticatedAsync` calls `LoginAssistAsync` whenever `IsLoginWall` matches, spawning a visible `headed: true` browser window, waiting for manual login, flushing storage, closing, and relaunching headless. `store portal-auth` is also headed by design.
     - **Profile locks & split sessions:** Persistent profiles (`%LocalAppData%\<AppId>\portal-profile`) can lock (`WipeProfile`) or encounter mid-session `/signin` / `aad?action` links inside SPA frames.
     - **Hardcoded delays & slow page transitions:** `PortalSubmission.GotoNetworkIdleAsync` sleeps `8000ms` per navigation; `WaitValidatedAsync` polls for up to 20 minutes; `UploadShotsAsync` sleeps `5000ms` per image; full runs take ~24 minutes (`docs/DECO-AGENT-FEEDBACK.md`).
     - **Fragile custom Angular controls:** `PortalPricing.Drive.cs` must open `he-select` controls, wait for async tier loads, apply locale-specific comma/dot filters (`SwapSeparators`), commit via `ArrowDown` + `Enter` + `Tab` + neutral-text click (because JS clicks drop Angular model state), click `input#saveButtonPricing`, and re-navigate after post-back.
     - **SPA redirect & selector drift:** `/options` Save redirects to `/overview` (`EnsurePublishModeAsync`), left-nav links intermittently fail to route, and `EditOneLocaleAsync` must poll frames for `#description-required`, `#releaseNotes`, `#shortDescription`, `#devStudio`, and `input[id^="feature"]`.

**Core insight:** Partner Center's Angular SPA is just a UI over internal JSON/REST APIs and Azure Blob upload URLs. By reverse-engineering those exact endpoints with `reverse-api-engineer` at **dev time**, `deco` can replace browser DOM driving with **pure `.NET 11` `HttpClient` calls**—making releases, pricing, descriptions, and screenshots **fully headless, fast (seconds instead of 20+ minutes), deterministic, and free of popup browser tabs**.

---

## 2. How `kalil0321/reverse-api-engineer` Will Be Used to Its Fullest

> **Architectural Rule:** `reverse-api-engineer` (`rae`) is strictly a **dev-time discovery and code-generation tool**. `deco` itself remains 100% self-contained `.NET 11` (`net11.0`) and **never** embeds or shells out to Python, Node, or `rae` at runtime.

`rae` provides three complementary modes and rich outputs that map directly to our workflow:

| `rae` Capability | How `deco` Uses It | Output Artifact |
|---|---|---|
| **`manual` mode (`mine` or `rae` browser profile)** | A human signs into Partner Center **once** and clicks through each release action (price, listings, screenshots, options, submit) while `rae` records every XHR/fetch call, cookie, bearer token, and header into a HAR. | Clean, complete HAR file (`~/.reverse-api/...`) covering real authenticated Partner Center flows. |
| **`agent` mode (`chrome-mcp` / `agent-browser`) + `--json`** | Automated exploration of read-only/catalog views (market pricing tables, currency dropdown catalogs, certification sub-stages, analytics/reviews) with structured machine-readable capture reports. | `report` JSON (`endpoints[]`, `auth`, `access`, `fields`, `sample`) + HAR. |
| **`engineer <run_id>` mode (offline re-generation)** | Re-analyze any saved HAR repeatedly **without opening a browser** or hitting Partner Center again. Run targeted prompts to generate typed **C#** (`HttpClient` + `System.Text.Json`) clients, upload helpers, and error models. | Typed C# reference clients (`api_client.cs` / models) + sanitized payload schemas. |
| **Built-in Agent Skill (`skills/reverse-api-engineer`)** | Pair `rae` with your coding agent so HAR inspection, endpoint mapping, and C# adapter generation follow consistent schemas and completeness checks. | Faster, repeatable endpoint extraction whenever Microsoft updates a Partner Center route. |

---

## 3. Target Architecture in `deco` (Aligned with `AGENTS.md`)

Preserve the existing project boundaries (`DevCli.Core` pure, `DevCli.Infrastructure` for external I/O, `DevCli.Commands` for cross-cutting testable logic, `Program.*.cs` for CLI wiring):

```text
DevCli.Core
  └── Pure models & contracts: PartnerAuthState, PartnerSubmissionDraft,
      PriceTierCatalog, LocaleListingPatch, ShotUploadPlan,
      PortalVsApiBoundary guards

DevCli.Commands
  └── Pure diffing, idempotency planning (ShouldSkipMatchingLocale,
      tier lookup matching, ordered shot reconciliation), remediation mapping

DevCli.Infrastructure
  ├── Auth/
  │   ├── IPartnerAuthProvider          # Silent token/session acquisition (no browser popups)
  │   └── MsalPartnerAuthProvider       # MSAL/WAM + DPAPI-protected token cache (or headless token refresh)
  ├── PartnerPortal/
  │   ├── IPartnerPortalClient          # Pure HttpClient + System.Text.Json internal SPA API client
  │   ├── PartnerPortalClient           # Drafts, Pricing/Tiers, Listings/DevStudio, Shots, Options, Submit
  │   └── PartnerBlobUploader           # Direct Azure SAS / chunked upload for shots & .msixupload
  └── Portal/ (Retained as explicit fallback only)
      └── PortalDriver / PortalSubmission / PortalPricing  # Used ONLY if --engine cloak|edge or drift fallback

DevCli (CLI)
  └── Default transport: HTTP API (`--engine api`, default)
      Explicit fallback: `--engine cloak|edge` (or `--legacy-browser`)
```

### Key Design Principles

1. **Zero browser tabs by default:** Default execution uses `IPartnerAuthProvider` + `IPartnerPortalClient` over `HttpClient`. No Chromium/Edge/CloakBrowser process is spawned, no windows appear, no profile locks occur.
2. **Respect the Portal/API Split-Brain Rule (`AGENTS.md` Rule 9):**
   - Document and enforce in code whether each endpoint belongs to the **Portal Internal Draft API** (used by the Partner Center SPA) or the **Public DevCenter API** (`StoreApiClient`).
   - Never mix a Portal Draft mutation with a Public DevCenter `PUT`/`commit` on the same submission unless explicitly verified safe by capture.
3. **Full CLI contract preservation:** Every mutating command continues to support `--dry-run`, `--format json`, `--verbosity`, and secret redaction (`--dry-run` and logs never print tokens, cookies, or SAS URLs).
4. **Graceful fallback & drift canary:** If an undocumented internal Partner Center endpoint returns `404`/`410`/`422` or an unexpected schema, emit a structured `PortalRemediation` error and allow immediate fallback via `--engine edge` / `--engine cloak` (or trigger a fresh `rae` HAR capture to update the endpoint).

---

## 4. Phased Implementation Plan

### Phase 0 — Environment Setup & Capture Hygiene (Security First)

1. **Install `reverse-api-engineer` locally (dev machine only):**
   ```powershell
   uv tool install reverse-api-engineer
   # Optional if using a dedicated managed Chrome profile instead of your signed-in Chrome:
   uv tool install "reverse-api-engineer[manual]"
   ```
2. **Configure capture isolation:**
   - Store all HAR files and `rae` outputs **outside** `C:\Code\projects\DevEcosystem\DevCli` (e.g. under `%USERPROFILE%\.reverse-api\`).
   - Never commit `.har` files, raw response dumps containing `Authorization` / `Cookie` / `x-ms-blob` SAS signatures, or session tokens.
   - Add a pre-commit / review check confirming no tokens or PII leak into `tests/DevCli.Infrastructure.Tests/Fixtures/`.
3. **Decide capture browser mode:**
   - Prefer `manual` mode with `mine` (or `rae` profile signed in once) so MFA/Passkey sign-in happens cleanly in your browser and every SPA call + auth refresh is captured intact.

---

### Phase 1 — Reverse-Engineer Partner Center Authentication (Eliminate Sign-in Issues & Browser Popups)

**Goal:** Understand *how* the Partner Center SPA obtains and refreshes auth tokens so `deco` can authenticate silently in the background without ever popping a login browser window during release runs.

1. **Capture Auth & Refresh Flow with `rae`:**
   - Start a `manual` capture on `https://partner.microsoft.com/dashboard` from a fresh/unauthenticated state, complete Microsoft sign-in (including MFA), navigate to a product overview, wait or trigger a token refresh / section switch, then close.
   - Inspect the HAR and run `rae engineer <auth_run_id>` asking specifically for:
     - Every request to `login.microsoftonline.com`, `login.live.com`, `partner.microsoft.com`, and any MSAL `/oauth2/v2.0/token` endpoints.
     - Exact `client_id`, `scope` / `resource`, `redirect_uri`, and whether the SPA uses **MSAL Authorization Code + PKCE with Refresh Tokens** (stored in browser `localStorage`/`sessionStorage`) or **HTTP-only session cookies + anti-forgery/XSRF headers**.
2. **Design `IPartnerAuthProvider` (Zero-Popup Architecture):**
   - **Best case (Entra/MSAL Bearer Token confirmed in HAR):**
     - Use `Microsoft.Identity.Client` (MSAL.NET) with **WAM (`WithBroker`)** or **System/Device-Code one-time bootstrap** + **DPAPI-encrypted persistent token cache** (`%LocalAppData%\deco\auth\msal.cache`, protected via `ProtectedData.Protect` / existing DPAPI pattern).
     - On every command (`store price`, `store fill-listing`, `store upload-shots`, `store portal`, `store inspect`): call `AcquireTokenSilentAsync`. Refresh tokens keep working headlessly across weeks/months with **zero browser windows**.
   - **Cookie/Hybrid case (if specific portal routes require session cookies + CSRF header):**
     - Use MSAL / silent token exchange or one-time `deco store portal-auth` token/cookie extraction stored in DPAPI-encrypted `ICredentialStore`, with automatic background silent refresh before expiry.
   - **Non-interactive safety contract:**
     - If cached auth is missing or revoked by Conditional Access/MFA, **never silently pop a browser window in automated/agent runs** unless `--allow-interactive-auth` is explicitly passed in a TTY; otherwise fail fast (<1s, not after a 45s poll) with exit code `2` (`portal-login-needed`) and clear remediation: `deco store portal-auth`.

---

### Phase 2 — Capture All Core Partner Center Workflows via `rae`

Run focused, single-purpose `manual` captures (one HAR per workflow keeps `rae engineer` context clean and avoids noise):

#### Capture 1: Product Discovery, Draft Lifecycle & Submission Options
- **Actions in browser:**
  1. Open `Apps and games` → select product (`storeId`).
  2. Open existing `PendingCommit` draft (or click `Start update` to create one).
  3. Open `Submission options`, toggle `Immediate` vs `Manual` (`PublishMode`), click `Save`, inspect overview validation errors/flags.
  4. (On a safe test/sandboxed draft, or up to the confirmation request) inspect the `Submit for certification` request payload.
- **Target endpoints to extract:**
  - Product & active/pending submission lookup (replaces `ResolvePendingSubmissionIdAsync` shelling out to `msstore`).
  - `Start update` (create draft submission).
  - Pre-submit validation / overview readiness flags (`pre-submit scan`).
  - Submission options GET & PUT/PATCH (`TargetPublishMode` — completely eliminates the `/options` → `/overview` redirect bug!).
  - `Submit for certification` POST endpoint.

#### Capture 2: Base Pricing, Currency & Market Tier Catalog (`store price`, `store portal-price`, `store pricing`)
- **Actions in browser:**
  1. Open `Pricing and availability`.
  2. Wait for Currency list and Retail Price tiers to load.
  3. Change Currency (e.g., `USD - United States` / `EUR - France`), select a Retail Price (e.g., `2.99`), optionally inspect a market-specific override (`FR`), and click `Save draft` (`#saveButtonPricing`).
- **Target endpoints to extract:**
  - Full **Currency & Price Tier Catalog** endpoint (solves the `AGENTS.md` Rule 9 gap: `deco` can finally discover `TierId` ↔ currency/amount dynamically without hardcoding or manual portal lookup!).
  - Base price & market-override GET endpoint (replaces `ScrapePricesAsync` JS DOM scraping).
  - Base price + market-override PUT/POST draft-save endpoint (eliminates `he-select` focus/blur hacks, comma/dot filter mismatches, and `Save draft` post-back waits).
  - **Verification check:** Capture a second `GET` after save to confirm read-back persistence, and document whether `Submit` via portal endpoint is needed to translate portal pricing into committed submission state (avoiding split-brain).

#### Capture 3: Listings, Descriptions, Release Notes, Features & `DevStudio` (`store fill-listing`, `store listings`)
- **Actions in browser:**
  1. Open `Store listings`.
  2. Open one locale (e.g., `en-US`), then switch to a second locale (`fr-FR` or `es-ES`).
  3. Edit `Description`, `Short description`, `Release notes`, `Product features`, `Developed by` (`DevStudio`), and `Product name` (if editable), then click `Save`.
- **Target endpoints to extract:**
  - Listing list/locale index endpoint (maps `en-US` / `es-ES` / `fr-FR` to internal language IDs without scraping `<a href>` text).
  - Per-locale listing GET and PUT/POST save endpoint.
  - Exact JSON field names and length/character constraints for `Description`, `ShortDescription`, `ReleaseNotes`, `Features[]`, and `DevStudio` (ensures `DevStudio` can never be silently dropped or overwritten by a feature bullet).

#### Capture 4: Screenshots Upload, Ordering & Deletion (`store upload-shots`)
- **Actions in browser:**
  1. In a locale listing page, delete one old screenshot, upload 2+ numbered PNG screenshots (`01-...`, `02-...`), reorder them if applicable, and click `Save`.
- **Target endpoints to extract:**
  - Asset upload initiation / Azure Blob SAS URL request (or multipart upload endpoint).
  - Blob `PUT` headers (`x-ms-blob-type: BlockBlob`, content-type, chunking if any).
  - Asset commit / ordering payload (how display order `01`, `02`, ... is persisted deterministically).
  - Asset deletion endpoint (so `deco store upload-shots` can perform an exact diff: keep matching hashes/filenames, delete removed/stale ones, upload missing/changed ones in order).

#### Capture 5: Package Upload & Validation Polling (`store portal` packages)
- **Actions in browser:**
  1. Open `Packages`, delete a stale/failed row if present, upload `.msixupload`, wait for validation completion.
- **Target endpoints to extract:**
  - Package row status GET endpoint (identifies `staged`, `working`, `failed`, `error` rows cleanly without `TreeWalker` DOM regexes).
  - Stale row DELETE endpoint.
  - `.msixupload` SAS upload + register endpoint.
  - Validation status polling endpoint (replaces 30s DOM scraping loops).

#### Capture 6 (`agent` mode optional): Read-Only Overview, Certification Sub-Stages & Analytics (`store inspect`, `store cert-watch`)
- **Actions via `rae` `agent` mode (`chrome-mcp`):**
  1. Browse certification status / submission history / product health & reviews views.
- **Target endpoints to extract:**
  - Sub-stage certification telemetry (`PreProcessing`, `Certification`, `Release`, action-required messages) to enrich `deco store inspect` and `deco store cert-watch` without launching `msstore`.

---

### Phase 3 — Iterative C# Client Generation & Sanitized Fixture Creation (`rae engineer`)

For each captured `<run_id>`, run `reverse-api-engineer` in **`engineer <run_id>`** mode (no browser needed) with explicit C#-targeted prompts:

1. **Generate C# reference clients + JSON schemas:**
   - Target `.NET 11`, `HttpClient`, `System.Text.Json`, `CancellationToken`, and explicit error handling.
   - Ask `rae` to emit both:
     - Typed C# request/response `record` DTOs, and
     - A structured endpoint report (`method`, `url`, `required headers`, `auth type`, `pagination/polling`, `idempotency`).
2. **Audit every generated client before porting:**
   - Verify HTTP status codes, retry/backoff behavior (`429 Retry-After`, `502/503`), UTF-8 encoding for non-ASCII locales (`fr-FR`, `es-ES`, `de-DE`), and exact `Content-Type` headers.
   - Identify volatile/session-bound headers (e.g., `x-ms-correlation-id`, `Request-Id`, CSRF tokens) vs static headers.
3. **Build sanitized test fixtures:**
   - Extract real response shapes from the HARs, redact all tokens, tenant/seller IDs, user emails, SAS signatures, and app-specific secrets, and save under `tests/DevCli.Infrastructure.Tests/Fixtures/PartnerCenter/`.
   - Use `MockHttpMessageHandler` in unit tests so 100% of JSON parsing, diffing, error classification, and multi-step orchestration runs offline in milliseconds.

---

### Phase 4 — Implement the Pure-HTTP `DevCli.Infrastructure` Layer (Keeping Clean Fallbacks)

> *(Implementation phase — executed only when authorized after Phase 1–3 captures are complete)*

1. **Add `IPartnerAuthProvider` & `MsalPartnerAuthProvider`:**
   - Replace headless/headed Playwright login checks on the default path with silent token acquisition/refresh via DPAPI-cached auth state.
   - Update `deco store portal-auth` to populate/verify the DPAPI token cache cleanly (and support `--logout` wipe and `--status` read-only expiry check).
   - Update `deco doctor --workflow store-portal` to check token cache health without opening a browser.
2. **Add `IPartnerPortalClient` + `PartnerPortalClient`:**
   - Implement clean async methods with `CancellationToken` support (advancing Step 5 of `docs/CODE-QUALITY-AND-SCALABILITY-ROADMAP.md`):
     - `GetSubmissionOverviewAsync`, `CreateDraftSubmissionAsync`, `GetPublishOptionsAsync`, `SetPublishOptionsAsync`, `SubmitDraftAsync`
     - `GetPriceTierCatalogAsync`, `GetPricingAsync`, `SetPricingDraftAsync`
     - `GetListingsAsync`, `UpdateLocaleListingAsync` (including `DevStudio`)
     - `UploadScreenshotAsync`, `ReorderScreenshotsAsync`, `DeleteScreenshotAsync`
     - `GetPackageStatusAsync`, `DeleteStalePackageAsync`, `UploadPackageAsync`
3. **Wire Commands to Default to Pure HTTP (`--engine api`):**
   - `deco store price` & `deco store portal-price`: instant API read/write + read-back verification (with `--allow-free` and tier validation intact).
   - `deco store pricing`: dynamically resolve market tiers from `GetPriceTierCatalogAsync` instead of requiring manual portal Tier ID copy-paste.
   - `deco store fill-listing`: pure HTTP per-locale update with exact `DevStudio` verification and `--dry-run` field diff.
   - `deco store upload-shots`: hash/filename diff against remote assets, upload only changed/missing shots in order, delete stale ones—no 5s DOM sleeps.
   - `deco store portal` & `deco release store`: full 11-step orchestration over HTTP in ~10–30 seconds instead of 20+ minutes, with `--stop-before-submit`, `--skip-matching-locales`, `--locales`, and JSONL `--progress-json`.
   - `deco store inspect` & `deco store cert-watch`: direct HTTP reads (with `msstore` fallback if preferred).
4. **Preserve Safe Escape Hatches:**
   - Keep `--engine cloak` and `--engine edge` routing to `PortalDriver` / `PortalSubmission` / `PortalPricing` if Microsoft alters an internal SPA endpoint before `deco` updates.
   - Never mix Portal Draft mutations with `StoreApiClient` (`manage.devcenter.microsoft.com`) commits on the same submission.

---

### Phase 5 — Verification, Drift Guardrails & Release Gates

1. **Offline Unit & Contract Tests (`dotnet test DevCli.slnx -c Release`):**
   - `DevCli.Core.Tests`: pure pricing match, tier validation, locale diffing, `PortalVsApiBoundary` rules.
   - `DevCli.Commands.Tests`: `--dry-run`, `--format json`, `--verbosity`, secret redaction (zero leaked bearer/cookie/SAS strings), and `PortalRemediation` coverage for all new API error codes.
   - `DevCli.Infrastructure.Tests`: `MockHttpMessageHandler` tests against sanitized Partner Center fixtures covering:
     - Silent token refresh & expired-auth exit code `2` (zero browser spawned),
     - Price tier catalog resolution + currency/amount mismatch rejection,
     - Listing `DevStudio` preservation + UTF-8 `fr-FR`/`es-ES` round-trip,
     - Ordered screenshot upload/delete/reorder idempotency,
     - Publish mode (`Immediate` / `Manual`) set + read-back without redirect failures,
     - `404`/`410`/`422` schema-drift detection returning explicit fallback guidance (`--engine edge`).
2. **Read-Only Live Canary:**
   - Run `deco store inspect --format json`, `deco store portal-price` (diagnose), and `deco release store --check` against a real Store app in pure HTTP mode; verify 0 visible browser windows and exact parity with `msstore` / portal state.
3. **Controlled Draft Mutation Test:**
   - Run `deco store fill-listing --dry-run` → live edit on a `PendingCommit` draft with `--stop-before-submit`, `deco store price` (draft save + read-back), and `deco store upload-shots` on one locale; verify zero popups and clean JSON read-back.
4. **Zero-Warning Policy & Architecture Check:**
   - `dotnet build DevCli.slnx -c Release` (0 warnings, 0 errors), `dotnet test DevCli.slnx -c Release` green, and architecture tests confirming `DevCli.Core` and `DevCli.Commands` remain dependency-free of `DevCli.Infrastructure`.

---

## 5. Extending `rae` Beyond Partner Center

Once the Partner Center pipeline is migrated, apply the exact same **`rae capture` → `rae engineer` C# → sanitized fixture → `DevCli.Infrastructure` `HttpClient`** pattern to:

1. **Partner Center Store Health, Reviews & Acquisition Telemetry:** Power read-only `deco store health` / `deco store reviews` summaries in `--format json` and `deco ui`.
2. **WinGet / Store Web Status Checks:** Supplement `winget` CLI queries when verifying upstream PR / publication propagation.
3. **Any Ecosystem Integration in `docs/FREE-APIS-AND-ECOSYSTEM-INTEGRATIONS.md`:** Rapidly generate typed C# DTOs for web dashboards or undocumented endpoints without adding external runtimes to `deco`.

---

## 6. Success Criteria

- [ ] **Zero unexpected browser windows:** `deco store price`, `fill-listing`, `upload-shots`, `portal`, `inspect`, and `release store` complete without launching a visible browser window or spawning `LoginAssistAsync` tabs during normal operation.
- [ ] **No sign-in thrashing:** Auth persists across runs via DPAPI-protected silent token refresh; expired sessions fail fast with exit code `2` and actionable instructions rather than hanging on login-wall loops.
- [ ] **Full feature parity & speed:** Base price + market tier discovery, locale listings + `DevStudio`, ordered screenshot uploads, publish mode (`Immediate`/`Manual`), and submission complete via HTTP in seconds instead of 20+ minutes.
- [ ] **Split-brain & drift safety:** Portal Draft API calls and Public DevCenter API calls remain strictly separated, and schema drift surfaces cleanly with `--engine edge` / `--engine cloak` fallback available.
- [ ] **Clean repo & test suite:** Zero HARs/secrets in Git, 0-warning Release build, and full offline fixture test coverage across `DevCli.Core.Tests`, `DevCli.Commands.Tests`, and `DevCli.Infrastructure.Tests`.
