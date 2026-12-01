# DeskMate

**Current version:** `v0.1.0` (development baseline; no distributable application release has been produced). See the [changelog](CHANGELOG.md) and [Versioning and release workflow](CONTRIBUTING.md#versioning-and-release-workflow).

> **Related docs:** [File index](PROJECT_MAP.md) · [Canonical rules](DeskMate_Context.md) · [Development guide](DEVELOPMENT_GUIDE.md) · [Architecture](ARCHITECTURE.md) · [Design](DESIGN.md) · [API contracts](API.md) · [Tasks](TODO.md)

DeskMate is a Windows-first, provider-neutral desktop interface for guided help from vision-capable AI models. It is designed for adults 18+ and uses BYOK: users supply keys for providers DeskMate has integrated into its maintained catalog. The core does not resell provider access or pay model usage; users deal directly with their chosen provider. Development is phased: lock the UI first, then add provider and device integrations, stabilize Windows, and prepare Ubuntu support.

DeskMate guides users with explanations and does not take actions in other applications. The maintained core is intended to remain free to use, with voluntary donations/support as the initial funding path. Optional future commercial features/services are not part of the MVP and require separate review.

The first-run installation flow is a six-step installer: Welcome, T&C, Install location, API key, Permissions, and Finish. Step 2 presents a long-scrollable Terms & Conditions document from [TERMS.md](TERMS.md); it does not appear on the installed Home screen. **I Accept** records agreement to the current Terms revision and confirms the user is 18+. **Decline** exits before app files are installed, a provider key is validated, or OS permissions are requested. API-key setup is optional: **Skip & Continue** with a blank field continues, while an entered key is validated and securely stored before continuing. Finish launches DeskMate to Home with or without a key. Settings → **Set up API key** opens a multi-provider API key manager popup sharing the same provider/key validation workflow (list configured keys safely with masked badges, add/edit/remove keys without storing or exposing raw key text); if no valid key exists, session preflight stays Idle and offers **Set up API key** before capture or permissions. Session flow is source-specific OS selection/consent → provider-specific disclosure → explicit confirmation → provider connection → capture start. Capture a Window uses the Windows system picker; Capture full Screen automatically targets only the Windows Main monitor (primary display), with OS programmatic-capture consent and no monitor chooser or secondary-display fallback. Home shows live guided text responses in a Session guidance panel. The default X action hides DeskMate to tray without interrupting sharing; Minimize also preserves it. Stop Session/the global shortcut ends the session, while tray Exit or X configured to Close the application stops it and exits. A valid recorded shortcut applies immediately and replaces the old DeskMate binding. Start-on-login and OS desktop push notifications are out of the MVP; the Windows tray icon remains available, and DeskMate shows only lightweight, non-blocking in-window confirmation toasts (`ToastOverlay`) inside `MainWindow` for user-initiated preference changes. During Active, a small static DeskMate mark is proposed as an unowned always-on-top status cue over the selected app/display; users can drag it within that display and customize opacity (`10–100%`), size (`75–150%`), and `White`/`Black` color (`White` default) in Settings → **Session icon** separate from Appearance. The MVP has no separate post-install onboarding guide.

## License and funding

DeskMate-authored project material is licensed under [Apache-2.0](LICENSE), except assets or components that carry their own license or notice. See `RESOURCES/Font/inter/OFL.txt` for the bundled Inter font license. Third-party notices and exact packaged dependency licenses must be maintained before binary releases.

Apache-2.0 allows commercial use and redistribution, including paid forks. DeskMate's free-core statement is the maintainers' distribution policy; it does not prohibit others from charging for their copies or services. Donations are optional and do not pay for provider API usage. Users supply their own provider credentials and pay providers directly.

## Current status

**Baseline: `v0.1.0` · Phase 3 — UI states and accessibility (Awaiting user review; mock-only).** Phase 0 is closed. The .NET 10/Avalonia app shell, six primary screens, installer/tray previews, local mock interactions, and UI state/recovery samples are implemented. This is not a provider/device integration, distributable release, or UI-lock approval. The user reports that `live_desktop.py` provides basic screen sharing and assistant responses, but its runtime, privacy, security, stability, and portability remain unverified. It is a prototype only, not the production application; reuse is not approved.

**Production technology (owner-locked 2026-11-30):** C# on .NET 10 LTS with Avalonia 12.2 core; a modular monolith; built-in .NET `HttpClient`/`ClientWebSocket` behind reviewed provider adapters; SQLite via `Microsoft.Data.Sqlite` for non-secret data; Windows Credential Manager and Linux Secret Service for credentials; and Windows WinRT/Win32 interop isolated in the Windows platform adapter, using `CsWin32`/`CsWinRT` where applicable. The bundled Inter TTFs use SIL OFL-1.1 and static Lucide SVG icons use ISC. The prototype `live_desktop.py` is Gemini-specific, not the production application. Phase 0 verified a Windows x64 template build and framework-dependent publish, a `win-arm64` cross-publish, and host Win32 bindings (`RegisterHotKey`, `WS_EX_NOACTIVATE`, and `WDA_EXCLUDEFROMCAPTURE`) using SDK 10.0.404 and Avalonia 12.2.0. ARM64 native-device validation and production subsystem integration remain future gates; see [`ARCHITECTURE.md`](ARCHITECTURE.md#native-windows-verification-2026-11-30).

**Phase 0 closeout:** the owner approved Windows 11 build 26100+ as the technical floor for x86_64 and ARM64, requiring an actively serviced Windows release/edition. The approved Phase 1 package set is Avalonia, Avalonia.Desktop, and Avalonia.Themes.Fluent2 12.2.0 plus Debug-only AvaloniaUI.DiagnosticsSupport 2.2.3; versions are centrally pinned. `global.json` pins SDK 10.0.404 and selects Microsoft Testing Platform for the xUnit v3 test project; the solution targets `net10.0`. Phase 1 is limited to the Avalonia shell and local font assets; provider, storage, and native service integrations remain blocked until the UI-lock gate. Ubuntu 24.04 LTS+ remains a later target requiring x86_64/ARM64 and Wayland/X11 validation. Flutter is only a contingency if required native Windows or Ubuntu/Wayland validation fails.

**Architecture:** the owner-locked MVP is a modular monolith with provider-neutral application/domain contracts, reviewed provider plug-ins and platform adapters, local storage boundaries, and a developer-maintained, versioned provider/model catalog. The current physical projects are `DeskMate.App`, `DeskMate.Application`, `DeskMate.Domain`, and `DeskMate.UnitTests`. The approved future logical projects are `DeskMate.Providers`, `DeskMate.Storage`, `DeskMate.Platform.Windows`, and `DeskMate.Platform.Linux`. Community provider plug-ins are source contributions reviewed and shipped in official DeskMate releases; the MVP does not load user-installed plug-in packages at runtime. Provider-specific capability and data-use details remain behind adapters and are disclosed before content is sent. Those future adapter projects and live integrations do not exist yet (`DeskMate.UnitTests` currently provides 156 passing unit tests across 10 files, with `Avalonia.Headless` UI tests not yet added). Privacy and license compliance depend on implementation controls and recurring review, not on the framework or architecture alone.

## Quick Start: runnable artifacts

The Avalonia shell can be built and launched locally with the command under [Setup and run](#setup-and-run). It is mock-only: no provider, storage, capture, hotkey, tray, microphone, credential, or installer side effect is enabled. [`live_desktop.py`](live_desktop.py) is a separate user-tested prototype rather than the production application. It has no checked-in dependency manifest or supported installer. If its Python dependencies are already installed, start it from the repository root with `python live_desktop.py`. Prototype behavior, runtime security, and environment setup are not validated; do not use it as evidence that the Windows MVP is ready. See [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md) before modifying or reusing it.

## Documentation Map

**Developer/AI-agent reading order:** [`AGENTS.md`](AGENTS.md) → [`DeskMate_Context.md`](DeskMate_Context.md) → [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md) → [`PROJECT_MAP.md`](PROJECT_MAP.md), then the task-specific canonical document below. The Avalonia shell and mock UI exist; provider, storage, capture, tray, hotkey, and credential integrations do not.

| Category | Document | Purpose / authority |
|---|---|---|
| Entry point | [`README.md`](README.md) | Project overview, current baseline, user-facing project status, and navigation hub. |
| Navigation | [`PROJECT_MAP.md`](PROJECT_MAP.md) | Exact repository/resource paths and document authority; index only, not product requirements. |
| Product | [`DeskMate_Context.md`](DeskMate_Context.md) | Canonical product requirements, owner decisions, privacy, platform targets, and phase acceptance criteria. |
| Workflow | [`AGENTS.md`](AGENTS.md) | Required coding-agent rules, subordinate to product context and active-phase guide. |
| Workflow | [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md) | Canonical phase/status, readiness gates, open decisions, and chronological progress log. |
| Technical design | [`ARCHITECTURE.md`](ARCHITECTURE.md) | System design, data flow, security boundaries, platform portability, dependency evidence, and technical decisions. |
| Technical design | [`API.md`](API.md) | Provider-neutral API/adapter contracts, catalog policy, key validation, and provider review requirements. |
| UI design | [`DESIGN.md`](DESIGN.md) | UI asset inventory, screen/navigation/component map, design tokens, layout, and screen-to-copy crosswalk. |
| UI design | [`COPY.md`](COPY.md) | Canonical proposed UI labels, disclosure wording, errors, and interaction-state copy. |
| UI design | [`RESOURCES/UI/deskmate_ui_context.md`](RESOURCES/UI/deskmate_ui_context.md) | Screen-specific behavior and sample references, subordinate to product rules, design, and copy. |
| Legal draft | [`TERMS.md`](TERMS.md) | Draft installer Terms; not approved legal text and not a substitute for provider consent/disclosure. |
| Planning | [`ROADMAP.md`](ROADMAP.md) | Phase sequence/status summary; synchronize with the development guide. |
| Planning | [`TODO.md`](TODO.md) | Open actionable work only, grouped by phase. |
| History | [`CHANGELOG.md`](CHANGELOG.md) | Keep a Changelog record of completed changes; not a release-readiness claim. |
| Contribution | [`CONTRIBUTING.md`](CONTRIBUTING.md) | Contributor onboarding, phase-aware contribution rules, and version/release workflow. |
| License | [`LICENSE`](LICENSE) | Apache-2.0 grant for DeskMate-authored material, with third-party asset/license exceptions noted above. |

For contribution, start with [`CONTRIBUTING.md`](CONTRIBUTING.md) and choose an open task from [`TODO.md`](TODO.md).

## Supplied resources

See [`RESOURCES/`](RESOURCES/) and [`RESOURCES/UI/deskmate_ui_context.md`](RESOURCES/UI/deskmate_ui_context.md). Read [Section 8 of the context](DeskMate_Context.md#8-ui-brand-direction) before using or replacing supplied assets.

**Repository note:** `.gitignore` excludes .NET build output, local Visual Studio/VS Code state, Windows Explorer metadata, and local SQLite/database files. NuGet lock files, source, documentation, and supplied resources remain trackable. Check `git status`, `git check-ignore`, and applicable repository/global excludes before release. Before public handoff, review publication rights for the prototype and AI-generated reference sketches.

## Minimum system requirements

These are the owner-approved target requirements for the Windows MVP. The physical storage estimate and DPI/layout behavior must be checked against release artifacts and real displays before release.

| Component | Minimum / target |
|---|---|
| OS | Windows 11 version 24H2, OS build 26100 or later, on an actively serviced Microsoft release and edition (Home, Pro, Education, or Enterprise). Build 26100 is the technical floor; the servicing requirement may require a later Windows release. |
| Architecture | 64-bit x86_64 or ARM64. |
| Processor | Dual-core 64-bit processor, 1.6 GHz or faster. |
| Memory | 4 GB RAM minimum; 8 GB recommended for multitasking with screen capture and target applications. |
| Storage | Approximately 250 MB free for DeskMate and local SQLite session metadata; verify against the selected runtime/package mode. |
| Display | 1280×720 minimum. Support 100%–150% DPI scaling; responsively fit the 960×540 16:9 design frame without clipping. |
| Audio and network | Speakers/headphones and broadband internet for BYOK cloud streaming. A microphone is optional for text-only guidance and required for live voice. |
| Runtime | Bundled .NET 10 Desktop Runtime or a standard .NET 10 Desktop Runtime installation. No GPU, WSL, or Docker is required. |
| Install and permissions | Per-user installation defaults to `%LocalAppData%\Programs\DeskMate`; the user can choose another destination. No administrator rights or elevation are required. |

## Setup and run

Build and launch the mock UI shell from the repository root with `dotnet restore DeskMate.sln`, then `dotnet run --project src/DeskMate.App/DeskMate.App.csproj`. The unit test suite covers 156 passing unit tests across 10 files in mock mode (`Avalonia.Headless` UI render tests are not yet added). Navigation and mock interactions are active, while provider, storage, tray, capture, hotkey, microphone, credential, and real installer integrations remain inactive until UI-lock approval. `live_desktop.py` remains an unsupported prototype; see [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md) before using it.

Run the current test suite with `dotnet test DeskMate.sln -p:RestoreLockedMode=true` (pass `--no-build -c Release` or inspect the 10 files in [`tests/DeskMate.UnitTests/`](tests/DeskMate.UnitTests/)). Tests cover root `VERSION` derivation, 16:9 sizing and work-area clamping, responsive breakpoints, navigation history, capture/settings synchronization, history inspection, session state transitions, desktop UX policies, and mock UI state store rules.

## Platform targets

- First release target: Windows MVP.
- Windows CPU architectures: x86_64 (Intel/AMD 64-bit) and ARM64/AArch64 only; legacy 32-bit x86 is out of scope. Planned Ubuntu architectures remain x86_64 and ARM64/AArch64.
- Planned Linux target: Ubuntu 24.04 LTS and later validated LTS releases, with x86_64 and ARM64 builds, Wayland and X11 validation, and an architecture-specific `.deb` package.

See [Section 6 of the context](DeskMate_Context.md#6-supported-platforms) for platform requirements.
