# Service configuration

For an existing deployment, see [Update and test](maintenance.md). It covers preserving your config and encryption keys, upgrading an existing deployment, rollback, and testing failure recovery.

For verified offline config archives and restoration into a fresh directory, see [Backup and restore](backup-and-restore.md). Back up media and deployment secrets separately. A database-only copy is insufficient to recover encrypted credentials and release identities.

In **Settings**, enter and test your service URLs and credentials:

| Service | Example host URL | Credentials |
| --- | --- | --- |
| Prowlarr | `http://192.168.1.10:9696` | API key |
| qBittorrent | `http://192.168.1.10:8080` | Web UI username/password |
| Audiobookshelf | `http://192.168.1.10:13378` | API token with library/scan access |

Test Audiobookshelf to load and select your library. Its internal Docker port is often 80, mapped to host port 13378. Every URL/port is editable.

URLs must be reachable **from Grimarr's container**. `localhost` means the container itself. Docker service names require a shared Docker network; published host addresses can be used without joining that network. If qBittorrent uses a VPN container, use the Web UI address exposed by that setup. Use an Audiobookshelf URL also reachable by the browser for the “Open Audiobookshelf” button.

Configure the download/library roots, and optionally the save path as seen by qBittorrent. Audiobookshelf must watch the same host library folder Grimarr imports into.

If qBittorrent reports `/downloads/Some Book`, but Grimarr sees `/data/downloads/Some Book`, add a path mapping:

| qBittorrent prefix | Grimarr prefix |
| --- | --- |
| `/downloads` | `/data/downloads` |

These must refer to the same files. Mapping translates paths; it does not transfer files between machines. Symlinks in import paths are rejected; mount the real folder.

Choose your defaults, enable automation, and save. Add a book to search on the next worker cycle (normally within 15 seconds). Books without eligible releases are searched at the configured interval. Service/import errors retry after five minutes, or use **Retry now**.
