# Security & Privacy

> [Overview](./README.md) · [Contributing](./CONTRIBUTING.md) · [API contracts](./API.md) · [Architecture](./ARCHITECTURE.md#security-design)

## Supported Versions

[`DeskMate.sln`](./DeskMate.sln) (.NET / Avalonia) is the sole supported implementation and security boundary. We accept reports against `main` (`v0.1.0`). The owner approved the Phase 3 UI lock on 2026-12-02 and authorized Phase 4 Milestone 1, which enables Windows Credential Manager storage. [Phase record](./DEVELOPMENT_GUIDE.md#phase-4-milestone-1--windows-credential-manager)

| Area | Active (`v0.1.0`, Phase 4 Milestone 1) | **Planned (Phase 4/5)** |
|---|---|---|
| Capture and sessions | On-device Windows picker previews, single-window access guard, and a target-loss watchdog. Sessions and provider responses are simulated in Debug and Release. | Live Windows capture and provider sessions after explicit start, source selection, required OS consent, and provider/model disclosure. |
| Credentials and data | Windows Credential Manager stores keys for the current Windows account. Settings and disclosure acknowledgements persist separately. History uses sample records. | Local operational History persistence with 90-day retention and the Linux Secret Service adapter. |
| Providers and updates | Mock catalog and update check, declarative JSON validation, credential-origin policy, and artifact verification contracts. The update result identifies itself as a preview. | Reviewed provider adapters, trusted remote catalog and update downloads, verification of downloaded bytes, and approved Windows installer publisher verification. |

The Debug installer preview clears the masked API key draft on step exit or close and blocks acceptance when it cannot display the bundled Terms. [App service wiring](./src/DeskMate.App/AppServices.cs) · [Installer](./src/DeskMate.App/Views/Installer/InstallerWindow.axaml.cs)

## Enforced Security Boundaries

### Capture privacy and single-window isolation

- The picker renders thumbnails on-device to help users choose a window. Nothing is transmitted before session start, and the Phase 3 simulation sends no media after start either. The picker shares four background worker slots across refreshes and skips Windows source bitmaps above 4096 pixels on either side, falling back to an icon or placeholder. [Picker UI](./src/DeskMate.App/Views/Dialogs/WindowPickerDialog.axaml) · [Windows picker](./src/DeskMate.App/Capture/WindowsWindowPickerService.cs)
- Before a window session locks, the picker cancels and drains pending enumeration, thumbnail, and icon work and blocks new work through the handoff. If a native preview call outlasts the drain timeout, session start is blocked and the worker stays tracked until it returns. [Start flow](./src/DeskMate.App/Views/HomeView.axaml.cs) · [Picker work queue](./src/DeskMate.Application/Capture/PickerWorkQueue.cs)
- `ICaptureScopeGuard` holds an immutable `CaptureScopeLock` with the selected `(HWND, PID)`. It blocks enumeration and foreground discovery while locked. Window-specific picker access checks both the handle and the live owning PID. A one-second watchdog runs only while locked, including when DeskMate is minimized or hidden. Target closure or PID change releases the affected lock on the UI dispatcher and triggers `CaptureSourceLost` without switching to Full Screen or another window. [Guard](./src/DeskMate.Application/Capture/CaptureScopeGuard.cs) · [Watchdog](./src/DeskMate.Application/Capture/SessionWindowWatchdog.cs) · [Runtime tests](./tests/DeskMate.UnitTests/CaptureRuntimeSafetyTests.cs)
- **Planned (Phase 4/5).** Live window sessions must use `Windows.Graphics.Capture` with `CreateForWindow` for single-surface isolation. Desktop-composited capture using `BitBlt` or `CopyFromScreen`, and monitor capture using `CreateForMonitor`, are prohibited in window mode. Overlay exclusion via `WDA_EXCLUDEFROMCAPTURE` requires verification against actual frames on supported Windows configurations. [Capture plan](./ARCHITECTURE.md#session-and-media-flow)

### Credentials, local data, and diagnostics

- DeskMate ships no telemetry, hidden analytics, or automatic crash uploads. It writes no transcripts, captured frames, or microphone audio to disk. `HistoryRecord` contains operational metadata and records the capture source solely as `HistoryCaptureKind.Window` or `HistoryCaptureKind.FullScreen`. Window titles and process names can appear in the local picker and are excluded from History. [History contract](./src/DeskMate.Domain/History.cs)
- `%LocalAppData%\DeskMate\settings.json` is capped at 256 KiB with a JSON depth limit of 16. The store refuses reparse-point paths, writes via a unique same-directory temp file and atomic replacement, and uses a path-based mutex to serialize writes across instances. When possible it moves corrupt data to a unique timestamped backup that preserves the original bytes. `Flush()` reports failure, keeps the pending snapshot for retry, and the UI warns if saving a disclosure acknowledgement fails. [Preferences persistence](./src/DeskMate.Application/UserPreferencesPersistence.cs) · [Persistence tests](./tests/DeskMate.UnitTests/UserPreferencesPersistenceTests.cs)
- API keys and tokens belong outside settings and manifests. Hydration, save, and runtime edits accept only options declared by installed models whose values pass validation. Secret-like keys are excluded. The bounds are 32 model buckets, 16 options per model, 64 characters per key, and 256 per value. `ModelSessionStartRequest.ToString()` redacts `CredentialSecret` and omits raw model options. [Option rules](./src/DeskMate.Domain/Catalog/ProviderManifestModels.cs) · [Diagnostic formatting](./src/DeskMate.Domain/Session/ModelSessionContracts.cs)
- Both Windows builds use generic Credential Manager entries under `DeskMate:Provider:<provider-id>` with current-user, same-machine persistence. The adapter caps keys at 2048 UTF-8 bytes, zeroes its native secret buffers before release, and returns errors without echoing the key. Tests and non-Windows hosts use process-local memory. The active catalog contains example providers and saving makes no provider request. [Credential port](./src/DeskMate.Application/Credentials/ICredentialVault.cs) · [Windows adapter](./src/DeskMate.App/Credentials/WindowsCredentialVault.cs)

### Provider manifests, consent, and artifacts

- Tier 1 JSON manifests are declarative only and require a registered protocol adapter. Phase 3 registers the mock adapter. Unreviewed third-party DLL loading is outside the MVP. [Provider contract](./API.md#tier-1--declarative-json-provider-manifests) · [Adapter registration](./src/DeskMate.App/AppServices.cs)
- `ProviderManifestValidator` requires authenticated manifests to bind `auth.credentialKey` to their own provider ID. Remote endpoints require HTTPS/WSS and reject URI user info, private, loopback, and link-local IP literals, and local hostnames. Adapters with a `-local` protocol ID can use HTTP/WS only on loopback, and secure schemes for those adapters are also loopback-only. `termsUrl` requires public HTTPS. These are static URL checks. [Manifest validator](./src/DeskMate.Application/Catalog/ProviderManifestValidator.cs) · [Endpoint and auth policy](./src/DeskMate.Domain/Catalog/ProviderManifestModels.cs)
- Manifest limits include 128 KiB of UTF-8, JSON depth 16, 2048 characters per string, and 64 models with up to 16 setting definitions each. Provider and model IDs are limited to 64 characters. The validator rejects duplicate JSON property names and Windows reserved device names as provider IDs. Versions use the stable SemVer 2.0.0 core `MAJOR.MINOR.PATCH` with no leading zeros, prerelease, or build suffix. [Manifest and artifact tests](./tests/DeskMate.UnitTests/ExtensibilityContractsTests.cs)
- The first start requires the model's disclosure acknowledgement. It is stored locally by `(providerId, modelId)`. Saving, replacing, or removing a provider credential clears only that provider's acknowledgements. Legacy bare acknowledgements migrate only where the shipped provider ownership can be established. [Model identity](./src/DeskMate.Domain/Catalog/ProviderModelIdentity.cs) · [Acknowledgement state](./src/DeskMate.Application/MockUiStateStore.cs)
- `Sha256Digest` compares all 32 digest bytes in constant time. Verification contracts check the requested and effective HTTPS origins and the digest of the supplied bytes. The Windows installer contract also requires signature and approved-publisher evidence. The current mock services perform no remote downloads. [Digest and origin contracts](./src/DeskMate.Domain/Updates/AppUpdateModels.cs) · [Installer verification contract](./src/DeskMate.Application/Updates/IUpdateCheckService.cs)
- **Planned (Phase 4/5).** Live adapters must bind credential lookups to the reviewed provider and origin, check resolved remote addresses at connection time, and prevent HTTP redirects from forwarding credentials across changes to scheme, canonical host, or effective port. Activate only schema-validated manifest bytes verified against trusted registry metadata. Verify both SHA-256 and an approved Authenticode publisher on the downloaded installer before launch.

### CI and preview controls

CI grants `contents: read`, pins both GitHub Actions to full commit SHAs, disables checkout credential persistence, and restores NuGet dependencies with `--locked-mode` for Debug and Release. [Windows CI workflow](./.github/workflows/ci.yml)

Developer-only mock state switchers, outcome controls, and installer/tray preview shortcuts are gated by `#if DEBUG`. Both builds identify simulated capture and update checks and label the credential storage backend. Unexpected nonfatal update-check errors show a retry state without exposing exception details. [Capture status](./src/DeskMate.App/Views/CaptureView.axaml.cs) · [Update status](./src/DeskMate.App/Views/AboutView.axaml.cs)

## Reporting a Vulnerability (Private Disclosure)

Use GitHub **Security → Advisories → Report a vulnerability** to send a private report when available. If private reporting is unavailable, ask a maintainer for a private contact channel without sharing vulnerability details publicly. Keep reports out of public Issues, Discussions, and pull requests.

- Include the DeskMate version or commit, Windows version and build, and whether DeskMate was built in Debug or Release.
- Describe how to reproduce the issue, the observed behavior, and who or what could be affected. Use redacted evidence and omit API keys, private window titles, and captured media.
- Follow up through the same private channel. Maintainers aim to acknowledge reports promptly as availability permits. A fixed response window has yet to be published.
