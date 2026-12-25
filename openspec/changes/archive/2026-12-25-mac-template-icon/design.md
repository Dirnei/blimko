# Design

## Tested

- Avalonia 12.2.2 supports template icons on macOS: `TrayIconImpl` implements `ITrayIconWithIsTemplateImpl`, and `TrayIcon.Attach()` reads `MacOSProperties.GetIsTemplateIcon` exactly once, when the icon joins the application. Seen in the decompiled package, and the attach order is already load-bearing for the menu (see `SystemTray`).
- The icon pipeline: `assets/logo/tray-*.svg` → `tools/MakeIcons` → `.ico` resources in `Blimko.Desktop`, loaded as `WindowIcon` streams.

## Assumed

- macOS treats the `.ico`-derived `NSImage` as a template correctly (black pixels recolored, transparency kept). If not, MakeIcons writes PNG for the macOS icons instead.
- Setting `MacOSProperties.SetIsTemplateIcon(_icon, true)` in the `SystemTray` constructor, before `TrayIcon.SetIcons`, is early enough. There is no property-changed path for it after attach, so it must happen there.

## Shapes without color

The template drops the teal body and the yellow ring, so the moods must differ in black and transparency alone:

- ready: body with an open eye, normal pupil
- waiting for a touch: today only the ring color and pupil size differ from ready; the template version needs its own shape (for example a filled, "wide" eye or radiating marks)
- asleep: closed eye (arc) — already distinct
- missing: X, no plug on top — already distinct
- update: pupil looking aside plus a badge; the badge keeps its place but becomes an outline or filled dot

The exact drawings are iterated with MakeIcons' preview image on the Mac.
