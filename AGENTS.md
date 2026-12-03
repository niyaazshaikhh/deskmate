# DeskMate — Agent Engineering Guide

> [Overview](./README.md) · [File index](./PROJECT_MAP.md) · [Canonical rules](./DeskMate_Context.md) · [Active phase](./DEVELOPMENT_GUIDE.md) · [Contributing](./CONTRIBUTING.md)
>
> **Related docs:** [Architecture](./ARCHITECTURE.md) · [Design](./DESIGN.md) · [Copy deck](./COPY.md) · [API contracts](./API.md) · [Model guide](./MODEL_IMPLEMENTATION_GUIDE.md) · [Security](./SECURITY.md) · [Draft Terms](./TERMS.md) · [Tasks](./TODO.md)
>
> **Baseline:** `v0.1.0` · Phase 3 UI lock approved · Phase 4 Milestones 1–6D complete (Windows 11 x64 `WDA_EXCLUDEFROMCAPTURE` verified for live `SessionOverlayWindow`; ARM64 overlay exclusion remains fail-closed pending ARM64 hardware check), including Debug-only live provider testing, voice, `DeskMate.Contracts` zero-dependency SDK, verified collectible external pack loading, and verified HTTPS registry/update checks · owner-locked C#/.NET 10 LTS + Avalonia 12.2 core (`Build 26100+` Windows 11 floor).

DeskMate is a Windows-first, BYOK desktop AI workspace built with **C# / .NET 10** and **Avalonia 12**. Every change must preserve clean modularity, flat long-running memory usage, strict cross-app state synchronization, plug-and-play API adaptability, zero redundant code, and synced documentation.

## 1. Repository & Architecture Map

- [`src/DeskMate.Contracts/`](./src/DeskMate.Contracts/DeskMate.Contracts.csproj) — Zero-dependency, NuGet-packable external adapter SDK (`IModelProtocolAdapter`, `IModelSessionClient`, `ProviderManifest`, `AdapterPackDescriptor`, `ProviderCatalogEntry`, `ModelCatalogEntry`, `ProviderAuthContract`, `ModelOptionSecurity`, `ModelSessionStartRequest`, `ModelSessionEvent`, `ModelInteractionStatus`, `SessionFailureCode`, `Sha256Digest`, `ProviderEndpointPolicy`). External packs compile solely against `DeskMate.Contracts` with zero host DLL references.
- [`src/DeskMate.Domain/`](./src/DeskMate.Domain/DeskMate.Domain.csproj) — Pure, OS-agnostic domain records referencing `DeskMate.Contracts`: session state machine (`SessionTransitionRules`, `SessionState`), remote registry/update contracts (`RemoteRegistryIndex`, `AppUpdateInfo`), `MockModelCatalog`, `CaptureScopeLock`, `CaptureScopeViolationException`, settings (`AppSettings`, `AllowUnsignedLocalPacks`), and operational history (`HistoryRecord`, `HistoryCaptureKind`, `HistoryRetention`). **Zero UI, IO, or Win32 dependencies.**
- [`src/DeskMate.Application/`](./src/DeskMate.Application/DeskMate.Application.csproj) — OS-agnostic ports, orchestrators, validators, and implementations (`MockUiStateStore`, `MockSessionCoordinator`, `IUserPreferencesStore`, `JsonFileUserPreferencesStore`, `PersistedUserState`, `IModelCatalogService`, `RemoteModelCatalogService`, `MockModelCatalogService`, `IModelProtocolAdapter`, `IModelProtocolAdapterRegistry`, `IModelSessionClient`, `ProviderManifestValidator`, `IAdapterPackVerifier`, `EcdsaAdapterPackVerifier`, `IExternalModelPackHost`, `ExternalModelPackLoader`, `VerifiedHttpDownloader`, `IUpdateCheckService`, `RemoteUpdateCheckService`, `MockUpdateCheckService`, `IAuthenticodeVerifier`, `IGlobalHotkeyService`, `IWindowPickerService`, `MockWindowPickerService`, `ICaptureScopeGuard`, `CaptureScopeGuard`, `OverlayCaptureExclusionPolicy`, `FramePixelInspector`, `NavigationHistory`).
- [`src/DeskMate.App/`](./src/DeskMate.App/DeskMate.App.csproj) — Avalonia 12 UI, [`AppServices.cs`](./src/DeskMate.App/AppServices.cs) (composition root without a DI framework), Windows P/Invoke implementations ([`WindowsGlobalHotkeyService`](./src/DeskMate.App/Hotkeys/WindowsGlobalHotkeyService.cs), [`WindowsWindowPickerService`](./src/DeskMate.App/Capture/WindowsWindowPickerService.cs), [`NativeWindowsChrome`](./src/DeskMate.App/NativeWindowsChrome.cs)), `Motion/` (`MotionTokens`, `MotionPolicy`, `WindowMotion`), `Controls/` (`LucideIcon`), `Styles/` (`Tokens.axaml`, `Icons.axaml`, `Controls.axaml`), [`DesktopUxPolicies.cs`](./src/DeskMate.App/DesktopUxPolicies.cs), `DesktopShellActionHandler`, and `Views/`.
- [`tests/DeskMate.UnitTests/`](./tests/DeskMate.UnitTests/DeskMate.UnitTests.csproj) & [`tests/DeskMate.UiTests/`](./tests/DeskMate.UiTests/DeskMate.UiTests.csproj) — Fast, deterministic unit tests and `Avalonia.Headless` UI smoke tests. Never read or write the user's real `%LocalAppData%\DeskMate\`.

