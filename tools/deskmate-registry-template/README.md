# DeskMate Provider Registry Template

Starter blueprint for publishing a curated, cryptographically verified open-source provider registry (`index.json`, Tier 1 JSON manifests, and Tier 2 signed C# `.dll` adapters) for DeskMate.

## Three-Lane Trust Model

DeskMate loads external providers through three strict lanes:

1. **Lane 1 — Verified Registry Packs (`index.json`):**
   - Hosted statically (for example on Cloudflare Pages or GitHub Pages) over HTTPS.
   - Remote `.dll` adapter packs **must** carry both a valid SHA-256 digest and a valid ECDSA P-256 signature from a pinned maintainer key (`index.json` + `manifest.json`).
   - DeskMate fetches `index.json` using `ETag` / `If-None-Match` conditional requests (`304 Not Modified`) at most once every 24 hours (plus jitter) and caches it atomically in `%LocalAppData%\DeskMate\registry-cache.json`.
2. **Lane 2 — Custom Tier 1 JSON Manifests (`manifest.json`):**
   - Declarative JSON files binding an existing host protocol adapter (`protocolAdapter`).
   - Validated by `ProviderManifestValidator` (public HTTPS/WSS endpoints, loopback-only `-local` endpoints, public HTTPS `termsUrl` and optional `sourceUrl`, zero embedded secrets).
3. **Lane 3 — Opt-In Local Developer Mode (`AllowUnsignedLocalPacks`):**
   - Off by default (`false`) in DeskMate Settings (**Developer → Allow local unsigned model packs**).
   - Scoped strictly to manually staged `%LocalAppData%\DeskMate\providers\<provider-id>\` folders for local adapter iteration and source-audited builds (`Local · Unverified` badge).
   - Never relaxes signature verification for remote registry downloads.

## Repository Layout

- `manifests/<provider-id>/manifest.json` — Declarative Tier 1 manifests (`manifests/example-tier1/` starter included).
- `adapters/<provider-id>/` — Open-source Tier 2 C# adapter projects and an [example adapter project](./adapters/example-tier2/ExampleProviderAdapter.csproj).
- `scripts/Sign-Pack.ps1` — Zero-dependency PowerShell + .NET `ECDsa` script for ECDSA P-256 key generation, `.dll` + `manifest.json` validation/signing, and deterministic `dist/index.json` emission.
- `.github/workflows/pr-validate.yml` — PR check building all adapters and validating all manifests.
- `.github/workflows/publish-registry.yml` — Main-branch pipeline that compiles adapters, signs `.dll` packs using `DESKMATE_SIGNING_PRIVATE_KEY_PEM`, attaches GitHub build provenance attestations, builds `dist/`, and deploys to Cloudflare Pages.

## Develop a Tier 2 adapter

For a Tier 2 adapter targeting `net10.0`, add this `PackageReference` inside an `<ItemGroup>` in the adapter project. Use version `0.1.0` of [`DeskMate.Contracts` on NuGet](https://www.nuget.org/packages/DeskMate.Contracts).

```xml
<PackageReference ExcludeAssets="runtime" Include="DeskMate.Contracts" PrivateAssets="all" Version="0.1.0"/>
```

`ExcludeAssets="runtime"` keeps `DeskMate.Contracts.dll` out of the adapter output so the plug-in uses the host’s shared assembly. `PrivateAssets="all"` prevents NuGet from passing the contracts dependency to consumers of the adapter. [Template contributor guide](./docs/CONTRIBUTING_MODELS.md#lane-1--submit-a-tier-2-open-source-c-adapter-pack-deskmatecontracts)

## Quick Setup

1. Generate a maintainer ECDSA P-256 signing keypair:
   ```powershell
   pwsh ./scripts/Sign-Pack.ps1 -NewKeyPair
   ```
2. Save the private PKCS#8 PEM as repository secret `DESKMATE_SIGNING_PRIVATE_KEY_PEM` (plus `CLOUDFLARE_API_TOKEN` and `CLOUDFLARE_ACCOUNT_ID` for Cloudflare Pages), and pin the printed public SPKI PEM inside DeskMate's `EcdsaAdapterPackVerifier`.
3. Update `Origin` in `.github/workflows/publish-registry.yml` to your custom public HTTPS domain (never `example.com`).
4. Build/validate locally before opening a PR:
   ```powershell
   pwsh ./scripts/Sign-Pack.ps1 -ValidateOnly -Origin https://providers.deskmate.dev
   ```

See [`docs/CONTRIBUTING_MODELS.md`](./docs/CONTRIBUTING_MODELS.md) for contributor instructions across all three lanes.
