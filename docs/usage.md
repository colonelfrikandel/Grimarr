# Using Grimarr

## Manual release selection

For manual downloads, turn on **Settings → Profiles → Choose releases manually**. New books wait for your choice. Open a book, edit **Release search** if needed (for example, `Mage Tank` rather than a catalog subtitle), and click **Search download options**. Check one or more results and click **Download selected**. Each choice becomes a separate tracked entry, named after its release; the first replaces the original waiting entry. On a completed book, **Choose more downloads** adds new entries and preserves the existing book. Already tracked standalone releases are rejected. Shared collections can be selected again for another book. Choices can override automatic title/edition/language/seeder matching, so inspect the displayed warnings. Torrent validation and Audiobook Bay detail verification still apply. For a collection, choose one release and review its individual audio files. Results expire after 30 minutes or a server restart; search again if needed. Existing downloads keep progressing when you switch modes. If searching/importing is disabled, selections are queued until it is enabled.

## Author and series collections

**Settings → Profiles → Search collections** is enabled by default. If a standalone edition cannot be matched, Grimarr searches by series (when available in the book title) and author for collections. It checks the file list and selects a confidently matched recording using the book's preferences. When filenames or edition information are ambiguous, the book displays **Choose collection files**. Filter the list, select every audio file for the desired recording, and confirm the selection.

For a known collection magnet, info hash, or torrent file, select **Download from a collection** in Quick Add and enter the individual book's title and author. New collection magnets require qBittorrent 5 or later for metadata-only initialization. A `.torrent` file can be added stopped on older supported versions.

Grimarr downloads the chosen files and imports them into a single audiobook directory using the requested book's metadata. When you add another book from a collection, Grimarr can reuse the same torrent and enable its additional files. Previously enabled files and imported audiobooks are retained. The collection registry survives restarts and individual book removal.

## Quick Add or Prowlarr search

Open **Add audiobook** and choose one of two options:

- **Search with Prowlarr:** find a book in Apple Books or enter its title/author, then use Grimarr's automatic matching or manual release choices as before.
- **Quick Add:** paste a 40-character hexadecimal or 32-character base32 v1 info hash, paste a magnet link, or upload a v1/hybrid `.torrent` file up to 16 MB. Enter the title and author used to organise the imported book, then click **Add download** (or **Queue download** while automation is paused).

Quick Add uses the exact release you provide, independently of the manual-selection setting. Check the language, edition, and contents yourself; Prowlarr matching is bypassed for that download. Grimarr applies the existing `grimarr` category, tracking tag, configured save path, audio validation, staged import, and Audiobookshelf scan workflow. Duplicate standalone torrent identities and existing title/author entries are rejected. Collection torrents can be reused for different books. Uploaded metadata and private magnet parameters are encrypted in the config database and omitted from public API responses.

Prowlarr is optional for Quick Add. Audiobookshelf and the download/storage settings are still required for the automated workflow. A hash/magnet may wait for peers to supply metadata; supplying a `.torrent` file avoids that metadata lookup but does not supply missing audio pieces or seeders. Generic HTTP download links and pure-v2 torrents are not supported.

Quick Add automatically suggests the title and author from a magnet's display name (`dn`) or a torrent's internal name. Common `Author - Title`, numbered `Title - Author`, and `Title by Author` names are recognised, with common format tags removed. These are suggestions: check and edit both fields before clicking Add. Your manual corrections are retained when a newer preview arrives; **Restore detected details** explicitly restores the current suggestions. A preview does not add a torrent, contact peers/indexers, or create a book. A bare hash, a magnet without a display name, or an unidentifiable author requires manual entry.

To look up a cover and edition details, click **Find Apple Books matches** after reviewing the detected title and author. The search text is editable. Compare covers, descriptions, authors, release dates, and genres, then explicitly choose the correct edition. You can correct the title and author again before adding; the chosen cover and details are saved in Grimarr. **Use manual details** clears the match. No matches or an unavailable catalog still allow manual entry. Only the search text is sent to Apple; torrent files, info hashes, and tracker parameters are not included in the lookup. Searches use the US audiobook catalog. Choices expire after 15 minutes or a server restart; search again if prompted. Changing the download source clears its selected match. Lookup alone never creates a book or starts a download.

