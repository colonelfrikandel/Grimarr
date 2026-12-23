using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Grimarr;

public sealed class Integrations : IDisposable
{
    private readonly AudiobookBay audiobookBay = new();
    public void Dispose() => audiobookBay.Dispose();
    public static Uri BaseUrl(string url)
    {
        if (!Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new InvalidOperationException("Enter an HTTP or HTTPS URL without credentials, query, or fragment.");
        return uri;
    }
    public static HttpClient Client(Connection connection, string? header = null)
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = BaseUrl(connection.Url), Timeout = TimeSpan.FromSeconds(45),MaxResponseContentBufferSize=16*1024*1024 };
        if (header == "bearer") client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", connection.ApiKey);
        else if (header != null) client.DefaultRequestHeaders.Add(header, connection.ApiKey);
        return client;
    }
    public async Task<List<Release>> Search(Settings settings, Book book, CancellationToken ct, string? searchQuery = null, bool manual = false)
    {
        using var client = Client(settings.Prowlarr, "X-Api-Key");
        var query = $"api/v1/search?query={Uri.EscapeDataString(searchQuery ?? (book.Title + " " + book.Author))}&type=search&categories=3030";
        foreach (var id in settings.IndexerIds) query += $"&indexerIds={id}";
        using var response = await client.GetAsync(query, ct); response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var releases = json.RootElement.EnumerateArray().Select(r => new Release {
            Guid = Text(r,"guid"), Title = Text(r,"title"), Indexer = Text(r,"indexer"), IndexerId = Number(r,"indexerId"),
            Protocol = r.TryGetProperty("protocol", out var protocol) && protocol.ValueKind == JsonValueKind.Number ? (protocol.GetInt32() == 2 ? "torrent" : "usenet") : Text(r,"protocol"),
            DownloadUrl = Text(r,"downloadUrl"), MagnetUrl = Text(r,"magnetUrl"), InfoHash = Text(r,"infoHash"), Seeders = Number(r,"seeders"),
            Size = r.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out var bytes) ? bytes : 0
        }).Select(r => NormalizeSearchRelease(r with { IsCollection=Ranking.IsCollection(r.Title) })).ToList();
        if (!manual) await audiobookBay.Enrich(book, releases, ct);
        else for (int i = 0; i < releases.Count; i++)
            if (AudiobookBay.IsDetailUrl(releases[i].Guid)) releases[i] = releases[i] with { Seeders = 0, SeedersKnown = false };
        return releases;
    }
    public Task VerifyChoices(Book book, List<Release> releases, CancellationToken ct) => audiobookBay.Enrich(book, releases, ct, manual: true);
    public static Release NormalizeSearchRelease(Release release)
    {
        // Prowlarr may return its own HTTP download proxy in the magnetUrl field.
        // Prepare validates the proxy origin before opening it and validates any returned magnet.
        if(Uri.TryCreate(release.MagnetUrl,UriKind.Absolute,out var proxy) && proxy.Scheme is "http" or "https")
            return release with { DownloadUrl=string.IsNullOrWhiteSpace(release.DownloadUrl) ? release.MagnetUrl : release.DownloadUrl,MagnetUrl=null };
        return release;
    }
    public async Task<JsonElement> Libraries(Settings settings, CancellationToken ct)
    {
        using var client = Client(settings.Audiobookshelf, "bearer");
        using var response = await client.GetAsync("api/libraries", ct); response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("libraries").Clone();
    }
    public async Task Scan(Settings settings, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(settings.LibraryId)) throw new InvalidOperationException("Select an Audiobookshelf library in Settings.");
        using var client = Client(settings.Audiobookshelf, "bearer");
        using var response = await client.PostAsync($"api/libraries/{Uri.EscapeDataString(settings.LibraryId)}/scan", null, ct);
        response.EnsureSuccessStatusCode();
    }
    public async Task DeleteLibraryItem(Settings settings, Book book, CancellationToken ct)
    {
        if (book.VerifiedLibraryId != settings.LibraryId || string.IsNullOrWhiteSpace(settings.LibraryId) || string.IsNullOrWhiteSpace(settings.Audiobookshelf.ApiKey))
            throw new InvalidOperationException("Select the book's confirmed Audiobookshelf library and verify its connection before deleting it.");
        var id = book.AudiobookshelfItemId!;
        var route = $"api/items/{Uri.EscapeDataString(id)}";
        using var client = Client(settings.Audiobookshelf, "bearer");
        string? localPath = null;
        if (!string.IsNullOrEmpty(book.ImportedPath))
            localPath = Importer.Under(settings.LibraryRoot, book.ImportedPath);

        using var lookup = await client.GetAsync(route, ct);
        if (lookup.StatusCode == HttpStatusCode.NotFound)
        {
            if (localPath != null && PathExists(localPath))
                throw new InvalidOperationException("The linked Audiobookshelf item is already absent, but its imported files still exist. Review them in Audiobookshelf before removing this entry.");
            return;
        }
        if (!lookup.IsSuccessStatusCode)
            throw new InvalidOperationException($"Audiobookshelf could not verify the linked item (HTTP {(int)lookup.StatusCode}). The Grimarr entry was retained.");

        using var document = JsonDocument.Parse(await lookup.Content.ReadAsStringAsync(ct));
        var item = document.RootElement;
        if (Text(item, "id") != id || Text(item, "libraryId") != book.VerifiedLibraryId || Text(item, "mediaType") != "book")
            throw new InvalidOperationException("Audiobookshelf returned an unexpected item or library. Nothing was deleted.");

        // Confirm that imported files still refer to the same directory, not a moved or replaced item.
        var relative = Text(item, "relPath").Replace('\\', '/');
        var remoteRoot = settings.AudiobookshelfLibraryPath.Replace('\\', '/').TrimEnd('/');
        var remotePath = Text(item, "path").Replace('\\', '/');
        if (relative.Length == 0 || relative.Split('/').Any(part => part is "" or "." or "..") || Path.IsPathRooted(relative))
            throw new InvalidOperationException("Audiobookshelf returned an unsafe item path. Nothing was deleted.");
        if (remoteRoot.Length > 0 ? remotePath != remoteRoot + "/" + relative : !remotePath.EndsWith("/" + relative, StringComparison.Ordinal))
            throw new InvalidOperationException("The linked item is outside the configured Audiobookshelf folder. Nothing was deleted.");
        if (localPath != null && Path.GetRelativePath(settings.LibraryRoot, localPath).Replace('\\', '/') != relative)
            throw new InvalidOperationException("The linked item no longer matches the imported directory. Nothing was deleted.");
        if (localPath == null && remoteRoot.Length > 0)
            localPath = Importer.Under(settings.LibraryRoot, Path.Combine(settings.LibraryRoot, relative));
        if (localPath != null) Importer.NoLinks(localPath);

        // Audiobookshelf's hard-delete option removes the item from its database and filesystem.
        using var deletion = await client.DeleteAsync(route + "?hard=1", ct);
        if (!deletion.IsSuccessStatusCode && deletion.StatusCode != HttpStatusCode.NotFound)
            throw new InvalidOperationException($"Audiobookshelf could not delete the item (HTTP {(int)deletion.StatusCode}). The Grimarr entry was retained.");
        using var confirmation = await client.GetAsync(route, ct);
        if (confirmation.StatusCode != HttpStatusCode.NotFound || (localPath != null && PathExists(localPath)))
            throw new InvalidOperationException("Audiobookshelf deletion could not be confirmed. The Grimarr entry was retained; check its files and retry.");
    }
    private static bool PathExists(string path)
    {
        try { File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }
    public async Task<LibraryBook[]> LibraryBooks(Settings settings,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(settings.LibraryId) || string.IsNullOrWhiteSpace(settings.Audiobookshelf.ApiKey))throw new InvalidOperationException("Configure Audiobookshelf and select a library before checking availability.");
        using var client=Client(settings.Audiobookshelf,"bearer");var books=new List<LibraryBook>();var seen=new HashSet<string>();
        for(var page=0;page<100;page++)
        {
            using var response=await client.GetAsync($"api/libraries/{Uri.EscapeDataString(settings.LibraryId)}/items?limit=200&page={page}&minified=0",ct);
            if(!response.IsSuccessStatusCode)throw new InvalidOperationException($"Audiobookshelf library check failed (HTTP {(int)response.StatusCode}). New downloads wait until the library can be checked. Verify the connection and retry.");
            using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if(!json.RootElement.TryGetProperty("results",out var results))throw new InvalidOperationException("Audiobookshelf returned an unsupported library response.");
            var batch=LibraryAvailability.Parse(results);
            foreach(var item in batch) { if(!seen.Add(item.Id))throw new InvalidOperationException("Audiobookshelf pagination did not advance. Library check could not complete.");books.Add(item); }
            if(json.RootElement.TryGetProperty("total",out var total) && total.TryGetInt32(out var expected))
            {
                if(expected<0 || books.Count>expected)throw new InvalidOperationException("Audiobookshelf library changed during the check. Retry availability checking.");
                if(books.Count==expected)return books.ToArray();
                if(batch.Length==0)throw new InvalidOperationException("Audiobookshelf returned an incomplete library page. Retry availability checking.");
            }
            else if(batch.Length<200)return books.ToArray();
        }
        throw new InvalidOperationException("Audiobookshelf library check exceeded 20,000 items. Download held for review.");
    }
    public async Task<Qbit> Qbittorrent(Settings settings, CancellationToken ct)
    {
        var client = Client(settings.Qbittorrent);
        client.DefaultRequestHeaders.Referrer = client.BaseAddress;
        try
        {
            using var response = await client.PostAsync("api/v2/auth/login", new FormUrlEncodedContent(new Dictionary<string,string> { ["username"] = settings.Qbittorrent.Username, ["password"] = settings.Qbittorrent.Password }), ct);
            response.EnsureSuccessStatusCode();
            if ((await response.Content.ReadAsStringAsync(ct)).Trim() != "Ok.") throw new InvalidOperationException("qBittorrent login failed. Check username and password.");
            return new Qbit(client);
        }
        catch { client.Dispose(); throw; }
    }
    public async Task<(string Hash, byte[]? Torrent, string? Magnet)> Prepare(Settings settings, Release release, CancellationToken ct)
    {
        release=NormalizeSearchRelease(release);
        if (release.TorrentData != null)
        {
            var uploaded=Convert.FromBase64String(release.TorrentData);
            var validated=TorrentIdentity.ValidateFile(uploaded);
            if (!validated.Hash.Equals(release.InfoHash,StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Saved torrent identity changed; download stopped for review.");
            return (validated.Hash,uploaded,null);
        }
        var magnet = !string.IsNullOrEmpty(release.MagnetUrl) ? release.MagnetUrl : release.DownloadUrl?.StartsWith("magnet:") == true ? release.DownloadUrl : null;
        if (magnet != null) return (TorrentIdentity.MagnetHash(magnet), null, magnet);
        var baseUri = BaseUrl(settings.Prowlarr.Url);
        var url = new Uri(baseUri, release.DownloadUrl ?? "");
        // Never forward the Prowlarr API key to an indexer or a redirect target.
        if (url.GetLeftPart(UriPartial.Authority) != baseUri.GetLeftPart(UriPartial.Authority) || !url.AbsolutePath.StartsWith(baseUri.AbsolutePath, StringComparison.Ordinal))
            throw new InvalidOperationException("Release has no Prowlarr proxy download URL or magnet.");
        using var client = Client(settings.Prowlarr, "X-Api-Key");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(45));
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location?.Scheme == "magnet")
        { var location = response.Headers.Location.ToString(); return (TorrentIdentity.MagnetHash(location), null, location); }
        response.EnsureSuccessStatusCode();
        const int maximum = 16 * 1024 * 1024;
        if (response.Content.Headers.ContentLength > maximum) throw new InvalidOperationException("Torrent metadata exceeds 16 MB.");
        using var stream = await response.Content.ReadAsStreamAsync(timeout.Token); using var buffer = new MemoryStream();
        var chunk = new byte[8192]; int count;
        while ((count = await stream.ReadAsync(chunk, timeout.Token)) > 0) { if (buffer.Length + count > maximum) throw new InvalidOperationException("Torrent metadata exceeds 16 MB."); await buffer.WriteAsync(chunk.AsMemory(0,count), timeout.Token); }
        var bytes = buffer.ToArray(); return (TorrentIdentity.ValidateFile(bytes).Hash, bytes, null);
    }
    public static string Text(JsonElement element, string key) => element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
    public static int Number(JsonElement element, string key) => element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : 0;
}

