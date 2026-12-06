# Microsoft Store release walkthrough

This guide separates local preparation from Partner Center decisions and
actions. The exact fields required depend on the app, account, and current
Partner Center workflow. Do not copy example values into a real submission.

## 1. Confirm the app and publication state

Before changing release files or Store settings, have the app owner confirm:

- The repository and app identity to release.
- Whether the app is not yet created, created but never published, or already
  published.
- The intended tester audience and allowed release actions.
- The approved package, locales, market availability, and pricing decisions.

Do not treat “flight” as a generic term for every private test. Microsoft's
guidance distinguishes a **private audience** for restricting an unpublished
app from **package flights**, which distribute alternate packages for an
already-published app. Choose the documented path that matches the actual
Partner Center state.

## 2. Prepare and validate the local package

Initialize the app repository and inspect its resolved settings:

```powershell
deco onboard
deco init --interactive
deco info
deco doctor --workflow build
```

Review the command-specific help and local outputs before continuing:

```powershell
deco build msix --help
deco smoke --help
deco wack --help
deco store listings --help
deco store shots --help
deco store evidence --help
```

Run the app's appropriate build and validation commands. Verify the package
identity, architecture, version, publisher, and signing configuration against
the app owner's approved release settings. WACK reports technical test
results; it does not certify or publish the app.

Keep generated screenshots, listings, and evidence in the app's approved
release locations. Review content and screenshots with the owner before
upload. A green local validation is not authorization to change Store
visibility or submit a release.

## 3. Complete the first submission in Partner Center

For a new app, create the app and complete its first publication through
Partner Center. Follow Microsoft's current [getting-started
guide](https://learn.microsoft.com/en-us/windows/apps/publish/get-started)
and [MSIX submission checklist](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/create-app-submission).
The app owner must provide the product name, Store properties, age-rating
answers, packages, listing content, availability, pricing, and submission
options. `deco` must not invent or silently set these values.

The [Microsoft Store Developer CLI](https://learn.microsoft.com/en-us/windows/apps/publish/msstore-dev-cli/overview)
is for later publishing operations. It cannot create a Partner Center app,
and its documented account setup uses Microsoft Entra credentials rather
than a personal Microsoft account. Use `deco doctor --workflow store-api` to
inspect local Store API prerequisites; the report shows environment variable
names and readiness only, never credential values.

Browser-based portal workflows are separate. They require a deliberate
`deco store portal-auth` sign-in and should not be started by `deco onboard`
or a basic doctor run.

## 4. Set up tester access

Before enabling any audience or submitting a tester build, confirm the
distribution plan with the app owner:

- **Unpublished app:** consider Partner Center's [private audience
  workflow](https://learn.microsoft.com/en-us/windows/apps/publish/beta-testing-and-targeted-distribution)
  when the listing should remain unavailable to the general public.
- **Already-published app:** use package flights only when alternate packages
  need to be distributed to selected testers under the published product.

The owner should verify tester identity/access, package assignment, listing
visibility, and any production-impacting settings in Partner Center. `deco`
does not choose or change the audience as part of onboarding.

## 5. Track certification and outcome

Partner Center runs certification and decides whether and when to publish.
The [MSIX certification process](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/app-certification-process)
includes security, technical-compliance, and content-compliance checks.
Review the live submission state in Partner Center, respond to requested
actions, and record the actual tester path that the owner approved.

Do not record credentials, private submission payloads, or tester personal
data in repository documentation. A successful upload, a completed local
check, or a CLI exit code is not evidence that Microsoft certified or
published the app.
