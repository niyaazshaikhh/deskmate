# DeskMate UI Copy Deck


> [Overview](./README.md) · [File index](./PROJECT_MAP.md) · [Canonical rules](./DeskMate_Context.md) · [Active phase](./DEVELOPMENT_GUIDE.md)
>
> **Related docs:** [Contributing](./CONTRIBUTING.md) · [Security](./SECURITY.md) · [Design](./DESIGN.md) · [UI context](./RESOURCES/UI/deskmate_ui_context.md) · [Draft Terms](./TERMS.md) · [API contracts](./API.md) · [Architecture](./ARCHITECTURE.md) · [Tasks](./TODO.md)


> **Baseline:** `v0.1.0` · Phase 3 UI lock approved · Phase 4 active, Milestones 1–5 complete · owner-locked C#/.NET 10 LTS + Avalonia 12.2 core. Phase 0 Windows x64 build/publish, `win-arm64` cross-publish, and host Win32 binding smoke checks passed; the Windows floor is build 26100+ on an actively serviced Windows 11 release. Approved Avalonia package versions are pinned. [`DeskMate.sln`](./DeskMate.sln) is the sole supported implementation; the legacy Phase 0 Python prototype has been permanently removed.

**Status:** Skeleton; copy is not yet approved. Use [`DeskMate_Context.md`](DeskMate_Context.md) for product rules and [`DEVELOPMENT_GUIDE.md`](DEVELOPMENT_GUIDE.md) for the phase gate. Screen assets link to their copy sections through the [`DESIGN.md` crosswalk](DESIGN.md#screen-to-copy-crosswalk). Do not treat placeholder labels as final copy.

## Approved terms and fixed labels

- Product name: **DeskMate**
- Required capture shortcut: **Ctrl + Alt + G**
- Provider/model labels and descriptions come from the supported catalog exposed by installed provider packs. Derive each label from the catalog.
- Installer **Finish** completes setup and automatically launches DeskMate for its first run. The initial version uses clearly marked example.com placeholders for About links; replace them before public release.
- Audience confirmation: “I confirm I am 18 years or older.” Do not request a date of birth for this confirmation.
- T&C gate: show the scrollable DeskMate Terms & Conditions in setup step 2. **I Accept** confirms the user is at least 18 and accepts the current Terms revision; **Decline** exits setup. The T&C page is not shown as a modal in the installed app.

<a id="copy-provider-disclosure"></a>
### Provider disclosure copy rules

- Use provider-neutral wording for shared controls, with provider/model names and verified policy details filled from the reviewed catalog. Do not make the product sound tied to one vendor or imply support for arbitrary APIs.
- **Review provider data use** is the first-use modal. Name the provider and model, recipient, selected source and modalities, known tier and region, relevant data-use, retention, human-review and billing practices, and current terms, privacy and pricing. Use conservative wording when the tier is unverified. The footer actions are **Cancel** and **Confirm & Start Session**. [Dialog XAML](src/DeskMate.App/Views/Dialogs/ProviderDisclosureDialog.axaml)
- The subtitle reads “Review once for this model. Replacing or removing this provider’s key resets the acknowledgement.” **Cancel** leaves the model unacknowledged. Following **Confirm & Start Session**, later starts for the model proceed to Connecting after source selection. [Design](DESIGN.md)
- DeskMate's Terms must say that some providers, including some free or trial plans, may use inputs and responses to train models or improve services. Provider practices differ; never present this as true of every provider or plan. Re-check each provider's official terms and render its current details in the pre-session disclosure.
- Do not describe DeskMate as automatically compliant, fully private after transmission, or “safe for all data.” Do not promise provider-side deletion or retention behavior unless current terms support that exact statement.
- Acceptance of the DeskMate Terms is not consent to capture or transmit. A session requires explicit start, source selection, a saved provider disclosure acknowledgement for the model, and any required OS consent. No screen/audio content is sent during setup or key validation.

## Screens and copy to approve

<a id="copy-home-actions"></a>
### Home session action states

- Proposal in `RESOURCES/UI/launch-screen-refined-sample.svg`: primary action **Start Session**. Keep the existing black capsule shape and color.
- The Home **Quick Start** card opens the **Model** section at default-model selection. Its label/subtitle is “Quick start” / “Choose the default model.” This navigation alone does not connect to the provider or start a session.
- The Home **Keyboard shortcut** card opens **Settings**, brings the **Keyboard shortcut** card into view, and focuses its **Edit** button. In the main window, Back/Forward navigation uses mouse XButton1/XButton2, Alt + Left/Right, or BrowserBack/BrowserForward. **Ctrl + Tab / Ctrl + Shift + Tab** cycles Home → Model → Capture → History → Settings → About; **Ctrl + 1–6** jumps directly to the corresponding tab; and **Ctrl + ,** opens **Settings**. **Escape** dismisses layers in priority order (active modal -> shortcut recorder -> open dropdown -> History inspector); **Up / Down / Home / End** traverse History rows; and **Left / Right** navigate the segmented Appearance and Session icon color controls. Keyboard navigation shortcuts do not intercept typing in a focused text field or shortcut recorder. These are local navigation behaviors and do not register system hotkeys.
- The Home **Recent Activity** card opens the **History** section. Its subtitle is “View sessions in History.” When there are no records, it retains the **No sessions yet** empty-state cue.
- State variants in `RESOURCES/UI/launch-session-states-refined-sample.svg`: `Idle` (**Start Session**), `Connecting` (**Connecting…**, indeterminate progress, and a separate **Cancel** action), and `Active` (**Stop Session**, stop-square icon, and a count-up active-time timer at the far right). `session-active-guidance-refined-sample.svg` shows the same Home section scrolled below its support cards to the full-width guidance panel; it is not a separate route and does not repeat the Stop Session control. Recoveries are shown in `session-recovery-states-refined-sample.svg`.
- Milestone 3 start order. Check the model and key, choose a window in DeskMate’s guarded picker or select Main-display mode, confirm the disclosure if needed, then request Windows programmatic access and start local capture. A denied initial attempt returns to Idle. A denied recovery stays Interrupted.
- Start the timer and show `Active` only when the provider is connected and capture has started. The timer counts upward and measures active time; pause it during `Interrupted`. If optional microphone access is denied, offer screen-only only when supported, with the user's explicit choice. Do not show fabricated percentages.
- **Cancel** during an initial connection attempt closes the partial transport, releases the selected source, and returns to Idle. During recovery, Cancel or a failed retry returns to Interrupted with the existing History record and paused timer preserved. Initial connection failures show **Retry** / **Cancel**, with no timer or History row until Active.
- Once Active, show provider-generated text guidance in Home's **Session guidance** panel below the support-card row in the same scrollable Home section. Scrolling to it does not navigate away from Home or duplicate the single Stop Session control. Guidance never operates another application. Keep responses transient in memory for the current session; do not write prompt/response content into History or logs.
- `Ctrl + Alt + G` starts in Idle, cancels while Connecting, and stops the logical session while Active or Interrupted. The in-app **Stop Session** button also stops it. Minimize never stops a session. With default **Hide to tray**, X hides the window to the Windows system tray (`TrayIcon`) while the connection, sharing, timer, guidance generation, global hotkeys, and overlay continue; reopening (or relaunching DeskMate via single-instance activation) restores the same session. While hidden in the tray, `CaptureSource.FullScreen` global hotkeys start from the background (restoring `MainWindow` only when missing models, missing API keys, or unacknowledged one-time disclosure require user action) and `CaptureSource.Window` opens `WindowPickerDialog` standalone on the active display while keeping `MainWindow` in the tray. X with **Close the application**, or tray **Close DeskMate**, confirms if a session is active/connecting or exits cleanly via `CloseApplicationCompletely()`.
- During a provider disconnect or capture loss after Active, stop media producers, clear queued frames, pause active-time, hide the overlay, and show `Interrupted`. Do not reconnect, replay, or switch sources automatically. Offer **Retry & Resume** or **Choose Source** and **Stop Session**; if source choice/access is cancelled or retry fails, remain Interrupted. Retry Full Screen targets Main automatically; it never opens a monitor chooser. A newly selected source uses the existing model acknowledgement after source selection and any required OS consent. Preserve the logical session and History record until the user explicitly stops/exits.
- Create a History row only after the session first becomes Active; record UTC start/end, timezone, model, capture mode, cumulative Active time excluding interruptions, and safe lifecycle/error codes. Do not store prompts, responses, media, keys, or raw exceptions.
- Milestone 3 uses the session controls and timer with real local screen capture. Provider guidance and microphone access remain future work.
- The provider disclosure in `RESOURCES/UI/session-provider-disclosure-refined-sample.svg` uses fictional data. **Confirm & Start Session** is an explicit user action, not a legal guarantee or provider connection implementation.
- Active-session overlay proposal: show the DeskMate app mark (`White` default light `#FAFBFD` surface + black `DeskMateIconBlack.svg` mark + green active dot, or `Black` dark `#1B1E24` surface + white `DeskMateIconWhite.svg` mark + green active dot) as a small static indicator at the top-right of the selected app/display by default, below the app's caption controls, only if that app permits it. Never bypass host-app restrictions or force an overlay over banking/exam software, secure desktops, protected content, or any incompatible app. If DeskMate cannot display/verify the icon, show the non-modal **Overlay unavailable in this app** notice inside DeskMate, without stealing focus or popping over the host; if DeskMate is hidden to tray, retain status there and show the notice on next open. The user can drag the icon anywhere within the active display's usable area; clamp the full scaled tile on-screen and remember its position. Keep the window icon-sized so only the icon's footprint can cover app content; dragging stays unowned and must not activate DeskMate. Show it only while the session is truly Active; remove it for connecting, interrupted, stopped, or failed states. The app and tray expose accessible session status. Customize the floating icon from Settings → **Session icon** (`"Opacity 100% · Size 100% · White"`), which opens the **Session icon** modal containing **Opacity** (`10%–100%`, default `100%`, never below `10%`), **Size** (`75%–150%`, default `100%` around a `56×56` base), and **Icon color** (`White` default / `Black`). Show a temporary non-activating floating desktop overlay preview while adjusting when idle (pausing auto-hide while dragged and closing shortly after adjustment settles without starting a session or capture); during an active session, update the existing live overlay continuously without spawning a duplicate window. The mark is intended as local UI and must not be sent in shared frames; the floating overlay stays suppressed during live capture until native frame verification passes. Future animation idea only: show a listening state while the user speaks and a sleeping/resting state after one minute without speech; no animation is in v1.
- Overlay-unavailable copy: **Overlay unavailable in this app** — “DeskMate can't show its floating icon above this app, so it won't force the overlay. Your session is still active. Check DeskMate or the system tray for status.” Show it non-modally inside DeskMate; do not steal focus or place a popup over the host application. If DeskMate is hidden to tray, show the message when the user next opens it.
- Overlay right-click context menu labels (`SessionOverlayWindow`, in order): **Open DeskMate**, **Stop Session**, separator, **Close DeskMate**. Live system tray (`WindowsTrayIconHost`) menu labels (in order): **Open DeskMate**, **Start Session** (when idle) / **Stop Session** (when connecting/active/interrupted), separator, **Close DeskMate**. `TrayMenuPreviewWindow` is Debug-only (`#if DEBUG`) and excluded from Release builds.

- The Capture pill shows **Capture active (local)** (or **Capture active · Streaming to {Provider}**). Debug adds frame count, dimensions and kilobytes. Home keeps **Stop Session** available while the floating overlay is suppressed. [Capture status](./src/DeskMate.App/Views/CaptureView.axaml.cs)

<a id="copy-history"></a>
### History

- The app shows **Review sessions from the last 90 days.** Home's **Recent Activity** card shows **No sessions yet**, **1 saved session**, or **{count} saved sessions**. The app uses an in-window warning if it cannot access local History or has to start a new History database after recovery. [History view](./src/DeskMate.App/Views/HistoryView.axaml) · [Home view](./src/DeskMate.App/Views/HomeView.axaml.cs)
- Samples: `RESOURCES/UI/history-empty-state-refined-sample.svg` (no records) and `RESOURCES/UI/history-populated-state-refined-sample.svg` (fictional records). In the Phase 3 interactive UI, Populated opens as a clean full-width session list (`"Select a session to inspect its timeline"`) with `SESSION`, `MODEL`, `CAPTURE`, `DURATION`, and `STARTED` columns, and reveals the right-hand detail inspector on demand when a session row is selected (displaying `Completed` or `Interrupted & resumed` status, localized time range, `ACTIVE TIME`/`MODEL`/`CAPTURE` tiles, `OPERATIONAL TIMELINE` with `+mm:ss` offsets, and `"Click selected row again or press Esc to close"` alongside `×` Close). Both empty and populated panels carry the shared `"90-day retention · operational events only, no transcript or captured media"` footer. **Status: proposal only.**
- History records each session's exact start date/time with timezone, cumulative Active duration (excluding interruptions), model used, and timestamped essential lifecycle events (start/end, connection result, capture start/stop, interruption/retry, and safe errors). Keep logs operational; do not record API keys, prompts/responses, captured screen content, audio, or interaction payloads. Retain records for **90 days**, then remove them automatically. Do not provide user delete or export controls. Keep fictional rows only in the populated-state sample; do not add them to the empty-state mock.
- Proposed empty-state copy: “No sessions yet”; “Start a session, and it will appear here after it ends.” No records are included in the sample.

<a id="copy-about"></a>
### About

- The About sample shows the installed app version, **Check for updates**, **Buy me a coffee**, developer social destinations, and the DeskMate website.
- The About sample shows `v0.1.0`. The installed .NET app derives its About/tray/CLI display and packaging metadata from the root `VERSION` file through generated build metadata, never from hardcoded display strings. The SVG is still a static mock. Use clearly marked `https://example.com/` placeholder destinations for the initial build; replace them before public release. Updates are manual: checking is user-initiated, and the user chooses whether to download/run an update. Never silently download or install an update. Developer support/donations are optional and do not unlock provider usage or core features.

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

- In `RESOURCES/UI/settings-consolidated-refined-sample.svg`, **System** is the selected default theme. Light and Dark remain available choices. Keep Appearance limited to theme selection. Separate from Appearance, the bottom-right **Session icon** card displays live summary copy (`"Opacity 100% · Size 100% · White"`) and opens the **Session icon** modal containing **Opacity** (`10%–100%`, default `100%`, 10% visual floor), **Size** (`75%–150%`, default `100%`), and **Icon color** (`White` default / `Black`); adjusting any option shows a temporary non-activating floating desktop preview when idle (without starting a session or capture), updates the active overlay live during a session, and persists the final values. **Status: mock-only proposal.** The **Developer** card at the bottom of Settings exposes **Allow local unsigned model packs** (`AllowUnsignedLocalPacks`, off by default) strictly for manually staged `.dll` packs in the user's local providers folder, with an explicit warning that local `.dll` adapters run with full app permissions and never bypass remote signature verification.

<a id="copy-model-capture-defaults"></a>
### Default model and capture source

- The Settings **Default model** dropdown mirrors the current developer-maintained provider/model catalog shown in Model; changing the default in either place updates the other. Do not mandate a Gemini default; allow a user-selected default from supported entries.
- Where a model supports adjustable reasoning, **Low** defaults. Selecting that model opens its supported level choices and a provider/model-specific warning if higher settings can increase usage. Do not show Gemini-specific controls for other models.
- The Settings **Default capture source** dropdown uses **Capture a Window** and **Capture full Screen**, matching the Capture section. **Capture a Window** is selected by default. Choosing a default does not start capture or grant OS permission.
- Phase 2 fictional catalog labels are **Aster Guided** from **Example Provider A** (adjustable Extended Thinking at Low / Medium / High, Low default) and **Birch Guided** from **Example Provider B** (no adjustable Extended Thinking setting). Label them as mock examples; they do not imply provider availability. Do not preselect a model. The default-model control mirrors the Model selection and preserves its thinking level; Capture mirrors the Settings capture-source selection.

<a id="copy-installer-welcome"></a>
### Welcome / installer

- The single scrollable **Terms & Conditions** step has **Decline** and **I Accept**. Accepting records temporary Terms and age-confirmation flags for the preview. When bundled Terms are missing, unreadable, or empty, disable **I Accept** and show **Terms unavailable** with instructions to restore `TERMS.md`. **Decline** exits setup. Terms acceptance and session consent are separate. [Installer preview](./src/DeskMate.App/Views/Installer/InstallerWindow.axaml.cs) · [Draft Terms](./TERMS.md)
- The scrollable Terms text must state that some providers, including some free or trial plans, may use submitted content and model responses to train models or improve services. State that practices vary by provider, model, endpoint, plan, region, account settings, and time; do not claim all providers train on user content. Tell users to read the provider's current terms and avoid sensitive/confidential content unless they have confirmed the provider's practices. Keep the provider-specific session disclosure separate from setup acceptance.
- Terms should accurately distinguish no DeskMate-operated remote collection from local app state and provider processing: no MVP analytics, telemetry, crash upload, or session-content upload to maintainers; settings, acceptance receipt, and limited session metadata may be stored locally; selected content is sent directly to the chosen provider after explicit session start with the model’s acknowledgement. Verify these statements against the released build.
- Require an 18+ confirmation before setup continues. Do not collect or store a full birth date. Make clear that some providers may have stricter age, account, region, or use rules.
- Install per user without administrator elevation by default, at `%LocalAppData%\Programs\DeskMate`; allow the user to choose another destination in the installer.
- The sequence uses Continue, I Accept, Continue, Skip & Continue, Continue, and Finish. **Preview API key setup** accepts sample text and clears the masked draft whenever the user leaves the step.
- The implemented finish step says **Setup preview complete**. **Finish** closes the preview and returns to DeskMate.
- Finish-step proposal in `RESOURCES/UI/setup-finish-refined-sample.svg`: “Setup complete”; “Click Finish to complete setup and open DeskMate for the first time.” Action: **Finish** completes setup, closes the wizard, and launches the installed app. Explicitly avoid claiming the assistant is ready if the API key is absent or permissions were declined. **Status: proposal only; copy not approved.**

<a id="copy-api-key-setup"></a>
### API key setup

- Settings labels a Windows credential **Configured · Stored in Windows Credential Manager** and a fallback credential **Configured (preview · in-memory only)**. The form asks for a key from the user's own provider account with access to the model. In-memory test fixtures accept sample keys. **Saving a key makes no provider request. Using a model can incur provider charges.** The **About API keys and billing** link opens the credential guide. [API key dialog](./src/DeskMate.App/Views/Dialogs/ApiKeySetupDialog.axaml)
- The manager confirms **Saved the key for {provider}**, **Replaced the key for {provider}**, or **Removed the key for {provider}**. Removal deletes the local entry. Send users to the provider dashboard for revocation. Vault errors are shown in the form or list without including the entered key. [Dialog feedback](./src/DeskMate.App/Views/Dialogs/ApiKeySetupDialog.axaml.cs)

- Proposal in `RESOURCES/UI/setup-api-key-refined-sample.svg`: supported-provider selector and generic masked API-key entry. User chooses a provider and enters that provider's own key. Secure-storage message: “DeskMate stores this key in your operating system’s secure credential store. It is not written to app settings or logs.” **Status: proposal only; copy not approved.** Leave the field blank and **Skip & Continue** advances without setting up a credential. If non-empty, validate before secure storage and continue only on success; after a failure the user may correct or clear the field to continue without a key. The single **Skip & Continue** action handles both paths. The field remains masked with no reveal control; validation failure stays on this step with an inline recovery message.
- Planned installer and live validation flow. Setup may configure one provider key; Settings → **Set up API key** opens the multi-provider key manager popup (evolving `RESOURCES/UI/settings-api-key-setup-dialog-refined-sample.svg`). Its primary list displays all configured reviewed providers with safe non-secret status/mask badges (never raw key characters or length) plus **Edit** and **Remove** actions (reminding the user to revoke removed keys directly in the provider's dashboard), or an empty state (`No API keys configured yet`) with **Add API key**. Its in-place Add/Edit form shares the installer's provider selector (locked when editing an existing key), masked key field, security/validation messages, and rejection rules without overwriting unrelated provider keys. A missing credential blocks session preflight before any capture picker or OS permission request; **Set up API key** opens the manager modal directly to the missing provider's Add form (with Back to the list and Cancel returning to Home Idle) and does not create History until the credential is valid. Provider selection and key-help destinations come from the maintained catalog/plug-in metadata shipped in the official release; do not imply all market APIs are already integrated.
- When live validation opens, validate the key before secure storage and keep malformed or rejected keys out of the vault. Show the same disclosure in installer and Settings: “The selected provider receives the key for validation; any possible charge is shown first.” The request sends no screen, audio, or user prompt. Reject malformed/control input, never execute pasted text as a script, and never log the secret. Canceling Settings API setup leaves existing credentials unchanged.

<a id="copy-model-selection"></a>
### Model selection and assistant behavior

- The initial version lists supported models only. There are no assistant modes. DeskMate provides guided instructions and explanations and does not take actions or operate other apps.
- Model-card descriptions are capability-based and provider-neutral. Vision is required for a screen-guidance model; live audio, reasoning levels, and streaming vary by model. Keep any supported reasoning choice in that model's dialog, not in an assistant-mode selector.

<a id="copy-capture-privacy"></a>
### Capture and privacy

- Active Home guidance says **Session preview · No provider is connected.** Capture labels the corresponding status **Capture active (preview)** in either build configuration.

- **Capture a Window:** Starting or recovering with Window mode opens DeskMate's in-app window picker (`"Choose a window to share"` — `"On-device thumbnails · Nothing sent before a session"`, showing an optional 1-click `"Current window"` / `"Share current window"` quick-action bar when invoked via global shortcut from a third-party app, on-device 16:9 thumbnails, app icons, `"Minimized"` placeholders, `"No open application windows found"`, `"Refresh"`, `"Cancel"`, `"Share window"`, and bottom isolation hint `"Select a window above — once shared, DeskMate locks capture to that window only."` -> `"Selected: {Title} · DeskMate locks capture to this window only."`). While an active `Window` session runs, `HomeView`'s `Session guidance` panel displays `"Locked to this window only — DeskMate cannot access other windows during the session."` If the chosen window closes or changes PID mid-connect before becoming active, Home shows `"Selected window unavailable"` — `"The chosen window closed or changed before the session connected. No other window or screen was captured."` (`Choose Source` / `Cancel · Home`) with zero fallback to another window or screen. Window titles and process names appear only for selection preview and disclosure/status labels and are never persisted to History or `settings.json`. Under **Capture a Window** in Capture, the persisted checkbox `"Switch to shared window after selection"` (`FocusSharedWindowOnStart = true` default) lets users choose whether to focus the selected window automatically on session start or remain on their current working app.
- **Capture full Screen:** automatically shares only the Windows Main monitor (primary display), even when multiple monitors are connected, skipping any monitor-selection dialog (no secondary-display fallback).
- Selecting a capture source in Capture updates the shared default shown in Settings, and changing it in Settings updates the Capture page indicator. The default is Capture a Window. In the Phase 3 desktop view, the subheader status pill shows `"Capture is off"` (or `"Capture active (preview)"` while a mock session overlay is active), each card compares `"Capture a Window"` (`"One window"` schematic preview, `"At session start, choose from open app windows."`) against `"Capture full Screen"` (`"Main display"` schematic preview over two balanced panes, `"Main is targeted automatically; no monitor chooser."`) using tonal `"✓ Default"` vs. outlined `"Set as default"` actions, and the bottom notice reminds users that `"Mode changes sync with Settings. This preview shows source selection without starting capture."` Selecting a source does not start a session or sharing.
- In recovery source reselection (`SourceSelectionPanel`), `"Capture a Window"` displays `"Select Continue to choose an open application window to share."` and `"Capture full Screen"` displays `"Automatically targets the Windows Main monitor (primary display) with no monitor chooser."`
- Live video frame capture (`Windows.Graphics.Capture`) and OS permission prompts remain gated until UI lock. If the picker is cancelled, initial startup returns to Idle without capture, provider content, a timer, or a History row; during recovery, cancellation returns to Interrupted and preserves the existing record. Never offer a secondary monitor as a fallback. Request optional microphone access only when selected, at use time; never imply a permission is granted before OS confirmation.
- During an initial Connecting state, show indeterminate progress and **Cancel**; cancellation or connection failure releases partial resources and returns to Idle. During recovery, cancellation or failure returns to Interrupted with its History record and paused timer preserved. After Active, provider disconnect or capture loss pauses active-time, stops producers, clears queued content, and offers explicit recovery. Do not auto-reconnect, switch source, or send buffered content.
- Before sending content, require an explicit start, selected source, any required OS consent, and an acknowledged model. See the [first-use disclosure copy](#copy-provider-disclosure) and the [modal sample](RESOURCES/UI/session-provider-disclosure-refined-sample.svg). Live capture and provider connections remain behind UI lock.
- Never imply capture is active in mock-only UI or after a denied permission.
- A DeskMate Terms acceptance is separate from provider-specific session consent and OS capture/microphone consent. Keep screen/audio content blocked until each applicable step succeeds.
- Gemini unpaid/free-tier disclosure must state that submitted content and responses may be used to improve/develop Google products and machine-learning technologies, and may be processed by human reviewers; warn against submitting sensitive, confidential, or personal information. Link to the current [Gemini API Additional Terms](https://ai.google.dev/gemini-api/terms). Use these exact distinctions rather than a generic “data trains models” claim. Apply equivalent provider-specific copy for every other catalog entry.
- Current Gemini terms say Gemini API/AI Studio are for professional/business purposes and not consumer use; an 18+ age confirmation is not enough to establish eligibility. Do not present Gemini as available for the planned app until provider terms are reviewed against the exact desktop BYOK product and use case.
- For Gemini Paid Services, explain that prompts/responses are not used to improve products but are logged for a limited period for service safety/security and legal needs. Never say content is never stored or processed. Apply the relevant regional/tier terms and show a conservative notice when DeskMate cannot establish the tier.
- If DeskMate cannot verify the user's provider tier, show a conservative disclosure and ask the user to confirm their tier/terms before sharing; never assume a paid tier.

<a id="copy-errors-status"></a>
### Errors, empty/loading states, and in-app status messages

Create approved copy for each case in [`DeskMate_Context.md`](DeskMate_Context.md#11-standard-app-expectations). Each error needs a plain-language cause and a useful recovery action. Do not include secrets or private screen contents in copy, logs, or status messages. OS desktop / Windows Action Center push notifications remain out of the MVP (and [`DeskMate_Context.md`](DeskMate_Context.md#11-standard-app-expectations) prohibits OS notification permissions/services); distinct from OS notifications, DeskMate uses lightweight, non-blocking in-window confirmation toasts (`ToastOverlay`, ~2.4s) inside `MainWindow` for user-initiated preference changes (`"Default model updated"`, `"Default capture mode updated"`, `"Shortcut updated to …"`, `"API key preview configured"`, `"API key preview removed"`, `"Session icon settings updated"`) and an active-session close guard (`"End active session and exit?"` — `"A session is currently active. Closing DeskMate will end the session."` with **Cancel** / **End session & exit**) when exiting via `Close the application` during an Active or Connecting session.

For a failed preferences write, show **Couldn't save settings. Recent changes may be lost after restart.** in the main window's warning toast. Show it after any open dialog closes or when the main window is next visible. [Persistence behavior](./DEVELOPMENT_GUIDE.md#phase-3-preference-storage-hardening-2026-12-02)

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
### Updates & Remote Provider Registry (`AboutView` & `ModelView`)

**Status:** **Active live verification contracts in `v0.1.0` (`RemoteUpdateCheckService` & `RemoteModelCatalogService`, failing closed on placeholder `example.com` endpoints; `#if DEBUG` retains mock preview controls when `MockUpdateCheckService`/`MockModelCatalogService` are injected).** Paired with [`./DESIGN.md`](./DESIGN.md#planned-ui-states--updates--remote-provider-registry) and [`./DEVELOPMENT_GUIDE.md`](./DEVELOPMENT_GUIDE.md#phase-4-milestone-6b--verified-remote-registry-and-update-checks).

Update states (`AboutView`):

- `Check for updates` / `Checking...` / `DeskMate is up to date` (live verified HTTPS check only)
- `Live updates are not configured yet (placeholder endpoint).` (`AppUpdateStatus.Unconfigured`)
- `Update available (vX.Y.Z)` / `Download` / `Release notes` / `Verified vX.Y.Z (SHA-256 & Authenticode). Ready for manual install.`
- `Try again` / `Couldn't check for updates. Check your internet connection and try again.`
- Debug mock preview copy (`MockUpdateCheckService`): `Run preview check`, `Running preview...`, `Preview build · Live update checks are not connected yet`, `Simulated update (vX.Y.Z)`, `Preview download`, `Preview build · Simulated update check failure.`

Model registry labels & toasts (`ModelView`):

- `Installed` | `Browse`
- Browse explains that **Download** adds an integration and model access requires the user's own authorized API key. **How the provider registry works** opens the browse and install guide. [Model view](./src/DeskMate.App/Views/ModelView.axaml)
- `Download` / `Downloading...` / `Adapter unavailable` / `Update` / `Update available` / `Remove` (`Remove provider`)
- Provenance badges & links: `Local · Unverified` badge on unsigned local `.dll` packs, and `View source` link button when a provider declares an `https://` `sourceUrl`
- `Offline — showing cached providers` / `Remote registry not configured — showing local packs.`
- In-window `ToastOverlay` confirmations & errors: `"Provider installed"`, `"Provider updated"`, `"Provider removed"`, `"Developer mode enabled for local unsigned packs"`, `"Developer mode disabled for local unsigned packs"`, `"Stop the active session before installing or updating this provider."`, `"Verification failed — package did not match expected checksum or signature."`
- A provider whose manifest requires a missing protocol adapter reports `"This provider requires a protocol adapter that is unavailable in this build."` if installation is attempted. Catalog errors use the warning icon and wrap in the in-window toast.
- Unexpected catalog operation errors show `"Provider operation failed. Try again."`

All update and registry feedback stays strictly in-window as card status or in `ToastOverlay`. Never create Windows OS toast notifications.

<a id="copy-installer-finish"></a>
### Installer finish

- One **Finish** action completes the installer, closes setup, and launches the installed application to Home for the first time.
- The installed app's Close behavior is owner-confirmed: default X hides to tray and preserves the running process, shortcut, and any active session; selecting **Close the application** in Settings makes X stop/cancel work, release resources, and exit. Tray **Exit DeskMate** always stops/cancels work and exits. Installer-cancel consequences remain to be decided before wiring. Do not add separate Launch, Exit, or Help buttons to the current mock.
- About, HomeView, provider-disclosure, and support destinations currently use clearly marked `https://example.com/` placeholders in [`AboutView.axaml`](src/DeskMate.App/Views/AboutView.axaml), [`ProviderDisclosureDialog.axaml`](src/DeskMate.App/Views/Dialogs/ProviderDisclosureDialog.axaml), and [`MockSessionCoordinator.cs`](src/DeskMate.Application/Session/MockSessionCoordinator.cs) until owner and reviewed provider URLs are supplied; replace all three locations before public release.

## Live provider copy

- Model and credential setup identify the installed provider. Use your own eligible provider account key in Settings.
- The first-use disclosure names the recipient and exact source. It explains which inputs go to the provider while the session is active and when unmuting sends microphone audio. It includes the applicable account, billing, and data-use details with a link to the provider terms.
- Home uses `Ask DeskMate about this screen…`, `Send`, and the statuses `Ready`, `Listening`, `Thinking…` and `Responding`. Enter sends the prompt and keeps focus in the field. Replies are transient.
- Home displays `Unmute microphone` or `Mute microphone` and identifies the recipient of microphone audio. Home and Capture show `Microphone On` or `Microphone Off` during live capture. If Windows denies access, Home gives a reason and opens `Windows microphone settings` on request. Missing speakers show `Voice playback unavailable. Replies will appear as text.`
- Capture uses `Capture active · Streaming to <ProviderName>` after the first successful frame send. Debug appends frame metadata. In-memory capture previews use `Capture active (local · provider preview)`.

## Review record

| Date | Screen/flow | Copy changes | Approval |
|---|---|---|---|
| — | — | No UI copy has been reviewed yet. | Pending |

## Phase 3C accessibility copy review (2026-12-01)

- Status, selection, validation, permission, and overlay-unavailable feedback remains expressed in words; semantic icons and color are supporting cues. Small tertiary and placeholder-link text use the accessible text variants recorded in `DESIGN.md`.
- No new product copy was approved by this audit. Placeholder destinations still use `https://example.com/` and must be replaced before release.
- `TERMS.md` is still a draft, not legally approved. The maintainer/legal entity, contact address, governing law/venue, effective date, and Terms revision remain open; provider eligibility and current provider-specific disclosures still require review. Do not treat the mock installer acceptance or provider disclosures as legal approval.
- The Windows display/accessibility bridge was unavailable, so rendered text clipping, focus-ring visibility, and manual keyboard traversal at 1280×720/100–150% remain pending owner desktop review. See the [DESIGN.md accessibility matrix](DESIGN.md#phase-3c-accessibility-and-scaling-audit-2026-12-01).
