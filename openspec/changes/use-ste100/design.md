# Design

## Context

See proposal.md for the motivation. The user already decided that the app shows short labels and facts and no explanations. ASD-STE100 permits this.

## Goals / Non-Goals

**Goals:**
- Short sentences in the active voice, simple tenses, one instruction in each sentence, and one word for one thing.

**Non-Goals:**
- Certified STE. The dictionary of the standard has no words for software, so names such as "YubiKey", "bridge", "agent" and "PIN" stay.
- New behavior, and changes to texts that other programs read.

## Decisions

**One word for one thing.** "sign in" for SSH and Windows, "restart" for gpg-agent, "switch on" and "switch off" for settings, "YubiKey" and not "key" when the device is meant.

**Blimko stays a little playful.** Headings such as "Where is my hat?" stay. The sentence below says what is wrong and what to do.

**Texts that programs compare stay.** Marks in shell files, names of settings, log lines that tests or other parts read, and messages of gpg-agent do not change.

**The specs are edited in place.** A delta for each requirement would only repeat the complete text. Requirement names stay, because the deltas of open changes use them.

## Risks / Trade-offs

- [A new wording changes a requirement by accident] → SHALL, MUST and all numbers are compared before and after.
- [A text is too long for its place in the window] → The window tests make pictures of the pages. They are checked by eye.
