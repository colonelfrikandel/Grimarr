namespace Grimarr;

public record Connection(string Url = "", string ApiKey = "", string Username = "", string Password = "");
public record PathMapping(string Remote, string Local);
public record Preferences(string Narration = "either", string Abridgement = "unabridged", int MinimumSeeders = 1, bool PreferM4b = true);
public record Settings
{
    public Connection Prowlarr { get; init; } = new("http://prowlarr:9696");
    public Connection Qbittorrent { get; init; } = new("http://qbittorrent:8080", Username: "admin");
    public Connection Audiobookshelf { get; init; } = new("http://audiobookshelf:80");
    public string LibraryId { get; init; } = "";
    public string LibraryRoot { get; init; } = "/data/audiobooks";
    public string AudiobookshelfLibraryPath { get; init; } = "";
    public string DownloadRoot { get; init; } = "/data/downloads";
    public string QbitSavePath { get; init; } = "";
    public string ImportMode { get; init; } = "hardlink-or-copy";
    public PathMapping[] PathMappings { get; init; } = [];
    public int[] IndexerIds { get; init; } = [];
    public Preferences Defaults { get; init; } = new();
    public int SearchIntervalMinutes { get; init; } = 360;
    public bool AutomationEnabled { get; init; }
    public bool ManualSelection { get; init; }
    public bool SearchCollections { get; init; } = true;
    public bool AutomaticFailedDownloadRecovery { get; init; }
    public int StallTimeoutMinutes { get; init; } = 1440;
}
public record Book
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Title { get; init; } = "";
    public string Author { get; init; } = "";
    public string Cover { get; init; } = "";
    public string CatalogId { get; init; } = "";
    public string Description { get; init; } = "";
    public string PublishedDate { get; init; } = "";
    public string Genre { get; init; } = "";
    public string CatalogUrl { get; init; } = "";
    public string AppleMetadataJson { get; init; } = "";
    public LibraryMatch[] LibraryMatches { get; set; } = [];
    public string LibraryResumeStatus { get; set; } = "wanted";
    public string DuplicateOverrideLibraryId { get; set; } = "";
    public string? AudiobookshelfItemId { get; set; }
    public string? VerifiedLibraryId { get; set; }
    public Preferences Preferences { get; init; } = new();
    public string Status { get; set; } = "wanted";
    public string AcquisitionMode { get; set; } = "prowlarr";
    public string Message { get; set; } = "Waiting for search";
    public double Progress { get; set; }
    public bool Suspended { get; set; }
    public string? TorrentHash { get; set; }
    public Release? SelectedRelease { get; set; }
    public TorrentFile[] CollectionOptions { get; set; } = [];
    public string[] CollectionFiles { get; set; } = [];
    public bool CollectionManualReview { get; set; }
    public string? ImportedPath { get; set; }
    public string? DownloadPath { get; set; }
    public string? FailureReason { get; set; }
    public DateTimeOffset? MissingSince { get; set; }
    public DateTimeOffset? LastProgressAt { get; set; }
    public DateTimeOffset? LastDownloadCheck { get; set; }
    public DownloadHealth? DownloadHealth { get; set; }
    public List<FailedRelease> FailedReleases { get; init; } = [];
    public DateTimeOffset AddedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset NextSearch { get; set; } = DateTimeOffset.MinValue;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool CanRemove => true;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool CanSelectUnsubmitted => Status is "wanted" or "queued" or "library-review" && string.IsNullOrEmpty(TorrentHash) && string.IsNullOrEmpty(ImportedPath);
}
public record LibraryMatch(string Id,string Title,string Author,bool SameAuthor);
// Never retain private download URLs in failure history.
public record FailedRelease(string Guid, int IndexerId, string? InfoHash, string Title, string Reason, DateTimeOffset At, bool Blocked = true);
public record Release
{
    public bool IsCollection { get; init; }
    public string Guid { get; init; } = "";
    public string Title { get; init; } = "";
    public string Indexer { get; init; } = "";
    public int IndexerId { get; init; }
    public string Protocol { get; init; } = "torrent";
    public string? DownloadUrl { get; init; }
    public string? MagnetUrl { get; init; }
    public string? InfoHash { get; init; }
    public string? TorrentData { get; init; }
    public int Seeders { get; init; }
    public bool SeedersKnown { get; init; } = true;
    public string? MetadataError { get; init; }
    public long Size { get; init; }
    public string? Language { get; init; }
    public string? Narration { get; init; }
    public string? Abridgement { get; init; }
    // Only populated by a provider that identifies the exact recording and rating source.
    public double? ListenerRating { get; init; }
    public int? RatingCount { get; init; }
    public string? RatingSource { get; init; }
}
public record TorrentFile(int Index, string Name, long Size, double Progress, int Priority);
public record CollectionSource(string Hash, string Author, Release Release, bool NeedsSetup);
public record RankedRelease(Release Release, double Score, bool Eligible, string[] Reasons);
public record ReleaseChoice(string SelectionId, RankedRelease Ranked, bool AlreadyTracked);
public record Activity(long Id, DateTimeOffset At, string BookId, string Title, string Message);
