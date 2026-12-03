# DeskMate Model Implementation Guide

> [Overview](./README.md) · [Architecture](./ARCHITECTURE.md) · [API & Registry](./API.md) · [Security](./SECURITY.md) · [Development Guide](./DEVELOPMENT_GUIDE.md) · [Contributing](./CONTRIBUTING.md) · [Tasks](./TODO.md)

DeskMate provides manifest validation, verified collectible external pack loading, verified HTTPS remote registry & update checks, a flat `Model > Installed` list, synchronized model selection, and a zero-dependency [`DeskMate.Contracts`](./src/DeskMate.Contracts/DeskMate.Contracts.csproj) SDK (`tools/deskmate-registry-template/`). Phase 4 Milestone 1 adds Windows Credential Manager storage. Milestone 4 adds Gemini Live in Debug. Milestone 5 adds Windows voice playback and opt-in microphone capture. Milestone 6A decouples `DeskMate.App` from `DeskMate.Providers.GeminiLive` using `ExternalModelPackLoader` and `EcdsaAdapterPackVerifier`. Milestone 6B adds [`VerifiedHttpDownloader`](./src/DeskMate.Application/Network/VerifiedHttpDownloader.cs), [`RemoteModelCatalogService`](./src/DeskMate.Application/Catalog/RemoteModelCatalogService.cs), and [`RemoteUpdateCheckService`](./src/DeskMate.Application/Updates/RemoteUpdateCheckService.cs) (failing closed on placeholder `example.com` endpoints until production URLs/keys are pinned). Milestone 6D extracts external-adapter contracts into NuGet-packable [`DeskMate.Contracts`](./src/DeskMate.Contracts/DeskMate.Contracts.csproj) and adds [`tools/deskmate-registry-template/`](./tools/deskmate-registry-template/README.md). [Milestone record](./DEVELOPMENT_GUIDE.md#phase-4-milestone-6d--nuget-ready-deskmatecontracts-and-registry-template)

---

## 1. How DeskMate Models Work

DeskMate separates **external plugin contracts**, **domain rules**, **catalog/validation orchestration**, and **UI presentation** cleanly:

| Layer | Responsibility | Key Types |
|---|---|---|
| [`DeskMate.Contracts`](./src/DeskMate.Contracts/DeskMate.Contracts.csproj) | Zero-dependency, NuGet-packable external plugin SDK | [`IModelProtocolAdapter`](./src/DeskMate.Contracts/Providers/ModelProtocolContracts.cs), [`IModelSessionClient`](./src/DeskMate.Contracts/Providers/ModelProtocolContracts.cs), [`ProviderCatalogEntry`](./src/DeskMate.Contracts/Catalog/CatalogModels.cs), [`ModelCatalogEntry`](./src/DeskMate.Contracts/Catalog/CatalogModels.cs), [`ProviderManifest`](./src/DeskMate.Contracts/Catalog/ProviderManifestModels.cs), [`AdapterPackDescriptor`](./src/DeskMate.Contracts/Catalog/ProviderManifestModels.cs), [`ModelSessionContracts`](./src/DeskMate.Contracts/Session/ModelSessionContracts.cs), [`SessionFailureCode`](./src/DeskMate.Contracts/Session/SessionFailureCode.cs), [`Sha256Digest`](./src/DeskMate.Contracts/Updates/Sha256Digest.cs), [`ProviderEndpointPolicy`](./src/DeskMate.Contracts/Catalog/ProviderEndpointPolicy.cs) |
| [`DeskMate.Domain`](./src/DeskMate.Domain/DeskMate.Domain.csproj) | OS-agnostic host domain schemas | [`MockModelCatalog`](./src/DeskMate.Domain/MockCatalog.cs), [`RemoteRegistryIndex`](./src/DeskMate.Domain/Catalog/RemoteRegistryModels.cs), [`AppUpdateInfo`](./src/DeskMate.Domain/Updates/AppUpdateModels.cs), [`AppSettings`](./src/DeskMate.Domain/Settings.cs) |
| [`DeskMate.Application`](./src/DeskMate.Application/DeskMate.Application.csproj) | Catalog, validation, adapters & state synchronization | [`IModelCatalogService`](./src/DeskMate.Application/Catalog/IModelCatalogService.cs), [`ProviderManifestValidator`](./src/DeskMate.Application/Catalog/ProviderManifestValidator.cs), [`IModelProtocolAdapterRegistry`](./src/DeskMate.Application/Providers/ModelProtocolContracts.cs), [`ExternalModelPackLoader`](./src/DeskMate.Application/Catalog/ExternalModelPackLoader.cs), [`MockUiStateStore`](./src/DeskMate.Application/MockUiStateStore.cs) |
| [`DeskMate.App`](./src/DeskMate.App/DeskMate.App.csproj) | Provider-neutral UI views & composition root | [`AppServices`](./src/DeskMate.App/AppServices.cs), [`ModelView`](./src/DeskMate.App/Views/ModelView.axaml.cs), [`SettingsView`](./src/DeskMate.App/Views/SettingsView.axaml.cs), [`HomeView`](./src/DeskMate.App/Views/HomeView.axaml.cs), [`ProviderDisclosureDialog`](./src/DeskMate.App/Views/Dialogs/ProviderDisclosureDialog.axaml), [`ApiKeySetupDialog`](./src/DeskMate.App/Views/Dialogs/ApiKeySetupDialog.axaml) |

### Automatic UI Propagation

When a provider is installed, updated, or removed via `IModelCatalogService`:

1. **`Model > Installed` (`ModelView`):** Renders every model from every installed provider (pre-installed and registry plug-ins alike) in **one flat list** without provider separator headers. Cards whose provider supports lifecycle actions expose compact `Update` (`UpdateAvailable`) and `Remove` (`ProviderOrigin.Registry`) controls inline on the card.
2. **Two-Way Sync (`SettingsView`):** `MockUiStateStore` maintains a flat `InstalledModels` list and notifies subscribers on `CatalogChanged` and `SettingsChanged`. `SettingsView` dynamically rebuilds its **Default model** dropdown (`DefaultModelSelector`) directly from `InstalledModels`—selecting a model in `ModelView` updates `SettingsView` immediately, and picking a model in `SettingsView` updates `ModelView` (and prompts `ThinkingLevelDialog` when `SupportedExtendedThinkingLevels.Count > 0`).
3. **Guaranteed Valid Default Fallback:** If at least one model is installed and `SelectedModelId` is unset or removed, `MockUiStateStore` automatically selects the first valid installed model (and resets to `null` only when zero installed models remain).
4. **Preflight & Credentials (`HomeView` & `ApiKeySetupDialog`):** Unconfigured providers appear in **Set up API key**. First use of each model shows `ProviderDisclosureDialog`. Replacing or removing a key clears that provider’s acknowledgements.

---

## 2. Path 1 — Declarative JSON Provider Manifest (Recommended)

Tier 1 pairs declarative JSON with a reviewed protocol adapter selected by `protocolAdapter`. Both builds register `mock-guided`. Debug also registers `gemini-live-bidi` for local testing. The remaining rows describe planned adapters.

| `protocolAdapter` | Wire Protocol / Auth Pattern | Intended Providers |
|---|---|---|
| `mock-guided` | In-memory zero-network reference adapter ([`MockProtocolAdapter`](./src/DeskMate.Application/Providers/MockProtocolAdapter.cs)) | Phase 3 UI previews and manifest validation |
| `openai-compatible` | `POST {endpoint}/chat/completions` (SSE streaming, vision image parts, `BearerHeader` auth) | OpenAI, OpenRouter, Groq, Together, Mistral, OpenAI-compatible endpoints |
| `anthropic-messages` | `POST {endpoint}/messages` (`CustomHeader: x-api-key` + `anthropic-version`, SSE deltas, thinking budget blocks) | Anthropic Claude API and compliant Anthropic-protocol endpoints |
| `google-gemini-rest` | `POST {endpoint}/models/{apiModelPath}:streamGenerateContent` (`CustomHeader: x-goog-api-key`, multimodal parts) | Google Gemini Developer REST/SSE API |
| `gemini-live-bidi` | Bidirectional `wss://` `BidiGenerateContent` WebSocket streaming audio + video + async thinking (`QueryParam: key`) | Gemini 3.8 Live Extended Thinking and Gemini Live APIs |
| `ollama-local` | Localhost loopback HTTP (`http://127.0.0.1:11434` / `http://localhost:11434`, `auth.mode: "None"`) | Local Ollama vision/text models on Windows/Linux |

Run each manifest through `ProviderManifestValidator`. It rejects forbidden secret property names within the auth and option contracts. Keep all manifest metadata free of real secrets. [Manifest security checklist](./API.md#manifest-security-checklist)

### Manifest Schema (`<provider-id>.json`)

Every provider manifest parses forward-compatibly (unknown future JSON fields are ignored) and validates against [`ProviderManifest`](./src/DeskMate.Contracts/Catalog/ProviderManifestModels.cs) -> [`ProviderCatalogEntry`](./src/DeskMate.Contracts/Catalog/CatalogModels.cs):

| Field | Required | Type | Notes |
|---|---|---|---|
| `schemaVersion` | Yes | `int` | Must equal `1` in `v0.1.0`. |
| `id` | Yes | `string` | Unique stable lowercase slug up to 64 characters. Windows device names such as `con`, `nul`, and `com1` are reserved. Derive the filename with `GetSafeManifestFileName`. |
| `displayName` | Yes | `string` | User-facing provider label shown in cards, disclosures, and **Set up API key**. |
| `manifestVersion` | Yes | `string` | Stable SemVer core `MAJOR.MINOR.PATCH` without leading zeros. Bump on every manifest change. |
| `minAppVersion` | Yes | `string` | Minimum DeskMate `MAJOR.MINOR.PATCH` required (`ProviderManifestValidator` flags newer values with `RequiresAppUpdate`). |
| `protocolAdapter` | Yes | `string` | Must resolve in `IModelProtocolAdapterRegistry` (e.g., `openai-compatible`, `anthropic-messages`, `google-gemini-rest`, `gemini-live-bidi`, `ollama-local`). |
| `endpoint` | Yes | `string` | Public HTTPS or WSS endpoint without URI user info. Reviewed `-local` adapters stay on loopback. |
| `auth` | Yes | `object` | Non-secret metadata. Set `credentialKey` to the provider ID. Mode `None` may omit the key. |
| `termsUrl` | Yes | `string` | Public HTTPS link without URI user info for the official terms shown in the disclosure. |
| `sourceUrl` | Optional | `string` | Public HTTPS link (no `UserInfo`, no private/loopback IPs) to the provider's source repository (`ModelView` renders a `View source` external link). |
| `summary` | Yes | `string` | Concise one-sentence summary shown on cards in `Model > Browse`. |
| `adapterOptions` | Optional | `object` | Non-secret string/boolean/number key-value flags passed to the provider adapter (`SecretValueForbidden` rejects key/token names). |
| `adapterPack` | Optional | `object` | Tier 2 compiled adapter descriptor (`assemblyFile` filename-only `.dll`, 64-hex `sha256`, base64 ECDSA P-256 `signature` required in Release, optional SemVer `minContractVersion`). |
| `models` | Yes | `array` | Non-empty list of unique model objects (`id`, `displayName`, `description`, `capabilities[]`, optional `apiModelPath`, `isRecommended`, `supportedExtendedThinkingLevels`, `defaultExtendedThinkingLevel`, `settingDefinitions[]`, `adapterOptions`). |

Each item in `models[]` maps directly to `ModelCatalogEntry`:

| Field | Required | Type | Notes |
|---|---|---|---|
| `id` | Yes | `string` | Stable identifier unique within the provider. DeskMate qualifies it as `provider-id/model-id` for selection, options, and consent. |
| `displayName` | Yes | `string` | Concise display label shown in `ModelView` cards and `SettingsView` dropdown. |
| `description` | Yes | `string` | One concise sentence describing intended guidance use cases. |
| `isRecommended` | Optional | `bool` | Highlights at most one primary balanced choice per provider (`false` by default). |
| `apiModelPath` | Optional | `string` | Upstream wire model path/resource (for example `"models/gemini-3.8-live-extended-thinking"`). |
| `capabilities` | Yes | `string[]` | Human-readable capability badges (e.g., `["Text", "Vision", "Streaming", "Extended reasoning"]`). |
| `supportedExtendedThinkingLevels` | Optional | `string[]` | Subset of `["Low", "Medium", "High"]`; omit or `[]` if the model has no thinking-budget toggle. |
| `defaultExtendedThinkingLevel` | Conditional | `string` | Required whenever `supportedExtendedThinkingLevels` is non-empty; must belong to that array. |
| `settingDefinitions` | Optional | `array` | Declarative non-secret model options (`key`, `label`, `kind`: `Text \| Choice \| Boolean`, `defaultValue`, `allowedValues`, `description`) saved in `AppSettings.ModelOptions`. |
| `adapterOptions` | Optional | `object` | Model-level non-secret adapter hints (`thinkingMapping`, modality flags, etc.). |

Keep the manifest within 128 KiB of UTF-8, JSON depth 16, 64 models, and 16 setting definitions per model. Strings are limited to 2048 characters. Use the reviewed HTTPS registry origin and the index's exact digest. Check that the verified manifest declares the index's provider ID before activation. [Registry trust rules](./API.md#tier-1--declarative-json-provider-manifests)

### Full Multi-Model Example (`acme-ai.json`)

```json
{
  "schemaVersion": 1,
  "id": "acme-ai",
  "displayName": "Acme AI",
  "manifestVersion": "1.0.0",
  "minAppVersion": "0.1.0",
  "protocolAdapter": "openai-compatible",
  "endpoint": "https://api.acme-ai.example.test/v1",
  "auth": {
    "credentialKey": "acme-ai",
    "mode": "BearerHeader"
  },
  "termsUrl": "https://acme-ai.example.test/legal/api-terms",
  "summary": "Fast screen vision and deep reasoning models compatible with DeskMate's OpenAI adapter.",
  "models": [
    {
      "id": "acme-guided-reasoner",
      "displayName": "Acme Guided Reasoner",
      "description": "High-accuracy multimodal model for multi-step screen troubleshooting with adjustable thinking.",
      "isRecommended": true,
      "apiModelPath": "acme-guided-reasoner-v1",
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

### Registry `registry.json` Format (Static Deployment)

Published static `registry.json` entries conform to [`RemoteRegistryIndex`](./src/DeskMate.Domain/Catalog/RemoteRegistryModels.cs) and [`RemoteRegistryIndexParser`](./src/DeskMate.Application/Catalog/RemoteRegistryIndexParser.cs). [Registry workflow](./API.md#git-backed-registry-workflow)

```json
{
  "schemaVersion": 1,
  "publishedAtUtc": "2027-01-31T12:00:00Z",
  "providers": [
    {
      "providerId": "acme-ai",
      "displayName": "Acme AI",
      "version": "1.0.0",
      "summary": "Fast screen vision and deep reasoning models.",
      "manifestUrl": "https://providers.deskmate.dev/providers/acme-ai.json",
      "manifestSha256": "<64-hex-lowercase-sha256-of-acme-ai.json>",
      "minAppVersion": "0.1.0",
      "protocolAdapter": "openai-compatible",
      "termsUrl": "https://acme-ai.deskmate.dev/legal/api-terms",
      "sourceUrl": "https://github.com/acme-ai/deskmate-acme-provider",
      "models": [
        {
          "id": "acme-guided-reasoner",
          "displayName": "Acme Guided Reasoner",
          "description": "Multimodal screen guidance.",
          "capabilities": ["Text", "Vision", "Streaming", "Extended reasoning"],
          "supportedExtendedThinkingLevels": ["Low", "Medium", "High"],
          "defaultExtendedThinkingLevel": "Low",
          "isRecommended": true
        }
      ]
    }
  ]
}
```

---

## 3. Path 2 — Custom Protocol Adapter (Three-Lane Trust Policy)

Choose Path 2 when the provider uses a wire protocol that no reviewed built-in adapter supports.

DeskMate enforces a **three-lane open-source model trust model** via [`ExternalModelPackLoader`](./src/DeskMate.Application/Catalog/ExternalModelPackLoader.cs), [`VerifiedHttpDownloader`](./src/DeskMate.Application/Network/VerifiedHttpDownloader.cs), and [`EcdsaAdapterPackVerifier`](./src/DeskMate.Application/Catalog/AdapterPackVerifier.cs):
1. **Verified Community Registry packs (Lane 1):** SHA-256 + NIST P-256 ECDSA signed against active or backup maintainer keys; required unconditionally for all remote downloads in Release builds.
2. **Tier 1 Custom JSON manifests (Lane 2):** Safe declarative `manifest.json` configs paired with reviewed built-in adapters and validated by [`ProviderManifestValidator`](./src/DeskMate.Application/Catalog/ProviderManifestValidator.cs) (optional `sourceUrl` shows a `View source` link).
3. **Opt-in Local Developer Mode (Lane 3):** Off by default (`AppSettings.AllowUnsignedLocalPacks`). Applies strictly to local `%LocalAppData%\DeskMate\providers\` folders (never bypasses remote download verification), enforces SHA-256, 8 MiB cap, reparse-point checks, and manifest schema validation, and labels those cards `Local · Unverified`. (`AssemblyLoadContext` provides no OS sandbox; see [`./API.md#tier-2--verified-collectible-net-adapter-packs-milestone-6a`](./API.md#tier-2--verified-collectible-net-adapter-packs-milestone-6a).)

### Implementation Rules for Custom C# Adapters

1. **Compile solely against `DeskMate.Contracts` + implement `IModelProtocolAdapter` / `IModelSessionClient`:** Keep UI (`DeskMate.App`), `DeskMate.Application`, and `DeskMate.Domain` out of adapter references (set `<Private>false</Private>` and `<ExcludeAssets>runtime</ExcludeAssets>` on `DeskMate.Contracts`). Implement [`IModelProtocolAdapter`](./src/DeskMate.Contracts/Providers/ModelProtocolContracts.cs) and [`IModelSessionClient`](./src/DeskMate.Contracts/Providers/ModelProtocolContracts.cs), emitting standard [`ModelSessionEvent`](./src/DeskMate.Contracts/Session/ModelSessionContracts.cs) records (`ModelTextDeltaEvent`, `ModelAudioChunkEvent`, `ModelInteractionStatusEvent`, `ModelTurnCompletedEvent`, `ModelSessionResumptionEvent`, `ModelSessionFaultEvent`). Use the [`tools/deskmate-registry-template/`](./tools/deskmate-registry-template/README.md) starter skeleton and GitHub Actions signing workflow for new packs.
2. **Pooled HTTP & Socket Reuse (Zero Per-Turn Sockets):** Accept a shared/injected `HttpClient` (configured with pooled connection lifetimes) or manage long-lived `ClientWebSocket` lifecycles deterministically per session inside `IModelSessionClient`. Never instantiate `new HttpClient()` per capture turn.
3. **Strict Frame, Buffer & CTS Disposal:** Capture frames (`Windows.Graphics.Capture`), encoded PNG/JPEG byte arrays/streams, audio buffers, and session `CancellationTokenSource` instances must be disposed immediately in `using` / `finally` blocks (`IAsyncDisposable.DisposeAsync()`) so continuous sessions maintain a flat memory footprint.
4. **Cancellation & No Silent Retry:** Respect the `CancellationToken` passed to `ConnectAsync`, `Send*`, and `ReceiveEventsAsync`. On network drops or HTTP `401`/`429`/`5xx`, emit `ModelSessionFaultEvent` (`SessionFailureCode`) without auto-retrying media frames behind the user's back.
5. **Strict Log & Exception Redaction:** Strip `Authorization`, `x-api-key`, `x-goog-api-key`, and query-string `?key=` secrets from exceptions and diagnostics. Never log raw images, audio chunks, prompts, or model output streams.
6. **Dependency & Architecture Audit:** Prefer built-in `.NET 10` (`System.Net.Http`, `System.Net.WebSockets`, `System.Text.Json`). Before proposing any new NuGet package, record exact version, SPDX license, transitive/native assets, and Windows `x64` + `win-arm64` support in [`./ARCHITECTURE.md`](./ARCHITECTURE.md).

---

## 4. Worked Example: Implementing `gemini-3.8-live-extended-thinking`

This design example includes optional settings beyond the current voice integration. The checked-in Debug manifest is the contract for the current models. [Standalone manifest](./providers/google-gemini.json) · [Manifest validator](./src/DeskMate.Application/Catalog/ProviderManifestValidator.cs)

### Step 1 — Plug-and-Play JSON Manifest (`google-gemini-live.json`)

```json
{
  "schemaVersion": 1,
  "id": "google-gemini-live",
  "displayName": "Google Gemini Live",
  "manifestVersion": "1.0.0",
  "minAppVersion": "0.1.0",
  "protocolAdapter": "gemini-live-bidi",
  "endpoint": "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent",
  "auth": {
    "credentialKey": "google-gemini-live",
    "mode": "QueryParam",
    "headerOrParamName": "key"
  },
  "termsUrl": "https://ai.google.dev/gemini-api/terms",
  "summary": "Bidirectional Gemini Live streaming vision and speech with asynchronous extended reasoning.",
  "adapterOptions": {
    "apiVersion": "v1beta",
    "audioInputSampleRateHz": "16000",
    "audioOutputSampleRateHz": "24000",
    "maxScreenFps": "1"
  },
  "models": [
    {
      "id": "gemini-3.8-live-extended-thinking",
      "displayName": "Gemini 3.8 Live Extended Thinking",
      "description": "Multimodal real-time screen and voice assistant with asynchronous background reasoning.",
      "isRecommended": true,
      "apiModelPath": "models/gemini-3.8-live-extended-thinking",
      "capabilities": ["Live audio", "Text + images", "Extended reasoning"],
      "supportedExtendedThinkingLevels": ["Low", "Medium", "High"],
      "defaultExtendedThinkingLevel": "Low",
      "settingDefinitions": [
        {
          "key": "voiceName",
          "label": "Voice",
          "kind": "Choice",
          "defaultValue": "Puck",
          "allowedValues": ["Puck", "Charon", "Kore", "Fenrir", "Aoede"],
          "description": "Prebuilt spoken voice used by Gemini Live audio responses."
        }
      ],
      "adapterOptions": {
        "thinkingMapping": "lowercase"
      }
    }
  ]
}
```

### Step 2 — Exact C# Protocol Adapter Rules (`gemini-live-bidi`)

Milestone 4 implements `GeminiLiveBidiAdapter` and `GeminiLiveSessionClient` in the isolated provider project. Milestone 5 wires the audio paths through the Windows adapters. [Provider implementation](./src/DeskMate.Providers.GeminiLive/GeminiLiveSessionClient.cs)

1. Bind the connection and credential to the reviewed provider origin. Confirm the current authentication requirements with the provider before implementing the adapter. If query authentication is required and approved, keep the authenticated URI out of all diagnostics and prevent cross-origin redirects from forwarding the credential. [Credential and origin rules](./SECURITY.md#provider-manifests-consent-and-artifacts)
2. **Handshake (`BidiGenerateContentSetup`):**
   - `setup.model`: `request.Model.ApiModelPath ?? $"models/{request.Model.Id}"` (`"models/gemini-3.8-live-extended-thinking"`).
   - `setup.generationConfig.responseModalities`: `["AUDIO"]` (plus optional `speechConfig.voiceConfig.prebuiltVoiceConfig.voiceName` read from `request.ModelOptions["voiceName"]`).
   - `setup.generationConfig.thinkingConfig.thinkingLevel`: map `ExtendedThinkingLevel` to lowercase `"low"`, `"medium"`, or `"high"`. **Never send `"MINIMAL"`**.
   - **Forbidden / removed fields:** **never** send `"proactive_audio": false` (proactive audio is permanently enabled on server) and **never** send `"enable_affective_dialog"` (removed from the wire contract).
3. **Asynchronous Reasoning Lifecycle (`serverContent.interactionStatus`):**
   - Gemini 3.8 Live can continue reasoning asynchronously across frames/turns. Do **not** infer session idle purely from `serverContent.turnComplete: true` while asynchronous thinking is running.
   - Read `serverContent.interactionStatus` on incoming frames and emit [`ModelInteractionStatusEvent`](./src/DeskMate.Contracts/Session/ModelSessionContracts.cs):
     - `"IN_PROGRESS"` -> `ModelInteractionStatus.InProgress`
     - `"IDLE"` -> `ModelInteractionStatus.Idle`
     - Map server thought summaries to `ModelTextDeltaEvent(text, IsThoughtSummary: true)`.
4. **Streaming Screen & Audio I/O:**
   - **Screen frames (`SendScreenFrameAsync`):** Rate-limit capture frames to ~1 FPS, encode JPEG/PNG bytes cleanly using stack/pooled buffers, and transmit via `realtimeInput.video` (`mimeType`, base64 payload).
   - **Microphone audio (`SendAudioChunkAsync`):** Transmit raw 16-bit signed 16 kHz little-endian mono PCM (`audio/pcm;rate=16000`) via `realtimeInput.audio`.
   - **Output audio:** Decode returned 24 kHz PCM chunks into `ModelAudioChunkEvent(pcmMemory, SampleRateHz: 24000, Channels: 1)` before returning/disposing receive buffers.
5. **Non-Blocking Tools & Immediate Interruption:**
   - If future tool declarations are explicitly enabled, every function declaration must specify `"behavior": "NON_BLOCKING"`.
   - When `SendTextAsync(text, interruptActiveGeneration: true)` runs, emit `clientContent` (`send_client_content`) with `"turnComplete": true` (`turn_complete: true`) so the server halts stale output immediately cleanly.

### Step 3 — Automatic End-to-End DeskMate Sync Walkthrough

Once registered/installed via `IModelCatalogService` and `IModelProtocolAdapterRegistry`, DeskMate propagates everything with **zero edits to UI views**:

1. **`Model > Installed` (`ModelView`):** Displays **Gemini 3.8 Live Extended Thinking** in the unified flat card list alongside capability chips (`Live audio`, `Text + images`, `Extended reasoning`), `Recommended` badge, and inline `Update` / `Remove` actions.
2. **`ThinkingLevelDialog` & `AppSettings`:** Detects `SupportedExtendedThinkingLevels: [Low, Medium, High]`, defaults to `Low`, and opens `ThinkingLevelDialog` automatically when selecting the model.
3. **`Settings > Default model` (`SettingsView`):** `MockUiStateStore.InstalledModels` rebuilds `DefaultModelSelector` automatically so two-way selection and `"Default model updated"` toasts work out of the box.
4. **Credentials and disclosures.** The credential slot is `google-gemini-live`, matching the manifest ID. Consent for its model is stored as `google-gemini-live/gemini-3.8-live-extended-thinking`. The dialog shows the recipient, selected source and microphone, applicable account caveats, and official terms. [Disclosure dialog](./src/DeskMate.App/Views/Dialogs/ProviderDisclosureDialog.axaml)
5. **Local settings.** Use `ModelOptions["google-gemini-live/gemini-3.8-live-extended-thinking"]["voiceName"] = "Puck"` for the declared voice option. The preferences store saves non-secret settings under qualified model IDs and revalidates options for installed models. [Local settings rules](./SECURITY.md#credentials-local-data-and-diagnostics)

### Step 4 — Future Extensibility Beyond Built-In C# Adapters

Because session orchestration talks strictly to [`IModelProtocolAdapter`](./src/DeskMate.Contracts/Providers/ModelProtocolContracts.cs) and [`IModelSessionClient`](./src/DeskMate.Contracts/Providers/ModelProtocolContracts.cs), future post-MVP releases could even host a reviewed local out-of-process bridge adapter (`stdio` / JSON-RPC to an isolated runtime) implementing `IModelProtocolAdapter`—without modifying `HomeView`, `SettingsView`, `ModelView`, `MockSessionCoordinator`, or `AppSettings`.

---

## 5. Security, Legal & Privacy Rules (Mandatory Gate)

- Settings saves local keys through `ICredentialVault`. When authorized, live adapters will retrieve only the credential for their reviewed provider. Keep secrets out of manifests, preferences, artifacts, and logs. [Credentials and diagnostics](./SECURITY.md#credentials-local-data-and-diagnostics)
- Supply the official `termsUrl` and preserve the provider/model consent boundary. **Planned (Phase 4/5).** Before enabling a provider, review its fixed hosts, billing, data use, human review, age/region limits, and eligibility. Keep model output advisory and exclude execution or application-control tools in the MVP. [Consent and artifact rules](./SECURITY.md#provider-manifests-consent-and-artifacts) · [Provider review](./API.md)

---

## 6. Local Development & Testing Workflow

### Staging Local Provider Packs (`%LocalAppData%\DeskMate\providers\`)

- **Active in Milestone 6A/6B:** External Tier 1 JSON manifests and signed Tier 2 `.dll` packs load from `%LocalAppData%\DeskMate\providers\<provider-id>\` (and `#if DEBUG`-only bundled testing packs from `AppContext.BaseDirectory\providers\<provider-id>\`). [`RemoteModelCatalogService`](./src/DeskMate.Application/Catalog/RemoteModelCatalogService.cs) caches validated remote registry indexes atomically in `registry-cache.json` and fails closed when `AppLinks.RegistryIndexUrl` is still a placeholder (`DESKMATE_DEBUG_REGISTRY_URL` overrides only in `#if DEBUG`):
  ```text
  %LocalAppData%\DeskMate\
  ├── settings.json                     (User preferences & window/overlay placement — non-secret only)
  ├── history.db                        (SQLite operational session history — 90-day retention)
  ├── registry-cache.json               (Milestone 6B: cached remote index.json + HTTP ETag)
  └── providers\
      └── <provider-id>\
          ├── manifest.json             (Validated Tier 1 or Tier 2 provider manifest)
          └── <AssemblyFile>.dll        (Optional Tier 2 adapter pack; SHA-256 + ECDSA P-256 verified)
  ```
- **Testing locally today:** Debug builds stage `DeskMate.Providers.GeminiLive.dll` + `manifest.json` under `$(OutputPath)providers\google-gemini\` (`IsLocalDevPack: true`). To test a custom pack end-to-end against `ModelView`, `SettingsView`, `HomeView`, `ApiKeySetupDialog`, and `MockUiStateStore`:
  1. Place a Tier 1 `manifest.json` (or signed Tier 2 `manifest.json` + `.dll`) under `%LocalAppData%\DeskMate\providers\<provider-id>\` (or construct `ExternalModelPackLoader` against an isolated temp folder in tests).
  2. Follow the locked restore, build, and Release test commands. [Local verification](./CONTRIBUTING.md#quick-setup--verification)
  3. Launch the desktop app locally and verify all affected surfaces visually in **Light** and **Dark** themes at both `768×432` (compact) and `960×540` (standard):
     - **`Model` > `Installed`**: Your model card renders cleanly in the single flat list without duplicate provider section headers, with `Recommended`, capability badges, and `ExtendedThinkingLevel` pills aligned cleanly.
     - **`Model` > `Browse`**: Provider summary, version badge, `termsUrl` indicator, and `Download` / `Remove` state transitions work smoothly.
     - **`Settings` > `Default model`**: Dropdown updates immediately when providers install/update/remove, syncs bidirectionally with `ModelView`, and persists cleanly across restarts via `%LocalAppData%\DeskMate\settings.json`.
     - **Dialogs**: `ThinkingLevelDialog` opens if `supportedExtendedThinkingLevels` is populated; `ApiKeySetupDialog` lists the provider cleanly; `ProviderDisclosureDialog` displays `DisplayName` and `termsUrl` before mock connection.

---

## 7. Submitting to the Official DeskMate Registry / Repository

Submit provider integrations to the separate [DeskMate Registry](https://github.com/niyaazshaikhh/deskmate-registry). Before opening a PR:

- [ ] Identify the provider, exact API and model IDs, official API docs and applicable terms, and review date. Describe credential storage and transport, request recipients and data, billing and access restrictions, and known limitations. Record unresolved questions in the registry provider reviews. [Registry contributor guide](https://github.com/niyaazshaikhh/deskmate-registry/blob/main/docs/CONTRIBUTING_MODELS.md)
- [ ] Pass manifest validation, including provider-owned `credentialKey`, reviewed HTTPS/WSS endpoints with no user info or nonpublic IP literals, loopback-only local adapters, public HTTPS `termsUrl`, safe IDs, and payload/option caps. [Manifest checklist](./API.md#manifest-security-checklist) · [Exact validator limits](./SECURITY.md#provider-manifests-consent-and-artifacts)
- [ ] **Planned (Phase 4/5).** Verify manifest bytes with `Sha256Digest` before activation and test that cross-origin redirects carry no credentials. [Live transport and artifact requirements](./SECURITY.md#provider-manifests-consent-and-artifacts)
- [ ] Zero real API keys, bearer tokens, private URLs, or personal machine paths appear anywhere in manifests, code, screenshots, or tests.
- [ ] Extended Thinking levels (`supportedExtendedThinkingLevels` + `defaultExtendedThinkingLevel`) and capability chips (`Vision`, `Text`, `Streaming`, `Extended reasoning`) accurately match the provider model's verified specification.
- [ ] All unit and headless UI tests (`DeskMate.UnitTests` + `DeskMate.UiTests`) pass in `Release` with zero warnings (`dotnet test DeskMate.sln -c Release -p:RestoreLockedMode=true`).
- [ ] If adding a Path 2 C# adapter: source stays cleanly isolated behind Application ports, passes memory/disposal hygiene review (pooled HTTP/socket reuse, zero UI-thread leaks), adds zero unapproved dependencies, and documents portability across `x64` / `win-arm64` / Linux in [`./ARCHITECTURE.md`](./ARCHITECTURE.md).