Wire new capabilities through a port in `DeskMate.Application` and register the implementation once in `AppServices`. Views and dialogs receive their dependencies through that boundary. Keep new concrete service construction, direct static mock catalog access, and Win32 P/Invoke out of views and dialogs.

## 2. Core Engineering Invariants (Do Not Violate)

### Single Source of Truth & Cross-App Sync
- [`MockUiStateStore`](./src/DeskMate.Application/MockUiStateStore.cs) is the single reactive state authority for `AppSettings` (`SelectedModelId`, `ExtendedThinkingLevel`, `CaptureSource`, `FocusSharedWindowOnStart`, `ModelOptions`, theme/close/shortcut/icon settings), `InstalledModels`, `SessionOverlayPosition`, `MainWindowPlacement`, and disclosure acknowledgements (`PersistedUserState.AcknowledgedDisclosureModelIds` queried/mutated via `HasAcknowledgedModelDisclosure`, `MarkModelDisclosureAcknowledged`, `ClearProviderDisclosureAcknowledgements`).
- **Two-way sync:** Any model install/update/remove (`IModelCatalogService.CatalogChanged`) or default selection change MUST immediately sync `ModelView` (single unified flat `Installed` list — no pre-installed vs. plug-in split), `SettingsView` (`DefaultModelSelector` dropdown), `HomeView`, and `ApiKeySetupDialog`.
- **Safe fallback:** Removing the active default model must automatically fall back to a valid remaining installed model and persist the change cleanly.
- **Unified shell actions:** Route `OpenMainWindow`, `StopSession`, and `CloseApplicationCompletely` through [`DesktopShellActionHandler`](./src/DeskMate.App/DesktopShellActionHandler.cs) across `MainWindow`, `HomeView`, `SessionOverlayWindow`, and future tray hooks.

