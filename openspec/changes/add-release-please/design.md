# Design

## Context

See proposal.md for the motivation. In Hopp, release-please also makes the tag and the release. Blimko cannot do that: a stolen GitHub account must not be enough to give code to users. For this reason the tag comes from the PC of the maintainer, and the release key is not at GitHub (see the design of `releases-and-updates`).

## Goals / Non-Goals

**Goals:**
- release-please prepares a version. It cannot release one.

**Non-Goals:**
- Changes to the signature, the build check or the tag in `release.ps1`.

## Decisions

**Only the pull request.** `skip-github-release` stops release-please before the tag and the release. After the merge the maintainer pulls and runs `release.ps1`. The script reads the version from the manifest. For a test version, the maintainer gives only the suffix, such as `-Pre test.1`. The script refuses it if the stable version is already on GitHub.

**The mark on the pull request.** release-please gives its pull request the label `autorelease: pending` and opens no new one until the label is `autorelease: tagged`. It changes the label only when it makes the release itself. Here `released.yml` changes it after the release is public, and then starts release-please again for commits that came in between.

**Notes from the changelog.** `release-notes.ps1` returns the section of one version without the links to commits, because the app shows links as text. `checksums.ps1` writes it to `notes.md`, so it is signed as before. `release.ps1` stops before the tag if the section is missing. A test version uses the section of its stable version, as before.

**Start with 0.1.0.** Its notes move to `CHANGELOG.md` without a change, and the manifest contains `0.1.0`. `bootstrap-sha` hides the commits before this change. So 0.1.0 can be released before or after this change is on GitHub.

**Before 1.0.0, a breaking change raises the middle number.** The setting is `bump-minor-pre-major`. The step to 1.0.0 is then a decision and not an accident.

## Tested / Assumed

- Tested in this change: the notes with a changelog in the format of release-please, and `release.ps1` with the pretended GitHub API.
- From the documentation of release-please: `skip-github-release`, the two labels and the permissions.
- Assumed: that release-please continues after another workflow changed the label. This needs GitHub.

## Risks / Trade-offs

- [The label is not changed] → No new release pull request appears. The maintainer can change the label by hand.
- [A stolen account changes `CHANGELOG.md`] → It could always change files. `release.ps1` still shows the commit and asks before the tag and before the signature.
- [The release pull request starts no tests] → GitHub does not start workflows for changes of a workflow. The tests run after the merge and again for the tag.
