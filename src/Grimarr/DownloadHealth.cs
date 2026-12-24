using System.Text.Json;

namespace Grimarr;

public sealed record DownloadHealth(string Code,string Summary,string Advice,DateTimeOffset CheckedAt)
{
    private static readonly HashSet<string> States=["error","missingFiles","pausedDL","stoppedDL","metaDL","forcedMetaDL","queuedDL","checkingDL","checkingUP","checkingResumeData","moving","allocating","downloading","forcedDL","stalledDL","uploading","pausedUP","stoppedUP","queuedUP","stalledUP","forcedUP"];
    public DateTimeOffset? SampledAt {get;init;}
    public bool Stale {get;init;}
    public string? ClientState {get;init;}
    public int? ConnectedSeeds {get;init;}
    public int? KnownSeeds {get;init;}
    public int? ConnectedPeers {get;init;}
    public long? DownloadBytesPerSecond {get;init;}
    public long? EtaSeconds {get;init;}
    public double? Availability {get;init;}
    public double? Progress {get;init;}
    public static double? Number(JsonElement torrent,string key)
    {
        if(torrent.ValueKind!=JsonValueKind.Object || !torrent.TryGetProperty(key,out var value) || value.ValueKind!=JsonValueKind.Number || !value.TryGetDouble(out var number) || !double.IsFinite(number) || number<0)return null;
        return number;
    }
    private static long? Integer(JsonElement torrent,string key)=>Number(torrent,key) is {} n && n<long.MaxValue && n==Math.Truncate(n) ? (long)n : null;
    private static int? Count(JsonElement torrent,string key)=>Integer(torrent,key) is {} n && n<=int.MaxValue ? (int)n : null;
    public static double? ReadProgress(JsonElement torrent)=>Number(torrent,"progress") is {} p && p<=1 ? p : null;
    public static bool Complete(JsonElement torrent,string state)=>States.Contains(state) && ReadProgress(torrent)>=1 && Integer(torrent,"amount_left")==0 && !state.StartsWith("checking",StringComparison.Ordinal) && state is not ("moving" or "metaDL" or "forcedMetaDL" or "allocating" or "error" or "missingFiles");
    public static DownloadHealth Missing(DateTimeOffset now,bool confirmed=false)=>new("missing",confirmed ? "Torrent missing from qBittorrent" : "Waiting for qBittorrent to report this torrent",confirmed ? "Retry this release after checking the download client. Existing files are retained." : "Grimarr allows two minutes for a newly submitted torrent to appear before marking it missing.",now);
    public static DownloadHealth Unavailable(DateTimeOffset now,DownloadHealth? previous)=>
        (previous ?? new("client-unavailable","","",now)) with {Code="client-unavailable",Summary="Download status unavailable",Advice="Test the qBittorrent connection in Settings and check that its Web UI is reachable. This does not mark the release as failed.",CheckedAt=now,Stale=true,EtaSeconds=null};
    public static DownloadHealth Sample(JsonElement torrent,DateTimeOffset now)
    {
        var state=Integrations.Text(torrent,"state");var rate=Integer(torrent,"dlspeed");var seeds=Count(torrent,"num_seeds");var peers=Count(torrent,"num_leechs");var known=Count(torrent,"num_complete");var availability=Number(torrent,"availability");
        var info=state switch {
            "error" => ("storage-error","qBittorrent reports a storage error","Check free space, folder permissions and the save location in qBittorrent before retrying."),
            "missingFiles" => ("missing-files","Downloaded files are missing","Restore the files or correct their location in qBittorrent, then retry this release."),
            "pausedDL" or "stoppedDL" => ("paused","Download paused in qBittorrent","Resume it in qBittorrent when ready. Paused downloads do not count as stalled."),
            "metaDL" or "forcedMetaDL" => ("metadata","Waiting for torrent metadata","A peer must supply the file list. Check peers/trackers in qBittorrent. A torrent file supplies metadata but still needs peers for audio."),
            "queuedDL" => ("queued","Queued in qBittorrent","The download client is holding this transfer in its queue. Wait or review its active-download limits."),
            "checkingDL" or "checkingUP" or "checkingResumeData" => ("checking","qBittorrent is checking files","Wait for the file check to finish. Checking time does not count as a download stall."),
            "moving" => ("moving","qBittorrent is moving files","Wait until the move completes. Grimarr imports only after the client finishes."),
            "allocating" => ("allocating","qBittorrent is allocating storage","Wait for allocation, or check storage in the download client if it does not finish."),
            _ when Complete(torrent,state) => ("complete","Download complete","Grimarr can validate the audio and import it when automation is enabled."),
            "downloading" or "forcedDL" or "stalledDL" when rate>0 => ("downloading","Downloading audio","The client is receiving data. Connected seed counts can change while downloading."),
            "downloading" or "forcedDL" or "stalledDL" when rate==0 && seeds==0 && peers==0 && known>0 => ("waiting-connections","Waiting for peer connections","The client reports seeds in the swarm, but none are connected. Check trackers or wait for reachable peers."),
            "downloading" or "forcedDL" or "stalledDL" when rate==0 && seeds==0 && peers==0 => ("no-peers","No connected seeds or peers","The client currently has no connections supplying data. Check trackers in qBittorrent or wait for peers; seed availability can change."),
            "downloading" or "forcedDL" or "stalledDL" when rate==0 && availability<1 && seeds==0 => ("partial-availability","Connected peers do not offer a complete copy","Wait for more pieces/peers, or review another release if this persists. This observation alone does not fail the download."),
            "downloading" or "forcedDL" or "stalledDL" => ("waiting","Waiting for download progress","The client is not currently reporting a transfer. Check peers and trackers; Grimarr keeps monitoring under your stall-timeout setting."),
            _ => ("unknown","Waiting for a supported download status","Open qBittorrent to inspect this transfer. Missing metrics are shown as unknown, not zero.")
        };
        var eta=Integer(torrent,"eta");
        return new(info.Item1,info.Item2,info.Item3,now) {SampledAt=now,ClientState=States.Contains(state) ? state : null,ConnectedSeeds=seeds,KnownSeeds=known,ConnectedPeers=peers,DownloadBytesPerSecond=rate,Availability=availability,Progress=ReadProgress(torrent),EtaSeconds=info.Item1=="downloading" && eta>0 && eta<8_640_000 ? eta : null};
    }
}
