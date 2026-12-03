# Contributing to DeskMate

> [Overview](./README.md) · [Agent rules](./AGENTS.md) · [Model guide](./MODEL_IMPLEMENTATION_GUIDE.md) · [Security](./SECURITY.md) · [Development guide](./DEVELOPMENT_GUIDE.md) · [API & registry](./API.md) · [Tasks](./TODO.md)

DeskMate is licensed under Apache-2.0. The active baseline is `v0.1.0` Phase 3, a mock-only preview awaiting UI-lock approval. Discuss live OS and provider adapters in design proposals until the owner approves UI lock and opens the applicable phase. [License](./LICENSE) · [Phase gates](./DEVELOPMENT_GUIDE.md)

---

## Quick Setup & Verification

**Prerequisites:** Windows 11 (`build 26100+`) and **.NET 10 SDK** (`10.0.404` pinned in [`./global.json`](./global.json)).

```powershell
dotnet restore DeskMate.sln --locked-mode
dotnet build DeskMate.sln -c Debug --no-restore
dotnet restore DeskMate.sln --locked-mode -p:Configuration=Release
dotnet build DeskMate.sln -c Release --no-restore
dotnet test DeskMate.sln -c Release --no-build
```

The app uses separate Debug and Release lock files because `AvaloniaUI.DiagnosticsSupport` is Debug-only. [Project configuration](./src/DeskMate.App/DeskMate.App.csproj) · [CI workflow](./.github/workflows/ci.yml)

---

## Architecture & Engineering Rules

Automated coding agents contributing to this repository follow [`./AGENTS.md`](./AGENTS.md) and [`.github/copilot-instructions.md`](./.github/copilot-instructions.md).

