# DeskMate Repository and Resource Map

> [Overview](README.md) · [File index](PROJECT_MAP.md) · [Canonical rules](DeskMate_Context.md) · [Active phase](DEVELOPMENT_GUIDE.md)
>
> **Related docs:** [README](./README.md) · [Contributing](./CONTRIBUTING.md) · [Security](./SECURITY.md) · [Development guide](./DEVELOPMENT_GUIDE.md) · [Design](./DESIGN.md) · [Architecture](./ARCHITECTURE.md) · [API contracts](./API.md) · [Tasks](./TODO.md)
>
> **Baseline:** `v0.1.0` · Phase 3 UI lock approved · Phase 4 active, Milestones 1–5 complete · owner-locked C#/.NET 10 LTS + Avalonia 12.2 core. Phase 0 Windows x64 build/publish, `win-arm64` cross-publish, and host Win32 binding smoke checks passed; the Windows floor is build 26100+ on an actively serviced Windows 11 release. [`DeskMate.sln`](./DeskMate.sln) is the sole supported implementation; the legacy Phase 0 Python prototype has been permanently removed.

This is the navigation index for the current DeskMate working tree. Use it to find source, requirements, UI references, brand assets, and fonts. It records locations and authority; it does not override product decisions or the active phase. The tree below is what exists today; the current Avalonia UI shell and future module layout are described in [`ARCHITECTURE.md`](ARCHITECTURE.md#source-layout-phase-1-scaffold).

## Start here

1. [`AGENTS.md`](AGENTS.md) — required coding-agent workflow and phase rules.
2. [`DeskMate_Context.md`](DeskMate_Context.md) — canonical product, privacy, platform, asset, and acceptance requirements.
3. [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md) — current phase, progress, gates, open decisions, and edit history.
4. [`DESIGN.md`](DESIGN.md) — design inventory, screen map, layout contract, and token work.
5. Use the supporting document that matches the task: [`COPY.md`](COPY.md), [`ARCHITECTURE.md`](ARCHITECTURE.md), [`API.md`](API.md), [`TODO.md`](TODO.md), [`ROADMAP.md`](ROADMAP.md), [`CONTRIBUTING.md`](CONTRIBUTING.md), or [`CHANGELOG.md`](CHANGELOG.md).

When a path or filename differs between documents and this inventory, the live filesystem path is authoritative; correct the stale reference in the owning document. UI SVGs and original AI images are proposals/reference material, not independent product instructions. Follow written user decisions in `DeskMate_Context.md`.

## AI-agent and developer handoff

For every task, read these in order:

1. [`AGENTS.md`](AGENTS.md) for operating rules and phase limits.
2. [`DeskMate_Context.md`](DeskMate_Context.md) for product requirements and confirmed decisions.
3. [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md) and [`TODO.md`](TODO.md) for the active phase, blockers, and next authorized work.
4. This map for exact paths, then the task-specific source of truth: `DESIGN.md` for UI, `COPY.md` for words and interaction states, `ARCHITECTURE.md` for system design/security/modules/platforms, or `API.md` for providers.

When changing a requirement, update the canonical context first and sync affected design/copy/architecture documents. When adding, moving, or renaming a file, update this map and its inbound links in the same change. [`DeskMate.sln`](DeskMate.sln) is the sole supported codebase; do not infer product behavior from old screenshots or mark a proposed directory as existing.

`ARCHITECTURE.md` and `API.md` are living proposal/decision records for module boundaries and provider contracts. `DeskMate_Context.md` remains authoritative for product rules; `DEVELOPMENT_GUIDE.md` is authoritative for phase/status. Provider and model examples, UI mock data, and catalog schemas remain proposals until reviewed and implemented.

For phase-wise prompts, give the agent one goal, the allowed phase/files, the canonical requirements, acceptance criteria, and whether verification is requested. A compact template is in [`CONTRIBUTING.md`](CONTRIBUTING.md#task-brief-template).

## Repository tree

```text
deskmate/
├── .github/                          Windows CI workflow, issue forms, and PR template
├── AGENTS.md                         Coding-agent instructions
├── API.md                            Provider/model integration notes and official links
├── ARCHITECTURE.md                   System design, component/data flows, security, trade-offs, and portability checklists
├── CHANGELOG.md                      Notable project changes
├── CONTRIBUTING.md                   Contributor workflow
├── DeskMate.sln                       Host solution (Contracts, Domain, Application, App, UnitTests, UiTests)
├── COPY.md                           UI copy and interaction-state copy deck
├── DESIGN.md                         UI/resource inventory and design specification
├── DeskMate_Context.md               Canonical product requirements and phase plan
├── DEVELOPMENT_GUIDE.md              Active phase, gates, progress, and edit log
├── LICENSE                           Apache-2.0 for DeskMate-authored project material
├── MODEL_IMPLEMENTATION_GUIDE.md     Step-by-step guide for adding third-party models and provider adapters
├── PROJECT_MAP.md                    This repository/resource index
├── README.md                         Project entry point and current status
├── ROADMAP.md                        Phase sequence and status summary
├── SECURITY.md                       Private vulnerability disclosure and BYOK/manifest security boundaries
├── TODO.md                           Phase-aligned open work
├── VERSION                           Single numeric MAJOR.MINOR.PATCH version source (`0.1.0`)
├── global.json                        Pins .NET SDK 10.0.404 and selects the .NET 10 test runner
├── Directory.Build.props              Shared .NET 10, nullable, implicit-using, and version settings
├── Directory.Packages.props            Central Avalonia package versions and lock-file policy
├── src/
│   ├── DeskMate.App/                  Avalonia UI shell, styles, icons, and bundled assets
│   │   ├── Capture/                   Win32 EnumWindows + PrintWindow window discovery/thumbnail & scope-guard adapter (`WindowsWindowPickerService`)
│   │   │   └── WindowsScreenCaptureService.cs   Windows Graphics Capture, consent and in-memory JPEG frames
│   │   ├── Credentials/               Windows Credential Manager adapter (`WindowsCredentialVault.cs`)
│   │   ├── Storage/                   SQLite History adapter (`SqliteHistoryRepository.cs`)
│   │   ├── Hotkeys/                   Win32 RegisterHotKey + WndProc global shortcut service (`WindowsGlobalHotkeyService`)
│   │   ├── Styles/Controls.axaml      Reusable control/form/card state styles
│   │   ├── Styles/Icons.axaml         Static Lucide-style shell/UI Geometry resources
│   │   ├── Audio/                    Windows WASAPI playback and microphone adapters
│   │   ├── Assets/
│   │   │   ├── Brand/                 Exact supplied black/white/taskbar SVG mark copies
│   │   │   └── Icons/LUCIDE-LICENSE.txt ISC + Feather-derived MIT notice
│   │   ├── packages.Debug.lock.json   Debug graph, including diagnostics tooling
│   │   └── packages.Release.lock.json Release graph, without diagnostics tooling
│   ├── DeskMate.Contracts/            Zero-dependency, NuGet-packable adapter contracts (`IModelProtocolAdapter`, `ProviderManifest`, `CatalogModels`, `ModelSessionContracts`, `Sha256Digest`, `ProviderEndpointPolicy`, `ModelOptionSecurity`)
│   │   └── packages.lock.json         NuGet lock file
│   ├── DeskMate.Domain/               Platform-independent domain project referencing `DeskMate.Contracts` (`MockCatalog`, `RemoteRegistryModels`, `AppUpdateModels`, `Session/CaptureScopeLock`, `Settings`)
│   │   └── packages.lock.json         NuGet lock file
│   ├── DeskMate.Application/          Application layer referencing Domain; mock state, capture (`Capture/`, `ICaptureScopeGuard`), catalog (`Catalog/` + `ProviderManifestValidator`), providers (`Providers/`), updates, hotkeys (`Hotkeys/`), navigation history
│   │   ├── Audio/                     Playback and microphone ports, mocks and PCM conversion
│   │   ├── Capture/                   `IScreenCaptureService`, `MockScreenCaptureService`, and the window scope guard
│   │   ├── Credentials/               `ICredentialVault.cs`, `CredentialKeyNormalizer.cs`, and `InMemoryCredentialVault.cs`
│   │   ├── History/                   `IHistoryRepository.cs` and `InMemoryHistoryRepository.cs`
│   │   ├── Storage/                   Shared regular-path checks (`LocalStoragePaths.cs`)
│   │   └── packages.lock.json         NuGet lock file
│   └── DeskMate.App/Controls/         Shared Avalonia controls
│       └── LucideIcon.cs              Lucide-style icon binding control
├── tools/
│   └── deskmate-registry-template/    Self-contained starter repo blueprint (`README.md`, `CONTRIBUTING_MODELS.md`, `manifests/`, `adapters/`, `scripts/Sign-Pack.ps1`, `.github/workflows/`)
├── tests/
│   ├── DeskMate.UnitTests/            xUnit v3 unit tests
│   │   ├── Fixtures/Registry/        Offline example adapter, manifest, and signed index
│   │   ├── CredentialVaultTests.cs    Vault validation, hydration, persistence and provider isolation
│   │   ├── SqliteHistoryRepositoryTests.cs   SQLite round-trip, privacy, retention, recovery and restart
│   │   └── packages.{Debug,Release}.lock.json
│   └── DeskMate.UiTests/              Avalonia Headless UI tests
│       └── packages.{Debug,Release}.lock.json
└── RESOURCES/
    ├── new-deskmate-app-icon-black-svg.svg
    ├── new-deskmate-app-icon-white-svg.svg
    ├── new-deskmate-app-taskbar-icon-svg.svg
    ├── Font/inter/ (56 TTF files, OFL.txt, README.txt)
    └── UI/
        ├── deskmate_ui_context.md
        ├── 23 refined SVG UI samples
        └── OLD UI Sketch/ (10 original PNG references)
```

The host ships without provider packs in Debug and Release. Real adapters and manifests are maintained in the separate [DeskMate Registry](https://github.com/niyaazshaikhh/deskmate-registry).

## Root files and authority

| Path | Use it for | Authority / caution |
|---|---|---|
| [`AGENTS.md`](AGENTS.md) | Agent work rules and required reading | Workflow instructions; product choices are in `DeskMate_Context.md`. |
| [`LICENSE`](LICENSE) | License for DeskMate-authored project material | Apache-2.0; third-party assets retain their own licenses/notices. |
| [`VERSION`](VERSION) | Single source for the current numeric application version | Plain `MAJOR.MINOR.PATCH` without a `v` prefix or suffix; user-facing surfaces add `v`. |
| [`DeskMate_Context.md`](DeskMate_Context.md) | Product requirements, privacy, supplied assets, targets, phase gates | Canonical product source. |
| [`TERMS.md`](TERMS.md) | Draft DeskMate Terms & Conditions shown in the installer T&C step | Legal draft only; requires jurisdiction-specific review before release. |
| [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md) | Current status, phase readiness, open decisions, edit log | Canonical project progress source. |
| [`DESIGN.md`](DESIGN.md) | Screen/resource inventory, navigation, layout, design tokens | Design proposal and review record; not an implementation claim. |
| [`COPY.md`](COPY.md) | Labels, helper text, errors, onboarding and interaction copy | Copy proposal; respect approval status and unresolved items. |
| [`ARCHITECTURE.md`](ARCHITECTURE.md) | Full proposed system design: components, data/session flows, security controls, options/trade-offs, OS boundaries, and build matrices | Design proposal; distinguish recommendations from confirmed requirements and implemented code. |
| [`API.md`](API.md) | Provider-neutral API contracts, community provider plug-in contract, BYOK, data disclosures, and provider references | Provider contributions are reviewed and distributed through the registry. Manual Developer Mode testing is limited to the local user providers folder. Integration is gated until explicit UI-lock approval. |
| [`TODO.md`](TODO.md) | Actionable work grouped by phase | Follow the current phase only. |
| [`ROADMAP.md`](ROADMAP.md) | Phase sequence and status summary | Keep aligned with `DEVELOPMENT_GUIDE.md`. |
| [`CHANGELOG.md`](CHANGELOG.md) | Notable project changes | Not a release or implementation-status claim. |
| [`MODEL_IMPLEMENTATION_GUIDE.md`](MODEL_IMPLEMENTATION_GUIDE.md) | Third-party model/provider contributor walkthrough | Documents Tier 1 JSON manifests (planned live loading in Phase 5), planned Tier 2 adapters, security/terms rules, and testing checklist. |
| [`CONTRIBUTING.md`](CONTRIBUTING.md) | Contributor start steps and working rules | Follow `AGENTS.md` and current phase gates. |
| [`SECURITY.md`](SECURITY.md) | Private vulnerability disclosure and BYOK/manifest security policy | Report security bugs privately via GitHub Security Advisories; never commit secrets. |
| [`README.md`](README.md) | Project overview, status, documentation entry points | Start page for people; this map is the detailed navigator. |
| [`.gitignore`](.gitignore) | Local Git ignore configuration | Excludes .NET build output, the full `.vscode/` directory, Visual Studio/Windows local state, `PublishProfiles/`, and local database files; keeps NuGet lock files trackable. |

## Supplied brand assets

| Exact path | Intended role |
|---|---|
| [`RESOURCES/new-deskmate-app-icon-black-svg.svg`](RESOURCES/new-deskmate-app-icon-black-svg.svg) | Current black DeskMate app mark. |
| [`RESOURCES/new-deskmate-app-icon-white-svg.svg`](RESOURCES/new-deskmate-app-icon-white-svg.svg) | Current white DeskMate app mark. |
| [`RESOURCES/new-deskmate-app-taskbar-icon-svg.svg`](RESOURCES/new-deskmate-app-taskbar-icon-svg.svg) | Exact taskbar/tray mark; use for the selected/running taskbar app and tray representation as specified by the context. |

These are the current supplied marks. No separate `RESOURCES/Old Logo/` directory exists in the current tree. Do not substitute a logo from an old sketch or invent an archived brand asset.

## UI samples and reference images

Detailed UI behavior and cross-screen visual rules are in [`RESOURCES/UI/deskmate_ui_context.md`](RESOURCES/UI/deskmate_ui_context.md), [`DESIGN.md`](DESIGN.md), and [`COPY.md`](COPY.md). The SVGs are mock/reference artifacts, not functional UI.

### Current refined SVGs

| Exact path | Screen/state |
|---|---|
| [`RESOURCES/UI/launch-screen-refined-sample.svg`](RESOURCES/UI/launch-screen-refined-sample.svg) | Home launch screen: Start Session, Quick Start → Model, Recent Activity → History, shared app shell. |
| [`RESOURCES/UI/launch-session-states-refined-sample.svg`](RESOURCES/UI/launch-session-states-refined-sample.svg) | Home action idle, connecting, and active/elapsed-time examples. |
| [`RESOURCES/UI/session-active-guidance-refined-sample.svg`](RESOURCES/UI/session-active-guidance-refined-sample.svg) | Scrolled continuation of Home below its support cards, with Home selected, the shared content grid, and the Session guidance panel. The single Stop Session control remains in the upper Home hero as defined by the action-state sample. |
| [`RESOURCES/UI/session-recovery-states-refined-sample.svg`](RESOURCES/UI/session-recovery-states-refined-sample.svg) | Permission, initial connection, provider disconnect, and capture-loss recovery states with explicit retry/stop actions. |
| [`RESOURCES/UI/session-provider-disclosure-refined-sample.svg`](RESOURCES/UI/session-provider-disclosure-refined-sample.svg) | First-use provider disclosure popup for a model. It shows selected inputs, an unverified-tier caveat, and confirm/cancel actions. Later starts use the acknowledgement saved in `settings.json`. |
| [`RESOURCES/UI/session-status-overlay-refined-sample.svg`](RESOURCES/UI/session-status-overlay-refined-sample.svg) | Compatible-app desktop mock of the static supplied DeskMate icon during an active session; default below caption controls, draggable within the display, with Settings opacity and provider-frame exclusion requirements. |
| [`RESOURCES/UI/session-overlay-unavailable-state-refined-sample.svg`](RESOURCES/UI/session-overlay-unavailable-state-refined-sample.svg) | Non-modal in-app notice for when DeskMate cannot show/verify its overlay above the current app; the session remains active, there is no focus stealing or popup over the host, and status remains available in DeskMate/tray. |
| [`RESOURCES/UI/assistant-model-selection-refined-sample.svg`](RESOURCES/UI/assistant-model-selection-refined-sample.svg) | Model selection; filename retained from the former “Assistant” section name. |
| [`RESOURCES/UI/assistant-thinking-level-dialog-refined-sample.svg`](RESOURCES/UI/assistant-thinking-level-dialog-refined-sample.svg) | Extended Thinking level dialog: Low default, Medium/High choices, and token-use warning. |
| [`RESOURCES/UI/capture-source-selection-refined-sample.svg`](RESOURCES/UI/capture-source-selection-refined-sample.svg) | Capture a Window vs Capture full Screen; full screen automatically targets the Windows Main/primary monitor with no monitor chooser. |
| [`RESOURCES/UI/history-empty-state-refined-sample.svg`](RESOURCES/UI/history-empty-state-refined-sample.svg) | History with no records. |
| [`RESOURCES/UI/history-populated-state-refined-sample.svg`](RESOURCES/UI/history-populated-state-refined-sample.svg) | Fictional History records and selected-session timeline. |
| [`RESOURCES/UI/settings-consolidated-refined-sample.svg`](RESOURCES/UI/settings-consolidated-refined-sample.svg) | Consolidated Settings with synchronized defaults, Setup for API entry, and a separate session-icon opacity card. |
| [`RESOURCES/UI/settings-shortcut-recording-refined-sample.svg`](RESOURCES/UI/settings-shortcut-recording-refined-sample.svg) | Focused shortcut-recording state. |
| [`RESOURCES/UI/settings-api-key-setup-dialog-refined-sample.svg`](RESOURCES/UI/settings-api-key-setup-dialog-refined-sample.svg) | Compact Settings dialog reusing the provider selector, masked key field, validation, and secure-storage messages. |
| [`RESOURCES/UI/tray-menu-refined-sample.svg`](RESOURCES/UI/tray-menu-refined-sample.svg) | Separate Windows notification-area overflow and DeskMate tray context-menu sample. |
| [`RESOURCES/UI/about-consolidated-refined-sample.svg`](RESOURCES/UI/about-consolidated-refined-sample.svg) | About concept: version, manual update, developer support, and placeholder social/site links. |
| [`RESOURCES/UI/setup-welcome-refined-sample.svg`](RESOURCES/UI/setup-welcome-refined-sample.svg) | Installer/setup Welcome step. |
| [`RESOURCES/UI/setup-terms-and-conditions-refined-sample.svg`](RESOURCES/UI/setup-terms-and-conditions-refined-sample.svg) | Step 2 T&C screen with long scrollable terms, I Accept/Decline actions, and 18+ confirmation included in acceptance. |
| [`RESOURCES/UI/setup-install-location-refined-sample.svg`](RESOURCES/UI/setup-install-location-refined-sample.svg) | Installer/setup per-user destination selection. |
| [`RESOURCES/UI/setup-api-key-refined-sample.svg`](RESOURCES/UI/setup-api-key-refined-sample.svg) | Optional masked provider API-key step; Skip & Continue proceeds without a credential when blank. |
| [`RESOURCES/UI/setup-permissions-refined-sample.svg`](RESOURCES/UI/setup-permissions-refined-sample.svg) | Installer/setup Permissions step. |
| [`RESOURCES/UI/setup-finish-refined-sample.svg`](RESOURCES/UI/setup-finish-refined-sample.svg) | Finish setup and launch installed DeskMate. |

The Home–About pages share one app shell; the Home sample shows the selected/running app taskbar icon without the tray flyout. The notification-area overflow and DeskMate tray options have a separate SVG. The six installer steps each have one SVG; T&C is a dedicated setup page and never a modal on the installed Home screen. The provider data-use disclosure, active guided-response view, session-recovery states, compatible overlay, and unavailable-overlay notice have separate session-time samples. Keep filenames exact, especially for empty vs populated History and shortcut-recording vs ordinary Settings.

### Original image references

All original images are under `RESOURCES/UI/OLD UI Sketch/`, not directly under `RESOURCES/UI/`. Preserve the actual `DeskMat` spelling in the Permissions image filename.

| Exact path | Reference |
|---|---|
| [`RESOURCES/UI/OLD UI Sketch/1-DeskMate-AI-Workspace-Dashboard.png`](<RESOURCES/UI/OLD UI Sketch/1-DeskMate-AI-Workspace-Dashboard.png>) | Original Home/dashboard structure. |
| [`RESOURCES/UI/OLD UI Sketch/2-DeskMate-Assistant-Model-Selection.png`](<RESOURCES/UI/OLD UI Sketch/2-DeskMate-Assistant-Model-Selection.png>) | Original Assistant/Model structure. |
| [`RESOURCES/UI/OLD UI Sketch/3-DeskMate-Capture-Selection-UI.png`](<RESOURCES/UI/OLD UI Sketch/3-DeskMate-Capture-Selection-UI.png>) | Original Capture structure. |
| [`RESOURCES/UI/OLD UI Sketch/4-DeskMate-General-Settings-Dashboard.png`](<RESOURCES/UI/OLD UI Sketch/4-DeskMate-General-Settings-Dashboard.png>) | Original Settings reference. |
| [`RESOURCES/UI/OLD UI Sketch/5-DeskMate-About-Screen-Interface.png`](<RESOURCES/UI/OLD UI Sketch/5-DeskMate-About-Screen-Interface.png>) | Original About reference. |
| [`RESOURCES/UI/OLD UI Sketch/6-DeskMate-History-Session-Overview.png`](<RESOURCES/UI/OLD UI Sketch/6-DeskMate-History-Session-Overview.png>) | Original populated History reference. |
| [`RESOURCES/UI/OLD UI Sketch/setup-1-DeskMate-Setup-Wizard-Welcome-Screen.png`](<RESOURCES/UI/OLD UI Sketch/setup-1-DeskMate-Setup-Wizard-Welcome-Screen.png>) | Setup Welcome reference. |
| [`RESOURCES/UI/OLD UI Sketch/setup-2-DeskMate-API-Key-Setup.png`](<RESOURCES/UI/OLD UI Sketch/setup-2-DeskMate-API-Key-Setup.png>) | Setup API-key reference. |
| [`RESOURCES/UI/OLD UI Sketch/setup-3-DeskMat-Permissions-Setup-Window.png`](<RESOURCES/UI/OLD UI Sketch/setup-3-DeskMat-Permissions-Setup-Window.png>) | Setup Permissions reference; exact filename includes `DeskMat`. |
| [`RESOURCES/UI/OLD UI Sketch/setup-4-DeskMate-Setup-Complete-Wizard.png`](<RESOURCES/UI/OLD UI Sketch/setup-4-DeskMate-Setup-Complete-Wizard.png>) | Setup completion reference. |

These images provide structure and visual inspiration only. If screenshot text, controls, or behavior conflict with written product requirements, the canonical product requirements and explicit user decisions take precedence.

## Font files

The selected family is **Inter**, in `RESOURCES/Font/inter/`. The directory contains 56 TTF font files (18pt, 24pt, 28pt static families and two variable fonts), `OFL.txt`, and `README.txt`. Keep the OFL license with distributed font files; do not sell the font by itself. No SF Pro files are part of the active resource set.

## External development references

| Reference | Location |
|---|---|
| Gemini API reference | [`API.md`](API.md#gemini-reference-notes) and [`TODO.md`](TODO.md); https://aistudio.google.com/api-reference |
| Gemini 3.8 Live model | [`API.md`](API.md#gemini-reference-notes) and [`TODO.md`](TODO.md); https://aistudio.google.com/docs/models/gemini-3.8-live |
| Proposed Avalonia/.NET stack, Windows and Ubuntu platform sources | [`ARCHITECTURE.md`](ARCHITECTURE.md#cpu-architecture-targets-and-validation) |
| Windows always-on-top overlay and capture-exclusion constraints | [`ARCHITECTURE.md`](ARCHITECTURE.md#active-session-overlay-adapter-proposal-not-implemented); Microsoft [window features](https://learn.microsoft.com/en-us/windows/win32/winmsg/window-features) and [display affinity](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity) |
| x.ai/bot visual-style reference | [`DESIGN.md`](DESIGN.md#phase-0-resource-inventory); visual style only, not a source for DeskMate branding or behavior. |

## Inventory and maintenance notes

- Inventory captured from the working tree on 2026-11-30: 112 files excluding `.git`, including 15 Markdown files, 26 SVGs (23 refined UI samples plus three supplied brand marks), 10 PNG references, 56 Inter TTF font files, and the Inter license/readme.
- `.gitignore` now contains standard .NET, IDE, Windows, and local database exclusions. Root Markdown, [`DeskMate.sln`](DeskMate.sln), and `RESOURCES/` remain trackable; inspect `git status` and applicable global excludes before public handoff, and review rights for the AI-generated reference images.
- Update this map and the related `DESIGN.md` inventory whenever files are added, renamed, moved, or retired. Fix stale references in the document that owns the link.
