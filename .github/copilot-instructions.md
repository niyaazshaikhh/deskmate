# DeskMate — GitHub Copilot Instructions

Follow the repository’s [agent engineering guide](../AGENTS.md). Phase 3 remains mock-only pending explicit UI-lock approval.

## Non-Negotiable Quick Rules
- **Architecture:** Keep `DeskMate.Domain` and `DeskMate.Application` OS-agnostic; wire services in `src/DeskMate.App/AppServices.cs`. Never duplicate helpers (`WindowSizing`, `ResponsiveWindowSizing`, `MotionTokens`, `SingleModalGate`, `Styles/Controls.axaml` button styles, `DesktopShellActionHandler`).
- **State & Sync:** Route all settings, installed models, default model selection, disclosure acknowledgements (`PersistedUserState.AcknowledgedDisclosureModelIds`), and window/overlay placement through `MockUiStateStore` (`CatalogChanged` / `SettingsChanged`). Keep `Model > Installed` as one unified flat list synced two-way with `Settings -> Default model` (`DefaultModelSelector`).
- **Provider contracts.** Keep `ProviderManifest` forward-compatible and use registered `IModelProtocolAdapter` and `IModelSessionClient` implementations. Store only non-secret model options in `AppSettings.ModelOptions`.
- **Security and privacy.** Keep keys and secrets out of `settings.json`, manifests, and History. Store only `HistoryCaptureKind` for the capture source. Use `ICaptureScopeGuard` from Window connection through capture and transient disconnects. Reuse the saved model acknowledgement until a provider key is replaced or removed.
- **UI and motion.** Keep `MainWindow` opaque with `BorderOnly` and `NativeWindowsChrome` DWM styling. Use the single `ContentControl#PageContent` presenter. Avoid hover transforms, support Light and Dark through `DynamicResource`, and gate mock previews with `#if DEBUG`.
- **Memory.** Keep Workstation GC and avoid UI-thread `GC.Collect()`. Unsubscribe on close or detach. Stop timers, dispose owned timers, cancellation sources and bitmaps, and release GDI handles.
- **Docs & Verify:** Run `dotnet build DeskMate.sln -c Debug`, `dotnet build DeskMate.sln -c Release`, and `dotnet test DeskMate.sln -c Release`. Sync affected `.md` docs with relative links only; never add internal repo links to `TERMS.md`.
