# Design

## Context

See proposal.md for the reason. The app is a separate process and only shows what the bridge reports, so replacing it does not touch SSH.

## Goals / Non-Goals

**Goals:** same look, texts and behaviour; no part of .NET delivered beside the programs; pages that the next change can use on other systems.

**Non-Goals:** Linux and macOS themselves. A new design.

## Decisions

### Which program has which role
`Blimko.Desktop` is only the app. Bridge and PIN window are `Blimko.Cli`, compiled a second time without a console. This corrects the previous change, which put them into `Blimko.Desktop`: with Avalonia inside, each copy would have 18 MB and the process that sees the PIN would contain a whole UI library. Compiling twice costs build time only, and both run at the same time.

### One model for each page
Status, activity, settings and update each have a view and a model in their slice. The main window only holds them together. Lists by day are one flat list with headings between the entries, because Avalonia has no grouping of its own and the list should only draw what is visible.

### Our own tray icon on Windows
Avalonia's tray icon cannot show notifications. Notifications are part of the specification, so Windows gets a small tray icon of our own, about 150 lines on `Shell_NotifyIcon` with a native menu. Rejected: a second icon only for notifications (two icons in the taskbar) and reaching into Avalonia's own icon (breaks with any update). Linux and macOS will use Avalonia's.

### Symbols are drawn
WPF used the symbol font of Windows. Six small line drawings replace it, because other systems do not have the font.

### High contrast
In a high contrast theme the window uses the colours of Windows, as before.

## Tested

- Size and start time, see the design of `vertical-slices`.
- Avalonia 12 has a headless mode that draws real pictures and offers the accessibility tree, so the existing tests can be kept.
- The installed app shows its window 223 to 272 ms after the start and then uses 53 MB. In the background it uses 27 MB. The app folder has 38 MB instead of 178 MB.
- Setup, update and uninstalling with two real packages. SSH was away for 587 ms.
- An installation with the WPF app is replaced without leftovers. No program loads a .NET runtime.
- Windows lists the tray icon. Pictures of all pages match those of the WPF app in light and dark.

## Assumed

- Screen readers announce changed texts. The library contains the event; hearing it needs a person.
- Notifications appear, and a click on one opens the status page. Windows accepts the calls; seeing and clicking needs a person.

## Risks / Trade-offs

- [Users of the self-built version have the old app folder] → The installer replaces the whole folder. Tested with an old installation.
- [Controls behave slightly differently] → Tests for keyboard, names and scroll bar are kept, pictures are compared with the mockup by eye.
