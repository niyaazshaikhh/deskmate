## Summary

- What does this PR change?
- Closes #

## Verification

- [ ] `dotnet restore DeskMate.sln` succeeds cleanly
- [ ] `dotnet build DeskMate.sln -c Debug --no-restore` passes with 0 warnings/errors
- [ ] `dotnet build DeskMate.sln -c Release --no-restore` passes with 0 warnings/errors
- [ ] `dotnet test DeskMate.sln -c Release --no-build` passes

## UI & Lifecycle Checklist (if changing UI/Views)

- [ ] Verified in both **Light** and **Dark** themes
- [ ] Verified keyboard navigation, `Escape` dismissal priority, and focus restoration
- [ ] Verified responsive layout cleanly from `768×432` to `960×540`
- [ ] Mock/preview toggles remain strictly gated under `#if DEBUG` (and `IsVisible="False"` by default in AXAML)
- [ ] Event subscriptions, timers, and `CancellationTokenSource` instances clean up deterministically on detach/close (no UI-thread `GC.Collect()`)

## Privacy & Docs Hygiene

- [ ] Zero API keys, tokens, secrets, or local machine paths added
- [ ] Reused existing shared helpers (`WindowSizing`, `MotionTokens`, `DesktopShellActionHandler`, `Controls.axaml`) without duplication
- [ ] Synchronized affected Markdown docs (`DEVELOPMENT_GUIDE.md`, `DESIGN.md`, `COPY.md`, `API.md`, `TODO.md`, `CHANGELOG.md`) with relative `./` links and kept `TERMS.md` untouched unless explicitly updated for legal copy
