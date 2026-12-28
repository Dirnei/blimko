# Proposal

## Why

Blimko's English texts have no common writing rule. Hopp uses ASD-STE100 (Simplified Technical English), which is easier to read for people who do not speak English as their first language.

## What Changes

- Add `AGENTS.md` with the rules for this repository, and `CLAUDE.md` that points to it.
- Rewrite the texts of the app, the commands and the installer in ASD-STE100, and the mockup where it shows the same texts.
- Rewrite the README, the documents in `docs` and the specs. Their meaning does not change.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

None. Only the words change, so this change sets `skip_specs`.

## Impact

- Texts in `src`, and the tests that compare them.
- `README.md`, `docs`, `openspec/specs`, and the specs of the open changes.
- Comments, archived changes and test names stay as they are. They follow the rule when somebody changes them.
