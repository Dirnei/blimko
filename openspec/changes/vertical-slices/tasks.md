# Tasks

## 1. Risky assumption

- [x] 1.1 Build a throwaway Avalonia program with AOT and verify size, start time as another role, and that a command line sharing the library gets no native libraries

## 2. Slices

- [x] 2.1 Move `Blimko.Core` into the slices of `src/Blimko` and verify that the solution builds without a namespace `Core`, `Presentation`, `Setup`, `Control`, `Agent` or `Windows`
- [x] 2.2 Merge bridge and PIN window into `Blimko.Desktop` and verify each role by its file name
- [x] 2.3 Merge command line and WSL helper into `Blimko.Cli` and verify both, the helper with the WSL tests
- [x] 2.4 Move the tests to `src/Blimko.Tests` in the same slices and verify that as many tests as before pass

## 3. Build and release

- [x] 3.1 Adapt build scripts, workflows and test scripts and verify them with a full package build, the release script test and the update test between two packages
