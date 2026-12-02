# DeskMate Model Implementation Guide

> [Overview](./README.md) · [Architecture](./ARCHITECTURE.md) · [API & Registry](./API.md) · [Development Guide](./DEVELOPMENT_GUIDE.md) · [Contributing](./CONTRIBUTING.md) · [Tasks](./TODO.md)

**Scope & baseline (`v0.1.0`):** The schemas, domain models (`ProviderCatalogEntry`, `ModelCatalogEntry`, `ExtendedThinkingLevel`), `IModelCatalogService`, flattened `Model > Installed` UI, and synchronized `SettingsView` selector described in this guide are active in `v0.1.0`. Live network downloads, disk loading from `%LocalAppData%\DeskMate\providers\`, and runtime provider adapters remain **Planned (Phase 4/5 Blueprint)** and stay disabled until owner UI-lock approval.

---

## 1. How DeskMate Models Work

DeskMate separates **catalog metadata & UI presentation** from **network transport** and **credentials** across three clean layers:

| Layer | Responsibility | Key Types |
|---|---|---|
| [`DeskMate.Domain`](./src/DeskMate.Domain/DeskMate.Domain.csproj) | OS-agnostic immutable schemas | [`ProviderCatalogEntry`](./src/DeskMate.Domain/MockCatalog.cs), [`ModelCatalogEntry`](./src/DeskMate.Domain/MockCatalog.cs), [`ExtendedThinkingLevel`](./src/DeskMate.Domain/MockCatalog.cs), `ProviderOrigin`, `ProviderInstallState` |
| [`DeskMate.Application`](./src/DeskMate.Application/DeskMate.Application.csproj) | Catalog & state synchronization | [`IModelCatalogService`](./src/DeskMate.Application/Catalog/IModelCatalogService.cs), [`MockUiStateStore`](./src/DeskMate.Application/MockUiStateStore.cs) (`InstalledModels`, guaranteed valid default fallback) |
| [`DeskMate.App`](./src/DeskMate.App/DeskMate.App.csproj) | Provider-neutral UI views & composition root | [`AppServices`](./src/DeskMate.App/AppServices.cs), [`ModelView`](./src/DeskMate.App/Views/ModelView.axaml.cs), [`SettingsView`](./src/DeskMate.App/Views/SettingsView.axaml.cs), [`HomeView`](./src/DeskMate.App/Views/HomeView.axaml.cs), [`ProviderDisclosureDialog`](./src/DeskMate.App/Views/Dialogs/ProviderDisclosureDialog.axaml), [`ApiKeySetupDialog`](./src/DeskMate.App/Views/Dialogs/ApiKeySetupDialog.axaml) |

### Automatic UI Propagation

When a provider is installed, updated, or removed via `IModelCatalogService`:

1. **`Model > Installed` (`ModelView`):** Renders every model from every installed provider (pre-installed and registry plug-ins alike) in **one flat list** without provider separator headers. Cards whose provider supports lifecycle actions expose compact `Update` (`UpdateAvailable`) and `Remove` (`ProviderOrigin.Registry`) controls inline on the card.
2. **Two-Way Sync (`SettingsView`):** `MockUiStateStore` maintains a flat `InstalledModels` list and notifies subscribers on `CatalogChanged` and `SettingsChanged`. `SettingsView` dynamically rebuilds its **Default model** dropdown (`DefaultModelSelector`) directly from `InstalledModels`—selecting a model in `ModelView` updates `SettingsView` immediately, and picking a model in `SettingsView` updates `ModelView` (and prompts `ThinkingLevelDialog` when `SupportedExtendedThinkingLevels.Count > 0`).
3. **Guaranteed Valid Default Fallback:** If at least one model is installed and `SelectedModelId` is unset or removed, `MockUiStateStore` automatically selects the first valid installed model (and resets to `null` only when zero installed models remain).
4. **Preflight & Credentials (`HomeView` & `ApiKeySetupDialog`):** Unconfigured providers automatically appear in **Set up API key**, trigger provider-specific privacy confirmation in `ProviderDisclosureDialog`, and invalidate prior disclosure acknowledgements when keys change or providers are removed.

---

## 2. Path 1 — Declarative JSON Provider Manifest (Recommended)

Over **90%** of hosted HTTP and local-inference model providers fit **Tier 1 declarative JSON manifests**. Manifests contain **no executable code**—DeskMate pairs JSON metadata with one of its audited built-in protocol adapters (`protocolAdapter`):

| `protocolAdapter` | Wire Protocol / Auth Pattern | Intended Providers |
|---|---|---|
| `openai-compatible` | `POST {baseUrl}/chat/completions` (SSE streaming, vision image parts, `Authorization: Bearer <key>`) | OpenAI, OpenRouter, Groq, Together, Mistral, Groq-compatible endpoints |
| `anthropic-messages` | `POST {baseUrl}/messages` (`x-api-key` + `anthropic-version`, SSE deltas, thinking budget blocks) | Anthropic Claude API and compliant Anthropic-protocol endpoints |
| `google-gemini` | `POST {baseUrl}/models/{model}:streamGenerateContent` (`x-goog-api-key`, multimodal parts, thinking config) | Google Gemini Developer API (REST/SSE) |
| `ollama-local` | Localhost loopback HTTP (`http://127.0.0.1:11434` / `http://localhost:11434`, optional empty credential) | Local Ollama vision/text models on Windows/Linux |

