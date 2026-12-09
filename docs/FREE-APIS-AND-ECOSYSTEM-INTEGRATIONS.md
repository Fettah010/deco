# Free APIs, Tools, and Ecosystem Integrations for `deco`

**Prepared:** 2026-12-08  
**Target:** `deco` (`.NET 11` / Windows 11 x64)  
**Scope:** Top free, zero-cost APIs, local/offline system capabilities, open-source CLI tools, and architectural patterns that directly enhance `deco` across Store publishing, security/supply-chain gates, screenshot QA, notifications, and AI-agent integration.

---

## 1. Security & Supply-Chain Verification (Free, No API Key)

### 1.1 OSV.dev Vulnerability API (`api.osv.dev`)
- **Cost & Auth:** 100% free, open-source, **no API key required**.
- **Endpoints:**
  - Single package: `POST https://api.osv.dev/v1/query` (`ecosystem: "NuGet"`, `name`, `version`, or `purl`)
  - Batch (lockfile / SBOM): `POST https://api.osv.dev/v1/querybatch`
- **How it enhances `deco`:**
  - Add a dependency vulnerability gate to `deco release store --check` and `deco doctor --workflow store` by scanning `packages.lock.json` / `.csproj` NuGet references before packaging an `.msixupload` or installer.
  - Emits exact CVE/GHSA IDs and fixed versions in `--format json` without requiring external CLI tools.

### 1.2 NuGet v3 Public Service Index (`api.nuget.org`)
- **Cost & Auth:** 100% free CDN-backed JSON, **no API key required**.
- **Endpoint:** `https://api.nuget.org/v3/index.json` (`RegistrationsBaseUrl/3.6.0/{id-lower}/index.json`).
- **How it enhances `deco`:**
  - Check for deprecated or outdated NuGet packages in target WinUI 3 / .NET projects during `deco doctor` or `deco release store --check`.
  - Verify latest `deco` / `CloakBrowser` / `Microsoft.Playwright` package metadata cleanly.

### 1.3 GitHub Artifact Attestations (`actions/attest` + `gh attestation verify`)
- **Cost & Auth:** **Free for public repositories** (powered by the Sigstore Public Good Instance and transparency log).
- **How it enhances `deco`:**
  - Add `actions/attest@v4` (with `attestations: write` and `id-token: write`) to `.github/workflows/release-candidate.yml` / `publish-release.yml` for `deco-<version>-win-x64-setup.exe`.
  - Allow `deco update` and users to cryptographically verify release provenance (`gh attestation verify`) alongside SHA-256 checksums.

---

## 2. Microsoft Store Listing Quality, Localization & Visual QA

### 2.1 LanguageTool Public API (`api.languagetool.org/v2`)
- **Cost & Auth:** Free public tier (**20 requests/min**, **75,000 chars/min**, **20,000 chars/request**, no key needed) or unlimited when self-hosted.
- **How it enhances `deco`:**
  - Integrate into `deco store listings` and `deco store fill-listing --dry-run` as an automated grammar, spelling, and punctuation check across `en-US`, `es-ES`, `fr-FR`, and `de-DE` before pushing copy to Partner Center.
  - Catches broken placeholders, typos, and truncated sentences early.

### 2.2 MyMemory Translation API & Self-Hosted LibreTranslate
- **MyMemory (`api.mymemory.translated.net`):**
  - Free tier: **5,000 chars/day** anonymous, or **50,000 chars/day** by passing a contact email (`de` query parameter); no account/key needed.
- **LibreTranslate (`libretranslate/libretranslate`):**
  - 100% free, unlimited, offline-capable when self-hosted locally via Docker (`docker run -p 5000:5000 libretranslate/libretranslate`).
- **How it enhances `deco`:**
  - Power a `deco store listings --scaffold-locales` helper that drafts initial `es-ES` / `fr-FR` / `de-DE` `listing.json` and `whatsNew` files from `en-US` for human review, keeping Store copy consistent across locales.

### 2.3 Windows Built-in OCR (`Windows.Media.Ocr`)
- **Cost & Auth:** 100% free, offline, built into Windows 11 (zero external dependencies).
- **How it enhances `deco`:**
  - `StoreShots.Shot` already models `ExpectedMarkerText` per locale! Integrating `Windows.Media.Ocr.OcrEngine` directly into `deco store shots` and `deco store upload-shots --dry-run` lets `deco` automatically verify that captured screenshots actually rendered in the expected language and show the expected UI markers before uploading.

### 2.4 Oxipng (Lossless PNG Optimizer, MIT)
- **Cost & Install:** Free, MIT-licensed Rust CLI (`winget install --id Shssoichiro.Oxipng`).
- **How it enhances `deco`:**
  - Optional post-capture optimization hook in `deco store shots` (`oxipng -o 4 --strip safe`) to shrink Store screenshots and generated icons losslessly without altering pixels, speeding up Partner Center uploads.

---

