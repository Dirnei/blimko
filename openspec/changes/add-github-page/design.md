# Design

## Context

See proposal.md for the motivation. The user approved a preview of the German page. The page is below the path `/blimko/`, so all links to its own files are relative. Hopp (`Leberkas-org/hopp`) already uses the same structure.

## Goals / Non-Goals

**Goals:**
- Plain HTML, CSS and JavaScript that a browser can open from the disk.

**Non-Goals:**
- A site generator, an own domain, visitor statistics, the complete app window as a demo.

## Decisions

**Static files in `site/`, one build step.** `.github/build-page.mjs` copies the folder and fills in the version, the downloads and the contact details. A question to GitHub's API from the browser was rejected, because then each visit contacts another server.

**The logos stay in `assets/logo`.** The build step copies the pictures that the page uses, so there is only one version of each. To look at the page on the disk, build it first.

**One HTML file for each language.** Style and script are shared. The demo shows the app, which is only in English, so its texts are the same on both pages. Only the button for the YubiKey has two languages. The German page sends browsers without German to the English page. The link back has `#de`, so the page stays German. This needs no stored data.

**All three downloads are in the HTML.** A script moves the system of the visitor to the front. Without the script, Windows is first and all links work.

**The release tells the page to update.** `release.yml` makes only a draft, and `release.ps1` publishes it later with the token of the user. That starts `released.yml`, which starts `pages.yml` on `main`. The deployment does not run on the tag, because the environment `github-pages` accepts only the default branch in its default setting. `released.yml` uses the event `published`, because GitHub does not send `prereleased` for a test version that was a draft.

**The test version is only a link to its release.** Visitors see the notes before they download, and the normal download stays the first choice. A test version gets its stable version as an update (see the change `releases-and-updates`).

**Contact details come from secrets.** They are not in the repository, because a private address could not be removed from the Git history. The build stops if one is missing. The secrets have the same names as in Hopp.

**No PIN field.** The demo shows a picture of the field. A page that accepts a PIN would teach the wrong habit.

## Tested / Assumed

- Tested in this change: the build step with a pretended GitHub API, and the pages in Chrome.
- Assumed: the event `published` after `release.ps1`, and the deployment. Both need GitHub.

## Risks / Trade-offs

- [Pages is not switched on, or a secret is missing] → Only the page workflow fails. The user does these steps once.
- [The demo becomes different from the app] → Accepted. It copies only two windows.
- [`released.yml` runs from the tagged commit] → A tag from before this change updates nothing. The next push to `main` or a manual start does.
