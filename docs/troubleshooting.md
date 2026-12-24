# Troubleshooting

## Audiobook Bay through Jackett

Add Jackett's **AudioBook Bay** indexer (`https://audiobookbay.lu/`) as a Generic Torznab indexer in Prowlarr, using its per-indexer Torznab URL and API key. Select that Prowlarr indexer ID in Grimarr. Disable RSS for this bridge and use conservative query limits.

Grimarr reads the structured language and abridgement fields from matching Audiobook Bay detail pages and validates the page's public v1 info hash before constructing a magnet. It only contacts HTTPS detail URLs on `audiobookbay.lu`, does not follow redirects, bounds response size/time, spaces requests, and caches results. Up to three plausible detail pages are fetched per search; unavailable or unverified details remain ineligible. No login or paid direct-download links are used.

Jackett's Audiobook Bay seeder count is a placeholder. Grimarr displays it as **unknown**, gives no seeder score, and requires **minimum seeders = 0** to allow those releases. This does not guarantee peers are available. Individual episodes/parts are rejected for whole-book requests, and explicit book numbers must match. Audio Immersion Tunnel editions are treated as dramatized.

Keep automation off while testing the connection and inspecting release reasons. The normal title, author, language, and edition checks still apply; a working indexer does not guarantee a matching release.

Back up the **entire config directory**, including the database and `keys/`. Stop Grimarr while copying SQLite files, or use a SQLite-aware backup. The keys are needed to decrypt saved credentials. Protect access to this folder: its keys and database together can recover credentials.

- **No download:** enable automation and inspect release rejection reasons. Indexers must support audiobook/category 3030 searches.
- **Connection fails:** check service addresses from the container's network, credentials, and qBittorrent's Web UI access rules.
- **Files not found:** check Docker mounts and path mappings.
- **Access denied:** the container UID/GID must read downloads and write the library and its parent.
- **Imported but not visible:** verify Audiobookshelf watches the same host folder. Scan failures preserve imports and retry separately.
- **Torrent missing/error:** retry the same release or search for a replacement. Automatic replacement is opt-in; torrents and files are never deleted by recovery.