1. **Clean layer boundaries:** Keep [`DeskMate.Domain`](./src/DeskMate.Domain/DeskMate.Domain.csproj) and [`DeskMate.Application`](./src/DeskMate.Application/DeskMate.Application.csproj) completely OS-agnostic. Place new ports (credentials, history storage, hotkeys, capture) in `DeskMate.Application`, implement platform/provider adapters cleanly, and wire dependencies through [`AppServices`](./src/DeskMate.App/AppServices.cs). Keep shared UI provider-neutral—never accept arbitrary user endpoint URLs or scatter vendor branches across shared layers.
2. **Zero redundant implementations:** Reuse existing helpers and styles rather than duplicating logic—[`WindowSizing`](./src/DeskMate.App/MainWindow.axaml.cs) / [`ResponsiveWindowSizing`](./src/DeskMate.App/ResponsiveWindowSizing.cs) (`16:9` clamping), [`MotionTokens`](./src/DeskMate.App/Motion/MotionTokens.cs) / [`MotionPolicy`](./src/DeskMate.App/Motion/MotionPolicy.cs) (`70–160ms` reduced-motion-aware transitions), shared [`Tokens.axaml`](./src/DeskMate.App/Styles/Tokens.axaml) / [`Controls.axaml`](./src/DeskMate.App/Styles/Controls.axaml) styles, and [`DesktopShellActionHandler`](./src/DeskMate.App/DesktopShellActionHandler.cs) unified shell actions.
3. **Debug control visibility:** Set developer-only mock controls to `IsVisible="False"` initially in XAML and enable them in Debug code. Keep accurate preview status visible in both builds.
4. **Themes, keyboard, and layout checks:** Verify both **Light** and **Dark** themes, keyboard traversal, layered `Escape` dismissal, and responsive sizing across `768×432`–`960×540` (and wide `1160+px` layouts).
5. **Memory & lifecycle hygiene:** Follow [`DEVELOPMENT_GUIDE.md#memory-and-lifecycle-hygiene`](./DEVELOPMENT_GUIDE.md#memory-and-lifecycle-hygiene)—pair `AttachedToVisualTree` / `DetachedFromVisualTree` subscriptions in views, detach handlers in `OnClosed` on windows/dialogs, cancel/dispose timers and `CancellationTokenSource` instances deterministically, and never add UI-thread `GC.Collect()` calls.
6. **Dependencies, assets & secrets:** Never commit API keys, credentials, or local machine paths (absolute drive/user-home paths or `file://` URIs). Prefer permissive dependencies (MIT/Apache-2.0/BSD/ISC) and record exact package versions, SPDX licenses, and Windows `x64`/`ARM64` compatibility in [`./ARCHITECTURE.md`](./ARCHITECTURE.md). Keep bundled Inter OFL (`RESOURCES/Font/inter/OFL.txt`) and static Lucide notices (`LUCIDE-LICENSE.txt`) intact.
7. **Sync docs in the same PR:** Update affected docs ([`./DEVELOPMENT_GUIDE.md`](./DEVELOPMENT_GUIDE.md), [`./DESIGN.md`](./DESIGN.md), [`./COPY.md`](./COPY.md), [`./API.md`](./API.md), [`./TODO.md`](./TODO.md), [`./CHANGELOG.md`](./CHANGELOG.md)) using relative `./` links. **Never** add internal developer links or notes into [`./TERMS.md`](./TERMS.md).

8. **Adding models or provider integrations:** Follow the [model implementation guide](./MODEL_IMPLEMENTATION_GUIDE.md) for manifest rules and provider disclosures. Tier 2 adapters use version `0.1.0` of [`DeskMate.Contracts` on NuGet](https://www.nuget.org/packages/DeskMate.Contracts) and target `net10.0`. Use the [adapter project reference snippet](./MODEL_IMPLEMENTATION_GUIDE.md#install-the-adapter-sdk).

---

## Security Checklist for PRs

- Keep API keys, tokens, and captured content out of `settings.json`, manifests, logs, and diagnostic strings.
- Preserve the `ICaptureScopeGuard` handle/PID boundary and `#if DEBUG` gating for developer controls.
- Validate untrusted inputs and URLs at the appropriate boundary and exercise the rejection paths in tests.
- Keep provider extensions declarative and exclude unreviewed binary plug-ins.
- Report vulnerabilities privately through the process in [Security & Privacy](./SECURITY.md#reporting-a-vulnerability-private-disclosure).

## Issues vs. Discussions

- **Issues & PRs:** Pick a **`good first issue`** or **`help wanted`** task from [`./TODO.md`](./TODO.md) or propose a focused fix via the `.github/ISSUE_TEMPLATE/` forms.
- **GitHub Discussions (RFCs):** Open a Discussion before writing code for open architectural choices—such as Phase 4 installer tooling, credential vault contracts, `Windows.Graphics.Capture` + overlay testing, or Phase 7 Ubuntu Wayland/X11 integration.

## Licensing of Contributions

By submitting a pull request or contribution, you agree that your contribution is licensed under **Apache-2.0** ([`./LICENSE`](./LICENSE)). Only contribute code, icons, or assets you have the legal right to provide.

## Versioning and release workflow

[`./VERSION`](./VERSION) is the single source of truth holding plain numeric `MAJOR.MINOR.PATCH` (`0.1.0`, read by [`./Directory.Build.props`](./Directory.Build.props)). Add the `v` prefix only in user-facing UI/notes and Git tags (`vX.Y.Z`):

- **PATCH** (`0.1.0` → `0.1.1`): backward-compatible bug fixes and polish.
- **MINOR** (`0.1.1` → `0.2.0`): backward-compatible features and enhancements.
- **MAJOR** (`0.x.x` → `1.0.0`): first stable release and breaking changes thereafter.

Record notable changes under `[Unreleased]` in [`./CHANGELOG.md`](./CHANGELOG.md) (Keep a Changelog format), update `VERSION` alongside release notes, verify signed/hashed x64 & ARM64 artifacts and third-party SBOM/notices before publishing binaries, and tag annotated releases cleanly (`git tag -a vX.Y.Z -m "Release vX.Y.Z"`). See [`./DEVELOPMENT_GUIDE.md#feature-1--manual-check-for-updates-iupdatecheckservice`](./DEVELOPMENT_GUIDE.md#feature-1--manual-check-for-updates-iupdatecheckservice) for the planned GitHub Actions `latest.json` release flow.

## Task brief template

Use this bounded brief format when scoping tasks for contributors or coding agents:

```text
Phase and goal:
Allowed work/files:
Canonical requirements to follow:
Out of scope:
Acceptance criteria:
Verification requested:
Documentation to update:
```
