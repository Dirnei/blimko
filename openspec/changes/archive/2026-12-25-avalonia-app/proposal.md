# Proposal

## Why

The app is the only part of Blimko that is not compiled natively, because WPF cannot be. It brings its own .NET with 178 MB and can only ever run on Windows. The next change brings Blimko to Linux and macOS, so its interface has to be drawn by something that exists there.

## What Changes

- The app is rebuilt with Avalonia, with the same pages, texts and pictures as `docs/mockups/app.html`.
- All programs are compiled natively. WPF and Windows Forms are gone.
- Each page moves into the slice it belongs to.
- Bridge and PIN window become a windowless build of `Blimko.Cli`, so they stay small and carry none of the libraries that draw the app. `Blimko.Desktop` is the app.
- The projects `Blimko.App` and `Blimko.App.Tests` are removed.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `desktop-app`: limits for how fast the window opens, and what a click on a notification does.

## Impact

`Blimko.Desktop`, `Blimko.Cli`, all pages, `tools/MakeIcons`, the build and the package. New dependency: Avalonia (MIT). The name `BlimkoApp.exe` stays, so autostart and existing installations go on working.
