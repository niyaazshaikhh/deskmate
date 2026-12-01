# DeskMate TODO

> [Overview](README.md) · [File index](PROJECT_MAP.md) · [Canonical rules](DeskMate_Context.md) · [Active phase](DEVELOPMENT_GUIDE.md)
>
> **Related docs:** [Roadmap](ROADMAP.md) · [Design](DESIGN.md) · [Copy deck](COPY.md) · [Architecture](ARCHITECTURE.md) · [API contracts](API.md) · [Changelog](CHANGELOG.md)

Keep this file limited to open actions, aligned with the active phase in [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md) and phase plan in [`ROADMAP.md`](ROADMAP.md). Completed work belongs in the guide's progress log and, when notable, in [`CHANGELOG.md`](CHANGELOG.md). Do not treat a planning task as implemented functionality.

> **Baseline:** `v0.1.0` · Phase 3 — UI states and accessibility (Awaiting user review; mock-only) · owner-locked C#/.NET 10 LTS + Avalonia 12.2 core. Phase 0 Windows x64 build/publish, `win-arm64` cross-publish, and host Win32 binding smoke checks passed; the Windows floor is build 26100+ on an actively serviced Windows 11 release. Approved Avalonia package versions are pinned. `live_desktop.py` remains a user-tested prototype only; its runtime/security/portability are unverified and reuse is not approved.

## Phase 1 and 3 — UI foundation, states, and review

- [ ] Manually review Tab/Shift+Tab traversal, focus appearance, minimum-size fit, and 100%/125%/150% scaling on a 1280×720 display. Source order and sizing math are explicit/tested, but GUI behavior remains unverified because the Windows automation bridges could not connect.
- [ ] Visually confirm the native app/window icon across Windows taskbar, title bars, and dialogs under UI lock: `DeskMateTaskbarIcon.ico` (`ApplicationIcon` + `AvaloniaResource`) and `DeskMateTaskbarIcon256.png` (`AvaloniaResource`) are packaged in [`DeskMate.App.csproj`](src/DeskMate.App/DeskMate.App.csproj) and applied via [`DeskMateWindowIcon.Apply`](src/DeskMate.App/MainWindow.axaml.cs).
- [ ] Gate `HomeView`'s mock state switcher (`StateSwitcherToggle` / `InitializeMockStateSwitcher` in [`HomeView.axaml`](src/DeskMate.App/Views/HomeView.axaml) and [`HomeView.axaml.cs`](src/DeskMate.App/Views/HomeView.axaml.cs)) under `#if DEBUG` (or remove from Release builds) before Release / Phase 4 transition.
- [ ] Replace hardcoded `#000000` / `#FFFFFF` path fills in [`InstallerWindow.axaml`](src/DeskMate.App/Views/Installer/InstallerWindow.axaml)'s header mark with theme-responsive mark brushes so Dark mode renders legibly.
- [ ] Declare `UseLayoutRounding="True"` explicitly on [`InstallerWindow.axaml`](src/DeskMate.App/Views/Installer/InstallerWindow.axaml) and [`TrayMenuPreviewWindow.axaml`](src/DeskMate.App/Views/Previews/TrayMenuPreviewWindow.axaml) (currently inherited from [`App.axaml`](src/DeskMate.App/App.axaml)) to match `MainWindow`, dialogs, and `SessionOverlayWindow`.
- [ ] Add `Avalonia.Headless` UI render and interaction tests to verify XAML bindings, Light/Dark themes, dialogs, and responsive layouts alongside the 156 unit tests in [`tests/DeskMate.UnitTests/`](tests/DeskMate.UnitTests/).