Selected Apple Books artwork is downloaded into the staged import as `cover.jpg` or `cover.png`. Audiobookshelf's `metadata.json` receives the reviewed title/author, description, publication date/year, genres, genre-based tags, explicit-content flag, and any other supported structured fields Apple actually supplies (such as publisher, narrator, or ISBN). Unknown fields are left unset; the US storefront does not establish the recording's language. Apple normally supplies genre categories rather than separate tags, so those categories populate both genres and tags. The complete selected Apple response and catalog link are retained in `apple-books.json` beside the audio, including fields Audiobookshelf cannot represent. Your Audiobookshelf library must allow its metadata-file scanner source (enabled and highest priority by default). Source audio and source artwork remain untouched. Cover download errors, oversized/invalid images, and unsupported artwork URLs leave the import unpublished and retryable through **Retry import**; it does not re-download the audio. Completed imports recover after a restart without requiring Apple again.

Failed Quick Add releases wait for **Retry this release**, or an explicit **Search Prowlarr for replacement**. They do not silently switch to Prowlarr when automatic failed-download replacement is enabled. A replacement search explicitly changes that book to the Prowlarr workflow.

## Existing-library checks and indexing confirmation

Before a new Prowlarr or Quick Add download, Grimarr checks every page of the selected Audiobookshelf library for possible existing audiobooks. Matching normalizes title punctuation and accents, preserves volume numbers, and treats subtitle variants or uncertain authors as review candidates. It does not identify a recording's language, narration, or abridgement from its title. Library outages or incomplete responses hold the new download for retry instead of assuming the book is absent.

The current check supports up to 20,000 items. Larger or incomplete library responses hold the download instead of silently skipping part of the library.

**Review existing book** holds acquisition until you choose **Use this existing audiobook**, **Download another copy**, or **Check Audiobookshelf again**. Selecting an existing item rechecks its availability and saves a reference without importing, adopting files, or starting a torrent. Downloading another copy is an explicit override for that book and selected library. Changing libraries requires a fresh check. Retry and resume do not dismiss a warning.

If your Grimarr library root corresponds to a subfolder of the Audiobookshelf library, or that library has multiple folders, set **Media Management → Audiobookshelf library path** to the same root as Audiobookshelf sees it (for example `/audiobooks/grimarr`). Index confirmation then checks that exact remote directory. With this blank, the relative directories in the two library roots must agree.

If audio is indexed at the imported directory but its title/author differs (for example, you edited metadata in Audiobookshelf), Grimarr presents **Review indexed audiobook**. **Confirm this indexed audiobook** revalidates the selected item at that directory, then links it without changing titles, metadata, audio, or artwork. A missing item or an item at another directory cannot be accepted.

After import, **Import complete** means the files are staged successfully but the scan request is pending. **Waiting for indexing** means the scan was requested, but Audiobookshelf has not yet confirmed readable audio at the imported relative directory with the reviewed title/author. Grimarr polls for confirmation, and **Check indexing again** can request another scan. **On your shelf** means an Audiobookshelf item was confirmed and its identity saved. A similar title at another directory is insufficient. Old imported records remain **Imported (unverified)** until you choose **Confirm Audiobookshelf indexing**. Existing available references are not continuously revalidated; full library adoption and ongoing synchronization are outside this step.

## Failed downloads and import recovery

Missing torrents get a two-minute confirmation window before becoming **Download failed**. qBittorrent `error` and `missingFiles` states also fail explicitly. Active downloads with no progress fail after **Settings → Profiles → Stall timeout** (default 1440 minutes). Set this to 0 to disable, or 15–10080 minutes. Paused/stopped, queued, checking, moving, and allocating torrents do not count toward the stall timer. Service outages retry without blocking a release.

