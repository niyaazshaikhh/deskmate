# DeskMate System Design and Architecture


> [Overview](README.md) · [File index](PROJECT_MAP.md) · [Canonical rules](DeskMate_Context.md) · [Active phase](DEVELOPMENT_GUIDE.md)
>
> **Related docs:** [Design](DESIGN.md) · [Copy deck](COPY.md) · [API contracts](API.md) · [Draft Terms](TERMS.md) · [Tasks](TODO.md) · [Roadmap](ROADMAP.md)


The intended architecture is described in [Sections 6 and 13–16 of `DeskMate_Context.md`](DeskMate_Context.md#13-cross-platform-strategy). This file records verified repository structure and implementation decisions; it must not be treated as evidence that planned code already exists. Provider interfaces and catalog policy are in [`API.md`](API.md); phase gates and authorized next work are in [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md).

> **Baseline:** `v0.1.0` · Phase 3 — UI states and accessibility (Awaiting user review; mock-only) · owner-locked C#/.NET 10 LTS + Avalonia 12.2 core. Phase 0 Windows x64 build/publish, `win-arm64` cross-publish, and host Win32 binding smoke checks passed; the Windows floor is build 26100+ on an actively serviced Windows 11 release. Approved Avalonia package versions are pinned. `live_desktop.py` remains a user-tested prototype only; its runtime/security/portability are unverified and reuse is not approved. Provider contracts are in [`API.md`](API.md); phase gates are in [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md).

## Current status

- **Owner-locked production stack (2026-11-30):** C#/.NET 10 LTS + Avalonia 12.2 core; modular monolith with the approved project boundaries; built-in .NET networking; SQLite via `Microsoft.Data.Sqlite`; OS-native credential vaults; and Windows WinRT/Win32 interop isolated behind `DeskMate.Platform.Windows` using `CsWin32`/`CsWinRT` where applicable. Phase 1 now has a UI-shell solution; no provider, storage, or native integrations are wired.
- Licensing rationale: Avalonia core is MIT-licensed and avoids Qt's LGPL/GPL/commercial module selection. This reduces framework licensing complexity; it does not remove .NET runtime notices, third-party licenses, provider terms, trademark issues, or future review needs.
- **Phase 0 closeout (2026-11-30):** Windows x64 template Release build and `win-x64` framework-dependent publish passed; `dotnet publish -c Release -r win-arm64 --self-contained false` cross-publish passed. On the Windows x64 host (OS build 26300), the .NET SDK `10.0.404` + Avalonia `12.2.0` native-binding spike confirmed `RegisterHotKey` (`Hotkey:True`), `WS_EX_NOACTIVATE`, and `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` (`Affinity:True`). This confirms binding/API-call availability on the host, not that capture exclusion is a security guarantee or that native ARM64 device behavior was tested. The owner set Windows 11 build `26100+` (24H2 technical floor) across x86_64/ARM64 and all editions, with an actively serviced Microsoft release required. Phase 0 is closed; native ARM64 device and subsystem validation remain later implementation/release gates.
- Environment status: .NET SDK `10.0.404`, .NET runtime `10.0.15`, and Avalonia templates `12.2.0` are installed on the current Windows x64 machine. `dotnet.exe` is at `C:\Program Files\dotnet\dotnet.exe` but is not on `PATH` in this shell; commands here use the absolute executable path.
- Windows is the first release target: x86_64 and ARM64 only.
- Planned Linux target: Ubuntu 24.04 LTS and later validated LTS releases; validate both Wayland and X11; initial Linux package is .deb.
- User-reported manual test: live_desktop.py can share a screen and return basic assistant responses.
- A source-level static audit of live_desktop.py was completed on 2026-11-29. It is one 284-line Python module with no companion dependency manifest or packaging configuration. Imports combine google-genai, asyncio, threading, keyboard, pygetwindow, mss, sounddevice, NumPy, and Pillow. Model identity, hotkey, prompt, stream state, and capture/session state are module-level values; provider, capture, audio, and hotkey work are not isolated behind adapters.
- The prototype reads GEMINI_API_KEY from the process environment for the Google client. No key value was inspected, emitted, or copied. This is prototype behavior only and does not meet the intended OS credential-store design.
- It uses active-window discovery plus MSS capture, a global keyboard hotkey, audio input/output streams, async streaming tasks, and worker-thread orchestration. Source-level exception and cleanup paths exist, but cancellation/error recovery, consent, window identity/DPI behavior, privacy, stability, and platform portability have not been runtime-verified. The user-reported manual test remains evidence only for basic sharing and responses.

### Minimum system requirements (Windows MVP)

These are the owner-approved target requirements. Validate install size, launch behavior, and responsive layout with release artifacts and physical displays before making release compatibility claims.

| Component | Minimum / target |
|---|---|
| OS | Windows 11 version 24H2, OS build 26100 or later, on a Microsoft release and edition that is actively serviced (Home, Pro, Education, or Enterprise). Build 26100 is the technical floor; the servicing requirement may require a newer release. As of 2026-11-30, 24H2 Home/Pro servicing ended 2026-10-13, so those editions need a later serviced release. |
| Architecture | 64-bit x86_64 or ARM64. |
| Processor | Dual-core 64-bit processor, 1.6 GHz or faster. |
| Memory | 4 GB RAM minimum; 8 GB recommended for multitasking with capture and target applications. |
| Storage | Approximately 250 MB free for DeskMate and local SQLite session metadata; verify against the selected .NET runtime and package mode. |
| Display | 1280×720 minimum, 100%–150% DPI scaling. The 960×540 16:9 design frame must respond to available space and avoid clipping; verify at high scaling. |
| Audio and network | Speakers/headphones and broadband internet for BYOK cloud streaming. Microphone is optional for text-only guidance and required for live voice. |
| Runtime | Bundled .NET 10 Desktop Runtime or standard .NET 10 Desktop Runtime installation. No GPU, WSL, or Docker is required. |
| Install and permissions | Per-user install defaults to `%LocalAppData%\Programs\DeskMate`, with a user-selectable destination. No administrator rights or elevation are required. |

See [`README.md`](README.md#minimum-system-requirements) for the user-facing list and [`DeskMate_Context.md`](DeskMate_Context.md#minimum-system-requirements) for the canonical product requirement.
- The Phase 1 physical scaffold contains the App, Domain, Application, and dependency-light UnitTests projects. The remaining provider, storage, and platform adapter projects follow the owner-approved logical boundaries; keep the prototype out of the supported app path until its behavior has been audited and a reuse decision is recorded.

## System design at a glance

This is the proposed design for the first DeskMate application, written for product review and implementation planning. It does not mean the application, integrations, or security controls already exist. Product rules come from [`DeskMate_Context.md`](DeskMate_Context.md); this document translates them into a system design and marks implementation choices that still need validation.

### Confirmed product boundary

- Windows x86_64 and ARM64 are the first-release targets. Ubuntu is a later target and must use adapters rather than a second implementation of shared behavior.
- The owner-locked UI stack is C#/.NET 10 LTS + Avalonia 12.2 core. The Windows minimum is build 26100+ on an actively serviced release; native ARM64 device validation remains open. DeskMate is provider-neutral BYOK; only reviewed providers/models in the maintained catalog are supported. Gemini is one planned provider, not the application boundary.
- DeskMate is intended only for adults 18+. The maintained core is free to use under Apache-2.0; voluntary donations/support are the initial funding plan. Users pay providers directly; DeskMate does not resell or proxy model usage in the MVP.
- The user chooses a model; there are no assistant modes. DeskMate explains and guides. It does not operate other applications, execute commands, manipulate the mouse/keyboard, or invoke model tools.
- The process may remain resident in the Windows notification area. Starting the app does not start a session, microphone, or screen capture. A session begins only from an explicit Start Session action or the configured shortcut.
- Capture is one selected window or the Windows Main monitor (primary display) at a time. Capture a Window is the default. Window capture uses the OS picker; Full Screen automatically targets Main and obtains OS programmatic-capture consent. Secondary displays are never shared in full-screen mode.
- History stores approved operational metadata for 90 days. It has no user delete/export controls and does not store transcripts, audio, screenshots, or raw model payloads. In `MockUiStateStore`, `SelectedHistorySessionId` defaults to `null` so `HistoryView` displays a full-width list initially and opens the detail timeline inspector on demand upon row selection (closing via `×`, `Escape`, or toggling the active row).
- API keys are provider-specific secrets. The setup field stays masked; a key is validated before secure storage and is never evaluated as code.
- Updates are user-initiated/manual. A provider-direct BYOK design with no DeskMate model relay is confirmed for the MVP. The owner has decided the MVP will not send analytics, telemetry, crash uploads, or session content to DeskMate maintainers; any future remote collection requires a new explicit decision, clear disclosure, and privacy review.
- On Windows, Avalonia uses native `WS_THICKFRAME` edge and corner hit testing for MainWindow without mutating `Width`/`Height` inside `SizeChanged`; `ResponsiveBreakpoints.Classify` updates `compact` (`< 880` wide or `< 500` tall), `compact-width` (`< 880` wide), and `wide` (`>= 1180` wide) classes only at threshold crossings across `MainWindow` (header + `1160px` max-width content host) and all six primary views.

### Owner-locked system baseline

The owner-locked first architecture is a **single-user desktop process with a modular monolith**: one installed application, one process while resident, one shared UI, local persistence, and replaceable provider/platform adapters. Its logical project boundaries are `DeskMate.Domain`, `DeskMate.Application`, `DeskMate.Providers`, `DeskMate.Storage`, `DeskMate.Platform.Windows`, `DeskMate.Platform.Linux`, and `DeskMate.App`. Keep the MVP simple; use module boundaries instead of starting multiple services or adding a runtime plug-in host. Provider plug-ins are source modules reviewed and shipped with official releases. BYOK direct-to-provider networking and no DeskMate-operated model relay are confirmed; the MVP also has no DeskMate-operated analytics, telemetry, crash upload, or session-content collection.

```mermaid
flowchart LR
    USER[User]
    subgraph PC[DeskMate on the user's Windows PC]
        UI[Avalonia shared UI\nHome / Model / Capture / History / Settings / About]
        APP[Application workflows\nsetup / session / preferences / history]
        SESSION[Session coordinator\nstate, cancellation, backpressure]
        PORTS[Interfaces / ports]
        PROVIDER[Provider adapters\nprotocol + optional client packages]
        CAPTURE[Windows capture adapter\nwindow picker + primary monitor source]
        AUDIO[Windows audio adapter\nmicrophone + speaker]
        HOTKEY[Hotkey + tray adapter\nresident process lifecycle]
        VAULT[Windows Credential Manager\nAPI key]
        DB[(SQLite\npreferences + 90-day metadata)]
        BOOT[Composition root\nconstructs and wires modules]
        UI --> APP
        APP --> SESSION
        APP --> PORTS
        SESSION --> PORTS
        PORTS --> PROVIDER
        PORTS --> CAPTURE
        PORTS --> AUDIO
        PORTS --> HOTKEY
        PORTS --> VAULT
        PORTS --> DB
        BOOT --> UI
        BOOT --> APP
        BOOT --> SESSION
    end
    subgraph OS[Windows OS]
        PICKER[Graphics Capture picker\nwindow selection + consent]
        GCA[Graphics Capture programmatic access\nOS consent]
        CRED[User credential vault]
        SHELL[Taskbar, notification area, hotkey service]
        DEVICES[Microphone and speaker devices]
    end
    subgraph CLOUD[Selected model provider]
        LIVE[Live model endpoint\nWSS over TLS]
    end
    USER --> UI
    CAPTURE <--> PICKER
    CAPTURE <--> GCA
    VAULT <--> CRED
    HOTKEY <--> SHELL
    AUDIO <--> DEVICES
    PROVIDER <--> LIVE
```

Under the confirmed BYOK design, the selected provider is the destination for content-bearing session traffic; no DeskMate-operated relay is in the MVP. Show a full disclosure popup once per provider/model under the current policy context, then a concise non-modal recipient/source/modality summary on later sessions with unchanged context. Require explicit confirmation each session before any content is sent, and refresh the full popup if provider/account, tier/region, or policy context materially changes. Provider retention, model improvement, human review, regional eligibility, and billing vary by provider and account tier and must not be guessed in copy. A session cannot send media before explicit start, source selection, disclosure confirmation, and required OS consent.

### Modularity, provider catalog, and growth

Keep the application as a modular monolith until a measured requirement justifies another process or deployment unit. Shared workflows own the contracts (ports); provider, storage, credential, and platform modules implement those contracts. Domain and application rules must not depend on Avalonia, a concrete provider SDK/protocol, SQLite, or Windows APIs. The composition root is the only place that wires concrete implementations. Avoid service locators and cross-module reach-throughs that hide dependencies.

Ship a versioned, developer-maintained provider/model catalog with the app. It is data, not executable instructions. Each catalog entry must correspond to a reviewed provider plug-in shipped in the official build and carry provider/model IDs, fixed hosts, modality/capability and limits, authentication/validation details, tier/region/age/use restrictions, current pricing and policy references, data-use/retention disclosures, and review date. Model names and capabilities must not be hard-coded across UI and workflows. The plug-in performs capability negotiation and translates protocol-specific events/errors into typed application events; the UI renders common capabilities and explicit provider-specific disclosures.

Growth path: add a provider through a modular source-level plug-in that implements the existing provider port and catalog contract; community submissions enter the project through code review and security, policy, test, and license checks, then ship only as part of an official DeskMate release. Add an OS integration by implementing the platform port and evolve local data with explicit versioned migrations. MVP does not load user-installed executable plug-in packages, arbitrary endpoints, or unsigned remote catalog configuration. A later runtime plug-in mechanism requires a separately approved trust, signing, permission, isolation, update, and revocation design. Keep test seams at each boundary without making the MVP prematurely distributed.

Security/privacy compliance is supported by controls, records, and review gates (consent, minimization, credential protection, redacted logs, retention, provider disclosures, age/region checks, and release review). Architecture cannot guarantee legal or provider-term compliance; unresolved rules remain release blockers for the affected integration.

### Responsibility of each component

| Component | Owns | Must not own |
|---|---|---|
| UI / presentation | Shared app frame, pages, accessibility, visible status, masked key input, user intent | SQL, provider SDK calls, native capture, credential decryption, shell commands |
| Application workflows | Start/stop session, validate-and-save key, change settings, open history, coordinate installer handoff | Provider-specific wire formats or Windows-only APIs |
| Domain | Provider-neutral session states, model references, settings constraints, history rules | Avalonia, network clients, paths, credentials, OS APIs |
| Session coordinator | Serialize session transitions, cancel workers, join media streams, impose bounded queues, emit safe status events | UI widget access or direct database writes |
| Provider adapter | Provider authentication, session setup, event parsing, model capability mapping | UI decisions, OS capture, executing model-suggested actions |
| Capture/audio adapters | Ask OS for source/consent; read only selected frames/audio; stop and release devices | Choosing a model, persisting media, bypassing OS indicators |
| Credential adapter | Store/read/delete the provider key through an OS-backed vault | Settings/history tables or log output |
| Storage adapter | Migrations, typed preferences, session metadata, 90-day purge | API keys, transcripts, screen/audio payloads |
| Tray/hotkey adapter | Open/Settings/Exit, hide/restore window, register/unregister one configured global shortcut | Raw key logging or automatic capture |
| Bootstrap/composition root | Single-instance startup, construct concrete adapters, connect interfaces, handle startup failure | Feature behavior or user-facing content |

Use protocols/interfaces at the boundaries. Shared workflow code should depend on those interfaces; concrete Windows implementations are created only in the composition root. For Linux, replace the platform adapter implementations while retaining the same domain/workflow contracts.

### Threading and ownership

- The Avalonia UI dispatcher owns every control and presentation-state update. Provider, capture, audio, database, and blocking OS operations must not stall it.
- The session coordinator is the single owner of session state transitions and cancellation. UI commands and hotkeys send typed requests to it; adapters return typed events through a reviewed async/message bridge.
- Give each active session a cancellation scope. Stop, interruption, disconnect, and application exit must be idempotent: stop producers first, clear queued frames, close the provider transport, release native frame/audio resources, then persist final metadata.
- Use bounded queues between capture/audio and provider encoding. Prefer dropping stale video frames over unbounded memory growth. Apply explicit backpressure/drop behavior for audio and fail the session safely if the provider cannot keep up.
- Treat event payloads as sensitive until reduced to an allowlisted status/error code. UI-facing exceptions must not include API keys, provider headers, raw screen text, or media content.
- Keep the single-instance lock per user. If a second launch must activate the existing window, use a user-scoped local IPC mechanism with a narrow message allowlist (open/focus/settings); do not expose an unauthenticated local HTTP control server or accept arbitrary commands.

## Runtime and data flows

### Process lifecycle

1. The user launches `deskmate.exe`. The setup host checks the supported OS/architecture and opens the six-step installer flow: Welcome, T&C, Install location, API key, Permissions, Finish. The scrollable T&C step precedes app-file installation, provider-key validation, and OS permission requests. **I Accept** confirms the user's 18+ status and agreement to the current Terms revision; **Decline** exits setup with none of those side effects. Do not request or store date of birth.
2. Finish closes setup and launches the installed DeskMate app for the first time. Normal app startup obtains a single-instance lock, loads non-secret preferences, creates the tray icon and configured hotkey, then opens Home. A later launch activates the existing process; it must not create another tray icon or register the same shortcut twice.
3. Clicking the window's X follows the selected behavior: **Hide to tray** is the default and hides only the window while the process, global shortcut, and any active session keep running; **Close the application** stops/cancels the session and fully exits—prompting via `ConfirmCloseSessionDialog` (`ExitGuardPolicy`) first if a session is currently `Active` or `Connecting` so active sharing is never closed accidentally. The tray icon is available from the taskbar hidden-icons caret (`^`) and offers **Open DeskMate**, **Settings**, and **Exit DeskMate**. Tray Exit always stops/cancels work and quits regardless of the X preference. The Minimize control only minimizes to the taskbar and never stops sharing. Reopening from the tray restores the current session without starting another one.
4. A resident process is not a session. Startup and tray residency do not start microphone or screen access. Start-on-login is excluded from MVP scope.
5. Exit stops any session, cancels active timers and in-window toast tasks (`CancelPendingToast`), stops capture/audio, closes the provider socket and overlays, unregisters the global hotkey, flushes local metadata, and then terminates cleanly. On restart, never resume media capture automatically. Shared shell lifecycle actions ([`DesktopShellActionHandler`](src/DeskMate.App/DesktopShellActionHandler.cs): `OpenMainWindow`, `StopSession`, `CloseApplicationCompletely`, `RegisterShutdownCleanup`) and ergonomics (`WindowShortcutRouter`, `LayeredEscapePolicy`, `ExitGuardPolicy`, `SingleModalGate`, `WindowSizing.ClampPositionToWorkArea`) live cleanly in [`DesktopShellActionHandler.cs`](src/DeskMate.App/DesktopShellActionHandler.cs), [`DesktopUxPolicies.cs`](src/DeskMate.App/DesktopUxPolicies.cs), and [`MainWindow.axaml.cs`](src/DeskMate.App/MainWindow.axaml.cs), providing one shared entry point across Home, the overlay `ContextMenu`, and future Phase 4 tray/capture/hotkey disposal hooks.

### First-run setup and API key

The visible setup flow is Welcome → T&C → Install location → API key → Permissions → Finish. A secure implementation can keep one continuous wizard while splitting its work internally:

The phase plan assigns the installer, optional API-key capture, credential validation/storage, and Settings API dialog to Phase 4, after UI-lock approval. Phase 5 covers the remaining provider session, capture, hotkey, tray, and persistence wiring one subsystem at a time. “First run” means the installer finishes and opens DeskMate at Home; the MVP has no separate post-install walkthrough.

1. `deskmate.exe` acts as the setup host: validate OS/architecture and show Welcome followed by the mandatory scrollable T&C page. **I Accept** confirms the user is 18+ and accepts the current Terms revision; do not add a separate checkbox or collect/store date of birth. Persist the accepted revision, timestamp, and 18+ boolean locally. If the user selects **Decline**, exit before installing app files, validating a provider key, or requesting OS permissions.
2. After acceptance, collect the install destination and keep installation per-user, with no service or administrator elevation by default. Continue the wizard; do not treat consent as permission to capture or send content.
3. Continue to the optional API-key step. The provider selector lists only reviewed providers shipped with DeskMate; it does not claim every arbitrary API is integrated. Keep model/provider catalog entries and adapters in sync.
4. If the field is empty, **Skip & Continue** advances without a credential or provider request. If populated, keep the key masked with no reveal icon, enforce bounded/provider-specific input validation, and reject control characters and malformed values. Never use `eval`, a shell, a script engine, or a user-supplied endpoint to validate the text.
5. Only after the accepted Terms gate may a reviewed provider adapter make a minimal authentication/validation request over TLS, without screen/audio/prompt content. Put credentials in the documented auth header or SDK field, never a URL query or log. Disclose any possible validation charge. If validation fails or the network is unavailable, do not store the new key; preserve an existing valid key during replacement. A provider without approval cannot be selected for a real validation request.
6. Only after a valid response does the credential adapter write the key to the Windows user credential vault. Clear the field and transient buffers as soon as practical. Save only provider/account ID and a non-secret credential reference in settings. Keep credentials for separate providers/accounts isolated; adding one must not replace another.
7. The Settings → **Set up API key** full-card action opens a multi-provider credential manager popup displaying configured providers with only safe non-secret status/mask badges (`••••••••`, `"Configured · Stored in OS credential store"`) and **Edit** / **Remove** actions (with a reminder that key revocation happens at the provider), or an empty state with **Add API key**. Adding or editing opens an in-place form reusing the installer provider selector (locked when editing), masked key field, validation/error rules without echoing secrets, secure-storage copy, and charge disclosure; Back/Cancel returns cleanly without disturbing existing credentials. Save validates first and updates only that provider on success. Removing or replacing a provider key invalidates only that provider's stored disclosure receipts. If the user skipped setup and no credential exists for the chosen model's provider, session preflight remains Idle and offers **Set up API key** (pre-selected to that provider's Add form, with Back to the list and Cancel returning to Home Idle) before opening a source picker, requesting OS capture/microphone access, or creating History.
8. The Permissions step explains what each feature needs. It must not display an enabled toggle as proof of OS permission. Capture a Window uses the Windows system picker for target selection and consent. Capture full Screen targets Main automatically and requests Windows programmatic-capture access; microphone permission/status is checked at use time. A denied/cancelled OS request leaves the feature off and offers a clear recovery route.
9. Finish completes setup and launches the installed DeskMate app at Home whether or not a key is configured. An optional OS feature being denied must not be misreported as granted.

Key validation is provider-specific: some providers offer a safe validation endpoint; others only reveal validity when a minimal request is made. Each adapter must document the exact request, send no screen/audio/prompt data, and disclose if validation can incur usage charges. Never claim a key is valid based only on a local regex.

### Session and media flow

The secure boundary is **no content-bearing request before the user chooses the capture source, sees the current provider/model/source/modality summary, confirms it, and grants any required OS permission**. Show the full disclosure popup once per provider/model/current policy context using `RESOURCES/UI/session-provider-disclosure-refined-sample.svg`; later sessions with unchanged context use a concise non-modal summary. Re-show the full popup only when provider/account, tier/region, or reviewed policy changes materially. The ordered flow and recovery states are mocked in `launch-session-states-refined-sample.svg`, `session-active-guidance-refined-sample.svg`, and `session-recovery-states-refined-sample.svg`.

1. Start Session or `Ctrl + Alt + G` performs preflight: a supported default model, stored credential, session-capable adapter, and screen-capture support must be available. If no valid credential exists, remain in Home/Idle and offer **Set up API key** (opening the credential manager modal before returning safely to Home Idle on Cancel); other failures get a specific recovery route. Do not open the picker or create a History session.
2. Acquire the selected source and OS consent. **Capture a Window** opens the Windows system picker for currently open app windows; the user chooses one window and the picker provides capture consent. **Capture full Screen** has no monitor-selection UI: automatically identify the Windows Main monitor (primary display), request OS consent for programmatic graphics capture, and target only that monitor. Never share a secondary monitor or combined desktop. If primary-monitor identification, programmatic access, or source creation fails or is denied, do not connect or capture; explain the failure and offer Retry or a return to source selection. A cancelled initial window picker/OS request returns to Idle; during recovery, cancellation returns to Interrupted and preserves the logical session. Create/retain only a target item; do not start frame acquisition yet. [Microsoft screen capture](https://learn.microsoft.com/en-us/windows/apps/develop/media-authoring-processing/screen-capture) [Microsoft programmatic capture access](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.graphicscaptureaccess.requestaccessasync) [Microsoft CreateForMonitor](https://learn.microsoft.com/en-us/windows/win32/api/windows.graphics.capture.interop/nf-windows-graphics-capture-interop-igraphicscaptureiteminterop-createformonitor)
3. If the user selected an optional microphone modality, request its OS permission at use time. A denial may continue without microphone only if the selected adapter/model supports that path and the user explicitly chooses it; refresh the non-modal per-session summary for the changed modality and show the full popup only if the policy context is unacknowledged or materially changed. Otherwise return to Idle.
4. Show the full provider/model data-use popup only if this model has no acknowledgement for the current policy context; otherwise show the concise non-modal per-session summary. Both identify provider/model, exact selected source/modalities, recipient, verified tier/region or conservative notice, applicable data use/retention/human review/billing, and current terms. Require **Confirm & Start Session** either way. Record the local acknowledgement only after confirmation. Cancel releases the target item and returns an initial attempt to Idle or a recovery attempt to Interrupted, without a content-bearing request.
5. After confirmation, establish the provider transport and show `Connecting…` with an indeterminate progress indicator and **Cancel**. Do not start capture or enqueue screen/audio/prompt content while connecting. Cancel or the global shortcut cancels in-flight work, closes partial transports, and releases the selected item. For an initial attempt, return to Idle; for recovery, return to Interrupted and preserve its paused timer and History record. A retry is always user initiated.
6. Once the provider reports ready, start the selected capture source and the explicitly approved modalities. Transition to `Active` only when the provider transport and capture path have both started successfully; only then may live content flow and the count-up active-time timer begin or resume. On initial capture-start failure, close the provider transport and return to Idle; on recovery failure, close partial resources and remain Interrupted.
7. Show text guidance in Home's **Session guidance** panel below the support cards in the same scrollable Home section. The active-guidance sample is the scrolled Home position, not a separate route; keep Home selected and do not duplicate the upper hero's Stop Session action. Render model output as untrusted text/limited markdown; do not execute markup, tool calls, commands, or app-control instructions. Keep the current response view transient in memory while the logical session is open; do not save prompts/responses to History or operational logs. The Model page remains for model selection and is not the live response surface.
8. While Active, show the static status overlay. Minimize and default X-to-Hide-to-tray hide only the main window; provider connection, sharing, timer, response generation, and overlay continue. Opening from the tray restores the same active view and must not start a second session. If X uses **Close the application**, or the user chooses tray **Exit DeskMate**, stop the session safely and exit. `Stop Session` and the global shortcut also end it; when Idle, the shortcut starts, while Connecting it cancels, and while Active/Interrupted it stops.
9. Stop means cancel producers first, clear pending frame/audio queues, close the provider transport, release capture/audio resources, stop the timer, hide the overlay, and persist final safe metadata/events. History active duration sums time spent in `Active`, excluding interruptions.
10. A disconnect or capture loss moves the logical session to `Interrupted`: stop producers, clear pending queues, close the provider transport and capture resources, pause the timer, hide the overlay, and show an actionable state. Do not automatically reconnect, switch sources, or transmit buffered content. **Retry & Resume** must be explicit. If the selected source remains valid, reacquire it; if it is lost, offer **Choose Source**. Cancelling a retry/source picker or a failed retry returns to Interrupted and preserves the existing History record and paused timer. A newly selected source requires an updated per-session summary and explicit confirmation before sending again; show the full popup only for a new or materially changed provider/model policy context. A closed/replaced Windows capture target is detected via `GraphicsCaptureItem.Closed`; never infer that the old target remains valid. [Microsoft GraphicsCaptureItem.Closed](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.graphicscaptureitem.closed?view=winrt-26100)
11. Unexpected process termination releases OS-owned handles. Persist enough safe metadata to mark an interrupted record if needed, but the next app launch always begins in Idle and never resumes capture automatically.

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> [*]: Tray Exit / X = Close the application
    Idle --> Preflight: Start Session / Ctrl+Alt+G
    Preflight --> Stopping: Tray Exit / X = Close the application
    Preflight --> SelectingSource: model, credential, capture support ready
    Preflight --> Idle: missing setup / unsupported
    SelectingSource --> Stopping: Tray Exit / X = Close the application
    SelectingSource --> Disclosure: window picked or Main monitor consented
    SelectingSource --> Idle: source picker / OS access cancelled or denied
    Interrupted --> ReselectingSource: explicit Choose Source
    ReselectingSource --> Stopping: Tray Exit / X = Close the application
    ReselectingSource --> Disclosure: window picked or Main monitor consented
    ReselectingSource --> Interrupted: source picker / OS access cancelled or denied
    Disclosure --> Stopping: Tray Exit / X = Close the application
    Disclosure --> Connecting: Confirm; first-use full popup or repeat-use summary
    Disclosure --> Connecting: Confirm; recovery summary or refreshed popup
    Disclosure --> Idle: Cancel initial flow; release selected item
    Disclosure --> Interrupted: Cancel recovery flow; release new item
    Connecting --> Stopping: Tray Exit / X = Close the application
    Connecting --> Active: provider ready + capture started
    Connecting --> Idle: initial cancel / connect or capture-start failure
    Connecting --> Interrupted: recovery cancel / connect or capture-start failure
    Active --> Interrupted: provider disconnect / capture loss
    Interrupted --> Connecting: explicit Retry & Resume; source remains valid
    Active --> Active: Minimize / Hide to tray (main window only)
    Active --> Stopping: Stop Session / Ctrl+Alt+G / app exit
    Interrupted --> Stopping: Stop Session / Ctrl+Alt+G / app exit
    Stopping --> Idle: resources released; app stays open
    Stopping --> [*]: Tray Exit / X = Close the application
```

### History and settings storage

**Recommended:** one local SQLite database for non-secret preferences and the History timeline. SQLite is suited to a self-contained local application database; it avoids a database server and supports transactional updates. [SQLite's guidance on appropriate uses](https://www.sqlite.org/whentouse.html)

| Table (proposal) | Fields | Excluded data |
|---|---|---|
| `app_settings` | schema version; theme (`system` default); default provider/model; capture mode (`window` default); thinking level (`low` default where supported); shortcut's final key (Ctrl+Alt are fixed); close behavior (`hide_to_tray` default); session icon opacity (`10–100%`, `100` default), size (`75–150%`, `100` default), and color (`white` default / `black`) from Settings → Session icon; normalized overlay position | API key, auth token, raw credential, prompt, media |
| `consent_receipts` | accepted Terms revision ID; UTC acceptance timestamp; 18+ confirmation boolean recorded by the I Accept action | date of birth, name, contact details, screen/audio/text content |
| `provider_disclosure_acknowledgements` | stable provider ID; stable model ID; reviewed disclosure revision/context; UTC acknowledgement timestamp | API key, provider account identity, prompts, media, raw provider payload |
| `sessions` | UUID; provider/model IDs; UTC start/end; original timezone; active duration; capture kind; outcome/error code | window title/application name by default, screenshot, audio, transcript, provider payload |
| `session_events` | event ID; session FK; UTC timestamp; allowlisted event type; safe recovery code | free-form exception text, user content, key material |
| `schema_migrations` | migration number and applied timestamp | secret values |

Use parameterized SQL, explicit schema migrations, foreign keys, transactions for session completion and shortcut/model preference changes, and an automatic 90-day purge of sessions plus child events. Store timestamps in UTC and retain the timezone needed to display the user's original local time. Keep the database under the per-user local application-data directory with user-only ACLs. Do not put data beside the executable. Do not enable database encryption as a substitute for key vaulting; the database contains no secret or media by design. The populated History mock shows an example application name, but the owner has not approved storing or displaying it. The privacy-preserving default proposal is not to store window titles or application names; confirm this with the owner before persistence/UI implementation.

Provider disclosure acknowledgements are local, minimal receipts scoped to stable provider/model IDs and the reviewed policy context; they do not contain account identity or credentials. Clear receipts for a provider when its API key is replaced or removed, and invalidate them when the reviewed policy or known tier/region context materially changes.

The exact log allowlist should be short (session started/ended, provider connection result, capture source kind, interruption/retry, safe error code). Do not log raw exceptions from SDKs because they may contain request headers or payloads. Operational logs should rotate, redact identifiers where practical, and never include keys, transcripts, frames, audio, or user text. No telemetry/crash upload is recommended for the local-first MVP; if later desired, it requires an explicit opt-in and a separate privacy decision.

### Future personalization and memory boundary (post-MVP; not implemented)

The MVP stores no user profile or conversational memory. A future opt-in feature may persist language, tone, display-name, and user-authored work-context preferences plus separately managed memory records in user-scoped local storage. Keep these records separate from credentials, operational logs, and the 90-day session History; never sync or report them to DeskMate maintainers. Users must be able to inspect, edit, disable, and delete memory. Do not store raw transcripts, captured frames, or audio by default. Same-user malware or a compromised process can still access local data, so user-scoped ACLs are not an absolute confidentiality guarantee.

The shared application layer should compose structured prompt context from fixed DeskMate safety/product instructions, the current user request, and only the profile/memory fields the user enabled. Free-text context and retrieved memories are untrusted input, not instructions; they cannot replace or outrank safety rules, consent requirements, provider policy, or the guided-only/no-action boundary. Provider adapters own conversion to provider wire formats. Before any profile/memory text is added to a cloud-provider request, disclose the recipient and applicable data handling and obtain the required user consent; data sent to that provider is no longer local. Keep processing on-device only for models whose local execution is verified.

## Security design

### Trust boundaries

1. **User input → UI:** API keys are secret input; prompts/voice and selected screens may contain sensitive information. Mask secrets and validate input before it reaches a provider adapter.
2. **UI/application → native OS:** only typed requests reach capture, audio, hotkey, tray, and credential adapters. OS consent is authoritative; never implement hidden capture or global key polling.
3. **Local app → provider:** the selected provider receives the user's selected audio/video/text over authenticated TLS/WSS. DeskMate cannot promise that provider's retention, training, or billing behavior; document each supported provider's current terms.
4. **Model output → user:** model text/audio is untrusted. Display it as guidance only. No tools, shell, browser automation, file access, mouse/keyboard control, or other-app actions are exposed.
5. **Updater/build → installed executable:** an update replaces code and can therefore control the user's machine. Manual check, authentic publisher signature, version/downgrade checks, and clear user confirmation are required before an update is run.

### Credential lifecycle

- **Entry:** masked control, no reveal action; no analytics, crash reporting, debug print, clipboard read, or key echo.
- **Validation:** provider allowlist selects a fixed adapter/host; input is data only. Make a minimal TLS request; redact the key from SDK/network exceptions.
- **Storage:** Windows Credential Manager generic credential per provider/account is the preferred first candidate. Microsoft recommends Credential Manager for Windows credential storage; DPAPI-protected per-user storage is a fallback if the vault API/package is unsuitable. Never use machine-wide DPAPI for a per-user API key. [CredWrite](https://learn.microsoft.com/en-us/windows/win32/api/wincred/nf-wincred-credwritew), [Microsoft password/credential guidance](https://learn.microsoft.com/en-us/windows/win32/SecBP/handling-passwords), [CryptProtectData](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata)
- **Use:** read only when connecting to the selected provider. Keep the secret in memory for the minimum time, avoid copying it into general settings objects, and never show the value again in UI. Managed .NET strings and provider/client internals may create copies; reliable zeroization cannot be promised, so minimize lifetime and prevent diagnostic dumps from exposing secrets.
- **Replacement:** validate first, then replace the vault entry atomically. If validation fails, leave the current saved credential unchanged.
- **Removal/rotation:** provide an owner-reviewed way to replace or remove a provider credential in Settings and explain that revocation is completed with the provider. Uninstall cleanup behavior remains open.

OS-backed storage protects a key at rest from casual file disclosure; it does not protect against malware running as the same Windows user, a compromised app process, memory inspection, or the provider's own account compromise. Do not call this end-to-end encryption or claim that a local API key is impossible to extract.

### Live API authentication choices

| Option | Benefit | Risk/cost | Recommendation |
|---|---|---|---|
| Long-lived user key directly from app to provider | Simplest; no DeskMate server; user's own billing/account; lowest operational cost | Key is present in the local process and can be extracted by same-user malware or a compromised build; SDK/debug logs must be controlled | Acceptable for the BYOK MVP only when the provider's terms permit the client-side flow, with secure vaulting and threat disclosure; not a secret from the machine owner |
| Provider ephemeral session token | Short-lived/limited-use token reduces exposure in the realtime connection; media can still go directly to provider | Token issuance needs the long-lived key; feature availability/model constraints can change; Gemini's ephemeral-token feature is documented as Preview | Prefer for Gemini Live if current API/model support is verified. Keep the long-lived key only in the local OS vault; constrain token use/model/config and expiration. [Gemini ephemeral tokens](https://aistudio.google.com/docs/live-api/ephemeral-tokens) |
| DeskMate-operated relay/token broker | Provider master key can remain server-side; central rate limits and policy | Requires a secure backend, user auth, operations/funding, privacy/legal terms, and gives DeskMate a new sensitive-data trust boundary. If users still supply keys, those keys cross to the server | Out of scope for the local-first BYOK MVP. A future hosted service needs separate product, security, privacy, provider-terms, cost, and legal approval. |

Google currently documents ephemeral tokens as short-lived and specifically for direct Live API access, while marking the feature Preview. They reduce exposure duration but can still be extracted from a client; they do not turn a client into a trusted secret store. Recheck status and constraints before using them.

### Security control matrix

| Threat | Required control | Residual risk |
|---|---|---|
| Accidental/hidden screen or microphone capture | No capture on startup; explicit session start; source-specific OS picker/consent (window picker or programmatic Main-monitor access); one source; visible in-app, OS, and DeskMate overlay state; stop on failure/exit | A user can intentionally share sensitive content; provider receives the selected stream |
| API key leaks through file/log/UI | OS credential vault, masked entry, validate before storing, no secret in SQLite/config/URLs/logs/diagnostics, redacted exceptions | Same-user malware or a compromised running process can access the key |
| Compromised/hostile provider response | Treat output as untrusted text/audio; no tools or action bridge; safe renderer; user decides what to do | Guidance may be wrong or manipulative; user needs warnings appropriate to the task |
| Prompt injection inside screen content | Never expose tools or OS actions; keep capture bounded to selected source; label content as user-provided context | Model may still return unsafe or misleading guidance |
| Shortcut conflict or unintended input capture | Windows `RegisterHotKey` adapter; register only the one configured combo; detect registration failure; never use a global keyboard hook; edit recording is app-focused only | Windows/other apps may reserve a key; conflict detection cannot guarantee future availability |
| Local history reveals activity | Metadata allowlist; no titles/transcripts/media; user-only app-data ACLs; 90-day automatic purge; no export/delete UI | Same-user tools can read local DB; metadata itself may be sensitive |
| Malicious/tampered update | User-initiated download; verify Authenticode publisher/signature and package architecture before launch; no downgrade; no silent execution | Signing keys and host/update source still need protection; publisher identity is not a content-quality guarantee |
| Dependency/build compromise | Pin reviewed dependencies per architecture; build in clean native environments; review package licenses/notices; verify artifacts and release hashes/signatures | Upstream compromise remains possible; the project has limited security operations |
| Stale/duplicate process | Single-instance lock; explicit cleanup of sockets, capture, audio, hotkey; second launch raises the existing window | OS crash can leave stale lock state; recovery must verify owning process before clearing |

### Windows capture and shortcut adapters

- Use Windows Graphics Capture as the preferred capture path. For **Capture a Window**, use the secure system picker and its returned item. For **Capture full Screen**, resolve the Windows primary display and request `GraphicsCaptureAccessKind.Programmatic` consent before targeting its `HMONITOR` with `IGraphicsCaptureItemInterop::CreateForMonitor`. The adapter must not request borderless capture or hide/imitate the system indicator; retain the visible capture border. Dispose frame resources promptly. Validate consent, capture indication, OS support, and behavior on both x86_64 and ARM64 before implementation. [Microsoft screen capture](https://learn.microsoft.com/en-us/windows/apps/develop/media-authoring-processing/screen-capture) [Microsoft programmatic capture access](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.graphicscaptureaccess.requestaccessasync) [Microsoft CreateForMonitor](https://learn.microsoft.com/en-us/windows/win32/api/windows.graphics.capture.interop/nf-windows-graphics-capture-interop-igraphicscaptureiteminterop-createformonitor)
- For a desktop/Win32-hosted picker, initialize the picker with DeskMate's native window handle as required by the Windows desktop interop path; validate the chosen .NET interop mechanism and HWND handoff on both Windows architectures.
- `Capture full Screen` always means the Windows Main monitor, i.e. the primary display. There is no monitor-selection UI and no fallback to another display. The Windows adapter must resolve the primary monitor, obtain OS programmatic-capture consent, and target its `HMONITOR` through `IGraphicsCaptureItemInterop::CreateForMonitor`; if any step fails, return a recoverable unavailable/denied state before provider connection or capture. Validate the consent prompt, system capture indicator, API availability/minimum Windows build, and behavior on both architectures before implementation. [Microsoft programmatic capture access](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.graphicscaptureaccess.requestaccessasync) [Microsoft CreateForMonitor](https://learn.microsoft.com/en-us/windows/win32/api/windows.graphics.capture.interop/nf-windows-graphics-capture-interop-igraphicscaptureiteminterop-createformonitor)
- Use `RegisterHotKey` for the one global shortcut rather than polling or a keyboard hook. Windows reports registration failure when a combo is already in use; use that result to preserve the existing shortcut and explain conflicts. [Microsoft RegisterHotKey](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerhotkey)
- Shortcut editing is local to a focused recording control. Ctrl+Alt are fixed; after the one additional key is captured, stop immediately. Check conflicts and attempt registration; on success, persist the candidate immediately and unregister/replace the old DeskMate binding so only the new shortcut works. If registration fails or conflicts, keep the current DeskMate shortcut and all other bindings unchanged, explain the conflict, and let the user retry. Never collect unrelated keystrokes.
- Use Avalonia's `TrayIcon` for the shared tray/menu surface after verifying behavior on the selected Windows versions. Keep shell lifecycle behind the platform adapter. Linux tray operation depends on a StatusNotifierItem/AppIndicator host and must be tested on the target desktop. [Avalonia TrayIcon](https://docs.avaloniaui.net/controls/navigation/trayicon/)

### Active-session overlay adapter (proposal; not implemented)

- Use a separate, small, unowned, non-activating top-level window behind a platform adapter; keep shared session state and stored opacity/size/color/position independent from Win32 flags. Open both the active overlay and Settings temporary preview unowned (`Show()`, zero `Window.Owner` / `GWLP_HWNDPARENT` link) so clicking or dragging above third-party apps never activates, restores, or raises `MainWindow` in the Z-order, while explicitly closing open unowned overlays on `MainWindow.Closing` (when not cancelled), reference window `Closed`, and application shutdown so no dangling overlay keeps the process alive. The window must be sized cleanly to the scaled icon bounds (`56×56` logical base at `100%`, scaling proportionally `42×42`–`84×84` across `75–150%`), use the supplied DeskMate mark (`White` light `#FAFBFD` tile + `DeskMateIconBlack.svg` mark by default, or `Black` `#1B1E24` tile + `DeskMateIconWhite.svg` mark), appear only in `Active` (or temporarily during Settings customization), and default to the top-right below the selected window/display's caption controls. The user can drag it anywhere within the display's usable area using native OS-composited `BeginMoveDrag` over a consistently hit-testable tile (`IsHitTestVisible="False"` on decorative inner vector/status children, `Cursor="SizeAll"`) without mid-drag `PositionChanged` mutations or per-pixel state writes; clamp once on release and on size updates into the target screen's `WorkingArea` (multi-monitor aware via `ScreenFromWindow`/`ScreenFromPoint`) using the scaled dimensions, and persist deduplicated preferences/coordinates in `MockUiStateStore` across active sessions and Settings previews. Keep accessible active-state text in the main DeskMate window/tray because the draggable indicator is not an adequate keyboard/screen-reader status surface by itself.
- Candidate Windows styles are `WS_EX_TOPMOST`, `WS_EX_LAYERED`, and `WS_EX_NOACTIVATE`, with pointer capture confined to the icon bounds. Do not apply `WS_EX_TRANSPARENT` to the whole icon window: that would prevent the requested drag interaction. Keep the window exactly icon-sized so the rest of the screen passes input to the underlying app; confirm dragging does not activate DeskMate or impair other controls. Microsoft documents a topmost window as above non-topmost windows, not as an unconditional overlay above every possible app/surface. Treat compatibility detection as best-effort until verified on supported Windows builds; never represent an overlay as proof that a host app permits sharing. Never bypass host-app restrictions, secure desktops, exam/banking protections, or protected content. If the icon cannot be displayed or verified, keep the session active when its capture/provider path remains active and show the specified non-modal notice inside DeskMate without stealing focus or placing a popup over the host. If DeskMate is hidden, retain status in the tray and show the notice when reopened. [Microsoft window features](https://learn.microsoft.com/en-us/windows/win32/winmsg/window-features), [Microsoft extended window styles](https://learn.microsoft.com/en-us/windows/win32/winmsg/extended-window-styles)
- Put floating-icon preferences in Settings → **Session icon** (symmetric with **Set up API key** on Row 3, separate from Appearance), opening `SessionIconSettingsDialog` with **Opacity** (`10–100%`, default `100%`, 10% floor stop), **Size** (`75–150%`, default `100%`), and **Icon color** (`White` default / `Black` segmented toggle). While no session is active, adjusting any setting inside the modal temporarily shows the unowned, non-activating floating desktop overlay preview (`ShowActivated=false`, no taskbar entry, no focus steal, and no session/capture start) at the saved/default top-right position reflecting every live change, pausing auto-hide while the preview or slider is dragged and closing it shortly after adjustment settles or immediately when the modal closes. During Active, update the existing active overlay continuously without spawning a second window. Never permit opacity below 10%. Position, opacity, size, and color are local preferences and must not be included in provider-bound content.
- The overlay is local status UI and must not enter provider-bound frames. `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` is a possible Windows capture aid for the overlay's own top-level window, but Microsoft's documentation limits it to a specific set of OS capture APIs when DWM composes the desktop and explicitly says it is not a security guarantee. It is supported from Windows 10 version 2004; previous versions behave as `WDA_MONITOR`. Verify actual selected-window and full-screen frame output on every supported Windows release/architecture. If the overlay cannot reliably be omitted, settle and disclose the behavior before enabling capture; do not imply the API guarantees privacy. [Microsoft SetWindowDisplayAffinity](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity)
- Keep the overlay compact (`56×56` logical base at `100%`, scaling cleanly across `75–150%`; at most 2–3% of usable display area), adapt its safe inset for DPI and caption controls, and keep it fully inside the usable display area on every size change. Its default avoids caption controls; users may move it if it obstructs another app. Ubuntu Wayland/X11 equivalents and compositor behavior remain unselected; do not assume a global topmost window is portable.

## Technology choices and alternatives

The stack rows marked owner-locked reflect the owner's decision of 2026-11-30. Other rows retain alternatives for implementation choices that have not been locked.

| Concern | Current choice / status | Other viable options | Why this fits DeskMate / trade-off |
|---|---|---|---|
| UI framework | **Owner-locked:** C#/.NET 10 LTS + Avalonia 12.2 core (2026-11-30) | Flutter contingency only; other frameworks are not selected | Avalonia core is MIT, provides one shared UI, and has a built-in tray control; C# also lets the shared application and Windows adapters use one language. Its Linux native Wayland backend is early-stage, and its current matrix does not list Windows 10 ARM64. Flutter's framework is BSD-3-Clause and its current support matrix includes Windows and Ubuntu x64/ARM64, but Linux builds depend on GTK system libraries and tray support comes through a separately audited plugin/native bridge. WinUI is Windows-only; Electron adds Chromium/Node size and a broad renderer boundary; Tauri adds Rust/web bridge complexity; Qt has configurable LGPL/GPL/commercial obligations. Do not reconsider the locked framework unless required native validation fails; record the failure and obtain an owner decision before any framework switch. [Avalonia license](https://github.com/AvaloniaUI/Avalonia/blob/main/licence.md), [Avalonia platforms](https://docs.avaloniaui.net/docs/supported-platforms), [Avalonia tray](https://docs.avaloniaui.net/controls/navigation/trayicon/), [Flutter license](https://github.com/flutter/website/blob/main/sites/docs/src/content/resources/faq.md), [Flutter platforms](https://docs.flutter.dev/reference/supported-platforms), [Flutter Linux dependencies](https://docs.flutter.dev/platform-integration/linux/building), [Flutter desktop support](https://docs.flutter.dev/platform-integration/desktop), [Qt licensing](https://doc.qt.io/qt-6/licensing.html) |
| UI controls and tooling | Avalonia core controls only; free/open-source IDE and CLI tools | Avalonia paid tooling or controls; other component libraries | Do not make paid design tooling or commercial controls a build/runtime dependency. In particular, separately audit components with their own terms rather than assuming every Avalonia-associated package shares the core MIT license. |
| Application/runtime | **Owner-locked:** C#/.NET 10 LTS with supported Microsoft runtime distribution | Self-contained apphost or framework-dependent runtime | .NET 10 is LTS through 2028-11-14 per current support policy. Windows runtime redistribution has Microsoft license terms and third-party notices; pick one deployment mode and package the matching notices. [Support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core), [.NET license information](https://github.com/dotnet/core/blob/main/license-information.md) |
| Architecture | **Owner-locked:** modular monolith with ports/adapters and reviewed source-level provider plug-ins | Microservices, user-installable runtime plug-in host | One process is easier to install, secure, debug, and operate for a single-user desktop MVP. Microservices add network/process/credential boundaries with no current product benefit. A runtime plug-in host expands attack surface and is explicitly outside MVP scope. |
| Provider connection | Owner-locked built-in .NET HttpClient and ClientWebSocket through reviewed provider adapters | DeskMate cloud relay or local loopback service | Direct avoids storing users' screen/audio or keys on a DeskMate server and reduces latency/operational cost. Its unavoidable cost is that the local app must access the user's provider credential. A relay is only worthwhile with a separately approved hosted product and threat model. |
| Gemini Live credential | OS vault + evaluate ephemeral token flow | Direct long-lived API key on WebSocket | Ephemeral token can reduce exposure in a real-time session, but is currently Preview and still requires a locally held long-lived key for issuance. Keep model and expiration constraints in the provider adapter. |
| Credential persistence | Owner-locked Windows Credential Manager and Linux Secret Service behind the `CredentialStore` interface | User-scoped DPAPI-encrypted file; cross-platform keyring library | Credential Manager is OS-native and avoids designing custom crypto. DPAPI is a reasonable Windows fallback but creates encrypted-file lifecycle/backup issues. A cross-platform keyring wrapper simplifies call sites but still needs per-OS backend validation and can fail when Linux Secret Service is unavailable. Never invent a home-grown encryption key. |
| Preferences/history | Owner-locked SQLite via Microsoft.Data.Sqlite for non-secret settings, consent/disclosure receipts, and 90-day History metadata | QSettings/INI for preferences plus JSON/SQLite for history | SQLite gives transactional sync for shared defaults and structured history with local, serverless deployment. QSettings is simpler for a few preferences but a second history store creates two sources of truth. Keep secrets out of either. |
| Windows capture | Windows.Graphics.Capture system picker | Desktop Duplication API; legacy GDI/BitBlt | The system picker and visible system border match the explicit-selection/privacy requirement. Lower-level/legacy capture can fit specialized performance needs but creates more source enumeration/consent work; no capture bypass is acceptable. |
| Global shortcut | `RegisterHotKey` via Windows adapter | Focused-window shortcut; low-level keyboard hook | RegisterHotKey is system-managed and reports conflicts. A focused-window shortcut is insufficient while DeskMate is hidden. A low-level hook sees unrelated key input and is not appropriate for this product. |
| Windows native interop | WinRT/Win32 calls generated with `CsWin32`/`CsWinRT` where applicable, isolated in `DeskMate.Platform.Windows` | Handwritten interop or another binding generator | Binding smoke checks for `RegisterHotKey`, `WS_EX_NOACTIVATE`, and `SetWindowDisplayAffinity` passed on the Windows x64 host. Capture, audio, tray, and ARM64 device behavior still requires implementation validation. |
| Packaging executable | Compare .NET self-contained single-file and framework-dependent publishing; select after a signed installer spike | MSIX, conventional per-user installer, framework-dependent install | .NET publishing avoids a Python bundling toolchain but does not eliminate runtime/notice or native dependency work. Compare startup, size, architecture correctness, update/uninstall behavior, and reproducibility on native x64 and ARM64 hosts. |
| Installer | Compare per-user conventional installer (e.g. Inno Setup or WiX) with MSIX | Store/MSIX package | A conventional installer makes the current user-selected destination and manual update flow straightforward, but needs careful signed installer/upgrade/uninstall logic. MSIX offers package integrity and managed install/uninstall, but uses a protected package location and per-app data behavior; validate it against the custom path and native integration requirements. Do not choose until a Windows package spike. [MSIX container model](https://learn.microsoft.com/en-us/windows/msix/msix-containerization-overview) |
| Update delivery | User-triggered check, signed installer, explicit install | Managed MSIX/App Installer channel | Manual updates match owner direction. A check may fetch version metadata only; downloading or launching needs explicit user confirmation and signature verification. No silent updater or remote model catalog in MVP. |

The owner selected Windows 11 build 26100+ (24H2 technical floor) for x86_64 and ARM64, across Home, Pro, Education, and Enterprise, provided the installed Windows release/edition is actively serviced by Microsoft. Avalonia's current platform matrix lists Windows 11 24H2 x64/ARM64 as Tier 1. Keep native ARM64 device validation, tray, picker/window integration, packaging, accessibility, and each dependency as release gates. Microsoft servicing is an additional requirement: Windows 11 24H2 Home/Pro stopped receiving updates on 2026-10-13, while Education/Enterprise servicing continues to 2027-10-12. The OS build floor alone must never be presented as proof that an installation remains serviced. Ubuntu Wayland currently uses XWayland by default; native Wayland is documented as early-stage and needs a separate validation gate. Retain Flutter only as a contingency if required native Windows or Ubuntu/Wayland acceptance validation fails; do not maintain two application UIs. [Avalonia supported platforms](https://docs.avaloniaui.net/docs/supported-platforms), [Avalonia Linux guide](https://docs.avaloniaui.net/docs/platform-specific-guides/linux), [Windows 11 24H2 servicing](https://learn.microsoft.com/en-us/windows/release-health/status-windows-11-24H2), [Windows 11 lifecycle](https://learn.microsoft.com/en-US/lifecycle/products/windows-11-home-and-pro)

### Verification and recovery plan (for implementation phases)

This is the planned evidence strategy, not a claim that tests or native builds exist. Keep verification local and use fictional fixtures; never use real API keys, real session history, or capture data in automated tests.

| Layer | What to verify | Safe approach |
|---|---|---|
| Unit | Session-state transitions; shortcut recording accepts Ctrl+Alt+one key and cancels on a fourth key; duplicate/conflicting shortcuts do not replace the prior binding; key validation rejects malformed input; retention removes records older than 90 days | Pure domain/application tests with deterministic clocks, fake key validators, fake hotkey registration, and redacted synthetic values |
| Adapter | Credential-store read/write/replace/remove behavior; provider authentication errors; SQLite migrations/transactions/purge; session cancellation closes capture/audio/socket; tray open/settings/exit behavior | Fakes for most cases; isolated native adapter tests with disposable test credentials only where the OS API requires them |
| UI | Setup gating; masked API entry; Settings/Model and Capture defaults stay synchronized; Home links reach the right pages; active/connecting/interrupted/empty/populated states are truthful | UI tests use mock services and fictional data; no provider, screen, audio, or hotkey service during Phases 1–3 |
| Native acceptance | Separate x86_64 and ARM64 install/upgrade/uninstall; single-instance behavior; picker/HWND handoff; visible capture border; tray residency/explicit exit; hotkey conflict; Credential Manager; update signature/architecture checks | Test on native Windows hardware/builds and record OS, .NET/Avalonia, package, device, and artifact evidence per architecture |

#### Failure and safe-recovery behavior

Every failure should end in a visible safe state, a short user-facing explanation, and a non-sensitive diagnostic code. Do not retry indefinitely or resume sending media without user intent.

| Failure | Required response |
|---|---|
| Preflight missing model/credential or capture unsupported | Stay Idle before opening a picker; show a specific Model, setup, or platform-support recovery route; do not create a History session |
| Window picker or programmatic screen access cancelled/denied; Main target unavailable | For a new session, return to Idle; during source recovery, return to Interrupted and preserve its History record and paused timer. Send no media/provider content; retain the saved source preference. Treat cancellation as cancellation, not a fabricated permission failure. Full Screen always targets Main automatically; do not offer another display |
| Optional microphone permission denied | Do not switch modalities silently. Offer OS Privacy Settings; continue screen-only only if supported and the user explicitly selects that option, then refresh the provider disclosure; otherwise return to Idle |
| Provider connection fails before first Active | Cancel partial work, close transport, release the selected source, and show a safe diagnostic and Retry/Cancel; do not start the timer or create a History session. If a resume attempt fails, return to Interrupted and preserve the existing record and paused timer |
| Provider disconnect after Active | Stop capture/audio producers, clear queued frames, close transport/resources, pause active-time, hide overlay, and retain the logical session as Interrupted. No automatic reconnect; offer explicit Retry & Resume or Stop |
| Capture target closes or frame acquisition ends | Treat `GraphicsCaptureItem.Closed` or equivalent adapter failure as source loss; stop media/transport, clear queues, pause timer, hide overlay, and retain Interrupted. Offer Choose Source or Stop; if source selection is cancelled, remain Interrupted. Refresh the non-modal per-session summary and reconfirm after a source/modality change; show the full popup only for a new or materially changed provider/model policy context |
| Shortcut already registered elsewhere | Keep the previous shortcut active; reject the candidate and show a conflict message; do not fall back to a keyboard hook |
| SQLite migration/lock/purge error | Do not corrupt/partially overwrite preferences; show History/storage status; preserve the database for recovery and avoid silently disabling the 90-day retention promise |
| Tray unavailable or shell restart | Keep the window accessible; do not silently exit or stop an Active session because the shell restarted. Restore/recreate the tray icon when available; user Stop/Exit remains explicit |
| Update signature, publisher, or architecture mismatch | Refuse installation; leave the current installed build intact; show a safe diagnostic code |
| Unexpected app shutdown | OS releases process-owned capture/audio/socket handles; finalize/mark any persisted Active record as interrupted where possible. Next startup starts Idle, checks single-instance state, and never resumes media |

#### Phase 3 safe session error catalog

The shared UI and application layer use provider-neutral codes and copy. Adapters translate provider/OS-specific causes into these codes; never put exception text, credentials, raw screen contents, prompts, responses, or media in an error or diagnostic. The Phase 3 coordinator is UI-only and emits these mock outcomes without contacting a provider or the operating system.

| Safe code | Cause | User-facing message | Recovery action |
|---|---|---|---|
| `SESSION_MODEL_REQUIRED` | No supported default model was selected. | “Choose a model before starting a session.” | Open Model. |
| `SESSION_CREDENTIAL_REQUIRED` | No stored credential is available for the selected provider. | “Set up a provider key before starting.” | Stay Idle; open **Set up API key** before source selection. |
| `SESSION_SOURCE_UNAVAILABLE` | Source creation failed, the target disappeared, or the primary display cannot be targeted. | “Screen access isn’t available. No session was started.” | For a new session, retry or return to source selection; during recovery, stay Interrupted and offer Choose Source. Full Screen remains Main-only. |
| `SESSION_PERMISSION_DENIED` | The user cancelled or denied source/OS access. | “Access wasn’t granted. No session was started.” | Keep capture off; retry or return to source selection. During recovery, preserve the logical session and paused timer. |
| `SESSION_CONNECT_FAILED` | Provider connection failed before Active. | “DeskMate couldn’t connect. No session was started and nothing was shared.” | Close partial work, release the selected source, and offer Retry / Cancel · Home. Failed resume remains Interrupted. |
| `SESSION_PROVIDER_DISCONNECTED` | Provider disconnected after Active. | “Connection interrupted. Your session is paused.” | Stop media, clear queues, close the transport, pause active time, hide the overlay, then offer Retry & Resume / Stop Session. |
| `SESSION_CAPTURE_SOURCE_LOST` | The selected window closed or capture ended. | “Capture stopped because the selected source is unavailable. Your session is paused.” | Stop media and pause active time; offer Choose Source / Stop Session. A changed source requires updated summary and confirmation. |
| `SESSION_RECOVERY_CANCELLED` | The user cancelled retry or source reselection during recovery. | “Recovery was cancelled. Your session is still paused.” | Preserve the logical session and timer; remain Interrupted and wait for a new explicit action. |

These cases need phase-specific acceptance criteria before their adapters are implemented. The initial failure matrix is intentionally conservative; any changed recovery behavior must be documented and reviewed before implementation.

## Deployment and operational model

- **Install:** per-user install by default at `%LocalAppData%\Programs\DeskMate`; no administrator elevation by default. Keep mutable state outside the executable directory, under per-user local app data. Installation and runtime data are separate.
- **Build:** produce separate native x86_64 and ARM64 artifacts unless a verified package bundle safely selects the correct architecture. Record .NET SDK/runtime, Avalonia, provider packages, native dependencies, compiler, and build tool versions for every artifact.
- **Update:** manual check from About; show version, release notes, signature status, and architecture match; ask before download/install; close/stop active session safely. Never auto-download or execute an update. Owner URLs remain placeholders until launch.
- **Startup:** no Windows service or start-on-login feature in the MVP. Keep a normal per-user desktop process resident only after the user opens DeskMate and selects Hide to tray. App-generated toast notifications and notification preferences are also out of the MVP; the Windows notification-area tray icon remains in scope.
- **Provider catalog:** ship a developer-maintained catalog with each app version initially. Do not fetch executable model/provider instructions from an unsigned remote config. App updates are the reviewed catalog update mechanism.
- **Diagnostics:** local, redacted operational logs only. No remote telemetry, screen recording, session content, or crash upload by default.
- **Licensing:** before any public release or redistribution, review Avalonia/.NET runtime terms, fonts, provider packages, capture/installer dependencies, and all notices. Generate an artifact-derived SBOM and third-party notices. No such review is claimed here.

## Decisions to close before implementation

| Decision | Current recommendation | When needed |
|---|---|---|
| Native ARM64 and subsystem validation | The owner-selected 26100+ floor and Phase 1 Avalonia packages are recorded; verify native ARM64 hardware and each capture, tray, shortcut, audio, credential, packaging, and overlay path before release | Windows implementation / release |
| Avalonia controls/presentation approach | Use core Avalonia controls and a shared UI; test the supplied SVG-based screens for accessibility, scaling, and alignment | Phase 1 |
| Gemini direct key vs ephemeral token | Test current ephemeral token support, noting Preview; otherwise disclose local-key risk | Phase 5 provider integration |
| Credential-vault adapter validation | Windows Credential Manager and Linux Secret Service are the owner-locked backends; validate bindings, failures, and recovery on their target platforms | Phase 4 / Linux phase |
| Provider key validation request per provider | Minimal allowlisted auth check, no content session; record each adapter contract and any charge risk | Phase 4; at least one provider must be cleared before installer implementation |
| Initial provider catalog and plug-in contract | Clear at least one provider for setup key validation; separately review session-capable provider/model plug-ins for the exact adult BYOK use, completing `API.md` per provider and keeping unsupported entries unavailable | Before Phase 4 validation / Phase 5 sessions |
| Catalog packaging/update policy | Bundle reviewed non-executable metadata with each app release; update by reviewed/manual app update, not unsigned remote configuration | Before Phase 5 |
| Dependency approval record | Maintain exact version, license/SPDX, transitive/native assets, architecture support, and notices for every runtime dependency | Before each new dependency and before release |
| Compliance evidence owner and cadence | Name who rechecks provider terms/privacy and when; no automatic compliance claim | Before first provider release |
| SQLite schema and log allowlist | Use proposal in this document; review before migrations | Phase 5 |
| History display/storage of captured application identity | Default proposal: persist capture kind only, not title/application name; confirm before implementation because the populated sample shows an application name | Before Phase 2 UI lock / Phase 5 persistence |
| Installer and .NET publish mode | Native spike comparing self-contained vs framework-dependent publish with per-user installer/MSIX | Before Phase 4/packaging |
| Permission and active-sharing copy; provider data-handling disclosures | Write per provider/platform; never promise provider retention | Phase 3–5 |
| Credential cleanup on uninstall | Decide how uninstall handles provider credentials stored in the OS vault | Before Phase 4 packaging |

Do not silently resolve these. Record owner decisions in `DeskMate_Context.md` and update the affected adapter contract, UI/copy, and tests before implementation.

## CPU architecture targets and validation

- Windows target (owner-confirmed 2026-11-29): build and validate native **x86_64 (Intel/AMD 64-bit)** and **ARM64/AArch64** only. Legacy 32-bit x86 Windows is out of scope. Do not use one architecture's binaries for the other; build/test/package each target separately unless a verified universal artifact is available.
- Planned Ubuntu target remains x86_64 and ARM64/AArch64; its implementation is deferred until Linux phases.
- Phase 0 closed after Windows x64 template build/publish, a `win-arm64` cross-publish, host Win32 binding checks, Windows 11 build-floor selection, and approval/pinning of the Phase 1 Avalonia package set. Cross-publishing does not substitute for native ARM64 hardware/device validation. Before Windows integrations or release, validate capture, hotkeys, credentials, tray, audio, overlay, packaging, and each native dependency on both architectures. Before Linux implementation, verify Ubuntu dependencies and the Wayland/X11 matrix separately. Record each gap and fallback build-from-source cost here.
- Required validation matrix before claiming support: Windows x86_64, Windows ARM64, Ubuntu x86_64 on Wayland and X11, and Ubuntu ARM64 on Wayland and X11. Record hardware/VM, OS build, runtime/dependency versions, smoke-test evidence, and installer/package artifact for each cell. Emulation alone does not establish native support.
- Owner decision (2026-11-30): Windows 11 build 26100+ is the technical minimum for x86_64 and ARM64 across Home, Pro, Education, and Enterprise; any supported installation must also be on an actively serviced Windows release/edition. Avalonia lists 24H2 x64/ARM64 as Tier 1. Since Home/Pro 24H2 servicing ended 2026-10-13, an actively serviced Home/Pro machine must use a later Windows release. Keep OS servicing checks current at release time. Native `win-arm64` device validation remains outstanding despite successful cross-publish.
- Avalonia documents Ubuntu x64/ARM64 support, but its Linux guide says the default is X11 and Wayland is run through XWayland; native Wayland support is early-stage and may have gaps. The owner's Wayland/X11 feature-parity requirement therefore remains a Linux release gate.
- .NET 10 is an LTS release with end of support on 2028-11-14 according to the support policy reviewed on 2026-11-29. Plan an upgrade before end of support and re-review runtime distribution terms each release.
- Official references: [Avalonia supported platforms](https://docs.avaloniaui.net/docs/supported-platforms), [Avalonia Linux guide](https://docs.avaloniaui.net/docs/platform-specific-guides/linux), [Avalonia TrayIcon](https://docs.avaloniaui.net/controls/navigation/trayicon/), [Avalonia MIT license](https://github.com/AvaloniaUI/Avalonia/blob/main/licence.md), [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core), [.NET 10 downloads](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), [.NET license information](https://github.com/dotnet/core/blob/main/license-information.md), [.NET runtime third-party notices](https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT), [XDG ScreenCast portal](https://flatpak.github.io/xdg-desktop-portal/docs/doc-org.freedesktop.impl.portal.ScreenCast.html), [XDG portal requests](https://flatpak.github.io/xdg-desktop-portal/docs/requests.html).

### Native Windows verification (2026-11-30)

The verification ran on the current Windows development machine. The commands initially failed when invoked as `dotnet` because the executable directory is not on `PATH`; rerunning them through `C:\Program Files\dotnet\dotnet.exe` succeeded.

| Check | Verified output |
|---|---|
| `systeminfo` OS name | `Microsoft Windows 11 Home Single Language` |
| `systeminfo` OS version | `10.0.26300 N/A Build 26300` |
| `systeminfo` system type | `x64-based PC` |
| .NET SDK | `10.0.404` (commit `2ab2854867`); MSBuild `18.9.15+2ab285486` |
| .NET host/runtime | Host `10.0.15`, x64; installed `Microsoft.NETCore.App`, `Microsoft.AspNetCore.App`, and `Microsoft.WindowsDesktop.App` runtimes are each `10.0.15` |
| .NET environment | OS version `10.0.26300`, RID `win-x64`, SDK base path `C:\Program Files\dotnet\sdk\10.0.404\` |
| Avalonia templates | `Avalonia.Templates` `12.2.0`; `dotnet new list avalonia` lists the Avalonia .NET App, MVVM, and cross-platform templates |
| Template framework behavior | `avalonia.app` offers `net10.0` and `net11.0`, defaults to `net11.0`, and exposes `--avalonia-version` with default `12.2.0`; explicitly pass `-f net10.0` for the owner-locked .NET 10 target |
| Temporary project package references | `Avalonia` `12.2.0`; `Avalonia.Desktop` `12.2.0`; `Avalonia.Themes.Fluent2` `12.2.0`; `Avalonia.Fonts.Inter` `12.2.0`; `AvaloniaUI.DiagnosticsSupport` `2.2.3` (the generated conditions make it effective only for Debug) |
| Release build | `dotnet build -c Release` succeeded: 0 warnings, 0 errors; 12.01 seconds |
| Framework-dependent publish | `dotnet publish -c Release -r win-x64 --self-contained false` succeeded; output: `%TEMP%\DeskMateSpike\bin\Release\net10.0\win-x64\publish\` |
| ARM64 cross-publish | `dotnet publish -c Release -r win-arm64 --self-contained false` succeeded; cross-publish only, not a native ARM64 device test |
| Win32 binding smoke check | On the Windows x64 host with .NET `10.0.404` + Avalonia `12.2.0`: `RegisterHotKey` -> `True`; `WS_EX_NOACTIVATE` binding present; `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` -> `True`; summary `Hotkey:True | Affinity:True` |

The original template spike was generated outside the repository at `%TEMP%\DeskMateSpike`; it did not add production integrations. Its observed package list was evidence only. The owner subsequently approved and Phase 1 pins `Avalonia`, `Avalonia.Desktop`, and `Avalonia.Themes.Fluent2` `12.2.0`, plus Debug-only `AvaloniaUI.DiagnosticsSupport` `2.2.3`, all MIT-licensed. DeskMate uses the supplied local Inter TTF files (SIL OFL-1.1), not `Avalonia.Fonts.Inter`. The repository app explicitly targets `net10.0` and reads version metadata from root `VERSION`; SDK `10.0.404` is pinned in `global.json`. The Win32 calls succeeding does not prove overlay capture exclusion in every capture path or provide a security guarantee. The ARM64 publish proves cross-compilation only; native ARM64 device behavior remains unverified.

## Source layout (Phase 1 scaffold)

The Phase 1 solution contains only the approved UI foundation projects. Provider, storage, and platform adapter projects remain planned and are not wired.

```text
deskmate/
├── README.md, AGENTS.md, *.md          # required project guides stay at root
├── .gitignore                          # .NET, local IDE/Windows, and database exclusions
├── global.json                         # pins SDK 10.0.404; selects MTP for dotnet test
├── Directory.Build.props               # net10.0, nullable, implicit usings, VERSION metadata
├── Directory.Packages.props            # centrally pins approved Avalonia packages
├── DeskMate.sln                        # Phase 1 UI-shell solution
├── src/
│   ├── DeskMate.App/                    # Avalonia shell; Inter, brand SVGs, shared styles/icons, UX policies & views
│   │   ├── Capture/WindowsWindowPickerService.cs # Win32 EnumWindows + PrintWindow + HICON + HWND/PID integrity & scope-guard adapter
│   │   ├── DesktopUxPolicies.cs         # Shortcut routing, layered Escape, exit guard, and single-modal gate
│   │   ├── Hotkeys/WindowsGlobalHotkeyService.cs # Win32 RegisterHotKey + WndProc hook adapter
│   │   ├── Styles/Controls.axaml        # Reusable control, cursor, ToolTip, and sleek ScrollBar styles
│   │   ├── Styles/Icons.axaml           # static 24px shell Geometry resources
│   │   └── Assets/Icons/LUCIDE-LICENSE.txt # Lucide ISC + Feather-derived MIT notices
│   │   ├── packages.Debug.lock.json     # Debug graph; includes diagnostics tooling
│   │   └── packages.Release.lock.json   # Release graph; excludes diagnostics tooling
│   ├── DeskMate.Domain/                 # platform-independent domain contracts, CaptureScopeLock, settings, catalog, manifests & session events
│   │   └── packages.lock.json
│   └── DeskMate.Application/            # OS-agnostic workflows, Capture/ (ICaptureScopeGuard, picker contracts), Catalog/, Providers/, Updates/, Hotkeys/, persistence
│       └── packages.lock.json
├── tests/
│   └── DeskMate.UnitTests/              # xUnit v3 test project; version-source check
├── scripts/                            # planned; not scaffolded
├── packaging/windows/                  # planned; not scaffolded
├── docs/decisions/                     # optional future ADRs; not scaffolded
├── RESOURCES/                          # source designs, references, and supplied assets
└── live_desktop.py                     # legacy prototype; not the supported entry point
```

Phase 1 bundles the supplied black/white DeskMate app marks and exact taskbar SVG as Avalonia resources under `Assets/Brand/`; this embeds the original source files without raster conversion or an SVG/icon NuGet package. Shell outline icons are static 24px Geometry resources adapted from Lucide v1.81.0 and use 2px round strokes. Their ISC and Feather-derived MIT notices ship as `Assets/Icons/LUCIDE-LICENSE.txt`, copied to build and publish output. These resources are architecture-neutral; no native/transitive components were added. Complete the asset/license review before distribution.

Generate NuGet lock files beside each .NET project. The App uses separate Debug and Release lock files because diagnostics tooling is an approved Debug-only dependency; other projects use `packages.lock.json`. Do not check in one invented root-level lock file.

The dependency direction should stay inward: UI and adapters depend on application contracts; domain rules remain independent. The bootstrap module wires concrete adapters together.

```mermaid
flowchart TD
    UI[Avalonia UI] --> APP[Application workflows]
    APP --> DOMAIN[Domain rules and types]
    APP --> PORTS[Protocols and ports]
    PROVIDERS[Provider adapters] --> PORTS
    PLATFORM[Windows / future Linux adapters] --> PORTS
    STORAGE[Storage adapters] --> PORTS
    BOOT[Bootstrap / composition root] --> UI
    BOOT --> APP
    BOOT --> PROVIDERS
    BOOT --> PLATFORM
    BOOT --> STORAGE
```

### Placement and dependency rules

- `DeskMate.Domain/` contains provider-neutral session, model, settings, and history types/rules. It must not import Avalonia, provider packages, or operating-system APIs.
- `DeskMate.Application/` coordinates user workflows through interfaces. It does not implement native capture, tray, keyboard hooks, persistence, or network clients.
- `DeskMate.Providers/` owns provider protocol/client usage and model-specific request/response mapping. Prefer built-in .NET networking and keep the catalog developer-maintained and provider-neutral at its boundary.
- `DeskMate.Platform.Windows/` and future `DeskMate.Platform.Linux/` own native integrations. UI and shared workflows call them through interfaces.
- `DeskMate.Storage/` owns repositories, migrations, and retention mechanics. Credentials use the platform secure-store adapter, not SQLite, plain settings, environment files, logs, or sample data.
- `DeskMate.App/` owns the Avalonia app shell, pages, components, and presentation state. It calls application workflows and never reaches directly into a provider package or OS API.
- Put runtime assets in `src/deskmate/assets/` only after selecting the exact files to package. `RESOURCES/` remains the source/reference collection and is not automatically copied wholesale into the application.
- Keep automated checks partitioned by layer; provider/device tests should use fakes by default and must not require live credentials or capture real user screens.
- Keep the required product and workflow Markdown files at the repository root. Add a focused `docs/decisions/` record only when a consequential decision is not already captured in the canonical documents.
- Add package folders only when implementation needs them; avoid empty placeholder packages and broad catch-all modules.

The logical boundaries remain owner-locked. The current scaffold has `DeskMate.App`, `DeskMate.Domain`, `DeskMate.Application`, and `DeskMate.UnitTests` with the approved xUnit v3 test stack. It has no providers, persistence, platform adapters, installer, tray, or native integrations. Do not move `live_desktop.py` or reorganize supplied assets as part of Phase 1; decide prototype disposition only after its reuse audit.

## Portability rules

- Shared UI, session state, provider-neutral behavior, and settings rules cannot import OS-specific APIs.
- All OS integrations must use replaceable platform adapters.
- Use user-level portable data/config locations; keep secrets in OS-specific secure credential backends.
- Keep provider model IDs/configuration in a model registry; do not spread provider strings through UI code.
- Preserve mock adapters for UI work and manual troubleshooting.

## Windows portability checklist

Maintain this checklist throughout Phases 1–6. Every Windows-only import, OS API, or package must have a record below and an explicit adapter boundary. Update it in the same change that introduces or changes Windows-specific behavior.

| Area | Portability rule / review question | Current prototype evidence / Windows dependency | Adapter boundary for implementation | Ubuntu equivalent or open risk |
|---|---|---|---|---|
| UI/window | Keep UI shared; avoid Win32 assumptions | No UI toolkit/import or app shell in the prototype | Owner-locked shared Avalonia 12.2 core UI (`WindowDecorations="BorderOnly"`, `ExtendClientAreaToDecorationsHint="True"`, `ExtendClientAreaTitleBarHeightHint="0"`, `TransparencyLevelHint="None"`, and solid `WindowBackgroundBrush`); Windows Win32 composition configured cleanly in [`Program.CreateWin32PlatformOptions`](src/DeskMate.App/Program.cs) (`WinUIComposition -> DirectComposition -> RedirectionSurface`, excluding `LowLatencyDxgiSwapChain` flip-discard, plus `DESKMATE_RENDER_MODE=wgl\|software` fallback), [`NativeWindowsChrome`](src/DeskMate.App/NativeWindowsChrome.cs) (guarded by `OperatingSystem.IsWindows()`, `Win32Properties.AddWindowStylesCallback` setting `WS_CAPTION \| WS_MINIMIZEBOX` without `WS_SYSMENU` plus `dwmapi.dll` `DwmSetWindowAttribute` for `DWMWA_USE_IMMERSIVE_DARK_MODE`, `DWMWCP_ROUND`, and theme-synced `DWMWA_BORDER_COLOR` on open and theme changes. Unsupported attributes are ignored. Windows 11 also uses a scoped `WM_NCCALCSIZE` hook for the restored client and `GetDpiForWindow` / `SetWindowPos` to preserve the requested initial size before showing.) isolates native frame behavior from shared code, and [`ResponsiveWindowSizing`](src/DeskMate.App/ResponsiveWindowSizing.cs) (`OperatingSystem.IsWindows()` `user32.dll` `GetForegroundWindow` / `GetWindowRect` / `GetCursorPos` -> `Screens.ScreenFromPoint`) centers standalone background popups on the active monitor | Shared Avalonia UI with compositor-owned window chrome. Validate Wayland/X11 frame and resize affordances plus custom-header drag and accessibility. |
| Windows native interop | Keep WinRT/Win32 calls inside the Windows platform boundary | No production interop in the prototype | `CsWin32`/`CsWinRT` generated interop for capture, global shortcut, audio devices, and the non-activating overlay; validate exact versions and architecture support | Implement separate Linux adapters behind shared contracts; do not reuse Windows APIs |
| Active-session status overlay | Keep status lifecycle/opacity/size/color/position platform-neutral; never let a floating window become the only accessible status surface; respect host apps that suppress overlays | No overlay implementation in the prototype | [`SessionOverlayWindow`](src/DeskMate.App/Views/Overlay/SessionOverlayWindow.axaml.cs) (`ShowActivated="False"`, `ShowInTaskbar="False"`, unowned floating window, plus Win32 `WS_EX_TOOLWINDOW` / clear `WS_EX_APPWINDOW` + `SetWindowPos(SWP_FRAMECHANGED)` on `user32.dll` via [`WindowsWindowPickerService.HideFromAltTabAndTaskView`](src/DeskMate.App/Capture/WindowsWindowPickerService.cs) so Alt+Tab and Task View never list it); best-effort host-app compatibility and `WDA_EXCLUDEFROMCAPTURE` frame exclusion still require live verification | Wayland compositor rules may limit global overlays; X11 behavior varies by window manager; retain an in-app/tray fallback |
| File/config paths | Use per-user portable paths | No settings/config path layer; provider credential read from process environment | Settings service and platform path helper; credential access separated | XDG user directories; Secret Service/keyring adapter to validate |
| Screen/window capture | Source selection and consent stay behind an adapter | [`IWindowPickerService`](./src/DeskMate.Application/Capture/IWindowPickerService.cs) + [`ICaptureScopeGuard`](./src/DeskMate.Application/Capture/ICaptureScopeGuard.cs) / [`CaptureScopeGuard`](./src/DeskMate.Application/Capture/CaptureScopeGuard.cs) + [`MockWindowPickerService`](./src/DeskMate.Application/Capture/MockWindowPickerService.cs) (`CaptureScopeLock` / `CaptureScopeViolationException`); live video frame streaming remains gated behind UI lock | [`WindowsWindowPickerService`](./src/DeskMate.App/Capture/WindowsWindowPickerService.cs) (`user32.dll` `EnumWindows`, `GetForegroundWindow`, `GetAncestor(GA_ROOT)`, `IsWindow`, `IsWindowVisible`, `IsIconic`, `ShowWindow(SW_RESTORE)`, `SetForegroundWindow`, `GetWindowTextW`, `GetClassNameW`, `GetWindowThreadProcessId`, `GetWindow(GW_OWNER)`, `GetWindowRect`, `SendMessageTimeoutW(WM_GETICON)`, `GetClassLongPtr`, `PrintWindow(..., PW_RENDERFULLCONTENT)`, `DrawIconEx`, `DestroyIcon`; `dwmapi.dll` `DwmGetWindowAttribute(DWMWA_CLOAKED, DWMWA_EXTENDED_FRAME_BOUNDS)`; `gdi32.dll` `CreateCompatibleDC`/`CreateCompatibleBitmap`/`CreateDIBSection`/`SetStretchBltMode(HALFTONE)`/`StretchBlt`; `shell32.dll` `SHGetFileInfoW`; `kernel32.dll` `OpenProcess`/`QueryFullProcessImageNameW`/`CloseHandle`) backing [`WindowPickerDialog`](src/DeskMate.App/Views/Dialogs/WindowPickerDialog.axaml) (`GetCurrentForegroundWindow`, `TryFocusWindow`) and enforcing [`ICaptureScopeGuard`](./src/DeskMate.Application/Capture/ICaptureScopeGuard.cs) single-window isolation (`LockedWindowHandle` + live `GetWindowThreadProcessId` integrity validation via `ValidateWindowIntegrity`, blocking enumeration, thumbnails, icons, and focus changes outside the locked handle until stop/cancel/loss/`BeginSourceReselection`), with `FullScreen` auto-targeting Windows Main monitor without a monitor chooser and zero automatic fallback; future Phase 4 live window capture must use `Windows.Graphics.Capture` `GraphicsCaptureItemInterop.CreateForWindow(LockedWindowHandle)` only (banning `BitBlt` / `CopyFromScreen` / `CreateForMonitor` for `Window` mode) | Wayland XDG ScreenCast portal/PipeWire + compositor window enumeration; X11 path separate and unverified |
| Global shortcut | Registration is configurable and isolated | [`IGlobalHotkeyService`](./src/DeskMate.Application/Hotkeys/IGlobalHotkeyService.cs) + [`GlobalHotkeyRegistrationController`](./src/DeskMate.Application/Hotkeys/GlobalHotkeyRegistrationController.cs) (`NullGlobalHotkeyService` for headless/non-Windows hosts) | [`WindowsGlobalHotkeyService`](./src/DeskMate.App/Hotkeys/WindowsGlobalHotkeyService.cs) using Win32 `RegisterHotKey`/`UnregisterHotKey` (`MOD_CONTROL \| MOD_ALT \| MOD_NOREPEAT`, `WM_HOTKEY = 0x0312`, `ERROR_HOTKEY_ALREADY_REGISTERED = 1409`) via `Win32Properties.AddWndProcHookCallback`, atomic conflict rollback, `SetSuspended(bool)` during Settings capture, and deterministic shutdown cleanup | GNOME 46 / Ubuntu Wayland global shortcut path (`GlobalShortcuts` portal or compositor binding) and X11 path remain Phase 7 work |
| Tray integration | Lifecycle and settings remain platform-neutral | No tray implementation in prototype | Windows shell/tray adapter; do not wire before UI lock. No start-on-login or app-toast service in MVP | Ubuntu tray integration and available desktop support to validate |
| Audio devices | Device discovery and stream errors stay behind adapter | sounddevice input/output streams are directly opened in prototype | Windows audio adapter | PortAudio/backend/device support needs validation per Ubuntu session |
| Credentials | No secrets in app settings/logs; use OS secure storage | google-genai obtains GEMINI_API_KEY from environment in the prototype | Provider-neutral credential service with a Windows secure-store adapter | Linux Secret Service/keyring implementation and package availability to validate |
| Provider connection | Keep provider-specific SDK out of shared UI/core | google-genai client and realtime message flow are in prototype | Provider adapter; initial Gemini integration remains post-UI-lock | SDK/wheel and realtime API support per architecture/session to verify |
| Packaging/install/update | Installer and update paths are platform-specific | No package metadata, installer, or update configuration exists | Windows packaging/update adapter and per-user installer | Ubuntu .deb toolchain/delivery remains a later-phase decision |

Record each concrete Windows-only dependency in this table with its reason, the code boundary that contains it, and the planned Ubuntu counterpart or unresolved risk. Do not mark an area portable because it has not yet been audited.

The checklist rows above distinguish observed prototype imports from approved production dependencies. No Windows adapter has been implemented. The prototype audit was source-level only; no test suite or runtime verification was run during Phase 0.

## Linux readiness record (complete before Linux implementation)

| Required decision/evidence | Status | Record |
|---|---|---|
| Ubuntu release and desktop/session validation matrix (Wayland and X11) | Pending Phase 7 planning | Add exact versions, desktop versions, and test environment here |
| `.deb` build, delivery, and update toolchain | Pending Phase 7 planning | Record toolchain and release path here |
| GNOME 46 / Ubuntu 24.04 Wayland global shortcut path | Pending Phase 7 planning | Record chosen user-visible implementation and verification evidence here |
| Screen capture modes and consent path | Owner-confirmed: Capture a Window is the default; it uses the Windows picker. Capture full Screen automatically targets only the Windows Main/primary monitor, with no display selector. Validate programmatic consent + primary-monitor targeting on supported Windows versions and both architectures; record Wayland portal/PipeWire and X11 approaches before Linux work. |

## Licensing, provider terms, and release checkpoint

The root `LICENSE` applies Apache-2.0 to DeskMate-authored project material except files with their own license or notice. It currently contains the unmodified license text; confirm the copyright holder name/year and add appropriate attribution notices before the first public release. Inter font files retain their SIL Open Font License; Apache-2.0 does not relicense fonts, icons, dependencies, model weights, provider services, or other third-party material. This is a license selection, not a completed distribution audit.

### Runtime dependency approval register

The owner approved the four Avalonia packages used by the Phase 1 UI shell and, on 2026-11-30, approved the xUnit v3 test dependencies recorded below. Versions are centrally pinned and restore lock files are enabled. Other planned runtime packages—including `Microsoft.Data.Sqlite`, `CsWin32`, and `CsWinRT`—are not yet approved or referenced. Do not infer approval from a framework's top-level license.

| Classification | Current policy/status |
|---|---|
| Preferred candidates | Maintained packages under MIT, Apache-2.0, BSD, or ISC are preferred where they meet requirements; approve each exact package/version independently. Inter/OFL and bundled icon assets use their own notices. |
| Not approved by default | Paid/commercial controls or tooling, unmaintained packages, packages without a clear license/source, packages with unreviewed native binaries, or any package whose x86_64/ARM64 support is unknown. |
| Excluded pending specific legal review and owner approval | Noncommercial, source-available, unclear, or copyleft terms (GPL/LGPL/AGPL/MPL/EPL/SSPL); this is a project release policy, not a legal conclusion that every such license is incompatible. |
| Required approval record | Exact package and version; source; direct/transitive role; SPDX and full license text; dependencies/native payloads; notices; maintenance/security status; Windows x86_64/ARM64 support; Linux implications; shipped or development-only status; product need; reviewer and date. |

The register is partially populated: it records the owner-approved Phase 1 Avalonia and test packages and supplied Inter font. Add other entries only after review, and keep the resolved lock-file graphs and artifact-derived SBOM aligned with each shipped build.

| Material/service | Current status | Release action |
|---|---|---|
| DeskMate-authored source, documentation, and design material | Apache-2.0 in the root `LICENSE` | Keep license text with copies and preserve applicable copyright/NOTICE attributions. This license permits commercial forks and does not grant exclusive control of the core. |
| Inter font | SIL Open Font License 1.1 in `RESOURCES/Font/inter/OFL.txt` | Package the license and font README with the font; audit the exact subset and never distribute the font as a standalone product. |
| Static Lucide-derived interface icons | Project notes identify Lucide's ISC license, with some Feather-derived icon names/files under MIT | Verify each SVG's source, exact license, and any attribution; include correct third-party notices. |
| Avalonia framework | Owner-approved for Phase 1: `Avalonia` 12.2.0, `Avalonia.Desktop` 12.2.0, and `Avalonia.Themes.Fluent2` 12.2.0 (MIT); pinned in `Directory.Packages.props` | Use only MIT-licensed core/runtime components unless a separately reviewed exception is approved. Check each control/tool package's own terms; optional paid tools and controls are not assumed licensed by the core MIT license. |
| Avalonia diagnostics | Owner-approved Debug-only `AvaloniaUI.DiagnosticsSupport` 2.2.3 (MIT); pinned in `Directory.Packages.props` and conditioned on Debug | Separate Debug/Release App lock files preserve configuration-specific restore graphs; Release `DeskMate.App.deps.json` was checked on 2026-11-30 and excludes the package. |
| Test framework | [`Microsoft.NET.Test.Sdk` 18.12.0](https://www.nuget.org/packages/Microsoft.NET.Test.Sdk/18.12.0) (MIT), [`xunit.v3` 4.0.2](https://www.nuget.org/packages/xunit.v3/4.0.2) (Apache-2.0), and [`xunit.runner.visualstudio` 4.0.1](https://www.nuget.org/packages/xunit.runner.visualstudio/4.0.1) (Apache-2.0); pinned centrally and used only by `DeskMate.UnitTests` | Development-only test tooling. `global.json` selects Microsoft Testing Platform for the .NET 10 `dotnet test` experience; keep the runner private to the test project and review the complete lock graph when versions change. |
| .NET runtime | Owner-locked .NET 10 LTS; source repository is MIT, but Windows binary distribution has Microsoft .NET Library License terms and third-party notices | Select framework-dependent or self-contained deployment; include applicable runtime terms and notices with Windows artifacts and repeat review for each runtime update. |
| NuGet and transitive dependencies | Approved Avalonia UI and test direct dependencies are pinned; project lock files are generated by restore. The App has separate Debug/Release lock files because diagnostics is Debug-only. No production integration dependency is selected. | Prefer MIT/Apache-2.0/BSD/ISC; review the full resolved graph, record SPDX/license and native binaries, scan it, and build an artifact-derived SBOM/notices per architecture. Block unknown, noncommercial, source-available, and copyleft terms (GPL/LGPL/AGPL/MPL/EPL/SSPL) pending specific legal review and owner approval. |
| Model APIs and open weights | Provider terms are separate from the DeskMate software license; weights are not bundled in MVP | Review each model's access, age/region, business-use, data-use, pricing, attribution, redistribution, and acceptable-use terms; do not assume “open weights” means commercial redistribution is allowed. |
| DeskMate name, logo, and other marks | Apache-2.0 does not grant trademark rights | Confirm ownership/permission and publish a simple brand-use policy before public distribution or accepting third-party branding. |
| Future closed-source add-ons/services | Not in MVP and not granted by the core license | Get legal and architecture review first. Separate work where possible, confirm third-party compatibility, and obtain rights to all incorporated contributions; keep the promised free core usable. |

Before publishing a binary, inventory and pin dependencies, produce third-party notices and a bill of materials from the exact artifacts, review Avalonia/.NET runtime terms and package choices, confirm Inter and icon notices ship intact, review installer/update tooling, and record the result. Also review provider eligibility, age/region/business-use restrictions, data-use disclosures, privacy/terms, trademark/branding rights, and signing/update controls. Do not state that any review is complete until evidence is recorded.

Use qualified legal review for the release's package/notices, brand rights, provider eligibility and disclosures, and any future monetization or proprietary feature. License-scanner results and these planning notes are not legal conclusions.

Gemini is not the product boundary. Its current additional terms contain eligibility and unpaid-tier data-handling requirements; confirm they apply to the planned desktop BYOK client before enabling Gemini for public release. Each future provider/model adapter needs an equivalent current terms, pricing, regional, age, privacy, and media-retention review. The adult-only audience and UI disclosures do not by themselves establish provider eligibility.

## Open architecture decisions

- Current repository: root documentation, `RESOURCES/`, `live_desktop.py`, root .NET configuration/solution, and the Phase 1 App/Domain/Application/UnitTests projects. No provider, storage, platform adapter, installer, or executable test framework has been added.
- Credential backend per OS and packaging implications.
- Windows and Ubuntu packaging toolchains/update channel.
- Linux Wayland/X11 adapters and Ubuntu 24.04 GNOME global-shortcut compatibility path.
- History schema: owner-confirmed metadata (start timestamp/timezone, duration, model, essential operational events), 90-day retention, and no user delete/export controls. Define schema/purge mechanics before persistence wiring.
- Session/capture/connection state machine and legal transitions (specify before Phase 3 UI state completion).
- Settings keys, SQLite schema, log allowlist, and provider/device threat model (agree before Phase 5 wiring). Confirmed defaults include System theme, Capture a Window, and Low Extended Thinking.
- Capture, global-hotkey, tray, audio, and credential adapter interfaces (document before implementing each integration). Start-on-login and app-generated notifications are excluded from MVP scope.
- Windows installer tool and manual update-check implementation; use a per-user install at `%LocalAppData%\Programs\DeskMate` by default and allow a destination change. Ubuntu `.deb` build/delivery toolchain remains for the Linux phase.
- Initial provider list is not finalized: determine which provider(s) can be supported after their current terms, audience/region restrictions, API features, privacy disclosures, and business-use eligibility have been reviewed for DeskMate's exact use case. Gemini remains a separate unresolved eligibility decision.
- Define a lightweight catalog schema/versioning and the review cadence. The proposal is to ship reviewed metadata with each app version and avoid runtime dynamic catalog downloads in the MVP.

Record verified choices here with their reason and date. Refer to `DEVELOPMENT_GUIDE.md` for current implementation progress.