### Plug-and-Play API Extensibility
- External providers follow the **three-lane open-source trust policy**: (1) verified registry packs use SHA-256 + multi-key ECDSA P-256 verification (`RemoteModelCatalogService` with 24h jittered `ETag` caching + `registry-cache.json`); (2) Tier 1 declarative JSON manifests (`ProviderManifest` with optional HTTPS `sourceUrl` validated by `ProviderManifestValidator`); and (3) opt-in Local Developer Mode (`AppSettings.AllowUnsignedLocalPacks`, default `false`) strictly scoped to local `%LocalAppData%\DeskMate\providers\` folders (never relaxing remote downloads) and badged `Local · Unverified` in `ModelView`. Both builds register `mock-guided` in [`AppServices`](./src/DeskMate.App/AppServices.cs); `DeskMate.App` carries zero compile-time reference to `DeskMate.Providers.GeminiLive`. Debug builds stage `DeskMate.Providers.GeminiLive.dll` and its manifest under `providers\google-gemini\` (`ReferenceOutputAssembly="false"`), while Release keeps `google-gemini` unbundled and rejects unsigned remote downloads unconditionally. [Model guide](./MODEL_IMPLEMENTATION_GUIDE.md) · [API contracts](./API.md)
- Keep manifest parsing forward-compatible (ignore unknown future JSON properties; validate `minAppVersion`, HTTPS/WSS or `-local` loopback-only endpoints, and valid public HTTPS `termsUrl` / optional `sourceUrl`).
- Session clients implement `IModelSessionClient` and report `ModelInteractionStatus` (`Idle`, `Listening`, `InProgress`, `Speaking`) through the shared lifecycle for turn-based REST and asynchronous live audio/video. The model guide uses `gemini-3.8-live-extended-thinking` as a worked example.
- Keep provider-specific protocols, authentication, endpoints, limits, and error mapping in reviewed adapters. Use the catalog for capabilities and disclosures. Reject arbitrary endpoint overrides and require an eligible, registered adapter before exposing an integration.
- Non-secret per-model preferences belong in `AppSettings.ModelOptions`, never as bloated hard-coded properties on `AppSettings`.

### Security, Privacy & Persistence Boundaries
- Local preferences persist atomically to `%LocalAppData%\DeskMate\settings.json` (debounced + flushed on shutdown via [`JsonFileUserPreferencesStore`](./src/DeskMate.Application/UserPreferencesPersistence.cs)).
- **NEVER** store API keys, tokens, secrets, transcripts, or captured media in `settings.json`, manifests, logs, screenshots, sample data, or `HistoryRecord`. Filter secret-like keys out of `ModelOptions`.
- Route provider credentials through [`ICredentialVault`](./src/DeskMate.Application/Credentials/ICredentialVault.cs). Windows uses [`WindowsCredentialVault`](./src/DeskMate.App/Credentials/WindowsCredentialVault.cs), and tests and non-Windows hosts use the in-memory fallback.
- **History privacy.** Keep `HistoryRecord` and typed lifecycle events as the storage contract. Capture stores only `HistoryCaptureKind` (`Window` or `FullScreen`). Route persistence through [`IHistoryRepository`](./src/DeskMate.Application/History/IHistoryRepository.cs) and enforce the 90-day cutoff in `HistoryRetention`.
- **Single-window isolation:** While a `Window` session is connecting, active, or interrupted on a transient disconnect, [`ICaptureScopeGuard`](./src/DeskMate.Application/Capture/ICaptureScopeGuard.cs) (`CaptureScopeLock`) locks access strictly to the chosen `(HWND, PID)` and forbids enumerating or capturing other windows, with zero automatic fallback on `CaptureSourceLost`. Phase 4 window capture must use `Windows.Graphics.Capture` (`CreateForWindow`), never `BitBlt` / `CopyFromScreen`.
- **One-time disclosure.** Show `ProviderDisclosureDialog` until the user confirms the model. Save the acknowledgement immediately in `PersistedUserState.AcknowledgedDisclosureModelIds`. Later starts skip the dialog, including after restart. Replacing or removing a credential clears only that provider’s model acknowledgements.

### Desktop UX, Chrome, Motion & Theme Parity
- **`MainWindow` chrome:** Keep opaque `WindowDecorations="BorderOnly"` + `ExtendClientAreaToDecorationsHint="True"` + [`NativeWindowsChrome`](./src/DeskMate.App/NativeWindowsChrome.cs) (`DwmwaUseImmersiveDarkMode`, `DwmwaWindowCornerPreference` / `DwmwcpRound`, theme `DwmwaBorderColor` hairline, `ApplyTaskbarChromeStyles`, `FitClientToFrame`) so Windows 11 native taskbar bounce and flicker-free minimize/restore work. Never re-add `TransparencyLevelHint="Transparent"` or custom minimize/restore opacity fades on `MainWindow`.
- **Section switching:** Use a single-presenter `ContentControl#PageContent` with cancellable enter animation (NEVER `TransitioningContentControl` — causes dual-presenter ghosting on Windows).
- **Motion & flicker guard:** Use [`MotionTokens`](./src/DeskMate.App/Motion/MotionTokens.cs) / [`MotionPolicy`](./src/DeskMate.App/Motion/MotionPolicy.cs) (`SPI_GETCLIENTAREAANIMATION` = `0x1042` reduced-motion instant fallback). Never animate `RenderTransform` on `:pointerover`, never change `BorderThickness` on hover, never animate `Width`/`Height` during resize, and always define baseline `RenderTransform="none"` if animating `:pressed` in [`Styles/Controls.axaml`](./src/DeskMate.App/Styles/Controls.axaml).
- **Overlay & background shortcuts:** `SessionOverlayWindow` stays unowned, `ShowActivated="False"`, `ShowInTaskbar="False"`, `WS_EX_TOOLWINDOW`. Background global hotkeys open `WindowPickerDialog` / `ProviderDisclosureDialog` standalone (`BackgroundShortcutPolicy`) without waking `MainWindow`, honoring `FocusSharedWindowOnStart` (`PostSelectionFocusPolicy`).
- **Themes and Release hygiene.** Support Light and Dark through `DynamicResource` in `Tokens.axaml`. Keep layout rounding and responsive sizing from `768×432` through `960×540` and larger. Gate mock preview controls and toggles with `#if DEBUG`. Use the in-window `ToastOverlay` for toasts.

