# Tasks

## 1. Notes from the changelog

- [x] 1.1 Add `CHANGELOG.md` with 0.1.0 and `release-notes.ps1`, use it in `checksums.ps1` and `release.ps1`, remove `docs/releases`, and verify with `tests/release-test.ps1`, also with a section in the format of release-please and a missing section

## 2. Release pull request

- [x] 2.1 Add the configuration, the manifest and `release-please.yml` with a pinned action, and verify the files with a parser and the names of the settings with the schema of release-please
- [x] 2.2 Let `released.yml` change the label and start release-please, and verify the script with a pretended `gh`
- [x] 2.3 Add the commit and release rules to `AGENTS.md` and verify them against the workflows

## Workflow follow-up

- (user) Permit "Allow GitHub Actions to create and approve pull requests" in the settings of the repository.
- (user) After the first release from a release pull request, check that the label changed and that the next pull request opens.
