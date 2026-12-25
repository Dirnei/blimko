# Design

## Context

Tested with a prototype and Velopack 1.2.161: it ends every program running from its folder during an update, a program outside it survives. Its documentation mentions only size and SHA1 checks for packages. SignPath Foundation decides itself whether to accept a project and needs an existing release first.

Blimko uses no original code of `wsl-ssh-pageant`, so its BSD notice is not needed. Native builds need `vswhere.exe` on the PATH, and .NET SDK 10.0.102 has a known vulnerability in its native compiler (GHSA-p3jp-9v83-76w9) that 10.0.405 does not have.

## Goals / Non-Goals

**Goals:**
- A stolen GitHub account alone is not enough to deliver code to users.
- Making a release takes a few minutes and one command after the tag.

**Non-Goals:**
- Silent updates, a beta channel, ARM64 and an MSI package.

## Decisions

### Velopack for setup and app updates
It offers setup and an official .NET library, and separates checking, downloading and installing. A self-written updater was rejected because replacing running programs has many special cases. winget alone was rejected because it does not tell users about updates.

Delta updates are off: Blimko downloads the full package itself and checks it before Velopack sees it. Velopack's habit of installing downloaded updates at the next start is switched off, because nothing may be installed without consent.

The package ID is `Blimko`, so the app moves to `%LOCALAPPDATA%\Blimko`. The old `app` folder of the first version is removed after a successful start.

### Bridge, commands and WSL helper are updated by Blimko
The package contains the files for the fixed `bin` folder. After Velopack has updated the app, the app:
1. waits until the bridge reports no open request,
2. stops the bridge and renames the old files, which Windows allows even for running programs,
3. copies the new files and starts the bridge,
4. checks that it answers, or renames the old files back.

Old files are deleted at the next start. The WSL helper is replaced the same way in each switched-on system. App and bridge support the previous protocol version, so a mix during the update or after an undo works.

### Own signature on top
Each release contains `checksums.txt` with version, file names and SHA-256 values, and a signature of it in the format of `ssh-keygen -Y sign`. The format is documented, can be made with a key on a YubiKey, and users can check it with a tool that Windows already has. The app verifies the signature and the downloaded package before it hands over to Velopack.

Release notes are a signed file too. Blimko only reads files of the release and does not use GitHub's API. The keys are ECDSA P-256, in a file or on a security key (`ecdsa-sk`), because .NET can check these without another library.

Two public keys are built in, from the file `release-keys`: the daily one and a spare one kept offline, so a lost key does not end updates. The release keys are separate from the maintainer's login key. Alternatives: relying on the Windows signature was rejected, because SignPath's certificate is shared by many projects. Signing inside GitHub Actions was rejected, because a stolen account could then sign.

### Release steps
1. The maintainer runs `release.ps1 v1.3.0`. After a confirmation it creates and pushes the tag. The workflow then tests, builds, packages, writes the checksums and creates a draft release.
2. The script waits for the workflow, compares the files of the draft with the checksums, shows commit and checksums, signs after a second confirmation, uploads the signature and publishes. It uses GitHub's API with a token that is entered each time and not stored. The GitHub CLI is not needed.
3. The winget manifest is created and submitted by the maintainer.

A stolen account could exchange the files of the draft before they are signed. The workflow therefore records where they were built (GitHub's artifact attestation), and `release.ps1` checks with Sigstore's `cosign`, pinned by its checksum, that the checksums come from the release workflow and from the commit that the tag has on the maintainer's PC.

Workflow actions are pinned to commit IDs and get only the rights they need.

### Setup reuses the install logic
Velopack's install hook must finish within 30 seconds and shows no window. It therefore only does the steps without questions. Open points, such as an existing `SSH_AUTH_SOCK`, are asked by the app at its first start. The uninstall hook runs the same code as `blimko uninstall`.

### Windows code signing comes last
The first releases are not signed for Windows, so SmartScreen may warn. The README says this openly. Once SignPath accepts the project, signing is added to the workflow before packaging. The change is complete without it.

## Tested

- With "init" properties, .NET's JSON reader sets a missing value to false or null and ignores its default. A settings file of an older version would have switched the daily check off. `Settings` therefore uses "set".

## Risks / Trade-offs

- [SmartScreen or antivirus blocks unsigned files] → Openly documented, winget as a second way, SignPath as soon as possible.
- [Both release keys are lost] → Users have to install a new version by hand. The spare key is stored in a different place.
- [A signed release has a serious bug] → Publish a higher version. Older versions are refused as updates by design.
- [Velopack changes its behaviour] → The version is pinned, and a test updates between two real packages while helpers run.
- [winget updates while Blimko runs] → Goes through the same setup program and the same steps for the bridge; tested separately.
- [GitHub sees the user's IP address during the check] → Stated in the settings and README, and can be switched off.

## Migration Plan

1. Create the public repository, choose the licence and create both release keys. These are steps for the user.
2. Publish 0.1.0 and install it over the version built from source.
3. Publish 0.1.1 and update through the app.
4. Submit to winget, then apply at SignPath.

Rollback for a user: run the setup program of an earlier release.