> **Security note:** Built-in adapters resolve endpoints strictly from reviewed manifest/adapter hosts. DeskMate rejects non-HTTPS remote URLs (except loopback HTTP reserved exclusively for `ollama-local`) to prevent SSRF and credential leaks.

### Manifest Schema (`<provider-id>.json`)

Every provider manifest aligns with [`ProviderCatalogEntry`](./src/DeskMate.Domain/MockCatalog.cs) and [`ModelCatalogEntry`](./src/DeskMate.Domain/MockCatalog.cs):

| Field | Required | Type | Notes |
|---|---|---|---|
| `id` | Yes | `string` | Stable lowercase slug (`^[a-z0-9-]+$`), e.g. `acme-vision`. Never reuse IDs across unrelated vendors. |
| `displayName` | Yes | `string` | User-facing provider label shown in cards, disclosures, and **Set up API key**. |
| `manifestVersion` | Yes | `string` | Numeric `MAJOR.MINOR.PATCH` string (`"1.0.0"`). Bump on every manifest change. |
| `minAppVersion` | Yes | `string` | Minimum DeskMate version required (e.g., `"0.1.0"` or `"1.0.0"`). |
| `protocolAdapter` | Yes | `string` | One of `openai-compatible`, `anthropic-messages`, `google-gemini`, `ollama-local` (or reviewed custom adapter ID in Path 2). |
| `baseUrl` | Yes | `string` | Fixed HTTPS API root (e.g., `https://api.example.test/v1`). No user-editable arbitrary URLs. |
| `authHeader` | Yes | `string` | Header name carrying the user's API key (`"Authorization"`, `"x-api-key"`, `"x-goog-api-key"`). Empty for keyless local `ollama-local`. |
| `authScheme` | Conditional | `string` | Token prefix such as `"Bearer"` when `authHeader` is `Authorization`; omit or `""` otherwise. |
| `termsUrl` | Yes | `string` | Direct HTTPS link to the provider's official Terms of Service / API terms displayed in `ProviderDisclosureDialog`. |
| `summary` | Yes | `string` | Concise one-sentence summary shown on cards in `Model > Browse`. |
| `models` | Yes | `array` | Non-empty list of model objects (schema below). |

Each item in `models[]` maps directly to `ModelCatalogEntry`:

| Field | Required | Type | Notes |
|---|---|---|---|
| `id` | Yes | `string` | Exact provider/catalog model identifier (`"acme-vision-pro"`). Keep stable once released. |
| `displayName` | Yes | `string` | Concise display label shown in `ModelView` cards and `SettingsView` dropdown. |
| `description` | Yes | `string` | One concise sentence describing intended guidance use cases. |
| `isRecommended` | Optional | `bool` | Highlights at most one primary balanced choice per provider (`false` by default). |
| `capabilities` | Yes | `string[]` | Human-readable capability badges (e.g., `["Text", "Vision", "Streaming", "Extended reasoning"]`). |
| `supportedExtendedThinkingLevels` | Optional | `string[]` | Subset of `["Low", "Medium", "High"]`; omit or `[]` if the model has no thinking-budget toggle. |
| `defaultExtendedThinkingLevel` | Conditional | `string` | Required whenever `supportedExtendedThinkingLevels` is non-empty; must belong to that array. |

### Full Multi-Model Example (`acme-ai.json`)

```json
{
  "id": "acme-ai",
  "displayName": "Acme AI",
  "manifestVersion": "1.0.0",
  "minAppVersion": "0.1.0",
  "protocolAdapter": "openai-compatible",
  "baseUrl": "https://api.acme-ai.example.test/v1",
  "authHeader": "Authorization",
  "authScheme": "Bearer",
  "termsUrl": "https://acme-ai.example.test/legal/api-terms",
  "summary": "Fast screen vision and deep reasoning models compatible with DeskMate's OpenAI adapter.",
  "models": [
    {
      "id": "acme-guided-reasoner",
      "displayName": "Acme Guided Reasoner",
      "description": "High-accuracy multimodal model for multi-step screen troubleshooting with adjustable thinking.",
      "isRecommended": true,
      "capabilities": ["Text", "Vision", "Streaming", "Extended reasoning"],
      "supportedExtendedThinkingLevels": ["Low", "Medium", "High"],
      "defaultExtendedThinkingLevel": "Low"
    },
    {
      "id": "acme-flash-assist",
      "displayName": "Acme Flash Assist",
      "description": "Low-latency vision assistant optimized for quick UI questions without extra thinking overhead.",
      "isRecommended": false,
      "capabilities": ["Text", "Vision", "Streaming"],
      "supportedExtendedThinkingLevels": [],
      "defaultExtendedThinkingLevel": null
    }
  ]
}
```

### Registry `index.json` Format (Static Deployment)

