# DeskMate

> **Status:** `v0.1.0` · Windows Credential Manager, SQLite History, local Windows Graphics Capture, and verified registry downloads are implemented. Provider-specific release reviews are tracked in the registry.

DeskMate is a **bring-your-own-key (BYOK)** Windows desktop app for guided, visual assistance. Bring authorized API credentials from a supported provider to learn how its models behave, test integrations, or use supported models in practical workflows your account and the provider's terms allow.

[DeskMate Registry](https://github.com/niyaazshaikhh/deskmate-registry) is the separate repository for provider and model integrations. Developers can study their API calls, contribute support to DeskMate, or adapt integrations for another host that supports the format, subject to applicable licensing and provider terms.

## Browse and use models

1. **Browse models** in **Model → Browse**. DeskMate reads the public registry catalog and shows provider cards with model counts, capabilities, and integration source links when available. Browsing requires no provider key.
2. **Add an integration** using **Download**. DeskMate verifies and installs the provider's manifest and, when present, its signed adapter. A listing or installation grants no model access.
3. **Use a model** after adding a key in **Settings → Set up API key**. Saving the key is local. Starting a live session contacts the selected provider. After the required disclosure and capture consent, that integration sends supported prompts, screen frames, or microphone audio. Provider charges can apply.

Keep API keys out of commits, issues, screenshots, logs, and shared configuration. Check your provider's account permissions, billing, and intended-use rules before starting. [How the registry and sessions work](./API.md#using-the-provider-registry) · [Provider-specific reviews](https://github.com/niyaazshaikhh/deskmate-registry/blob/main/docs/PROVIDER_REVIEWS.md)

<!-- Add docs/media/deskmate-demo.gif (15s walkthrough) and Light/Dark screenshots before public announcement -->

> **Related docs:** [Architecture](./ARCHITECTURE.md) · [Development guide](./DEVELOPMENT_GUIDE.md) · [API & provider registry](./API.md) · [Model guide](./MODEL_IMPLEMENTATION_GUIDE.md) · [Design spec](./DESIGN.md) · [Contributing](./CONTRIBUTING.md) · [Security policy](./SECURITY.md) · [Tasks](./TODO.md)

---

## Why DeskMate

- **Borderless Avalonia Shell:** Custom `16:9` desktop chrome (`768×432` minimum to `960×540` design frame, `100%–150%` DPI scaling) with **System / Light / Dark** theming, an unowned draggable status overlay (`SessionOverlayWindow`), and configurable **Hide to tray** background residency.
- **Fast Reduced-Motion-Aware Motion System:** Centralized GPU-composited transitions (`70–160ms` `Opacity` / `TransformOperations`) under [`./src/DeskMate.App/Motion/`](./src/DeskMate.App/Motion/MotionTokens.cs) that automatically honor Windows `SPI_GETCLIENTAREAANIMATION` and reduced-motion preferences.
- **Local preferences:** DeskMate saves UI preferences, window bounds, and overlay position on-device.

## Security & Privacy

- The picker renders thumbnails on-device. A window session locks to its selected `(HWND, PID)`. Losing that target ends sharing with no fallback to another window or the full screen.
- The app's session paths have no DeskMate analytics or crash uploader and do not save transcripts or captured media. History keeps 90 days of local operational session metadata and excludes window titles and process names. Providers handle data they receive under their own policies.
- The first session with a model requires its provider disclosure. DeskMate remembers that choice for the provider/model pair and clears it when that provider’s credential changes.
- Provider manifests use declarative JSON and reviewed adapters. The MVP excludes unreviewed third-party DLLs.
- Windows builds store API keys in Windows Credential Manager. The installer preview discards key drafts. The current registry adapters connect directly to their provider APIs. [Credential, network, and diagnostic boundaries](./API.md#credentials-and-validation)

[Current safeguards, planned live controls, and private reporting](./SECURITY.md)

---

## Quick Start (3 Commands)

**Prerequisites:**
- Windows 11 (`build 26100+` on an actively serviced x64 or ARM64 release)
- **.NET 10 SDK** (`10.0.404` pinned via [`./global.json`](./global.json); targets `net10.0`)

```powershell
git clone https://github.com/niyaazshaikhh/deskmate.git deskmate && cd deskmate
dotnet test DeskMate.sln -c Release
dotnet run --project src/DeskMate.App/DeskMate.App.csproj
```

Debug adds developer-only state switchers and shortcuts for the installer (`Ctrl+Shift+F12`) and tray (`Ctrl+Shift+F11`) previews.

---

## Develop a provider adapter

For a Tier 2 adapter targeting `net10.0`, add this `PackageReference` inside an `<ItemGroup>` in the adapter project. Use version `0.1.0` of [`DeskMate.Contracts` on NuGet](https://www.nuget.org/packages/DeskMate.Contracts).

```xml
<PackageReference ExcludeAssets="runtime" Include="DeskMate.Contracts" PrivateAssets="all" Version="0.1.0"/>
```

`ExcludeAssets="runtime"` keeps `DeskMate.Contracts.dll` out of the adapter output so the plug-in uses the host’s shared assembly. `PrivateAssets="all"` prevents NuGet from passing the contracts dependency to consumers of the adapter. [Adapter authoring guide](./MODEL_IMPLEMENTATION_GUIDE.md#install-the-adapter-sdk)

---

## Project Structure

```text
deskmate/
├── src/
│   ├── DeskMate.Domain/         OS-agnostic models (Settings, History, Session, MockCatalog, Catalog manifests, Updates)
│   ├── DeskMate.Application/    Ports (ICredentialVault, IUpdateCheckService, IModelCatalogService, IModelProtocolAdapterRegistry, IUserPreferencesStore, IGlobalHotkeyService, IWindowPickerService),
│   │                            ProviderManifestValidator, MockProtocolAdapter, MockUiStateStore (InstalledModels, ModelOptions & fallback), MockSessionCoordinator
│   └── DeskMate.App/            Avalonia 12.2 UI shell, AppServices composition root, Capture/ (WindowsWindowPickerService),
│                                Credentials/ (WindowsCredentialVault), Hotkeys/ (WindowsGlobalHotkeyService), 6 primary views, 6 modals, Motion/, previews
├── tests/
│   ├── DeskMate.UnitTests/      xUnit v3 + Microsoft Testing Platform suite
│   └── DeskMate.UiTests/        Avalonia.Headless.XUnit UI smoke & layout tests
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
| Security | [`./SECURITY.md`](./SECURITY.md) | Current safeguards, planned live controls, and private vulnerability reporting |
| Roadmap & Log | [`./DEVELOPMENT_GUIDE.md`](./DEVELOPMENT_GUIDE.md) | Active phase, UI-lock gate, open decisions, `$0` architecture blueprint, progress log |
| Technical Design | [`./ARCHITECTURE.md`](./ARCHITECTURE.md) | Module graph, threat model, Windows portability checklist, Linux plan |
| API & Registry | [`./API.md`](./API.md) | Provider contract, disclosure rules, Tier 1 JSON manifest schema |
| Model Guide | [`./MODEL_IMPLEMENTATION_GUIDE.md`](./MODEL_IMPLEMENTATION_GUIDE.md) | Step-by-step walkthrough for Tier 1 manifests, Tier 2 adapter authoring, testing & PR checklist |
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
- **Start contributing:** Pick a starter **`good first issue`** or **`help wanted`** task. Discuss new subsystem adapters before implementation and follow the active phase gates. [Contributor guide](./CONTRIBUTING.md) · [Tasks](./TODO.md)
