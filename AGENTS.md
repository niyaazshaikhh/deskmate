# Instructions for Coding Agents

> [Overview](README.md) · [File index](PROJECT_MAP.md) · [Canonical rules](DeskMate_Context.md) · [Active phase](DEVELOPMENT_GUIDE.md)
>
> **Related docs:** [Architecture](ARCHITECTURE.md) · [Design](DESIGN.md) · [Copy deck](COPY.md) · [API contracts](API.md) · [Draft Terms](TERMS.md) · [Tasks](TODO.md) · [Contributing](CONTRIBUTING.md)
>
> **Baseline:** `v0.1.0` · Phase 3 — UI states and accessibility (Awaiting user review; mock-only) · owner-locked C#/.NET 10 LTS + Avalonia 12.2 core. Phase 0 Windows x64 build/publish, `win-arm64` cross-publish, and host Win32 binding smoke checks passed; the Windows floor is build 26100+ on an actively serviced Windows 11 release. Approved Avalonia package versions are pinned. `live_desktop.py` remains a user-tested prototype only; its runtime/security/portability are unverified and reuse is not approved.


## Read these first

1. [`DeskMate_Context.md`](DeskMate_Context.md) is the canonical source for product requirements, privacy rules, supplied assets, platform targets, and acceptance criteria. [`TERMS.md`](TERMS.md) contains the draft end-user Terms displayed in installer setup; it is not legally approved for release.
2. [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md) defines the active phase, progress status, prerequisites, UI lock gate, open decisions, and edit log.
3. Read the relevant supporting documents (`DESIGN.md`, `COPY.md`, `TERMS.md`, `ARCHITECTURE.md`, `API.md`, and `TODO.md`) for the task at hand.
4. Use [`PROJECT_MAP.md`](PROJECT_MAP.md) to locate repository files, supplied assets, UI samples, original sketches, fonts, and development references. The map is a navigation index, not a source of product requirements.

## Required working rules

- Work on the current phase only. Do not skip ahead or combine the UI phases with functional integration.
- Keep the UI mock-only through Phases 1–3. Do not connect provider APIs or device/platform services before the user explicitly approves the UI lock gate.
- Do not invent product behavior for unresolved decisions. Ask when the active phase depends on an answer; unrelated work may continue.
- Use the supplied assets under `RESOURCES/` and the font rules in Section 8 of `DeskMate_Context.md`. Do not replace current branding with archived logos.
- Keep shared application logic platform-independent; use platform adapters for Windows and Ubuntu services.
- Keep provider-specific protocol, authentication, endpoints, policy interpretation, limits, and error mapping inside reviewed adapters. Use the maintained provider/model catalog for capability and disclosure metadata; do not hard-wire one vendor through shared layers, accept arbitrary endpoint URLs, or expose a catalog-only model without an adapter.
- Prefer permissive, maintained dependencies where practical. Before adding a dependency or bundled asset, document its exact version/source, license, transitive/native components, Windows architecture support, and required notices; unclear terms require owner/legal review before adoption.
- Describe privacy/compliance as concrete controls and review evidence, never as an automatic guarantee. Keep provider disclosures, consent, data minimization, secret handling, logging limits, and retention rules explicit; preserve unresolved eligibility/legal questions as blockers.
- Treat `live_desktop.py` as a user-tested basic prototype only: the user reports basic screen sharing and assistant responses work. Audit it before reusing it; it is not proof of MVP security, completeness, or Linux portability.
- Keep secrets out of source, logs, screenshots, sample data, and documentation.
- Update `DEVELOPMENT_GUIDE.md` progress/edit log and relevant canonical documents after meaningful changes. Keep `ROADMAP.md`, `TODO.md`, and `CHANGELOG.md` consistent.
- In Phase 0, produce the resource inventory and screen/navigation/component/design-token summary in `DESIGN.md`.
- At every phase boundary, report the phase goal, files changed, visible outcome, blockers, and next authorized phase. Phase 3 also requires an explicit UI-lock completion report with unresolved decisions.
- Throughout Windows implementation, update the portability checklist in `ARCHITECTURE.md` for every Windows-specific API/dependency, its isolation boundary, and its planned Linux equivalent or risk.
- Before Linux implementation, complete the Ubuntu Wayland/X11 test matrix, `.deb` toolchain decision, GNOME 46 shortcut approach, and screen-capture path in `ARCHITECTURE.md`.
- Before publishing any build, record the selected UI framework/runtime and bundled-font licensing/redistribution review, with an artifact-specific SBOM and third-party notices.
- Treat community provider plug-ins as source modules that implement the reviewed provider contract and ship only in official DeskMate releases after code, security, API-policy, test, and license review. Keep the catalog non-executable; do not load user-installed plug-in packages or unsigned remote catalogs in the MVP. Any later runtime plug-in loading needs a separate approved security design.
- Do not overwrite existing user work or change `.gitignore` without the owner's direction. The root `.gitignore` excludes standard .NET build output, the full `.vscode/` directory, Visual Studio/Windows local state, `PublishProfiles/`, and local database files; NuGet lock files, source, documentation, and supplied resources remain trackable. Check `git status`, `git check-ignore`, and applicable repository/global excludes before sharing or release. Review publication rights for the prototype and AI-generated references before publishing them.

If a repo-specific instruction conflicts with the product context, stop and explain the conflict instead of silently changing the product requirement.
