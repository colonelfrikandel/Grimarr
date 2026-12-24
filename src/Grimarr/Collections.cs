using System.Text.RegularExpressions;

namespace Grimarr;

public static class CollectionMatching
{
    public static bool IsAudio(string name) => Path.GetExtension(name).ToLowerInvariant() is ".mp3" or ".m4b" or ".m4a" or ".flac" or ".ogg" or ".opus";

    public static bool SafeName(string name) => name.Length>0 && !name.Contains('\\') && !Regex.IsMatch(name,@"^[A-Za-z]:") && (!OperatingSystem.IsWindows() || !name.Contains(':')) && !name.Any(char.IsControl)
        && name.Split('/').All(p=>p is not ("" or "." or ".."));

    // A torrent's root may describe the entire collection. Match the actual book folder or file.
    private static string[] Components(string name) => name.Split('/');
    private static string? BookGroup(Book book, TorrentFile file)
    {
        var parts=Components(file.Name);
        for(var i=0;i<parts.Length;i++)
        {
            var component=i==parts.Length-1 ? Path.GetFileNameWithoutExtension(parts[i]) : parts[i];
            if(!Ranking.IsCollection(component) && Ranking.ContainsWords(component,book.Title))return string.Join('/',parts.Take(i+1));
        }
        return null;
    }
    public static bool HasTitle(Book book,IEnumerable<TorrentFile> files) => files.Any(f=>IsAudio(f.Name) && BookGroup(book,f)!=null);

    public static (int[] Disable,int[] Enable) Priorities(IEnumerable<TorrentFile> files, IReadOnlySet<string> wanted, bool initialize) =>
        (initialize ? files.Where(f=>!wanted.Contains(f.Name) && f.Priority!=0).Select(f=>f.Index).ToArray() : [],
            files.Where(f=>wanted.Contains(f.Name) && f.Priority==0).Select(f=>f.Index).ToArray());

    public static string[] Suggest(Book book,Release release,IEnumerable<TorrentFile> files)
    {
        if(book.Preferences.Narration=="standard" && (release.Narration=="dramatized" || Ranking.IsDramatized(release.Title)))return [];
        var evidence=string.Join(' ',Regex.Matches(release.Title,@"\b(english|eng|german|deutsch|french|francais|dutch|nederlands|spanish|espanol|russian|italian|polish|unabridged|abridged)\b",RegexOptions.IgnoreCase).Select(m=>m.Value));
        // A group must describe a complete book. Ambiguous multipart names or competing recordings require review.
        var groups=files.Where(f=>IsAudio(f.Name) && SafeName(f.Name)).GroupBy(f=>BookGroup(book,f)).Where(g=>g.Key!=null);
        var matches=new List<string[]>();
        foreach(var group in groups)
        {
            var entries=group.ToArray();
            if(entries.Length>1 && (entries.Any(f=>Path.GetExtension(f.Name).Equals(".m4b",StringComparison.OrdinalIgnoreCase)) || entries.Select(f=>Path.GetExtension(f.Name).ToLowerInvariant()).Distinct().Count()!=1))continue;
            if(entries.Length==1 && group.Key==entries[0].Name && !Path.GetExtension(entries[0].Name).Equals(".m4b",StringComparison.OrdinalIgnoreCase))continue;
            var matching=entries.Where(f=>Ranking.Rank(book,release with { IsCollection=false,Title=book.Author+" "+evidence+" "+string.Join(' ',Components(f.Name).Where(p=>!Ranking.IsCollection(p))),
                MetadataError=null }).Eligible).ToArray();
            if(matching.Length!=entries.Length)continue;
            // Separate edition or disc subdirectories within one matching folder require review.
            if(entries.Select(f=>Path.GetDirectoryName(f.Name)).Distinct().Count()!=1)continue;
            matches.Add(entries.Select(f=>f.Name).ToArray());
        }
        return matches.Count==1 ? matches[0] : [];
    }
}

public sealed partial class Workflow
{
    private static bool CollectionCandidate(Book book,Release release) => release.IsCollection && CanChoose(release)
        && Ranking.ContainsWords(release.Title,book.Author) && release.MetadataError==null
        && !book.FailedReleases.Any(f=>f.Blocked && SameRelease(f,release));

