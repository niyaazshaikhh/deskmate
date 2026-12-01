# DeskMate Roadmap

> [Overview](README.md) · [File index](PROJECT_MAP.md) · [Canonical rules](DeskMate_Context.md) · [Active phase](DEVELOPMENT_GUIDE.md)


The detailed requirements and acceptance rules live in [`DeskMate_Context.md`](DeskMate_Context.md). The coding-agent workflow and live status live in [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md). Track open actions in [`TODO.md`](TODO.md) and completed changes in [`CHANGELOG.md`](CHANGELOG.md); those records should link back to this phase plan.

> **Baseline:** `v0.1.0` · Phase 3 — UI states and accessibility (Awaiting user review; mock-only) · owner-locked C#/.NET 10 LTS + Avalonia 12.2 core. Phase 0 Windows x64 build/publish, `win-arm64` cross-publish, and host Win32 binding smoke checks passed; the Windows floor is build 26100+ on an actively serviced Windows 11 release. Approved Avalonia package versions are pinned. `live_desktop.py` remains a user-tested prototype only; its runtime/security/portability are unverified and reuse is not approved.

## Current status

**Phase 0 — repository and design audit: Complete (2026-11-30).** The owner accepted the Windows 11 build 26100+ technical floor subject to active Microsoft servicing, approved the Phase 1 Avalonia package set, and authorized UI-shell scaffolding. Windows x64 build/publish, `win-arm64` cross-publish, and host Win32 binding smoke-check evidence is recorded in [`ARCHITECTURE.md`](ARCHITECTURE.md#native-windows-verification-2026-11-30). Native ARM64 device validation and production subsystems remain future gates. The prototype audit remains source-level only; runtime/security behavior is unverified and reuse is not approved. Review rights/publication of the reference material and prototype before public handoff.

**Phase 1 — UI foundation: Awaiting user review.** The .NET 10 solution, Inter/brand resources, reusable controls/icons, mock shell, primary-screen sizing, ratio-preserving resize, and explicit keyboard focus order are implemented. Manual desktop verification of Tab traversal, focus appearance, and display scaling remains open because the available Windows UI automation bridges could not connect. The native `Window.Icon` property also remains unset. The owner explicitly authorized Phase 2 mock-screen work while these Phase 1 review items remained open; this does not approve the UI lock or integrations.

**Phase 2 — Static screens: Awaiting user review.** Home, Model, Capture, History, Settings, About, the six-step installer mock, and the separate tray-menu preview are implemented with deterministic/local mock content. No installer, provider, credential, capture, tray, or permission service is wired.

**Phase 3 — UI states and accessibility: Awaiting user review.** Provider disclosures, session/recovery states, shortcut/multi-provider API key manager and **Session icon** (Opacity `10–100%`, Size `75–150%`, `White`/`Black` color) mock interactions, unowned smooth overlay/unavailable fallback, and the accessibility/source-scaling audit are complete as mock UI. The startup `RenderTransform` animator crash was removed; Release build passes (`0` warnings/errors) and all 107 unit tests pass via `DeskMate.UnitTests.exe`. Native GUI rendering review remains open. The 1280×720 100%/125%/150% matrix is source/layout and sizing-test evidence; native GUI rendering and keyboard traversal could not be verified because the Windows UI automation bridge did not connect. See the Phase 3D report in [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md) and the audit in [`DESIGN.md`](DESIGN.md).

**UI lock gate: Awaiting user review.** Do not begin Phase 4 installer wiring or Phase 5 provider/device/storage integrations until explicit owner approval is recorded in `DEVELOPMENT_GUIDE.md`. Remaining owner/legal choices are listed in [`TODO.md`](TODO.md#phase-gates-and-later-work).

**Session-flow proposal:** Capture a Window uses the Windows system picker; Capture full Screen automatically targets only the Windows Main monitor/primary display, with OS programmatic-capture consent and no monitor chooser or secondary-display fallback. DeskMate shows a full provider data-use popup once per model under the current policy context; later sessions show a concise non-modal source/recipient summary and still require explicit confirmation. It then connects and starts capture/timing only when both paths are ready. Active Home shows guided text responses. Minimize and default X-to-Hide-to-tray preserve sharing; explicit Stop/hotkey or app-exit paths stop it. Valid shortcut recordings replace the current DeskMate binding immediately; start-on-login and app-generated toast notifications are excluded from MVP scope. Cancel, permission denial, connection failure/disconnect, and capture loss each have defined safe recovery states and UI samples. These are Phase 0 design artifacts, not runtime behavior.

## Phases

| Phase | Goal | Status |
|---|---|---|
| 0. Inspect and plan | Audit repository, prototype, dependencies, resources, screens, and open decisions | Complete (2026-11-30) |
| 1. UI foundation | Design tokens, app shell, reusable components, navigation skeleton | Awaiting user review |
| 2. Static screens | Complete agreed screens with mock data | Awaiting user review |
| 3. UI states | Loading, empty, error, success, interrupted/disconnected, permission-denied, capture-loss, and explicit recovery states | Awaiting user review |
| UI lock gate | User review and explicit approval before integration | Awaiting user review |
| 4. Installer and first run | After UI lock, implement the six-step installer with scrollable T&C and I Accept/Decline (I Accept confirms 18+), optional API-key entry with Skip & Continue, a shared Settings **Set up API key** multi-provider manager dialog, provider-reviewed validation/storage when cleared, and Finish-to-first-launch handoff; no skippable post-install guide | Not started |
| 5. Functional wiring | Reuse Phase 4 credential storage; integrate session-capable provider plug-ins shipped in reviewed official builds and device services one subsystem at a time | Not started |
| 6. Windows MVP stabilization | Stabilize and package native Windows x86_64 and ARM64 MVP builds | Not started |
| 7. Ubuntu preparation | Implement adapters and validate Ubuntu x86_64/ARM64 session matrix on Wayland and X11 | Not started |
| 8. Ubuntu launch | Release architecture-specific `.deb` packages with Windows MVP feature parity | Not started |

Do not advance status in this file without updating the progress ledger in `DEVELOPMENT_GUIDE.md` and recording the phase outcome.

## Unscheduled future contributor ideas

The optional local personalization profile and separately opt-in conversation memory are recorded in [`TODO.md`](TODO.md). They have no assigned phase and are not part of the MVP or current UI lock. Schedule them only after owner approval of their data lifecycle, prompt-safety, and cloud-provider consent design.
