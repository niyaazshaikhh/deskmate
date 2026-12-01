# Contributing to DeskMate

> [Overview](README.md) · [File index](PROJECT_MAP.md) · [Canonical rules](DeskMate_Context.md) · [Active phase](DEVELOPMENT_GUIDE.md)
>
> **Related docs:** [Agent rules](AGENTS.md) · [Architecture](ARCHITECTURE.md) · [Design](DESIGN.md) · [Roadmap](ROADMAP.md) · [TODO](TODO.md) · [Changelog](CHANGELOG.md)

> **Baseline:** `v0.1.0` · Phase 3 — UI states and accessibility (Awaiting user review; mock-only) · owner-locked C#/.NET 10 LTS + Avalonia 12.2 core. Phase 0 Windows x64 build/publish, `win-arm64` cross-publish, and host Win32 binding smoke checks passed; the Windows floor is build 26100+ on an actively serviced Windows 11 release. Approved Avalonia package versions are pinned. `live_desktop.py` remains a user-tested prototype only; its runtime/security/portability are unverified and reuse is not approved.



## Start here

1. Read [`AGENTS.md`](AGENTS.md), [`DeskMate_Context.md`](DeskMate_Context.md), and [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md).
2. Check the active phase and next authorized action.
3. Review [`ROADMAP.md`](ROADMAP.md), [`DESIGN.md`](DESIGN.md), [`COPY.md`](COPY.md), and [`ARCHITECTURE.md`](ARCHITECTURE.md) as relevant.
4. Inspect existing repository instructions and preserve useful project conventions.

## Why contribute to DeskMate

DeskMate is built to remain **free, open-source under Apache-2.0, and privacy-first**. Whether you contribute your engineering craft, UI/SVG design eye, security review, or even put your spare AI coding tokens to work squashing bugs and refining edge cases, every contribution directly helps real users get safe, guided assistance on their desktops.

We welcome contributors who care about making DeskMate:
- **Genuinely useful:** Clean, responsive, distraction-free workflows that guide users without taking over their machines.
- **Bug-free and reliable:** Predictable state transitions, graceful recovery when networks or capture streams drop, and solid cross-platform parity.
- **Compliant and transparent:** Respecting upstream provider terms, third-party licenses (`Apache-2.0`, `MIT`, `SIL OFL`), and honest user disclosures with zero hidden telemetry.
- **Secure by design:** Strict BYOK isolation, OS-backed credential vaults, explicit capture consent, and zero secret leaks.

Every pull request—whether it refines a mockup, strengthens a Windows/Linux adapter boundary, hardens validation, or adds unit tests—moves DeskMate closer to a desktop standard anyone can trust.

## License and contributions

- The project license is Apache-2.0; read the root [`LICENSE`](LICENSE). It applies to DeskMate-authored material unless a file or asset has its own license/notice. The Inter font remains under its included SIL OFL 1.1 license; third-party icons and future dependencies retain their upstream terms.
- By submitting a contribution intentionally for inclusion, you agree that the contribution is provided under Apache-2.0, subject to its terms. You keep your copyright; this is not a copyright assignment or promise of payment.
- Do not submit code, icons, fonts, screenshots, models, or other assets unless you have the rights to contribute them under the applicable project/asset license. Preserve source attribution and third-party notices.
- Do not promise proprietary relicensing of community contributions. If DeskMate later considers dual licensing or a proprietary product incorporating community work, obtain legal review and the necessary contributor permissions before accepting or reusing the affected material.
- Open-source licensing does not guarantee that all hosted-model APIs, model weights, or optional third-party services are free. Each provider/service has separate terms and billing.

## Development rules

- Work only on the active phase. Do not connect APIs, capture, audio, credentials, global hotkeys, tray, or persistence before the UI lock gate is approved.
- Keep mock behavior identifiable as mock behavior.
- Phase 0 repository audit is complete. Before adding formatter, linter, analyzer, or test dependencies, document the exact package/version, license, and value in the active phase plan.
- Avoid unrelated refactors and dependencies. Explain conflicts with product requirements before changing them.
- Keep shared behavior platform-independent; place OS-specific code behind adapters.
- Keep provider-specific endpoints, authentication, wire formats, errors, limits, and policy interpretation inside reviewed provider adapters. Shared domain/workflow/UI code consumes provider-neutral contracts and catalog metadata; never add arbitrary user endpoints or vendor-specific conditionals throughout shared layers.
- Treat the supported provider/model catalog as versioned, non-executable application data. Add an entry only with a matching reviewed adapter and completed `API.md` provider-onboarding checklist; do not expose a model merely because its identifier is known.
- Community provider plug-ins are source-code contributions implementing the versioned contract in `API.md`; they are not packages users install at runtime. A contribution must include the required contract tests and catalog metadata, use fixed reviewed hosts, document provider terms/data use, and pass security, dependency/license, and policy review before maintainers merge and ship it.
- Models exposed by accepted plug-ins appear in the existing Model page and synchronized Settings selector. Do not add provider-specific top-level navigation or let a plug-in add model actions, arbitrary endpoints, or unreviewed capabilities.
- The optional profile and conversation-memory idea in [`TODO.md`](TODO.md) is not MVP scope. Do not implement it until the owner approves a phase and its privacy/prompt-safety design; any proposal must preserve local-only storage intent, explicit cloud-provider disclosure/consent, user memory controls, and the guided-only boundary.
- Before adding any dependency or bundled asset, record its exact version/source, SPDX license, transitive/native components, supported Windows architectures, notices, maintenance status, and reason. Prefer permissive, maintainable building blocks where practical; unclear, noncommercial, source-available, or copyleft terms require specific legal review and owner approval before use.
- Treat privacy/compliance as a control and evidence process, not a blanket product claim. Keep disclosures, consent, data minimization, credential storage, log redaction, retention, and release reviews aligned with the canonical context; mark uncertain provider/legal requirements unresolved.
- Never commit API keys, tokens, or other secrets.
- Update the relevant canonical documentation in the same change. Update the progress log in `DEVELOPMENT_GUIDE.md` for meaningful work and `CHANGELOG.md` for notable project/user-visible changes.

