using Grimarr;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;

static class CollectionChecks
{
    public static async Task Run(Action<string,bool> check)
    {
        var book=new Book { Title="The Final Empire",Author="Brandon Sanderson",Preferences=new(Narration:"standard") };
        var hash=new string('a',40);
        var release=new Release { IsCollection=true,Title="Brandon Sanderson Audiobook Collection",Language="english",Abridgement="unabridged",Seeders=3,Size=5000,InfoHash=hash };
        var standard=new TorrentFile(0,"Author Collection/The Final Empire (standard).m4b",1000,1,1);
        var dramatized=new TorrentFile(1,"Author Collection/The Final Empire (GraphicAudio).m4b",1000,0,1);
        var other=new TorrentFile(2,"Author Collection/The Well of Ascension.m4b",1000,0,1);
        var image=new TorrentFile(3,"Author Collection/cover.jpg",100,0,1);
        TorrentFile[] files=[standard,dramatized,other,image];
        check("Author pack titles are detected",Ranking.IsCollection(release.Title) && Ranking.IsCollection("Brandon Sanderson All Books"));
        var proxy="http://prowlarr:9696/2/download?link=fixture";
        var wrapped=Integrations.NormalizeSearchRelease(release with { MagnetUrl=proxy });
        check("Prowlarr HTTP magnet proxy is treated as a download URL",wrapped.DownloadUrl==proxy && wrapped.MagnetUrl==null);
        var magnet="magnet:?xt=urn:btih:"+hash;
        check("Direct magnet remains available for identity validation",Integrations.NormalizeSearchRelease(release with { MagnetUrl=magnet }).MagnetUrl==magnet);
        check("Collection matching selects standard edition and excludes dramatized audio",CollectionMatching.Suggest(book,release,files).SequenceEqual([standard.Name]));
        check("Collection matching respects dramatized preference",CollectionMatching.Suggest(book with { Preferences=new(Narration:"dramatized") },release,files).SequenceEqual([dramatized.Name]));
        check("Multiple eligible recordings require review",CollectionMatching.Suggest(book with { Preferences=new(Narration:"either") },release,files).Length==0);
        check("Unconfirmed language requires review",CollectionMatching.Suggest(book,release with { Language=null },files).Length==0);
        check("Unsafe file names are excluded",!CollectionMatching.SafeName("../book.m4b") && !CollectionMatching.SafeName("C:/book.m4b") && !CollectionMatching.SafeName("/book.m4b"));
        var plan=CollectionMatching.Priorities(files,new HashSet<string>{standard.Name},true);
        check("Initial collection disables all nonselected audio and ancillary files",plan.Disable.SequenceEqual([1,2,3]) && plan.Enable.Length==0);
        var updated=files.Select(f=>f.Index==0 ? f : f with { Priority=0 }).ToArray();
        var reuse=CollectionMatching.Priorities(updated,new HashSet<string>{standard.Name,other.Name},false);
        check("Reusing a collection enables only the additional book",reuse.Disable.Length==0 && reuse.Enable.SequenceEqual([2]));

        var root=Path.Combine(Path.GetTempPath(),"grimarr-collection-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try
        {
            var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["GRIMARR_CONFIG"]=root}).Build();
            var provider=DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(root,"keys")));
            var store=new Store(config,provider);
            store.Save(new CollectionSource(hash,book.Author,release with { MagnetUrl="magnet:?xt=urn:btih:"+hash+"&tr=privatefixture" },false));
            var downloads=Path.Combine(root,"downloads");var library=Path.Combine(root,"library");Directory.CreateDirectory(downloads);Directory.CreateDirectory(library);
            var frame=new byte[417];new byte[]{0xff,0xfb,0x90,0x64}.CopyTo(frame,0);
            var audio=Enumerable.Range(0,60).SelectMany(_=>frame).ToArray();
            var a="Collection/Final Empire/01.mp3";var b="Collection/Well of Ascension/01.mp3";
            foreach(var file in new[]{a,b})
            {
                var path=Path.Combine(downloads,file);Directory.CreateDirectory(Path.GetDirectoryName(path)!);await File.WriteAllBytesAsync(path,audio);
            }
            var settings=new Settings { DownloadRoot=downloads,LibraryRoot=library,ImportMode="copy",PathMappings=[new("/downloads",downloads)] };
            var first=book with { SelectedRelease=release,TorrentHash=hash,CollectionFiles=[a] };
            var second=book with { Id=Guid.NewGuid().ToString("N"),Title="The Well of Ascension",SelectedRelease=release,TorrentHash=hash,CollectionFiles=[b] };
            store.Save(first);store.Save(second);
            var reopened=new Store(config,provider);
            check("Shared collection identity and independent file choices persist after restart",reopened.Collections().Single().Hash==hash && reopened.Books().Count==2 && reopened.Books().All(x=>x.TorrentHash==hash) && reopened.Books().SelectMany(x=>x.CollectionFiles).ToHashSet().SetEquals([a,b]));
            var importer=new Importer();
            var importedA=await importer.Import(settings,first,"/downloads",CancellationToken.None);
            var importedB=await importer.Import(settings,second,"/downloads",CancellationToken.None);
            check("Each book imports only its own audio from a shared torrent",importedA!=importedB && Directory.GetFiles(importedA,"*.mp3",SearchOption.AllDirectories).Length==1 && Directory.GetFiles(importedB,"*.mp3",SearchOption.AllDirectories).Length==1 && File.Exists(Path.Combine(downloads,a)) && File.Exists(Path.Combine(downloads,b)));
            reopened.Remove(first);reopened.Remove(second);
            check("Collection remains reusable after individual book entries are removed",new Store(config,provider).Collections().Single().Hash==hash);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();Directory.Delete(root,true); }
    }
}
