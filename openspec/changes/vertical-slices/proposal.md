# Proposal

## Why

One feature is spread over several projects and layers today: updates are in four places, and `Setup` and `Windows` are catch-alls that nearly everything uses. The app is about to be rebuilt in Avalonia and to run on Linux and macOS, so the code gets its final structure first, while the existing tests can still prove that nothing changed.

## What Changes

- The code is cut into vertical slices, one folder and one namespace for each feature: `Ssh`, `Activity`, `Pin`, `Repair`, `Checks`, `Install`, `Updates`, `Wsl`, `Link`.
- Nine projects become four in `src/`: `Blimko`, `Blimko.Desktop`, `Blimko.Cli` and `Blimko.Tests`. The WPF app and its tests stay as two temporary projects until the change `avalonia-app` replaces them.
- Bridge and PIN window become roles of one program, command line and WSL helper roles of another. They stay separate processes.
- Test projects move next to the others in `src/`.
- Behaviour, texts, pipes, settings and file names on the user's PC stay the same.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

None. This is a refactoring without a change in behaviour.

## Impact

All projects, `Blimko.slnx`, `build.ps1`, `build-linux.ps1`, `publish.proj`, the workflows and the test scripts. No new dependency.
