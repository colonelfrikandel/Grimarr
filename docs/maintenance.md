# Updates and maintenance

Run these commands from the repository root. They update only Grimarr; existing download and library services keep running independently.

## Before updating

1. Pause automation in Settings → Profiles.
2. Record your image, Compose files, environment, user/group and mounts. Preserve these deployment settings privately.
3. Retain the exact old image and take a verified **complete config** backup, including keys, session state and the password hash.

```bash
docker image tag "$(docker inspect --format '{{.Image}}' grimarr)" grimarr:before-update
install -d -m 0700 "$HOME/grimarr-backups"
python3 scripts/config_backup.py backup --container grimarr --output "$HOME/grimarr-backups/config-before-update.tar.gz"
```

Use a new dated backup filename each time; the tool refuses overwrites. Substitute your actual container name. See [backup and restore](backup-and-restore.md) for permissions, verification and off-host copies.

## Install an update

For a source installation, select the reviewed commit/tag, set a distinct `GRIMARR_IMAGE` tag in `.env`, then build while the old app remains available:

```bash
docker compose build --pull --no-cache grimarr
docker compose up -d --no-build grimarr
docker compose ps
docker compose logs --tail=60 grimarr
```

For a packaged release, [verify and load the supplied image](releases.md), then update your existing image reference. Keep custom Compose files, media/config mounts, port, UID/GID and credentials. Do not replace a custom deployment with the generic example. No password initialization is needed for an existing valid config.

Before enabling automation again, sign in, check existing books and workflow stages, and run all three service connection tests. Confirm the selected library, paths, manual-selection and recovery settings. Check the version/revision reported by authenticated `/api/system`.

## Password changes

```bash
docker exec -it grimarr dotnet /app/Grimarr.dll password
```

Enter the new password twice. The hidden prompt saves only a salted hash, takes effect without restarting and revokes existing sessions. See [passwords](passwords.md) for initialization, migration and recovery details.

## Rollback

Stop Grimarr. Restore the matching complete pre-upgrade config into a **new directory**, select the retained old image and point its config bind mount at that restored directory. Keep the newer config separately. Preserve the matching deployment environment; pre-hash versions require their original environment password.

Do not roll back only the image: older binaries cannot decode private identifiers encrypted by newer versions. Config restoration does not rewind qBittorrent transfers or library files changed after the backup. Review those external changes before resuming automation.

## Check recovery safely

Use a disposable download folder and Audiobookshelf test library. Verify retrying a failed release, retrying an import after correcting permissions/mappings, restarting during a download, and retrying an Audiobookshelf scan. See [recovery behavior](usage.md#failed-downloads-and-import-recovery). Do not test disk exhaustion or permission failures on your real library; automated tests use isolated storage.