Open a failed book to choose:

- **Retry this release:** remove its block and reconnect to the existing torrent, or resubmit the same release if it is missing.
- **Search for replacement:** return the book to monitoring while retaining blocked-release history. Automatic mode chooses the next eligible release; manual mode waits for your selection.
- **Clear failed-release blocklist:** allow previously failed releases again while retaining failure history.

**Automatically replace failed downloads** is off by default. Enable it in Profiles to search for alternatives after a missing, errored, or stalled download. Manual selection and paused monitoring still require user action. Recovery never removes torrents or their files; old transfers can continue consuming space and bandwidth until you manage them in qBittorrent.

Completed downloads enter a separate import stage. Invalid audio or storage errors show **Import needs attention**; fix the files, permissions, free space, or mappings and click **Retry import**. Import retries use the saved completed-download path, even if the torrent was removed. Private staging folders are rebuilt on retry, and a completed atomic import can be recovered after a restart. Audiobookshelf scan failures retain the import and retry separately.

## Download diagnostics

Open a downloading or failed book to see **Download diagnostics**. Grimarr explains metadata lookup, missing peer connections, queue limits, pauses, file checks, moving/allocation, storage problems and missing torrents. A configured stall timeout remains separate from an observation that peers are unavailable.

The panel shows connected seeds, tracker-reported seeds, other connected peers, download speed, estimated time, availability and sample/check timestamps. Missing counters and unknown ETAs are shown as **Unknown**, not zero. Availability of 1.0× represents a complete set of pieces; reported seeds are not a guarantee of reachable peers. Transfers can make progress using partial peers without a connected seed.

**Refresh diagnostics** explicitly reads current qBittorrent status. It works while monitoring/automation is paused and does not add/resume a torrent, import files, change failure history, reset stall/missing timers or retry a failed release. Connection problems retain clearly marked older metrics and do not blocklist the release. Failed books still require **Retry this release** or an explicit replacement choice.

## Limits

- **Listener ratings are not available yet.** Automatic selection currently uses release matching, edition preferences, format preference, and seeder availability.
- Matching is strict: all title/author words must match, English must be identified, and the requested abridgement must be identifiable. Poorly labelled releases remain monitored. Inspect rejection reasons on the book's detail screen. Matching is heuristic and cannot guarantee recording identity.
- No archive extraction, splitting of audio files containing multiple books, conversion, quality upgrades, or bulk existing-library adoption yet. A duplicate review can link a tracked book to an existing item.
- One managed audiobook per title/author. Preferences are editable while waiting for a release; simultaneous recordings of one book are not supported yet.
- BitTorrent v1 and hybrid torrents are supported. Pure v2 torrents and direct third-party download URLs without a Prowlarr proxy are not supported yet.
- “On your shelf” requires a confirmed Audiobookshelf item at the imported directory with matching reviewed metadata and readable indexed audio. Scan requests and unresolved indexing/review states remain separate.
- Pause monitoring suspends Grimarr's work, not qBittorrent's transfer. Retry resumes the current stage with the same selected release; replacement searches exclude blocked failures.
- **Delete book** removes a Grimarr entry at any stage, including paused, failed, downloading and completed books. Confirm **Delete from Grimarr** to stop monitoring and keep its audiobook in Audiobookshelf. Queued, downloading, failed and collection-review torrents owned by Grimarr are removed from qBittorrent unless another book shares the torrent. Download files, completed torrents and activity history are retained. If the download client cannot confirm removal, the entry is retained for retry.
- For a confirmed Audiobookshelf item, optionally check **Also delete from Audiobookshelf**, then choose **Delete from both**. Audiobookshelf removes the linked item, its library files and listening progress. Grimarr checks the linked item and library before deletion, refuses shared or mismatched items, and keeps the entry if the operation cannot be confirmed. Already removed items can be cleared when their imported files are gone.
- Audio validation checks readable audio streams and positive duration, not a full decode or the book's actual contents.
