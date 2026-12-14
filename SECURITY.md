# Security Policy

Rentier keeps sensitive data on your computer: your JMBG and address, your income history, and
mailbox credentials (in your operating system's credential store). It also updates itself. This
page says how to report a problem and how far you can trust a download or an update.

## Supported versions

Only the latest release receives security fixes. Rentier updates itself, so staying on the
latest version needs nothing more than accepting the update when it is offered.

## Reporting a vulnerability

Please **do not open a public issue** for a security problem. Report it privately through
GitHub: on the repository's **Security** tab choose **Report a vulnerability**
([direct link](https://github.com/dj-milenkovic/rentier/security/advisories/new)). Describe what
you found and how to reproduce it. Never include your own tax data, statements or credentials.

The answer comes in the private advisory. Once a fix is released, the advisory is published,
crediting you unless you prefer otherwise.

## Verifying a download

Each release lists **SHA256 checksums**. They show that a download is complete and undamaged.
They are published next to the files, though, so anyone who could replace a file could replace
its checksum too. They do not show who built the file.

That is what **build provenance** is for. The release workflow
(`.github/workflows/auto-release.yml`) signs a [SLSA provenance](https://slsa.dev/provenance)
attestation for every published file: the installers and packages, the Velopack update
packages (`.nupkg`) and the update feeds (`releases.<channel>.json`). Each attestation is signed
through [Sigstore](https://www.sigstore.dev/) with a short-lived certificate that GitHub issues
to that workflow alone, and it records the repository, branch, commit and workflow run. Before a
release is published, the workflow checks every file against these attestations and stops if
any file fails.

To check a file yourself, install the [GitHub CLI](https://cli.github.com/), sign in once with
`gh auth login`, and run:

```sh
gh attestation verify <file> --repo dj-milenkovic/rentier \
  --signer-workflow dj-milenkovic/rentier/.github/workflows/auto-release.yml \
  --source-ref refs/heads/main
```

`Verification succeeded!` means the file is byte for byte what the release workflow built from
the `main` branch of this repository. Any other result means: do not run the file. The
`--source-ref` part matters, because releases are published only from `main`, while the same
workflow file can also run on other branches.

## Code signing

The Windows and macOS packages are **not code-signed yet**. Signing needs a paid publisher
identity: an Azure Trusted Signing account or a certificate for Windows, and an Apple Developer
ID with notarization for macOS. That is deferred for now. Until then:

- **Windows** SmartScreen shows "Windows protected your PC" when you run the installer or
  `Rentier.exe` from the ZIP for the first time.
- **macOS** Gatekeeper says it could not verify that Rentier is free of malware the first time
  you open it.

Only allow Rentier past these warnings when you downloaded the file from this repository's
[Releases](https://github.com/dj-milenkovic/rentier/releases) page yourself, ideally after the
check above. [Getting Started](docs/en-US/GETTING-STARTED.md#verify-your-download-optional)
shows how to allow it.

## How updates are trusted

Rentier downloads updates from this repository's GitHub Releases over HTTPS. Velopack checks
each downloaded package against the hash in the update feed (`releases.<channel>.json`). The feed
comes from the same release, though, so this catches damaged downloads, not tampering. **The
updater does not check attestations or signatures.** An update is therefore only as trustworthy
as the release itself.

What protects a release:

- Releases are built and published only by the release workflow, from `main`, by a maintainer.
- Every action in the workflows is pinned to a full commit hash.
- Each job gets only the permissions it needs. The job that signs attestations runs nothing but
  GitHub's own actions. The job that publishes the release, which runs a third-party action,
  cannot sign.
- Every file is checked against its attestation before the release is published.

What this does **not** cover: someone who steals a maintainer's GitHub account or token could
upload files to a release directly, without the workflow. Those files would have no valid
attestation, so the check above would catch them, but the updater would not. If a release ever
looks wrong, verify its files and report it as described above.