## 3. Async Notifications & Release Monitoring (Free, No Key)

### 3.1 `ntfy.sh` Push Notifications
- **Cost & Auth:** Free, open-source HTTP pub-sub (`POST https://ntfy.sh/<topic>` with `Title`, `Priority`, `Tags`, and `Click` headers); mobile & desktop apps available, or self-hostable.
- **How it enhances `deco`:**
  - Add `--notify-topic <topic>` (or `notify.ntfyTopic` in `.devcli.json`) to `deco store cert-watch`, `deco release store`, and `deco vm` capture runs.
  - Sends an instant phone/desktop alert when certification transitions (`PreProcessing` -> `Certification` -> `Published` / `ActionRequired`), when a login window needs attention, or when an overnight release finishes.

### 3.2 Discord / Slack / Teams Incoming Webhooks
- **Cost & Auth:** Free on any workspace/server via a single webhook URL stored in env vars (`DECO_NOTIFY_WEBHOOK`, redacted under `--dry-run`).
- **How it enhances `deco`:**
  - Emit structured release summaries (`store inspect` diff + WACK verdict + certification status) straight to a team/personal channel.

---

## 4. Architecture, Systems & `.NET 11` Methods to Upgrade `deco`

### 4.1 Native MCP Server Mode (`deco mcp`)
- **Tech:** Official **`ModelContextProtocol` C# SDK** (`modelcontextprotocol/csharp-sdk`) over `stdio` transport (logging routed exclusively to `stderr` so `stdout` stays clean JSON-RPC).
- **Why it matters:**
  - Instead of AI agents spawning shell commands and regex-parsing console output, `deco mcp` exposes `store_inspect`, `store_price`, `store_upload_shots`, `store_fill_listing`, `release_store_check`, `wack`, and `doctor` as typed `[McpServerTool]` endpoints with JSON schemas and structured `PortalRemediation` errors.

### 4.2 `.NET 11` Native AOT + `System.Text.Json` Source Generation
- **Tech:** `PublishAot=true` (or R2R + trimming) with `[JsonSerializable]` source-generated contexts for `.devcli.json`, `StoreInspect`, `StoreShots`, and `--format json` outputs.
- **Why it matters:**
  - Drops CLI startup latency to `<20ms`, shrinks the self-contained Windows installer payload (`deco-<ver>-win-x64-setup.exe`), and eliminates reflection-based JSON serialization overhead.

### 4.3 Hybrid Partner Center Strategy (REST/CLI Read + Browser Write)
- **Pattern:**
  - Keep **reads & preflight** (`store inspect`, `store cert-watch`, `release store --check`, API baseline snapshots) on `msstore` / Partner Center Submission API (`manage.devcenter.microsoft.com`) — fast, deterministic, zero browser overhead.
  - Keep **writes on advanced-pricing apps** (`store price`, `store upload-shots`, `store fill-listing`, `store portal`) on the hardened CloakBrowser/Playwright engine with smart auth saving/hiding, auto dependency setup, and API read-back verification.

### 4.4 WinGet Automation (`wingetcreate` + `winget-pkgs` Schema)
- **Tech:** Microsoft's free `wingetcreate` CLI (`wingetcreate update DevEcosystem.Deco -v <ver> -u <url> -s`) integrated into `publish-release.yml` or a `deco release winget` helper.
- **Why it matters:**
  - Automatically generates and validates the exact multi-file WinGet manifest (`version`, `defaultLocale`, `installer` including `ProductCode`) from the published GitHub Release URL and SHA-256, eliminating manual YAML edits.

---

## 5. Prioritized Integration Roadmap

| Priority | Integration | Target Command(s) | Effort | Cost |
|---|---|---|---|---|
| **P0** | **OSV.dev batch API** (`api.osv.dev/v1/querybatch`) | `release store --check`, `doctor` | Low | Free, no key |
| **P0** | **`ntfy.sh` push alerts** | `store cert-watch`, `release store` | Low | Free, no key |
| **P1** | **Native MCP server (`deco mcp`)** (`ModelContextProtocol` SDK) | All `store`, `release`, `doctor` tools | Medium | Free, OSS |
| **P1** | **LanguageTool grammar check** (`api.languagetool.org/v2`) | `store listings`, `store fill-listing` | Low | Free tier / OSS |
| **P1** | **Windows.Media.Ocr marker check** | `store shots`, `store upload-shots` | Medium | Free, built-in |
| **P2** | **GitHub Artifact Attestations** (`actions/attest@v4`) | `.github/workflows/publish-release.yml`, `update` | Low | Free (public repo) |
| **P2** | **`oxipng` lossless PNG compression** | `store shots`, `icon` | Low | Free (MIT) |
| **P2** | **MyMemory / LibreTranslate draft scaffolding** | `store listings --scaffold-locales` | Low | Free tier / OSS |
| **P3** | **`.NET 11` `System.Text.Json` source gen & Native AOT** | Solution-wide | Medium | Built-in |
