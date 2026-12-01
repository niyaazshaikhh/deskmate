# DeskMate Changelog


> [Overview](README.md) · [File index](PROJECT_MAP.md) · [Canonical rules](DeskMate_Context.md) · [Active phase](DEVELOPMENT_GUIDE.md)


All notable project changes are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and version numbers follow the DeskMate rules in [CONTRIBUTING.md](CONTRIBUTING.md#versioning-and-release-workflow), based on [Semantic Versioning](https://semver.org/spec/v2.0.0.html). Project progress and phase approvals are tracked in [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md); planned milestones and open actions are tracked in [`ROADMAP.md`](ROADMAP.md) and [`TODO.md`](TODO.md). Historical entries are kept as written for their original dates.

> **Current baseline:** `v0.1.0` · Phase 3 — UI states and accessibility (Awaiting user review; mock-only) · owner-locked C#/.NET 10 LTS + Avalonia 12.2 core. Phase 0 is closed; no functional integration is authorized before UI lock. `live_desktop.py` is a user-tested prototype only, not the production application. Historical entries below are retained as recorded.

## [Unreleased]

### Added

- Prepared the Phase 3 UI-lock review report and accessibility/scaling record for all six primary screens, six-step installer, tray preview, provider disclosures, session/recovery states, and overlay fallback. Marked Phase 3 and the UI-lock gate **Awaiting user review**; Phase 4/5 functional work remains unauthorized pending explicit owner approval. Build/test and manual GUI verification limits plus outstanding design/legal decisions are recorded in `DEVELOPMENT_GUIDE.md`, `DESIGN.md`, `TODO.md`, and `ROADMAP.md`.
- Added a separate six-step installer UI preview with a keyboard-scrollable view of the full draft `TERMS.md`, mock 18+ acceptance, install-path Browse, optional masked API-key mock flow, Screen capture/Microphone-only permission rows, and Finish-to-Home focus. Added a separate tray-menu preview. Debug-only `Ctrl+Shift+F12` and `Ctrl+Shift+F11` triggers open the previews; no files, credentials, providers, tray icon, or OS permissions are touched.
- Added reusable Phase 1 primary/secondary button state styles, selection pills, content-card styling, and static Lucide shell icon geometries. Embedded the supplied DeskMate SVG marks as Avalonia resources and retained Lucide/Feather notices; no runtime icon package or Phase 2 layout was added.
- Closed Phase 0 with the owner-approved Windows 11 build 26100+ technical floor subject to active Microsoft servicing, Windows x64 build/publish, `win-arm64` cross-publish, and host Win32 binding smoke evidence. Native ARM64 device validation remains a later gate.
- Added the accessible Windows minimum system requirements to the README, product context, and architecture notes, including responsive 720p/DPI validation caveats.
- Created the .NET 10/Avalonia Phase 1 UI-shell solution, SDK/version/package configuration, bundled Inter resources, and dependency-light App/Domain/Application/UnitTests projects. Locked Debug and Release builds passed with 0 warnings and 0 errors; no test framework or provider/storage/native integration was added.
- Added standard .NET, Visual Studio/VS Code, Windows, and local database exclusions to `.gitignore` as directed by the owner.
- Added the approved xUnit v3 test foundation with a check that the displayed version comes from root `VERSION` through App assembly metadata, configured `global.json` to select Microsoft Testing Platform for .NET 10 `dotnet test`, documented the default per-user install location, and added `PublishProfiles/` plus full `.vscode/` exclusion to `.gitignore`. These later updates supersede earlier compile-only test-project and `.gitignore` descriptions below.

### Changed

- Fixed an Avalonia startup crash caused by unsupported `RenderTransform` keyframe animations in reusable progress/spinner styles. Removed those animations while retaining static markup; `dotnet run` now launches the app, the project builds cleanly, and all 52 tests pass.
- Audited and recorded Phase 1 runtime bounds, startup sizing/resizing math, applied tokens, Avalonia custom chrome, keyboard/accessibility declarations, and packaged SVG/Lucide assets. Debug/Release locked builds pass with 0 warnings/errors and all 10 tests pass. Phase 1 is Awaiting user review; live keyboard/focus/DPI review and native `Window.Icon` assignment remain open. Phase 2 has not started.
- Finalized Phase 1 shell sizing with primary-work-area startup placement, dynamic maximum bounds, a 768×432 logical minimum, 16:9 resizing, and responsive navigation positioning. Added explicit Tab/Shift+Tab order and visible focus borders; updated runtime-bound/accessibility records. Debug/Release locked builds and tests pass; native GUI keyboard/scaling review remains pending.
- Configured separate Debug and Release lock files for the App so `AvaloniaUI.DiagnosticsSupport` remains Debug-only, and updated the startup hook to the package's `AttachDeveloperTools()` API. Both configurations restore in locked mode and build cleanly; the Release dependency manifest contains no diagnostics package.
- Synchronized the active documentation baseline (`v0.1.0`, Phase 0, owner-locked C#/.NET 10 LTS + Avalonia 12.2 core) and retained the `live_desktop.py` prototype caveat. Corrected current `.gitignore` descriptions without changing the empty file, added navigation and architecture/provider/planning cross-links plus a 23-sample UI-to-copy crosswalk, and removed completed items from the open-work-only TODO. Historical changelog and progress entries were preserved. Documentation only; local Markdown link/anchor check found no broken references.
- Completed a temporary Windows x86_64 Phase 0 verification spike for the owner-locked .NET 10/Avalonia 12.2 stack: SDK 10.0.404, runtime 10.0.15, Avalonia.Templates 12.2.0; `net10.0` Release build succeeded with 0 warnings/errors and framework-dependent `win-x64` publish succeeded. Exact package references and environment evidence are in `ARCHITECTURE.md`. ARM64, native interop, minimum supported Windows build, and production dependency approval remain pending; no repository project or integration was created.
- Owner-locked the production stack: C#/.NET 10 LTS, Avalonia 12.2 core, modular-monolith project boundaries, built-in .NET networking, SQLite, OS-native credential vaults, and isolated Windows WinRT/Win32 interop. Updated canonical architecture, phase gates, and README status. Documentation only; native x86_64/ARM64 validation, minimum serviced Windows-build selection, and exact dependency pinning remain open; no application projects or integrations were created.
- Added the root `VERSION` source (`0.1.0`) and changed the Python prototype startup banner to read it dynamically with a safe `0.1.0` fallback. Updated the About sample and copy/UI guidance to `v0.1.0`; documented the future .NET build binding. No app project or executable exists yet.
- Refined the standalone tray sample: moved the compact context menu beside and level with the notification-area flyout, tightened the menu width to its content, and aligned the app-window, settings-gear, and doorway-exit icons with their labels. Updated tray layout guidance; SVG/documentation only.
- Fixed the About screen's overlapping version badge and GitHub icon/label. Replaced rough symbols with clearer social-brand marks and compact coffee, refresh, and external-link icons, with consistent spacing in the link chips. Updated the UI context and design inventory; SVG/documentation only.
- Added a post-MVP contributor backlog for optional local language/tone/name/work-context preferences and separately controlled conversation memory. Documented local storage boundaries, user controls, prompt-safety requirements, and explicit disclosure/consent before any context is sent to a cloud provider. Planning documentation only; no feature implementation or MVP scope change.
- Changed the provider data-use popup to appear on first use of each model under the current policy context; later sessions use an inline Home summary with explicit confirmation. Added a local minimal acknowledgement receipt with invalidation for key/policy/tier changes. Reworked the dialog footer so Cancel and Confirm are a consistent right-aligned button group with clear margins. Updated product/API/architecture/copy/UI guidance and resource references. SVG and documentation only; no provider flow was implemented.
- Clarified that the active-session icon appears only over apps/surfaces that permit it; added a non-modal in-app unavailable notice and a dedicated fallback-state sample that never steals focus or pops over the host. Added a temporary Settings preview while adjusting opacity without a session and live synchronization with the real overlay while active. Updated product, architecture, UI, design, map, and phase guidance. Static mock/documentation only; host-app compatibility detection and capture exclusion still require Windows verification.
- Reworked the active-guidance sample as a scrolled continuation of Home below its support cards. It now uses the shared Home header/tab and full-width content grid, with a scroll indicator and no duplicate Stop Session control. Updated Home/session state copy and product, architecture, design, UI, and resource-map docs. Mock-only.
- Replaced the recovery-state glyphs with clean, distinct outline symbols for permission/source failure, provider connection failure, interrupted sessions, and capture loss; normalized their 24px scale and 2px rounded stroke. Updated the UI icon mapping. SVG and documentation only.
- Fixed text overflow in the two active-session recovery cards by shortening and wrapping the copy into aligned lines above the action buttons. Updated the UI context/design notes. SVG and documentation only.
- Corrected the dimmed main-window header in the Settings API dialog mock to match the shared Settings screen exactly, including centered nav labels, active-tab placement, title inset, and window-control geometry. Static SVG/documentation only.
- Refined the Settings API dialog alignment: the subtitle now follows the icon-led title text column, and the close control's hit area/right edge aligns with the form fields. Documented the modal alignment contract. SVG and documentation only; no credential behavior was implemented.
- Render-reviewed all 22 SVG UI samples. Rebuilt populated History on the shared 960×540 app frame with one header, aligned session-list/detail columns and completed-state icons; removed the overlaid tray menu so tray actions remain in the dedicated tray sample. Updated design/UI context notes. Static SVG and documentation work only; Phase 0 and the UI-lock review remain open.
- Made installer API-key setup optional: the API-key page now uses **Skip & Continue**, accepts an empty field to proceed without a credential, and validates/stores a populated key before advancing. Added a Settings → **Setup for API** modal mock with the same provider selector, masked field, validation/security messages, plus a session-preflight route for users without a valid key. Reworked Settings into an aligned card grid and moved session-icon opacity into its own dedicated card, separate from Appearance. Updated product, UI, architecture, copy, phase, and resource-map docs. Static SVG/documentation only; no provider, credential, session, or OS integration was implemented.

- Locked full-screen capture to automatically target the Windows Main/primary monitor, with no monitor chooser or secondary-display fallback; updated Capture and recovery mocks. Shortcut recording applies a valid `Ctrl + Alt + key` binding immediately and replaces the previous DeskMate binding; conflicts preserve it. Removed start-on-login and app-generated toast notification features and the notification-permission row from MVP UI. Synced product, architecture, design, copy, and phase docs; mockups only.
- Specified the session order from preflight and Windows source picker through provider disclosure, explicit confirmation, provider connection, capture start, Active timer, guided-response display, and orderly stop. Defined X-to-Hide-to-tray as preserving sharing; Close the application and Tray Exit end it. Added active guidance and recovery-state SVGs for cancellation, permission denial, connection failure/disconnect, and capture loss. A failed/cancelled recovery preserves the existing logical session, History record, and paused timer. Documentation and mockups only.
- Added the static active-session overlay concept using the supplied black DeskMate mark, with Active-only visibility, direct drag positioning, and a Settings opacity range of 10–100% (100% default). Documented the Windows adapter proposal, accessibility fallback, local-only intent, and required verification that the mark is omitted from provider-bound frames. Mock and documentation only; no topmost window or capture behavior was implemented.
- Replaced the installer checkbox gate with one standard long-scrollable T&C setup step: **I Accept** confirms the current Terms revision and 18+, while **Decline** exits before install/key/permission side effects. Added a draft Terms document, moved the T&C UI out of Home, removed the duplicate accepted-state sample, and retained the separate provider-specific pre-session disclosure. Static UI/documentation only; legal review remains required before release.
- Expanded the documentation direction toward a scalable provider-neutral modular monolith: catalog-driven capabilities and policy metadata, reviewed adapter contracts, dependency/license approval, provider-specific disclosure controls, and explicit growth boundaries. Documentation only; Phase 0, native stack validation, provider eligibility, and UI-lock approval remain open.
- Synchronized product, design, setup, architecture, phase, and handoff guidance: clarified the validated API-key installer flow and first launch, removed stale post-install guide/Help-tab directions, corrected provider-neutral phase wording and document anchors, and kept all implementation gates intact. That then-current mandatory-key behavior was superseded by the optional setup recorded in the newer entry above. Documentation only; no code or integrations were added.
- Clarified the Phase 4/5 boundary: At that time, Phase 4 was planned to validate and securely store a required key using at least one provider cleared for a minimal validation request; the requirement to supply a key during setup was superseded by the optional-key flow recorded above. Phase 5 adds session-capable provider/model adapters and other runtime services. No provider is cleared yet, so the Phase 4 prerequisite remains open.
- Separated the Windows tray options from the Home sample: Home retains the selected DeskMate taskbar icon, while a new standalone SVG shows the notification-area overflow and Open DeskMate, Settings, and Exit DeskMate actions. Updated the design and resource maps; mock only.
- Refined the tray menu with aligned window, settings-gear, and exit icons; removed its specimen captions. Removed the open tray context menu from the History page, aligned History's title with the shared grid, and normalized icons/heading alignment in Settings and Home cards. Updated UI layout guidance; mock-only.
- Recorded owner approval of the current UI palette, Inter typeface, 16:9 window design, title/header composition, and default close-to-tray lifecycle across the canonical requirements, UI guidance, design spec, and phase tracker. The overall UI lock remains open pending review of all screens and states.
- Replaced SF Pro declarations in all 15 existing UI SVGs with Inter and linked all 16 samples to the supplied Inter variable font with a Segoe UI fallback.
- Updated provider/model UI examples to fictional entries from two providers and recorded the community plug-in direction: contributors submit reviewed source modules that ship in official DeskMate releases; the MVP does not load user-installed plug-ins at runtime. Added the provider plug-in contract and review boundary to the API/architecture/contributor docs. Documentation and mock updates only; no providers are approved or integrated.

- Historical owner decisions recorded at the time included the product interaction/platform scope and a noncommercial/no-redistribution restriction. The latter funding/licensing restriction was superseded on 2026-11-29 by the provider-neutral, donation-first, Apache-2.0 direction documented in the current product context.
- Completed the Phase 0 visual review of all 10 original references and recorded an initial static audit of the user-tested prototype, proposed design tokens/window/icon/tooling choices, and Windows portability boundaries. No runtime code was run or app implementation started.
- Reconciled Phase 0 checklists with completed static work, clarified that the initial version has no mode selector, and separated Windows x86_64/ARM64 UI-stack validation from later integration and Linux matrices. The phase remains in progress pending owner review and native validation.
- Documented a proposed modular `src/deskmate/` layout, layer ownership, file-placement rules, developer/AI-agent reading order, and a phase-bounded task brief. Existing files and ignore rules remain in place; the layout is not scaffolded pending the Phase 0 gate.
- Added the end-to-end system design proposal: component/data-flow diagrams, threading ownership, runtime and session flows, SQLite model, credential lifecycle, threat/control matrix, verification/recovery plan, and framework/storage/packaging alternatives. Recommendations are labeled separately from confirmed requirements; no service integration or tests were added. The initial Windows ARM64 evidence used Qt/PySide6 documentation; that stack recommendation was superseded by the Avalonia/.NET proposal below. The History application-identity question remains unresolved.
- Updated the UI resource inventory and setup samples to a five-step installer (Welcome, Install location, API key, Permissions, Finish); added the per-user install-location sample and the shared Extended Thinking level dialog. Synced capture, History, shortcut, About-link, and portability notes to the owner's confirmed MVP scope.
- Added [`PROJECT_MAP.md`](PROJECT_MAP.md) as an exact-path guide to project docs, UI samples, original image references, brand assets, fonts, and development links; corrected stale reference paths without changing ignore rules.
- Added Google's Gemini API reference and Gemini 3.8 Live model page as primary resources for initial Gemini development; require endpoint/SDK guidance to be re-checked during integration.
- Standardized the Home–About mock screens on one window frame, fixed navigation layout, and consistent titlebar controls; retained page-specific content and active tabs.
- Corrected remaining Home, empty History, and Settings layout drift by using one body scale, shared content bounds, equal Settings card columns, and consistent backdrop/shadow/taskbar icon treatment.
- Added x86_64 and ARM64/AArch64 as Windows and Ubuntu build targets, with native validation required before compatibility is claimed.

- Proposed C#/.NET 10 LTS with Avalonia 12.2 core (MIT) to reduce framework licensing complexity and support one shared Windows/Ubuntu UI. Replaced active PySide6/Qt recommendations across canonical docs, added Windows runtime notice/SBOM requirements, and documented Windows ARM64 minimum-OS and native Wayland validation gaps. No .NET project, services, or tests were added; Phase 0 and the UI-lock gate remain active.

- Selected Apache-2.0 for DeskMate-authored project material, while preserving third-party licenses; recorded provider-neutral BYOK, 18+ audience, Gemini unpaid-tier data-use disclosure, free core, voluntary donations, and release compliance gates. No third-party redistribution review is claimed complete.

- Generalized setup to select a supported AI provider and enter its API key; documented a developer-maintained provider/model catalog that can grow over time.

- Defined installer Finish behavior: complete setup, close the wizard, and automatically launch the installed DeskMate app for its first run.

- Standardized interface icon paths to a Lucide-style outline weight and documented the shared sizing, stroke, and usage rules.

- Standardized the application-page layout guidance and aligned the History samples' window shell with the shared app frame.
- Added recognizable GitHub, LinkedIn, X, YouTube, website, coffee, and update icons to the About sample.

- Expanded About with an app version display, update-check action, developer-support action, social links, and website link; marked external destinations and runtime behavior as pending.

- Renamed the top-level Assistant section to Model and synchronized its selection with Settings as one shared default-model preference.

- Added a populated History SVG sample with fictional session records and an event timeline, alongside the empty state.

- Defined History records: exact session start date/time with timezone, duration, model, and timestamped operational lifecycle/error events; sensitive payloads are excluded.

- Added a two-option close-button preference in Settings: Hide to tray (default) keeps the session shortcut available in the background; Close the application fully exits DeskMate. Tray Exit always quits.

- Defined Capture a Window and Capture full Screen modes: the window mode uses the system picker for currently open app windows at session start, while full Screen shares the entire screen without an app picker.
- Added Default Model and Default Capture Source selectors to Settings, matching the Assistant and Capture section choices.
- Set the Home Recent Activity card to open History and updated the card subtitle to clarify its destination.
- Aligned the Settings Appearance card to the Keyboard shortcut card and centered the System-default theme option within an evenly spaced selector.
- Set **System** as the default selected theme in the Settings sample and product context.
- Added an Edit control and focused next-key-combination recording state to the Settings keyboard-shortcut mock; shortcut registration and persistence remain unwired.
- Set the Home Quick Start card to open Assistant model selection, and updated its helper text and navigation notes.
- Refined the History page and empty-state glyph to use a recognizable clock-with-rewind icon.
- Added a History screen sample with the shared shell and a no-sessions empty state; left unapproved record fields, retention, and detail tabs out of the mock.
- Changed the Home primary action to Start Session and documented mock idle, connecting-progress, and active-session states with a count-up elapsed timer.
- At that time, repositioned the disabled Save & Continue action to the bottom-right footer row opposite Back; the action is now Skip & Continue per the newer optional-key design.
- At that time, made API-key entry mandatory and removed the skip action; this was superseded on 2026-11-30 by optional API setup with Skip & Continue.
- Fixed taskbar/tray icon rendering in all nine UI SVG samples by embedding the exact supplied taskbar asset vector paths, preserving the black rounded-square mark and white eyes.
- Consolidated the product context with model, UI, privacy, usability, Windows-first, and Ubuntu portability requirements.
- Added phase gates and a separate development progress guide.
- Added starter project documentation required from day one.
- Recorded the user-reported `live_desktop.py` prototype milestone: basic screen sharing and assistant responses work.
- Added repo-level coding-agent instructions and a UI copy-deck skeleton; mapped design, window-size, coding-standard, state/error, installer, security, and release artifacts to the phase where they are first needed.
- Historical planning assumptions, superseded: an assistant mode selector and final website URL were once listed as phase prerequisites. The MVP has no modes and uses example.com placeholders; replace them before public release.
- Separated the eight required root project documents from companion agent/progress files and made Phase 0, phase-report, Windows portability, Linux-readiness, and pre-publication licensing deliverables explicit.
- Added the supplied resource inventory and provisional screen/navigation/component summary to `DESIGN.md`; added a Windows dependency portability checklist and a pre-Linux readiness record to `ARCHITECTURE.md`.
- Added a refined first-launch SVG concept and documented the requested close-to-tray lifecycle, tray menu actions, and distinction between app residency and an active assistant/capture session.
- Added a refined Assistant model-selection SVG sample using the approved model names and capability differences; removed the reference's misleading “In Use” count and made clear that selection does not start a session.
- Added a refined Capture source-selection SVG sample with neutral window/screen-source labels and no implied permission or active capture.
- Added a consolidated Settings SVG sample with no duplicate sidebar navigation or repeated model/capture/shortcut controls; omitted settings whose behavior/defaults remain unapproved.
- Added a concise About SVG sample with verified product/platform information and no invented version, attribution, or unprovided destination links.
- Added a refined setup Welcome SVG sample with one progress indicator, one brand mark, concise privacy copy, and non-duplicated Skip guide/Continue actions.
- Added a refined setup API-key SVG sample with secure-credential-store copy, an empty masked field, and no unsupported environment-variable or no-sharing claim.
- Added a refined setup Permissions SVG sample with accurate not-requested states and no implied grants or unapproved required/recommended labels.
- Historical setup Finish concept (superseded): an earlier sample completed a post-install guide without relaunching an already-running app. Current owner-confirmed behavior is that installer Finish completes setup and launches DeskMate for its first run; see the later product/context and development-guide entries.
- Removed the DeskMate symbol from Home, Assistant, Capture, Settings, and About headers; kept the text name and other logo placements.
- Updated all nine UI samples to reference `new-deskmate-app-taskbar-icon-svg.svg` directly for the selected/running app icon instead of copying its path geometry.
- Expanded the taskbar asset viewport in all nine samples to preserve the full icon edges.

## [0.1.0] - 2026-11-30

### Added

- Initial Phase 0 planning baseline: product requirements and UI specifications; provider-neutral architecture, security/privacy boundaries, Windows x86_64/ARM64 targets, proposed .NET/Avalonia stack, and phased implementation/release gates.
- Static UI specifications for Home through About, the Windows tray, first-run setup, provider disclosure, capture, settings, history, session overlay, and recovery states. These are design references, not a functioning desktop UI.
- `live_desktop.py`, a user-tested Python prototype for single-window Gemini Live screen/audio sharing with a global shortcut. The user reports basic sharing and assistant responses; the prototype is not approved as the production application or validated as an MVP release.

This records the repository's initial planning/versioning baseline; it does not claim that an executable or installer was published. Native x86_64/ARM64 builds and the proposed application project do not exist yet.

No application feature is currently marked as released. See [ROADMAP.md](ROADMAP.md) for phase status.
