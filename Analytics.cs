using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using SentinelCore.Ipc;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelSpoils;

public enum Progression { Unknown, Doors, Roulette }

internal sealed record MapStats(int Count,long Personal,long Pooled,long Cost,int MissingCosts,
    long Estimate,long Realized,int MissingSales,int Random,int Opens,int Guaranteed,
    int RareQuantity,int Clears,int Concluded,double? Hours)
{
    internal long? Net => MissingCosts==0 && MissingSales==0 ? Personal+Pooled+Realized-Cost : null;
    internal double? PerHour => Hours>0 ? Personal/Hours : null;
    internal static MapStats Read(IEnumerable<Chest> source,DateTimeOffset? through=null)
    {
        var a=source.ToArray();
        var items=a.SelectMany(x=>x.Drops).ToArray();
        var start=a.Length==0?default:a.Min(m=>m.At);
        double? hours=start!=default && through>start && a.All(m=>m.At<=through) ? (through.Value-start).TotalHours : null;
        return new(a.Length,a.Sum(x=>(long)x.PersonalGil),a.Sum(x=>(long)x.Pool),a.Sum(x=>(long)(x.MapPrice??0)),
            a.Count(x=>x.MapPrice==null),items.Sum(x=>(long)x.Quantity*x.UnitEstimate),
            a.Sum(x=>(long)(x.Sold??0)),a.Count(x=>x.Sold==null && x.Drops.Count!=0),
            a.Count(x=>x.Result is Portal.Open or Portal.No),a.Count(x=>x.Result==Portal.Open),a.Count(x=>x.Result==Portal.Guaranteed),
            items.Where(x=>x.Rare).Sum(x=>x.Quantity),a.Count(x=>x.HasPortal && x.Clear),a.Count(x=>x.HasPortal && (x.Clear || x.Ended)),hours);
    }
    internal double? NetPerMap => Net is long amount && Count>0 ? (double)amount/Count : null;
    internal static Dictionary<string,MapStats> Earlier(Journal book,Session selected)
    {
        // Archive order is stable. Never count the selected session or later activity.
        return book.Archive.TakeWhile(x=>x!=selected).Where(x=>x.Closed!=null)
            .SelectMany(x=>x.Maps).Where(m=>!string.IsNullOrWhiteSpace(m.Map))
            .GroupBy(m=>m.Map.Trim(),StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g=>g.Key,g=>Read(g),StringComparer.OrdinalIgnoreCase);
    }
    internal string RandomRate => Random>0 ? $"{Opens}/{Random} · {(double)Opens/Random:P1}" : "No classified rolls";
    internal string Average => Count>0 ? $"{(double)Personal/Count:N0}" : "Unknown";
    internal string Proceeds => Net is long n ? $"{n:N0}" : "Incomplete inputs";
    internal static (int Success,int Known) Advance(IEnumerable<Chest> source, int stage)
    {
        var entries=source.Where(x=>x.HasPortal && x.Stage>=stage).ToArray();
        int success=entries.Count(x=>x.Stage>stage || x.Clear);
        return (success,success+entries.Count(x=>x.Stage==stage && !x.Clear && x.Ended));
    }
    internal static long Due(Session s) => Enumerable.Range(1,Math.Clamp(s.Players,1,8))
        .Sum(i=>Math.Max(0,s.Share-s.Paid.GetValueOrDefault(i)));
}

internal sealed partial class Feature
{
    private PlanningPort? planning;
    private IDalamudPluginInterface? channel;
    private Session? report;
    private int purchase=-1, sales=-1, progression;
    private static readonly string[] Methods=["Unknown","Doors","Roulette"];
    private static readonly string[] Final=["Pending / unknown","Final clear","Confirmed failure"];
    private long queueAt;
    private MapStats? cached;
    private long cacheUntil;
    private string[] analysis=[];
    private Dictionary<string,MapStats> earlier=[];
    private int analysisPage;
    private IEnumerable<ActivityOffer> Propose()
    {
        if (framework?.IsInFrameworkUpdateThread!=true || !Live || Book==null || channel==null || PlanningPort.Private(channel)) return [];
        var offers=new List<ActivityOffer>();
        if (Book.Observations.Count>0)
            offers.Add(new("Map","Review treasure visits",$"{Book.Observations.Count} pending dungeon observations",
                "Reconcile gil and loot",Math.Min(60,Book.Observations.Count*2),30,35));
        if (queue>0 && Environment.TickCount64-Interlocked.Read(ref queueAt)<60000)
        {
            var recent=Book.Archive.TakeLast(8).Where(s=>s.Maps.Count>0).Select(s=>MapStats.Read(s.Maps,s.Closed))
                .Where(x=>x.Hours>0).Select(x=>x.Hours!.Value*60/x.Count).ToArray();
            offers.Add(new("Map","Review the next queued map",$"{queue} maps recently reported by Hub",
                "Map encounter and possible loot",recent.Length==0?15:(int)Math.Clamp(Math.Ceiling(recent.Average()),1,1440),20,50));
        }
        return offers;
    }