- [x] Implement themed right-click `ContextMenu` on [`SessionOverlayWindow`](src/DeskMate.App/Views/Overlay/SessionOverlayWindow.axaml) (**Open DeskMate**, **Stop Session**, separator, **Close DeskMate**) backed by [`DesktopShellActionHandler`](src/DeskMate.App/DesktopShellActionHandler.cs) (completed in Phase 3; documented in [`DESIGN.md`](DESIGN.md) and [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md#edit-and-progress-log)).
- [x] Persist local UI preferences, `SessionOverlayPosition`, and `MainWindowPlacement` via [`JsonFileUserPreferencesStore`](src/DeskMate.Application/UserPreferencesPersistence.cs) (`%LocalAppData%\DeskMate\settings.json`, zero credentials/transcripts, `WorkingArea` restore/clamp, zero-flash theme boot) and unify [`HomeView`](src/DeskMate.App/Views/HomeView.axaml) inline card `Button.card-action` geometry + subdued hero CTA hierarchy (completed in Phase 3; documented in [`DESIGN.md`](DESIGN.md) and [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md#edit-and-progress-log)). Phase 4 SQLite History storage and OS Credential Store remain gated below.

## Phase gates and later work

- [ ] Reconcile the live Git worktree before UI-lock closeout: review current dirty and untracked files, preserve unrelated user changes, and commit documentation/source changes only as approved scoped commits. The earlier expected four-source-file/untracked-`LucideIcon.cs` state is not the current live state; the current audit found dirty Markdown files and no untracked `LucideIcon.cs`.

> Commit scope note: at this audit, Git reports seven dirty Markdown files and no untracked `LucideIcon.cs`; the previously mentioned source commit is historical. Do not assume there are four dirty source files if current `git status --short` differs. Commit documentation and source changes only after reviewing the live worktree.

- [ ] UI-lock owner review: review all six primary screens, dialogs (including the multi-provider **Set up API key** manager and **Session icon** opacity/size/color customization popup), six installer steps, tray preview, provider disclosures, session/recovery states, overlay/unavailable fallback, and accessibility matrix. At 1280×720, inspect 100%, 125%, and 150% scaling, Tab/Shift+Tab/focus, clipping, caption controls, scaled overlay drag bounds, `White`/`Black` icon appearance, and 10–100% keyboard opacity. The source/layout evidence is in [`DESIGN.md`](DESIGN.md); physical GUI verification remains pending. Record explicit approval or requested changes in [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md).
- [ ] Resolve UI/data/copy/polish decisions consolidated in [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md#open-decision-queue) (in-session prompt input modality, History application-identity policy, confirmation of in-window `ToastOverlay` banners alongside prohibited OS push notifications, `SessionIconSettingsDialog` instant-apply vs. reset/save semantics, `COPY.md` approval, and reduced-motion preference/transition handling).
- [ ] Legal/provider sign-off: obtain legal review of draft [`TERMS.md`](TERMS.md); supply legal entity/maintainer contact, governing law/venue, effective date, and Terms revision; verify local-data/privacy statements. Review provider eligibility, terms, pricing, data handling, and disclosures per catalog entry before clearing any provider; none is cleared for key validation or sessions.
- [ ] Replace `https://example.com/` placeholders in [`AboutView.axaml`](src/DeskMate.App/Views/AboutView.axaml), [`ProviderDisclosureDialog.axaml`](src/DeskMate.App/Views/Dialogs/ProviderDisclosureDialog.axaml), and [`MockSessionCoordinator.cs`](src/DeskMate.Application/Session/MockSessionCoordinator.cs) with owner-provided website, social, coffee-support, provider-terms, and update destinations before public release.
- [ ] Before Phase 4 credential wiring: unify the dual Phase 3 provider-credential-revision tracking (`MockUiStateStore._providerCredentialRevisions` and `MockSessionCoordinator.ProviderCredentialRevisions`) behind the single persisted credential/receipt service boundary.
- [ ] Before enabling the overlay: verify behavior over apps that permit overlays and representative apps/surfaces that suppress them; prove DeskMate never bypasses host protections, confirm the in-app unavailable notice/tray fallback, and validate temporary/live opacity previews.
- [ ] Before Phase 4 functional installer wiring: select installer tooling and obtain legal review/approval for the draft in `TERMS.md`, including local-data statements and intended release jurisdictions. The Phase 2 six-step installer is a UI mock only. Before real installation side effects, clear providers individually for key validation/storage and review the acceptance/permission boundary; no provider is currently approved. Replace legal/About placeholders before public release.
- [ ] Before Phase 5: agree on data/settings schema, threat model, log allowlist/retention, and platform adapter contracts. Hook Phase 4/5 OS resources (screen capture, global hotkeys, system tray icon) into [`DesktopShellActionHandler.CloseApplicationCompletely`](src/DeskMate.App/DesktopShellActionHandler.cs) via `RegisterShutdownCleanup` and wire the live tray actions to `OpenMainWindow`, `StopSession`, and `CloseApplicationCompletely` (replacing [`TrayMenuPreviewWindow`](src/DeskMate.App/Views/Previews/TrayMenuPreviewWindow.axaml)). Clear session-capable providers separately; implement one provider/session subsystem at a time after UI-lock approval, reusing the Phase 4 credential boundary.
- [ ] Before enabling capture with the overlay: verify its omission from actual Windows Graphics Capture frames for both selected-window and full-screen sharing across supported OS versions and architectures. `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` is only a candidate aid, not a security guarantee; document a safe failure/disclosure path if verification fails.
- [ ] At every phase boundary: report goal, changed files, visible outcome, blockers, portability updates, and next authorized phase in `DEVELOPMENT_GUIDE.md`.
- [ ] Before Linux implementation: complete the Ubuntu Wayland/X11 matrix, `.deb` toolchain/delivery, GNOME 46 shortcut approach, and screen-capture path in `ARCHITECTURE.md`.
- [ ] Keep Phase 4 and Phase 5 work stopped until explicit UI-lock approval is recorded in `DEVELOPMENT_GUIDE.md`; approval to review this package is not approval to start functional work.

## Phase 4 / Phase 5 — Planned $0 update & provider registry work

**Separated from UI-lock pre-work:** These items are authorized only after the UI-lock gate and the phase named below. Blueprint specifications live in [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md), [`API.md`](API.md), [`DESIGN.md`](DESIGN.md), and [`COPY.md`](COPY.md).

### Phase 4 — Distribution foundation

- [ ] Set up the SemVer-tagged GitHub Actions release workflow, `latest.json` static deployment, x64/ARM64 asset hashing, and GitHub Releases publishing described in [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md).
- [ ] Implement `IUpdateCheckService` in `DeskMate.Application` and wire manual `AboutView` click states, ETag caching, SemVer handling, release notes, and verified-download behavior.
- [ ] Apply to SignPath Foundation before public 1.0 and record signing/status evidence and the unsigned-SmartScreen caveat before release.

### Phase 5 — Modular provider registry

- [ ] Create the public `deskmate-providers` registry repository and GitHub Actions schema/HTTPS/terms/hash compatibility pipeline, publishing verified `index.json` to a static host.
- [ ] Add the reviewed built-in protocol adapters and implement `IModelCatalogService` merging built-in, installed, and remote providers into existing catalog types from [`API.md`](API.md).
- [ ] Add `ModelView` Download, progress, Installed, Update available, Remove, safe active-default fallback, offline cache, Manual Refresh/ETag, and capability-pill states in [`DESIGN.md`](DESIGN.md).
- [ ] Add offline cache, SHA-256 verification, credential isolation, active-provider removal fallback, and refresh-failure tests.
- [ ] Check legal language in [`TERMS.md`](TERMS.md) before enabling community-contributed provider manifests for users; add no internal links or developer notes to `TERMS.md`.

## Future contributor backlog — post-MVP personalization

These items are ideas for a future, opt-in personalization feature. They are not part of the MVP, current UI lock, or an authorization to begin implementation. Revisit the product/privacy design and obtain owner approval before scheduling them in a numbered phase.

- [ ] Add an optional local profile with preferred response language (`Auto` or a supported language), preferred tone (`Auto`, Friendly, Professional, or Casual), optional display name (including no name/anonymous), and user-written work or purpose context.
- [ ] Design an initial system-prompt composer that combines fixed DeskMate safety/product instructions, the current request, and explicitly enabled profile context. Treat user-written context as untrusted data; it must never override safety rules, provider policy, consent, or DeskMate's guided-only/no-action boundary. Keep provider-specific prompt serialization inside each reviewed provider adapter.
- [ ] Add advanced conversation memory only as a separate opt-in capability. Let users inspect, edit, disable, and delete saved memory. Do not retain full transcripts, screen frames, or audio by default; choose an explicit memory extraction, retention, and deletion policy before implementation.
- [ ] Keep profile and memory records in user-scoped local storage with access controls; do not sync them to DeskMate services, expose them to unrelated apps, or include them in telemetry. Do not store API keys in profile or memory records. Document that local storage does not protect against malware or a compromised process running as the same user.
- [ ] Add clear, provider-specific consent and disclosure before profile or memory context is included in a cloud-model request. The selected provider receives the context that DeskMate sends and may handle it under its own terms; local storage does not make provider-bound content local. Keep verified on-device model handling on-device where technically demonstrated.
- [ ] Define profile/memory storage schema, migration, prompt-injection and data-exfiltration threat review, export/deletion behavior, accessibility, UI states, adapter contract, and automated coverage before implementation. Keep this data class separate from 90-day session History and its existing retention policy.
