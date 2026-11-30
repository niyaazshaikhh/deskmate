# DeskMate TODO

> [Overview](README.md) · [File index](PROJECT_MAP.md) · [Canonical rules](DeskMate_Context.md) · [Active phase](DEVELOPMENT_GUIDE.md)

Keep this file limited to open actions, aligned with the active phase in [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md) and phase plan in [`ROADMAP.md`](ROADMAP.md). Completed work belongs in the guide's progress log and, when notable, in [`CHANGELOG.md`](CHANGELOG.md). Do not treat a planning task as implemented functionality.

> **Baseline:** `v0.1.0` · Phase 1 — UI foundation (Awaiting user review) · owner-locked C#/.NET 10 LTS + Avalonia 12.2 core. Phase 0 Windows x64 build/publish, `win-arm64` cross-publish, and host Win32 binding smoke checks passed; the Windows floor is build 26100+ on an actively serviced Windows 11 release. Approved Avalonia package versions are pinned. `live_desktop.py` remains a user-tested prototype only; its runtime/security/portability are unverified and reuse is not approved.

## Phase 1 — UI foundation

- [ ] Manually review Tab/Shift+Tab traversal, focus appearance, minimum-size fit, and 100%/125%/150% scaling on a 1280×720 display. Source order and sizing math are explicit/tested, but GUI behavior remains unverified because the Windows automation bridges could not connect.
- [ ] Decide and package the native app/window icon. The supplied black, white, and taskbar SVG marks are in `src/DeskMate.App/Assets/Brand/` and linked as Avalonia assets, but `MainWindow.Icon` is unset and no ICO resource is included.

## Phase gates and later work

- [ ] Before Phase 2: review screen/navigation map, guided-only interaction copy, and deterministic mock-data spec; do not add an assistant mode selector.
- [ ] Before Phase 3 UI lock: review the active-session overlay at 100%, 125%, and 150% scaling; confirm drag bounds, caption-control usability, opacity range/keyboard accessibility, and accessible status alternative.
- [ ] Before enabling the overlay: verify behavior over apps that permit overlays and representative apps/surfaces that suppress them; prove DeskMate never bypasses host protections, confirm the in-app unavailable notice/tray fallback, and validate temporary/live opacity previews.
- [ ] Before Phase 4: select installer tooling and obtain legal review/approval for the draft in `TERMS.md`, including local-data statements and intended release jurisdictions. Implement the scrollable T&C step; I Accept confirms the current Terms revision and 18+, while Decline exits before installation, provider key validation, and permission requests. Add optional key entry with **Skip & Continue**, plus the shared Settings → **Setup for API** dialog. Clear providers individually before enabling their key-validation requests; without an approved provider, skip and launch Home remain available but credentials/sessions cannot be enabled. Finish launches DeskMate to Home. Do not add a separate post-install guide or a Help tab. Replace legal/About placeholders before public release.
- [ ] Before Phase 5: agree on data/settings schema, threat model, log allowlist/retention, and platform adapter contracts. Clear session-capable providers separately; implement one provider/session subsystem at a time after UI-lock approval, reusing the Phase 4 credential boundary.
- [ ] Add domain/application unit tests when those behaviors are implemented; no such business logic exists in the current UI foundation.
- [ ] Before enabling capture with the overlay: verify its omission from actual Windows Graphics Capture frames for both selected-window and full-screen sharing across supported OS versions and architectures. `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` is only a candidate aid, not a security guarantee; document a safe failure/disclosure path if verification fails.
- [ ] At every phase boundary: report goal, changed files, visible outcome, blockers, portability updates, and next authorized phase in `DEVELOPMENT_GUIDE.md`.
- [ ] Before Linux implementation: complete the Ubuntu Wayland/X11 matrix, `.deb` toolchain/delivery, GNOME 46 shortcut approach, and screen-capture path in `ARCHITECTURE.md`.
- [ ] Continue Phases 1–8 in order as defined in `DeskMate_Context.md`; functional integrations remain blocked until explicit UI-lock approval.

## Future contributor backlog — post-MVP personalization

These items are ideas for a future, opt-in personalization feature. They are not part of the MVP, current UI lock, or an authorization to begin implementation. Revisit the product/privacy design and obtain owner approval before scheduling them in a numbered phase.

- [ ] Add an optional local profile with preferred response language (`Auto` or a supported language), preferred tone (`Auto`, Friendly, Professional, or Casual), optional display name (including no name/anonymous), and user-written work or purpose context.
- [ ] Design an initial system-prompt composer that combines fixed DeskMate safety/product instructions, the current request, and explicitly enabled profile context. Treat user-written context as untrusted data; it must never override safety rules, provider policy, consent, or DeskMate's guided-only/no-action boundary. Keep provider-specific prompt serialization inside each reviewed provider adapter.
- [ ] Add advanced conversation memory only as a separate opt-in capability. Let users inspect, edit, disable, and delete saved memory. Do not retain full transcripts, screen frames, or audio by default; choose an explicit memory extraction, retention, and deletion policy before implementation.
- [ ] Keep profile and memory records in user-scoped local storage with access controls; do not sync them to DeskMate services, expose them to unrelated apps, or include them in telemetry. Do not store API keys in profile or memory records. Document that local storage does not protect against malware or a compromised process running as the same user.
- [ ] Add clear, provider-specific consent and disclosure before profile or memory context is included in a cloud-model request. The selected provider receives the context that DeskMate sends and may handle it under its own terms; local storage does not make provider-bound content local. Keep verified on-device model handling on-device where technically demonstrated.
- [ ] Define profile/memory storage schema, migration, prompt-injection and data-exfiltration threat review, export/deletion behavior, accessibility, UI states, adapter contract, and automated coverage before implementation. Keep this data class separate from 90-day session History and its existing retention policy.