The CI pipeline in `deskmate-providers` publishes a top-level `index.json` summarizing available manifests and pinning exact SHA-256 hashes (see [`./API.md#git-backed-registry-workflow`](./API.md#git-backed-registry-workflow)):

```json
{
  "schemaVersion": 1,
  "generatedAtUtc": "2027-01-31T12:00:00Z",
  "providers": [
    {
      "id": "acme-ai",
      "displayName": "Acme AI",
      "manifestVersion": "1.0.0",
      "minAppVersion": "0.1.0",
      "protocolAdapter": "openai-compatible",
      "manifestUrl": "https://providers.example.test/providers/acme-ai.json",
      "sha256": "<64-hex-lowercase-sha256-of-acme-ai.json>",
      "termsUrl": "https://acme-ai.example.test/legal/api-terms",
      "modelCount": 2,
      "capabilities": ["Text", "Vision", "Streaming", "Extended reasoning"]
    }
  ]
}
```

---

## 3. Path 2 — Custom Protocol Adapter (Planned Phase 5 C# Architecture)

Choose Path 2 **only** when the provider uses a non-standard wire protocol that none of DeskMate's built-in declarative adapters handle—for example, bidirectional WebSockets (such as Gemini Live API), custom binary audio/video multiplexing, or stateful server-sent handshakes.

> **Important boundary:** Compiled external `.dll` plugins via `AssemblyLoadContext` remain **deferred and unapproved** for MVP (see [`./API.md#tier-2--deferred-compiled-net-dll-plugins`](./API.md#tier-2--deferred-compiled-net-dll-plugins)). Custom C# adapters ship as reviewed first-party source modules inside official DeskMate releases.

### Implementation Rules for Custom C# Adapters

1. **OS-agnostic contract in `DeskMate.Application`:** Keep UI (`DeskMate.App`) and domain (`DeskMate.Domain`) completely free of vendor code. Define and implement provider logic strictly behind Application adapter contracts registered in [`AppServices`](./src/DeskMate.App/AppServices.cs).
2. **Pooled HTTP & Socket Reuse (Zero Per-Turn Sockets):** Accept a shared/injected `HttpClient` (configured with pooled connection lifetimes) or manage long-lived `ClientWebSocket` lifecycles deterministically per session. Never instantiate `new HttpClient()` per capture turn.
3. **Strict Frame, Buffer & CTS Disposal:** Capture frames (`Windows.Graphics.Capture`), encoded PNG/JPEG byte arrays/streams, audio buffers, and session `CancellationTokenSource` instances must be disposed immediately in `using` / `finally` blocks so continuous sessions maintain a flat memory footprint.
4. **Cancellation & No Silent Retry:** Respect the `CancellationToken` passed by `ISessionCoordinator` / `MockSessionCoordinator`. On network drops or HTTP `401`/`429`/`5xx`, map to typed recoverable errors without auto-retrying media frames behind the user's back.
5. **Strict Log & Exception Redaction:** Strip `Authorization`, `x-api-key`, and query-string secrets from exceptions and diagnostics. Never log raw images, audio chunks, prompts, or model output streams.
6. **Dependency & Architecture Audit:** Prefer built-in `.NET 10` (`System.Net.Http`, `System.Net.WebSockets`, `System.Text.Json`). Before proposing any new NuGet package, record exact version, SPDX license, transitive/native assets, and Windows `x64` + `win-arm64` support in [`./ARCHITECTURE.md`](./ARCHITECTURE.md).

---

## 4. Security, Legal & Privacy Rules (Mandatory Gate)

Every provider implementation (Path 1 manifest or Path 2 adapter) must preserve DeskMate's non-negotiable user guarantees:

- **Direct BYOK only — Zero hardcoded or plaintext credentials:** Manifests declare *metadata* (`authHeader`, `authScheme`) only. Actual keys are collected strictly via `ApiKeySetupDialog` / Installer setup and stored in the **OS Credential Store** (`Windows Credential Manager` / `Linux Secret Service` in Phase 4). Never store keys inside manifest JSON, `settings.json`, `registry-cache.json`, SQLite, or environment files.
- **Automatic `ProviderDisclosureDialog` Enforcement:** Every manifest **must** supply an accurate official `termsUrl`. Whenever a user selects a model under a new provider/policy revision or modifies its API key, DeskMate clears prior consent receipts and requires explicit confirmation of recipient, active capture/mic modalities, data-use/retention caveats, and provider terms before transmitting data.
- **Onboarding & Policy Review (`18+`):** Before shipping a new provider manifest or adapter, document official docs, fixed API hostnames, billing/free-tier training policy, human-review policy, region/age limits (`18+` adult requirement), and key-validation charge behavior in [`./API.md`](./API.md). Providers with unresolved eligibility stay unavailable.
- **Untrusted Guided-Only Output:** Model output is strictly advisory text/guidance rendered inside DeskMate. Adapters must never expose local shell execution, filesystem writes, OS automation, or browser-control tools to remote models in the MVP.

---

## 5. Local Development & Testing Workflow

### Staging Local Provider Manifests (`%LocalAppData%\DeskMate\providers\`)

- **Planned runtime directory (Phase 5 `RemoteModelCatalogService`):**
  ```text
  %LocalAppData%\DeskMate\
  ├── settings.json                     (User preferences & window/overlay placement — non-secret only)
  ├── registry-cache.json               (Planned: cached remote index.json + HTTP ETag)
  └── providers\
      └── <provider-id>.json          (Planned: SHA-256 verified Tier 1 provider manifests)
  ```
- **Testing in `v0.1.0` today (Mock-only Phase 3):** Disk loading from `%LocalAppData%\DeskMate\providers\` is intentionally inactive while live networking is gated for Phase 5. To prototype and test a manifest end-to-end against `ModelView`, `SettingsView`, `HomeView`, `ApiKeySetupDialog`, and `MockUiStateStore` locally today:
  1. Add your candidate `ProviderCatalogEntry` / `ModelCatalogEntry` in a local test fixture (for example in [`MockCatalog.cs`](./src/DeskMate.Domain/MockCatalog.cs) on a local feature branch or directly inside a test constructing `new MockModelCatalogService(...)`).
  2. Build and run the full solution tests across Debug & Release:
     ```powershell
     dotnet restore DeskMate.sln
     dotnet build DeskMate.sln -c Debug --no-restore -p:RestoreLockedMode=true
     dotnet build DeskMate.sln -c Release --no-restore -p:RestoreLockedMode=true
     dotnet test DeskMate.sln -c Release --no-build -p:RestoreLockedMode=true
     ```
  3. Launch the desktop app locally and verify all affected surfaces visually in **Light** and **Dark** themes at both `768×432` (compact) and `960×540` (standard):
     - **`Model` > `Installed`**: Your model card renders cleanly in the single flat list without duplicate provider section headers, with `Recommended`, capability badges, and `ExtendedThinkingLevel` pills aligned cleanly.
     - **`Model` > `Browse`**: Provider summary, version badge, `termsUrl` indicator, and `Download` / `Remove` state transitions work smoothly.
     - **`Settings` > `Default model`**: Dropdown updates immediately when providers install/update/remove, syncs bidirectionally with `ModelView`, and persists cleanly across restarts via `%LocalAppData%\DeskMate\settings.json`.
     - **Dialogs**: `ThinkingLevelDialog` opens if `supportedExtendedThinkingLevels` is populated; `ApiKeySetupDialog` lists the provider cleanly; `ProviderDisclosureDialog` displays `DisplayName` and `termsUrl` before mock connection.

---

## 6. Submitting to the Official DeskMate Registry / Repository

Before opening a PR (to `deskmate-providers` once live in Phase 5, or proposing an adapter RFC in `DeskMate`):

- [ ] Manifest validates against JSON schema (`id` slug uniqueness, valid `manifestVersion` SemVer, `minAppVersion`).
- [ ] `baseUrl` uses `https://` (`http://127.0.0.1` / `localhost` allowed exclusively for `ollama-local`) matching the vendor's official endpoint.
- [ ] `termsUrl` uses `https://` and links directly to the provider's official API terms; vendor privacy/training/human-review/age (`18+`) behavior is reviewed and summarized accurately in [`./API.md`](./API.md).
- [ ] Zero real API keys, bearer tokens, private URLs, or personal machine paths appear anywhere in manifests, code, screenshots, or tests.
- [ ] Extended Thinking levels (`supportedExtendedThinkingLevels` + `defaultExtendedThinkingLevel`) and capability chips (`Vision`, `Text`, `Streaming`, `Extended reasoning`) accurately match the provider model's verified specification.
- [ ] All unit and headless UI tests (`DeskMate.UnitTests` + `DeskMate.UiTests`) pass in `Release` with zero warnings (`dotnet test DeskMate.sln -c Release -p:RestoreLockedMode=true`).
- [ ] If adding a Path 2 C# adapter: source stays cleanly isolated behind Application ports, passes memory/disposal hygiene review (pooled HTTP/socket reuse, zero UI-thread leaks), adds zero unapproved dependencies, and documents portability across `x64` / `win-arm64` / Linux in [`./ARCHITECTURE.md`](./ARCHITECTURE.md).
