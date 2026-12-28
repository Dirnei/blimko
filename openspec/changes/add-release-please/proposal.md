# Proposal

## Why

The maintainer chooses each version and writes its notes by hand. release-please does this from the commits, as in Hopp.

## What Changes

- A workflow keeps a release pull request open with the next version and `CHANGELOG.md`.
- The release notes come from `CHANGELOG.md`. The folder `docs/releases` goes away.
- After a release, a workflow marks the pull request as released.
- Commits use the prefixes of Conventional Commits.
- The maintainer still makes the tag, checks the files, signs and publishes with `release.ps1`.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

None. Users get the same files with the same signature, so this change sets `skip_specs`.

## Impact

- New: `.github/workflows/release-please.yml`, `release-please-config.json`, `.release-please-manifest.json`, `CHANGELOG.md`, `release-notes.ps1`.
- Changed: `checksums.ps1`, `release.ps1`, `tests/release-test.ps1`, `released.yml`, `AGENTS.md`.
- GitHub setting of the user: Actions may create pull requests.
