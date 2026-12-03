# DeskMate — Application Context & Phase-wise Development Plan


> [Overview](README.md) · [File index](PROJECT_MAP.md) · [Canonical rules](DeskMate_Context.md) · [Active phase](DEVELOPMENT_GUIDE.md)
>
> **Related docs:** [Development guide](DEVELOPMENT_GUIDE.md) · [Design](DESIGN.md) · [Copy deck](COPY.md) · [Architecture](ARCHITECTURE.md) · [API contracts](API.md) · [Tasks](TODO.md)
>
> **Baseline:** `v0.1.0` · Phase 3 UI lock approved · Phase 4 active, Milestones 1–5 complete · owner-locked C#/.NET 10 LTS + Avalonia 12.2 core. Phase 0 Windows x64 build/publish, `win-arm64` cross-publish, and host Win32 binding smoke checks passed; the Windows floor is build 26100+ on an actively serviced Windows 11 release. Approved Avalonia package versions are pinned. [`DeskMate.sln`](./DeskMate.sln) is the sole supported implementation; the legacy Phase 0 Python prototype has been permanently removed.


## 1) Project Name
**DeskMate**

## 2) Product Summary
DeskMate is a privacy-conscious, polished desktop interface for adults (18+) who want guided help from vision-capable AI models while using desktop software. Users bring their own provider API keys. The provider-neutral DeskMate host connects through compatible adapters. Real provider implementations and manifests are distributed through the [DeskMate Registry](https://github.com/niyaazshaikhh/deskmate-registry). DeskMate does not resell provider access or pay for users' model usage in the MVP. Privacy and security describe design goals and controls, not a guarantee against every threat or provider-side handling.

## 3) Product Vision
DeskMate should feel like a real premium desktop product:
- clean and responsive UI
- easy onboarding
- privacy-first behavior
- simple setup for non-technical users
- flexible enough for future model changes
- usable across many workflows, not tied to one app or one model
- built in phases, not all at once

## 4) Core Goal
Help users learn and use software more easily with guided support while keeping the experience secure, fast, and simple.

---

# 5) Target Audience

## Primary
- Adult learners (18+)
- Developers
- Designers

## Secondary
- Office workers
- Teachers
- Content creators

DeskMate is for people aged **18 or older**. Do not direct it to, or make it available for use by, people under 18. Do not collect date of birth merely to enforce this product boundary; use a clear age confirmation and respect any stricter provider eligibility requirements.

The UI should be beginner-friendly but still feel polished enough for advanced users.

---

# 6) Supported Platforms

## MVP Launch Platform
- **Windows first**

## CPU architecture targets
- Windows MVP architecture targets are **x86_64 (Intel/AMD 64-bit)** and **ARM64/AArch64 only**. Legacy 32-bit x86 Windows is out of scope.
- **Minimum Windows target (owner-locked 2026-11-30):** Windows 11 version 24H2, OS build 26100 or later, across Home, Pro, Education, and Enterprise on x86_64 and ARM64. The device must run a Microsoft release/edition that is actively serviced; 26100 is the technical floor, not an exception to Microsoft's servicing lifecycle. As of 2026-11-30, 24H2 Home/Pro servicing ended 2026-10-13, so those editions must use a later serviced release.
- Planned Ubuntu builds remain x86_64 and ARM64/AArch64. Verify the selected .NET/Avalonia runtime and every native dependency on each target; track exact-version ARM64 risks and require native-device validation before claiming support. See the build/test matrix in `ARCHITECTURE.md`.

## Minimum system requirements

The accessible, low-barrier Windows MVP target is:

- **OS:** Windows 11 24H2, build 26100 or later, on an actively serviced Windows release/edition (Home, Pro, Education, or Enterprise).
- **Architecture:** 64-bit x86_64 or ARM64.
- **Processor:** Dual-core 64-bit processor, 1.6 GHz or faster.
- **Memory:** 4 GB RAM minimum; 8 GB recommended for smooth multitasking with screen capture and target applications.
- **Storage:** Approximately 250 MB free for DeskMate and local SQLite session metadata. Verify this estimate against the final runtime/package mode before release.
- **Display:** 1280×720 minimum with 100%–150% DPI scaling. The 960×540 16:9 design frame must reflow or scale to fit without clipping; verify at 150% scaling.
- **Audio and network:** Speakers/headphones and broadband internet for BYOK cloud streaming. Microphone is optional for text-only guidance and required for live voice.
- **Runtime:** Bundled or standard .NET 10 Desktop Runtime. No GPU, WSL, or Docker required.
- **Install and permissions:** Per-user installation defaults to `%LocalAppData%\Programs\DeskMate`; users may choose another destination. No administrator rights or elevation are required.

See [`README.md`](README.md#minimum-system-requirements) for the user-facing requirements and [`ARCHITECTURE.md`](ARCHITECTURE.md#minimum-system-requirements-windows-mvp) for the engineering notes and validation caveats.

## Future Platform
- **Ubuntu Linux compatibility after the Windows MVP is stable**

## Cross-platform rule
The application must be designed so the future Linux version does **not** require a full rewrite.  
Core logic should be platform-independent wherever possible.  
Only operating-system-specific code should be isolated behind adapters/services.

### Selected Linux target
- Minimum target: **Ubuntu 24.04 LTS**.
- Also target later Ubuntu LTS releases, but add each release to the supported list only after building and validating DeskMate on it. Build for both x86_64 and ARM64/AArch64. Do not promise compatibility with every future release without verification.
- Support both **Wayland and X11** desktop sessions on supported Ubuntu releases. Prefer Wayland when the user's session is Wayland; keep X11 support as a separately tested platform path.
- Linux release feature parity is required: every Windows MVP feature must have a Linux equivalent with the same user outcome. Platform-native permission dialogs or different interaction steps are acceptable; silently dropping a feature or shipping a permanently reduced Linux edition is not.
- If the current desktop session denies or does not expose a required capability, explain the limitation and give the user a clear next step. Treat missing required feature support on the supported Ubuntu/desktop-session matrix as a release blocker, not an acceptable permanent fallback.

### Selected Linux distribution format
- Build a native **`.deb` package** as the first Ubuntu distribution format. Ubuntu Desktop documents Debian packages as an application installation format, and it avoids requiring Ubuntu users to install an additional package ecosystem.
- Keep packaging and OS integration isolated so a Flatpak package can be added later if users request broader Linux distribution support. Do not make AppImage or Flatpak an MVP requirement.
- Use standard desktop entries, icons, install paths, user data paths, and clean uninstall behavior. Do not require users to run the application as root.

### Owner-locked production stack
The production technology stack is owner-locked as recorded in [Section 16](#16-recommended-tech-direction). Phase 0 is closed and the owner authorized Phase 1 UI-shell scaffolding. Native ARM64 device validation and production subsystem integrations remain future gates; the UI-lock gate still blocks provider or device integrations.
- Use the platform's supported screen-capture consent mechanism on Linux. For Wayland, evaluate the XDG ScreenCast portal and PipeWire path; for X11, implement and validate the corresponding capture adapter. The UI must still make the chosen source and active capture state clear.
- Implement `Ctrl + Alt + G` as a configurable global shortcut on both Linux sessions. Use the supported desktop/global-shortcut mechanism for Wayland and a separate X11 adapter as needed. Verify the shortcut can be registered and changed on every supported Ubuntu session; do not assume identical low-level APIs.
- **Ubuntu 24.04 Wayland hotkey compatibility check:** Ubuntu 24.04 ships GNOME 46, while GNOME's official Global Shortcuts portal support arrived in GNOME 48. Therefore, calling the GlobalShortcuts portal alone is not enough to meet the mandatory shortcut requirement on Ubuntu 24.04 Wayland. During the Linux phase, implement and validate a user-visible GNOME 46-compatible shortcut registration path (or another supported desktop integration) in addition to the portal path. If no safe, maintainable path is available, do not claim Ubuntu 24.04 Wayland support or Linux feature parity until resolved. Never use hidden keylogging or silent input hooks.
- Before distribution, produce a per-release dependency and asset inventory, SPDX license report/SBOM, required notices, and an architecture-specific redistribution review. A clean report is a release condition, not a guarantee that future upstream or provider terms will never change.

### Windows-first, Linux-ready requirement
Windows is the first release target; Ubuntu is a planned second platform. Linux support is deferred, but portability is a day-one architecture requirement. The Windows MVP must not be built in a way that makes Ubuntu support require replacing the UI or rewriting core app behavior.

- Choose and keep a UI framework that supports both Windows and Ubuntu before building the UI foundation. Do not use a Windows-only UI toolkit for shared screens.
- Keep shared product behavior, state, settings rules, model selection, and provider logic independent of operating-system APIs.
- Define platform service interfaces for window capture, global hotkeys, tray, audio devices, credential storage, paths, and packaging. Put Windows implementations behind a Windows adapter; add Ubuntu implementations later behind the same contracts. Do not define startup or app-notification services for the MVP.
- Do not call Win32 APIs, assume Windows paths, or depend on Windows-only services from shared UI or core modules. Route OS-specific behavior through the platform service layer.
- Use portable configuration/data paths and a credential-storage abstraction. Select the secure storage backend per operating system.
- Keep UI layouts responsive to different window managers, decorations, scaling factors, and input conventions. Avoid relying on custom window controls that cannot behave consistently across platforms.
- Add Linux support only after the Windows MVP is stable, but maintain a portability checklist during Windows work and avoid choices known to block Ubuntu.
- Treat screen/window capture and global shortcuts as platform-dependent capabilities. Use a clear permission or unsupported-state UI during development; a required capability that is missing on a target Ubuntu release/session must be resolved before that configuration is declared supported.

### Linux implementation details to settle before the Linux phase
Keep these implementation details open until the Linux phase and record the final choices in `ARCHITECTURE.md`:
- Ubuntu desktop environments/session configurations to include in the validation matrix, starting with Ubuntu Desktop's standard GNOME session under Wayland and X11 where available
- exact Linux packaging toolchain and delivery/update channel for the `.deb`
- CI or physical/virtual test-machine strategy for Wayland and X11
- whether to add Flatpak after the Ubuntu `.deb` release

Do not delay Windows UI work while these later-release details are open. Flag any early architecture choice that could block the selected Ubuntu target.

### Official platform references
- [Ubuntu release lifecycle](https://ubuntu.com/about/release-cycle)
- [Ubuntu 24.04 LTS release notes (GNOME 46)](https://documentation.ubuntu.com/release-notes/24.04/)
- [Ubuntu Desktop application installation formats](https://documentation.ubuntu.com/desktop/en/24.04/how-to/software/install-an-application/)
- [GNOME 48 Global Shortcuts support](https://release.gnome.org/48/developers/)
- [Avalonia supported platforms](https://docs.avaloniaui.net/docs/supported-platforms)
- [Avalonia framework license](https://github.com/AvaloniaUI/Avalonia/blob/main/licence.md)
- [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)
- [.NET runtime licensing and third-party notices](https://github.com/dotnet/core/blob/main/license-information.md)
- [XDG ScreenCast portal](https://flatpak.github.io/xdg-desktop-portal/docs/doc-org.freedesktop.portal.ScreenCast.html)
- [XDG Global Shortcuts portal](https://flatpak.github.io/xdg-desktop-portal/docs/doc-org.freedesktop.portal.GlobalShortcuts.html)
- [XDG Desktop Portal security model](https://flatpak.github.io/xdg-desktop-portal/docs/security-model.html)

---

# 7) Provider and Model Support
DeskMate is **provider-neutral and BYOK (bring your own key)**. Users choose a provider and supply the API key for their own provider account. DeskMate's core does not resell, proxy, or pay for model-provider usage in the MVP; provider usage and charges are between the user and the selected provider.

The developer maintains a supported provider/model catalog. DeskMate supports a **three-lane open-source model trust policy** (authorized 2026-12-03):
1. **Official / Verified Community Registry packs:** SHA-256 + ECDSA P-256 signed by pinned maintainer keys (supporting multi-key rotation); cryptographic signatures are required unconditionally for all remote downloads in Release builds.
2. **Tier 1 Custom JSON manifests (`manifest.json`):** Non-executable declarative JSON configs paired with reviewed built-in adapters and validated by `ProviderManifestValidator` (safe by default; may optionally declare an `https://` `sourceUrl` repository link).
3. **Opt-in Local Developer Mode (`AllowUnsignedLocalPacks`, default `false`):** Applies **only** to manually placed local `%LocalAppData%\DeskMate\providers\` folders, never relaxes remote registry downloads, still enforces SHA-256, byte limits, reparse-point checks, and schema validation, and visibly badges those entries as **Local · Unverified**.
“Provider-neutral” still does not allow arbitrary unimplemented APIs or arbitrary untrusted URLs; remote downloads remain strictly pinned and cryptographically verified. Additional reviewed plug-ins can add providers and models without changing shared application logic.

The product is intended to work with vision-capable models that can receive the user-selected screen content and provide guided explanations. Live audio, response audio, reasoning controls, streaming, and other model-specific features are optional capabilities; expose them only when the selected adapter/model supports them. A supported model may be a commercial hosted API or an open-weight model served through a separately implemented local/provider adapter. Open weights are not automatically OSI-licensed software; audit their individual terms before redistribution or bundling. Do not bundle model weights in the MVP unless separately approved.

Gemini is a planned provider/example, not a DeskMate-wide assumption. These currently documented Gemini entries are API references only and must be re-verified before integration; they do not make Gemini the exclusive provider or set a mandatory default. Both app configurations start with an empty installed catalog on a fresh profile. The supported catalog lists reviewed registry integrations. Opt-in Developer Mode allows testing packs in the local user providers folder. Model and adapter capabilities come from each installed integration.

| Display name | Exact model ID | Intended use |
|---|---|---|
| Gemini 3.8 Live | `gemini-3.8-live` | Example model for quick, natural, low-latency live voice conversation and guided help. Interleaved reasoning is built in; do not expose a thinking-level setting for this model. |
| Gemini 3.8 Live — Extended Thinking | `gemini-3.8-live-extended-thinking` | Example model for complex, multi-step tasks where additional background reasoning is useful. The API supports configurable `low`, `medium`, or `high` reasoning. |

Treat IDs as provider identifiers, separate from user-facing labels. Catalog entries must declare modality/capability support and point to the provider's current pricing, terms, and data-use information. Maintain provider and model metadata in a registry so catalog updates do not require a UI redesign. The setup and Settings flows allow the user to add/manage keys for supported providers exposed by reviewed plug-ins included in the release; never imply that an arbitrary unsupported provider API is already integrated. Models from all included plug-ins appear in the existing Model section, not in separate provider-specific navigation.

### Model selection behavior (design now, wire later)
- Explain the practical difference in plain language; do not imply Extended Thinking is always better.
- Do not mandate a provider-wide default. Let users choose a default from the currently supported catalog; a developer recommendation is optional and must not imply that other supported providers are inferior.
- The initial version has no assistant modes. Users choose a supported model from the Model list; DeskMate gives guided instructions and explanations only. It does not operate other apps, execute tasks, or take actions for the user. Action-taking may be considered for a future version.
- Where a selected model supports adjustable reasoning, **Low** is the default. Selecting that model opens its supported level choices and a provider/model-specific usage warning. Do not show Gemini-specific settings for models that do not support them.
- The Model page and Settings default-model selector remain one synchronized preference. Selecting Extended Thinking through either entry point must present the same level-selection flow; preserve the saved level for that model.
- Design UI states for connecting, connected, reconnecting, interrupted, and disconnected sessions.
- Model switching during an active session must have an explicit, understandable transition; never silently drop or restart a session.
- Show model and connection status in the UI without exposing internal protocol details to ordinary users.

### Integration constraints for a later phase
- For each provider/model, use the provider's official API, model, pricing, data-use, and acceptable-use documentation. Re-check terms and capabilities when integration begins and again before releases; service rules and catalog availability change.
- Keep authentication, session setup, event parsing, capability mapping, errors, and provider-specific tool protocol behind that provider's adapter. Keep UI state and session lifecycle provider-neutral.
- DeskMate's MVP remains guided-only: never enable model tools/function calls that operate other apps, execute commands, or take actions for the user.
- Do not assume vision, audio, streaming, reasoning, or context capabilities are shared by all models. Define per-model capabilities and do not require a feature from models that do not support it.
- Never put API keys in source, logs, crash reports, or UI-readable configuration. Store each provider credential using an appropriate secure credential store and keep provider/account references separate from secrets.
- Key validation must use the selected provider's fixed adapter/host, send no screen/audio/prompt content, and disclose if the minimal validation request can incur provider usage charges.
- Do not hard-code prices, quotas, context limits, retention periods, training/data-use claims, or availability into product copy. Link to the provider's current official terms and display accurate provider/account-tier disclosures before content is sent.

These model details inform labels, selection screens, and future architecture. They do **not** authorize model/API wiring during the UI phases below.

### Official references for the implementation phase
- [Gemini API reference](https://aistudio.google.com/api-reference)
- [Gemini 3.8 Live model](https://aistudio.google.com/docs/models/gemini-3.8-live)
- [Gemini 3.8 Live Extended Thinking model](https://aistudio.google.com/docs/models/gemini-3.8-live-extended-thinking)
- [Gemini Live API guide](https://aistudio.google.com/docs/live-api)
- [Thinking in the Live API](https://aistudio.google.com/docs/live-api/thinking)

---

# 8) UI / Brand Direction

## Logo and App Icon
- The logo and app icon must use the same core symbol; the app icon is the compact adaptation of the logo, not a different mark
- Preserve the same recognizable silhouette across app, launcher, tray, and installer; adapt only for size, legibility, and platform icon masks
- Keep the identity consistent across launcher, tray, and installer screens

## Visual Reference — close visual match required
Reference: **https://x.ai/bot**

Match the reference closely for the visual attributes the user selected:
- color palette, including page/background tones, surfaces, borders, text hierarchy, and accent colors
- typography: font family where available, weight, size hierarchy, letter spacing, and line-height
- icon visual language: stroke/fill treatment, weight, proportions, and corner character
- spacing rhythm, border treatment, radii, and overall visual polish

Before implementation, inspect the current reference and record a small DeskMate design-token sheet (colors with hex values, exact font family and weights, type scale, spacing scale, radii, and icon rules). Use the same font family and typography styling as the reference wherever technically and legally available. If the font cannot be bundled or rendered in the app, document the constraint and use the closest available fallback. Verify colors and typography side-by-side against the live reference during the UI phase.

This is a **visual-style reference only**. Do not reproduce x.ai/Grok branding, logo, product name, marketing copy, page composition, content, illustrations, product features, workflows, or interaction patterns. Design DeskMate's own information architecture, screens, copy, and identity using the matched visual language. Do not use xAI assets as DeskMate assets.

### Owner-locked visual foundation (2026-11-30; Light eye-comfort refinement 2026-12-01)
- Preserve the current UI design's neutral aesthetic and palette roles as recorded in the `DESIGN.md` token table; do not introduce an unapproved replacement color theme or shift the visual direction.
- Owner-directed Light palette eye-comfort refinement (2026-12-01): soften Light / `Default` surfaces, borders, inks, and semantic states from stark `#FFFFFF` / `#111214` to the low-glare neutral hierarchy (`#F3F5F8` -> `#ECEFF4` window, `#FAFBFD` cards, `#E8ECF2` muted trays, `#D7DDE7` borders, `#1F232A` / `#232730` primary ink/action) recorded in `DESIGN.md`, while preserving Dark mode unchanged and keeping all Phase 3 screens mock-only pending owner review.
- Use the supplied **Inter** family as the required primary UI typeface across the app and installer. Segoe UI is only a system fallback if Inter cannot load; it is not an alternative design font.
- The shared app window's design bounds are **960×540 (16:9)** on the 1600×900 reference canvas with a **768×432 (16:9)** runtime minimum and centered ~75% work-area launch. Per owner-directed Phase 3 smooth-resize refinement (2026-12-02), native edge/corner dragging resizes freely and smoothly within usable work-area limits without mid-drag `Width`/`Height` lock loops, while `ResponsiveBreakpoints` (`compact`, `compact-width`, `wide`, content `MaxWidth="1160"`) keeps the shared header and all six primary views responsive across `768×432`, `960×540`, and large displays.
- The shared title/header composition is locked: text-only **DeskMate** at the left, the six primary navigation items centered, and **Minimize** then **Close** at the right; no logo symbol or maximize control in the header.
- These owner-locked visual foundations do not mean the complete screen/state set has passed review or that the overall UI-lock gate is complete. Exact runtime min/max dimensions and framework-specific chrome implementation remain open.

## Border Radius
Use elegant soft corners inspired by Apple-style product UI:
- rounded but not cartoonish
- consistent across cards, buttons, dialogs, inputs, and panels
- clean and premium

## Shared Home–About application layout
- Keep Home, Model, Capture, History, Settings, and About on one shared primary-page shell. Use a 1600×900 design canvas with a centered 960×540 window at (320,180), an 18px window radius, and a 16:9 aspect ratio.
- Keep the header 56px high with the text-only DeskMate name at the left, a fixed-position Home / Model / Capture / History / Settings / About navigation row, and Minimize then Close controls at the right. This composition is owner-locked. Do not show a logo symbol or maximize button in this header.
- Keep all navigation labels on the same baseline and at the same x positions across every page; only the selected pill and active text weight change.
- Use one divider and a consistent 36px horizontal page inset. Preserve the page-specific content composition inside the shared grid; do not duplicate top-level navigation in sidebars.
- Keep the desktop backdrop motif, window surface/shadow, taskbar tint, selected taskbar tile, and supplied taskbar mark sizing consistent across the primary screens.
- The setup wizard and focused UI-state samples retain their own canvases/layouts while sharing typography, icon, color, radius, and control tokens.

## Motion / Animation
The app should feel smooth and calm, similar to a macOS application:
- subtle transitions
- gentle fade / slide effects
- no harsh motion
- no flashy or bouncy animations

## Icon Style
Use a consistent Lucide-style outline icon family across the application: minimal, clean, rounded, and consistent in visual weight. Use a 24px base canvas, 2px strokes, round caps and joins, and simple recognizable forms. Scale proportionally for compact controls. Do not mix icon packs; use fills only for semantic states, provider marks, or supplied DeskMate branding. The runtime package choice remains pending. Do not copy branded logos or use emoji as interface icons.

## Typography
Typography must match the chosen UI direction:
- modern
- readable
- clean
- balanced
- premium
- easy to scan

### Required supplied resources — source of truth
The developer agent must inspect and use the existing project resources before creating replacement assets or inventing new screen designs. Paths below are repository-relative; the directory is named `RESOURCES` in the current workspace.

#### Current logo/app icon assets
- `RESOURCES/new-deskmate-app-icon-white-svg.svg` — current white-symbol app icon variant.
- `RESOURCES/new-deskmate-app-icon-black-svg.svg` — current black-symbol app icon variant.
- `RESOURCES/new-deskmate-app-taskbar-icon-svg.svg` — current taskbar/tray-sized icon variant.
- Use the same core DeskMate symbol from these current assets for the logo and app icon. Choose the white/black variant to maintain contrast against its background. Do not redesign or substitute a different symbol without an explicit product decision.
- No separate `RESOURCES/Old Logo/` directory is present in the current working tree. The three current supplied marks above are the brand source of truth; do not infer other archived assets from old UI sketches.

#### UI reference screens and setup flow
- `RESOURCES/UI/deskmate_ui_context.md` — supplied screen descriptions, setup flow, and component/style notes. Read this before implementing screens.
- `RESOURCES/UI/tray-menu-refined-sample.svg` — separate Windows notification-area overflow and DeskMate tray-options mock. Do not put this flyout on the Home screen; Home retains only the selected/running DeskMate taskbar application icon.
- All ten original UI reference images are stored under `RESOURCES/UI/OLD UI Sketch/`, not directly in `RESOURCES/UI/`. Their exact paths are listed in [`PROJECT_MAP.md`](PROJECT_MAP.md#original-image-references). Preserve the actual `DeskMat` spelling in `setup-3-DeskMat-Permissions-Setup-Window.png`.
- Treat these images as the initial design and flow references to implement and refine. Preserve their intended DeskMate screen purpose while applying the visual direction and usability/privacy rules in this context. Where an asset note conflicts with this context (especially API key security, capture privacy, platform behavior, or phase gates), follow this context and document the discrepancy; do not copy an unsafe behavior from a mockup.

#### Required font files
Use **Inter** from `RESOURCES/Font/inter/` as DeskMate's primary UI font. The supplied directory includes static and variable TTF files, `OFL.txt`, and `README.txt`; select only the weights needed by the UI and preserve the font license and notices when packaging. Do not bundle or redistribute the font by itself. Inter is licensed separately from DeskMate under SIL OFL 1.1; the root Apache-2.0 license does not replace it.

Use Regular for body text, Medium or Semibold for controls and section headings, and Semibold/Bold for prominent headings. Use lighter or heavier weights sparingly. Register/load the font from the project assets and ensure the exact font files and OFL notice are included in Windows packaging. All refined SVG UI samples now declare Inter with Segoe UI as a fallback; verify the rendered type and alignment against the supplied Inter files during the UI phase.

---

# 9) Window and Layout Rules

## Default Window Behavior
- The primary app window launches centered using the **16:9** ratio of the approved 960×540 design frame (~75% of usable work area, e.g. 1120×630 logical pixels on a 1494×840 usable work area), clamped to the display work area and **768×432** runtime minimum, and resizes smoothly via native OS edge/corner dragging without mid-drag cursor-fighting lock loops. Keep content responsive from `768×432` through large displays (centered `MaxWidth="1160"`). Exact final release bounds remain to be validated across supported displays and UI scaling before Phase 1/UI-lock approval.
- Do not provide a maximize button or open full-screen. The visible title/header controls are **Minimize** and **Close** only; the text-only DeskMate name stays at the left, primary navigation stays centered, and these controls stay at the right.
- Minimize sends the window to the Windows taskbar. Close follows the saved **Close button behavior** preference defined in Section 11.
- Keep content responsive within the 16:9 window. Exact runtime minimum and maximum dimensions remain to be validated against supported displays and UI scaling before Phase 1 approval.

## Layout Expectations
Users should always understand:
- where they are
- what the app is doing
- what to do next
- how to go back

The interface should use a clear and consistent navigation structure.

---

# 10) Installation and First Launch Flow

The setup screens in `RESOURCES/UI/setup-*-refined-sample.svg` belong to the installer wizard launched by running `deskmate.exe`; they are part of the initial installation flow, before the installed DeskMate app opens. The initial installer flow is **Welcome → T&C → Install location → API key → Permissions → Finish**. T&C is a dedicated, long-scrollable setup step; it is never a modal on the installed Home screen. The draft legal text is in [`TERMS.md`](TERMS.md). **I Accept** confirms the user is at least 18 and agrees to the current Terms revision; no separate checkbox or date of birth is collected. **Decline** exits setup without installing app files, validating a provider key, or requesting permissions. Acceptance unlocks setup but does not authorize screen/audio sharing. The API-key step is optional: **Skip & Continue** with an empty field continues without a credential; if a key is entered, **Skip & Continue** validates it and stores it securely before continuing. If validation fails, the user can correct or clear the field and continue without a key. Users can view, add, replace, or remove keys later from Settings → **Set up API key**. Use a per-user install by default, with no administrator elevation, and allow the user to change the destination from `%LocalAppData%\Programs\DeskMate`. Keep installer choices in the installer; do not treat these screens as a post-install walkthrough.

## Setup completion
The installer wizard ends with a **Finish** action. Activating it completes setup, closes the wizard, and automatically launches the installed DeskMate application for its first run. Keep installer chrome limited to the controls shown in the setup design; do not add a separate Help button without an owner-approved UI change. Replace About and support placeholder URLs before public release.

## First Launch
After installer Finish, open the installed app to Home, whether or not a provider key was configured. There is no separate post-install guide in the initial version. If setup was skipped, Settings → **Set up API key** opens the provider key manager popup (configured provider list plus shared Add/Edit form) for later configuration. A session preflight with no valid credential stays Idle and routes the user to **Set up API key** before opening a capture picker or creating a History record.

The setup/first-run flow must require confirmation that the user is at least 18 years old. The **I Accept** action records both the 18+ confirmation and acceptance of the current Terms revision. Do not ask for or store full date of birth. Store only the accepted Terms revision, acceptance timestamp, and 18+ boolean locally so setup and later launches can enforce the gate; never put acceptance details in logs or send them to a provider. Re-present the gate when a material Terms revision requires renewed acceptance. A provider may impose stricter age, region, account, or use restrictions; the supported-provider catalog and user-facing notices must reflect those requirements.

Show the full provider data-use popup on the first session start for each model. It names the provider, recipient, source, modalities, applicable account caveats, data-use practices, billing, and current terms. **Confirm & Start Session** saves only the model ID locally. **Cancel** sends no content and saves no acknowledgement. Subsequent explicit starts reuse the acknowledgement, including after restart or source changes. Replacing or removing a provider’s API key resets only that provider’s models. [Disclosure copy](COPY.md#copy-provider-disclosure)

## Updates and initial distribution
- Updates are manual and user-initiated. DeskMate does not silently download or install updates in the background. **Check for updates** presents the result and, when applicable, a download destination; the user downloads and runs the installer.
- Initial About, social, website, support, and update destinations may use clearly marked placeholder links based on `https://example.com/`. Replace them with owner-provided destinations before any public release.
- DeskMate is an open-source project. The maintained core application is intended to remain free to download and use; optional donations/support are the planned initial funding path. The MVP does not resell, proxy, or subsidize model-provider services. Users provide their own provider keys and pay providers directly under provider terms.
- The root `LICENSE` applies Apache-2.0 to DeskMate-authored project material except components/assets with their own license or notice. Keep third-party font, icon, library, model-weight, and provider terms separate; Apache-2.0 does not relicense them.
- Apache-2.0 permits commercial use and redistribution by others. DeskMate may offer future optional separately licensed features or services only after a reviewed product, provider, privacy, security, and licensing plan. Keep such work separable from the Apache-licensed core where possible. Do not promise exclusive control over the core or a future proprietary relicensing of community contributions without obtaining the necessary rights.
- This is the project's current release policy, not a restriction on recipients: third parties may charge for their own copies/forks under Apache-2.0. If DeskMate is sold or transferred, the public Apache-2.0 grants remain in force; an acquisition does not revoke them or automatically provide exclusive rights to all contributions.
- Before a public release, approve privacy/terms disclosures, verify provider eligibility and data-use requirements, clear branding rights, and record Avalonia/.NET runtime, bundled-font, icon, dependency, model-weight, and installer licensing/redistribution evidence. Do not describe any review as complete until evidence is recorded.

### Open-source and monetization rules
- Do not add noncommercial or no-redistribution conditions to the Apache-licensed core. If a future feature is proprietary, define whether it is a separate work, optional service, or separately licensed module before development; do not assume a separate repository alone resolves derivative-work or contributor-rights questions.
- Accept contributions under the repository's Apache-2.0 terms. Before pursuing dual licensing, closed-source reuse of community contributions, or an exclusive sale of project IP, obtain legal review and contributor permissions (for example, an appropriate CLA) before accepting the affected contributions.
- Donation/support links are voluntary and must not imply that payment buys provider API usage, changes provider terms, or is required to use the core.

## Session flow and visible states

The configured global shortcut defaults to **Ctrl + Alt + G**. It mirrors the Home session control: in `Idle`, start the flow; while `Connecting`, cancel that attempt; while `Active` or `Interrupted`, stop/end the logical session. The in-app **Stop Session** control remains available while the Home window is open. Never start capture simply because DeskMate is running.

The synchronized default capture source is **Capture a Window**. Changing it in Capture updates Settings and vice versa. **Capture full Screen** always targets only the Windows Main monitor (primary display); there is no monitor selector. Follow this order for a new session:

1. **Preflight:** confirm a supported default model, its stored provider credential, session capability, and Windows capture support. If no valid credential is configured, remain in Home/`Idle` and offer **Set up API key**, opening the Settings credential manager popup (pre-selected to the missing provider's Add form with Back to the list); if another check fails, explain it and link to Model or the relevant recovery step. Do not open the picker, request capture/microphone access, or create a History session yet. Cancelling API setup returns safely to Idle without starting a session.
2. **Choose a source and obtain Windows consent.** Capture a Window uses DeskMate’s guarded window picker so the selected handle and owning process ID can be locked and revalidated. Capture full Screen always targets the Windows Main monitor without a monitor selector or secondary-display fallback. Both paths request Windows programmatic graphics capture access before creating the WGC target. Capture requires Allowed. A cancelled or denied initial attempt stays Idle. During recovery, it stays Interrupted. [Milestone 3 decision](./DEVELOPMENT_GUIDE.md#phase-4-milestone-3--local-windows-capture)
3. **Read the microphone preference.** The microphone stays off during setup. **Settings → General → Start sessions with microphone on** is an explicit opt-in and defaults to Off. Home offers manual mute and unmute for models with live audio input and names the audio recipient.
4. **Provider disclosure:** after source and modalities are known, show the full popup if the model lacks a saved acknowledgement. **Confirm & Start Session** records the model ID. **Cancel** releases the selected item and returns an initial session to `Idle` or a recovery attempt to `Interrupted`. An acknowledged model goes directly to `Connecting`.
5. **Connect:** once the model is acknowledged, show `Connecting…` with indeterminate progress and a visible **Cancel** action. During the authorized Debug integration, establish provider setup and start the explicitly selected local capture after Windows consent. Queue or transmit content only after both startup barriers pass. Cancel or the global shortcut closes partial work and releases resources. Initial cancellation returns to `Idle`. A cancelled resume returns to `Interrupted` with the existing History record and paused timer.
6. **Become Active:** only after the provider is ready and the selected capture source starts successfully, transition to `Active`, begin sending the approved live inputs, start or resume the count-up **active-time** timer, and show the floating status icon. If the saved microphone preference is on and the selected model and adapter support live audio input, attempt to open the microphone now. An explicit resume applies the same preference after it reaches `Active`. If access is denied or the device is unavailable, keep the screen and text session active, show the microphone as Off and offer Windows microphone settings. Never invent completion percentages or automatically retry. A failed initial capture start returns to `Idle`. A failed resume remains `Interrupted`.
7. **Guided responses:** show provider-generated text guidance in Home's **Session guidance** panel below the support-card row in the same scrollable Home section; do not navigate to a separate screen. The guidance SVG shows that scrolled Home position with Home still selected. The single **Stop Session** button and active-time counter remain in the upper Home hero as specified by the action-state sample; do not duplicate the stop control in the guidance panel. Responses are guidance only; they never trigger application actions. Keep the active response view transient in memory, do not write prompts/responses into History or operational logs, and restore the current active view when DeskMate is reopened from the tray.
8. **Stop:** **Stop Session** or the global shortcut stops media producers first, clears queued frames, closes the provider transport, releases OS capture/audio resources, stops the timer, hides the floating icon, and writes the final safe History metadata/events. Tray **Exit DeskMate** and X with **Close the application** do the same cleanup before process exit.

### Closing or minimizing during a session

- **Minimize** only minimizes the main window. It never stops a connection or sharing.
- With **Hide to tray** selected (default), X hides the main window only. While `Active`, provider connection, sharing, timer, guidance generation, tray status, and active-session icon continue. Reopening from the tray restores the same live session; it must not start a duplicate session. While `Connecting` or `Interrupted`, hide preserves that state and does not cancel or retry it.
- With **Close the application** selected, X stops/cancels the current session attempt, performs orderly cleanup, and exits DeskMate. Tray **Exit DeskMate** always stops/cancels work and exits, regardless of the preference. Do not silently stop a session when X is configured to Hide to tray.

### Interrupted and failed states

- **Initial picker cancelled / permission denied:** return to `Idle`, with no capture, provider content, timer, or session-history row. Provide a clear way to retry. In recovery, a cancelled/denied source picker returns to `Interrupted` and preserves the existing record. If Windows denies a microphone opt-in during Active, the previously authorized screen and text session continues with the microphone off.
- **Initial provider connection fails before Active:** close partial transport, release the selected item, show a safe error code and **Retry** / **Cancel**. A retry requires a new user action and preflight; no active timer or History session is created. During recovery, failure or cancellation returns to `Interrupted` with the existing record and paused timer intact.
- **Provider disconnect after Active:** immediately stop capture/audio producers, clear pending frames, close the transport, pause active-time, hide the overlay, and show `Interrupted` with **Retry & Resume** / **Stop Session**. Keep the logical session open; do not automatically reconnect or send buffered/stale content. Resume the active-time counter only when connection and capture are ready again.
- **Capture target closes or capture fails:** enter `Interrupted`, stop media/transport, clear pending frames, pause active-time, and hide the overlay. Offer **Choose Source** / **Stop Session**. For Capture a Window, Choose Source opens DeskMate’s guarded window picker; for Capture full Screen, retry the Main monitor automatically without a display selector. The user may switch capture mode in Capture before retrying. Cancelling source selection/access remains Interrupted. After the user chooses a new source and grants any required OS consent, reuse the model’s acknowledgement.
- A recoverable interruption does not silently terminate the logical session; the user can retry or explicitly stop it. An unexpected process crash is different: operating-system resources must be released, the next launch must start in `Idle`, and capture must never resume automatically.
- Create a History session record only after the flow reaches `Active`. Record UTC start/end, timezone, model, capture kind, cumulative time in `Active` (excluding interruption), and allowlisted lifecycle/error codes; never record prompts, responses, media, keys, or free-form provider exceptions. In the History view, present populated records as a clean full-width list by default and open the structured operational timeline inspector in a right-hand split pane only when a session row is selected (closing cleanly back to full width via `Close`, `Escape`, or re-clicking the active row).

The static UI references are `RESOURCES/UI/launch-session-states-refined-sample.svg`, `RESOURCES/UI/session-active-guidance-refined-sample.svg`, and `RESOURCES/UI/session-recovery-states-refined-sample.svg`. Windows Graphics Capture reports when a captured target closes. [Windows capture adapters](./ARCHITECTURE.md#session-and-media-flow)

## End of Guide
After setup, the user should be able to choose a supported model, start a session, choose a capture source, and receive guided instructions. Do not include a mode selector or imply that DeskMate performs actions for the user.

---

# 11) Standard App Expectations

DeskMate should include the common things users expect from a polished desktop app.

## Seamless usability baseline
Every screen and interaction should help users answer: **Where am I? What can I do here? What just happened? What should I do next?** Prefer familiar desktop conventions and predictable behavior over novelty.

## Navigation
- clear page titles
- visible active section
- simple menu structure
- obvious back / cancel / close behavior
- no confusing nesting
- keep primary navigation in a consistent location across screens
- use plain, action-oriented labels; avoid unexplained technical terms
- preserve entered values when navigating back from a form unless the user explicitly discards them
- provide a consistent route to Home and Settings; use About for approved product/support links. Do not add a separate Help tab or duplicate navigation unless the owner approves it.

## Interaction and feedback
- Every interactive control must look interactive and have clear normal, hover, pressed, focused, disabled, and (when relevant) selected states.
- Use one clear primary action per screen or dialog; keep secondary and destructive actions visually distinct.
- Confirm that an action succeeded, failed, or is still processing. Do not leave controls looking frozen or silently ignore input.
- Prevent accidental duplicate submissions while an operation is in progress; show progress and allow cancellation when safe.
- Use confirmation for destructive or disruptive actions, explain the consequence, and offer a safe cancel path.
- Prefer undo or recovery for reversible changes. Do not ask for confirmation on harmless navigation.
- Make dialogs keyboard-operable, keep focus inside a modal while it is open, and return focus to the control that opened it when it closes.
- Keep terminology, button labels, icons, and shortcuts consistent throughout the app.

## Forms and setup
- Label every input persistently; do not rely on placeholder text as the only label.
- Explain why sensitive information is requested and how it is stored before requesting an API key or permission.
- Validate input at the appropriate time and show errors next to the relevant field in plain language, with a recovery action.
- Preserve non-sensitive input after validation or connection errors. Never echo secrets in error messages.
- Show setup progress and indicate which steps are complete, optional, or still required.
- The installer API-key step is optional. **Skip & Continue** with an empty field proceeds without a credential; a non-empty field must pass the selected provider's reviewed validation before secure storage. Users may view, add, replace, or remove keys later from Settings → **Set up API key** without exposing raw key text or disturbing other providers' credentials; removing a key clears only DeskMate's local reference and reminds the user to revoke the key with the provider. Users may decline optional operating-system permissions, with the feature remaining unavailable until granted.

## First-run setup
- The installer's six steps are Welcome, T&C, Install location, API key, Permissions, and Finish; see Section 10 and the draft in `TERMS.md`.
- The mandatory T&C step shows the current long-scrollable Terms document. **I Accept** records the user's agreement and 18+ confirmation before app files are installed, provider-key validation occurs, or OS permissions are requested. **Decline** exits setup.
- API-key entry is optional during installation. A non-empty key is validated against a selected, reviewed provider before storage; leaving the field blank skips credential setup and continues. No session may start without a valid credential for its selected provider. Settings → **Set up API key** opens the multi-provider key manager popup, whose Add/Edit workflow reuses the installer provider selector and masked key form while preserving unrelated providers and invalidating that provider's disclosure receipts on replace or removal.
- Terms acceptance only unlocks setup; content-bearing session requests require an explicit start, source choice, a model acknowledgement, and any required OS consent.
- Finish closes the installer and launches the installed application to Home for the first time.
- There is no separate post-install onboarding guide in the initial version. Theme, model, capture, and shortcut preferences are managed in the application UI after launch.
- Do not add an unapproved Help navigation destination or imply a guide can be reopened from Help/Settings.

## Keyboard, accessibility, and display
- Support keyboard navigation through all essential screens and controls, with a visible focus indicator and logical tab order.
- In the main window, support navigation history with mouse XButton1/XButton2 for Back/Forward, Alt + Left/Right and BrowserBack/BrowserForward, Ctrl + Tab / Ctrl + Shift + Tab to cycle Home → Model → Capture → History → Settings → About, and Ctrl + 1–6 to jump to those tabs. Suppress these keyboard shortcuts while a TextBox is focused or the Settings shortcut recorder is capturing; suppress mouse Back/Forward while a modal is open or shortcut recording is active.
- The Home **Keyboard shortcut** card opens Settings, scrolls to the Keyboard shortcut card, and focuses its **Edit** button. This remains a local mock interaction; it does not register a global shortcut.
- Ensure essential actions have discoverable shortcuts where appropriate, and show shortcuts beside their command in menus or help.
- Do not communicate status by color alone; combine color with text, shape, or an icon and label.
- Use readable text sizing, adequate contrast, scalable layouts, and practical click/touch targets.
- Respect system text scaling and reduced-motion preferences where supported by the chosen framework.
- Provide accessible names for icon-only controls; use tooltips for additional help, not as the only label for essential actions.
- Keep animations subtle and non-blocking; never make motion necessary to understand state or complete a task.

## Reliability and recovery
- Keep user settings persistent and make save status clear when changes are not saved immediately.
- Preserve the last safe state after recoverable failures; explain how to retry or change settings.
- On app restart, restore preferences and safe navigation context, but never silently resume screen/audio capture.
- Distinguish recoverable warnings from blocking errors. Explain the issue and give a specific next step.
- Avoid dead ends: every error, empty state, and permission-denied screen should offer a relevant next action or a route to Help/Settings.
- Do not show fake progress or success. UI-only phases must clearly use mock data and must not imply that a real connection or capture is active.

## Consistent actions
- primary button = main action
- secondary button = cancel / back
- destructive action = exit / reset / delete

## Visible app state
The user should always know if the app is:
- active
- interrupted (no media is being sent; the user can retry or stop)
- loading
- disconnected
- waiting for input
- sharing a window

### Active-session overlay
- During the `Active` session state, show the supplied DeskMate mark (`RESOURCES/new-deskmate-app-icon-black-svg.svg` on the default **White** tile surface, or `RESOURCES/new-deskmate-app-icon-white-svg.svg` on the **Black** tile surface) as a small, static, topmost indicator over a foreground app only when it can be displayed without bypassing that app's protections. Banking, exam, secure-desktop, protected-content, and other incompatible surfaces must be respected: never force, inject into, or otherwise bypass a host application's overlay restriction. Microsoft's documented topmost behavior is relative to non-topmost windows, so do not promise that the icon can appear above every app. Treat compatibility detection as best-effort until verified on supported Windows builds. Its default position is near the top-right, below the target app's caption-control region. The user can drag it anywhere within the active display's usable area; clamp its bounds so the full scaled icon remains on-screen and outside the OS taskbar. The compatible-app sample is `RESOURCES/UI/session-status-overlay-refined-sample.svg`; the unavailable fallback is `RESOURCES/UI/session-overlay-unavailable-state-refined-sample.svg`.
- If DeskMate cannot display or verify the floating icon above the current app, do not claim it is visible and do not retry by bypassing the app. Show a non-modal notice inside DeskMate: **Overlay unavailable in this app** — “DeskMate can't show its floating icon above this app, so it won't force the overlay. Your session is still active. Check DeskMate or the system tray for status.” Do not steal focus or show a popup over the protected app. If DeskMate is hidden to tray, keep session status available there and show the notice when the user opens DeskMate. This is a specific in-app status notice, not a general toast-notification feature.
- Show the overlay only after capture and provider connection are active; remove it immediately on interruption, stop, disconnect, failure, or exit so the icon never claims sharing is active when it is not. The normal DeskMate window and tray status remain the accessible status alternatives.
- The overlay has no buttons and is shown unowned (`ShowActivated=False`), never activating or focusing DeskMate on show, click, or drag. Its small icon window accepts pointer input only on the icon so the user can drag it; the rest of the display remains interactive. The icon's footprint is the only region that can cover underlying content, and the user can move it out of the way. Save its position relative to the active display for later sessions and clamp it cleanly against the current screen's working area using the active scaled dimensions.
- Give **Session icon** its own dedicated Settings card/slot, separate from Appearance, summarizing the live opacity, size, and color preferences (`Opacity 100% · Size 100% · White`) and opening a dedicated modal customization popup containing:
  - **Opacity** (`10%–100%`, default `100%`, never below `10%` with a visible 10% floor stop)
  - **Size** (`75%–150%`, default `100%`, scaling the tile and proportional mark/radius/status-dot cleanly from `42×42` to `84×84` around a `56×56` base)
  - **Icon color** (`White` selected by default with `#FAFBFD` surface + black mark + green dot, or `Black` with `#1B1E24` surface + white mark + green dot).
  While the user adjusts Opacity, Size, or Icon color with no active session, temporarily display the non-activating floating desktop overlay preview at the saved/default top-right position at the live appearance (without stealing focus or starting a session or capture), pausing auto-hide while the user drags the preview or a control and closing it shortly after adjustment settles or immediately when the popup closes. During an active session, update the existing live overlay continuously without spawning a second overlay window. Version 1 uses a static mark; later animation ideas are out of scope for the initial version.
- `SessionOverlayWindow` applies `WDA_EXCLUDEFROMCAPTURE` (`0x11`) with `GetWindowDisplayAffinity` read-back verification on open, holds its root visual hidden until exclusion and architecture policy (`OverlayCaptureExclusionPolicy`) pass (keeping top-level `Window.Opacity` intact and promoting topmost via `SWP_NOACTIVATE | SWP_SHOWWINDOW`), and closes fail-closed if unverified. Live Windows 11 x64 WGC frame verification passed for both `CreateForMonitor` and `CreateForWindow`, re-enabling the active overlay on Windows x64 while keeping Windows ARM64 fail-closed pending ARM64 hardware verification (with Settings preview kept closed when no active capture overlay is permitted). Home and the configured shortcut provide Stop Session.

## Strong settings
Settings should expose the essentials clearly:
- theme
- a default model selected from the current developer-maintained provider/model catalog shown in the Model section
- a default capture source: **Capture a Window**; the Capture section (two equal cards with vector schematics comparing `1.5px`-framed `"One window"` sharing against `1.5px`-framed automatic `"Main display"` primary-monitor capture over two balanced panes, live `"Capture is off"` / `"Capture active"` status pill, and tonal `"✓ Default"` vs. outlined `"Set as default"` hierarchy) and Settings selector stay synchronized. **Capture full Screen** automatically targets only the Windows Main monitor (primary display), including on multi-monitor systems, with no monitor-selection UI.
- Extended Thinking level: **Low** by default; offer Low/Medium/High in the model-selection dialog only for Extended Thinking, with a higher-token-use warning in that dialog
- **Session icon:** dedicated Settings → **Session icon** card summarizing **Opacity 100% · Size 100% · White** and opening a dedicated popup for **Opacity** (`10%–100%`, default `100%`), **Size** (`75%–150%`, default `100%` at `56×56` base), and **Icon color** (`White` default light surface with black mark, or `Black` dark surface with white mark). Adjusting settings shows a temporary non-activating floating preview when idle (closing after settlement or popup close) and updates the live active overlay continuously without spawning a duplicate window; dragging stays within the active display's usable work area and never activates DeskMate.
- API key
- hotkey
- privacy options
- **Developer:** **Allow local unsigned model packs** (`AllowUnsignedLocalPacks`, **off by default**), governing only manually staged unsigned `.dll` packs in `%LocalAppData%\DeskMate\providers\` (never relaxing remote registry downloads) with plain-language permission risk guidance and live **Model**/`Local · Unverified` badge synchronization.

## Error handling
The app must handle:
- invalid API key
- no internet
- permission denied
- microphone unavailable
- capture failed
- model connection failed

## Empty states
The app must show clear empty states for:
- no sessions yet
- no history yet
- no capture source selected
- no model selected
- no logs yet

## Loading states
The app must show progress for:
- connecting
- loading settings
- starting assistant
- saving changes
- checking permissions

## Help and discovery
- contextual tooltips and short explanations where needed
- shortcut hints beside their commands
- no separate Help tab/page in the initial navigation; About contains approved product/support links

## Safe close behavior
The Settings **Close button behavior** preference offers exactly two options and defaults to **Hide to tray**.
- **Hide to tray (default):** clicking the window's X hides the main UI but keeps the process, global shortcut, and any `Connecting`, `Active`, or `Interrupted` session state running in the notification area. During Active, screen/audio transmission, elapsed active-time, guidance generation, and the floating status icon continue. The tray icon is available through the taskbar hidden-icons caret (`^`) and offers **Open DeskMate**, **Settings**, and **Exit DeskMate**.
- **Close the application:** when selected, clicking X cancels/ends the current session and fully exits DeskMate after orderly cleanup.
- **Exit DeskMate** from the tray always cancels/ends the current session and fully exits, regardless of the preference. **Minimize** only minimizes to the taskbar and never ends a session. Hiding the window must not be represented as an app exit.

## Persistent preferences
The app should remember:
- theme
- last model
- hotkey
- default capture source
- **Start sessions with microphone on** (`DefaultMicrophoneOn`, Off by default and for older settings files). The preference applies at activation. Muting or unmuting in Home affects the current connection.
- last session state
- capture preference

---

# 12) Privacy and Safety Rules
Privacy is a core product rule.

## Mandatory privacy behavior
- clearly show when capture is active
- never hide capture/sharing state
- show the overlay as local status only after native testing verifies its exclusion from frames in both capture modes
- interrupt immediately if the selected window closes or the OS capture stream becomes invalid; losing foreground focus alone is not treated as session termination
- only capture the selected source
- open the microphone only during an active live session after explicit opt-in in Settings or Home. Release it on source loss, disconnect, stop, and exit.
- never silently capture other apps
- keep settings and credentials secure
- send selected screen/audio/prompt content only to the provider the user chose, and only after explicit session start, source selection, and consent
- never claim that DeskMate keeps provider-bound content local; explain the destination provider and link to its current terms/data-use notice
- require the setup **I Accept** action to confirm 18+ and agree to the current DeskMate Terms before installing or using DeskMate; declining stops setup and exits. The Terms include the local-data and provider-sharing explanation; acceptance is not permission to capture or transmit content
- in the initial version, collect no analytics, telemetry, crash uploads, or session content for DeskMate maintainers; keep settings and limited session metadata local, and disclose provider/OS data handling separately
- show the provider disclosure popup on the model’s first start. Identify the recipient, selected inputs, tier and region, current policy, and billing. Store the model ID locally after explicit confirmation.
- reuse model acknowledgements on later explicit starts, regardless of capture source or restart. Clear the affected provider’s model acknowledgements when the user replaces or removes its API key.
- keep a provider-specific policy record current. If the tier cannot be verified through the provider API, ask the user to confirm their tier/terms or show the conservative disclosure; do not silently assume Paid Services
- state in DeskMate's Terms that some providers, including some free or trial plans, may use submitted content and responses to train models or improve services. Practices vary; do not claim that every provider/free plan does this or that no provider does it. Link to each provider's current terms and show the applicable provider-specific details before sharing.
- do not treat Terms acceptance as consent to capture or transmit content. No screen/audio/prompt content is sent during setup or key validation; a later session requires source choice, an acknowledged model, explicit start, and any required OS consent.

For Gemini unpaid/free usage, the current official terms (effective March 23, 2026; checked 2026-12-03) state submitted content and generated responses may be used to provide, improve, and develop Google products and machine-learning technologies; human reviewers may read, annotate, and process content, and Google says not to submit sensitive, confidential, or personal information to unpaid services. The UI must communicate this before sending screen/audio content, link to the [current Gemini API Additional Terms](https://ai.google.dev/gemini-api/terms), and avoid reducing the rule to an unsupported claim that content is used only to “train models.” For Paid Services, Google says prompts/responses are not used to improve products, but are logged for a limited period for safety/security and legal/regulatory needs; in the EEA, Switzerland, and UK, these paid-service data terms apply even to free-of-charge service and API clients must use Paid Services. Do not claim content is never retained or processed; verify the user's tier and region or present conservative disclosure. Current terms also say Gemini API/AI Studio are for professional/business purposes and not consumer use; therefore 18+ confirmation alone is not sufficient and Gemini must not be enabled for public release until eligibility for DeskMate's actual BYOK client and intended use is confirmed. Re-check terms at implementation and release because they can change. For every other provider, implement an equivalent provider-specific disclosure based on its current official terms.

## User trust rules
- clear active/interrupted state
- clear permissions flow
- no hidden background capture
- no confusing or misleading status

---

# 13) Cross-Platform Strategy

## Main development rule
Build DeskMate once in a way that makes Linux support easier later. The Windows MVP is the first platform release, not a Windows-only architecture.

## What must be platform-independent
These should be shared across Windows and Ubuntu:
- UI screens
- onboarding flow
- settings logic
- theme system
- model selection
- session state
- logs/history
- API key handling rules
- app behavior language and labels

## What should be isolated behind adapters
These should be separated into OS-specific layers:
- tray behavior
- global hotkeys
- window capture
- microphone and speaker access
- secure credential storage
- packaging / installer behavior

## Cross-platform rule for code
Do not mix OS-specific code with core app logic.  
Use wrappers/adapters so future Ubuntu support can be added without rewriting the whole app.
All shared screens must run on the chosen cross-platform UI framework. Any Windows-specific dependency must be isolated, replaceable, and recorded in `ARCHITECTURE.md`.

---

# 14) Suggested Architecture

## High-level structure
- **UI / presentation** → shared Avalonia shell, pages, controls, accessibility, and view state.
- **Application workflows** → setup, session orchestration, preferences, credential validation, and History use cases.
- **Domain** → provider-neutral product rules, session/model references, capability values, and settings constraints.
- **Ports/contracts** → interfaces owned by shared workflows for providers, persistence, credentials, capture, audio, hotkeys, and tray.
- **Provider adapters/catalog** → reviewed provider protocol implementations plus developer-maintained provider/model metadata.
- **Platform adapters** → Windows first; Ubuntu implementations later, behind the same shared contracts where behavior matches.
- **Storage adapters** → non-secret local preferences and operational History, with versioned schema migrations; credentials stay in the OS vault.
- **Bootstrap/composition root** → process startup, single-instance coordination, and construction/wiring of concrete modules.
- **Assets and diagnostics** → only reviewed runtime assets and allowlisted, redacted operational events; never create a general-purpose secret/content log.
- **Owner-approved logical projects** → `DeskMate.Domain`, `DeskMate.Application`, `DeskMate.Providers`, `DeskMate.Storage`, `DeskMate.Platform.Windows`, `DeskMate.Platform.Linux`, and `DeskMate.App`.

These logical boundaries are owner-approved. The Phase 1 physical scaffold currently contains `DeskMate.App`, `DeskMate.Domain`, `DeskMate.Application`, and `tests/DeskMate.UnitTests`; provider, storage, and platform adapter projects remain planned. See `ARCHITECTURE.md` for the current source layout and dependency direction.

## Architecture principle
Keep DeskMate as a modular monolith for the MVP. Dependencies point inward: UI and concrete adapters implement/use application-owned contracts; the domain does not import UI frameworks, provider packages, storage engines, or OS APIs; only the composition root selects implementations. Provider plug-ins implement the versioned `DeskMate.Contracts` API. The [DeskMate Registry](https://github.com/niyaazshaikhh/deskmate-registry) distributes reviewed adapters as signed Tier 2 packs. The live host verifies remote packs before installation and permits unsigned local packs only through opt-in Developer Mode.

Provider/model selection, model capabilities, supported operations, account/tier caveats, and disclosure links are catalog-driven. Provider-specific wire formats, authentication, errors, policy interpretation, and limits remain inside reviewed adapters. Declarative catalog metadata comes from the registry. An installed model requires a compatible adapter. Keep capability negotiation explicit so unsupported features are hidden or clearly unavailable rather than guessed.

Scale by adding a reviewed provider plug-in behind the stable provider contract, platform modules behind platform contracts, migrations for persistent data changes, and targeted verification for each module. Consider splitting a process only when a measured reliability, security, deployment, or independent-release need justifies the added operational burden. Compliance is a documented control and review process, never a blanket guarantee made by architecture.

---

# 15) Required project documentation
Keep these eight project Markdown files at the repository root from day one. During Phase 0, inspect them and create concise starter versions for any that are missing. Keep them current through development:

| File | Purpose and maintenance rule |
|---|---|
| `README.md` | Product overview, supported platform, setup/run instructions, current capabilities, and links to the other project documents. Keep onboarding instructions accurate. |
| `ROADMAP.md` | Phases, milestones, and what is planned, active, complete, or deferred. Preserve the UI-first sequence and UI-lock gate. |
| `CHANGELOG.md` | User-visible changes grouped by version or development milestone. Record meaningful additions, changes, and fixes. |
| `CONTRIBUTING.md` | Development setup, code conventions, branch/change expectations, and how contributors should verify their work. |
| `DESIGN.md` | DeskMate design tokens, visual-reference scope, typography, colors, icon rules, components, screen map, and UI decisions. Keep it aligned with the approved UI. |
| `ARCHITECTURE.md` | App structure, core boundaries, provider/model adapter design, platform adapters, data flow, and important technical decisions. |
| `API.md` | Internal API/service contracts and, when implemented, provider integration details. Keep provider-specific behavior distinct from app-level interfaces. |
| `TODO.md` | Small actionable tasks and known follow-ups. Keep it current; completed work belongs in the changelog or roadmap status, not as stale unchecked items. |

### Companion agent/progress documents
- `AGENTS.md` contains repository-level coding-agent instructions. Read it alongside this context and preserve any applicable repository-specific instructions. It must not silently override the product requirements, privacy rules, or UI-lock gate here; surface conflicts for resolution.
- `PROJECT_MAP.md` is the navigational index of repository files, resources, and reference locations; it does not supersede this canonical product context.
- `DEVELOPMENT_GUIDE.md` contains phase-by-phase agent instructions, links to relevant context sections, current progress status, open decisions, and the edit/progress log. Keep it updated as each phase advances.

Documentation rules:
- Treat this context file as product direction and phase rules; use the files above for maintained project documentation rather than letting this file become a running status log.
- During Phase 0, inspect the eight root project documents and create starter versions only where missing. Do not overwrite useful existing content. Also inspect `AGENTS.md` and other repo-specific instruction files if present.
- Update the relevant documents in the same phase as code changes. Keep roadmap status, TODO items, architecture, API contracts, and design decisions consistent with the implementation.
- During UI-only phases, document mock behavior as mock behavior. Do not describe planned integrations as implemented.
- Avoid duplicating large sections across files; link to the canonical document where appropriate.
- Treat `DeskMate_Context.md` as the canonical product requirements; `DEVELOPMENT_GUIDE.md` tracks how the agent follows those requirements and where development currently stands.

### Phase-specific supporting documents
- Use `COPY.md` as the UI copy deck once static screens are being specified. Keep user-facing copy, guide text, model descriptions, errors, empty states, tooltips, privacy explanations, and key-help text in one reviewable place.
- Keep design tokens, screen/navigation map, window-size proposal, component guidance, and accessibility review checklist in `DESIGN.md`.
- Keep state transitions, settings/data model, threat model, platform adapter contracts, and technical decisions in `ARCHITECTURE.md` or a clearly linked supporting document.
- Prepare user/legal/release artifacts such as a privacy policy, terms, QA plan, signing/update plan, license/third-party notices, user guide, FAQ, and troubleshooting guide before their relevant release gate. Do not invent legal text or claim a licensing review is complete.
- During Phase 0, record the resource inventory and summaries of the screen map, navigation, component system, and design tokens in `DESIGN.md`. Review official provider docs for each selected adapter before its implementation; Gemini docs apply only if Gemini is selected. Review platform/Ubuntu/Avalonia/XDG docs during early architecture review and before Phases 7–8.
- At every phase boundary, provide a concise report with phase goal, files changed, visible outcome, and blockers. Phase 3 must provide a UI-lock completion report including unresolved design decisions; functional work remains gated on explicit user approval.
- Throughout Windows implementation, maintain a portability checklist and record Windows-specific dependencies/APIs and their isolation/Linux equivalents in `ARCHITECTURE.md`.
- Before Linux implementation begins, record the Ubuntu Wayland/X11 test matrix, `.deb` toolchain, and GNOME 46 shortcut approach in `ARCHITECTURE.md`.
- Before publishing any build, complete and record Avalonia/.NET runtime, Inter, icon, dependency, model-weight, installer/update, and provider-terms licensing/redistribution review, including required notices and an SBOM.

---

# 16) Recommended Tech Direction
## Owner-locked production stack (2026-11-30)

The following production stack and logical architecture are approved by the owner. This locks the technology direction; it does not claim that code exists, packages are installed, or platform compatibility has been proven.

- **Language and runtime:** C# on **.NET 10 LTS**.
- **Shared UI:** **Avalonia 12.2 core only**, using its MIT-licensed core and controls. Do not use paid Avalonia controls or tooling as application dependencies.
- **Architecture:** a modular monolith with ports-and-adapters boundaries across `DeskMate.Domain`, `DeskMate.Application`, `DeskMate.Providers`, `DeskMate.Storage`, `DeskMate.Platform.Windows`, `DeskMate.Platform.Linux`, and `DeskMate.App`.
- **Provider networking:** built-in .NET `HttpClient` and `ClientWebSocket` behind reviewed BYOK provider adapters; no unreviewed third-party AI SDKs.
- **Local data:** SQLite through `Microsoft.Data.Sqlite` for non-secret settings, consent/provider-disclosure receipts, and operational History metadata retained for 90 days. API keys and other secrets never enter SQLite.
- **Credential storage:** Windows Credential Manager on Windows and Secret Service on Linux, behind the credential-store boundary.
- **Windows native interop:** WinRT/Win32 APIs for `Windows.Graphics.Capture`, `RegisterHotKey`, audio devices, and the non-activating topmost session overlay. Keep calls inside `DeskMate.Platform.Windows`, using `CsWin32`/`CsWinRT` source-generation tooling where applicable.
- **UI assets:** bundled Inter TTF font files under SIL OFL-1.1 and static Lucide SVG icons under ISC, with their notices retained. Audit the exact shipped files and third-party notices before redistribution.
- **License policy:** DeskMate-authored code remains Apache-2.0. The .NET runtime and every package, native payload, font, icon, provider, and installer retain their own terms and require release review.

### Phase 0 closeout and Phase 1 authorization (2026-11-30)

- The owner locked Windows 11 build `26100+` (24H2 technical floor) across x86_64 and ARM64 and all editions, with an actively serviced Microsoft Windows release/edition required.
- Windows x64 template Release build and framework-dependent publish passed; `win-arm64` cross-publish succeeded. ARM64 cross-publish is not native ARM64 device validation.
- On the Windows x64 development host, .NET SDK `10.0.404` + Avalonia `12.2.0` verified `RegisterHotKey` (`True`), the `WS_EX_NOACTIVATE` binding, and `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` (`True`), summarized as `Hotkey:True | Affinity:True`. This does not prove overlay exclusion for every capture path or provide a security guarantee.
- The owner approved Avalonia `12.2.0` (`Avalonia`, `Avalonia.Desktop`, and `Avalonia.Themes.Fluent2`) and Debug-only `AvaloniaUI.DiagnosticsSupport` `2.2.3`, each MIT-licensed. `global.json`, `Directory.Build.props`, `Directory.Packages.props`, the solution, and four foundation projects are now present; package lock files are generated on restore.
- Phase 1 is authorized for the UI shell only. No provider, storage, capture, audio, hotkey, tray, credential, or other native integration is authorized before the UI-lock gate.
- Validate Ubuntu 24.04 LTS+ x86_64/ARM64 and Wayland/X11 paths before claiming Linux support. Flutter remains a contingency only if required native Windows or Ubuntu/Wayland validation fails; do not build parallel UI implementations.

### Contingency framework

Flutter is retained only as a documented contingency if the locked stack fails required native Windows x86_64/ARM64 or Ubuntu/Wayland validation. Reconsideration requires recording the failing acceptance evidence and an owner decision before any framework switch; do not build a parallel UI. Flutter has a BSD-3-Clause framework license, but its engine, packages, Linux GTK dependencies, and tray integration still need their own review. [Flutter license and engine components](https://github.com/flutter/website/blob/main/sites/docs/src/content/resources/faq.md), [Flutter platforms](https://docs.flutter.dev/reference/supported-platforms), [Flutter Linux distribution](https://docs.flutter.dev/platform-integration/linux/building), [Avalonia platform matrix](https://docs.avaloniaui.net/docs/supported-platforms), [Avalonia TrayIcon](https://docs.avaloniaui.net/controls/navigation/trayicon/)

## Ongoing license compliance policy

- No software distribution can promise “no license obligations” or guarantee no future legal issue. Upstream licenses, runtime terms, package contents, trademarks, fonts, provider policies, and redistribution conditions can change. The practical goal is a reviewed and reproducible release with no known uncleared component.
- Before adding any package, record its exact name/version, direct/transitive status, SPDX license, source, notices, maintenance state, native binaries, target architectures, and whether it is shipped. Reject any unclear, noncommercial, or incompatible term pending review.
- Before every public build, generate an SBOM and third-party notice bundle from the exact release artifacts, scan bundled files/assets/fonts, verify licenses and copyright notices, and retain the review evidence by version and architecture. Re-check licenses on upgrades.
- The .NET Windows runtime includes Microsoft license terms and third-party notices; distribute them with the Windows application as required. Avalonia IDE tooling and optional controls may have separate terms; they are not required by the owner-locked runtime stack.
- Keep provider API/model terms separate from the software license. Users supply their own keys and pay providers directly, but DeskMate must still check whether each provider permits the product's distribution and client-side BYOK use, and must accurately disclose data handling.
- Get qualified legal review before public release for the final licenses/notices, provider eligibility and disclosures, trademarks, installer/update model, and any future paid/proprietary feature. Documentation and automated scanners reduce risk but are not a legal determination.

Keep UI, core logic, provider integrations, and platform services modular. Do not select an alternative framework or introduce a second UI implementation without documenting a concrete requirement and the migration cost in `ARCHITECTURE.md`.

Existing runtime support can include:
- screen capture library
- audio input/output handling
- global hotkeys
- image handling
- live model connection

## Security support
Use secure local storage or keyring for sensitive values where needed.

---

# 17) MVP Feature Scope

### Priority order
1. **P0 — usable shell and safe first run:** branded app shell, six-page navigation, theme switching, responsive window, required-key installer setup, and clear empty/loading/error states.
2. **P1 — essential guided assistant setup and use:** provider-neutral API-key setup, developer-maintained provider/model catalog, guided explanations only (no action execution), session controls, and the `Ctrl + Alt + G` sharing flow using Capture a Window or Capture full Screen.
3. **P1 — desktop usability and privacy:** hotkey settings, visible capture/session status, privacy guard, safe close behavior, and tray controls.
4. **P2 — finish and reliability:** settings persistence, logs/history, installer finish actions, Windows packaging and stabilization.
5. **Later — Linux:** Ubuntu platform adapters and `.deb` packaging after the Windows MVP is stable.

## MVP must include
- app shell
- six-step installer wizard with a mandatory scrollable T&C acceptance gate and 18+ confirmation before installation
- theme support
- model selector
- API key setup
- hotkey setup
- capture selector
- tray menu
- settings screen
- privacy guard
- session controller
- guided assistance that explains steps without operating other applications or taking actions
- 90-day History retention with no user delete or export controls
- manual, user-initiated update checks and updates
- loading / empty / error states

## MVP should NOT try to do everything
The owner-locked stack and module boundaries in [Section 16](#16-recommended-tech-direction) are the implementation target for this feature scope. Phase 0 is closed and Phase 1 UI-shell scaffolding is authorized. The UI-lock gate still precedes provider/device integrations.

Do not start with:
- unverified third-party downloads or runtime plug-ins bypassing cryptographic SHA-256 + ECDSA signature checks (remote downloads are always verified against pinned maintainer keys; local unsigned `.dll` packs stay blocked unless the user explicitly enables Settings → **Developer** → **Allow local unsigned model packs**)
- extra integrations
- many model types
- deep customization
- Linux packaging work before Windows MVP is stable

### Future personalization and memory — post-MVP idea only
An optional personalization feature may later let users set a preferred response language (`Auto` or a supported language), tone (`Auto`, Friendly, Professional, or Casual), an optional display name or anonymous/no-name greeting, and free-text work/purpose context. The purpose is to make guided responses feel more relevant to the user's preferences and profession. This is not MVP scope and does not authorize implementation before a separately approved phase.

Advanced conversation memory is a distinct, opt-in future capability. Users must be able to inspect, edit, disable, and delete saved memory. Do not save full transcripts, screen captures, or audio by default. Its extraction, retention, deletion, and migration rules must be decided before implementation; it must remain separate from the MVP's 90-day session History.

Profile and memory data should remain in user-scoped local storage and must not be synced to DeskMate maintainers or exposed to unrelated apps or telemetry. If profile/memory context is included in a request to a cloud model, the selected provider receives that context and handles it under its own terms; disclose this clearly and require the applicable user consent. A verified on-device model should process this context locally. Do not promise protection from malware or a compromised process running as the same user. User-provided context and retrieved memories are untrusted data and must never override DeskMate safety instructions, provider policy, consent, or the guided-only/no-action product boundary.

## Decisions to resolve when the relevant phase reaches them
The owner-confirmed initial-version requirements are: Windows x86_64 and ARM64 only; adults 18+; provider-neutral BYOK for supported catalog entries (not arbitrary unimplemented APIs); the three-lane open-source model trust policy (ECDSA-signed verified community registry packs required for remote downloads, Tier 1 JSON manifests validated safely by default, and opt-in `AllowUnsignedLocalPacks` strictly scoped to local `%LocalAppData%\DeskMate\providers\` with `Local · Unverified` badging); Debug and Release ship with an empty default catalog until providers are installed and Release omits preview chrome; real Windows system tray (`TrayIcon`) wired to **Hide to tray**, per-user single-instance activation, and background global-shortcut session flow; vision-capable model support with guided-only assistance and no action-taking; the user pays providers directly; maintained core free to use with voluntary donations as the initial funding plan; Apache-2.0 for DeskMate-authored project material; Capture a Window default and one capture target at a time; Capture full Screen automatically targets only the Windows Main/primary monitor, with no monitor chooser or secondary-display fallback; 90-day History without delete/export controls; Low default reasoning where supported, with an in-dialog usage warning; the global shortcut defaults to `Ctrl + Alt + G`, records one additional key, and immediately replaces the old DeskMate binding after a valid conflict-free recording; no start-on-login, app-generated notifications, analytics, telemetry, crash uploads, or session-content collection for DeskMate maintainers in the MVP; manual updates; placeholder About links; and the owner-locked UI foundation of the existing color palette, Inter typography, 16:9 app window, text-only DeskMate title at left, Minimize/Close at right, and Hide to tray as the default X behavior. Apply these decisions instead of stale examples elsewhere.

### Open-source and funding direction
- The official DeskMate core remains free to use/download under Apache-2.0; donations/support are the planned initial funding mechanism. This is the project maintainers' release policy. Apache-2.0 does not prevent others from charging for their forks or services.
- Users connect their own provider accounts/keys; DeskMate does not sell or resell provider tokens, API calls, or hosted model access in the MVP. Each provider/model must be implemented, vetted, and accompanied by accurate terms, age/region, pricing, and data-use disclosures.
- Future proprietary features or commercial services are possible only as an explicitly reviewed offering. Prefer optional, separable modules/services that do not make the open-source core unusable. Do not relicense or close community contributions without the contributor rights required for that specific plan.
- An acquisition or sale of the DeskMate business/project can transfer the owner's rights, but cannot revoke rights already granted under Apache-2.0 or transfer exclusive control of contributions the owner does not own. Do not promise an exclusive IP sale without a rights audit.
- The application is strictly for adults 18+. Before provider use, disclose when screen/audio/text leaves the device and which provider receives it. For Gemini unpaid/free usage, explain the current product-improvement and possible human-review terms and warn against submitting sensitive, confidential, or personal information; link the current official terms. Apply each other provider's own terms in the same way.

The following items remain open and should be resolved only when their phase needs them:
1. Native ARM64 device validation and the per-architecture dependency/integration matrix before Windows release; the owner-locked technical floor is Windows 11 build 26100+ subject to active servicing.
2. The user's in-session prompt input method (text, voice, or model capability-dependent combination); Home's Session guidance panel is the output surface, within the confirmed guided-only/no-action boundary.
3. Exact minimum/maximum runtime window dimensions, framework-specific implementation of the locked in-client header/chrome, icon library/runtime dependency, and coding-standard/tooling proposal.
4. Windows installer tool and final update-check implementation. Use per-user installation at `%LocalAppData%\Programs\DeskMate` by default, allow a destination change, and keep updates user-initiated/manual.
5. Replace placeholder URLs with owner-provided website, social, coffee-support, and update destinations before any public release.
6. Public-release checklist: privacy and provider data-use disclosures, provider terms/age/region eligibility, branding clearance, Avalonia/.NET runtime and Inter/icon/dependency/installer notices, release SBOM, signing/update plan, and age-confirmation flow.
7. Linux session/package details remain deferred to the Linux phase; keep its previously documented x86_64 and ARM64/AArch64 target plan.

Do not block current-phase work on decisions that belong to later phases. Record evidence and distinguish confirmed requirements from implementation proposals.

---

# 18) Phase-wise Development Plan

## Phase 1 — UI foundation
Build only the visual shell:
- app window
- layout structure
- theme system
- font and icon rules
- spacing and radius system
- reusable components
- navigation skeleton

## Phase 2 — Static screens
Create the full UI as static screens:
- Home dashboard/session
- Model catalog/selection
- Capture source selection
- History empty and populated states
- Settings and About
- installer screens as a separate six-step flow, including the scrollable T&C page, I Accept/Decline actions, and a real exit state
- shortcut, Extended Thinking, session, and privacy/disclosure states as focused samples where specified

## Phase 3 — UI states
Add interaction states:
- loading
- empty
- error
- success
- interrupted
- disconnected
- capture-lost
- no-source-selected

## Phase 4 — Installer and first-run experience
Milestone 4 authorized private, professional Gemini Live testing with an eligible account and non-sensitive content. Both host builds now use the registry distribution model. Provider-specific clearance continues to govern public use and installer key validation. [Modular host cutover](./DEVELOPMENT_GUIDE.md#modular-host-cutover)

After UI lock, implement the six-step installer and Finish-to-first-launch handoff. The long-scrollable T&C step must precede file installation, provider-key validation, and permission requests; **I Accept** records the accepted Terms revision and 18+ confirmation, while **Decline** exits without those side effects. Store no date of birth. API-key setup is optional: **Skip & Continue** with an empty field launches Home without a credential; a populated field and the Settings → **Set up API key** manager dialog share the same reviewed provider-validation adapter and OS credential store (with per-provider list, add, edit/replace, and local removal). A missing credential blocks session preflight before source selection and routes to API setup. Public builds require separate clearance for content-bearing sessions and provider key validation. Add permission explanations, shortcut/privacy copy, install location handling, and failure/retry states. Do not add a skippable post-install guide or a Help tab. Choose installer tooling before packaging.

## Phase 5 — Core functional wiring
After UI is approved and the Phase 4 installer/key-validation handoff is settled, integrate one subsystem at a time:
- session-capable provider adapters, capability negotiation, and model use for providers cleared for the intended product use
- session control and capture selection
- global hotkeys and tray behavior
- local settings, History, and redacted operational logging, reusing the Phase 4 credential boundary

## Phase 6 — Windows MVP stabilization
- polish the Windows build
- improve responsiveness
- validate permissions
- refine onboarding
- prepare packaging

## Phase 7 — Ubuntu/Linux preparation
After Windows MVP is stable:
- before changing Linux-specific code, record the Ubuntu release/desktop-session validation matrix, `.deb` toolchain/delivery, GNOME 46 shortcut path, and screen-capture path in `ARCHITECTURE.md`
- review the official Ubuntu, Avalonia/.NET, GNOME, and XDG sources linked in Section 6
- add Linux platform adapter layer
- map tray behavior on Linux
- map hotkey behavior on Linux
- map capture and permissions behavior on Linux
- validate Ubuntu 24.04 LTS and later supported LTS releases
- validate both Wayland and X11 against the Linux feature-parity matrix
- prepare the Ubuntu `.deb` package

## Phase 8 — Ubuntu/Linux launch
- publish the Ubuntu `.deb` package
- verify behavior on Ubuntu 24.04 LTS and each subsequently claimed LTS release
- verify both Wayland and X11 sessions
- confirm all Windows MVP feature outcomes have Linux equivalents
- refine platform-specific differences
- keep the UI and core logic consistent with Windows

---

# 19) Phase-by-phase build rule
## Mandatory coding-agent workflow
Work in small, reviewable steps and follow the phases in order. Do not skip ahead, combine phases, or build the entire product in one pass.

### Phase 0 — inspect and plan
- Inspect the existing repository, identify the current stack and entry points, and preserve working conventions.
- Read this context file before changing code. Check for repository-specific instructions.
- Inspect `RESOURCES/` and read `RESOURCES/UI/deskmate_ui_context.md`; inventory the provided icons, UI references, setup-flow images, and Inter font files before creating substitutes.
- Summarize the proposed screen map, navigation, component system, and design tokens before substantial UI work.
- Record existing implementation status and open product decisions in `DEVELOPMENT_GUIDE.md`; distinguish supplied requirements, approved decisions, and unresolved questions.
- Do not replace the existing stack or add dependencies without a concrete need.

### Phase 1 — visual foundation
- Build the app shell, typography, colors, spacing, radii, icon rules, reusable controls, navigation, and responsive window layout.
- Use the supplied current DeskMate icon variants and Inter font specified in Section 8.
- Use local mock/sample content only. No API calls, model SDK, capture, microphone, hotkey, tray, or credential wiring.
- Present a coherent, runnable shell for review.

### Phase 2 — complete static screens
- Implement all MVP screens using mock data and the established components.
- Cover Home/session, Model selection, API-key setup presentation, hotkey settings, capture/privacy choice, Settings, About, History states, the separate six-step installer, and the session-time provider-specific disclosure. Do not add assistant modes or a separate post-install guide in the initial version.
- Use the exact model IDs from the current provider/model registry in the mock view; keep the catalog developer-maintained and do not contact providers.

### Phase 3 — UI states and interaction prototype
- Add loading, success, error, interrupted/disconnected, permission-denied, capture-loss, retry, and no-source-selected states. Reconnect/resume must always follow an explicit user action.
- Wire local navigation and safe UI-only interactions with predictable mock behavior.
- Make keyboard focus, disabled states, validation messages, confirmations, and responsive behavior visible and coherent.

### UI lock gate — required before functional integration
The UI is considered locked only when the complete screen set, navigation, design tokens, responsive behavior, and key states have been reviewed against this context and are internally consistent. Provide a concise completion report and note any unresolved design decisions. Stop functional/model/device integration until the user explicitly approves the locked UI. Do not interpret a partially completed shell as UI approval.

### Phase 4 — installer and first-run experience
After UI lock, implement the six-step installer, mandatory scrollable T&C with I Accept/Decline and 18+ acceptance, optional API-key validation/storage through reviewed provider and credential boundaries, permission explanations, and Finish-to-first-launch handoff. Skip & Continue with a blank key must complete setup and launch Home; a missing credential must block session preflight before any source picker or capture request. Decline must terminate setup before installation, provider validation, or OS permission requests. Before enabling installer credential validation, clear the provider for the exact minimal validation request. Milestone 4 separately allows content-bearing sessions in private Debug builds. Use safe behavior or clear stubs for unrelated services that remain unintegrated. There is no skippable post-install guide in the initial version.

### Phase 5 — functional wiring (one subsystem at a time)
After the UI-lock gate and Phase 4 installer/key-validation work, integrate remaining functions in small steps: content-bearing provider connections and capability negotiation for individually reviewed providers; session lifecycle; capture selection; hotkeys; tray; persistence and logs. Reuse the Phase 4 credential boundary rather than implementing key storage again. Keep each subsystem behind a contract/adapter and preserve mock mode for UI development. Public provider integration requires eligibility, catalog and disclosure review for the intended use.

### Later phases
- Stabilize and package the Windows MVP before beginning Ubuntu/Linux-specific packaging.
- Add Ubuntu platform adapters for OS-specific behavior without rewriting shared UI or core logic.
- Before Linux implementation, review the selected Ubuntu release/session targets and feature-parity requirement in Section 6; document the concrete test matrix and any permission-related recovery flows.

### Required progress and change discipline
- At the start of each phase, state the phase goal and files/areas expected to change.
- Complete only the current phase, then summarize changed files, visible outcome, and any blockers or decisions needed.
- Throughout Windows development, keep the `ARCHITECTURE.md` portability checklist current; record each Windows-only API/dependency, its isolation boundary, and its planned Linux equivalent or porting risk.
- Before publishing any build, record the Avalonia/.NET runtime, Inter, icon, dependency, model-weight, installer/update, and provider-terms licensing/redistribution review in `ARCHITECTURE.md` or the release record.
- Do not silently move into the next phase. At the UI-lock gate, wait for explicit user approval before integration.
- Keep changes scoped, avoid unrelated refactors, and do not claim a feature is implemented when it is only a mock or placeholder.
- If a requirement conflicts with the existing repository or is technically unavailable, explain the specific conflict and propose the smallest adjustment instead of silently ignoring it.

Do **not** develop everything at once. The order is: visual foundation → complete static UI → states → review and lock UI → required-key installer/first launch → remaining functional wiring → Windows stabilization → Linux later.

---

# 20) Acceptance Criteria

DeskMate is acceptable for MVP only if:
- the UI feels clean and premium
- the app is easy to navigate
- onboarding makes setup understandable
- the API key flow is simple
- the installer T&C step shows a readable scrollable Terms document; I Accept records current revision + 18+ confirmation, and Decline exits before side effects
- the model selector works clearly
- the hotkey flow is obvious
- provider-specific recipients and data use are explicitly confirmed before a model’s first use, and each session still requires an explicit start and any required OS consent
- the capture/privacy flow is safe
- the window behavior matches the rules
- essential workflows are operable by keyboard and focus is always visible
- errors, empty states, and permission problems explain a clear next step
- actions provide timely success/progress/failure feedback and do not silently lose user input
- restarting the app never silently resumes screen or audio capture
- the app is structured for future Ubuntu x86_64 and ARM64 support
- the codebase keeps platform-specific parts isolated
- the Windows MVP uses a cross-platform UI framework and does not bind shared behavior to Windows APIs
- Ubuntu 24.04 LTS and subsequently validated LTS releases on x86_64 and ARM64 can be supported by implementing platform adapters rather than replacing shared screens or rewriting core behavior
- both Wayland and X11 are included in the supported Ubuntu validation matrix for x86_64 and ARM64
- every Windows MVP feature has a validated Linux equivalent before the Ubuntu release is declared ready
- Ubuntu users can install the Linux MVP from a native `.deb` package
- the chosen x.ai/bot visual attributes are closely matched and documented as design tokens
- DeskMate retains its own branding, content, screen composition, and workflows
- the provider/model catalog is clearly presented, and each listed model is correctly identified
- the UI is complete and explicitly approved before model or device integration begins

---

# 21) Final instruction to the coding agent
Build DeskMate as a **UI-first, phase-wise, cross-platform-ready desktop application** for adults 18+. Closely match the color palette, typography, icon treatment, spacing, and polish of https://x.ai/bot, while creating DeskMate's own branding, copy, layout, and product flows. Finish, review, and explicitly lock the complete UI before connecting provider APIs or device behavior. Keep core logic provider-neutral and support only providers/models with reviewed adapters and current policy disclosures; Gemini is one planned provider, not the product boundary. Preserve BYOK and the no-resale/no-relay MVP. Keep the maintained core free to use and open-source under Apache-2.0, with optional donations as the initial funding path; review any future proprietary feature/service separately. Use the owner-locked C#/.NET 10 LTS and Avalonia 12.2 core stack, with the modular-monolith ports-and-adapters architecture in Section 16. Phase 0 Windows checks and package pinning are complete, and the owner has authorized Phase 1 UI-shell scaffolding; keep provider and device integrations behind the explicit UI-lock gate. Architect for Ubuntu 24.04 LTS and later validated LTS releases on both Wayland and X11; provide the same feature outcomes on Linux; and ship a native Ubuntu `.deb` package. Isolate operating-system-specific behavior so Linux support does not require replacing shared screens or rewriting core application logic.

---

# 22) Change Log
- **v0.1** — initial DeskMate context created
- **v0.2** — expanded UI, MVP, and cross-platform planning
- **v0.3** — detailed Gemini Live model guidance, clarified visual-reference scope, and added mandatory phase and UI-lock gates
- **v0.4** — added required root-level project documentation and maintenance rules
- **v0.5** — selected Ubuntu 24.04 LTS and later validated LTS releases, Wayland and X11, Linux feature parity, an earlier Python/PySide6 stack proposal (superseded by v1.0), and native `.deb` distribution
- **v0.6** — added an unresolved product decision register and created a phase-by-phase development guide, progress/edit tracker, and starter project documentation
- **v0.7** — added phased supporting-document requirements, separated Phase 1/2/4 prerequisites, and clarified the coding-agent/artifact workflow
- **v0.8** — clarified the eight required root docs versus companion agent/progress files and specified Phase 0, phase-report, portability, Linux-readiness, and licensing deliverables
- **v0.9** — set adults-only provider-neutral BYOK scope, documented Gemini free-tier data-use disclosures and provider compliance gates, selected Apache-2.0 for DeskMate-authored core material, and recorded donation-first funding with a free core and optional future offerings
- **v1.0** — proposed replacing Python/PySide6 with C#/.NET 10 LTS and Avalonia 12.2 core (MIT) to reduce framework licensing complexity; documented the limits of any “no future license issue” guarantee and added an SBOM/notice/dependency audit release policy. Native builds and implementation remain unverified and phase-gated.
- **v1.1** — owner-locked the existing UI color palette, Inter typography, 16:9 window design, shared title/header composition, and default Hide to tray close behavior; exact runtime size limits and framework-specific chrome implementation remain open, and overall UI lock is still pending.
- **v1.2** — added the unscheduled post-MVP local personalization and opt-in memory direction, including user controls, prompt-safety boundaries, local-storage limits, and cloud-provider disclosure/consent requirements.
- **v1.3** — owner-locked the C#/.NET 10 LTS + Avalonia 12.2 core production stack, modular-monolith module boundaries, built-in .NET provider networking, SQLite/non-secret data storage, OS-native credential vaults, Windows WinRT/Win32 adapter tooling, and Inter/Lucide assets. Native x86_64/ARM64 validation, exact dependency pinning, and minimum serviced Windows-build selection remain Phase 0 gates; no implementation is claimed.
- **v1.4 (2026-11-30)** — closed Phase 0 with the Windows 11 build 26100+ technical floor plus active-servicing rule, `win-arm64` cross-publish and host Win32 binding evidence, approved/pinned Avalonia dependencies, and authorized Phase 1 UI-shell scaffolding. Added low-barrier Windows system requirements; native ARM64 device validation remains a later gate.