### Memory & Lifecycle Hygiene (Zero UX Compromise)
- **NO UI-thread `GC.Collect()` calls.** Keep `.NET` Workstation GC default.
- Deterministically unsubscribe external events in `OnClosed` (windows/dialogs) and `OnDetachedFromVisualTree` (views).
- Stop timers and detach their handlers. Cancel and dispose owned `CancellationTokenSource` instances, dispose timers that implement `IDisposable` and owned Avalonia `Bitmap` and `WriteableBitmap` instances, and release Win32 GDI handles (`HDC`, `HBITMAP`, `HICON`) with the API appropriate to their ownership.
- Reuse cached immutable assets (`DeskMateWindowIcon`, `LucideIcon` `Geometry`). Keep `NavigationHistory` bounded (`64`-entry FIFO) and `HistoryView` virtualized (`VirtualizingStackPanel`).

## 3. Code Quality & Zero-Redundancy Rules

- **Inspect before editing:** Read only the directly relevant files — avoid broad speculative rewrites.
- **Reuse existing helpers:** Do not duplicate clamping (`WindowSizing`, `ResponsiveWindowSizing`), button/control styles (`Styles/Controls.axaml`), modal/shortcut gating (`SingleModalGate`, `LayeredEscapePolicy`, `WindowShortcutRouter`), motion (`MotionTokens`, `MotionPolicy`, `WindowMotion`), or Win32 interop. Remove dead/superseded code in the same change.
- **Phase discipline.** Phase 3 UI lock is approved and Phase 4 Milestones 1–6D are complete. Windows Credential Manager, SQLite History, local Windows Graphics Capture, the zero-dependency `DeskMate.Contracts` NuGet SDK (`tools/deskmate-registry-template/` registry automation blueprint), the verified external model pack loader (`IExternalModelPackHost` / `EcdsaAdapterPackVerifier`), live verified HTTPS registry & update services (`RemoteModelCatalogService`, `RemoteUpdateCheckService`, `WindowsAuthenticodeVerifier`, failing closed when `AppLinks` endpoints are placeholder `example.com`), and verified Windows 11 x64 `WDA_EXCLUDEFROMCAPTURE` live `SessionOverlayWindow` exclusion (`OverlayCaptureExclusionPolicy`) are active. Gemini Live with Windows voice remains staged dynamically only in Debug for private, eligible testing pending public provider clearance, and ARM64 overlay capture exclusion remains fail-closed until verified on ARM64 hardware. [Milestone record](./DEVELOPMENT_GUIDE.md#phase-4-milestone-6d--nuget-ready-deskmatecontracts-and-registry-template)

## 4. Verification & Documentation Sync

Run before finishing any code change:

```powershell
dotnet build DeskMate.sln -c Debug
dotnet build DeskMate.sln -c Release
dotnet test DeskMate.sln -c Release
```

- Add or update focused unit/UI tests in `tests/DeskMate.UnitTests/` and `tests/DeskMate.UiTests/` for every behavioral change or bug fix.
- Update only the affected docs using **relative Markdown links** (`./DESIGN.md`), never `file:///` paths:
  - Architecture / ports / persistence / memory / progress log -> [`./DEVELOPMENT_GUIDE.md`](./DEVELOPMENT_GUIDE.md)
  - Visual layout / chrome / motion / states -> [`./DESIGN.md`](./DESIGN.md)
  - UI strings / labels / messages -> [`./COPY.md`](./COPY.md)
  - Provider registry / manifest contract -> [`./API.md`](./API.md) & [`./MODEL_IMPLEMENTATION_GUIDE.md`](./MODEL_IMPLEMENTATION_GUIDE.md)
  - Security / isolation / credential boundaries -> [`./SECURITY.md`](./SECURITY.md)
  - Task status -> [`./TODO.md`](./TODO.md) (and [`./ROADMAP.md`](./ROADMAP.md) / [`./CHANGELOG.md`](./CHANGELOG.md) when applicable)
- **NEVER** insert internal developer notes or repo links into [`./TERMS.md`](./TERMS.md) (it is bundled into app output for `InstallerWindow`).

## 5. Canonical Product, Asset & Governance Rules

- **Read canonical specs when needed:** [`./DeskMate_Context.md`](./DeskMate_Context.md) owns product requirements, privacy rules, supplied assets, and acceptance criteria; [`./PROJECT_MAP.md`](./PROJECT_MAP.md) indexes files/assets; [`./DEVELOPMENT_GUIDE.md`](./DEVELOPMENT_GUIDE.md) owns phase status, open decisions, and UI-lock reporting. Do not invent product behavior for unresolved decisions.
- **Branding, fonts & codebase boundary:** Use the supplied brand SVGs/icons under `RESOURCES/` and local Inter fonts (`OFL.txt`) per Section 8 of `DeskMate_Context.md` (do not replace current branding with archived logos). [`./DeskMate.sln`](./DeskMate.sln) (`.NET 10` / Avalonia 12) is the sole supported implementation; the legacy Phase 0 Python prototype has been permanently removed.
- **Dependencies, plug-ins and notices.** Record exact versions and sources, applicable licenses, transitive and native dependencies, x64 and ARM64 support, and third-party notices before adoption. Take unclear terms to the owner for legal review. Before publishing binaries, record framework and font redistribution review, artifact-specific SBOM and notices. Review publication rights for AI-generated references. Community manifests stay non-executable, and source plug-ins ship only after review in official releases. Keep unsigned remote catalogs and user-installed executable plug-ins outside the MVP.
- Record phase goal, changed files, visible outcome, blockers, and the next authorized phase at each phase boundary. Phase 3 requires a UI-lock completion report listing unresolved decisions. [Phase guide](./DEVELOPMENT_GUIDE.md)
- **Portability & Linux readiness:** Update the Windows portability checklist in [`./ARCHITECTURE.md`](./ARCHITECTURE.md#windows-portability-checklist) for every Windows-specific API/dependency and its adapter boundary; complete the Ubuntu Wayland/X11 test matrix, `.deb` toolchain decision, GNOME 46 shortcut path, and screen-capture path before Linux implementation.
- **Worktree & conflict discipline:** Do not overwrite unrelated user work or modify `.gitignore` without owner direction (check `git status` and `git check-ignore` cleanly). If any task instruction conflicts with canonical product requirements, stop and explain the conflict rather than silently altering requirements.
