# Proposal

## Why

Every icon in the macOS menu bar is a monochrome template image: the system draws it dark on a light bar, white on a dark bar, and dimmed when inactive. Blimko's colored face ignores all of that and stands out as the one icon that does not belong.

## What Changes

- On macOS the tray icon becomes a monochrome template image, drawn by the system in the color of its neighbors.
- Every mood keeps its own shape, because color can no longer tell them apart. "Ready" and "waiting for a touch" need a clearer difference than today.
- Windows and Linux keep the colored icons. Trays there are colored, and the dark-taskbar case is already handled.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `desktop-app`: the tray icon on macOS.

## Impact

- `assets/logo`: five new template SVGs (black and transparency only).
- `tools/MakeIcons`: renders them into icons for macOS.
- `Blimko.Desktop`: `SystemTray` picks the template icons on macOS and marks them as template before the icon joins the application.
- Needs the Mac to check both menu bar colors and all five moods.