    private void ReadStats(Session s)
    {
        var now=Clock();
        cached=MapStats.Read(s.Maps,s.Closed??now);
        cacheUntil=Environment.TickCount64+3000;
        var rows=new List<string>();
        foreach(var group in s.Maps.GroupBy(m=>m.Map,StringComparer.OrdinalIgnoreCase))
        {
            var r=MapStats.Read(group);
            rows.Add($"{group.Key} · {r.Count} maps · {r.Average} gil/map · net {r.Proceeds}");
            rows.Add($"    Random {r.RandomRate} · guaranteed {r.Guaranteed} · {r.RareQuantity} rare items");
            rows.Add($"    Loot estimate {r.Estimate:N0} · extra sales {r.Realized:N0} · {r.MissingSales} unknown");
            if(!string.IsNullOrWhiteSpace(group.Key) && earlier.TryGetValue(group.Key.Trim(),out var previous))
            {
                var delta=r.NetPerMap-previous.NetPerMap;
                rows.Add($"    Earlier · {previous.Count} maps · {previous.Average} gil/map · random {previous.RandomRate}");
                rows.Add(delta.HasValue ? $"    Net change / map {delta:+#,0;-#,0;0} gil relative to earlier sessions"
                    : "    Net comparison requires complete costs and sales.");
            }
        }
        foreach(var group in s.Maps.Where(m=>m.HasPortal).GroupBy(m=>m.Dungeon,StringComparer.OrdinalIgnoreCase))
        {
            var r=MapStats.Read(group);
            rows.Add($"{group.Key} · {r.Clears}/{r.Concluded} confirmed clears · {group.Count()-r.Concluded} pending");
            foreach(var kind in group.GroupBy(x=>x.Progression))
                for (int i=1;i<=Math.Min(99,kind.Max(m=>m.Stage));i++)
                {
                    var (wins,known)=MapStats.Advance(kind,i);
                    rows.Add($"    {kind.Key} {i} · "+(known>0?$"{wins}/{known} advanced or cleared · {(double)wins/known:P1}":"No resolved attempts"));
                }
        }
        foreach(var group in s.Maps.GroupBy(m=>m.Owner,StringComparer.OrdinalIgnoreCase))
        {
            var r=MapStats.Read(group);
            rows.Add($"{group.Key} · {r.Count} maps · pooled {r.Pooled:N0} · {r.Cost:N0} recorded cost");
        }
        foreach(var g in s.Maps.SelectMany(m=>m.Drops).GroupBy(x=>x.Winner,StringComparer.OrdinalIgnoreCase))
            rows.Add($"{g.Key} · {g.Sum(x=>(long)x.Quantity)} received · {g.Sum(x=>(long)x.Quantity*x.UnitEstimate):N0} gil estimate");
        foreach(var g in s.Maps.SelectMany(m=>m.Drops).Where(d=>d.Rare).GroupBy(d=>d.Item,StringComparer.OrdinalIgnoreCase))
            rows.Add($"{g.Key} · {g.Sum(d=>(long)d.Quantity)} rare · {g.Count()} entries");
        analysis=rows.ToArray();
    }
    private void Analytics(ObsidianCanvas c,Session s)
    {
        if (cached==null || Environment.TickCount64>=cacheUntil) ReadStats(s);
        var a=cached!;
        Heading(c,"Map analysis",s.Closed is {} date?$"Archived session · {date.LocalDateTime:g}":"Active session · from the first recorded chest",155);
        if(c.Button("back","Back",c.Width-144,12,140,44)) report=null;
        Metric(c,108,0,"Personal gil/map",a.Average);
        Metric(c,108,1,"Personal gil/h",a.PerHour?.ToString("N0")??"Unknown");
        Metric(c,108,2,"Net ledger",a.Net?.ToString("N0")??"Unknown",Gold);
        var box=Card(c,230,302,"Confirmed proceeds",ObsidianIcon.Bag);
        Line(box,91,"Personal + pool",$"{a.Personal:N0} + {a.Pooled:N0}");
        Line(box,135,"Map purchases",$"{a.Cost:N0} · {a.MissingCosts} unknown",Silver);
        Line(box,177,"Loot estimate",$"{a.Estimate:N0}",Silver);
        Line(box,218,"Additional sales",$"{a.Realized:N0} · {a.MissingSales} unknown");
        Line(box,260,"Outstanding shares",$"{MapStats.Due(s):N0} gil",Gold);
        c.Text("Net = personal + pool + additional sales − map costs. No estimates included.",4,566,18,c.Width-8,Silver);
        c.Text("Advance rates omit pending outcomes. Owner aliases stay local.",4,602,18,c.Width-8,Silver);
        float y=642;
        Pager(c,y,ref analysisPage,analysis.Length,14);
        if (analysis.Length>14) y+=58;
        foreach (string line in analysis.Skip(analysisPage).Take(14))
        {c.Text(line,5,y+20,19,c.Width-10,line.StartsWith("    ")?Silver:Ink);y+=39;}
        if (c.Button("recap","Copy anonymous recap",4,y+8,284,44))
        {ImGui.SetClipboardText(s.Recap());Tell("Copied. No report was sent.");}
        if (c.Button("issue","Report Issue",301,y+8,165,44) && channel!=null && !PlanningPort.Report(channel,"SentinelSpoils")) Tell("Rewind unavailable.");
        End(c,y+66);
    }
    private void OpenStats(Session s)
    {
        report=s;
        earlier=Book==null?[]:MapStats.Earlier(Book,s);
        cached=null;
        analysisPage=0;
    }
}