public sealed class Qbit(HttpClient client) : IDisposable
{
    public void Dispose() => client.Dispose();
    public async Task<JsonElement[]> Info(string hash, CancellationToken ct)
    {
        using var response = await client.GetAsync("api/v2/torrents/info?hashes=" + Uri.EscapeDataString(hash), ct); response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return doc.RootElement.EnumerateArray().Select(x => x.Clone()).ToArray();
    }
    public async Task<bool> RemoveOwnedTransfer(Book book, CancellationToken ct)
    {
        var hash = book.TorrentHash!;
        if (hash.Length != 40 || !hash.All(Uri.IsHexDigit))
            throw new InvalidOperationException("The tracked torrent identity is invalid; deletion was stopped.");
        var matches = await Info(hash, ct);
        if (matches.Length == 0) return false;
        if (matches.Length != 1 || !Integrations.Text(matches[0], "hash").Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("qBittorrent returned an unexpected torrent identity; deletion was stopped.");
        var torrent = matches[0];
        var tags = Integrations.Text(torrent, "tags").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        // A collection may have been created by a previously removed Grimarr entry.
        var owned = tags.Contains("grimarr-" + book.Id, StringComparer.OrdinalIgnoreCase) ||
            (book.SelectedRelease?.IsCollection == true && tags.Any(tag => tag.StartsWith("grimarr-", StringComparison.OrdinalIgnoreCase) && Guid.TryParseExact(tag[8..], "N", out _)));
        if (!owned || Integrations.Text(torrent, "category") != "grimarr") return false;

        using var response = await client.PostAsync("api/v2/torrents/delete", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["hashes"] = hash,
            ["deleteFiles"] = "false"
        }), ct);
        response.EnsureSuccessStatusCode();
        // The client may acknowledge before its asynchronous removal completes.
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if ((await Info(hash, ct)).Length == 0) return true;
            await Task.Delay(250, ct);
        }
        throw new InvalidOperationException("qBittorrent has not confirmed removal. The Grimarr entry was retained; try again.");
    }
    public async Task Add(Settings settings, Book book, byte[]? torrent, string? magnet, CancellationToken ct, bool collection=false)
    {
        using var content = new MultipartFormDataContent();
        if (torrent != null) content.Add(new ByteArrayContent(torrent), "torrents", "audiobook.torrent");
        else content.Add(new StringContent(magnet!), "urls");
        content.Add(new StringContent("grimarr"), "category");
        content.Add(new StringContent("grimarr-" + book.Id), "tags");
        content.Add(new StringContent("false"), "autoTMM");
        if (collection)
        {
            if (torrent == null)
            {
                var version=(await client.GetStringAsync("api/v2/app/version",ct)).TrimStart('v');
                if (!Version.TryParse(version.Split('-')[0],out var parsed) || parsed.Major<5)
                    throw new InvalidOperationException("Collection magnets require qBittorrent 5 or later. Use a .torrent file or upgrade qBittorrent.");
                content.Add(new StringContent("MetadataReceived"), "stopCondition");
                content.Add(new StringContent("false"), "stopped");
            }
            else
            {
                content.Add(new StringContent("true"), "stopped");
                content.Add(new StringContent("true"), "paused");
            }
            content.Add(new StringContent("Original"), "contentLayout");
        }
        if (!string.IsNullOrWhiteSpace(settings.QbitSavePath)) content.Add(new StringContent(settings.QbitSavePath), "savepath");
        using var response = await client.PostAsync("api/v2/torrents/add", content, ct); response.EnsureSuccessStatusCode();
        if ((await response.Content.ReadAsStringAsync(ct)).Trim() != "Ok.") throw new InvalidOperationException("qBittorrent did not accept the torrent.");
    }
    public async Task<TorrentFile[]> Files(string hash, CancellationToken ct)
    {
        using var response=await client.GetAsync("api/v2/torrents/files?hash="+Uri.EscapeDataString(hash),ct);
        response.EnsureSuccessStatusCode();
        using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return json.RootElement.EnumerateArray().Select(f=>new TorrentFile(f.GetProperty("index").GetInt32(),f.GetProperty("name").GetString()!,f.GetProperty("size").GetInt64(),f.GetProperty("progress").GetDouble(),f.GetProperty("priority").GetInt32())).ToArray();
    }
    public async Task SetPriority(string hash, IEnumerable<int> indexes, int priority, CancellationToken ct)
    {
        foreach(var batch in indexes.Chunk(200))
        {
            using var response=await client.PostAsync("api/v2/torrents/filePrio",new FormUrlEncodedContent(new Dictionary<string,string>{{"hash",hash},{"id",string.Join('|',batch)},{"priority",priority.ToString()}}),ct);
            response.EnsureSuccessStatusCode();
        }
    }
    public async Task Start(string hash,CancellationToken ct)
    {
        using var response=await client.PostAsync("api/v2/torrents/start",new FormUrlEncodedContent(new Dictionary<string,string>{{"hashes",hash}}),ct);
        if(response.StatusCode==HttpStatusCode.NotFound)
        {
            using var legacy=await client.PostAsync("api/v2/torrents/resume",new FormUrlEncodedContent(new Dictionary<string,string>{{"hashes",hash}}),ct);
            legacy.EnsureSuccessStatusCode();
        }
        else response.EnsureSuccessStatusCode();
    }
}
