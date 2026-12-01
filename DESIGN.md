# DeskMate Design Specification


> [Overview](README.md) · [File index](PROJECT_MAP.md) · [Canonical rules](DeskMate_Context.md) · [Active phase](DEVELOPMENT_GUIDE.md)


This document records the proposed and evolving design system; it does not imply UI lock or runtime implementation. Product direction is defined in [Section 8 of `DeskMate_Context.md`](DeskMate_Context.md#8-ui-brand-direction); supplied screen notes are in [`RESOURCES/UI/deskmate_ui_context.md`](RESOURCES/UI/deskmate_ui_context.md).

> **Baseline:** `v0.1.0` · Phase 3 — UI states and accessibility (Awaiting user review; mock-only) · owner-locked C#/.NET 10 LTS + Avalonia 12.2 core. Phase 0 Windows x64 build/publish, `win-arm64` cross-publish, and host Win32 binding smoke checks passed; the Windows floor is build 26100+ on an actively serviced Windows 11 release. Approved Avalonia package versions are pinned. `live_desktop.py` remains a user-tested prototype only; its runtime/security/portability are unverified and reuse is not approved.

## Current direction

- Use the supplied DeskMate icon variants and screen/setup references under `RESOURCES/`.
- Main application screens from Home through About use the DeskMate name in the header without the logo symbol. Retain supplied marks in page content and taskbar/tray placements as shown in the samples.
- Use the exact vector paths from `RESOURCES/new-deskmate-app-taskbar-icon-svg.svg` embedded in applicable SVGs. Home–About samples show the selected/running Windows taskbar app icon; the separate tray-menu sample shows the notification-area icon and its options. The visible mark is the black rounded-square silhouette with white eyes; retain the selected tile/active underline where the app window is open.
- Use the supplied Inter family at `RESOURCES/Font/inter/` as the primary UI font; retain its OFL 1.1 notice when bundled.
- Closely match the selected x.ai/bot visual attributes (color, typography character, icon treatment, spacing, polish) while keeping DeskMate's own brand, content, layout, and workflow.
- Use the product context's soft Apple-inspired radius direction and calm macOS-like motion.
- Existing screen samples use a light appearance; **System** is the default theme selection, and explicit Light/Dark choices remain available.
- Keep Home through About on one shared shell: 1600×900 canvas, centered 960×540 16:9 window at (320,180), common text-only title, fixed-position navigation, Minimize/Close chrome, divider, page padding, and selected-taskbar treatment. Preserve the 16:9 ratio when scaling or resizing. The title/header composition and current palette/Inter typeface are owner-locked. Keep the Windows notification-area flyout/context menu in its own tray sample, and the installer wizard on its own shared layout grid.
- Treat the six-step installer as first-run setup, with a mandatory scrollable T&C step before installation side effects. **I Accept** confirms 18+ and Terms revision; **Decline** exits setup. The API-key step is optional; **Skip & Continue** with an empty field continues, while a populated key is validated and securely stored before continuing. Finish launches Home with or without a key. Do not add a separate post-install guide or Help tab to the initial information architecture.
- Treat provider and model discovery as a first-class, catalog-driven part of Model and setup, without adding duplicate navigation, a plug-in marketplace, or vendor-specific page layouts. Show provider identity, model capabilities, and relevant data-use/tier notice from reviewed plug-in/catalog metadata; only render capabilities supported by the selected adapter/model.
- Show the full provider disclosure popup once per provider/model under the current policy context. On later sessions, use a concise non-modal summary of the current recipient/source/modalities and require explicit confirmation; re-show the full popup only after a material provider/account/tier/region/policy-context change. Keep copy plain and identify what data leaves DeskMate, applicable account/tier caveats, and current policy/pricing links. Do not use a generic “compliant/private” badge or imply that provider processing remains local.
- Community provider plug-ins are reviewed code contributions included in official DeskMate releases; their models appear in the existing Model page and synchronized Settings selector. The MVP has no user-installed runtime plug-ins. Extend catalog/card contents for providers and capabilities rather than cloning screens or adding a navigation tab per provider.

## Home–About shared layout contract

The user requires one consistent layout across the primary application flow: **Home → Model → Capture → History → Settings → About**. Keep each page's content and selected navigation state distinct while reusing the same frame and header.

- Canvas: 1600×900. App window: x=320, y=180, width=960, height=540, 18px corner radius.
- Header: 56px high; text-only `DeskMate` at x=348 with baseline y=218. Keep the logo mark out of the primary-page header.
- Navigation: six fixed 74×36 slots at x=617, 697, 777, 857, 937, and 1017; y=192; 13px labels on baseline y=215. Keep each slot in the same position on every page; show the selected page with the same soft pill fill and semibold label.
- Window controls: minimize and close only, at the same right-side positions on every page. Never add a maximize control.
- Divider: x=344 to 1256 at y=236. Main content uses a 36px horizontal inset (x=356 to 1244); preserve each page's own composition within that shared grid.
- Reuse the same desktop backdrop decoration, window-surface gradient and shadow, taskbar tint, selected-icon tile, and exact taskbar mark sizing across the primary pages.
- Normal application-page samples show the selected/running taskbar icon and the separate notification-area icon only. Never include an open Windows tray flyout or DeskMate context menu on a primary page; keep that state in the standalone tray sample.
- Do not repeat primary navigation in page sidebars or add page-specific header logos. Keep page titles, cards, controls, icons, type hierarchy, and spacing on the shared design system.
- Installer wizard and focused state/component samples are outside this six-page shell; keep their separate canvas/layout while reusing the shared tokens.

**Mock conformance update (2026-11-29):** standardized the shared shell/header in the seven Home–About page samples (including both History states). Follow-up aligned Home and empty History body content to the canonical 960×540 scale and shared x=356–1244 content grid, aligned Settings cards into equal columns within that grid, and unified backdrop/shadow/taskbar treatment and icon sizing in the three flagged samples. The SVGs remain design mockups; this does not implement app navigation or window behavior. Phase 0 is now closed; Phase 1 is building the UI shell while the complete UI-lock review remains open.

## Phase 0 resource inventory

This inventory records the supplied assets by repository path and intended use. The original screenshots and current SVG/brand assets were reviewed during Phase 0; do not substitute archived brand assets. Font and third-party redistribution review remains a pre-publication task.

| Resource group | Supplied files | Intended use / review status |
|---|---|---|
| Current DeskMate marks | `RESOURCES/new-deskmate-app-icon-white-svg.svg`; `RESOURCES/new-deskmate-app-icon-black-svg.svg`; `RESOURCES/new-deskmate-app-taskbar-icon-svg.svg` | Use across app/window/taskbar as appropriate. Review scaling, contrast, and required ICO/platform exports. |
| Brand asset index | [`PROJECT_MAP.md`](PROJECT_MAP.md#supplied-brand-assets) | Exact paths and intended roles for the three current supplied marks. No separate archived-logo directory is present in the current working tree. |
| UI guide | `RESOURCES/UI/deskmate_ui_context.md` | Screen purposes, setup flow, interactions, launch/tray behavior proposal, and component notes. |
| Refined Home sample | `RESOURCES/UI/launch-screen-refined-sample.svg` | Editable vector concept based on the user's attached AI mock. Uses a Start Session action, no maximize control, a model-destination icon for Quick Start, and the selected/running DeskMate taskbar icon. Its three support cards share width, padding, icon scale, and text hierarchy. Does not show the notification-area flyout or tray options. Proposal only. |
| Home session-action states | `RESOURCES/UI/launch-session-states-refined-sample.svg` | Idle, connecting with indeterminate progress, and active with Stop Session plus an elapsed timer. Same black capsule in each state; mock-only. |
| Active-session guidance sample | `RESOURCES/UI/session-active-guidance-refined-sample.svg` | Scrolled continuation of the same Home section below its support cards. Keeps the shared Home header/tab and 960×540 frame, aligns the full-width guidance panel to x=356–1244, and shows a scroll thumb; no new route or duplicate Stop Session control. Fictional guidance only; proposal. |
| Session recovery states | `RESOURCES/UI/session-recovery-states-refined-sample.svg` | Permission denial/cancel, pre-active connection failure, active disconnect, and capture-source loss. Each card wraps recovery copy within its content width and keeps actions below it. Uses consistent 24px/2px outline icons (shield-alert, link-off, pause, monitor-X) with distinct silhouettes at display size. Initial cancellation returns Idle; cancelled/failed recovery stays Interrupted with the existing History record and paused timer. Explicit Retry/Choose Source/Stop routes; mock-only. |
| Refined History sample | `RESOURCES/UI/history-empty-state-refined-sample.svg` | Shared shell with History selected, a text-only page heading aligned to the common content inset, and a centered clock-with-rewind empty state in the shared content panel. Shows the normal taskbar/tray icons only; the open tray menu is absent. Populated records include exact start date/time with timezone, duration, model, and essential timestamped operational events; retain for 90 days, with no user delete/export controls or sensitive payloads. Proposal only. |
| Populated History sample | `RESOURCES/UI/history-populated-state-refined-sample.svg` | Uses the same 960×540 app frame, single shared header, content inset, and taskbar/tray treatment as other Home–About pages. A compact recent-session list and selected-session detail panel show exact start/end timestamps with timezone, duration, model, and essential event times. Completed records use consistent check-circle icons; no tray flyout, duplicate header, search/filter, token count, or sensitive payloads. Proposal only. |
| Refined Model selection sample | `RESOURCES/UI/assistant-model-selection-refined-sample.svg` | Editable vector concept using the shared shell, fictional models from Example Provider A and B plug-ins, recommended-default language, and selected taskbar icon. Extended Thinking defaults to Low and opens the shared Low/Medium/High token-use dialog; no false connection/session state or claim that example plug-ins are currently supported. Proposal only. |
| Extended Thinking dialog sample | `RESOURCES/UI/assistant-thinking-level-dialog-refined-sample.svg` | Focused dialog for choosing Low, Medium, or High, with Low selected by default and a warning about higher token consumption. Shared by Model and Settings; mock-only. |
| Refined capture-source sample | `RESOURCES/UI/capture-source-selection-refined-sample.svg` | Editable vector concept with Capture a Window and Capture full Screen choices. Window mode invokes the system picker at session start; full Screen automatically targets the Windows Main monitor (primary display), including on multi-monitor systems, after OS programmatic-capture consent. No monitor selector or secondary-display fallback. Proposal only. |
| Refined consolidated Settings sample | `RESOURCES/UI/settings-consolidated-refined-sample.svg` | Single app-level navigation with General, default Model and Capture selectors, shortcut editing, Appearance theme selection, a Provider API key action, and a separate Session icon opacity card. Model options match the Model section; Capture a Window is the current default and syncs with Capture; System theme is selected by default. Opacity remains 10–100% (100% default) in its own dedicated card, outside Appearance; adjusting opacity while idle shows a temporary non-activating floating desktop overlay preview at the saved/default position and updates the live overlay continuously during an active session. Proposal only. |
| Shortcut recording state | `RESOURCES/UI/settings-shortcut-recording-refined-sample.svg` | Shows the current shortcut and focused recording state after Edit. A valid shortcut applies immediately and replaces the old binding; a conflict preserves the current binding. Mock only; no system hotkey is registered. |
| Windows tray menu sample | `RESOURCES/UI/tray-menu-refined-sample.svg` | Separate desktop-state mock showing the notification-area overflow and a compact DeskMate context menu attached beside it. The app-window/open, settings gear, and doorway/exit icons share one aligned column with evenly spaced labels for Open DeskMate, Settings, and Exit DeskMate. No detached specimen labels appear outside the desktop UI. Not overlaid on any application page. Proposal only. |
| Refined About sample | `RESOURCES/UI/about-consolidated-refined-sample.svg` | Product name and `v0.1.0` sample badge have a clear gap; the developer-link chips use recognizable GitHub, LinkedIn, X, YouTube, and globe marks with separated text labels. Coffee support uses a cup icon and external-link mark; manual updates use a compact refresh icon. Runtime version must come from the shared `VERSION` source; example.com destinations are placeholders to replace before public release. Proposal only. |
| Refined setup Welcome sample | `RESOURCES/UI/setup-welcome-refined-sample.svg` | Installer wizard Welcome step launched by running `deskmate.exe`; one six-step progress indicator, one logo placement, concise privacy statement, and one Continue action. This installer flow is separate from the installed app's first launch. Proposal only. |
| Refined setup T&C sample | `RESOURCES/UI/setup-terms-and-conditions-refined-sample.svg` | Step 2 of the six-step installer. Long-scrollable legal document, **I Accept** on the right and **Decline** on the left. I Accept records 18+ and current Terms acceptance; Decline exits before install/key/permission side effects. The source draft is `TERMS.md`; legal approval is still required. |
| Refined setup Install location sample | `RESOURCES/UI/setup-install-location-refined-sample.svg` | Per-user destination selection, defaulting to `%LocalAppData%\Programs\DeskMate`, with Browse and no administrator-elevation requirement by default. Step 3 of the six-step installer. Proposal only. |
| Refined setup API-key sample | `RESOURCES/UI/setup-api-key-refined-sample.svg` | Step 4 of the six-step flow; provider selector from the official release's reviewed plug-ins, generic masked API-key field, secure credential-store explanation, and no provider-specific lock-in or fake saved/connected state. Example Provider A is fictional. **Skip & Continue** proceeds without a credential when empty; a populated key is validated before secure storage. The footer action remains right-aligned opposite Back. Proposal only. |
| Refined setup Permissions sample | `RESOURCES/UI/setup-permissions-refined-sample.svg` | Step 5 of the six-step flow; Screen capture and Microphone shown as Not requested with one request action each. App notifications are out of the MVP; no notification permission is requested. Proposal only. |
| Refined setup Finish sample | `RESOURCES/UI/setup-finish-refined-sample.svg` | Step 6 of the six-step flow, with setup-complete (not feature-ready) copy; Finish completes setup and automatically launches the installed app for its first run. No repeated feature links or relaunch checkbox. Proposal only. |
| Provider data-use disclosure sample | `RESOURCES/UI/session-provider-disclosure-refined-sample.svg` | Home with a first-use-only provider disclosure popup for the selected model/current policy context. Names the fictional recipient, selected window, microphone state, prompts/responses, unverified tier, and conservative free/trial notice; requires explicit confirmation before a content-bearing session. The footer buttons are grouped on one right-aligned baseline with consistent size and dialog margins. Later sessions use a non-modal summary; materially changed provider-policy context requires a refreshed full popup. Proposal only. |
| Settings API-key dialog | `RESOURCES/UI/settings-api-key-setup-dialog-refined-sample.svg` | Compact modal opened by Settings → Setup for API. Its dimmed Settings window copies the shared app header with centered navigation labels and the selected Settings pill. Reuses the installer provider selector, masked key field, validation-before-storage behavior, secure credential message, and possible-charge disclosure; title/subtitle form one icon-led heading, form content shares a left inset, close hit area aligns with the field edge, and footer actions share a baseline/right edge. Cancel does not change credentials. Proposal only. |
| Active-session status overlay | `RESOURCES/UI/session-status-overlay-refined-sample.svg` | Compatible-app desktop mock showing the exact supplied black app mark as a small, static, topmost indicator, defaulted below caption controls. Display and drag are allowed only when the host app permits them; never bypass protected surfaces. Opacity is adjustable from 10–100%, default 100%, with a temporary non-activating floating preview while idle and continuous live updates during an active session. Intended only during Active and local-only; overlay visibility/detection and capture exclusion need implementation verification. Proposal only. |
| Overlay unavailable notice | `RESOURCES/UI/session-overlay-unavailable-state-refined-sample.svg` | Non-modal in-app notice when DeskMate cannot display/verify the floating icon above the current app. Does not steal focus or pop over the host; confirms that the session remains active and status is available in DeskMate/tray. Mock-only. |
| Original UI references | `RESOURCES/UI/OLD UI Sketch/` | Contains six main-app and four setup PNG references. Exact filenames and clickable paths are indexed in [`PROJECT_MAP.md`](PROJECT_MAP.md#original-image-references); preserve spaces and the `DeskMat` spelling in the permissions filename. |
| Font family | `RESOURCES/Font/inter/` — supplied Inter static/variable TTF files and `OFL.txt` | Inter is the specified UI font. Preserve its OFL notice; review the exact packaged files before publishing builds. |
| App mark resources | `RESOURCES/new-deskmate-app-icon-black-svg.svg`; `RESOURCES/new-deskmate-app-icon-white-svg.svg`; `RESOURCES/new-deskmate-app-taskbar-icon-svg.svg` | Exact supplied SVGs are embedded as Avalonia resources without conversion or a runtime icon package. Visible use remains separate from the text-only app header. |
| Visual-style reference | [x.ai/bot](https://x.ai/bot) | Inspect for visual style only; record measured design tokens below without copying brand, layout, copy, or workflows. |

**Inventory status:** All 10 original PNG references (six main-app screens and four setup screens) have been visually inspected, along with all current SVG samples and supplied brand marks. The old AI screens are layout inspiration only; provider-specific claims, duplicated controls, skip/reveal controls outside the explicit optional installer key step, extra sidebars, and unrelated settings are not product requirements. DeskMate's UI is provider-neutral and displays only capabilities from reviewed provider plug-ins shipped in an official release. The installer-location and single T&C screen, provider-disclosure, compatible and unavailable overlay states, active guided-response view, session-recovery states, Extended Thinking dialog, separate tray-menu sample, and Settings API dialog are included in the 23-SVG inventory. Every refined SVG references the supplied Inter variable font at `../Font/inter/Inter-VariableFont_opsz,wght.ttf`, with Segoe UI fallback. The owner has locked the current UI palette, Inter as the required primary typeface, the 16:9 app-window ratio, shared title/header composition, and default Hide to tray close behavior. Other screen states, accessibility, exact runtime bounds, and framework implementation still need review; the full UI-lock gate is open and no runtime behavior is implemented.

**Navigation:** [PROJECT_MAP.md](PROJECT_MAP.md) contains the exact current paths for project documents, UI samples, original images, icons, and fonts.

### Screen-to-copy crosswalk

Use these links to keep each SVG's labels and interaction states aligned with the canonical copy deck. Copy remains a proposal until its review record is approved.

| UI sample | Copy guidance |
|---|---|
| [`launch-screen-refined-sample.svg`](RESOURCES/UI/launch-screen-refined-sample.svg) | [`Home actions`](COPY.md#copy-home-actions), [`close behavior`](COPY.md#copy-close-behavior), [`model/capture defaults`](COPY.md#copy-model-capture-defaults) |
| [`launch-session-states-refined-sample.svg`](RESOURCES/UI/launch-session-states-refined-sample.svg) | [`Home actions`](COPY.md#copy-home-actions), [`errors and status`](COPY.md#copy-errors-status) |
| [`session-active-guidance-refined-sample.svg`](RESOURCES/UI/session-active-guidance-refined-sample.svg) | [`Home actions`](COPY.md#copy-home-actions), [`errors and status`](COPY.md#copy-errors-status) |
| [`session-recovery-states-refined-sample.svg`](RESOURCES/UI/session-recovery-states-refined-sample.svg) | [`errors and status`](COPY.md#copy-errors-status), [`capture/privacy`](COPY.md#copy-capture-privacy) |
| [`history-empty-state-refined-sample.svg`](RESOURCES/UI/history-empty-state-refined-sample.svg), [`history-populated-state-refined-sample.svg`](RESOURCES/UI/history-populated-state-refined-sample.svg) | [`History`](COPY.md#copy-history) |
| [`assistant-model-selection-refined-sample.svg`](RESOURCES/UI/assistant-model-selection-refined-sample.svg), [`assistant-thinking-level-dialog-refined-sample.svg`](RESOURCES/UI/assistant-thinking-level-dialog-refined-sample.svg) | [`Model selection`](COPY.md#copy-model-selection) |
| [`capture-source-selection-refined-sample.svg`](RESOURCES/UI/capture-source-selection-refined-sample.svg) | [`Capture/privacy`](COPY.md#copy-capture-privacy), [`model/capture defaults`](COPY.md#copy-model-capture-defaults) |
| [`settings-consolidated-refined-sample.svg`](RESOURCES/UI/settings-consolidated-refined-sample.svg) | [`close behavior`](COPY.md#copy-close-behavior), [`shortcut`](COPY.md#copy-shortcut-setting), [`appearance`](COPY.md#copy-appearance), [`model/capture defaults`](COPY.md#copy-model-capture-defaults), [`API key setup`](COPY.md#copy-api-key-setup) |
| [`settings-shortcut-recording-refined-sample.svg`](RESOURCES/UI/settings-shortcut-recording-refined-sample.svg) | [`Keyboard shortcut`](COPY.md#copy-shortcut-setting) |
| [`tray-menu-refined-sample.svg`](RESOURCES/UI/tray-menu-refined-sample.svg) | [`Close and tray behavior`](COPY.md#copy-close-behavior) |
| [`about-consolidated-refined-sample.svg`](RESOURCES/UI/about-consolidated-refined-sample.svg) | [`About`](COPY.md#copy-about) |
| [`setup-welcome-refined-sample.svg`](RESOURCES/UI/setup-welcome-refined-sample.svg), [`setup-install-location-refined-sample.svg`](RESOURCES/UI/setup-install-location-refined-sample.svg) | [`Welcome and installer`](COPY.md#copy-installer-welcome) |
| [`setup-terms-and-conditions-refined-sample.svg`](RESOURCES/UI/setup-terms-and-conditions-refined-sample.svg) | [`Welcome and installer`](COPY.md#copy-installer-welcome); legal text in [`TERMS.md`](TERMS.md) |
| [`setup-api-key-refined-sample.svg`](RESOURCES/UI/setup-api-key-refined-sample.svg), [`settings-api-key-setup-dialog-refined-sample.svg`](RESOURCES/UI/settings-api-key-setup-dialog-refined-sample.svg) | [`API key setup`](COPY.md#copy-api-key-setup) |
| [`setup-permissions-refined-sample.svg`](RESOURCES/UI/setup-permissions-refined-sample.svg) | [`Welcome and installer`](COPY.md#copy-installer-welcome), [`capture/privacy`](COPY.md#copy-capture-privacy) |
| [`setup-finish-refined-sample.svg`](RESOURCES/UI/setup-finish-refined-sample.svg) | [`Installer finish`](COPY.md#copy-installer-finish) |
| [`session-provider-disclosure-refined-sample.svg`](RESOURCES/UI/session-provider-disclosure-refined-sample.svg) | [`Provider disclosure`](COPY.md#copy-provider-disclosure), [`capture/privacy`](COPY.md#copy-capture-privacy) |
| [`session-status-overlay-refined-sample.svg`](RESOURCES/UI/session-status-overlay-refined-sample.svg), [`session-overlay-unavailable-state-refined-sample.svg`](RESOURCES/UI/session-overlay-unavailable-state-refined-sample.svg) | [`errors and status`](COPY.md#copy-errors-status), [`capture/privacy`](COPY.md#copy-capture-privacy) |

## Phase 0 screen/navigation/component summary

The exact sample-to-copy mapping is in [Screen-to-copy crosswalk](#screen-to-copy-crosswalk); copy text and interaction wording are canonical in [`COPY.md`](COPY.md).

The following map records the confirmed navigation structure and separates confirmed behavior from remaining design work. It is a review proposal, not a locked UI.

| Screen / surface | Entry and navigation | Main content and confirmed interaction |
|---|---|---|
| Home | First visible window after installer Finish; primary navigation | Start Session begins the session flow. Quick Start opens Model at default-model selection. Recent Activity opens History. The shortcut card explains Ctrl + Alt + G. App residency alone does not start a session or sharing. |
| Model | Home Quick Start or primary navigation | Models exposed by reviewed provider plug-ins shipped in the official release; fictional Example Provider A/B models are shown in mock data. One synchronized default with Settings. Extended Thinking selection opens a Low/Medium/High dialog, Low by default, with an in-dialog token-use warning. No modes or action-taking. |
| Capture | Primary navigation or session flow | Capture a Window is the default and uses the OS window picker. Capture full Screen automatically targets only the Windows Main monitor/primary display; no monitor selector or secondary-display fallback. The source preference is shared with Settings. Obtain the matching OS consent before sharing. |
| History | Home Recent Activity or primary navigation | Empty and populated states. Records include exact start time/time zone, duration, model, and essential operational events. Keep for 90 days; no user delete/export controls. |
| Settings | Primary navigation or tray Settings | General close behavior, synchronized default model and capture source, configurable Ctrl + Alt + one key shortcut, Appearance with System theme, Provider API key → Setup for API dialog, and a separate Session icon opacity card (10–100%, 100% default). No start-on-login or app-notification controls in MVP. |
| About | Primary navigation | Two-tier layout matching Settings rhythm: full-width Product Identity card (mark, product name, assembly-derived version pill shown only on About, description, and manual Updates panel with Check for updates) above equal-height Developer links (2-column grid of GitHub, LinkedIn, X, YouTube, Website tiles) and Support development (Buy me a coffee). Use obvious example.com placeholders in the development build; replace before public release. |
| Installer | Launched by running deskmate.exe; separate from app navigation | Welcome → T&C → Install location → API key → Permissions → Finish. The long-scrollable T&C step records 18+ and Terms acceptance with I Accept or exits with Decline before install/key/permission side effects. Finish launches DeskMate for first run. |
| Active session | Started from Home or `Ctrl + Alt + G` | Window picker or automatic Main-monitor targeting + OS consent → first-use full provider popup or repeat-use non-modal summary → explicit confirmation → provider connect → capture start → Active/timer. Home shows a dedicated Session guidance response panel. Cancel, pre-active connection failure, provider disconnect, capture loss, Retry, and Choose Source have separate mocked states. Hide to tray/Minimize preserves the session; Stop Session/hotkey ends it, and app-exit actions stop and clean up. |
| Windows notification area | Separate tray sample; window close hides to tray by default | Open DeskMate, Settings, Exit DeskMate. Exit terminates the process and any session; hiding preserves the process, shortcut, and active sharing. |

### Primary navigation shortcuts

- Selecting a different primary tab adds it to a browser-style navigation history. Consecutive selections of the same tab are deduplicated; Back/Forward changes the current page without adding history, while a new tab selection clears the forward branch.
- The main window handles mouse XButton1 / XButton2 as Back / Forward across its content, plus **Alt + Left / Alt + Right**, **BrowserBack / BrowserForward**, **Ctrl + Tab / Ctrl + Shift + Tab**, and **Ctrl + 1–6** for the six tabs in Home → Model → Capture → History → Settings → About order. These mock navigation shortcuts are suppressed while a modal is open or a TextBox has keyboard focus; mouse navigation is suppressed during shortcut recording.
- The Home **Keyboard shortcut** support card navigates to Settings and scrolls/focuses the **Edit** control in the Keyboard shortcut card. This is navigation to the app-focused mock recorder, not registration of a system-wide hotkey.

### Component inventory

- Shared app shell: custom in-client header/navigation, six fixed primary tabs, minimize/close controls, shared page grid, desktop backdrop, taskbar selected/running state, separate tray icon.
- Navigation and content: page header, icon/title/helper text, cards, model cards, capture-source cards, empty state, history list/detail panel, timeline, settings groups, active-session guidance panel.
- Controls: primary/secondary buttons, segmented/selection pills, dropdowns, masked credential input, toggle only where its behavior is approved, shortcut key display/editor, accessible 10–100% session-icon opacity slider.
- Phase 1 shared styles: reusable primary/secondary button states, selection pills, standard content cards, and static shell icon geometries live under `src/DeskMate.App/Styles/`; these resource definitions do not add Phase 2 page layouts.
- Feedback: connection progress with cancellation, active/interrupted status, permission request/status, validation/helper text, error/recovery message with explicit retry, dialog, toast, empty/loading/error states.
- Session status: movable topmost DeskMate icon during Active state; icon-sized drag target with no app activation; opacity setting in the dedicated Session icon card; accessible status remains in DeskMate and tray. Capture exclusion from outgoing frames is a release-blocking verification item.
- Setup: six-step progress header, long-scrollable T&C document with I Accept/Decline, destination picker, provider selector/key field with optional Skip & Continue, permission rows, aligned footer, and compact reusable Settings API-key modal.
- Privacy: provider-specific pre-session disclosure modal naming the selected recipient and content, conservative tier handling, policy links, explicit confirmation, and cancel path.
- Data boundary: deterministic fictional history rows in the populated mock only. Never put real credentials, user activity, transcripts, captured content, or audio in fixtures.

Back preserves entered installer values unless the user explicitly discards them. API Key blocks forward navigation until a supported provider key passes validation. Avoid duplicating top-level navigation inside Settings. No UI sample wires an API, OS permission, capture, microphone, global shortcut, tray, persistence, or update service.

## Visual design tokens

The owner approved the existing UI palette and Inter typography on 2026-11-30. Preserve these palette values and the current visual direction in future samples; do not introduce a replacement palette. Normalize any near-equivalent component shades onto these role tokens during Phase 1 without changing their color intent. The type, spacing, radii, motion, and icon-family details remain design guidance pending their respective review and accessibility checks; this does not complete the overall UI lock.

| Token | Value | Source / usage |
|---|---|---|
| Desktop backdrop | #DCE9F6 → #A9C5E3 with the supplied pale-blue wallpaper treatment | Locked palette role/gradient; existing shared app-shell SVGs |
| Window surface | #FFFFFF → #F8F8FA; white #FFFFFF for cards and elevated surfaces | Locked palette roles/gradient; existing refined SVG fills |
| Muted/selected surface | #F1F3F7; selected navigation pill #E7E8EC | Locked palette roles; existing refined SVG fills |
| Border/divider | #E0E4EC | Locked palette role; existing refined SVG stroke values |
| Primary text/action | #17181B text; #111214 primary action | Locked palette roles; existing refined SVG fills |
| Secondary/muted text | #616570 secondary; #777C86 tertiary/helper | Locked palette roles; existing refined SVG text colors |
| Blue accent | #3478D4 for restrained accent/decorative use | Locked palette role; primary selection remains black/neutral |
| Semantic states | Retain the existing success, warning, and error colors with icon/text labels | Contrast and accessibility review remains in Phase 3; do not shift the base palette |
| Font family | Inter required primary; Segoe UI fallback only if Inter cannot load | Supplied TTF family under OFL 1.1; keep the license with the font files |
| Type scale | 12–13 metadata/helper; 15–16 body/control; 19 section; 28–29 page title; 34 hero | Observed declarations across current SVG samples |
| Font weights | Regular body; Medium controls; Semibold section/title; Bold hero | Supplied family and current samples |
| Spacing | 4px base; 4, 8, 12, 16, 24, 32, 48px steps | Proposed normalized scale from sample spacing |
| Corner radii | 8px compact controls; 12px nested panels; 16px cards; 18px app window; 24px setup feature surface; pill radius for primary actions | Existing sample geometry; normalize by component role |
| Motion | 120ms control feedback; 160ms page/dialog transition; reduced-motion disables nonessential movement | Proposal; not represented in static references |
| Icon source | Lucide v1.81.0 static shell subset, 24px canvas, 2px stroke, round caps/joins; ISC and Feather-derived MIT notices are retained. Supplied DeskMate marks remain separate. | Static Geometry resources and styles; no runtime icon package is required |

## Window specification

Known requirements from [Section 9 of DeskMate_Context.md](DeskMate_Context.md#9-window-and-layout-rules): a 960×540 (16:9) design frame; preserve 16:9 when sizing or resizing; center within roughly 75% of the usable work area; no maximize button; only Minimize and Close controls; never open full screen. The larger 75% default is an owner-requested window-size update for pre-UI-lock review. The left-title/center-navigation/right-controls composition is owner-locked.

| Property | Value | Status |
|---|---|---|
| Design bounds | 960×540 logical design coordinates on the reference canvas (16:9) | Owner-locked visual frame; not yet a runtime minimum |
| Initial size | Centered at approximately 75% of primary usable work area (about 1120×630 logical on a 1494×840 usable work area), clamped to 768×432 minimum and monitor maximum, preserving 16:9 | Pure `WindowSizing.CalculateInitialBounds` helper; uses physical work-area pixels and screen scaling to calculate Avalonia logical bounds and centered pixel position |
| Minimum size | **768×432 logical pixels** (16:9) | Runtime `MinWidth`/`MinHeight`; at 1280×720 physical, this becomes 768×432 at 100%, 960×540 at 125%, and 1152×648 at 150% |
| Maximum size | Dynamic maximum: `MaxWidth = min(workAreaWidth / scale, (workAreaHeight / scale) × 16/9)`; `MaxHeight = MaxWidth × 9/16` | Derived from primary `Screen.WorkingArea`; resize clamping prevents exceeding it. Full-screen and maximize are disabled |
| Resize behavior | Width-driven or height-driven changes preserve 16:9 and clamp to runtime bounds; nav group shifts inward below the 960×540 design width | Pure `WindowSizing.PreserveAspectRatio` helper is used by the Avalonia `SizeChanged` handler |
| Window controls | Minimize and Close only; Minimize goes to the taskbar; Close follows the selected Hide to tray / Close the application setting | Owner-locked visual and behavior requirement |
| Title/header | Text-only DeskMate at left, fixed primary navigation centered, Minimize then Close at right; no logo or maximize button | Implemented as Avalonia in-client chrome with `WindowDecorations=None`, `CanMaximize=False`, and a 56px visual header; no Win32 P/Invoke |
| Installer | Separate 1250×1280 design canvas with shared six-step header and aligned footer | Existing setup SVG samples; verify responsive fit on target displays |

The SVG canvas dimensions describe design coordinates, not physical pixels. Unit-tested sizing at a 1280×720 physical work area maps the 768×432 logical minimum to 768×432, 960×540, and 1152×648 physical pixels at 100%, 125%, and 150% scaling respectively. The six 74×36 nav targets, title, and two caption controls stay in the shared header; nav positioning compresses inward below the design width. A work area unable to fit the minimum is rejected by the pure sizing helper and falls back to centered startup; it requires separate review because the supported display floor is 1280×720.

The shell applies the 18px window radius, 1px `#E0E4EC` border/divider, 56px visual header, 24px divider insets, 36px horizontal content inset, 74×36 nav slots, `#E7E8EC` selected pill, and shared palette/typography resources from `src/DeskMate.App/Styles/`. The maximum remains screen-dependent, using the formula above.

### Phase 1 runtime asset record

- `src/DeskMate.App/Assets/Brand/DeskMateIconBlack.svg`, `DeskMateIconWhite.svg`, and `DeskMateTaskbarMark.svg` are exact copies of the three supplied `RESOURCES/` marks. `DeskMate.App.csproj` links the original supplied files into the Avalonia resource assembly at matching `Assets/Brand/*` URIs; no conversion or SVG/icon runtime package is used.
- `src/DeskMate.App/Styles/Icons.axaml` contains the static Lucide v1.81.0 geometry subset on a 24px canvas with 2px round strokes. ISC and Feather-derived MIT notices are retained in `src/DeskMate.App/Assets/Icons/LUCIDE-LICENSE.txt` and copied to app output.
- The main window currently has no `Window.Icon` assignment or packaged ICO. The SVG marks are present as Avalonia resources, but they are not a native window/taskbar icon. Assigning one requires an ICO resource and project inclusion; that change was outside the Phase 1C file allowlist and remains open for review.

## Accessibility and UI review plan

Initial checklist to carry through Phases 1–3 and complete before UI lock:

- Keyboard navigation and logical tab/focus order for every essential workflow.
- Visible focus indication and accessible names for icon-only controls.
- Text contrast and status communication that does not rely on color alone.
- Readable text scaling, responsive layouts, and practical target sizes.
- Reduced-motion behavior and non-blocking animations.

See the full usability requirements in [Section 11 of DeskMate_Context.md](DeskMate_Context.md#11-standard-app-expectations).

The Phase 1 shell assigns explicit TabIndex values in this order: Home, Model, Capture, History, Settings, About, Minimize, Close; Shift+Tab follows the reverse order. Navigation and caption controls have a visible accent focus border; Minimize and Close expose AutomationProperties.Name and tooltips. The 16:9 sizing/clamping math is unit-tested at 100%, 125%, and 150% scale.

### Phase 3C accessibility and scaling audit (2026-12-01)

The source/layout pass covers all six main pages, the three dialogs, the six installer steps, and both overlay states. It adds selected-state names to navigation and choice controls, cycles keyboard focus inside modal windows, adds Escape cancellation/back behavior where safe, returns focus after dialogs, gives the installer Terms region keyboard focus/scroll keys, and keeps modal footers visible while long content scrolls. App-defined brush transitions were removed so control feedback changes immediately. Status is communicated with text and/or an icon as well as color. The exact Phase 1 Light palette tokens remain unchanged; accessible text variants are used for small tertiary and link text.

#### Per-screen check matrix

| Screen or state | Keyboard and accessibility pass | Contrast and status | Layout/scaling pass |
|---|---|---|---|
| Home | Start/source/recovery actions remain keyboard controls; active guidance stays in the main scroll region; the unavailable notice is inline and non-modal. Disclosure cancel/confirm returns focus to the next visible action. | Active, interrupted, failure, and unavailable states each have readable labels and status copy; icon/color are supplemental. | The shared shell scrolls vertically at its 768×432 logical minimum. |
| Model | Model actions have model-specific accessible names; the thinking dialog returns focus to its triggering model action. | Default and thinking level are named; the selected dialog choice includes “selected” in its automation name and a check icon. | Model descriptions wrap in the shared page scroll region. |
| Capture | Both source cards expose selected state in their names and remain keyboard-operable. | Capture-off and default-source states use text/badges, not color alone. | Two cards remain within the shared content inset and wrap descriptions. |
| History | Empty/populated toggles and the selected session row announce selection; event details remain readable text. | Lifecycle icons are paired with event labels. | The page and populated two-column layout remain inside the shared scroll region. |
| Settings | Model/capture selectors, close choices, theme buttons, shortcut recorder, API entry, and opacity slider have accessible names. The slider remains keyboard-adjustable with a live numeric value. | Selected choices are announced; validation/conflict feedback is text and uses accessible text colors. | Equal-width cards wrap within the shared page scroll region; slider adjustments show a temporary non-activating floating overlay preview on screen when idle. |
| About | Uniform developer link tiles, update check, and support action expose accessible names and placeholder destinations. | Tiles, Check for updates pill, and support capsule retain readable foreground/border contrast across Light and Dark hover and focus states. | Two-tier card layout aligns to the shared top inset cleanly within the 16:9 viewport. |
| Thinking, API setup, provider disclosure dialogs | Modal focus cycles within each dialog. Escape cancels; opening focus is placed on the selected option, provider selector, or disclosure details. Callers restore focus after close. | Selected reasoning, validation results, and consent actions have text/icon cues. API errors never echo the entered value. | Dialogs cap to the usable work area; long content scrolls while action rows remain visible. |
| Installer steps 1–6 | Step labels announce number/current/completed state. Focus starts on the primary content action for each step; Escape declines at T&C and goes back elsewhere. The T&C document supports Tab, PageUp/PageDown, Ctrl+Home, and Ctrl+End. | Permission status and draft/acceptance state are written in text. | Installer width/height and dialog heights are capped to the primary work area; T&C, API, permissions, and finish content scroll inside the frame. |
| Active overlay and unavailable state | The overlay is not activated on show and has an accessible active-status name; all keyboard status/control remains in DeskMate. The unavailable state is an inline Home notice and takes no focus. | Green active dot is paired with “MOCK ACTIVE”/session text; unavailable state has a title and full message. | 64 logical-pixel overlay bounds scale to 64/80/96 physical pixels at 100/125/150% and clamp to `Screen.WorkingArea` (taskbar excluded). |

#### 1280×720 sizing and contrast checks

| Display scale | Shell minimum (logical) | Shell minimum (physical) | 64-unit overlay (physical) | Dialog/installer limit |
|---|---:|---:|---:|---|
| 100% | 768×432 | 768×432 | 64×64 | `WorkingArea / scale - 24` logical pixels |
| 125% | 768×432 | 960×540 | 80×80 | `WorkingArea / scale - 24` logical pixels |
| 150% | 768×432 | 1152×648 | 96×96 | `WorkingArea / scale - 24` logical pixels |

The 16:9 shell values are covered by the existing `WindowSizing` unit cases. Overlay clamping is covered by `SettingsInteractionTests`; overlay placement uses physical work-area coordinates and excludes the taskbar. Light text variants measure at least 4.5:1 on white/card and muted surfaces: accessible tertiary `#696E78` is 5.12:1 on white and 4.61:1 on `#F1F3F7`; accessible link `#275FA6` is 6.41:1 on white. Dark accessible tertiary `#9299A5` is 5.49:1 on `#202329` and 5.08:1 on `#252932`; dark link `#7EAFF3` is 6.98:1 on `#202329` and 6.46:1 on `#252932`. Warning badges use theme-appropriate foregrounds.

#### Verification limits and remaining review

Debug and Release locked builds passed with zero warnings/errors, and the requested `dotnet test DeskMate.sln -p:RestoreLockedMode=true` passed all 52 tests. The requested native-window traversal/render check could not run: the Windows Computer Use bridge failed to connect twice before returning a window list. The 1280×720/100–150% matrix above is therefore source/layout and sizing-math evidence, not a screenshot-based confirmation of zero clipping or collision. The connecting indeterminate indicator remains paired with the visible “Connecting…” text. Avalonia 12.2's public `IPlatformSettings` API does not expose a reduced-motion preference, so dynamic OS preference switching remains an open platform/accessibility decision; nonessential app-authored control transitions are disabled unconditionally.

Copy review found no new user-facing copy/legal approval. `TERMS.md` remains a draft requiring legal review, the owner/contact/governing-law/effective-date fields remain open, and provider eligibility/policy copy remains fictional. The UI-lock gate is still awaiting owner review.

Review the shell and all screens at 100%, 125%, and 150% display scaling; check minimum-size layout, keyboard traversal, focus visibility, contrast, icon names, and reduced-motion behavior. Compare the six app pages together and all installer step/state samples together to catch spacing, icon, and footer drift. Review both unchecked/accepted consent states, provider-disclosure cancel/confirm paths, and the overlay's drag bounds, caption-control usability, 10–100% opacity range, capture exclusion, and accessible in-app/tray status. Record the user review and explicit UI-lock decision in DEVELOPMENT_GUIDE.md.

## UI mock data

Keep the current populated History SVG rows visibly fictional and consistent with approved record fields: start timestamp/time zone, duration, model, capture source, and operational event timeline. Keep the empty-state sample empty. Model choices come from the developer-maintained catalog; API key illustrations remain masked and contain no usable credential. Phase 2 may add deterministic synthetic session/error examples only. Do not use real user activity, transcripts, captured screen content, audio, or secrets.

### Phase 2 deterministic mock fixtures (Chunk 2A)

- `src/DeskMate.Domain/MockCatalog.cs` is the deterministic UI-only catalog. It contains **Example Provider A** (`example-provider-a`) with **Aster Guided** (`example-a-guided`; adjustable Extended Thinking at Low/Medium/High, Low default), and **Example Provider B** (`example-provider-b`) with **Birch Guided** (`example-b-guided`; no adjustable Extended Thinking control). These are fictional labels and identifiers, not supported services or endpoints. No model is preselected; the user-facing Model and Settings controls share the same selected model state and preserve the selected model's thinking level.
- The shared in-memory settings defaults are Capture source **Window**, theme **System**, close behavior **Hide to tray**, shortcut **Ctrl + Alt + G**, and session icon opacity **100%** (clamped to **10–100%**). Model, Capture, and Settings entry points update the same canonical mock state. No preference is persisted and the shortcut is not registered with the OS.
- `src/DeskMate.Domain/MockHistory.cs` anchors examples at **2026-11-30 12:00 UTC**. Fictional record `mock-session-2026-11-28-a` runs 2026-11-28 09:15–09:42 UTC, timezone `Asia/Kolkata`, 24 minutes cumulative Active, model `example-a-guided`, capture kind Window; events are activation, connection success, capture start, interruption, resume, and end. Record `mock-session-2026-11-21-b` runs 2026-11-21 16:05–16:18 UTC, timezone `America/Los_Angeles`, 13 minutes cumulative Active, model `example-b-guided`, capture kind FullScreen; events are activation, connection success, capture start/stop, and end. Both mock History rows represent sessions that reached Active. The operational schema has only UTC timestamps, timezone ID, duration, model/capture identifiers, and lifecycle enums; it has no transcript, screenshot, audio, key, prompt/response, or window-title fields.
- History retention uses the record end time: keep records whose UTC end timestamp is on or after `now - 90 days`, and expire records before that cutoff. Fixtures and the anchor are fixed for repeatable tests; the empty History mock remains empty.

## UI review package

The owner has approved the palette, Inter primary typeface, 16:9 window ratio, shared title/header composition, and default close-to-tray behavior. Phase 1–3 implementation/source review now covers the shared shell and tokens; Home, Model, Capture, History, Settings, About; installer steps 1–6; tray preview; provider disclosures; session/recovery states; Settings interactions; overlay/unavailable fallback; and the accessibility/scaling matrix below. Phase 2/3 remain mock-only. UI lock requires owner review of every screen/state, responsive behavior, copy, data policy, and unresolved decisions; no functional integration starts until explicit overall UI approval.

## Approval state

**Awaiting user review.** Some UI foundations are owner-locked as listed above, but the complete UI is **not locked**. The 2026-12-01 source/layout audit is recorded in [Phase 3C accessibility and scaling audit](DESIGN.md#phase-3c-accessibility-and-scaling-audit-2026-12-01); it is not a manual desktop rendering sign-off. The available Windows UI automation bridge failed to connect, so review at 1280×720/100%–150%, real keyboard traversal/focus, overlay host compatibility, and capture exclusion remain unverified. Review final `COPY.md`, History application-identity policy, draft Terms/legal fields, placeholder destinations, prompt input modality, and reduced-motion preference support. Record the owner's explicit approval of the complete screen/state set in `DEVELOPMENT_GUIDE.md` before any functional work begins.
