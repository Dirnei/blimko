# Rules for this repository

These rules apply to all people and coding agents that change this repository.

## Language

- Write everything in English: code, comments, test names, scripts, workflows, specs and commits.
- Write English text in [ASD-STE100](https://www.asd-ste100.org) (Simplified Technical English). Use short sentences, the active voice and simple tenses. Give one instruction in each sentence. Always use the same word for the same thing. Do not change technical names, such as API or product names.
- Use German only on the German pages in `site`.
- The app shows short labels and facts. It shows a sentence only when something is wrong or the user must act.
- Old comments and archived changes can stay as they are. Rewrite a comment when you change its code.

## Commits

- Use [Conventional Commits](https://www.conventionalcommits.org): `type: what changes`. release-please uses the prefixes to make the version and the changelog.

  | Prefix | For | Version before 1.0.0 |
  |---|---|---|
  | `feat:` | something new for the user | 0.x.0 |
  | `fix:` | a bug that a user can see | 0.0.x |
  | `feat!:`, `fix!:` | a breaking change | 0.x.0 |
  | `docs:`, `refactor:`, `test:`, `ci:`, `build:`, `chore:` | everything else | none |

- The changelog shows the `feat:` and `fix:` subjects. Write them for users.
- Write only a subject line, with a maximum of 74 characters. Do not add a body or trailers.
- Keep the history of `main` linear: rebase, then fast-forward. Do not make merge commits.

## Before a commit

Run these commands. The test workflow runs them again for each push:

```powershell
dotnet test Blimko.slnx
node --test tests/page-test.mjs
.\tests\release-test.ps1
```

- The programs are compiled natively. A native build can fail when the tests pass, so also run `.\build.ps1` after changes to packages, JSON or reflection.
- Do not skip tests, suppress warnings or leave catch blocks empty.
- Automated tests must not need a YubiKey, a running gpg-agent or a real scheduled task.

## Releases

1. Merge the pull request of release-please. It has the next version and its notes in `CHANGELOG.md`.
2. Pull `main`.
3. Run `.\release.ps1`. It reads the version, makes the tag, waits for the build, signs the files and publishes them.

- For a test version, run `.\release.ps1 -Pre test.1` before step 3. The script adds the suffix to the next version.
- Only the maintainer does these steps. Agents must not merge the pull request, make a tag or run `release.ps1`.
- You can correct the notes in `CHANGELOG.md` before step 3. Do not change the version by hand.

## Specs

- `openspec/specs` describes how Blimko behaves. Plan each change of the behavior as an OpenSpec change. Keep the specs up to date.

## Documentation

- The README is for users. Change it only when users must do something differently. Use as few words as possible. Put details in code comments or specs.
- Do not use ASCII art. If you need a picture, use an SVG or an HTML page.