    private async Task<List<Release>> FindReleases(Settings settings,Book book,CancellationToken ct,string? query=null,bool manual=false)
    {
        List<Release> results=string.IsNullOrWhiteSpace(settings.Prowlarr.ApiKey) ? [] : await integrations.Search(settings,book,ct,query,manual);
        if(settings.SearchCollections && (manual || !results.Any(r=>Rank(book,r).Eligible)))
        {
            if(!string.IsNullOrWhiteSpace(settings.Prowlarr.ApiKey) && (!manual || string.IsNullOrWhiteSpace(query) || results.Count==0) && !string.Equals(query,book.Author,StringComparison.OrdinalIgnoreCase))
            {
                var separator=book.Title.IndexOf(':');
                if(separator>0)
                {
                    var series=book.Title[..separator].Trim()+" "+book.Author;
                    if(!series.Equals(query,StringComparison.OrdinalIgnoreCase))
                    {
                        var seriesResults=await integrations.Search(settings,book,ct,series,manual);
                        results.AddRange(seriesResults.Where(r=>r.IsCollection && Ranking.ContainsWords(r.Title,book.Author)));
                    }
                }
                var broader=await integrations.Search(settings,book,ct,book.Author,manual);
                results.AddRange(broader.Where(r=>r.IsCollection && Ranking.ContainsWords(r.Title,book.Author)));
            }
            results.AddRange(store.Collections().Where(c=>Ranking.ContainsWords(c.Author,book.Author)).Select(c=>c.Release));
        }
        return results.Select(WithHash).DistinctBy(r=>!string.IsNullOrEmpty(r.InfoHash) ? r.InfoHash.ToLowerInvariant() : $"{r.IndexerId}:{r.Guid}").ToList();
    }

    private async Task<bool> ReuseCollection(Settings settings,Book book,CancellationToken ct)
    {
        var known=store.Collections().Where(c=>Ranking.ContainsWords(c.Author,book.Author) && !book.FailedReleases.Any(f=>f.Blocked && SameRelease(f,c.Release,c.Hash))).ToArray();
        if(known.Length==0)return false;
        using var qbit=await integrations.Qbittorrent(settings,ct);
        foreach(var source in known)
        {
            if((await qbit.Info(source.Hash,ct)).Length==0)continue;
            var files=await qbit.Files(source.Hash,ct);
            if(!CollectionMatching.HasTitle(book,files))continue;
            book.SelectedRelease=source.Release;book.TorrentHash=source.Hash;book.Status="queued";
            book.Message="Reusing an existing collection";store.Save(book);return true;
        }
        return false;
    }

    public async Task ReviewCollection(Book book,int[]? indexes,bool skip,CancellationToken ct)
    {
        if(book.Status!="collection-review" || book.TorrentHash==null || book.SelectedRelease?.IsCollection!=true)
            throw new InvalidOperationException("This audiobook is not awaiting collection file selection.");
        if(skip)
        {
            book.FailedReleases.Add(new(book.SelectedRelease.Guid,book.SelectedRelease.IndexerId,book.TorrentHash,book.SelectedRelease.Title,"Collection skipped during review",DateTimeOffset.UtcNow));
            book.Status="download-failed";Replace(book);return;
        }
        if(indexes==null || indexes.Length==0 || indexes.Distinct().Count()!=indexes.Length || indexes.Length>book.CollectionOptions.Length)
            throw new InvalidOperationException("Choose one or more audio files for this audiobook.");
        using var qbit=await integrations.Qbittorrent(store.Settings(),ct);
        var files=await qbit.Files(book.TorrentHash,ct);
        var selected=book.CollectionOptions.Where(f=>indexes.Contains(f.Index)).ToArray();
        if(selected.Length!=indexes.Length || selected.Any(f=>!CollectionMatching.IsAudio(f.Name) || !CollectionMatching.SafeName(f.Name) || !files.Any(n=>n.Index==f.Index && n.Name==f.Name && n.Size==f.Size)))
            throw new InvalidOperationException("The selected collection files changed. Skip the collection and search again.");
        book.CollectionFiles=selected.OrderBy(f=>f.Index).Select(f=>f.Name).ToArray();book.CollectionOptions=[];book.Status="queued";book.NextSearch=DateTimeOffset.MinValue;
        book.Message="Selected audiobook files queued";store.Save(book);
    }

