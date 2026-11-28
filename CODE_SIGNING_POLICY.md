# Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org)

> SilkyScroll has applied for free code signing through SignPath Foundation. Until the project is accepted, releases are not code-signed. Each release's notes say whether its Windows download is signed.

## What is signed

Only `SilkyScroll.exe`, the Windows program, built by the [Release workflow](.github/workflows/release.yml) on GitHub-hosted runners from the source code in this repository. Nothing built anywhere else is signed. The macOS app is not part of this signing.

Every signed file carries the product name **SilkyScroll** and the version of the release.

## Team roles

| Role | Members |
|---|---|
| Committers and reviewers | [hyperdrive00](https://github.com/hyperdrive00) |
| Approvers | [hyperdrive00](https://github.com/hyperdrive00) |

- **Committers** may change the source code without further review.
- **Reviewers** review every change proposed by anyone else (for example a pull request) before it is merged.
- **Approvers** approve each signing request by hand, for each release.

All team members use multi-factor authentication for GitHub and for SignPath.

## Privacy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

SilkyScroll makes no network connections at all. It uses no third-party components or online services.