## Current repository and implementation rules

The current working tree includes the root .NET 10/Avalonia UI-shell solution, central package/version configuration, `src/DeskMate.App` (shell, views, dialogs, installer/overlay/tray previews, UX policies, packaged `.ico`/`.png` taskbar icons, bundled `TERMS.md`), `src/DeskMate.Domain`, `src/DeskMate.Application`, 156 unit tests across 10 files in `tests/DeskMate.UnitTests` (`Avalonia.Headless` UI render tests are not yet added), resources, and the user-tested Python prototype. The current scaffold and planned modules are mapped in [`ARCHITECTURE.md`](ARCHITECTURE.md#source-layout-phase-1-scaffold). Work only in the authorized active phase.

- Keep all required project/product guides at the repository root. Keep `RESOURCES/` as the source/reference library; package only selected runtime assets under `src/DeskMate.App/Assets/` after review.
- Use a modular .NET solution with a small composition root, provider-neutral domain and application layers, isolated provider/platform adapters, a storage boundary, and a shared Avalonia UI. Avoid a generic catch-all project and cross-layer imports.
- Keep `live_desktop.py` as a user-tested prototype until its reuse decision is recorded. Do not make it the supported app entry point by assumption.
- Owner-approved application/runtime: C# on .NET 10 LTS; shared UI: Avalonia 12.2 core. Phase 1 pins Avalonia, Avalonia.Desktop, and Avalonia.Themes.Fluent2 12.2.0 plus Debug-only AvaloniaUI.DiagnosticsSupport 2.2.3; `global.json` pins SDK 10.0.404 and root props read `VERSION`.
- Use the existing solution with central package version management, committed NuGet lock files, nullable reference types, and implicit usings. The UnitTests project uses the approved xUnit v3 stack; `global.json` selects Microsoft Testing Platform for the .NET 10 SDK. Run `dotnet test DeskMate.sln -p:RestoreLockedMode=true`. Select analyzers/formatter after the shell baseline stabilizes.
- The App uses separate `packages.Debug.lock.json` and `packages.Release.lock.json` files because Avalonia diagnostics tooling is Debug-only. Build each configuration with its matching locked restore, for example `dotnet build DeskMate.sln -c Debug -p:RestoreLockedMode=true` and the corresponding `Release` command.
- Keep the NuGet graph minimal. Prefer MIT/Apache-2.0/BSD/ISC packages; reject noncommercial, unclear, source-available, and copyleft terms pending specific legal review and explicit approval. Generate per-release SBOMs and notices.
- Keep supplied static icon vectors and attribution in resources; do not add a runtime icon package. Use the documented Lucide-style SVG set and verify each shipped asset's exact source/license and required notice.
- Keep secrets out of source, sample data, logs, and diagnostics. Do not use the prototype's environment-variable credential path as the production storage design.

Through Phases 1–3 (currently **Phase 3 — Awaiting user review; mock-only**), keep provider, storage, capture, audio, shortcut, tray, credential, and other native integrations out until the complete UI has passed the explicit lock gate. Obtain owner approval and record license/architecture evidence before adding any package or asset.

## Versioning and release workflow

`VERSION` is the single version source and contains only numeric `MAJOR.MINOR.PATCH` (currently `0.1.0`). Do not put a `v` prefix, pre-release suffix (such as `-alpha`), or build suffix in this file or in package/build metadata. Add `v` only to user-facing version text and Git tags. DeskMate does not publish pre-release tags.

DeskMate uses these project release rules:

- **PATCH** (`0.1.0` → `0.1.1`): backward-compatible bug fixes, UI polish, and stability work.
- **MINOR** (`0.1.1` → `0.2.0`): backward-compatible features and enhancements; reset PATCH to `0`.
- **MAJOR** (`0.x.x` → `1.0.0`): first stable public release; after `1.0.0`, use MAJOR for breaking changes or major architectural overhauls and reset MINOR/PATCH to `0`.

These are DeskMate's chosen rules for the pre-1.0 period; generic SemVer permits more instability in `0.y.z`, but DeskMate still intends minor bumps to remain backward-compatible. See [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

### Phase 1 .NET version binding (implemented)

Root `Directory.Build.props` reads the repository version instead of duplicating it:

```xml
<Project>
  <PropertyGroup>
    <Version>$([System.IO.File]::ReadAllText('$(MSBuildThisFileDirectory)VERSION').Trim())</Version>
    <AssemblyVersion>$(Version)</AssemblyVersion>
    <FileVersion>$(Version)</FileVersion>
    <InformationalVersion>$(Version)</InformationalVersion>
  </PropertyGroup>
</Project>
```

The snippet uses MSBuild's supported `System.IO.File::ReadAllText` property function and a string `Trim()` call; see Microsoft's [MSBuild property functions](https://learn.microsoft.com/en-us/visualstudio/msbuild/property-functions) and [directory-based build customization](https://learn.microsoft.com/en-us/visualstudio/msbuild/customize-by-directory).

The future tray tooltip, CLI `--version` output, and About screen must read the generated assembly/build version; display it with a `v` prefix while file/product metadata remains `0.1.0`. The installer and all architecture-specific packages must use the same build property. `Version`, `AssemblyVersion`, and `FileVersion` currently resolve to `0.1.0`; [`AboutView`](src/DeskMate.App/Views/AboutView.axaml.cs) already reads that assembly version in mock mode, while real tray, CLI, and packaging surfaces remain unimplemented.

### Release checklist

1. Confirm the release is authorized by the active phase and all UI-lock, provider, privacy/legal, licensing, architecture, and release-readiness gates are closed. The repository is currently at Phase 3 (Awaiting user review; mock-only) with a buildable Avalonia UI solution and 156 passing unit tests; no installer package or distributable release executable exists.
2. Choose the next plain numeric version using the rules above. Update the root `VERSION`, keeping the value unprefixed, and update all release notes in the same commit.
3. Move completed changes from `[Unreleased]` into `CHANGELOG.md` under `## [X.Y.Z] - YYYY-MM-DD`; group entries under Keep a Changelog headings such as Added, Changed, Deprecated, Removed, Fixed, and Security. Keep the `[Unreleased]` section for later work. The initial repository baseline is documented as `[0.1.0] - 2026-11-30`; that record does not mean a binary was released.
4. Check that About/tray/CLI display uses the generated version and that assembly, executable, package, installer, and release notes all agree. Never add a second hardcoded version constant outside the explicitly documented missing/invalid `VERSION` fallback in the Python prototype.
5. Restore the checked-in package lock files and publish separate Release builds using the approved solution/project and runtime-deployment settings. The current command shape is:

   ```powershell
   dotnet restore DeskMate.sln --locked-mode
   dotnet publish src/DeskMate.App/DeskMate.App.csproj -c Release -r win-x64 --no-restore
   dotnet publish src/DeskMate.App/DeskMate.App.csproj -c Release -r win-arm64 --no-restore
   ```

   The UI-shell solution and projects exist, but runtime-deployment policy and installer tooling remain open. Verify both builds on native Windows x86_64 and ARM64 environments; cross-publishing alone is not native validation. At Phase 4, add a version-controlled packaging script for the approved installer tool; its exact command remains pending because no installer technology is selected.
6. Run the approved QA/release checklist, inspect executable/file properties and installer metadata for the numeric version, verify fresh install/upgrade/uninstall behavior, and produce per-artifact checksums, SBOM, third-party notices, and signing evidence. Do not publish until the licensing/provider/privacy review is complete.
7. Commit the reviewed release state and confirm the working tree is clean. Create the annotated tag only for the matching release commit, for example: `git tag -a v0.1.0 -m "Release v0.1.0"`. Verify it with `git show v0.1.0`; do not create or move tags to repair released content.
8. Build the GitHub release from the tagged commit, attach only the reviewed architecture-specific artifacts, release notes, checksums, SBOM, and notices, then provide the repository's approved signing/update information.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); version increments follow the DeskMate rules above.

## Task brief template

Use a bounded request so implementation agents can follow the intended scope without guessing:

```text
Phase and goal:
Allowed work/files:
Canonical requirements to follow:
Out of scope:
Acceptance criteria:
Verification requested:
Documentation to update:
```

If a requirement conflicts with the canonical context or depends on an unresolved decision, stop that part and report the conflict; continue independent work within the authorized phase.

## Change summaries

For each change, describe the purpose, files touched, visible or behavioral result, unresolved decisions, and any review/approval gate. Follow the phase-specific instructions in the development guide.
