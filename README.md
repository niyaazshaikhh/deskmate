# DeskMate

> **Status:** `v0.1.0` — UI & Modular Architecture Baseline (`Phase 3` awaiting owner review; mock-only). Core OS and AI provider integrations (`Phase 4/5`) are open for community implementation.

A **privacy-first, provider-neutral BYOK (Bring Your Own Key)** desktop workspace built with **C# / .NET 10 LTS** and **Avalonia 12.2** for guided, visual assistance over your screen.

<!-- Add docs/media/deskmate-demo.gif (15s walkthrough) and Light/Dark screenshots before public announcement -->

> **Related docs:** [Architecture](./ARCHITECTURE.md) · [Development guide](./DEVELOPMENT_GUIDE.md) · [API & provider registry](./API.md) · [Model guide](./MODEL_IMPLEMENTATION_GUIDE.md) · [Design spec](./DESIGN.md) · [Contributing](./CONTRIBUTING.md) · [Security policy](./SECURITY.md) · [Tasks](./TODO.md)

---

## Why DeskMate

- **BYOK Privacy-First Design (18+):** Supply your own API keys for reviewed providers—no DeskMate accounts, middleman relays, or usage telemetry. The first session with each model confirms its provider disclosure. Later starts reuse that local acknowledgement and still require source selection and any required OS consent. Operational session history (`90`-day retention) excludes screenshots, prompts, audio, and keys.
- **Borderless Avalonia Shell:** Custom `16:9` desktop chrome (`768×432` minimum to `960×540` design frame, `100%–150%` DPI scaling) with **System / Light / Dark** theming, an unowned draggable status overlay (`SessionOverlayWindow`), and configurable **Hide to tray** background residency.
- **Fast Reduced-Motion-Aware Motion System:** Centralized GPU-composited transitions (`70–160ms` `Opacity` / `TransformOperations`) under [`./src/DeskMate.App/Motion/`](./src/DeskMate.App/Motion/MotionTokens.cs) that automatically honor Windows `SPI_GETCLIENTAREAANIMATION` and reduced-motion preferences.
- **Local JSON Preferences Persistence:** Atomic, debounced on-device settings (`schemaVersion: 1`) stored at `%LocalAppData%\DeskMate\settings.json` for UI preferences, window bounds, and overlay position—strictly excluding API keys and session content.
- **Planned `$0`-Cost Distribution & Modular Provider Registry:** Architecture ports [`IUpdateCheckService`](./src/DeskMate.Application/Updates/IUpdateCheckService.cs) and [`IModelCatalogService`](./src/DeskMate.Application/Catalog/IModelCatalogService.cs) are mock-wired today via [`AppServices`](./src/DeskMate.App/AppServices.cs) (zero network calls) so contributors can plug in GitHub Releases + Cloudflare/GitHub Pages static update manifests (`latest.json`) and SHA-256-verified declarative JSON provider manifests (`index.json`) in Phase 4/5. See [`./DEVELOPMENT_GUIDE.md`](./DEVELOPMENT_GUIDE.md#planned-0-distribution--extensibility-architecture-phase-45-blueprint) and [`./API.md`](./API.md#modular-provider-registry--plugin-architecture-planned).

---

## Quick Start (3 Commands)

**Prerequisites:**
- Windows 11 (`build 26100+` on an actively serviced x64 or ARM64 release)
- **.NET 10 SDK** (`10.0.404` pinned via [`./global.json`](./global.json); targets `net10.0`)

```powershell
git clone <repo-url> deskmate && cd deskmate
dotnet test DeskMate.sln -c Release
dotnet run --project src/DeskMate.App/DeskMate.App.csproj
```

- **Launches the mock-only Avalonia shell** (`308` passing Release tests: `280` across `19` files in `tests/DeskMate.UnitTests` plus `28` headless UI smoke & layout tests in `tests/DeskMate.UiTests`).
- Debug-only mock state switchers and preview shortcuts (`Ctrl+Shift+F12` installer preview, `Ctrl+Shift+F11` tray preview) are compiled behind `#if DEBUG` and omitted from `Release` builds.
- Note: [`./live_desktop.py`](./live_desktop.py) is an unverified standalone prototype kept only for historical context; it is not the production `.NET` application or approved architecture.

---

## Project Structure

```text
deskmate/
├── src/
│   ├── DeskMate.Domain/         OS-agnostic models (Settings, History, Session, MockCatalog, Catalog manifests, Updates)
│   ├── DeskMate.Application/    Ports (IUpdateCheckService, IModelCatalogService, IModelProtocolAdapterRegistry, IUserPreferencesStore, IGlobalHotkeyService, IWindowPickerService),
│   │                            ProviderManifestValidator, MockProtocolAdapter, MockUiStateStore (InstalledModels, ModelOptions & fallback), MockSessionCoordinator
│   └── DeskMate.App/            Avalonia 12.2 UI shell, AppServices composition root, Capture/ (WindowsWindowPickerService),
│                                Hotkeys/ (WindowsGlobalHotkeyService), 6 primary views, 6 modals (incl. WindowPickerDialog), Motion/, previews
├── tests/
│   ├── DeskMate.UnitTests/      xUnit v3 + Microsoft Testing Platform suite (280 tests across 19 files)
│   └── DeskMate.UiTests/        Avalonia.Headless.XUnit UI smoke & layout tests (28 tests)
├── RESOURCES/                   Supplied DeskMate marks, Inter OFL fonts, refined SVGs & UI sketches
├── .github/                     Windows CI workflow, issue forms, and pull request template
├── global.json                  Pins .NET SDK 10.0.404 and Microsoft Testing Platform
├── Directory.Build.props        Targets net10.0 and binds assembly version to VERSION (0.1.0)
├── Directory.Packages.props     Central NuGet versions and lock-file enforcement
└── DeskMate.sln                 Root .NET solution
```

---

## Minimum system requirements

Owner-approved target baseline for the planned Windows MVP (cross-publish verified; native ARM64 hardware and live OS subsystem tests remain Phase 4–6 gates):

| Component | Minimum / target |
|---|---|
| OS | Windows 11 version 24H2 (`build 26100`+) on an actively serviced release and edition (Ubuntu 24.04 LTS+ planned in Phases 7–8) |
| Architecture | 64-bit `x86_64` or `ARM64` |
| Processor | Dual-core 64-bit, `1.6 GHz` or faster |
| Memory | `4 GB` RAM minimum; `8 GB` recommended |
| Storage | ~`250 MB` free for app and local metadata |
| Display | `1280×720` minimum (`100%–150%` DPI scaling), responsive `16:9` layout from `768×432` to `960×540` |
| Runtime & Install | Bundled or standard `.NET 10` Desktop Runtime; per-user `%LocalAppData%\Programs\DeskMate` (no admin elevation) |

---

## Documentation Map

| Area | Document | Purpose |
|---|---|---|
| Onboarding | [`./CONTRIBUTING.md`](./CONTRIBUTING.md) | Verification commands, clean boundaries, hygiene rules, versioning |
| Security | [`./SECURITY.md`](./SECURITY.md) | Private vulnerability reporting, BYOK vault & SHA-256 verification rules |
| Roadmap & Log | [`./DEVELOPMENT_GUIDE.md`](./DEVELOPMENT_GUIDE.md) | Active phase, UI-lock gate, open decisions, `$0` architecture blueprint, progress log |
| Technical Design | [`./ARCHITECTURE.md`](./ARCHITECTURE.md) | Module graph, threat model, Windows portability checklist, Linux plan |
| API & Registry | [`./API.md`](./API.md) | Provider contract, disclosure rules, Tier 1 JSON manifest schema |
| Model Guide | [`./MODEL_IMPLEMENTATION_GUIDE.md`](./MODEL_IMPLEMENTATION_GUIDE.md) | Step-by-step walkthrough for Tier 1 manifests, planned Tier 2 adapters, testing & PR checklist |
| UI & Tokens | [`./DESIGN.md`](./DESIGN.md) | Design tokens, motion architecture, scaling matrix, screen states |
| Copy Deck | [`./COPY.md`](./COPY.md) | Canonical UI labels, disclosures, error strings |
| UI Reference Notes | [`./RESOURCES/UI/deskmate_ui_context.md`](./RESOURCES/UI/deskmate_ui_context.md) | Screen behavior notes paired with SVG concept samples |
| Product Spec | [`./DeskMate_Context.md`](./DeskMate_Context.md) | Canonical product rules, privacy policies, acceptance criteria |
| Agent Rules | [`./AGENTS.md`](./AGENTS.md) | Repository rules for automated coding agents |
| Task Tracker | [`./TODO.md`](./TODO.md) | Open Phase 3–5 tasks and public launch checklist |
| Milestones | [`./ROADMAP.md`](./ROADMAP.md) & [`./CHANGELOG.md`](./CHANGELOG.md) | Phase sequence and Keep a Changelog history |
| Repo Index | [`./PROJECT_MAP.md`](./PROJECT_MAP.md) | Directory map and asset inventory |
| Legal Draft | [`./TERMS.md`](./TERMS.md) | **Bundled pre-release legal draft** displayed in installer step 2 (not approved legal text) |

---

## License & How to Contribute

- **License:** DeskMate-authored code and docs are licensed under **Apache-2.0** ([`./LICENSE`](./LICENSE)). Bundled Inter fonts retain their **SIL OFL 1.1** notice ([`./RESOURCES/Font/inter/OFL.txt`](./RESOURCES/Font/inter/OFL.txt)), and static Lucide icon geometries retain **ISC / MIT** notices ([`./src/DeskMate.App/Assets/Icons/LUCIDE-LICENSE.txt`](./src/DeskMate.App/Assets/Icons/LUCIDE-LICENSE.txt)).
- **Start contributing:** Read [`./CONTRIBUTING.md`](./CONTRIBUTING.md), check [`./MODEL_IMPLEMENTATION_GUIDE.md`](./MODEL_IMPLEMENTATION_GUIDE.md) before implementing new models or providers, pick a starter **`good first issue`** or **`help wanted`** task from [`./TODO.md`](./TODO.md), and join **GitHub Discussions** before writing a new subsystem adapter. Once Phase 5 opens, adding a new OpenAI/Anthropic/Gemini-compatible provider will be as clean as submitting a **~30-line declarative JSON manifest** per [`./API.md`](./API.md#tier-1--declarative-json-provider-manifests).
