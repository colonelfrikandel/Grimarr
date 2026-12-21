# Release status

Current feature candidate: **1.0.0-rc.4** (Settings password management and download diagnostics). The completed release-validation baseline below applies to **1.0.0-rc.3**, verified **2026-12-20**. RC4 verification will be recorded after its build is tested.

## GitHub Actions

- [Fresh baseline run](https://github.com/colonelfrikandel/Grimarr/actions/runs/50559079430): passed on `0bbd604`.
- [Security-refresh candidate](https://github.com/colonelfrikandel/Grimarr/actions/runs/50559493453): passed on `cc202a707e6e4d781f9a5e36310a554a2fa73230`.

The candidate artifact was downloaded from the successful GitHub run, checked against GitHub's published digest and every packaged checksum, loaded from its exported image, and deployed. Its image ID is `sha256:673f63ac529f9d45376e60229de57e3a7d3b3a4c63e0e6e9374fc7af9996eb85`.

## Security refresh

Fresh npm and direct/transitive NuGet audits reported no known vulnerable packages. Trivy 0.77.0 found 14 high findings and 267 package findings with available fixes in the previous runtime. Updating to .NET/ASP.NET Core **10.0.16** and current Ubuntu packages removed all high findings and all findings with available fixes.

| Candidate image scan | Findings |
| --- | ---: |
| Critical | 0 |
| High | 0 |
| Medium | 566 |
| Low | 11 |
| Embedded secrets | 0 |
| Findings with available fixes | 0 |

The remaining findings cover 170 unique CVEs and have no vendor fix reported by the scanner. They remain open; the image is not vulnerability-free. The advisory database was updated on 2026-12-19 and downloaded for the candidate scan on 2026-12-20. Exact timestamps, the pinned scanner digest, inventory and full findings are included in each release manifest/report. Release builds now pull fresh bases and disable Docker caching to avoid retaining an old OS upgrade layer.

## Verification

- 331 Linux backend/integration checks and the full desktop/mobile browser suite passed in CI and isolated server verification.
- 211 backend/media checks passed on the exact GitHub-built runtime; 208 Windows checks passed.
- Seven package tests, eight artifact/export-load checks and eight backup archive tests passed.
- 46 installation/upgrade/restore checks passed using the delivered Compose file against pre-security and current releases.
- Four network-isolated checks restored the full production config; 48 live-service checks exercised synthetic transfers, Apple metadata/artwork, duplicate review and confirmed Audiobookshelf indexing. Synthetic fixtures were cleaned up.
- Production is healthy. Existing books, library identities, service settings, storage mounts, hash-only password, sessions and automation preferences were preserved. A verified full rollback backup and the previous image are retained privately by the operator.

## Before stable v1.0

- Complete broader beta/version/storage coverage beyond the Linux/amd64 bind-mount baseline.
- Perform an off-host whole-system recovery drill covering deployment settings, media and other services.
- Review remaining vendor-unfixed findings and explicitly approve stable/public promotion.

Artifacts are unsigned and GitHub workflow artifacts have limited retention. Checksums provide integrity, not a publisher signature. No stable tag, public GitHub Release or registry publication is implied by candidate verification. Earlier milestone details remain available in Git history.
