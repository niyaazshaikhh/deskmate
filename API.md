# DeskMate API and Provider Notes

> [Overview](./README.md) · [File index](./PROJECT_MAP.md) · [Canonical rules](./DeskMate_Context.md) · [Active phase](./DEVELOPMENT_GUIDE.md)
>
> **Related docs:** [Contributing](./CONTRIBUTING.md) · [Model guide](./MODEL_IMPLEMENTATION_GUIDE.md) · [Security](./SECURITY.md) · [Architecture](./ARCHITECTURE.md) · [Copy deck](./COPY.md) · [Draft Terms](./TERMS.md) · [UI context](./RESOURCES/UI/deskmate_ui_context.md) · [Tasks](./TODO.md)

> **Baseline:** `v0.1.0` · Phase 3 — UI states and accessibility (Awaiting user review; mock-only) · owner-locked C#/.NET 10 LTS + Avalonia 12.2 core. Phase 0 Windows x64 build/publish, `win-arm64` cross-publish, and host Win32 binding smoke checks passed; the Windows floor is build 26100+ on an actively serviced Windows 11 release. Approved Avalonia package versions are pinned. [`DeskMate.sln`](./DeskMate.sln) is the sole supported implementation; the legacy Phase 0 Python prototype has been permanently removed.

Provider/API implementation is **not started**; see [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md) for phase authorization and [`TERMS.md`](TERMS.md) for the separate installer legal-draft boundary. and remains prohibited before the UI lock gate in [Section 19 of `DeskMate_Context.md`](DeskMate_Context.md#19-phase-by-phase-build-rule). This document records provider-neutral requirements and integration review gates. The architecture boundary is defined in [`ARCHITECTURE.md`](ARCHITECTURE.md#system-design-at-a-glance); phase readiness and authorization are tracked in [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md#phase-readiness-artifacts).

## Provider-neutral BYOK boundary

- DeskMate's core is not specific to Gemini or any other single provider. The user chooses a supported provider and supplies their own provider-specific key.
- A provider is supported only when an implemented, reviewed source-level provider plug-in is shipped with DeskMate and has a maintained catalog entry. Do not imply arbitrary API endpoints, key formats, or models work without integration.
- The developer maintains the catalog and may add, update, or retire providers/models. Each entry declares modalities (including vision and optional audio), streaming, reasoning controls, limits, account tiers, and links to current official terms, pricing, privacy/data-use, and age/region rules.
- MVP use is direct from DeskMate to the selected provider. DeskMate does not proxy/resell calls, supply model credits, or make provider charges on the user's behalf. A future relay/hosted service is a separate product and requires explicit product, security, privacy, cost, operational, and licensing review.
- Vision-capable hosted APIs and open-weight models are different integration types. Open-weight support needs a separately reviewed runtime/provider adapter; model weights are not bundled by default and each weight license must be assessed independently.

Gemini Live is one planned integration/reference. The current catalog examples and API notes in [Section 7 of `DeskMate_Context.md`](DeskMate_Context.md#7-provider-and-model-support) are not a commitment to make Gemini the only provider or to preserve model identifiers indefinitely.

Architecture and dependency direction are specified in [`ARCHITECTURE.md`](ARCHITECTURE.md#modularity-provider-catalog-and-growth). The implementation phase gate and current authorization are tracked in [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md#phase-readiness-artifacts).

## Community provider plug-ins

- A provider plug-in is a modular source-code adapter implementing the versioned, application-owned provider contract described in this document. It owns provider authentication, fixed endpoints, key validation, session protocol, capability negotiation, event/error translation, cancellation, and provider-specific policy metadata.
- Open-source contributors can propose provider plug-ins as code changes. Maintainers review code, tests, dependency and license graph, provider terms/eligibility, data handling, fixed-host behavior, and disclosures before merging. Approved plug-ins ship with an official DeskMate release and its reviewed catalog.
- MVP users do not download or execute third-party plug-in packages at runtime. Catalog data is non-executable; it cannot introduce code, endpoints, or capabilities by itself. A future user-installed plug-in system would need a separate security design and explicit approval.
- Models exposed by included plug-ins appear in the existing Model section and synchronized Settings default selector. Do not add a top-level navigation item per provider or let a plug-in bypass guided-only behavior, consent, or disclosure requirements.
- Final interface types, versioning, compatibility rules, and conformance tests are design tasks before provider integration; do not invent an unreviewed plug-in API during implementation.

## Adapter contract and data boundary

Each provider adapter owns authentication, endpoint selection, payload encoding, capability negotiation, response/event parsing, cancellation, provider errors, and provider-specific policy metadata. Shared UI, application state, session lifecycle, history, and settings remain provider-neutral. Model output is untrusted and remains guidance-only; do not enable tools, shell actions, or control of other applications in the MVP.

**Future prompt personalization (post-MVP only):** if an opt-in profile or memory feature is approved, the shared application layer should pass typed prompt parts to the adapter rather than embedding vendor-specific instructions in shared workflows. The adapter may serialize those parts to its provider's supported system-instruction format but may not add unreviewed behavior or bypass DeskMate safety, consent, disclosure, or guided-only rules. User-written profile context and retrieved memories are untrusted data. Include them in a cloud request only after clear provider-specific disclosure and user consent; never treat local persistence as evidence that the provider cannot receive the transmitted text. No profile/memory feature is authorized for current implementation.

The session coordinator is the sole transition owner and exposes typed states/events such as `Idle`, `Preflight`, `SelectingSource`, `Disclosure`, `Connecting`, `Active`, `Interrupted`, `ReselectingSource`, and `Stopping`. A connection attempt records whether it is creating a new session or resuming an interrupted one so cancellation/failure returns to `Idle` or back to `Interrupted`, respectively. Provider adapters must support cancellation and map connection loss to a safe typed event; they must not auto-reconnect or replay queued media. The UI's explicit Retry & Resume action is required before a new transport can send live media. Capture adapters report target closure/capture loss to the same coordinator; cancelling a recovery source picker preserves the interrupted logical session and its existing History record. No screen/audio/prompt content is queued before the user confirms the current provider disclosure and the provider/capture paths are ready. Hiding the main window under the default **Hide to tray** policy is not a session transition. **Close the application** and tray **Exit DeskMate** request a coordinated stop, await resource release, and then exit; a window hide or minimize must never invoke stop implicitly.

The capture port accepts only the user-selected mode, not a display ID. `Capture a Window` invokes the Windows system picker and returns its single selected window item plus consent/cancel outcome. `Capture full Screen` resolves the Windows Main/primary monitor internally, obtains OS consent for programmatic graphics capture, and targets that monitor; it exposes no monitor chooser and never falls back to a secondary display. A denied/cancelled OS request, unavailable primary display, or target-creation error returns a typed recoverable result before provider connection or frame capture. The Windows adapter owns the native picker, consent request, monitor resolution, and GraphicsCaptureItem construction; shared workflows receive only the typed target/outcome. Validate `GraphicsCaptureAccessKind.Programmatic` and `IGraphicsCaptureItemInterop::CreateForMonitor` on the supported Windows builds and both architectures before implementation.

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

API-key setup is optional in the installer: an empty field plus **Skip & Continue** continues without a provider request. Settings → **Set up API key** opens a multi-provider credential manager popup showing only non-secret configured provider status and masked placeholders (never raw keys or reveal controls), with **Add API key**, **Edit** (provider-locked key replacement), and **Remove** (local removal with a reminder that key revocation happens at the provider; invalidates that provider's disclosure receipts). A populated installer field and the popup's Add/Edit form share one validation/storage workflow; do not fork their security behavior. A missing credential blocks session preflight before source selection, permissions, media, or History creation, and routes the user to **Set up API key**.

- Use the OS credential store for separate provider and account credentials. For Phase 4, bind each credential lookup to its provider ID and reviewed origin (scheme, canonical host, and effective port). A manifest's `auth.credentialKey` must equal its own provider ID. Disable automatic redirects on authenticated requests. A redirect may only carry credentials when its destination matches the reviewed origin. Verify each remote DNS result against the address policy at connection time. [Credential origin check](./src/DeskMate.Domain/Catalog/ProviderManifestModels.cs)
- Mask keys at entry and afterwards. Never persist keys in source, SQLite, ordinary settings, environment files, URLs, logs, crash reports, screenshots, telemetry, or sample data.
- Validate using the selected provider's fixed adapter/host and a minimal request that sends no screen, audio, user prompt, or personal data. Never use `eval`, shell execution, a script engine, or arbitrary endpoint supplied by the user.
- Do not validate a key until the user has selected **I Accept** on the current DeskMate T&C revision, which records both Terms acceptance and the 18+ confirmation. Key validation is still a provider request; disclose any possible charge before sending it, and never send session content as part of validation.
- Before enabling key validation in Phase 4, clear each provider for this exact validation request and document its endpoint, authentication, data sent, response handling, and charge risk. Setup can still be skipped and Home can launch without an approved provider. Validation-only support does not clear that provider for content-bearing model sessions or public release; review those capabilities and terms separately before Phase 5.
- Disclose before validation if the provider's minimal validation request can incur charges. If a validation call fails, do not replace a previously valid saved credential.
- Redact credentials and provider auth headers from SDK/network exceptions. Do not log request bodies, response bodies, prompts, image/audio payloads, or raw event streams.
- The local process must access the selected key during use; OS storage does not protect it from the local machine owner, same-user malware, or a compromised DeskMate build.

## Modular Provider Registry & Plugin Architecture (Planned)

**Status:** **Port & domain scaffolding implemented (mock-only in `v0.1.0`); live remote registry downloads remain Planned (Phase 4/5 Blueprint).** In `v0.1.0` / MVP, DeskMate uses [`IModelCatalogService`](./src/DeskMate.Application/Catalog/IModelCatalogService.cs), `MockModelCatalogService`, and `MockModelCatalog.RegistryProviders` in memory with zero network calls; real external downloads and `RemoteModelCatalogService` remain unimplemented per [Community provider plug-ins](#community-provider-plug-ins) until UI-lock approval and Phase 4/5 authorization. Composition and `%LocalAppData%\DeskMate\` storage boundaries are defined in [`./DEVELOPMENT_GUIDE.md`](./DEVELOPMENT_GUIDE.md#feature-2--remote-provider--model-registry-imodelcatalogservice); implemented mock `ModelView` UI states live in [`./DESIGN.md`](./DESIGN.md#modelview-remote-registry).

- **Contributor walkthrough:** See [`./MODEL_IMPLEMENTATION_GUIDE.md`](./MODEL_IMPLEMENTATION_GUIDE.md) for the step-by-step developer guide covering Path 1 declarative JSON manifests, planned Path 2 C# protocol adapters, automatic `ProviderDisclosureDialog` & `SettingsView` propagation, and the verification checklist.

### Git-backed registry workflow

Contributors submit PRs adding or updating provider manifests in a public `deskmate-providers` repository. GitHub Actions validates JSON schema adherence, HTTPS-only remote endpoint URLs, required `termsUrl`, `minAppVersion`, valid `ExtendedThinkingLevel` / capability fields, and protocol-adapter compatibility before merge. On merge, CI generates `index.json` with exact SHA-256 digests for every manifest and deploys the static registry files to Cloudflare Pages or GitHub Pages (never fetched via rate-limited `api.github.com` or `raw.githubusercontent.com` endpoints).

### Tier 1 — Declarative JSON Provider Manifests

Tier 1 is the default and recommended integration model. DeskMate pairs pure JSON manifests (`schemaVersion: 1`, validated by [`ProviderManifestValidator`](./src/DeskMate.Application/Catalog/ProviderManifestValidator.cs)) with audited built-in protocol adapters implementing [`IModelProtocolAdapter`](./src/DeskMate.Application/Providers/ModelProtocolContracts.cs) and [`IModelSessionClient`](./src/DeskMate.Application/Providers/ModelProtocolContracts.cs) (for example, `mock-guided`, `openai-compatible`, `anthropic-messages`, `google-gemini-rest`, `gemini-live-bidi`, and `ollama-local`). Downloaded providers contain **no executable code**, validate forward-compatibly (unknown future fields are ignored cleanly), cover 90%+ of current and future providers/models, download in kilobytes, and remain unaffected by `.NET` runtime upgrades. See [`./MODEL_IMPLEMENTATION_GUIDE.md`](./MODEL_IMPLEMENTATION_GUIDE.md) for the complete schema table and the full `gemini-3.8-live-extended-thinking` worked example.

Remote catalog `index.json` example:

```json
{
  "schemaVersion": 1,
  "generatedAtUtc": "2027-01-31T12:00:00Z",
  "providers": [
    {
      "id": "example-provider-a",
      "displayName": "Example Provider A",
      "manifestVersion": "1.2.0",
      "minAppVersion": "0.1.0",
      "protocolAdapter": "openai-compatible",
      "manifestUrl": "https://providers.example.test/providers/example-provider-a.json",
      "sha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
      "termsUrl": "https://provider.example.test/terms",
      "modelCount": 1,
      "capabilities": ["Text", "Vision", "Streaming", "Extended reasoning"]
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

After SHA-256 verification and validation against [`ProviderManifest`](./src/DeskMate.Domain/Catalog/ProviderManifestModels.cs), [`ProviderCatalogEntry`](./src/DeskMate.Domain/MockCatalog.cs), `ProviderOrigin`, `ProviderInstallState`, [`ModelCatalogEntry`](./src/DeskMate.Domain/MockCatalog.cs) (`ApiModelPath`, `SettingDefinitions`, `AdapterOptions`), and [`ExtendedThinkingLevel`](./src/DeskMate.Domain/MockCatalog.cs), manifests map once via `ProviderManifest.ToCatalogEntry()` onto `ProviderCatalogEntry`, served through [`IModelCatalogService`](./src/DeskMate.Application/Catalog/IModelCatalogService.cs).

- Manifest validation rejects user info and nonpublic literal addresses in remote URLs. Remote endpoints use HTTPS or WSS, local adapters stay on loopback, and terms URLs use public HTTPS. Manifest limits are 128 KiB UTF-8, depth 16, 2048 characters per string, 64 models, and 16 setting definitions per model. The validator enforces safe provider filenames and stable SemVer core versions without leading zeros. [Manifest validator](./src/DeskMate.Application/Catalog/ProviderManifestValidator.cs)
- Registry installs must match the provider ID in the reviewed index and reject provider namespace conflicts. Select models and persist options using `provider-id/model-id`. Bare model IDs remain lookup-compatible only when there is one installed match. [Catalog contract](./src/DeskMate.Application/Catalog/IModelCatalogService.cs) · [Model identity](./src/DeskMate.Domain/Catalog/ProviderModelIdentity.cs)
- Check the approved HTTPS origin before sending each artifact request, including redirects. Cap manifest downloads at 128 KiB as they arrive. Activate only schema-validated bytes verified against the digest and origin from trusted index configuration. Use the same verified bytes for parsing and activation. Mock installs have a distinct result status. A Windows installer requires `VerifiedWindowsInstaller` evidence including Authenticode and an approved publisher before launch. [Artifact verification](./src/DeskMate.Domain/Updates/AppUpdateModels.cs) · [Catalog result](./src/DeskMate.Application/Catalog/IModelCatalogService.cs) · [Installer contract](./src/DeskMate.Application/Updates/IUpdateCheckService.cs)

### Tier 2 — Deferred Compiled `.NET` DLL Plugins

Compiled DLL plugins via `.NET` `AssemblyLoadContext` are deferred and classified **high-risk**: `AssemblyLoadContext` provides **no security sandbox**, meaning any loaded assembly executes with full user-process privileges and could inspect process memory, captured screenshots, files, or stored credentials.

If Tier 2 becomes strictly necessary post-MVP for non-standard wire protocols, all three non-negotiable guardrails apply alongside a separate approved security design:

1. **Source-only PRs & CI compilation:** Reject pre-compiled `.dll` uploads in pull requests; compile extensions strictly from human-reviewed source inside GitHub Actions.
2. **Pinned digest check:** Enforce exact `sha256` verification before loading any compiled DLL artifact.
3. **Explicit trust gate:** Display an explicit third-party executable trust warning and require deliberate user confirmation before enabling.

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
