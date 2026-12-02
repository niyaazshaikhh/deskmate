# Security Policy

> [Overview](./README.md) · [Contributing](./CONTRIBUTING.md) · [API & BYOK boundaries](./API.md#credentials-and-validation) · [Architecture security design](./ARCHITECTURE.md#security-design)

DeskMate handles sensitive desktop screen context, optional microphone audio, and user-owned AI provider API keys (**BYOK**). Protecting user credentials and local data boundaries is core to every release.

## Supported Versions

| Version | Branch / Status | Security Support |
|---|---|---|
| `v0.1.0` | `main` (Phase 3 mock-only UI & port baseline) | Security reports accepted on `main` |

## Reporting a Vulnerability (Private Disclosure)

**Please do not report security vulnerabilities in public GitHub Issues, Discussions, or Pull Requests.**

Use **GitHub Security Advisories** (**Security → Advisories → Report a vulnerability** on the repository) to submit a confidential report. Please include:

- A concise description of the issue and potential impact (e.g., credential leakage, unverified manifest execution, capture scope bypass, privilege escalation).
- Step-by-step reproduction instructions, affected file paths, and Windows/Avalonia build details.
- Any suggested remediation or mitigation, if available.

We aim to acknowledge reports promptly, validate fixes in private, and credit reporters in release advisories if desired.

## Enforced Security Boundaries

Contributors and reviewers must maintain these invariants across every PR:

1. **Strict BYOK Credential Isolation:**
   - API keys and auth tokens must **never** be persisted in `%LocalAppData%\DeskMate\settings.json` (`JsonFileUserPreferencesStore`), SQLite history databases, JSON provider manifests, logs, crash dumps, exception messages, or screenshots.
   - Live keys live strictly in the OS-backed credential store (Windows Credential Manager / Linux Secret Service) behind a reviewed credential vault boundary.
   - The Phase 3 credential manager keeps only configuration status in memory. The installer clears the masked draft on navigation or close and requires a readable bundled Terms document for acceptance. [API key dialog](./src/DeskMate.App/Views/Dialogs/ApiKeySetupDialog.axaml) · [Installer preview](./src/DeskMate.App/Views/Installer/InstallerWindow.axaml.cs)
   - A manifest's credential slot is its own provider ID. Phase 4 adapters must look up keys for the reviewed provider and origin, disable automatic authenticated redirects, and discard credentials on any scheme, host, or port change. Validate resolved remote addresses at connection time to enforce the public-address policy across DNS changes. [Origin and credential policy](./src/DeskMate.Domain/Catalog/ProviderManifestModels.cs)
   - Session-start request diagnostics redact the credential and omit raw model options. [Session request](./src/DeskMate.Domain/Session/ModelSessionContracts.cs)
   - Local JSON preferences are capped at 256 KiB and depth 16. The store rejects reparse points, commits using unique same-directory temporary files, and moves corrupt input to a uniquely named backup when possible. Backups retain the original local file contents. Persistence failures use a fixed warning and leave the latest pending snapshot available for retry. [Preference storage](./src/DeskMate.Application/UserPreferencesPersistence.cs)
   - Hydration and save accept only declared non-secret options for installed models. Runtime edits use the same definition and value checks. [Model option validation](./src/DeskMate.Domain/Catalog/ProviderManifestModels.cs)
2. **SHA-256 Digest & HTTPS Verification:**
   - Planned manual updates ([`IUpdateCheckService`](./src/DeskMate.Application/Updates/IUpdateCheckService.cs) via `latest.json`) and declarative remote provider manifests ([`IModelCatalogService`](./src/DeskMate.Application/Catalog/IModelCatalogService.cs) via `index.json`) must resolve only from reviewed HTTPS hosts and reject any payload failing exact `sha256` verification.
   - Artifact verification checks the requested and effective download origins and compares all 32 digest bytes in constant time. Use the verified bytes for manifest activation. Windows installer launch requires the additional Authenticode and approved-publisher evidence represented by `VerifiedWindowsInstaller`. [Artifact contract](./src/DeskMate.Domain/Updates/AppUpdateModels.cs) · [Installer contract](./src/DeskMate.Application/Updates/IUpdateCheckService.cs)
   - The [About update check](src/DeskMate.App/Views/AboutView.axaml.cs) maps unexpected nonfatal service failures to the existing offline/retry state without showing exception details. Cancellation returns to the idle button state.
   - Never accept arbitrary user-supplied endpoint URLs or unverified HTTP redirects for provider calls.
3. **No Unreviewed Binary Plugins (Tier 1 JSON First):**
   - Community AI providers ship as declarative **Tier 1 JSON manifests** parsed safely against domain schemas (`ProviderCatalogEntry` / `ModelCatalogEntry`) or as human-reviewed C# adapter source compiled in official DeskMate releases.
   - Untrusted `.dll` sideloading / arbitrary `AssemblyLoadContext` plugins are disabled and explicitly out of scope (see [`./API.md#tier-2--deferred-compiled-net-dll-plugins`](./API.md#tier-2--deferred-compiled-net-dll-plugins)).
4. **Capture Consent & Sole Supported Codebase:**
   - Live screen capture requires explicit session start, source selection, any required OS consent, and a saved model acknowledgement before any frame or audio is sent. The [first-use dialog](src/DeskMate.App/Views/Dialogs/ProviderDisclosureDialog.axaml) records the acknowledgement. A key replacement or removal resets only its provider’s models.
   - Model acknowledgements use the provider and model pair. Bare legacy acknowledgements migrate only when the shipped owner can be established. Provider namespace collisions are rejected before installation. [Model identity](./src/DeskMate.Domain/Catalog/ProviderModelIdentity.cs) · [Mock catalog](./src/DeskMate.Application/Catalog/MockModelCatalogService.cs)
   - `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` for the status overlay is treated as an OS composition aid requiring physical verification—never marketed as a cryptographic privacy guarantee.
   - SEC-01 is closed by removal. Commit `17727bf` removed the obsolete Python prototype from the current tree. Treat historical copies as unsupported. The .NET solution is the sole supported security boundary. [DeskMate solution](./DeskMate.sln)
   - The window picker creates thumbnails on-device for selection. The Phase 3 session preview sends no capture or microphone content. [Window picker](./src/DeskMate.App/Views/Dialogs/WindowPickerDialog.axaml)
5. **Strict Single-Window Capture Isolation (`LockedCaptureScope`):**
   - Before a `CaptureSource.Window` session enters `Connecting`, [`MockSessionCoordinator`](./src/DeskMate.Application/Session/MockSessionCoordinator.cs) engages an immutable [`CaptureScopeLock`](./src/DeskMate.Domain/Session/CaptureScopeLock.cs) (`LockedWindowHandle`, `LockedProcessId`, `LockedAtUtc`) in [`ICaptureScopeGuard`](./src/DeskMate.Application/Capture/ICaptureScopeGuard.cs) / [`CaptureScopeGuard`](./src/DeskMate.Application/Capture/CaptureScopeGuard.cs) until the session stops, fails, cancels, or the user explicitly initiates recovery re-selection (`BeginSourceReselection`).
   - While locked, both [picker adapters](src/DeskMate.Application/Capture/IWindowPickerService.cs) refuse enumeration and foreground discovery. Focus, thumbnail, and icon access require the locked handle and its live owning PID to match the same lock snapshot. Windows queries the current owner with `GetWindowThreadProcessId` and discards media if the owner changes while a worker runs.
   - Before engaging a window lock, [the picker queue](src/DeskMate.Application/Capture/PickerWorkQueue.cs) cancels and drains pending enumeration, thumbnail, and icon work and holds new workers out through the handoff. Each service shares four worker slots across refreshes and dialogs. Windows skips source bitmaps over 4096px on either side and shows the picker fallback. If a synchronous `PrintWindow` call outlasts the drain timeout, the session stays unlocked and the worker remains tracked until it returns.
   - The [session watchdog](src/DeskMate.Application/Capture/SessionWindowWatchdog.cs) checks the locked handle and PID once a second even while the main window is minimized or hidden. The UI dispatcher releases that lock and enters `CaptureSourceLost` recovery without switching to full screen or another window. Releasing the lock stops the watchdog.
   - **Phase 4 Live Capture Boundary:** Future Windows live window capture must bind `Windows.Graphics.Capture` strictly via `GraphicsCaptureItemInterop.CreateForWindow(LockedWindowHandle)`—desktop/monitor capture APIs (`BitBlt`, `CopyFromScreen`, `CreateForMonitor`) are prohibited during `CaptureSource.Window` sessions.
