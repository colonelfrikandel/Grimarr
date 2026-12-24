# Installation

## Requirements

- A Linux host with Docker Engine and the Docker Compose plugin. The examples below use Ubuntu-compatible shell commands.
- Git to clone the repository.
- Running Prowlarr, qBittorrent, and Audiobookshelf instances reachable from the Grimarr container.
- Filesystem access to completed downloads and the Audiobookshelf library directory.

Grimarr is built from source using the included Dockerfile. The Compose configuration starts Grimarr only; configure the other services separately.

## Download and configure

Clone the repository and create a local environment file:

```bash
git clone https://github.com/colonelfrikandel/grimarr.git
cd grimarr
cp .env.example .env
chmod 600 .env
nano .env
```

Configure these values in `.env`:

| Variable | Purpose | Default |
| --- | --- | --- |
| `PUID` / `PGID` | Container user and group IDs with access to the storage directories | `1000` / `1000` |
| `GRIMARR_CONFIG_DIR` | Host directory for the database and encryption keys | `./config` |
| `GRIMARR_DATA_DIR` | Host directory containing downloads and the audiobook library | `/srv/media` |
| `GRIMARR_BIND_IP` | Host interface on which to expose Grimarr | `127.0.0.1` |
| `GRIMARR_PORT` | Published web interface port | `8787` |
| `GRIMARR_IMAGE` | Local build tag; use a distinct tag when upgrading | `grimarr:local` |

Use `id -u` and `id -g` to find the current user's IDs, or specify another user/group with the required storage permissions.

## Storage

Set `GRIMARR_DATA_DIR` to a common parent such as `/srv/media`. Create or select two separate, non-nested folders under it:

```text
/srv/media/
├── downloads/
└── audiobooks/
```

These appear inside Grimarr as `/data/downloads` and `/data/audiobooks`. A single common `/data` mount allows hardlinks when both folders share a filesystem. The parent `/data` must also be writable: imports are staged in `/data/.grimarr-staging/` before being moved into the library. If the library is mounted separately and the final rename crosses mount boundaries, Grimarr stages a completed copy in the library's hidden `.grimarr-staging` directory before publishing it atomically.

Create all bind directories before starting Compose. Compose refuses missing paths instead of creating them as root. Their ownership must match `PUID:PGID`. With the current user's IDs and the default paths:

```bash
mkdir -p config
chmod 700 config
sudo install -d -m 0775 -o "$(id -u)" -g "$(id -g)" /srv/media /srv/media/downloads /srv/media/audiobooks
```

Use the actual `GRIMARR_CONFIG_DIR` and `GRIMARR_DATA_DIR` paths if you changed them. If `PUID:PGID` differs from the current user, arrange ownership for that account as well, including `config`. Do not recursively change ownership of an existing shared media tree; grant the selected account access to the relevant parent/download/library folders. Python 3.10+ is required only for the optional host backup tool.

## Start Grimarr

The default `GRIMARR_BIND_IP=127.0.0.1` permits access from the Docker host only. To access Grimarr from other devices, set it to the host's LAN IP or `0.0.0.0` to listen on all host interfaces. A Tailscale IP can also be used when Tailscale is configured on the host.

```bash
docker compose build grimarr
docker compose run --rm --no-deps grimarr password
docker compose up -d --no-build
docker compose logs -f grimarr
```

Open `http://localhost:8787` on the Docker host, or `http://SERVER_IP:8787` when listening on a network interface. Sign in with the password you initialized. Substitute the configured port if it differs from `8787`. Passwords have no length/composition restrictions and are saved only as a salted hash. To change one without restarting, see [passwords.md](passwords.md).

The initial build requires internet access to download images and dependencies. Catalog and indexer searches contact their upstream services, and catalog covers load from the catalog's image servers. The web interface assets are served locally.

## Homepage dashboard

Set `GRIMARR_DASHBOARD_STATS: 'true'` in the Grimarr container environment to enable `GET /api/dashboard/stats`. It returns only available, wanted, queued and failed book counts for a trusted dashboard without requiring a login. The endpoint is disabled by default. Configure a Homepage custom API widget to use this endpoint and keep the existing health endpoint for uptime. Public book details and settings still require authentication.
