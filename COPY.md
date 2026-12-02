# DeskMate UI Copy Deck


> [Overview](./README.md) · [File index](./PROJECT_MAP.md) · [Canonical rules](./DeskMate_Context.md) · [Active phase](./DEVELOPMENT_GUIDE.md)
>
> **Related docs:** [Contributing](./CONTRIBUTING.md) · [Security](./SECURITY.md) · [Design](./DESIGN.md) · [UI context](./RESOURCES/UI/deskmate_ui_context.md) · [Draft Terms](./TERMS.md) · [API contracts](./API.md) · [Architecture](./ARCHITECTURE.md) · [Tasks](./TODO.md)


> **Baseline:** `v0.1.0` · Phase 3 — UI states and accessibility (Awaiting user review; mock-only) · owner-locked C#/.NET 10 LTS + Avalonia 12.2 core. Phase 0 Windows x64 build/publish, `win-arm64` cross-publish, and host Win32 binding smoke checks passed; the Windows floor is build 26100+ on an actively serviced Windows 11 release. Approved Avalonia package versions are pinned. `live_desktop.py` remains a user-tested prototype only; its runtime/security/portability are unverified and reuse is not approved.

**Status:** Skeleton; copy is not yet approved. Use [`DeskMate_Context.md`](DeskMate_Context.md) for product rules and [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md) for the phase gate. Screen assets link to their copy sections through the [`DESIGN.md` crosswalk](DESIGN.md#screen-to-copy-crosswalk). Do not treat placeholder labels as final copy.

## Approved terms and fixed labels

- Product name: **DeskMate**
- Required capture shortcut: **Ctrl + Alt + G**
- Provider/model labels and descriptions come from the supported catalog exposed by reviewed provider plug-ins shipped with DeskMate; do not hardcode Gemini as the only provider or imply user-installed plug-ins in the MVP.
- Installer **Finish** completes setup and automatically launches DeskMate for its first run. The initial version uses clearly marked example.com placeholders for About links; replace them before public release.
- Audience confirmation: “I confirm I am 18 years or older.” Do not request a date of birth for this confirmation.
- T&C gate: show the scrollable DeskMate Terms & Conditions in setup step 2. **I Accept** confirms the user is at least 18 and accepts the current Terms revision; **Decline** exits setup. The T&C page is not shown as a modal in the installed app.

<a id="copy-provider-disclosure"></a>
### Provider disclosure copy rules

- Use provider-neutral wording for shared controls, with provider/model names and verified policy details filled from the reviewed catalog. Do not make the product sound tied to one vendor or imply support for arbitrary APIs.
- Show the full provider-specific disclosure popup in `RESOURCES/UI/session-provider-disclosure-refined-sample.svg` the first time the user uses each provider/model under the current policy context. Name the receiving provider/model, selected source/modalities, known tier/region, relevant data use/retention/human review and billing, and current provider terms/privacy/pricing. If the tier cannot be verified, use the conservative notice. After confirmation, store a local acknowledgement keyed by stable provider/model IDs and disclosure revision/context; never store account identity or credentials, and invalidate that provider's receipts when its key is replaced. On later sessions with unchanged context, skip the popup and show a concise non-modal summary with the current recipient/source/modalities, then require explicit **Confirm & Start Session** before sending. Re-show the full popup if provider/account, tier/region, or reviewed policy changes materially.
- Repeat-session summary copy: `Sending to {provider} · {model} · {selected source} · Microphone {On/Off}.` Keep the applicable short data-use/billing note and provider-terms link visible with **Cancel** and **Confirm & Start Session**; this is an inline Home preflight state, not a modal popup.
- DeskMate's Terms must say that some providers, including some free or trial plans, may use inputs and responses to train models or improve services. Provider practices differ; never present this as true of every provider or plan. Re-check each provider's official terms and render its current details in the pre-session disclosure.
- Do not describe DeskMate as automatically compliant, fully private after transmission, or “safe for all data.” Do not promise provider-side deletion or retention behavior unless current terms support that exact statement.
- Acceptance of the DeskMate Terms is not consent to capture or transmit. A session requires source selection, the provider-specific disclosure confirmation, explicit start, and required OS consent. No screen/audio content is sent during setup or key validation.

## Screens and copy to approve

<a id="copy-home-actions"></a>
### Home session action states

- Proposal in `RESOURCES/UI/launch-screen-refined-sample.svg`: primary action **Start Session**. Keep the existing black capsule shape and color.
- The Home **Quick Start** card opens the **Model** section at default-model selection. Its label/subtitle is “Quick start” / “Choose the default model.” This navigation alone does not connect to the provider or start a session.
- The Home **Keyboard shortcut** card opens **Settings**, brings the **Keyboard shortcut** card into view, and focuses its **Edit** button. In the main window, Back/Forward navigation uses mouse XButton1/XButton2, Alt + Left/Right, or BrowserBack/BrowserForward. **Ctrl + Tab / Ctrl + Shift + Tab** cycles Home → Model → Capture → History → Settings → About; **Ctrl + 1–6** jumps directly to the corresponding tab; and **Ctrl + ,** opens **Settings**. **Escape** dismisses layers in priority order (active modal -> shortcut recorder -> open dropdown -> History inspector); **Up / Down / Home / End** traverse History rows; and **Left / Right** navigate the segmented Appearance and Session icon color controls. Keyboard navigation shortcuts do not intercept typing in a focused text field or shortcut recorder. These are local navigation behaviors and do not register system hotkeys.
- The Home **Recent Activity** card opens the **History** section. Its subtitle is “View sessions in History.” When there are no records, it retains the **No sessions yet** empty-state cue.
- State variants in `RESOURCES/UI/launch-session-states-refined-sample.svg`: `Idle` (**Start Session**), `Connecting` (**Connecting…**, indeterminate progress, and a separate **Cancel** action), and `Active` (**Stop Session**, stop-square icon, and a count-up active-time timer at the far right). `session-active-guidance-refined-sample.svg` shows the same Home section scrolled below its support cards to the full-width guidance panel; it is not a separate route and does not repeat the Stop Session control. Recoveries are shown in `session-recovery-states-refined-sample.svg`.
- Start order: preflight model/key/capture support → for Capture a Window, choose one app window in the Windows system picker; for Capture full Screen, automatically target the Windows Main monitor with no monitor chooser and obtain OS programmatic-capture consent → obtain any optional microphone permission at use time → show the full provider popup only for a first use or materially changed policy context; otherwise show the concise non-modal per-session summary → require **Confirm & Start Session** → connect provider → start capture and send only when both are ready. Do not add a duplicate in-app screen-consent prompt. If Main-monitor targeting or OS access fails, do not connect/capture; offer Retry or return to source selection. Initial cancellation returns Home/Idle; cancelling source reselection during recovery returns to Interrupted. No content is sent before explicit confirmation.
- Start the timer and show `Active` only when the provider is connected and capture has started. The timer counts upward and measures active time; pause it during `Interrupted`. If optional microphone access is denied, offer screen-only only when supported, with the user's explicit choice and an updated disclosure. Do not show fabricated percentages.
- **Cancel** during an initial connection attempt closes the partial transport, releases the selected source, and returns to Idle. During recovery, Cancel or a failed retry returns to Interrupted with the existing History record and paused timer preserved. Initial connection failures show **Retry** / **Cancel**, with no timer or History row until Active.
- Once Active, show provider-generated text guidance in Home's **Session guidance** panel below the support-card row in the same scrollable Home section. Scrolling to it does not navigate away from Home or duplicate the single Stop Session control. Guidance never operates another application. Keep responses transient in memory for the current session; do not write prompt/response content into History or logs.
- `Ctrl + Alt + G` starts in Idle, cancels while Connecting, and stops the logical session while Active or Interrupted. The in-app **Stop Session** button also stops it. Minimize never stops a session. With default **Hide to tray**, X hides the window while the connection, sharing, timer, guidance generation, and overlay continue; reopening restores the same session. X with **Close the application**, or tray **Exit DeskMate**, stops/cancels work, releases resources, and exits.
- During a provider disconnect or capture loss after Active, stop media producers, clear queued frames, pause active-time, hide the overlay, and show `Interrupted`. Do not reconnect, replay, or switch sources automatically. Offer **Retry & Resume** or **Choose Source** and **Stop Session**; if source choice/access is cancelled or retry fails, remain Interrupted. Retry Full Screen targets Main automatically; it never opens a monitor chooser. A changed source/modality requires an updated non-modal per-session summary and fresh confirmation; show the full popup only if the provider/model policy context is new or materially changed. Preserve the logical session and History record until the user explicitly stops/exits.
- Create a History row only after the session first becomes Active; record UTC start/end, timezone, model, capture mode, cumulative Active time excluding interruptions, and safe lifecycle/error codes. Do not store prompts, responses, media, keys, or raw exceptions.
- All states are UI proposals only. No provider connection, capture, permission, lifecycle, or live timer is wired in this phase.
- The provider disclosure in `RESOURCES/UI/session-provider-disclosure-refined-sample.svg` uses fictional data. **Confirm & Start Session** is an explicit user action, not a legal guarantee or provider connection implementation.
- Active-session overlay proposal: show the DeskMate app mark (`White` default light `#FAFBFD` surface + black `DeskMateIconBlack.svg` mark + green active dot, or `Black` dark `#1B1E24` surface + white `DeskMateIconWhite.svg` mark + green active dot) as a small static indicator at the top-right of the selected app/display by default, below the app's caption controls, only if that app permits it. Never bypass host-app restrictions or force an overlay over banking/exam software, secure desktops, protected content, or any incompatible app. If DeskMate cannot display/verify the icon, show the non-modal **Overlay unavailable in this app** notice inside DeskMate, without stealing focus or popping over the host; if DeskMate is hidden to tray, retain status there and show the notice on next open. The user can drag the icon anywhere within the active display's usable area; clamp the full scaled tile on-screen and remember its position. Keep the window icon-sized so only the icon's footprint can cover app content; dragging stays unowned and must not activate DeskMate. Show it only while the session is truly Active; remove it for connecting, interrupted, stopped, or failed states. The app and tray expose accessible session status. Customize the floating icon from Settings → **Session icon** (`"Opacity 100% · Size 100% · White"`), which opens the **Session icon** modal containing **Opacity** (`10%–100%`, default `100%`, never below `10%`), **Size** (`75%–150%`, default `100%` around a `56×56` base), and **Icon color** (`White` default / `Black`). Show a temporary non-activating floating desktop overlay preview while adjusting when idle (pausing auto-hide while dragged and closing shortly after adjustment settles without starting a session or capture); during an active session, update the existing live overlay continuously without spawning a duplicate window. The mark is intended as local UI and must not be sent in shared frames; capture exclusion requires Windows-path verification before implementation. Future animation idea only: show a listening state while the user speaks and a sleeping/resting state after one minute without speech; no animation is in v1.
- Overlay-unavailable copy: **Overlay unavailable in this app** — “DeskMate can't show its floating icon above this app, so it won't force the overlay. Your session is still active. Check DeskMate or the system tray for status.” Show it non-modally inside DeskMate; do not steal focus or place a popup over the host application. If DeskMate is hidden to tray, show the message when the user next opens it.
- Overlay right-click context menu labels (`SessionOverlayWindow`, in order): **Open DeskMate**, **Stop Session**, separator, **Close DeskMate**. **Open DeskMate** and **Stop Session** align cleanly with Home/shell recovery controls (`Stop Session` is disabled during idle Settings preview and while `Stopping`); **Close DeskMate** aligns with [`TrayMenuPreviewWindow`](src/DeskMate.App/Views/Previews/TrayMenuPreviewWindow.axaml)'s **Open DeskMate**, **Settings**, and **Exit DeskMate** preview actions via the same unconditional application exit behavior.

<a id="copy-history"></a>
### History

- Samples: `RESOURCES/UI/history-empty-state-refined-sample.svg` (no records) and `RESOURCES/UI/history-populated-state-refined-sample.svg` (fictional records). In the Phase 3 interactive UI, Populated opens as a clean full-width session list (`"Select a session to inspect its timeline"`) with `SESSION`, `MODEL`, `CAPTURE`, `DURATION`, and `STARTED` columns, and reveals the right-hand detail inspector on demand when a session row is selected (displaying `Completed` or `Interrupted & resumed` status, localized time range, `ACTIVE TIME`/`MODEL`/`CAPTURE` tiles, `OPERATIONAL TIMELINE` with `+mm:ss` offsets, and `"Click selected row again or press Esc to close"` alongside `×` Close). Both empty and populated panels carry the shared `"90-day retention · operational events only, no transcript or captured media"` footer. **Status: proposal only.**
- History records each session's exact start date/time with timezone, cumulative Active duration (excluding interruptions), model used, and timestamped essential lifecycle events (start/end, connection result, capture start/stop, interruption/retry, and safe errors). Keep logs operational; do not record API keys, prompts/responses, captured screen content, audio, or interaction payloads. Retain records for **90 days**, then remove them automatically. Do not provide user delete or export controls. Keep fictional rows only in the populated-state sample; do not add them to the empty-state mock.
- Proposed empty-state copy: “No sessions yet”; “Start a session, and it will appear here after it ends.” No records are included in the sample.

<a id="copy-about"></a>
### About

- The About sample shows the installed app version, **Check for updates**, **Buy me a coffee**, developer social destinations, and the DeskMate website.
- The About sample shows `v0.1.0`. The Python prototype reads its numeric version from the root `VERSION` file and safely falls back to `0.1.0`; the installed .NET app must derive its About/tray/CLI display and packaging metadata from that same file through generated build metadata, never from hardcoded display strings. The SVG is still a static mock. Use clearly marked `https://example.com/` placeholder destinations for the initial build; replace them before public release. Updates are manual: checking is user-initiated, and the user chooses whether to download/run an update. Never silently download or install an update. Developer support/donations are optional and do not unlock provider usage or core features.

<a id="copy-close-behavior"></a>
### General close-button behavior

- Settings offers **Hide to tray** (pre-selected default) and **Close the application** as clean single-line options without a literal `"Default"` label in the dropdown list. During Active, Hide to tray hides only the window; sharing, the session timer, assistant response generation, tray status, and the floating icon continue. Reopening restores the same session. **Close the application** stops/cancels session work, releases resources, and exits DeskMate. Tray **Exit DeskMate** does the same regardless of the preference. **Minimize** never stops a session.

<a id="copy-shortcut-setting"></a>
### Keyboard shortcut setting

- The Settings screen shows the current global session shortcut (`Ctrl + Alt + G`) with one **Edit** button.
- Activating **Edit** enters a focused shortcut-recording state. `Ctrl + Alt` are preconfigured; DeskMate waits for one additional non-modifier key only while this state is active. Stop recording immediately after that third key is captured and apply a valid new shortcut immediately; unregister and replace the old DeskMate shortcut. Accept only **Ctrl + Alt + one additional key**. Check for conflicts first; preserve current assignments and the current DeskMate shortcut if registration fails, explain the conflict, and let the user try again. Do not silently replace or disable another application's shortcut, and do not monitor unrelated typing outside this state.
- The recording state is illustrated in `RESOURCES/UI/settings-shortcut-recording-refined-sample.svg`. Its copy communicates immediate replacement on success and preservation of the current binding on conflict. The UI sample does not register a system hotkey.

<a id="copy-appearance"></a>
### Appearance

- In `RESOURCES/UI/settings-consolidated-refined-sample.svg`, **System** is the selected default theme. Light and Dark remain available choices. Keep Appearance limited to theme selection. Separate from Appearance, the bottom-right **Session icon** card displays live summary copy (`"Opacity 100% · Size 100% · White"`) and opens the **Session icon** modal containing **Opacity** (`10%–100%`, default `100%`, 10% visual floor), **Size** (`75%–150%`, default `100%`), and **Icon color** (`White` default / `Black`); adjusting any option shows a temporary non-activating floating desktop preview when idle (without starting a session or capture), updates the active overlay live during a session, and persists the final values. **Status: mock-only proposal.**

<a id="copy-model-capture-defaults"></a>
### Default model and capture source

- The Settings **Default model** dropdown mirrors the current developer-maintained provider/model catalog shown in Model; changing the default in either place updates the other. Do not mandate a Gemini default; allow a user-selected default from supported entries.
- Where a model supports adjustable reasoning, **Low** defaults. Selecting that model opens its supported level choices and a provider/model-specific warning if higher settings can increase usage. Do not show Gemini-specific controls for other models.
- The Settings **Default capture source** dropdown uses **Capture a Window** and **Capture full Screen**, matching the Capture section. **Capture a Window** is selected by default. Choosing a default does not start capture or grant OS permission.
- Phase 2 fictional catalog labels are **Aster Guided** from **Example Provider A** (adjustable Extended Thinking at Low / Medium / High, Low default) and **Birch Guided** from **Example Provider B** (no adjustable Extended Thinking setting). Label them as mock examples; they do not imply provider availability. Do not preselect a model. The default-model control mirrors the Model selection and preserves its thinking level; Capture mirrors the Settings capture-source selection.

<a id="copy-installer-welcome"></a>
### Welcome / installer

- T&C step: `RESOURCES/UI/setup-terms-and-conditions-refined-sample.svg` represents the single scrollable Terms screen. Keep the stepper label **T&C**, page heading **Terms & Conditions**, and the bottom actions **Decline** at left and **I Accept** at right. Clicking **I Accept** is the explicit action that records acceptance of the current `TERMS.md` revision and confirms 18+; do not add duplicate checkboxes. **Decline** exits before app files are installed, a provider key is validated, or OS permissions are requested. Acceptance does not authorize screen/audio sharing. The installed Home screen never shows this T&C window. **Status: mock-only; `TERMS.md` is a draft requiring legal review before release.**
- The scrollable Terms text must state that some providers, including some free or trial plans, may use submitted content and model responses to train models or improve services. State that practices vary by provider, model, endpoint, plan, region, account settings, and time; do not claim all providers train on user content. Tell users to read the provider's current terms and avoid sensitive/confidential content unless they have confirmed the provider's practices. Keep the provider-specific session disclosure separate from setup acceptance.
- Terms should accurately distinguish no DeskMate-operated remote collection from local app state and provider processing: no MVP analytics, telemetry, crash upload, or session-content upload to maintainers; settings, acceptance receipt, and limited session metadata may be stored locally; selected content is sent directly to the chosen provider after explicit in-session confirmation. Verify these statements against the released build.
- Require an 18+ confirmation before setup continues. Do not collect or store a full birth date. Make clear that some providers may have stricter age, account, region, or use rules.
- Install per user without administrator elevation by default, at `%LocalAppData%\Programs\DeskMate`; allow the user to choose another destination in the installer.
- The sequence uses Continue, I Accept, Continue, Skip & Continue, Continue, and Finish across the six steps. On the API-key step, leaving the field blank and choosing **Skip & Continue** continues setup without a credential; if a key is entered, validate it before storing it and continuing. Decline at T&C exits setup.
- Finish-step proposal in `RESOURCES/UI/setup-finish-refined-sample.svg`: “Setup complete”; “Click Finish to complete setup and open DeskMate for the first time.” Action: **Finish** completes setup, closes the wizard, and launches the installed app. Explicitly avoid claiming the assistant is ready if the API key is absent or permissions were declined. **Status: proposal only; copy not approved.**

<a id="copy-api-key-setup"></a>
### API key setup

- Proposal in `RESOURCES/UI/setup-api-key-refined-sample.svg`: supported-provider selector and generic masked API-key entry. User chooses a provider and enters that provider's own key. Secure-storage message: “DeskMate stores this key in your operating system’s secure credential store. It is not written to app settings or logs.” **Status: proposal only; copy not approved.** Leave the field blank and **Skip & Continue** advances without setting up a credential. If non-empty, validate before secure storage and continue only on success; after a failure the user may correct or clear the field to continue without a key. The single **Skip & Continue** action handles both paths. The field remains masked with no reveal control; validation failure stays on this step with an inline recovery message.
- Setup may configure one provider key; Settings → **Set up API key** opens the multi-provider key manager popup (evolving `RESOURCES/UI/settings-api-key-setup-dialog-refined-sample.svg`). Its primary list displays all configured reviewed providers with safe non-secret status/mask badges (never raw key characters or length) plus **Edit** and **Remove** actions (reminding the user to revoke removed keys directly in the provider's dashboard), or an empty state (`No API keys configured yet`) with **Add API key**. Its in-place Add/Edit form shares the installer's provider selector (locked when editing an existing key), masked key field, security/validation messages, and rejection rules without overwriting unrelated provider keys. A missing credential blocks session preflight before any capture picker or OS permission request; **Set up API key** opens the manager modal directly to the missing provider's Add form (with Back to the list and Cancel returning to Home Idle) and does not create History until the credential is valid. Provider selection and key-help destinations come from the maintained catalog/plug-in metadata shipped in the official release; do not imply all market APIs are already integrated.
- Validate the key before secure storage; malformed or rejected keys must not be stored. Show the same disclosure in installer and Settings: “The selected provider receives the key for validation; any possible charge is shown first.” The request sends no screen, audio, or user prompt. Reject malformed/control input, never execute pasted text as a script, and never log the secret. Canceling Settings API setup leaves existing credentials unchanged.

<a id="copy-model-selection"></a>
### Model selection and assistant behavior

- The initial version lists supported models only. There are no assistant modes. DeskMate provides guided instructions and explanations and does not take actions or operate other apps.
- Model-card descriptions are capability-based and provider-neutral. Vision is required for a screen-guidance model; live audio, reasoning levels, and streaming vary by model. Keep any supported reasoning choice in that model's dialog, not in an assistant-mode selector.

<a id="copy-capture-privacy"></a>
### Capture and privacy

- **Capture a Window:** Starting or recovering with Window mode opens DeskMate's in-app window picker (`"Choose a window to share"` — `"Select an open application window to lock for this session."`, showing an optional 1-click `"Current window"` / `"Share current window"` quick-action bar when invoked via global shortcut from a third-party app, live 16:9 thumbnails, app icons, `"Minimized"` placeholders, `"No open application windows found"`, `"Refresh"`, `"Cancel"`, `"Share window"`, and bottom isolation hint `"Select a window above — once shared, DeskMate locks capture to that window only."` -> `"Selected: {Title} · DeskMate locks capture to this window only."`). While an active `Window` session runs, `HomeView`'s `Session guidance` panel displays `"Locked to this window only — DeskMate cannot access other windows during the session."` If the chosen window closes or changes PID mid-connect before becoming active, Home shows `"Selected window unavailable"` — `"The chosen window closed or changed before the session connected. No other window or screen was captured."` (`Choose Source` / `Cancel · Home`) with zero fallback to another window or screen. Window titles and process names appear only for selection preview and disclosure/status labels and are never persisted to History or `settings.json`. Under **Capture a Window** in Capture, the persisted checkbox `"Switch to shared window after selection"` (`FocusSharedWindowOnStart = true` default) lets users choose whether to focus the selected window automatically on session start or remain on their current working app.
- **Capture full Screen:** automatically shares only the Windows Main monitor (primary display), even when multiple monitors are connected, skipping any monitor-selection dialog (no secondary-display fallback).
- Selecting a capture source in Capture updates the shared default shown in Settings, and changing it in Settings updates the Capture page indicator. The default is Capture a Window. In the Phase 3 desktop view, the subheader status pill shows `"Capture is off"` (or `"Capture active"` while a mock session overlay is active), each card compares `"Capture a Window"` (`"One window"` schematic preview, `"At session start, choose from open app windows."`) against `"Capture full Screen"` (`"Main display"` schematic preview over two balanced panes, `"Main is targeted automatically; no monitor chooser."`) using tonal `"✓ Default"` vs. outlined `"Set as default"` actions, and the bottom notice reminds users that `"The Default badge matches Settings; choosing a mode here updates that setting too. Window opens the app picker; Full Screen requests OS capture consent."` Selecting a source does not start a session or sharing.
- In recovery source reselection (`SourceSelectionPanel`), `"Capture a Window"` displays `"Select Continue to choose an open application window to share."` and `"Capture full Screen"` displays `"Automatically targets the Windows Main monitor (primary display) with no monitor chooser."`
- Live video frame capture (`Windows.Graphics.Capture`) and OS permission prompts remain gated until UI lock. If the picker is cancelled, initial startup returns to Idle without capture, provider content, a timer, or a History row; during recovery, cancellation returns to Interrupted and preserves the existing record. Never offer a secondary monitor as a fallback. Request optional microphone access only when selected, at use time; never imply a permission is granted before OS confirmation.
- During an initial Connecting state, show indeterminate progress and **Cancel**; cancellation or connection failure releases partial resources and returns to Idle. During recovery, cancellation or failure returns to Interrupted with its History record and paused timer preserved. After Active, provider disconnect or capture loss pauses active-time, stops producers, clears queued content, and offers explicit recovery. Do not auto-reconnect, switch source, or send buffered content.
- Before sending content, show provider-specific data-use/recipient disclosure and require **Confirm & Start Session**. The current disclosure, active-session, and recovery copy is represented by the focused session UI samples; implementation remains gated on UI lock.
- Never imply capture is active in mock-only UI or after a denied permission.
- Show `RESOURCES/UI/session-provider-disclosure-refined-sample.svg` once on first use of a provider/model under the current policy context. Identify the provider/model, recipient, selected window/display, enabled modalities, user prompts/responses, known tier/region, relevant data-use/retention/human-review and billing, and current terms/privacy/pricing links. For later sessions with unchanged context, show a concise non-modal summary of current recipient/source/modalities and applicable policy, and ask for explicit confirmation before sending. Re-show the full popup if provider/account, tier/region, or reviewed policy context materially changes. If tier is unknown, say so and show conservative policy details. Do not say content remains local after transmission.
- A DeskMate Terms acceptance is separate from provider-specific session consent and OS capture/microphone consent. Keep screen/audio content blocked until each applicable step succeeds.
- Gemini unpaid/free-tier disclosure must state that submitted content and responses may be used to improve/develop Google products and machine-learning technologies, and may be processed by human reviewers; warn against submitting sensitive, confidential, or personal information. Link to the current [Gemini API Additional Terms](https://ai.google.dev/gemini-api/terms). Use these exact distinctions rather than a generic “data trains models” claim. Apply equivalent provider-specific copy for every other catalog entry.
- Current Gemini terms say Gemini API/AI Studio are for professional/business purposes and not consumer use; an 18+ age confirmation is not enough to establish eligibility. Do not present Gemini as available for the planned app until provider terms are reviewed against the exact desktop BYOK product and use case.
- For Gemini Paid Services, explain that prompts/responses are not used to improve products but are logged for a limited period for service safety/security and legal needs. Never say content is never stored or processed. Apply the relevant regional/tier terms and show a conservative notice when DeskMate cannot establish the tier.
- If DeskMate cannot verify the user's provider tier, show a conservative disclosure and ask the user to confirm their tier/terms before sharing; never assume a paid tier.

<a id="copy-errors-status"></a>
### Errors, empty/loading states, and in-app status messages

Create approved copy for each case in [`DeskMate_Context.md`](DeskMate_Context.md#11-standard-app-expectations). Each error needs a plain-language cause and a useful recovery action. Do not include secrets or private screen contents in copy, logs, or status messages. OS desktop / Windows Action Center push notifications remain out of the MVP (and [`DeskMate_Context.md`](DeskMate_Context.md#11-standard-app-expectations) prohibits OS notification permissions/services); distinct from OS notifications, DeskMate uses lightweight, non-blocking in-window confirmation toasts (`ToastOverlay`, ~2.4s) inside `MainWindow` for user-initiated preference changes (`"Default model updated"`, `"Default capture mode updated"`, `"Shortcut updated to …"`, `"API key saved"`, `"API key removed"`, `"Session icon settings updated"`) and an active-session close guard (`"End active session and exit?"` — `"A session is currently active. Closing DeskMate will end the session."` with **Cancel** / **End session & exit**) when exiting via `Close the application` during an Active or Connecting session.

#### Session error catalog

These messages are UI proposals; Phase 3 uses only deterministic mock failures. Safe codes contain no provider payloads, key material, or captured content.

| Safe code | Cause shown to the user | Message | Recovery action |
|---|---|---|---|
| `SESSION_MODEL_REQUIRED` | No default model is selected. | “Choose a model before starting a session.” | **Choose Model** opens Model. |
| `SESSION_CREDENTIAL_REQUIRED` | No provider credential is available. | “Set up a provider key before starting.” | **Set up API key** opens the API key manager modal; preflight stays Idle and no source picker opens. |
| `SESSION_SOURCE_UNAVAILABLE` | The selected source cannot be created or is no longer available. | “Screen access isn’t available. No session was started.” | **Try Again** or return to source selection. During recovery, retain Interrupted and offer **Choose Source**. |
| `SESSION_PERMISSION_DENIED` | The user cancelled or denied the applicable OS request. | “Access wasn’t granted. No session was started.” | **Try Again** or return to source selection; do not imply access was granted. |
| `SESSION_CONNECT_FAILED` | The provider connection failed before the session became Active. | “DeskMate couldn’t connect. No session was started and nothing was shared.” | **Retry** / **Cancel · Home**. Recovery retries that fail remain Interrupted. |
| `SESSION_PROVIDER_DISCONNECTED` | The provider disconnected after Active. | “Connection interrupted. Your session is paused.” | **Retry & Resume** or **Stop Session**. Active time stays paused until an explicit successful resume. |
| `SESSION_CAPTURE_SOURCE_LOST` | The selected window closed, changed PID, or capture stopped. | Active loss: “Capture stopped because the selected source is unavailable. Your session is paused.” Initial connecting loss: **Selected window unavailable** — “The chosen window closed or changed before the session connected. No other window or screen was captured.” | Active loss: **Choose Source** or **Stop Session**; Initial connecting loss: **Choose Source** or **Cancel · Home** — zero automatic fallback to another window or screen. |
| `SESSION_RECOVERY_CANCELLED` | The user cancelled source selection or a retry while Interrupted. | “Recovery was cancelled. Your session is still paused.” | Keep the existing session and paused active time; let the user retry, choose a source, or stop. |

<a id="copy-updates-registry"></a>
### Planned copy: Updates & Remote Provider Registry

**Status:** **Active mock UI copy in `v0.1.0` (awaiting UI-lock approval; zero live HTTP/network backend).** Paired with [`./DESIGN.md`](./DESIGN.md#planned-ui-states--updates--remote-provider-registry) and [`./DEVELOPMENT_GUIDE.md`](./DEVELOPMENT_GUIDE.md#planned-0-distribution--extensibility-architecture-phase-45-blueprint). Phase 5 checksum verification failure copy remains reserved until `RemoteModelCatalogService` is wired.

Active mock UI update states (`AboutView`):

- `Check for updates` / `Checking...`
- `Checking for updates...`
- `DeskMate is up to date`
- `Update available (vX.Y.Z)` / `Download` / `Release notes`
- `Try again`
- `Couldn't check for updates. Check your internet connection and try again.`

Active mock UI model registry labels & toasts (`ModelView`):

- `Installed` | `Browse`
- `Download`
- `Downloading...`
- `Update` / `Update available`
- `Remove` (`Remove provider`)
- `Offline — showing cached providers`
- In-window `ToastOverlay` confirmations: `"Provider installed"`, `"Provider updated"`, `"Provider removed"`

Reserved for Phase 5 hash-verification wiring:

- `Verification failed — package did not match expected checksum`

All update and registry feedback stays strictly in-window as card status or in `ToastOverlay`. Never create Windows OS toast notifications.

<a id="copy-installer-finish"></a>
### Installer finish

- One **Finish** action completes the installer, closes setup, and launches the installed application to Home for the first time.
- The installed app's Close behavior is owner-confirmed: default X hides to tray and preserves the running process, shortcut, and any active session; selecting **Close the application** in Settings makes X stop/cancel work, release resources, and exit. Tray **Exit DeskMate** always stops/cancels work and exits. Installer-cancel consequences remain to be decided before wiring. Do not add separate Launch, Exit, or Help buttons to the current mock.
- About, HomeView, provider-disclosure, and support destinations currently use clearly marked `https://example.com/` placeholders in [`AboutView.axaml`](src/DeskMate.App/Views/AboutView.axaml), [`ProviderDisclosureDialog.axaml`](src/DeskMate.App/Views/Dialogs/ProviderDisclosureDialog.axaml), and [`MockSessionCoordinator.cs`](src/DeskMate.Application/Session/MockSessionCoordinator.cs) until owner and reviewed provider URLs are supplied; replace all three locations before public release.

## Review record

| Date | Screen/flow | Copy changes | Approval |
|---|---|---|---|
| — | — | No UI copy has been reviewed yet. | Pending |

## Phase 3C accessibility copy review (2026-12-01)

- Status, selection, validation, permission, and overlay-unavailable feedback remains expressed in words; semantic icons and color are supporting cues. Small tertiary and placeholder-link text use the accessible text variants recorded in `DESIGN.md`.
- No new product copy was approved by this audit. Placeholder destinations still use `https://example.com/` and must be replaced before release.
- `TERMS.md` is still a draft, not legally approved. The maintainer/legal entity, contact address, governing law/venue, effective date, and Terms revision remain open; provider eligibility and current provider-specific disclosures still require review. Do not treat the mock installer acceptance or provider disclosures as legal approval.
- The Windows display/accessibility bridge was unavailable, so rendered text clipping, focus-ring visibility, and manual keyboard traversal at 1280×720/100–150% remain pending owner desktop review. See the [DESIGN.md accessibility matrix](DESIGN.md#phase-3c-accessibility-and-scaling-audit-2026-12-01).
