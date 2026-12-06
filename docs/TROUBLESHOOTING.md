# Troubleshooting

Use the narrowest read-only diagnostic that matches the task. Avoid
`--full` unless you deliberately want a live portal-login check.

| Symptom | Diagnostic | Safe next step |
|---|---|---|
| `deco` is not recognized | `Get-Command deco` and `deco --version` | Open a new terminal after installation; check that the per-user install folder is on PATH. |
| The repo is not configured or the app ID was guessed | `deco info` and `deco doctor --workflow basic` | Review the repository root, then use `deco init --interactive` or supply the app ID explicitly. |
| Several project files exist | `deco init --interactive` | Select the actual app project; do not select a test project by assumption. |
| The wizard proposes replacing files | Inspect the displayed file paths and manifest before confirming | Cancel to leave files unchanged. Use `--force` only when replacement is intentional. |
| Build command reports a missing SDK | `deco doctor --workflow build` | Install the .NET 10 SDK only if the selected source/app build needs it. The self-contained `deco` installer does not need the SDK to run. |
| Store API setup is incomplete | `deco doctor --workflow store-api` | Configure the documented `DECO_STORE_*` identity variables through an approved secret store. The report never prints values. |
| Portal browser profile is missing | `deco doctor --workflow store-portal` | Run `deco store portal-auth` only when you choose a browser-based portal workflow. Do not paste credentials into chat, files, or command history. |
| Hyper-V VM checks are unavailable | `deco doctor --workflow hyperv` | Check Windows edition/features and the configured VM name. Hyper-V is optional unless using the VM capture backend. |
| Sandbox checks are unavailable | `deco doctor --workflow sandbox` | Confirm Windows Sandbox support and the feature state. Sandbox is optional unless using that capture backend. |
| A local check passes but Store status is not visible | `deco onboard` and Partner Center | Local checks do not certify or publish an app. Confirm submission state and requested actions in Partner Center. |
| Unsure whether testers need a private audience or package flight | Review the app's publication state with its owner | Private audience is intended for an unpublished app; package flights apply to an already-published app. Never change visibility without approval. |

`deco onboard` is read-only and performs no browser or Partner Center login.
`deco doctor` defaults to the `basic` workflow. Use
`deco doctor --workflow all` for the broad local matrix, or choose `build`,
`store-portal`, `store-api`, `hyperv`, or `sandbox` for a scoped report.
