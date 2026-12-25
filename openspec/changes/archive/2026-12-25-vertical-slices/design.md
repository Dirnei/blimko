# Design

## Context

See proposal.md for the reason. Windows needs separate processes, so that SSH keeps working while the app closes or updates. It does not need separate projects for that.

## Goals / Non-Goals

**Goals:** a feature is changed in one folder, including its view later on. Namespaces say what is in them.

**Non-Goals:** new interfaces for other systems. They come with `linux-and-macos`, where a second implementation exists.

## Decisions

### Four projects
`Blimko` has all code. `Blimko.Desktop` is a program without a console: bridge, PIN window and later the app. `Blimko.Cli` is a program with a console: the command line and, built for Linux, the helper inside WSL. One program cannot be both on Windows: either a console would flash up whenever the scheduled task starts the bridge, or the command line would not work.

### The role comes from the file name
gpg-agent starts its PIN program without arguments. `Blimko.Desktop` therefore looks at its own file name: `blimko-pin` shows the PIN window, `blimko-bridge` is the bridge. The installed files keep their names, so existing setups go on working. The alternative, a project of its own for each role, was rejected: they are 40 lines each.

### Views in the slices
`Blimko` will reference `Avalonia`, but only `Blimko.Desktop` the packages that draw (`Avalonia.Desktop`), because those bring native libraries.

### Namespaces
One level, without fillers. Files that several slices need stay in `Blimko` itself. System-specific files have the system in their name once there is a second one.

## Tested

With a throwaway program on this PC (Avalonia 12.2.2, native AOT):
- A command line that references a library with an Avalonia page has 0.9 MB and no native libraries beside it.
- A program with Avalonia has 18 MB, plus 19 MB of native libraries. As another role, without its window, it is ready after about 20 ms. So the PIN window does not get slower by sharing the program.
- Its window opens after 0.3 to 0.45 s.
- The helper for WSL grows from 2.7 to 4.8 MB by sharing the project of the command line. It is copied once per system, so that is accepted.

## Risks / Trade-offs

- [The process that sees the PIN contains more code] → The role is chosen before anything else is loaded, and nothing of the app runs in it.
- [Moving files hides a change in behaviour] → Files are moved unchanged except for namespaces, and all existing tests must pass unchanged in number.
