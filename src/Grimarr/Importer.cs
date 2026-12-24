using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Grimarr;

public sealed class Importer
{
    private readonly HttpClient? artworkClient;
    public Importer(HttpClient? artworkClient=null) { this.artworkClient=artworkClient; }
    [DllImport("libc", SetLastError = true, EntryPoint = "link")]
    private static extern int Link(string source, string target);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkW(string target, string source, IntPtr attributes);
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".m4b", ".m4a", ".flac", ".ogg", ".opus" };
    public static string Under(string root, string candidate)
    {
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(candidate);
        if (!full.StartsWith(fullRoot, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) throw new InvalidOperationException("Path is outside the configured storage root.");
        return full;
    }
    public static void NoLinks(string path)
    {
        for (var current = Path.GetFullPath(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            try { if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("Symlinks are not supported in import paths. Mount the real storage directory."); }
            catch(FileNotFoundException) { }
            catch(DirectoryNotFoundException) { }
        }
    }
    public static string MapPath(Settings settings, string remote)
    {
        var value = remote.Replace('\\', '/');
        foreach(var mapping in settings.PathMappings.OrderByDescending(m => m.Remote.Length))
        {
            var prefix = mapping.Remote.Replace('\\','/').TrimEnd('/');
            if(value == prefix || value.StartsWith(prefix + "/", StringComparison.Ordinal))
                return Under(settings.DownloadRoot, Path.Combine(mapping.Local, value[prefix.Length..].TrimStart('/')));
        }
        return Under(settings.DownloadRoot, value);
    }
    private static string Segment(string value)
    {
        var clean = Regex.Replace(value, "[<>:\"/\\\\|?*\\x00-\\x1F]", "_").Trim(' ', '.');
        if(string.IsNullOrWhiteSpace(clean)) clean = "Unknown";
        return clean[..Math.Min(clean.Length, 100)];
    }
    public async Task<string> Import(Settings settings, Book book, string remotePath, CancellationToken ct)
    {
        if (!Guid.TryParseExact(book.Id,"N",out _)) throw new InvalidOperationException("Invalid import identity.");
        var selective=book.SelectedRelease?.IsCollection==true;
        if(selective && (book.CollectionFiles.Length==0 || book.CollectionFiles.Any(f=>!CollectionMatching.SafeName(f) || !CollectionMatching.IsAudio(f))))
            throw new InvalidOperationException("Collection import requires a valid selection of audiobook files.");
        var source = selective ? null : MapPath(settings, remotePath);
        if(source!=null)NoLinks(source); NoLinks(settings.LibraryRoot);
        if(!Directory.Exists(settings.LibraryRoot)) throw new InvalidOperationException("Library root does not exist. Check the Docker volume and Settings.");
        var final = Under(settings.LibraryRoot, Path.Combine(settings.LibraryRoot, Segment(book.Author), Segment(book.Title) + " [" + book.Id[..8] + "]"));
        NoLinks(final);
        if(Directory.Exists(final))
        {
            var manifest = Path.Combine(final, ".grimarr.json");
            NoLinks(manifest);
            if(File.Exists(manifest))
            {
                using var json=JsonDocument.Parse(await File.ReadAllTextAsync(manifest,ct));
                var owned=json.RootElement.TryGetProperty("id",out var id) && id.GetString()==book.Id
                    && json.RootElement.TryGetProperty("torrentHash",out var hash) && hash.GetString()==book.TorrentHash;
                if (owned)
                {
                    // A completed atomic move may precede a crash before the database save.
                    var recovered=SafeFiles(final).Where(p=>AudioExtensions.Contains(Path.GetExtension(p))).ToList();
                    if (recovered.Count==0) throw new InvalidOperationException("Existing import has no audio. Review the destination before retrying.");
                    foreach(var file in recovered) await ValidateAudio(file,ct);
                    return final;
                }
            }
            throw new InvalidOperationException("Destination already exists and is not owned by this import.");
        }
        if(!selective && !File.Exists(source) && !Directory.Exists(source)) throw new InvalidOperationException("Completed download is not visible to Grimarr. Check path mappings.");
        if (source!=null && Directory.Exists(source) && Path.GetFullPath(final).StartsWith(Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new InvalidOperationException("Library must not be inside the downloaded book folder.");
        // Stage alongside the library, on the same filesystem, outside the ABS library watcher.
        var parent = Directory.GetParent(Path.GetFullPath(settings.LibraryRoot))?.FullName ?? throw new InvalidOperationException("Library root cannot be the filesystem root.");
        var stagingRoot=Path.Combine(parent,".grimarr-staging");
        var stage = Under(stagingRoot,Path.Combine(stagingRoot,book.Id)); NoLinks(stage);
        // Never reuse partial copies or files no longer present in the source on a retry.
        if (Directory.Exists(stage)) { _=SafeFiles(stage).ToList(); Directory.Delete(stage,true); }
        Directory.CreateDirectory(stage);
        var paths = selective ? book.CollectionFiles.Select(name=>MapPath(settings,remotePath.TrimEnd('/','\\')+"/"+name)).ToList()
            : File.Exists(source) ? new List<string> { source! } : SafeFiles(source!).ToList();
        if(selective)foreach(var path in paths)
        {
            NoLinks(path);
            if(!File.Exists(path))throw new InvalidOperationException("A selected collection file is missing. Check the download path and file selection.");
        }
        var audio = paths.Where(p => AudioExtensions.Contains(Path.GetExtension(p))).ToList();
        if(audio.Count == 0) throw new InvalidOperationException("No supported audio files found. Archives must be unpacked manually.");
        foreach(var file in audio) await ValidateAudio(file, ct);
        var files = paths.Where(p => AudioExtensions.Contains(Path.GetExtension(p)) || (!ImportMetadata.HasAppleCover(book) && (Path.GetExtension(p).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png"))).ToList();
        var numberFiles=selective && files.Select(Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=files.Count;
        var fileNumber=0;
        foreach(var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var relative = selective ? Path.GetFileName(file) : File.Exists(source) ? Path.GetFileName(source) : Path.GetRelativePath(source!,file);
            if(numberFiles)relative=$"{++fileNumber:D5} - {relative}";
            var target = Under(stage, Path.Combine(stage,relative)); NoLinks(target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if(File.Exists(target)) File.Delete(target); // Only a file inside this book's private staging folder.
            var linked = settings.ImportMode == "hardlink-or-copy" && (OperatingSystem.IsWindows() ? CreateHardLinkW(target,file,IntPtr.Zero) : Link(file,target) == 0);
            if(!linked)
            {
                await using var input = File.OpenRead(file); await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await input.CopyToAsync(output,ct);
            }
        }
        await ImportMetadata.Write(stage,book,ct,artworkClient);
        await File.WriteAllTextAsync(Path.Combine(stage,".grimarr.json"), JsonSerializer.Serialize(new { book.Id, book.TorrentHash, importedAt = DateTimeOffset.UtcNow }, Store.Json), ct);
        Directory.CreateDirectory(Path.GetDirectoryName(final)!);
        await Publish(stage,final,settings.LibraryRoot,book.Id,ct);
        return final;
    }
    public static async Task Publish(string stage,string final,string libraryRoot,string bookId,CancellationToken ct)
    {
        try { Directory.Move(stage,final); return; }
        catch(IOException) when(Directory.Exists(stage) && !Directory.Exists(final))
        {
            // Separate library bind mounts can reject a rename even on the same host filesystem.
            // Audiobookshelf ignores dot-prefixed directories and their descendants.
        }
        var stagingRoot=Under(libraryRoot,Path.Combine(libraryRoot,".grimarr-staging"));
        var localStage=Under(stagingRoot,Path.Combine(stagingRoot,bookId));NoLinks(localStage);
        if(Directory.Exists(localStage)) { _=SafeFiles(localStage).ToList();Directory.Delete(localStage,true); }
        Directory.CreateDirectory(localStage);
        foreach(var file in SafeFiles(stage))
        {
            ct.ThrowIfCancellationRequested();
            var target=Under(localStage,Path.Combine(localStage,Path.GetRelativePath(stage,file)));NoLinks(target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using var input=File.OpenRead(file);
            await using var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            await input.CopyToAsync(output,ct);
        }
        ct.ThrowIfCancellationRequested();
        NoLinks(final);Directory.Move(localStage,final);
        _=SafeFiles(stage).ToList();Directory.Delete(stage,true);
    }
    private static IEnumerable<string> SafeFiles(string directory)
    {
        NoLinks(directory);
        foreach(var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            NoLinks(entry);
            if(Directory.Exists(entry)) { foreach(var file in SafeFiles(entry)) yield return file; }
            else yield return entry;
        }
    }
    private static async Task ValidateAudio(string path, CancellationToken ct)
    {
        var info = new ProcessStartInfo("ffprobe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach(var argument in new[] { "-v", "error", "-protocol_whitelist", "file", "-format_whitelist", "mp3,mov,mp4,m4a,3gp,3g2,mj2,flac,ogg", "-select_streams", "a", "-show_entries", "stream=codec_type:format=duration", "-of", "json", path }) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("ffprobe could not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token); var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token); await errors;
            using var json = JsonDocument.Parse(await output);
            if(process.ExitCode != 0 || !json.RootElement.TryGetProperty("streams",out var streams) || streams.GetArrayLength() == 0) throw new InvalidOperationException("A downloaded file has no readable audio stream.");
            if(!json.RootElement.TryGetProperty("format",out var format) || !format.TryGetProperty("duration",out var duration) || !double.TryParse(duration.GetString(), System.Globalization.CultureInfo.InvariantCulture, out var seconds) || !double.IsFinite(seconds) || seconds <= 0) throw new InvalidOperationException("A downloaded audio file has no valid duration.");
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested) { throw new InvalidOperationException("Audio validation timed out. Check the downloaded file."); }
        finally { if(!process.HasExited) process.Kill(true); }
    }
}
