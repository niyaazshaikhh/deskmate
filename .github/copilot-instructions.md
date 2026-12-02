# DeskMate — GitHub Copilot Instructions

Follow `AGENTS.md` at the repository root as the authoritative engineering guide.

## Non-Negotiable Quick Rules
- **Architecture:** Keep `DeskMate.Domain` and `DeskMate.Application` OS-agnostic; wire services in `src/DeskMate.App/AppServices.cs`. Never duplicate helpers (`WindowSizing`, `ResponsiveWindowSizing`, `MotionTokens`, `SingleModalGate`, `Styles/Controls.axaml` button styles, `DesktopShellActionHandler`).
- **State & Sync:** Route all settings, installed models, default model selection, disclosure acknowledgements (`PersistedUserState.AcknowledgedDisclosureModelIds`), and window/overlay placement through `MockUiStateStore` (`CatalogChanged` / `SettingsChanged`). Keep `Model > Installed` as one unified flat list synced two-way with `Settings -> Default model` (`DefaultModelSelector`).
- **Plug-and-Play APIs:** Preserve forward-compatible `ProviderManifest` / `IModelProtocolAdapter` / `IModelSessionClient` (`ModelInteractionStatus`) contracts and `AppSettings.ModelOptions`.
- **Security & Privacy:** Never store API keys/secrets in `settings.json` or manifests; never log window titles in `HistoryRecord` (`HistoryCaptureKind` only); enforce `ICaptureScopeGuard` single-window isolation during active `Window` sessions.
- **UI & Motion:** Keep `MainWindow` opaque (`BorderOnly` + `NativeWindowsChrome` dark/round DWM styling), use single-presenter `ContentControl#PageContent` (never `TransitioningContentControl`), never animate `RenderTransform` on `:pointerover`, support Light & Dark `DynamicResource` parity (`Tokens.axaml`), and gate all mock controls under `#if DEBUG`.
- **Memory:** Never call `GC.Collect()` on the UI thread; unsubscribe events on close/detach; dispose all timers, `CancellationTokenSource`s, GDI handles, and Avalonia `Bitmap`s.
- **Docs & Verify:** Run `dotnet build DeskMate.sln -c Debug`, `dotnet build DeskMate.sln -c Release`, and `dotnet test DeskMate.sln -c Release`. Sync affected `.md` docs with relative links only; never add internal repo links to `TERMS.md`.
