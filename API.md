# DeskMate API and Provider Notes

> [Overview](./README.md) · [File index](./PROJECT_MAP.md) · [Canonical rules](./DeskMate_Context.md) · [Active phase](./DEVELOPMENT_GUIDE.md)
>
> **Related docs:** [Contributing](./CONTRIBUTING.md) · [Model guide](./MODEL_IMPLEMENTATION_GUIDE.md) · [Security](./SECURITY.md) · [Architecture](./ARCHITECTURE.md) · [Copy deck](./COPY.md) · [Draft Terms](./TERMS.md) · [UI context](./RESOURCES/UI/deskmate_ui_context.md) · [Tasks](./TODO.md)

> **Baseline:** `v0.1.0` · Phase 3 UI lock approved · Phase 4 active, Milestones 1–6C complete (Windows x64 `WDA_EXCLUDEFROMCAPTURE` verified; ARM64 overlay exclusion fail-closed) · owner-locked C#/.NET 10 LTS + Avalonia 12.2 core. Phase 0 Windows x64 build/publish, `win-arm64` cross-publish, and host Win32 binding smoke checks passed; the Windows floor is build 26100+ on an actively serviced Windows 11 release. Approved Avalonia package versions are pinned. [`DeskMate.sln`](./DeskMate.sln) is the sole supported implementation; the legacy Phase 0 Python prototype has been permanently removed.

