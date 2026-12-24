using Grimarr;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;

if(args.FirstOrDefault()=="password") { Environment.ExitCode=OwnerPassword.ChangeFromConsole(args.Skip(1).ToArray());return; }
var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(options => options.SingleLine = true);
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics",LogLevel.Warning);
builder.WebHost.ConfigureKestrel(options=>{ options.AddServerHeader=false;options.Limits.MaxRequestBodySize=AppSecurity.MaximumApiBody; });
var configRoot = builder.Configuration["GRIMARR_CONFIG"] ?? Path.Combine(AppContext.BaseDirectory,"config");
AppSecurity.PrivateConfigDirectory(configRoot);
if(!File.Exists(Path.Combine(configRoot,"grimarr.db")) &&
   (File.Exists(Path.Combine(configRoot,"session-state")) ||
    (Directory.Exists(Path.Combine(configRoot,"keys")) && Directory.EnumerateFiles(Path.Combine(configRoot,"keys")).Any())))
    throw new InvalidOperationException("Grimarr config contains protection state but no database. Restore the complete matching config backup; refusing to create an empty replacement database.");
builder.Services.AddSingleton<OwnerSession>();
builder.Services.AddSingleton<OwnerPassword>();
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(configRoot,"keys")));
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options => {
    options.Cookie.Name = "grimarr.session"; options.Cookie.HttpOnly = true; options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy=CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromDays(7); options.SlidingExpiration = true;
    options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; };
    options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; };
    options.Events.OnValidatePrincipal=async context=>{
        if(!AppSecurity.ValidSession(context.Principal?.FindFirstValue(AppSecurity.SessionClaim),context.HttpContext.RequestServices.GetRequiredService<OwnerSession>().Version))
        { context.RejectPrincipal();await context.HttpContext.SignOutAsync(); }
    };
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options => {
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter("owner-login", _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("catalog", _ => RateLimitPartition.GetFixedWindowLimiter("apple-books", _ => new FixedWindowRateLimiterOptions { PermitLimit = 15, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("password-change", _ => RateLimitPartition.GetFixedWindowLimiter("password-change", _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("download-status", _ => RateLimitPartition.GetFixedWindowLimiter("download-status", _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.RejectionStatusCode=429;
});
builder.Services.AddSingleton<Store>(); builder.Services.AddSingleton<Integrations>(); builder.Services.AddSingleton<Importer>(); builder.Services.AddSingleton<AppleCatalog>(); builder.Services.AddSingleton<Workflow>(); builder.Services.AddHostedService<Worker>();
var app = builder.Build();
// A reachable health endpoint must mean the restored database and protection keys work.
// Validate before starting the worker or accepting requests, including lazy session state.
try
{
    var startupStore=app.Services.GetRequiredService<Store>();
    _=startupStore.Settings(); _=startupStore.Books();
    _=app.Services.GetRequiredService<OwnerSession>().Version;
}
catch(Exception ex)
{
    throw new InvalidOperationException("Grimarr config validation failed. Check config permissions and restore the complete matching config backup, including its protection keys and session state.",ex);
}
app.Use(async (context,next) => {
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Permissions-Policy"]="camera=(), microphone=(), geolocation=()";
    context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; img-src 'self' https: data:; style-src 'self' 'unsafe-inline'; script-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    if(context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.Headers.CacheControl = "no-store";
        var maximum=context.Request.Path.Value is "/api/books/quick-add" or "/api/books/quick-add/preview" ? AppSecurity.MaximumQuickAddBody : AppSecurity.MaximumApiBody;
        if(context.Request.ContentLength>maximum) { context.Response.StatusCode=413;await context.Response.WriteAsJsonAsync(new {error="Request body exceeds this endpoint's size limit."});return; }
        if(context.Request.Method is not ("GET" or "HEAD") && context.Request.Headers["X-Grimarr"] != "1") { context.Response.StatusCode = 403; return; }
    }
    try { await next(); }
    catch(BadHttpRequestException ex) when(!context.Response.HasStarted) { context.Response.StatusCode=ex.StatusCode;await context.Response.WriteAsJsonAsync(new {error="Invalid request or request body exceeds the endpoint limit."}); }
    catch(Exception ex) when(!context.Response.HasStarted) { context.Response.StatusCode = 400; await context.Response.WriteAsJsonAsync(new { error = Workflow.SafeError(ex) }); }
});
app.UseDefaultFiles(); app.UseStaticFiles(); app.UseAuthentication(); app.UseAuthorization(); app.UseRateLimiter();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
// Optional read-only aggregate metrics for dashboards such as Homepage.
if (builder.Configuration.GetValue<bool>("GRIMARR_DASHBOARD_STATS"))
{
    app.MapGet("/api/dashboard/stats", (Store store) =>
    {
        var books = store.Books().ToArray();
        return Results.Ok(new
        {
            available = books.Count(book => book.Status == "available" && book.AudiobookshelfItemId != null),
            wanted = books.Count(book => book.Status is "wanted" or "library-review"),
            queued = books.Count(book => book.Status is "queued" or "downloading" or "import-pending" or "scan-pending" or "indexing" or "collection-review"),
            failed = books.Count(book => book.Status is "download-failed" or "import-failed")
        });
    });
}
app.MapPost("/api/login", async (LoginRequest input, HttpContext context, OwnerSession sessions) => {
    var version=sessions.LoginVersion(input.Password);
    if(version is null)return Results.Unauthorized();
    await context.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name,"owner"),new Claim(AppSecurity.SessionClaim,version) },CookieAuthenticationDefaults.AuthenticationScheme)));
    return Results.Ok();
}).RequireRateLimiting("login");
var api = app.MapGroup("/api").RequireAuthorization();
api.MapPost("/password", async (PasswordChangeRequest input,HttpContext context,OwnerSession sessions) => {
    if(input.CurrentPassword is null || input.NewPassword is null || input.Confirmation is null)return Results.BadRequest(new {error="Enter the current password, new password and confirmation. Empty passwords are allowed."});
    if(input.NewPassword!=input.Confirmation)return Results.BadRequest(new {error="New passwords do not match. Nothing was changed."});
    if(!sessions.ChangePassword(input.CurrentPassword,input.NewPassword,context.User.FindFirstValue(AppSecurity.SessionClaim) ?? ""))return Results.BadRequest(new {error="Current password is incorrect or has changed. Nothing was saved."});
    await context.SignOutAsync();return Results.Ok(new {message="Password updated. Sign in with your new password."});
}).RequireRateLimiting("password-change");
api.MapPost("/books/{id}/diagnostics", async (string id,Store store,Workflow workflow,CancellationToken ct) => {
    await workflow.Gate.WaitAsync(ct);
    try {var book=store.Books().FirstOrDefault(b=>b.Id==id);if(book==null)return Results.NotFound();await workflow.RefreshDiagnostics(book,ct);return Results.Ok(PublicBook(book));}
    finally {workflow.Gate.Release();}
}).RequireRateLimiting("download-status");
api.MapGet("/system", () => {
    var build=typeof(Store).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute),false)
        .Cast<System.Reflection.AssemblyInformationalVersionAttribute>().Single().InformationalVersion.Split('+',2);
    return Results.Ok(new { version=build[0], revision=build.Length==2 ? build[1] : "unknown" });
});
api.MapGet("/session", () => Results.Ok(new { authenticated = true }));
api.MapPost("/logout", async (HttpContext context) => { await context.SignOutAsync(); return Results.Ok(); });
api.MapGet("/settings", (Store store) => PublicSettings(store.Settings()));
api.MapPut("/settings", async (Settings input, Store store, Workflow workflow, CancellationToken ct) => {
    await workflow.Gate.WaitAsync(ct);
    try {
        var old = store.Settings(); var settings = Merge(input,old); ValidateSettings(settings); store.Save(settings);
        if (old.ManualSelection != settings.ManualSelection || old.SearchCollections != settings.SearchCollections || (string.IsNullOrWhiteSpace(old.Prowlarr.ApiKey) && !string.IsNullOrWhiteSpace(settings.Prowlarr.ApiKey)))
            foreach (var book in store.Books().Where(b=>b.Status=="wanted")) { book.NextSearch=DateTimeOffset.MinValue; store.Save(book); }
        if (!old.AutomationEnabled && settings.AutomationEnabled)
            foreach (var book in store.Books().Where(b=>b.Status=="downloading")) { book.LastDownloadCheck=null; book.MissingSince=null; store.Save(book); }
        return Results.Ok(PublicSettings(settings));
    }
    finally { workflow.Gate.Release(); }
});
api.MapPost("/connections/{service}/test", async (string service, Settings input, Store store, Integrations integrations, CancellationToken ct) => {
    var settings = Merge(input,store.Settings());
    switch(service)
    {
        case "prowlarr":
            using(var client = Integrations.Client(settings.Prowlarr,"X-Api-Key")) { using var response = await client.GetAsync("api/v1/system/status",ct); response.EnsureSuccessStatusCode(); }
            break;
        case "qbittorrent": using(await integrations.Qbittorrent(settings,ct)) { } break;
        case "audiobookshelf": return Results.Ok(new { message = "Connected", libraries = await integrations.Libraries(settings,ct) });
        default: return Results.NotFound();
    }
    return Results.Ok(new { message = "Connected" });
});
api.MapGet("/books", (Store store) => store.Books().Select(PublicBook));
api.MapPost("/books/quick-add/preview", async (HttpContext context, CancellationToken ct) => {
    const long maximumBody=24*1024*1024;
    if (context.Request.ContentLength>maximumBody) return Results.Json(new { error="Torrent upload is too large (16 MB maximum file size)." },statusCode:413);
    var limit=context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
    if (limit is { IsReadOnly:false }) limit.MaxRequestBodySize=maximumBody;
    var input=await context.Request.ReadFromJsonAsync<QuickAddInput>(ct);
    if (input==null) return Results.BadRequest(new { error="Provide a magnet link, info hash, or torrent file." });
    return Results.Ok(QuickAdd.Preview(input));
});
api.MapPost("/books/quick-add", async (HttpContext context, Store store, Workflow workflow, AppleCatalog catalog, CancellationToken ct) => {
    const long maximumBody=24*1024*1024;
    if (context.Request.ContentLength>maximumBody) return Results.Json(new { error="Torrent upload is too large (16 MB maximum file size)." },statusCode:413);
    var limit=context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
    if (limit is { IsReadOnly:false }) limit.MaxRequestBodySize=maximumBody;
    var input=await context.Request.ReadFromJsonAsync<QuickAddInput>(ct);
    if (input==null) return Results.BadRequest(new { error="Enter the book details and a download source." });
    await workflow.Gate.WaitAsync(ct);
    try {
        var book=catalog.Apply(QuickAdd.Create(input,store.Settings().Defaults),input.CatalogSelectionId); var books=store.Books();
        if (books.Any(b=>b.Title.Equals(book.Title,StringComparison.OrdinalIgnoreCase) && b.Author.Equals(book.Author,StringComparison.OrdinalIgnoreCase)))
            return Results.Conflict(new { error="This book is already in your library. Open it to retry or choose a replacement." });
        var hash=book.SelectedRelease!.InfoHash!;
        if (!book.SelectedRelease!.IsCollection && books.Any(b=>hash.Equals(b.TorrentHash,StringComparison.OrdinalIgnoreCase) || hash.Equals(b.SelectedRelease?.InfoHash,StringComparison.OrdinalIgnoreCase)))
            return Results.Conflict(new { error="This torrent is already tracked by Grimarr." });
        store.Save(book);store.Log(book,"Added through Quick Add; exact release queued for download");return Results.Ok(PublicBook(book));
    }
    finally { workflow.Gate.Release(); }
});
api.MapPost("/books", async (BookInput input, Store store, Workflow workflow, AppleCatalog catalog, CancellationToken ct) => {
    if(string.IsNullOrWhiteSpace(input.Title) || string.IsNullOrWhiteSpace(input.Author) || input.Title.Length > 250 || input.Author.Length > 200) return Results.BadRequest(new { error = "Enter a title and author (maximum 250 and 200 characters)." });
    if(input.Cover.Length > 2000 || input.CatalogId.Length > 200) return Results.BadRequest();
    await workflow.Gate.WaitAsync(ct);
    try {
        if(store.Books().Any(b => b.Title.Equals(input.Title.Trim(),StringComparison.OrdinalIgnoreCase) && b.Author.Equals(input.Author.Trim(),StringComparison.OrdinalIgnoreCase))) return Results.Conflict(new { error = "This book is already in your library." });
        var preferences = input.Preferences ?? store.Settings().Defaults; ValidatePreferences(preferences);
        var book = catalog.Apply(new Book { Title = input.Title.Trim(), Author = input.Author.Trim(), Cover = Uri.TryCreate(input.Cover,UriKind.Absolute,out var cover) && cover.Scheme == "https" ? input.Cover : "", CatalogId = input.CatalogId, Preferences = preferences },input.CatalogSelectionId);
        store.Save(book); store.Log(book,"Added and monitored for automatic download"); return Results.Ok(PublicBook(book));
    }
    finally { workflow.Gate.Release(); }
});
api.MapDelete("/books/{id}", async (string id, bool? deleteFromAudiobookshelf, Store store, Workflow workflow, Integrations integrations, CancellationToken ct) => {
    await workflow.Gate.WaitAsync(ct);
    try {
        var book = store.Books().FirstOrDefault(b => b.Id == id);
        if (book == null) return Results.NotFound();
        if (deleteFromAudiobookshelf == true)
        {
            if (string.IsNullOrEmpty(book.AudiobookshelfItemId) || string.IsNullOrEmpty(book.VerifiedLibraryId))
                return Results.Conflict(new { error = "This book has no confirmed Audiobookshelf item to delete." });
            if (store.Books().Any(other => other.Id != book.Id && other.AudiobookshelfItemId == book.AudiobookshelfItemId))
                return Results.Conflict(new { error = "Another Grimarr entry references this Audiobookshelf item. Remove that entry first." });
            // Hold the workflow gate for the external operation and keep the entry on failure.
            await integrations.DeleteLibraryItem(store.Settings(), book, ct);
            store.Log(book, "Confirmed Audiobookshelf item removed");
        }
        if (book.Status is "queued" or "downloading" or "download-failed" or "collection-review" && !string.IsNullOrEmpty(book.TorrentHash))
        {
            var shared = store.Books().Any(other => other.Id != book.Id &&
                (book.TorrentHash.Equals(other.TorrentHash, StringComparison.OrdinalIgnoreCase) ||
                 book.TorrentHash.Equals(other.SelectedRelease?.InfoHash, StringComparison.OrdinalIgnoreCase)));
            if (!shared)
            {
                using var qbit = await integrations.Qbittorrent(store.Settings(), ct);
                if (await qbit.RemoveOwnedTransfer(book, ct)) store.Log(book, "Removed unfinished qBittorrent transfer; source files retained");
            }
        }
        store.Remove(book);
        return Results.NoContent();
    }
    finally { workflow.Gate.Release(); }
});
api.MapPost("/books/{id}/retry", async (string id, Store store, Workflow workflow, CancellationToken ct) => {
    await workflow.Gate.WaitAsync(ct);
    try { var book = store.Books().FirstOrDefault(b => b.Id == id); if(book == null) return Results.NotFound(); workflow.Retry(book); return Results.Ok(); }
    finally { workflow.Gate.Release(); }
});
api.MapPost("/books/{id}/library-review",async (string id,LibraryReviewInput input,Store store,Workflow workflow,CancellationToken ct)=>{
    await workflow.Gate.WaitAsync(ct);
    try { var book=store.Books().FirstOrDefault(b=>b.Id==id);if(book==null)return Results.NotFound();await workflow.ReviewLibrary(store.Settings(),book,input.Action,input.ItemId,ct);return Results.Ok(PublicBook(book)); }
    finally { workflow.Gate.Release(); }
});
api.MapPost("/books/{id}/replace", async (string id, Store store, Workflow workflow, CancellationToken ct) => {
    await workflow.Gate.WaitAsync(ct);
    try { var book=store.Books().FirstOrDefault(b=>b.Id==id); if(book==null) return Results.NotFound(); workflow.Replace(book); return Results.Ok(); }
    finally { workflow.Gate.Release(); }
});
api.MapPost("/books/{id}/collection-review", async (string id, CollectionReviewInput input, Store store, Workflow workflow, CancellationToken ct) => {
    await workflow.Gate.WaitAsync(ct);
    try { var book=store.Books().FirstOrDefault(b=>b.Id==id);if(book==null)return Results.NotFound();await workflow.ReviewCollection(book,input.Indexes,input.Skip,ct);return Results.Ok(PublicBook(book)); }
    finally { workflow.Gate.Release(); }
});
api.MapPost("/books/{id}/clear-blocklist", async (string id, Store store, Workflow workflow, CancellationToken ct) => {
    await workflow.Gate.WaitAsync(ct);
    try {
        var book=store.Books().FirstOrDefault(b=>b.Id==id); if(book==null) return Results.NotFound();
        for (var i=0;i<book.FailedReleases.Count;i++) book.FailedReleases[i]=book.FailedReleases[i] with { Blocked=false };
        book.NextSearch=DateTimeOffset.MinValue; store.Save(book); store.Log(book,"Failed-release blocklist cleared; history retained"); return Results.Ok();
    }
    finally { workflow.Gate.Release(); }
});
api.MapPost("/books/{id}/pause", async (string id, Store store, Workflow workflow, CancellationToken ct) => {
    await workflow.Gate.WaitAsync(ct);
    try { var book = store.Books().FirstOrDefault(b => b.Id == id); if(book == null) return Results.NotFound(); book.Suspended = true; store.Save(book); return Results.Ok(); }
    finally { workflow.Gate.Release(); }
});
api.MapPut("/books/{id}/preferences", async (string id, Preferences preferences, Store store, Workflow workflow, CancellationToken ct) => {
    ValidatePreferences(preferences); await workflow.Gate.WaitAsync(ct);
    try { var book = store.Books().FirstOrDefault(b => b.Id == id); if(book == null) return Results.NotFound(); if(book.Status != "wanted") return Results.Conflict(new { error = "An edition has already been selected for this download." }); book = book with { Preferences = preferences, NextSearch = DateTimeOffset.MinValue }; store.Save(book); return Results.Ok(); }
    finally { workflow.Gate.Release(); }
});
api.MapGet("/books/{id}/releases", async (string id, string? q, Store store, Workflow workflow, CancellationToken ct) => {
    if (q != null && (string.IsNullOrWhiteSpace(q) || q.Length > 500)) return Results.BadRequest(new { error="Enter a search query between 1 and 500 characters." });
    await workflow.Gate.WaitAsync(ct);
    try {
        var book = store.Books().FirstOrDefault(b => b.Id == id); if(book == null) return Results.NotFound();
        var settings = store.Settings();
        if (settings.ManualSelection && book.Status is "wanted" or "available")
        {
            var choices = await workflow.SearchChoices(book,settings,q,ct);
            return Results.Ok(choices.Select(c => new { c.SelectionId, c.AlreadyTracked, canSelect=!c.AlreadyTracked && Workflow.CanChoose(c.Ranked.Release) && !book.FailedReleases.Any(f=>f.Blocked && Workflow.SameRelease(f,c.Ranked.Release)), release=PublicRelease(c.Ranked.Release), c.Ranked.Score, c.Ranked.Eligible, c.Ranked.Reasons }));
        }
        var releases = await workflow.Search(book,settings,ct);
        return Results.Ok(releases.Select(r => new { release = PublicRelease(r.Release), r.Score, r.Eligible, r.Reasons }));
    }
    finally { workflow.Gate.Release(); }
});
api.MapPost("/books/{id}/select", async (string id, SelectionInput input, Store store, Workflow workflow, CancellationToken ct) => {
    if (input.SelectionIds == null) return Results.BadRequest(new { error="Select at least one release." });
    await workflow.Gate.WaitAsync(ct);
    try {
        if (!store.Settings().ManualSelection) return Results.Conflict(new { error="Turn on manual release selection in Settings first." });
        var book = store.Books().FirstOrDefault(b=>b.Id==id); if(book==null) return Results.NotFound();
        return Results.Ok((await workflow.Select(book,input.SelectionIds,ct)).Select(PublicBook));
    }
    finally { workflow.Gate.Release(); }
});
api.MapGet("/activity", (Store store) => store.Activities());
api.MapGet("/catalog", async (string q, AppleCatalog catalog, CancellationToken ct) => Results.Ok(await catalog.Search(q,ct))).RequireRateLimiting("catalog");
app.MapFallback("/api/{**path}", () => Results.NotFound());
app.MapFallbackToFile("index.html");
app.Run();

