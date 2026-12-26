# 0011. Release pipeline, installers and self-updates

- Status: Accepted
- Date: 2026-12-17

## Context

Rentier ships for Windows, macOS and Linux and updates itself through Velopack. Earlier
releases shipped packages that silently never updated. The release workflow
(`.github/workflows/auto-release.yml`), the InnoSetup script
(`.github/installers/rentier-setup.iss`) and `ReleasePackagingContractTests` encode these
decisions.

## Decision

**Versioning**
- Releases are cut manually (`workflow_dispatch`). The bump is the highest Conventional
  Commit bump among all commits since the previous tag: `!` or `BREAKING CHANGE:` →
  major, `feat` → minor, else patch. `[skip release]` skips. Releases are serialised
  (`cancel-in-progress: false`) so concurrent runs never compute the same tag.
- Dry run builds, smoke-tests and verifies everything, pushes no tag, creates no release,
  and uploads the would-be assets as one artifact.
- The version the app shows (`AppVersionService`) drops the `+<commit-sha>` build metadata
  that the SDK's built-in SourceLink support appends to `AssemblyInformationalVersion`; the
  rest is what is shown and compared against the SDK default.

**Release notes**
- In-app notes (Settings > What's new, and `vpk --releaseNotes`) are built from each merged
  PR's `## Release note` section for the last 10 versions after `RELEASE_NOTES_SINCE`;
  older PRs have no such section. The file is never committed. The release-notes tool's
  `build` reads the PR title and description that `plan` listed from
  `<dir>/<version>/<pr number>.json` (`title`, `body`), the version tags from a file with one
  tag per line, and optionally a `--dates-file` of `v<version> <yyyy-MM-dd>` lines.
- Each version shows its release date and its notes grouped New, Fixed, Improved, Other. Both
  are metadata in whole-line HTML comments (`<!-- published: yyyy-MM-dd -->` after the version
  heading, `<!-- group: new|fixed|improved|other -->` inside a language section), written by
  `ReleaseNotesDocument.Format` and read by `ReleaseNotesDocument.Parse`. A date in the version
  heading is not possible: the heading regex of every installed app rejects trailing text. Comments
  are stripped by those apps before parsing, so they read a grouped document as one flat list per
  version, without a date, and a document without markers reads as one ungrouped group. A
  contributor cannot inject a marker, because `PrReleaseNote` strips comments from the PR body.
  An unknown group key maps to Other, so a newer tool's group still shows.
- The group is the PR title's type (`PrTitle.GroupOf`: `feat` New, `fix` Fixed, `perf` Improved,
  anything else Other; scopes ignored), and the no-user-facing-change generic line is in Other.
  The date is the `published_at` UTC date of the version's GitHub release, or the UTC run date
  for the version being released (`Cli.Build`). The date is cosmetic, so a date that cannot be
  read warns and the version shows without one; it never stops the release.
- Notes are built before tagging: a release with no user-facing change stops before
  anything is tagged unless explicitly allowed. A PR description that cannot be fetched
  stops the release rather than dropping that note.
- `PrReleaseNote` treats any heading at the EN/SR level or above as the end of the note.
- The app parses the notes with `'\n'` line ends on every platform (`ReleaseNotesDocument`
  appends `'\n'`, not `AppendLine`, which writes `Environment.NewLine`), so the parsed
  notes do not differ by OS.

**Packages**
- Every asset is a self-updating Velopack package, plus one feed per channel
  (`releases.<channel>.json` + `.nupkg`). Channels are named after the runtime because
  default channel names would collide in one release; duplicate file names across
  channels fail the release (one would silently replace another).
- The feed URL is baked in at build time (`RentierUpdateFeedUrl`), so a fork's build
  updates from the fork; it is build configuration, not a source literal.
- The `vpk` CLI that builds the packages must match the Velopack library in the app;
  `ReleasePackagingContractTests` compares the tool manifest with the package version.
- The previous release's full package lets `vpk` build a delta; the very first Velopack
  release has none.
- Windows: `vpk --noInst` because Velopack's own `Setup.exe` installs to
  `%LocalAppData%\Rentier`, which is the user data folder, and replaces it on install. The
  portable layout ships inside an InnoSetup installer instead: per-user only, to
  `%LocalAppData%\Programs\Rentier`, same `AppId` as every earlier installer. An all-users
  install (HKLM) cannot be replaced per-user, so setup asks the user to uninstall it first.
  The Apps entry name carries no version (the app rewrites `DisplayVersion` after updates;
  installers up to v1.3.1 put the version into the name too, so `InstalledAppsEntrySync` also
  resets the name);
  shortcuts start `Rentier.exe`, Velopack's launcher stub. Uninstall touches the install
  folder only, never user data.
- macOS: Velopack's self-updating `Rentier.app` in a DMG; its `.pkg` is not published. Linux:
  the AppImage only; a `.deb` installs root-owned files the app cannot replace. ReadyToRun is
  off on macOS and Linux (no benefit for Avalonia there).

**Provenance (#252)**
- Every release asset, including the feed JSON files, gets a signed build-provenance
  attestation from a job of its own (`attest`): `id-token: write` lets any step of a job mint
  the OIDC token that signs an attestation, so it is held only where nothing but first-party
  actions run. The release job, which runs a third-party action, can swap a file but never
  attest the swap. Before publishing, it verifies each file with `gh attestation verify
  --signer-workflow <repo>/.github/workflows/auto-release.yml --source-ref refs/heads/main
  --source-digest <sha>`; an unattested asset aborts the release.
- Real releases run from `main` only, because users verify downloads with
  `--source-ref refs/heads/main` (see `SECURITY.md`); a dry run may run on any branch and
  does no signing.

**Verification before publishing**
- Every package is the only download for its OS, so each is smoke-tested: `--smoke-test`
  (exits before Velopack) and `--smoke-test-update` (fails unless Velopack accepts the
  layout as installed). Windows installs `setup.exe` silently, checks the launcher starts
  the app, uninstalls, and checks user data survived. macOS runs the x64 app under
  Rosetta 2; Linux runs the AppImage through its own entry point
  (`APPIMAGE_EXTRACT_AND_RUN=1`, no FUSE).
- A release without a valid feed fails: installed apps find updates only through it.
- The previous tag comes from the version computation, not "second-newest tag", because a
  dry run pushes no tag.

## Consequences

`ReleasePackagingContractTests` reads the workflow and installer script; change them
together.
