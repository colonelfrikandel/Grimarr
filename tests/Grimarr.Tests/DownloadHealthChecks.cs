using System.Text.Json;
using Grimarr;
using Microsoft.Extensions.Configuration;

static class DownloadHealthChecks
{
    public static void Run(Action<string,bool> check)
    {
        var now=DateTimeOffset.UtcNow;
        JsonElement Torrent(string state,string extra="")=>JsonDocument.Parse("{\"state\":\""+state+"\",\"progress\":0.4,\"amount_left\":30"+extra+"}").RootElement.Clone();
        foreach(var (state,code) in new[]{("pausedDL","paused"),("stoppedDL","paused"),("metaDL","metadata"),("forcedMetaDL","metadata"),("queuedDL","queued"),("checkingDL","checking"),("checkingUP","checking"),("checkingResumeData","checking"),("moving","moving"),("allocating","allocating"),("error","storage-error"),("missingFiles","missing-files")})
            check("Download diagnostics explain "+state,DownloadHealth.Sample(Torrent(state),now).Code==code);
        check("Missing metrics remain unknown, not zero",DownloadHealth.Sample(Torrent("stalledDL"),now) is {Code:"waiting",ConnectedSeeds:null,DownloadBytesPerSecond:null,EtaSeconds:null});
        check("Unknown client state cannot leak arbitrary client text",!JsonSerializer.Serialize(DownloadHealth.Sample(Torrent("private-url-sentinel"),now)).Contains("private-url-sentinel"));
        check("No connected peers is distinct from dead torrents",DownloadHealth.Sample(Torrent("stalledDL",",\"dlspeed\":0,\"num_seeds\":0,\"num_leechs\":0"),now).Code=="no-peers");
        check("Reported swarm seeds are distinct from connected seeds",DownloadHealth.Sample(Torrent("stalledDL",",\"dlspeed\":0,\"num_seeds\":0,\"num_leechs\":0,\"num_complete\":5"),now).Code=="waiting-connections");
        check("Partial peers can transfer without any connected seed",DownloadHealth.Sample(Torrent("downloading",",\"dlspeed\":1000,\"num_seeds\":0,\"num_leechs\":3,\"availability\":0.5"),now).Code=="downloading");
        check("Incomplete available pieces get a distinct waiting explanation",DownloadHealth.Sample(Torrent("stalledDL",",\"dlspeed\":0,\"num_seeds\":0,\"num_leechs\":3,\"availability\":0.5"),now).Code=="partial-availability");
        var sample=DownloadHealth.Sample(Torrent("downloading",",\"dlspeed\":1024,\"eta\":60,\"num_complete\":-1,\"num_seeds\":2"),now);
        check("Active download exposes speed and finite ETA",sample.DownloadBytesPerSecond==1024 && sample.EtaSeconds==60 && sample.KnownSeeds==null && sample.ConnectedSeeds==2);
        foreach(var eta in new[]{-1L,0L,8_640_000L,long.MaxValue})check("Unknown/sentinel ETA is not presented as a prediction ("+eta+")",DownloadHealth.Sample(Torrent("downloading",",\"dlspeed\":1,\"eta\":"+eta),now).EtaSeconds==null);
        var invalid=DownloadHealth.Sample(Torrent("downloading",",\"dlspeed\":\"0\",\"num_seeds\":1.5,\"num_leechs\":1e100,\"availability\":1e999"),now);
        check("Malformed and overflowing optional counters remain unknown",invalid.DownloadBytesPerSecond==null && invalid.ConnectedSeeds==null && invalid.ConnectedPeers==null && invalid.Availability==null);
        var stale=DownloadHealth.Unavailable(now.AddMinutes(2),sample);
        check("Outages retain sample timestamps and explicitly mark stale metrics",stale.Code=="client-unavailable" && stale.Stale && stale.SampledAt==now && stale.CheckedAt>now && stale.DownloadBytesPerSecond==1024 && stale.EtaSeconds==null);
        check("An outage before the first sample invents no counters",DownloadHealth.Unavailable(now,null) is {SampledAt:null,ConnectedSeeds:null});
        foreach(var state in new[]{"metaDL","forcedMetaDL","checkingDL","moving","allocating"})
        {
            using var doc=JsonDocument.Parse("{\"progress\":1,\"amount_left\":0}");
            check("Pending client work prevents early import ("+state+")",!DownloadHealth.Complete(doc.RootElement,state));
        }
        using(var doc=JsonDocument.Parse("{\"progress\":1,\"amount_left\":0}"))check("Completed audio remains importable",DownloadHealth.Complete(doc.RootElement,"stalledUP"));
        var root=Path.Combine(Path.GetTempPath(),"grimarr-password-change-"+Guid.NewGuid().ToString("N"));
        try
        {
            var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["GRIMARR_CONFIG"]=root,["GRIMARR_PASSWORD"]="initial"}).Build();var passwords=new OwnerPassword(config);var before=passwords.Current();
            check("Incorrect current password cannot mutate the verifier",!passwords.TryChange("wrong","next",OwnerPassword.Fingerprint(before)) && passwords.Current()==before);
            check("Web changes accept an explicitly empty new password",passwords.TryChange("initial","",OwnerPassword.Fingerprint(before)) && OwnerPassword.Verify(passwords.Current(),""));
            check("Stale password snapshots cannot overwrite a concurrent reset",!passwords.TryChange("initial","next",OwnerPassword.Fingerprint(before)) && OwnerPassword.Verify(passwords.Current(),""));
        }
        finally{Directory.Delete(root,true);}
    }
}
