# Microsoft Store releases

PHP DevTray is packaged as a self-contained Windows x64 MSIX for submission to Microsoft Store. Microsoft signs the package after certification and distributes app updates. No SignPath account, signing certificate, installer hosting, or WinGet submission is used. Release tags always prepare a downloadable upload artifact; once configured, the same workflow automatically submits updates using Microsoft's Store Developer CLI.

## One-time setup

1. Register a [Microsoft Store developer account](https://developer.microsoft.com/microsoft-store/register/) and reserve the app name in Partner Center. Choose the **MSIX/AppX** submission route. The MSI/EXE route still requires publisher-managed signing and is not used here.
2. The reserved app identity is already recorded in `packaging/AppxManifest.xml`: package name `LilianMoulanier.PHPDevTray`, publisher `CN=737AB8E3-B8A7-4EB3-B41A-E15E782D42DB`, and publisher display name `Lilian Moulanier`. These are public identifiers. Keep them consistent with **Product management > Product identity** in Partner Center.
3. Create a GitHub Actions environment named **store**. Allow release tags (`v*`); also allow `main` if you want to dispatch the workflow from `main` with an existing tag. Configure reviewers if desired. Package-only runs need no variables or secrets with the committed identity. The workflow supports these optional environment variables to override it:

| Variable | Partner Center value |
| --- | --- |
| `STORE_PACKAGE_NAME` | `Package/Identity/Name` |
| `STORE_PUBLISHER` | `Package/Identity/Publisher`, including `CN=` |
| `STORE_PUBLISHER_DISPLAY_NAME` | `Package/Properties/PublisherDisplayName` |

No Store API credentials are needed for the manual upload flow. Old `release` environment secrets and variables used for SignPath and WinGet can be removed from GitHub separately; deleting the workflows does not delete server-side configuration.

## Enable automatic Store updates

Complete the app's **first publication through Partner Center** before enabling this. Microsoft requires the app to be live before the CLI can publish updates. Configure the Entra ID application in Partner Center with the **Manager** role, following Microsoft's [Store CLI prerequisites](https://learn.microsoft.com/windows/apps/publish/msstore-dev-cli/overview) and [GitHub Actions setup](https://learn.microsoft.com/windows/apps/publish/msstore-dev-cli/github-actions).

Add these **secrets** to the GitHub **store** environment (do not put their values in source files or workflow inputs):

| Secret | Value |
| --- | --- |
| `PARTNER_CENTER_TENANT_ID` | Microsoft Entra tenant ID associated with Partner Center |
| `PARTNER_CENTER_SELLER_ID` | Numeric **Seller ID** from Partner Center > Account settings > Organization profile > Legal info, or Identifiers > Publisher. Copy digits only (for example `12345678`); not the publisher GUID/`CN=...`, Store product ID, tenant ID, or client ID. The CLI requires a positive 32-bit integer. |
| `PARTNER_CENTER_CLIENT_ID` | Entra application/client ID with Partner Center access |
| `PARTNER_CENTER_CLIENT_SECRET` | That application's client secret; renew it before it expires |

Add these **environment variables**:

| Variable | Value |
| --- | --- |
| `STORE_PRODUCT_ID` | PHP DevTray's public Store product ID: `9PN0LRQ4PG5Z`. Verify it in Partner Center > Product management > Product identity. This is not the MSIX package name, publisher GUID, or Entra application/client ID. |
| `STORE_AUTOPUBLISH` | `true` to submit every matching release-tag push automatically; otherwise tags only build the artifact |
| `STORE_FLIGHT_ID` | Optional existing package-flight ID; leave unset to use the app's existing Store audience |

The workflow pins the Microsoft publisher action and CLI version, preserves the app's existing pricing, and submits the one freshly built MSIX. Credentials remain on the disposable GitHub-hosted Windows VM, which GitHub decommissions after the job. The CLI's `reconfigure --reset` command requires interactive confirmation and is intentionally not used in this unattended workflow. A shared concurrency group serializes releases so two tags cannot submit simultaneously. Missing required configuration fails an explicitly requested submission after preserving the downloadable package artifact.

If an older workflow reports **Submission commit success** followed by **Could not clear the temporary Store CLI credentials**, the package was already submitted. Check its certification status in Partner Center; do not publish the same package again just to retry cleanup. The cleanup error does not roll back the Store submission.

If the CLI fails in `RetrieveSellerId` with `System.FormatException`, correct `PARTNER_CENTER_SELLER_ID` in the GitHub **store** environment. GitHub replaces secret values with `***` in logs; that masking does not mean the CLI received literal asterisks. The workflow validates the numeric format before invoking the CLI. Run **Release to Microsoft Store** from `main` with the original tag and **publish** checked to retry with the corrected workflow; rerunning an old failed job uses its original workflow revision.

If the CLI reports **Could not retrieve your application**, the message does not distinguish an incorrect product ID from authentication, authorization, or service failures. The workflow first performs a read-only `msstore apps get`, then lists accessible apps if lookup fails, before attempting any upload. Confirm `STORE_PRODUCT_ID=9PN0LRQ4PG5Z` in the GitHub **store** environment. If PHP DevTray is not listed, verify that the Entra application matching `PARTNER_CENTER_CLIENT_ID` is added under Partner Center > Account settings > User management > Microsoft Entra applications, has the **Manager** role and access to PHP DevTray, and belongs to the configured tenant associated with the Store developer account. Also verify the secret is the client secret **value**, not its identifier, and has not expired. A successful `msstore reconfigure` saves configuration; it does not establish that these credentials can retrieve this app. If listing itself fails, inspect its authentication/API error rather than assuming the product ID is wrong.

Manual runs have a **publish** checkbox, defaulting to **false**. Checking it submits that tag once, even if `STORE_AUTOPUBLISH` is disabled; leaving it unchecked remains package-only even when tag auto-publishing is enabled. Select the workflow from `main` to use the newest automation with an existing source tag. Do not resubmit an already released Store package version; bump `StorePackageVersion` and create a new matching app-version tag for updates.

Successful CLI submission means the package has been submitted for Microsoft processing, not necessarily that certification or rollout has completed. Check Partner Center for the final publication state. This workflow updates packages; it does not overwrite the Store listing, screenshots, age ratings, or pricing.

## Versioning

`Directory.Build.props` contains two related versions:

- `Version` and `InformationalVersion` describe the app, currently `0.8.3` / `0.8.3-preview`. The Git tag must match `v` plus `InformationalVersion` without build metadata: currently `v0.8.3-preview`.
- `StorePackageVersion` is the four-part numeric MSIX identity version, currently `1.0.4.0`. Its first part must be nonzero; its fourth part must stay `0` for Store use. Increment this version for each new package version sent to the Store, including previews. The Store version does not mean the app has reached feature version 1.0.

Preview suffixes cannot be encoded in an MSIX identity version. Use a private audience/package flight in Partner Center to test a preview before public availability; a `-preview` Git tag by itself does not create a private Store release. When automatic submission is enabled, configure `STORE_FLIGHT_ID` for an existing flight if that is the intended preview destination.

## Build and submit

1. Set the versions, commit and push, then push a matching release tag, or manually run **Release to Microsoft Store** from `main` with an existing tag. Select **publish** only when you intend to submit that package.
2. The workflow uses a GitHub-hosted `windows-2025` runner, the SDK selected by `global.json`, and the runner's Windows SDK `MakeAppx.exe`. It builds the app, runs the existing checks, publishes both the WPF app and CLI self-contained, validates the source/payload version, generates icons and the manifest, and packages with MakeAppx validation enabled.
3. If automatic submission is configured/requested, the workflow authenticates with the Store CLI and submits the MSIX to the configured app or flight. Otherwise, download the **microsoft-store-submission** workflow artifact and upload its `.msix` to the app's **Packages** page in Partner Center. The checksum and JSON identity summary are for verification and are not uploaded as packages.
4. Complete the listing, screenshots, privacy policy, support information, age ratings, pricing/availability and certification notes in Partner Center. Set the intended audience/release schedule, then submit for certification. Microsoft signs accepted MSIX packages; do not upload the old Inno Setup EXE or a development-identity package.
5. Customers install and update through Microsoft Store after approval/publication. The workflow summary distinguishes package-only runs from submitted packages; GitHub Actions success does not guarantee the app is live yet.

Branch pushes and pull requests run **Build Microsoft Store package**, using a clearly marked development identity and no Store configuration. Its **development-msix** artifact is only for packaging verification; it cannot be submitted as this app's Store package.

## Local build

Requirements: Windows x64, .NET 10 SDK, PowerShell, and Windows SDK with `MakeAppx.exe` (10.0.19041 or newer). The script discovers an installed x64 Windows SDK, or accepts `-MakeAppxPath` explicitly.

```powershell
.\scripts\build.ps1 -Publish
.\scripts\build-store-package.ps1
```

The package uses the committed Partner Center identity by default. `-PackageName`, `-Publisher` and `-PublisherDisplayName` can override it. To check packaging with a separate development identity instead:

```powershell
.\scripts\build-store-package.ps1 -DevelopmentIdentity
```

Outputs are under ignored `artifacts/store/`: the unsigned `.msix`, SHA-256 sidecar, identity summary, and a fresh `layout-<id>` directory for inspection. The existing application logo has one vector source, `src/PhpDevTray.App/Assets/AppLogo.xaml`. `scripts/new-app-icons.ps1` renders it into the native multi-size ICO during every app build and into Store PNGs through `scripts/new-store-assets.ps1`. Window/taskbar and notification icons use this same logo; notification status is a small badge, rendered at the taskbar monitor's DPI. The full app and `cli/` bundle are included; Caddy, FrankenPHP, PHP and Mailpit distributions and user data are not packaged.

To export the same logo for the Store listing (300px/1024px PNG and SVG), run `scripts/new-app-icons.ps1 -OutputDirectory artifacts/store-listing -ListingAssets`.

The unsigned package is intended for Store upload, not installation by customers. For local packaged testing, use Developer Mode and register its layout with `Add-AppxPackage -Register <absolute-layout-path>\AppxManifest.xml`, or sign a copy with a locally trusted test certificate. Do not add the special unsigned-testing publisher OID to a Store submission identity. Test-only signing/trust and Developer Mode are not enabled by the build scripts.

## Certification and packaged acceptance

The app is a full-trust desktop application (`packagedClassicApp`, `mediumIL`) and declares **runFullTrust**. In Partner Center, explain that it manages explicitly downloaded/imported Caddy, FrankenPHP, PHP and Mailpit processes for local development, reads selected site folders, opens loopback listeners, and uses Windows Job Objects to contain owned service processes. The tray runs without elevation. The optional Microsoft Visual C++ installer can request elevation to update the shared Windows runtime. Microsoft reviews capability requests and the app's runtime downloads; packaging alone does not establish Store eligibility.

Store workspace data is stored under `%LOCALAPPDATA%\Packages\<PackageFamilyName>\LocalState\PhpDevTray`. It survives app updates, but Windows removes package-owned data on uninstall/reset. Export anything you want to retain first. Unpackaged development builds use `%LOCALAPPDATA%\PhpDevTray`; existing development profiles are not automatically migrated.

Command-line PHP uses the native launcher deployed to the workspace's `bin/php.exe`, with `launcher.json` beside it. **Settings > Command-line PHP > Make PHP available in terminals** is off by default in both builds. Enabling prepends only that stable directory to the user PATH (`HKCU\Environment\Path`); switching versions changes the selection file. CLI processes remain independent of the tray's service Jobs. The package registers no App execution alias. A custom `--data-directory` uses its own launcher/selection. Other profiles are separate PATH entries; disabling one removes only that entry. Machine PATH entries and shell commands can take precedence; use `where.exe php` and PowerShell `Get-Command php -All` to diagnose. Restart terminal applications and IDEs after a change.

User PATH edits are not tracked for MSIX uninstall cleanup. Disable integration before uninstall/reset, or remove only the old workspace's `bin` entry afterward using Windows Environment Variables. Preserve all unrelated entries. The default package path is stable across updates; unpackaged and packaged profiles do not migrate into each other.

Before a public submission, run Windows App Certification Kit on the package and test an installed package, ideally through a private Store flight:

- Start menu launch, tray restore, minimize/close preserving services, and explicit Exit stopping them.
- Enable/disable **Settings > Startup > Start PHP DevTray with Windows**, sign out/in, and verify that configured services start with only the tray icon. Confirm Windows Startup settings can disable it, that the app reports this state, and that a manual launch opens the manager. Repeat after a package update.
- Runtime downloads/imports, Visual C++ prerequisites, PHP extensions, FrankenPHP site access outside package storage, Mailpit capture, and PHP patch activation/recovery.
- Confirm a fresh profile leaves user PATH unchanged. Enable terminal integration, then inspect `HKCU\Environment\Path` from a new ordinary external terminal: the physical LocalState workspace `bin` must be first among user entries, with unrelated text/references preserved. Verify `where.exe php`, `php -v`, arguments, working directory, stdin/stdout/stderr, exit codes and CLI lifetime after tray Exit. Repeat from a sandboxed command host such as Codex. Switch the default channel and patch; the same launcher path must run the new selection. Test a custom profile, duplicate entries and conflicts with another PHP installation (including machine PATH). Disable and confirm only the matching entry disappears, independently of Windows alias settings.
- Update an installed package to a higher `StorePackageVersion`, confirm workspace/launcher/PATH retention, and verify uninstall/reset behavior using a disposable profile. Disable integration before removal and confirm unrelated PATH entries survive. Also test removal while enabled: package data disappears but the stale user PATH entry needs manual removal. When updating an older alias-based package, confirm Windows removes its alias registration and the app offers the opt-in toggle. Exit the tray app and stop independent CLI sessions before testing an update.

These packaged-runtime checks require an installed package and are separate from the existing unpackaged process/UI regression checks and MakeAppx schema validation.

### 0.8.3-preview release preparation (2026-12-07)

Release files are prepared for app `0.8.3-preview`, MSIX `1.0.4.0`, and the future tag `v0.8.3-preview`. The Store artifact remains unsigned. A separately signed `PhpDevTray.Development` package was installed and tested alongside the original Store installation; no Store submission or tag push was performed.

| Check | Result |
| --- | --- |
| Release build, backend/process checks and WPF UI checks | PASS; self-contained app and native CLI published locally |
| NuGet restore and vulnerability audit, including transitive dependencies | PASS; no vulnerable packages reported; previous NU1900 connectivity warning resolved |
| MakeAppx manifest/payload validation | PASS for Store and development identities; no execution alias in the candidate |
| Installed Settings and window lifecycle smoke | PASS; native terminal toggle present, contrast/layout checks passed, minimize/close lifecycle checked |
| Packaged PATH opt-in, persistence and disable | PASS using the release coordinator under `Invoke-CommandInDesktopPackage -PreventBreakaway`; external process observed only the prepended physical workspace `bin`, and disabling restored the original raw user PATH exactly |
| Fresh external terminal environment | PASS; `where.exe php` selected the test native launcher first and `php -v` reported PHP 8.5.13 |
| Stable launcher selection, arguments and streams | PASS for PHP 8.4.28 and 8.5.13; working directory, quoted/Unicode arguments, stdin/stdout/stderr and exit code 37 matched direct PHP. This machine's console encoding produced the same Unicode mojibake with direct PHP and the launcher |
| Package update | PASS from a synthetic development baseline 1.0.3.0 with a unique legacy test alias to candidate 1.0.4.0; alias removed, LocalState retained, enabled settings and launcher selection retained byte-for-byte, stable PATH unchanged and PHP still usable |
| Reset and uninstall | PASS with integration disabled and enabled; package workspace removed, unrelated PATH preserved, and the documented stale entry left when enabled. The test entry was removed afterward |
| Real runtime integration | PASS: verified upstream PHP 8.4/8.5 and Mailpit downloads, OpenSSL/OPcache changes, service readiness, SMTP capture, mail persistence, independent CLI survival after manager disposal and exit-code forwarding |
| Real PHP patch updates | PASS: live and stopped-channel activation/rollback between 8.4.26 and 8.4.28, retaining the old patch and stable CLI selection |

Windows App Certification Kit **10.0.28000.2957** completed a full installed-package run with overall **WARNING**: 22 checks passed, one optional check failed and one required check warned. The optional **Blocked executables** scan flags intentional process-launch APIs and string matches in bundled .NET/WPF libraries (including `cmd`, `MSBuild`, `CDb` and `dNX`). The **DPIAwarenessValidation** warning follows an internal `BinaryInfoClass.IsPerMonitorV2DPIAwarenessSet` COM `E_FAIL`; `mt.exe` confirms the embedded `PerMonitorV2` manifest, and native runtime queries confirm process awareness `2` and window `PerMonitorV2=true`. No required check reported FAIL. These findings are review notes, not a clean WACK pass or a guarantee of Store acceptance.

Local evidence is under ignored `artifacts/`: `release-build.log`, `release-083-vulnerabilities.json`, `release-083-wack.xml` / `.htm`, `release-083-wack-summary.json`, packaged acceptance logs, Settings screenshot/QA output, and real-runtime/patch-update reports. The first runtime attempts timed out during PHP validation; standalone validation succeeded and the final complete runtime run passed without changing application timeouts.

The original Store package/data were preserved. The separate development candidate remains installed with terminal integration off and the original user PATH restored. The explicitly approved temporary test certificate trust was removed from both machine and user `TrustedPeople` stores after testing. Reinstalling a self-signed package requires trusting its certificate again. A real Store-signed update/private flight and sign-out/sign-in startup acceptance remain manual release checks; the test session did not sign the user out or submit anything to Microsoft.

References: [Store signing](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options), [package requirements and versioning](https://learn.microsoft.com/windows/apps/publish/publish-your-app/package-version-numbering?pivots=store-installer-msix), [desktop packaging behavior](https://learn.microsoft.com/windows/msix/desktop/desktop-to-uwp-behind-the-scenes), and [Store policies](https://learn.microsoft.com/windows/apps/publish/store-policies).
