# Release status

Deployed and verified **1.0.0-rc.4** on **2026-12-21**, including Settings password management and download diagnostics. The tested application revision is `43e9aae9cba6ca38a384b87d84f69dca8f35bbd0`; later documentation-only commits do not change this artifact.

## GitHub Actions

- [RC4 release build](https://github.com/colonelfrikandel/Grimarr/actions/runs/50887871283): passed on `43e9aae`.
- [RC4 pull-request checks](https://github.com/colonelfrikandel/Grimarr/actions/runs/50887882955): passed.
- [Previous security-refresh candidate](https://github.com/colonelfrikandel/Grimarr/actions/runs/50559493453): passed on `cc202a7`.

The candidate artifact was downloaded from the successful GitHub run, checked against GitHub's published digest and every packaged checksum, loaded from its exported image, and deployed. Its image ID is `sha256:4eb20705ed9c370175e225d3c390087a0e3fa6c5cebb350f8fa19e45105c5617`.

## Security refresh

Fresh npm and direct/transitive NuGet audits reported no known vulnerable packages. The scanned RC4 runtime retains .NET/ASP.NET Core **10.0.16** and current Ubuntu packages, with no critical/high findings or findings with available fixes reported by Trivy 0.77.0.

| Candidate image scan | Findings |
| --- | ---: |
| Critical | 0 |
| High | 0 |
| Medium | 566 |
| Low | 11 |
| Embedded secrets | 0 |
| Findings with available fixes | 0 |

The remaining findings cover 170 unique CVEs and have no vendor fix reported by the scanner. They remain open; the image is not vulnerability-free. The advisory database was updated and downloaded for the candidate scan on 2026-12-21. Exact timestamps, the pinned scanner digest, inventory and full findings are included in each release manifest/report. Release builds pull fresh bases and disable Docker caching to avoid retaining an old OS upgrade layer.

## Verification

- 390 Linux backend/integration checks and the full desktop/mobile browser suite passed in CI and isolated server verification, including 24 password/diagnostics integration checks.
- 246 backend/media checks passed on the exact GitHub-built runtime; 243 Windows checks passed.
- Eight package tests, eight artifact/export-load checks and eight backup archive tests passed.
- 46 installation/upgrade/restore checks passed using the delivered Compose file against pre-security and current releases.
- Four network-isolated checks restored the full production config; 50 live-service checks exercised synthetic transfers, native qBittorrent diagnostics, Apple metadata/artwork, duplicate review and confirmed Audiobookshelf indexing. Synthetic fixtures were cleaned up.
- Password checks covered incorrect current passwords, mismatched confirmation, empty/Unicode passwords, concurrent reset protection, rate limits and revocation of existing sessions. Diagnostic checks covered missing peers, pauses, storage errors, outages, stale metrics and preserving recovery timers without starting/resuming transfers.
- Production is healthy. All seven existing books, library identities, service settings, storage mounts, hash-only password, sessions and automation preferences were preserved. Production desktop/mobile checks confirmed the new masked password form and existing Quick Add/Apple flows without submitting downloads or changing the password. A verified full rollback backup and the previous image are retained privately by the operator.

## Before stable v1.0

- Complete broader beta/version/storage coverage beyond the Linux/amd64 bind-mount baseline.
- Perform an off-host whole-system recovery drill covering deployment settings, media and other services.
- Review remaining vendor-unfixed findings and explicitly approve stable/public promotion.

Artifacts are unsigned and GitHub workflow artifacts have limited retention. Checksums provide integrity, not a publisher signature. No stable tag, public GitHub Release or registry publication is implied by candidate verification. Earlier milestone details remain available in Git history.
