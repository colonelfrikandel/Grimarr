<p align="center">
  <img src="docs/assets/banner.svg" alt="Grimarr — your next listen, on your shelf." width="100%" />
</p>

<p align="center">
  <a href="https://github.com/colonelfrikandel/Grimarr/actions/workflows/ci.yml"><img src="https://github.com/colonelfrikandel/Grimarr/actions/workflows/ci.yml/badge.svg" alt="Build and verify" /></a>
  <a href="docs/release-status.md"><img src="https://img.shields.io/badge/version-1.0.0--rc.4-a9b8ff" alt="Version 1.0.0-rc.4" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-blue" alt="GPL-3.0 license" /></a>
</p>

**Grimarr is a self-hosted audiobook manager.** Find a book, choose a release, and follow it from download to your Audiobookshelf library.

**Prowlarr or Quick Add → qBittorrent → validated import → Audiobookshelf**

## What it does

- **Two ways to add books.** Search with Prowlarr, or paste an info hash/magnet or upload a torrent with Quick Add.
- **Metadata you can review.** Detect title/author, choose an Apple Books edition, and import its cover, description and tags.
- **Your release, your choice.** Automatic matching or manual selection, with narration, edition and seeder preferences.
- **Collection downloads.** Select individual audiobooks from author or series collections and reuse the same torrent for future books.
- **Recovery built in.** Persistent progress, failed-release history, import retries and optional replacements.
- **A confirmed place on your shelf.** Review duplicates and verify Audiobookshelf indexing after import.

## Get started

Grimarr runs on **Linux/amd64 with Docker Compose**. You need qBittorrent, Audiobookshelf and access to their shared media folders. Add Prowlarr if you want indexer search; Quick Add works independently.

1. Follow the [installation guide](docs/installation.md) to create the storage folders, build and start Grimarr.
2. Set up your [service connections and paths](docs/configuration.md).
3. [Add your first audiobook](docs/usage.md), review its details, and enable automation when ready.

Already running Grimarr? Read [updating and maintenance](docs/maintenance.md) and take a [complete config backup](docs/backup-and-restore.md) first.

## Documentation

| Guide | What you'll find |
| --- | --- |
| [Installation](docs/installation.md) | Requirements, Docker setup and folder permissions |
| [Configuration](docs/configuration.md) | Service URLs, libraries and path mappings |
| [Using Grimarr](docs/usage.md) | Quick Add, Apple metadata, duplicates and recovery |
| [Maintenance](docs/maintenance.md) | Updates, password changes and rollback |
| [Backup & restore](docs/backup-and-restore.md) | Verified full-config archives and restore drills |
| [Troubleshooting](docs/troubleshooting.md) | Connection, import and indexer problems |
| [Development](docs/development.md) | Local builds, tests and the code map |
| [Releases](docs/releases.md) | Packaged images, source, checksums and release scope |

## Release status

**1.0.0-rc.4 is a release candidate.** GitHub Actions, live-service checks and the fresh security scans are recorded in [release status](docs/release-status.md). Broader beta/storage coverage and whole-system recovery remain before stable promotion. Pure v2 torrents, archive extraction, splitting individual audio files and quality upgrades are not supported; see [current limits](docs/usage.md#limits).

See the [changelog](CHANGELOG.md), [security policy](SECURITY.md) and [third-party notices](THIRD_PARTY_NOTICES.md). Grimarr is independent of Servarr and licensed under [GPL-3.0](LICENSE).
