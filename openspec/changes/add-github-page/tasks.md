# Tasks

## 1. Build step

- [x] 1.1 Write `.github/build-page.mjs` and `tests/page-test.mjs`, and verify with a pretended GitHub API: release, no release, error, missing file and missing contact details

## 2. Page

- [x] 2.1 Add the German and the English page with style, font and font license, and verify them with screenshots at 360, 900 and 1280 pixels
- [x] 2.2 Add the demo and verify login, cancel, unplugged key, keyboard focus and the order of the downloads in a browser
- [x] 2.3 Add the imprint and the privacy notice in both languages and verify that all links between the pages work
- [x] 2.4 Verify in a browser that the language change works and that the page contacts no other server

## 3. Workflows

- [x] 3.1 Add `pages.yml` and `released.yml` with pinned actions, run the page test on each push, and verify the files with a YAML parser

## 4. Test versions

- [x] 4.1 Show the newest test version and update the page after each published version, and verify with the page test and screenshots

## Workflow follow-up

- (user) Set the Pages source to "GitHub Actions" and add the secrets `IMPRESSUM_NAME`, `IMPRESSUM_ADDRESS` and `IMPRESSUM_EMAIL`.
- (user) After the push, look at the page. After 0.1.0, check that the page shows the version.