DeskMate implements provider-neutral contracts, manifest validation, the three-lane open-source pack verification model (ECDSA-signed registry packs, safe Tier 1 JSON manifests with optional `sourceUrl`, and opt-in local-only `AllowUnsignedLocalPacks` developer mode), verified HTTPS remote registry/update checks with `ETag` + 24h jittered CDN caching (`RemoteModelCatalogService`, `RemoteUpdateCheckService`, failing closed on placeholder `example.com` URLs), local credential storage, Windows capture, and verified Windows x64 `SessionOverlayWindow` exclusion. Public availability of live providers still requires provider clearance. [Phase gates](./DEVELOPMENT_GUIDE.md#phase-readiness-artifacts) · [Security controls](./SECURITY.md)

## Provider-neutral BYOK boundary

- DeskMate's core is not specific to Gemini or any other single provider. The user chooses a supported provider and supplies their own provider-specific key.
- A provider is supported only when an implemented, reviewed source-level provider plug-in is shipped with DeskMate and has a maintained catalog entry. Do not imply arbitrary API endpoints, key formats, or models work without integration.
- The developer maintains the catalog and may add, update, or retire providers/models. Each entry declares modalities (including vision and optional audio), streaming, reasoning controls, limits, account tiers, and links to current official terms, pricing, privacy/data-use, and age/region rules.
- MVP use is direct from DeskMate to the selected provider. DeskMate does not proxy/resell calls, supply model credits, or make provider charges on the user's behalf. A future relay/hosted service is a separate product and requires explicit product, security, privacy, cost, operational, and licensing review.
- Vision-capable hosted APIs and open-weight models are different integration types. Open-weight support needs a separately reviewed runtime/provider adapter; model weights are not bundled by default and each weight license must be assessed independently.

Gemini Live is a decoupled external `.NET` protocol adapter project with a [standalone testing manifest](./providers/google-gemini.json). Debug builds stage `DeskMate.Providers.GeminiLive.dll` and its SHA-256 manifest under `providers\google-gemini\` (`ReferenceOutputAssembly="false"`) and load it dynamically into a collectible `AssemblyLoadContext`. Release builds exclude it completely and have zero compile-time dependency on `DeskMate.Providers.GeminiLive`.

Architecture and dependency direction are specified in [`ARCHITECTURE.md`](ARCHITECTURE.md#modularity-provider-catalog-and-growth). The implementation phase gate and current authorization are tracked in [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md#phase-readiness-artifacts).

## Community provider plug-ins

- A provider plug-in is a modular source-code adapter implementing the versioned, application-owned provider contract described in this document. It owns provider authentication, fixed endpoints, key validation, session protocol, capability negotiation, event/error translation, cancellation, and provider-specific policy metadata.
- Open-source contributors can propose provider plug-ins as code changes. Maintainers review code, tests, dependency and license graph, provider terms/eligibility, data handling, fixed-host behavior, and disclosures before merging. Approved plug-ins ship with an official DeskMate release and its reviewed catalog.
- MVP users do not download or execute third-party plug-in packages at runtime. Catalog data is non-executable; it cannot introduce code, endpoints, or capabilities by itself. A future user-installed plug-in system would need a separate security design and explicit approval.
- Models exposed by included plug-ins appear in the existing Model section and synchronized Settings default selector. Do not add a top-level navigation item per provider or let a plug-in bypass guided-only behavior, consent, or disclosure requirements.
- Final interface types, versioning, compatibility rules, and conformance tests are design tasks before provider integration; do not invent an unreviewed plug-in API during implementation.

## Adapter contract and data boundary

The session coordinator starts the provider handshake and approved Windows capture during Connecting. Active requires provider readiness and a running capture source. DeskMate subscribes to JPEG frames and enables prompt sending only after both steps succeed. A failure or cancellation stops both paths. [Current capture boundary](./SECURITY.md#capture-privacy-and-single-window-isolation)

Each provider adapter owns authentication, endpoint selection, payload encoding, capability negotiation, response/event parsing, cancellation, provider errors, and provider-specific policy metadata. Shared UI, application state, session lifecycle, history, and settings remain provider-neutral. Model output is untrusted and remains guidance-only; do not enable tools, shell actions, or control of other applications in the MVP.

**Future prompt personalization (post-MVP only):** if an opt-in profile or memory feature is approved, the shared application layer should pass typed prompt parts to the adapter rather than embedding vendor-specific instructions in shared workflows. The adapter may serialize those parts to its provider's supported system-instruction format but may not add unreviewed behavior or bypass DeskMate safety, consent, disclosure, or guided-only rules. User-written profile context and retrieved memories are untrusted data. Include them in a cloud request only after clear provider-specific disclosure and user consent; never treat local persistence as evidence that the provider cannot receive the transmitted text. No profile/memory feature is authorized for current implementation.

The session coordinator is the sole transition owner and exposes typed states/events such as `Idle`, `Preflight`, `SelectingSource`, `Disclosure`, `Connecting`, `Active`, `Interrupted`, `ReselectingSource`, and `Stopping`. A connection attempt records whether it is creating a new session or resuming an interrupted one so cancellation/failure returns to `Idle` or back to `Interrupted`, respectively. Provider adapters must support cancellation and map connection loss to a safe typed event; they must not auto-reconnect or replay queued media. The UI's explicit Retry & Resume action is required before a new transport can send live media. Capture adapters report target closure/capture loss to the same coordinator; cancelling a recovery source picker preserves the interrupted logical session and its existing History record. No screen/audio/prompt content is queued before the user confirms the current provider disclosure and the provider/capture paths are ready. Hiding the main window under the default **Hide to tray** policy is not a session transition. **Close the application** and tray **Exit DeskMate** request a coordinated stop, await resource release, and then exit; a window hide or minimize must never invoke stop implicitly.

The Windows adapter owns native source selection and programmatic consent. Window mode binds capture to the selected window. Full Screen targets the Windows primary monitor. A denied request, missing source or target-creation failure rolls back startup before forwarding any content. [Windows capture flow](./ARCHITECTURE.md#session-and-media-flow) · [Single-window capture rule](./SECURITY.md#capture-privacy-and-single-window-isolation)

### Gemini Live Debug wire contract

- `gemini-live-bidi` uses the reviewed TLS WebSocket endpoint, a provider-scoped vault entry and one `setup` message. `setupComplete` is required within 20 seconds. Both models request `AUDIO` with output transcription. Only the extended model sends `thinkingConfig` with `low`, `medium` or `high`.
- `realtimeInput.video` carries JPEGs from the approved source. `realtimeInput.text` carries the submitted prompt. Sends are serialized, the pending slot keeps the latest JPEG, and fragmented responses are bounded to 4 MiB.
- Output transcription and typed interaction status drive Home. The client decodes 24 kHz PCM for local playback and sends 16 kHz PCM as `realtimeInput.audio` only while the microphone is explicitly enabled. The audio relay drops the oldest queued input when the socket falls behind. Resumption handles stay in memory for the connection lifetime. Explicit retry opens a fresh transport. [Implementation](./src/DeskMate.Providers.GeminiLive/GeminiLiveSessionClient.cs) · [Google Live API reference](https://aistudio.google.com/api-reference/live)

The shortcut recorder accepts only `Ctrl + Alt + one additional non-modifier key`, with `Ctrl + Alt + G` as the default. After recording and conflict validation, apply the new binding immediately and unregister the old DeskMate binding. If OS registration fails or another shortcut conflicts, keep the current DeskMate binding and all other assignments unchanged; explain the conflict and allow retry. No confirmation step or global keyboard hook is used.

Never accept a user-supplied arbitrary URL as the provider endpoint. Resolve provider endpoints only from reviewed catalog/adapter code to reduce SSRF, key-exfiltration, and downgrade risks.

### Provider/model catalog contract

The catalog is developer-maintained, versioned with the application, and non-executable. Its metadata describes what a reviewed adapter can actually do; it must not be downloaded as unsigned executable instructions or be treated as proof that an integration is implemented. Keep stable internal IDs separate from display names and provider model IDs.

Each provider entry should record:

- provider ID, display name, fixed reviewed API hosts, documentation/terms/privacy/pricing URLs, and last verification date;
- authentication method and credential scope, input-validation approach, and whether validation can incur charges;
- supported regions, minimum age, account tiers, business/consumer eligibility, and any unresolved restriction;
- data handling for prompts, screen images, audio, generated responses, human review, retention, and model improvement, with tier/region qualifiers;
- supported modalities and operations, endpoint/protocol/version, streaming behavior, limits, and structured error mapping.

Each model entry should record its provider ID and exact provider model ID, user-facing label, required/optional capabilities (vision, audio, streaming, reasoning controls), media constraints, supported reasoning values/default, relevant limits, and availability status. Feature code should ask the adapter/catalog for capabilities rather than infer them from a model name. A capability flag cannot override a provider restriction or substitute for a working adapter.

Before adding or changing a catalog entry, complete a provider onboarding review: verify the current official API/model documentation; fixed hosts and authentication; key-validation request and charge risk; capabilities and limits; price/tier; data-use and media-retention; human review/model-improvement policy; age, region, and use restrictions; privacy disclosure/copy; dependency/license and architecture support; failure/redaction behavior; and the date/owner of the review. Record uncertain terms as unresolved and keep that provider unavailable until cleared for the intended product use. Review each provider separately; no BYOK or donation arrangement is a general exemption.

Show the provider-specific data-use popup the first time a model is selected for a session. Identify the recipient, exact source and modalities, relevant data-use and billing practices, and current provider terms. Use a conservative notice when tier or region is unverified. Confirming saves a lowercase `provider-id/model-id` in `AcknowledgedDisclosureModelIds`. Later explicit starts for that pair reuse the acknowledgement after source selection and any required OS consent. Credential replacement or removal clears the affected provider's acknowledgements. Legacy bare acknowledgements migrate only to the original shipped owner when that exact model is installed. [Disclosure copy](./COPY.md#copy-provider-disclosure)

The installer T&C page is a dedicated long-scrollable step sourced from the draft in `TERMS.md`; it does not appear on the installed Home screen. Its **I Accept** action confirms the user is 18+ and accepts the current Terms revision. **Decline** exits before app files are installed, provider key validation occurs, or OS permissions are requested. The Terms must state that some providers, including some free or trial plans, may use submitted content and model responses to train models or improve services. Explain that exact practices vary by provider, plan, region, endpoint, and account settings; do not claim every free plan trains on data. Terms acceptance alone is not consent to a session or capture.

The MVP does not send analytics, telemetry, crash uploads, or session content to DeskMate maintainers. The app may keep preferences, the acceptance receipt, and limited session metadata locally; provider-bound data is sent directly to the selected provider only after explicit session start, source selection, model acknowledgement, and any required OS consent. Verify these statements against the shipping build before release. Any future remote collection requires a separate product/privacy decision and clear user disclosure.

For Gemini unpaid/free usage, the current [Gemini API Additional Terms](https://ai.google.dev/gemini-api/terms) (effective March 23, 2026; checked 2026-11-29) say submitted content and responses may be used to provide, improve, and develop Google products and machine-learning technologies; human reviewers may read, annotate, and process such content, and the terms say not to submit sensitive, confidential, or personal information to unpaid services. The UI must communicate this accurately before screen/audio content is sent and link the current terms. Re-check at integration and release. Do not reduce this policy to an unsupported claim that data is used only to “train models.” Other providers require their own current disclosures.

Google's current terms say prompts/responses for Paid Services are not used to improve its products, but are logged for a limited period for safety/security and legal or regulatory needs. In the EEA, Switzerland, and UK, the paid-services data terms apply even to free-of-charge services, and users of API clients must use Paid Services. Do not claim Gemini content is never retained or processed; determine the account's actual tier/region and present the applicable disclosure. If DeskMate cannot reliably distinguish it, show the conservative notice and ask the user to verify their tier.

If the app cannot verify the user's provider billing/data-use tier, do not silently assume the safer tier. Ask the user to verify/confirm or show the conservative provider-specific disclosure. Provider terms may impose age, region, and business-use restrictions; the product is adults 18+ and the catalog must exclude uses DeskMate cannot support compliantly. The current Google terms require API users to be 18+, prohibit API clients directed to or likely accessed by under-18s, say Gemini API/AI Studio are for professional or business purposes and not consumer use, and require Paid Services for users in the EEA, Switzerland, and UK. The 18+ product rule does not make consumer or personal use eligible. Confirm applicability to the specific BYOK desktop app and intended user uses with Google before enabling Gemini for release; BYOK, donations, or the user's direct payment are not documented exemptions.

## Credentials and validation

In Phase 3, the installer preview and Settings use local format validation, and configured status is held in memory. The installer can skip setup. Session preview preflight routes a missing required credential to **Set up API key** before opening the source picker. [Current credential and diagnostic boundaries](./SECURITY.md#credentials-local-data-and-diagnostics)

**Planned (Phase 4/5).** The following rules apply to live credential storage and validation:

- Use the Windows OS Credential Store and keep providers isolated. Bind each credential lookup to the reviewed provider and origin. Verify resolved addresses at connection time and disable automatic authenticated redirects to keep credentials within that origin. [Credential origin policy](./SECURITY.md#provider-manifests-consent-and-artifacts)
- Mask keys at entry and afterwards. Never persist keys in source, SQLite, ordinary settings, environment files, URLs, logs, crash reports, screenshots, telemetry, or sample data.
- Validate using the selected provider's fixed adapter/host and a minimal request that sends no screen, audio, user prompt, or personal data. Never use `eval`, shell execution, a script engine, or arbitrary endpoint supplied by the user.
- Do not validate a key until the user has selected **I Accept** on the current DeskMate T&C revision, which records both Terms acceptance and the 18+ confirmation. Key validation is still a provider request; disclose any possible charge before sending it, and never send session content as part of validation.
- Before enabling key validation in Phase 4, clear each provider for this exact validation request and document its endpoint, authentication, data sent, response handling, and charge risk. Setup can still be skipped and Home can launch without an approved provider. Validation-only support does not clear that provider for content-bearing model sessions or public release; review those capabilities and terms separately before Phase 5.
- Disclose before validation if the provider's minimal validation request can incur charges. If a validation call fails, do not replace a previously valid saved credential.
- Redact credentials and provider auth headers from SDK/network exceptions. Do not log request bodies, response bodies, prompts, image/audio payloads, or raw event streams.
- The local process must access the selected key during use; OS storage does not protect it from the local machine owner, same-user malware, or a compromised DeskMate build.

## Modular Provider Registry & Plugin Architecture

Live runtime services use [`RemoteModelCatalogService`](./src/DeskMate.Application/Catalog/RemoteModelCatalogService.cs) over [`VerifiedHttpDownloader`](./src/DeskMate.Application/Network/VerifiedHttpDownloader.cs) (in-memory tests retain `MockModelCatalogService`). `RemoteModelCatalogService` uses conditional `ETag` (`If-None-Match` `304 NotModified`) requests on a 24-hour + deterministic jitter CDN refresh schedule backed by atomic `registry-cache.json` (`cachedETag` + `lastCheckedUtc`). When `AppLinks.RegistryIndexUrl` is still a placeholder (`example.com`), it fails closed without network requests and serves local packs plus any cached index. All remote `.dll` downloads unconditionally enforce SHA-256 + multi-key ECDSA P-256 signatures; opt-in Developer Mode (`AppSettings.AllowUnsignedLocalPacks`, default `false`) applies solely to manually staged `%LocalAppData%\DeskMate\providers\` folders and marks those models `Local · Unverified`. [Catalog port](./src/DeskMate.Application/Catalog/IModelCatalogService.cs) · [Registry plan](./DEVELOPMENT_GUIDE.md#feature-2--remote-provider--model-registry-imodelcatalogservice) · [Preview UI](./DESIGN.md#modelview-remote-registry)

- **Contributor walkthrough:** See [`./MODEL_IMPLEMENTATION_GUIDE.md`](./MODEL_IMPLEMENTATION_GUIDE.md) for the step-by-step developer guide covering Path 1 declarative JSON manifests, Path 2 verified collectible C# protocol adapter packs, automatic `ProviderDisclosureDialog` & `SettingsView` propagation, and the verification checklist.

### Git-backed registry workflow

Contributors submit manifests for review in a separate registry repository. Its CI validates manifests and adapter compatibility before publishing a static `registry.json` with SHA-256 digests and optional ECDSA P-256 pack signatures.

### Tier 1 — Declarative JSON Provider Manifests

Tier 1 pairs declarative JSON (`schemaVersion: 1`) with reviewed protocol adapters. The validator tolerates unknown fields within its input limits. The app composition root registers `mock-guided` statically and loads external Tier 1/Tier 2 packs dynamically. [Manifest validator](./src/DeskMate.Application/Catalog/ProviderManifestValidator.cs) · [Adapter interfaces](./src/DeskMate.Application/Providers/ModelProtocolContracts.cs) · [Schema and example](./MODEL_IMPLEMENTATION_GUIDE.md)

Remote catalog `registry.json` example ([`RemoteRegistryIndex`](./src/DeskMate.Domain/Catalog/RemoteRegistryModels.cs)):

```json
{
  "schemaVersion": 1,
  "publishedAtUtc": "2027-01-31T12:00:00Z",
  "providers": [
    {
      "providerId": "example-provider-a",
      "displayName": "Example Provider A",
      "version": "1.2.0",
      "summary": "Fast screen vision and deep reasoning provider.",
      "manifestUrl": "https://providers.deskmate.dev/providers/example-provider-a.json",
      "manifestSha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
      "adapterPackUrl": "https://providers.deskmate.dev/providers/DeskMate.Providers.ExampleA.dll",
      "adapterPackSha256": "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789",
      "adapterPackSignature": "<base64-ecdsa-p256-signature>",
      "minAppVersion": "0.1.0",
      "protocolAdapter": "openai-compatible",
      "termsUrl": "https://provider.deskmate.dev/terms",
      "sourceUrl": "https://github.com/deskmate/example-provider-a",
      "models": [
        {
          "id": "example-a-guided",
          "displayName": "Aster Guided",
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

Individual provider manifest (`<provider-id>.json`) example:

```json
{
  "schemaVersion": 1,
  "id": "example-provider-a",
  "displayName": "Example Provider A",
  "manifestVersion": "1.0.0",
  "minAppVersion": "0.1.0",
  "protocolAdapter": "openai-compatible",
  "endpoint": "https://api.example-provider.test/v1",
  "auth": {
    "credentialKey": "example-provider-a",
    "mode": "BearerHeader"
  },
  "termsUrl": "https://provider.example.test/terms",
  "summary": "Built-in fictional guided reasoning provider (mock catalog only).",
  "adapterOptions": {
    "supportsVisionJsonParts": "true"
  },
  "models": [
    {
      "id": "example-a-guided",
      "displayName": "Aster Guided",
      "description": "For complex, multi-step tasks where additional reasoning can help.",
      "isRecommended": true,
      "apiModelPath": "example-a-guided",
      "capabilities": ["Text", "Vision", "Streaming", "Extended reasoning"],
      "supportedExtendedThinkingLevels": ["Low", "Medium", "High"],
      "defaultExtendedThinkingLevel": "Low",
      "settingDefinitions": []
    }
  ]
}
```

#### Manifest security checklist

- Bind authenticated `auth.credentialKey` to the provider ID. Use HTTPS/WSS for remote endpoints and public HTTPS for `termsUrl`. Reject URI user info and private, link-local, or loopback IP literals in remote URLs. Keep `-local` adapters on loopback.
- Meet the 128 KiB UTF-8 limit and the validator's depth, string, model, and option bounds. Use safe identifiers that exclude Windows reserved device names and stable `MAJOR.MINOR.PATCH` versions. [Full validator rules and limits](./SECURITY.md#provider-manifests-consent-and-artifacts)
- Use `provider-id/model-id` for selection, options, and consent. Bare model IDs remain lookup-compatible only for a unique installed match. Validated manifests map through `ProviderManifest.ToCatalogEntry()`. [Model identity](./src/DeskMate.Domain/Catalog/ProviderModelIdentity.cs) · [Manifest model](./src/DeskMate.Domain/Catalog/ProviderManifestModels.cs)
- **Planned (Phase 4/5).** Match the provider ID to the trusted index, cap downloads in transit, and use `Sha256Digest` to verify the same bytes that are parsed and activated. Reject unreviewed origins and prevent credential forwarding on cross-origin redirects. Catalog verification and mock install results are separate contracts. [Trust rules](./SECURITY.md#provider-manifests-consent-and-artifacts) · [Catalog contract](./src/DeskMate.Application/Catalog/IModelCatalogService.cs)

### Tier 2 — Verified Collectible `.NET` Adapter Packs (Milestone 6A)

`AssemblyLoadContext` provides **no security sandbox** — any loaded assembly runs with full user-process privileges. Milestone 6A implements the host-side cryptographic verification and collectible loading boundary ([`IExternalModelPackHost`](./src/DeskMate.Application/Catalog/ExternalModelPackLoader.cs), [`ExternalModelPackLoader`](./src/DeskMate.Application/Catalog/ExternalModelPackLoader.cs), and [`EcdsaAdapterPackVerifier`](./src/DeskMate.Application/Catalog/AdapterPackVerifier.cs)) for local packs under `%LocalAppData%\DeskMate\providers\<providerId>\` (`manifest.json` + optional `<AssemblyFile>.dll`) and `#if DEBUG`-only bundled testing packs under `AppContext.BaseDirectory\providers\<providerId>\`:

1. **Manifest `adapterPack` contract:** Optional `AdapterPackDescriptor` (`assemblyFile` filename-only `.dll` with no separators or traversal, 64-hex `sha256`, optional base64 ECDSA P-256 `signature`, optional SemVer `minContractVersion`). Manifests declaring `adapterPack` validate cleanly before dynamic registration; the loader then verifies the loaded assembly exports `manifest.ProtocolAdapter`.
2. **In-memory SHA-256 + ECDSA P-256 verification before load:** The loader enforces an 8 MiB assembly size cap and reparse-point checks on directories/files, reads the `.dll` bytes into memory, verifies constant-time `Sha256Digest` equality and NIST P-256 ECDSA (`HashAlgorithmName.SHA256`) signature against trusted maintainer public keys via `EcdsaAdapterPackVerifier`, and loads from memory via `LoadFromStream` inside a collectible `AssemblyLoadContext(isCollectible: true)` (zero disk file locks).
3. **Strict Release policy & clean unload:** Release (`!DEBUG`) builds unconditionally reject missing signatures, empty trusted key lists, digest mismatches, or invalid signatures — zero fallback to unsigned `.dll` execution. `#if DEBUG` permits unsigned local testing packs only when `allowUnsignedLocalDevPacks: true` and `isLocalDevPack: true` (flagged with `IsVerifiedSigned == false`). Unloading/removing a pack is blocked while an active session uses that provider; once stopped, `UnloadPack` unregisters its adapter(s) from `IModelProtocolAdapterRegistry` and unloads the collectible `AssemblyLoadContext`.
4. **Verified remote install/update pipeline (Milestone 6B):** [`RemoteModelCatalogService`](./src/DeskMate.Application/Catalog/RemoteModelCatalogService.cs) downloads manifests and optional `.dll` packs over [`VerifiedHttpDownloader`](./src/DeskMate.Application/Network/VerifiedHttpDownloader.cs) (HTTPS only, no cross-origin redirects, streaming byte caps, constant-time SHA-256 check), validates manifests and ECDSA P-256 signatures before staging to `.staging-<guid>`, swaps atomically into `%LocalAppData%\DeskMate\providers\<providerId>\`, hot-loads via `IExternalModelPackHost`, and blocks install/update/remove while an active session uses that provider. Pinning production registry/signing keys in [`AppLinks`](./src/DeskMate.App/AppLinks.cs) / [`AppServices`](./src/DeskMate.App/AppServices.cs) remains gated until public release.

## Gemini reference notes

Use Google's official [Gemini API reference](https://aistudio.google.com/api-reference), [Gemini Live API](https://aistudio.google.com/docs/live-api), [Gemini 3.8 Live](https://aistudio.google.com/docs/models/gemini-3.8-live), and [Gemini 3.8 Live Extended Thinking](https://aistudio.google.com/docs/models/gemini-3.8-live-extended-thinking) only when implementing/reviewing the Gemini adapter. Re-check model identity, API version, SDK, media format, token behavior, tier eligibility, terms, and pricing at that time. Keep Gemini-specific Live/WebSocket reasoning behavior inside the Gemini adapter; it is not a shared application assumption.

Provider/API implementation is not authorized in the current Phase 1 shell work and remains gated on explicit UI-lock approval. The owner-locked stack uses built-in `HttpClient` and `ClientWebSocket` behind provider adapters. Add a provider-specific NuGet package only if it provides a needed capability that is impractical to implement safely; audit the exact version, transitive packages, native assets, license, and provider terms before approval. Gemini is one future adapter, and its eligibility/data-use requirements remain a separate gate.

## Official references and release records

- [Gemini API Additional Terms](https://ai.google.dev/gemini-api/terms)
- [Gemini API pricing and free/paid data-use summaries](https://ai.google.dev/gemini-api/docs/pricing)
- [Gemini API reference](https://aistudio.google.com/api-reference)
- [Gemini Live API](https://aistudio.google.com/docs/live-api)
- [Gemini API key guidance](https://aistudio.google.com/docs/api-key)

Before public provider support, record the provider's terms URL, last checked date, account/tier assumptions, permitted audience/regions, data-handling disclosure, pricing disclosure, key-validation behavior, and contact/escalation path. Do not put API keys or account-specific credentials in this file.