    private async Task AdvanceCollection(Settings settings,Book book,CancellationToken ct)
    {
        using var qbit=await integrations.Qbittorrent(settings,ct);
        var release=book.SelectedRelease!;
        if(book.TorrentHash==null)
        {
            var prepared=await integrations.Prepare(settings,release,ct);
            if (book.FailedReleases.Any(f=>f.Blocked && SameRelease(f,release,prepared.Hash)))
            { FailDownload(book,"Collection resolves to a blocked torrent");return; }
            release=release with { InfoHash=prepared.Hash,MagnetUrl=prepared.Magnet ?? release.MagnetUrl,TorrentData=prepared.Torrent==null ? release.TorrentData : Convert.ToBase64String(prepared.Torrent) };
            book.SelectedRelease=release;book.TorrentHash=prepared.Hash;store.Save(book);
        }
        var hash=book.TorrentHash!;
        var source=store.Collections().FirstOrDefault(c=>c.Hash==hash);
        var torrents=await qbit.Info(hash,ct);
        if(torrents.Length==0)
        {
            if(book.Status=="downloading")
            {
                book.MissingSince??=DateTimeOffset.UtcNow;
                if(DateTimeOffset.UtcNow-book.MissingSince>=TimeSpan.FromMinutes(2))FailDownload(book,"Collection torrent is missing from qBittorrent.");
                else store.Save(book);
                return;
            }
            var prepared=await integrations.Prepare(settings,release,ct);
            if(prepared.Hash!=hash)throw new InvalidOperationException("Collection torrent identity changed.");
            store.Save(new CollectionSource(hash,book.Author,release with { InfoHash=hash },true));
            await qbit.Add(settings,book,prepared.Torrent,prepared.Magnet,ct,collection:true);
            book.Message="Waiting for collection metadata";store.Save(book);return;
        }
        if(source==null)
        {
            source=new CollectionSource(hash,book.Author,release with { InfoHash=hash },false);
            store.Save(source);
        }
        book.MissingSince=null;
        var torrent=torrents[0];var state=Integrations.Text(torrent,"state");
        if(state is "error" or "missingFiles") { FailDownload(book,"qBittorrent reports "+state+" for this collection.");return; }
        if(source.NeedsSetup && state is not ("stoppedDL" or "pausedDL" or "stoppedUP" or "pausedUP"))
        { book.Message="Waiting for qBittorrent to stop after collecting metadata";store.Save(book);return; }
        var files=await qbit.Files(hash,ct);
        if(files.Length==0) { book.Message="Waiting for collection file list";store.Save(book);return; }
        if(source.Release.Size<=0)
        {
            source=source with { Release=source.Release with { Size=files.Sum(f=>f.Size) } };
            store.Save(source);
        }
        if(book.CollectionFiles.Length==0)
        {
            var options=files.Where(f=>CollectionMatching.IsAudio(f.Name) && CollectionMatching.SafeName(f.Name) && f.Size>0).ToArray();
            if(options.Length==0) { FailDownload(book,"Collection has no supported audiobook files.");return; }
            if(!book.CollectionManualReview)book.CollectionFiles=CollectionMatching.Suggest(book,release,options);
            if(book.CollectionFiles.Length==0)
            {
                book.CollectionOptions=options;book.Status="collection-review";book.Message="Choose the files for this audiobook from the collection.";store.Save(book);return;
            }
            store.Save(book);
        }
        var selected=files.Where(f=>book.CollectionFiles.Contains(f.Name,StringComparer.Ordinal)).ToArray();
        if(selected.Length!=book.CollectionFiles.Length || selected.Any(f=>!CollectionMatching.SafeName(f.Name) || f.Size<=0))throw new InvalidOperationException("The collection file list changed; review is required.");
        if(book.Status=="queued")
        {
            // Initialize a new torrent once. Later requests only enable more files, preserving prior downloads.
            var wanted=store.Books().Where(b=>b.TorrentHash==hash).SelectMany(b=>b.CollectionFiles).Concat(book.CollectionFiles).ToHashSet(StringComparer.Ordinal);
            var priorities=CollectionMatching.Priorities(files,wanted,source.NeedsSetup);
            await qbit.SetPriority(hash,priorities.Disable,0,ct);
            await qbit.SetPriority(hash,priorities.Enable,1,ct);
            if(source.NeedsSetup)
            {
                var updated=await qbit.Files(hash,ct);
                if(updated.Length!=files.Length || updated.Any(f=>wanted.Contains(f.Name)!=(f.Priority>0)))throw new InvalidOperationException("qBittorrent has not confirmed the collection file priorities.");
                store.Save(source with { NeedsSetup=false });
            }
            else
            {
                var updated=await qbit.Files(hash,ct);
                if(updated.Count(f=>book.CollectionFiles.Contains(f.Name) && f.Priority>0)!=selected.Length)throw new InvalidOperationException("qBittorrent has not confirmed the selected file priorities.");
            }
            if(selected.Any(f=>f.Progress<1))await qbit.Start(hash,ct);
            book.Status="downloading";book.Message="Downloading selected collection files";store.Save(book);return;
        }
        var progress=selected.Sum(f=>f.Size*f.Progress)/selected.Sum(f=>(double)f.Size);
        var health=DownloadHealth.Sample(torrent,DateTimeOffset.UtcNow);
        book.DownloadHealth=health with { Progress=progress,Summary="Selected audiobook files: "+progress.ToString("P0") };
        book.Message=book.DownloadHealth.Summary;
        var pollSeconds=int.TryParse(configuration?["GRIMARR_POLL_SECONDS"],out var interval) ? Math.Clamp(interval,1,300) : 15;
        if(ObserveStall(book,state,progress,DateTimeOffset.UtcNow,settings.StallTimeoutMinutes,Math.Max(120,pollSeconds*2)))
        { FailDownload(book,"No progress on selected collection files.");return; }
        book.Progress=progress;
        if(selected.All(f=>f.Progress>=1) && state is not ("moving" or "checkingDL" or "checkingUP" or "checkingResumeData" or "allocating"))
        {
            book.DownloadPath=Integrations.Text(torrent,"save_path");
            if(string.IsNullOrWhiteSpace(book.DownloadPath))throw new InvalidOperationException("qBittorrent did not report the collection save path.");
            book.Status="import-pending";book.DownloadHealth=null;book.Message="Validating selected audiobook files";
        }
        store.Save(book);
    }
}