static object PublicRelease(Release release) => new { release.Title, release.Indexer, release.Seeders, release.SeedersKnown, release.Size, release.ListenerRating, release.RatingCount, release.RatingSource,release.IsCollection };
static object PublicBook(Book book) => new { book.Id, book.Title, book.Author, book.Cover, book.CatalogId, book.Description, book.PublishedDate, book.Genre, book.CatalogUrl, book.Preferences, book.Status, book.AcquisitionMode, book.Suspended, book.Message, book.Progress, book.TorrentHash, book.CanRemove, book.LibraryMatches,book.AudiobookshelfItemId,book.VerifiedLibraryId,selectedRelease = book.SelectedRelease == null ? null : PublicRelease(book.SelectedRelease), book.ImportedPath, book.CollectionOptions, book.CollectionFiles, book.AddedAt, book.NextSearch, book.FailureReason, downloadHealth=book.Status is "queued" or "downloading" or "download-failed" ? book.DownloadHealth : null, failedReleases=book.FailedReleases.Select(f=>new { f.Title, f.Reason, f.At, f.Blocked, f.InfoHash }) };
static object PublicSettings(Settings settings) => new { settings = settings with { Prowlarr = settings.Prowlarr with { ApiKey = "", Password = "" }, Qbittorrent = settings.Qbittorrent with { ApiKey = "", Password = "" }, Audiobookshelf = settings.Audiobookshelf with { ApiKey = "", Password = "" } }, secrets = new { prowlarr = settings.Prowlarr.ApiKey.Length > 0, qbittorrent = settings.Qbittorrent.Password.Length > 0, audiobookshelf = settings.Audiobookshelf.ApiKey.Length > 0 } };
static Settings Merge(Settings input, Settings old) => input with {
    Prowlarr = input.Prowlarr with { ApiKey = string.IsNullOrEmpty(input.Prowlarr.ApiKey) ? old.Prowlarr.ApiKey : input.Prowlarr.ApiKey },
    Qbittorrent = input.Qbittorrent with { Password = string.IsNullOrEmpty(input.Qbittorrent.Password) ? old.Qbittorrent.Password : input.Qbittorrent.Password },
    Audiobookshelf = input.Audiobookshelf with { ApiKey = string.IsNullOrEmpty(input.Audiobookshelf.ApiKey) ? old.Audiobookshelf.ApiKey : input.Audiobookshelf.ApiKey }
};
static void ValidatePreferences(Preferences preferences)
{
    if(preferences.Narration is not ("either" or "standard" or "dramatized") || preferences.Abridgement is not ("either" or "abridged" or "unabridged") || preferences.MinimumSeeders is < 0 or > 100000) throw new InvalidOperationException("Invalid edition preferences.");
}
static void ValidateSettings(Settings settings)
{
    if (!string.IsNullOrWhiteSpace(settings.Prowlarr.Url) || !string.IsNullOrWhiteSpace(settings.Prowlarr.ApiKey)) Integrations.BaseUrl(settings.Prowlarr.Url);
    Integrations.BaseUrl(settings.Qbittorrent.Url); Integrations.BaseUrl(settings.Audiobookshelf.Url);
    ValidatePreferences(settings.Defaults);
    if(settings.SearchIntervalMinutes is < 15 or > 10080) throw new InvalidOperationException("Search interval must be between 15 minutes and seven days.");
    if(settings.StallTimeoutMinutes != 0 && settings.StallTimeoutMinutes is < 15 or > 10080) throw new InvalidOperationException("Stall timeout must be zero (disabled), or between 15 minutes and seven days.");
    if(settings.ImportMode is not ("copy" or "hardlink-or-copy")) throw new InvalidOperationException("Unknown import mode.");
    if(!Path.IsPathFullyQualified(settings.LibraryRoot) || !Path.IsPathFullyQualified(settings.DownloadRoot)) throw new InvalidOperationException("Storage roots must be absolute paths inside the Grimarr container.");
    if(!LibraryAvailability.ValidRemoteRoot(settings.AudiobookshelfLibraryPath))throw new InvalidOperationException("Audiobookshelf library path must be blank or an absolute path as seen by Audiobookshelf, without traversal segments.");
    var library = Path.GetFullPath(settings.LibraryRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    var downloads = Path.GetFullPath(settings.DownloadRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    if(library.StartsWith(downloads,StringComparison.OrdinalIgnoreCase) || downloads.StartsWith(library,StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Download and library roots must be separate, non-nested directories.");
    foreach(var mapping in settings.PathMappings) if(string.IsNullOrWhiteSpace(mapping.Remote) || !Path.IsPathFullyQualified(mapping.Local)) throw new InvalidOperationException("Path mappings need a remote prefix and an absolute local path.");
    if(settings.IndexerIds.Any(id => id <= 0)) throw new InvalidOperationException("Indexer IDs must be positive numbers.");
    if(settings.AutomationEnabled && (string.IsNullOrWhiteSpace(settings.LibraryId) || string.IsNullOrWhiteSpace(settings.Audiobookshelf.ApiKey))) throw new InvalidOperationException("Configure Audiobookshelf credentials and select a library before enabling automation. Prowlarr is optional for Quick Add.");
}
record LoginRequest(string Password);
record PasswordChangeRequest(string? CurrentPassword,string? NewPassword,string? Confirmation);
record BookInput(string Title, string Author, string Cover = "", string CatalogId = "", Preferences? Preferences = null, string? CatalogSelectionId = null);
record SelectionInput(string[] SelectionIds);
record CollectionReviewInput(int[]? Indexes,bool Skip=false);
record LibraryReviewInput(string Action,string? ItemId=null);
public partial class Program { }
