# Security Policy

> [Overview](./README.md) · [Contributing](./CONTRIBUTING.md) · [API & BYOK boundaries](./API.md#credentials-and-validation) · [Architecture security design](./ARCHITECTURE.md#security-design)

DeskMate handles sensitive desktop screen context, optional microphone audio, and user-owned AI provider API keys (**BYOK**). Protecting user credentials and local data boundaries is core to every release.

## Supported Versions

| Version | Branch / Status | Security Support |
|---|---|---|
| `v0.1.0` | `main` (Phase 3 mock-only UI & port baseline) | Security reports accepted on `main` |

## Reporting a Vulnerability (Private Disclosure)

**Please do not report security vulnerabilities in public GitHub Issues, Discussions, or Pull Requests.**

Use **GitHub Security Advisories** (**Security → Advisories → Report a vulnerability** on the repository) to submit a confidential report. Please include:

- A concise description of the issue and potential impact (e.g., credential leakage, unverified manifest execution, capture scope bypass, privilege escalation).
- Step-by-step reproduction instructions, affected file paths, and Windows/Avalonia build details.
- Any suggested remediation or mitigation, if available.

We aim to acknowledge reports promptly, validate fixes in private, and credit reporters in release advisories if desired.

## Enforced Security Boundaries

Contributors and reviewers must maintain these invariants across every PR:

1. **Strict BYOK Credential Isolation:**
   - API keys and auth tokens must **never** be persisted in `%LocalAppData%\DeskMate\settings.json` (`JsonFileUserPreferencesStore`), SQLite history databases, JSON provider manifests, logs, crash dumps, exception messages, or screenshots.
   - Live keys live strictly in the OS-backed credential store (Windows Credential Manager / Linux Secret Service) behind a reviewed credential vault boundary.
2. **SHA-256 Digest & HTTPS Verification:**
   - Planned manual updates ([`IUpdateCheckService`](./src/DeskMate.Application/Updates/IUpdateCheckService.cs) via `latest.json`) and declarative remote provider manifests ([`IModelCatalogService`](./src/DeskMate.Application/Catalog/IModelCatalogService.cs) via `index.json`) must resolve only from reviewed HTTPS hosts and reject any payload failing exact `sha256` verification.
   - Never accept arbitrary user-supplied endpoint URLs or unverified HTTP redirects for provider calls.
3. **No Unreviewed Binary Plugins (Tier 1 JSON First):**
   - Community AI providers ship as declarative **Tier 1 JSON manifests** parsed safely against domain schemas (`ProviderCatalogEntry` / `ModelCatalogEntry`) or as human-reviewed C# adapter source compiled in official DeskMate releases.
   - Untrusted `.dll` sideloading / arbitrary `AssemblyLoadContext` plugins are disabled and explicitly out of scope (see [`./API.md#tier-2--deferred-compiled-net-dll-plugins`](./API.md#tier-2--deferred-compiled-net-dll-plugins)).
4. **Capture Consent & Prototype Caveats:**
   - Screen capture always routes through OS-mediated consent and explicit per-session provider disclosure (`ProviderDisclosureDialog`) before any frame or audio buffer is transmitted.
   - `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` for the status overlay is treated as an OS composition aid requiring physical verification—never marketed as a cryptographic privacy guarantee.
   - [`./live_desktop.py`](./live_desktop.py) is an unverified standalone prototype reading `GEMINI_API_KEY` from environment variables; do not reuse its credential or transport patterns in the `.NET` app.
