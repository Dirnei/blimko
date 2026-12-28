# Proposal

## Why

People who do not know Blimko find only a GitHub repository with technical text. A project page shows what Blimko does and leads to the correct download.

## What Changes

- Add a project page in German and English at `https://dirnei.github.io/blimko/`, in the style of the Hopp page.
- The page has a demo: a `git push`, the PIN window and an unplugged YubiKey, on a dark and a light desktop.
- The page shows the version of the latest release and offers its files for Windows, Linux and macOS.
- Add an imprint and a privacy notice.
- Workflows publish the page after each push to `main` and after each release.

## Capabilities

### New Capabilities
- `project-page`: The public page that explains Blimko and offers the latest release.

### Modified Capabilities

None.

## Impact

- New: `site/`, `.github/build-page.mjs`, `.github/workflows/pages.yml`, `.github/workflows/released.yml`.
- The programs, `release.yml` and `release.ps1` do not change.
- GitHub settings of the user: Pages with the source "GitHub Actions", and three secrets for the imprint.
