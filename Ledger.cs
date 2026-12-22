using System.Text;
using Newtonsoft.Json;

namespace SentinelSpoils;

public enum Portal { Unknown, No, Open, Guaranteed, Ineligible, Entered }
public sealed class Chest
{
    public DateTimeOffset At { get; set; }
    public string Map { get; set; } = "";
    public string Owner { get; set; } = "";
    public Portal Result { get; set; }
    public string Dungeon { get; set; } = "";
    public int Stage { get; set; }
    public string Route { get; set; } = "";
    public bool Clear { get; set; }
    public int? MapPrice { get; set; }
    public int? Sold { get; set; }
    public bool Ended { get; set; }
    public Progression Progression { get; set; }
    public int PersonalGil { get; set; }
    public int Pool { get; set; }
    public List<Drop> Drops { get; set; } = [];
    [JsonIgnore] public bool HasPortal => Result is Portal.Open or Portal.Guaranteed or Portal.Entered;
}
public sealed record Drop(string Item, string Winner, int Quantity, int UnitEstimate, bool Wanted, DateTimeOffset At, bool Rare = false);
public sealed class Session
{
    public DateTimeOffset? Closed { get; set; }
    public Dictionary<int,long> Paid {get;set;}=[];
    public int Players { get; set; } = 1;
    public List<Chest> Maps { get; set; } = [];
    [JsonIgnore] public long Pot => Maps.Sum(m => (long)m.Pool);
    [JsonIgnore] public long Personal => Maps.Sum(m => (long)m.PersonalGil);
    [JsonIgnore] public long Estimates => Maps.SelectMany(m => m.Drops).Sum(d => (long)d.Quantity * d.UnitEstimate);
    [JsonIgnore] public int Counted => Maps.Count(m => m.Result is Portal.Open or Portal.No);
    [JsonIgnore] public int Opened => Maps.Count(m => m.Result == Portal.Open);
    [JsonIgnore] public int Guaranteed => Maps.Count(m => m.Result == Portal.Guaranteed);
    [JsonIgnore] public int Clears => Maps.Count(m => m.Clear && m.HasPortal);
    [JsonIgnore] public string Rate => Counted == 0 ? "No rolls" : $"{Opened * 100.0 / Counted:0.#}%";
    [JsonIgnore] public long Share => Pot / Math.Clamp(Players, 1, 8);
    [JsonIgnore] public long Remainder => Pot % Math.Clamp(Players, 1, 8);
    public string Recap()
    {
        // No strings from player input. This text is safe to paste without names or chat mentions.
        var text = new StringBuilder($"Treasure night  •  {Maps.Count} maps  •  {Clears} final clears\n");
        text.Append($"Random portals {Opened}/{Counted} ({Rate})  •  guaranteed {Guaranteed}\n");
        text.Append($"Unclassified portals {Maps.Count(m => m.Result == Portal.Entered)}  •  personal gil {Personal:N0}\n");
        text.Append($"Drops logged {Maps.Sum(m => m.Drops.Count)}  •  rare {Maps.Sum(m => m.Drops.Count(d => d.Rare))}  •  furthest stage {Maps.Select(m => m.Stage).DefaultIfEmpty().Max()}\n");
        text.Append($"Pooled proceeds {Pot:N0} gil  •  {Share:N0} each for {Players}  •  {Remainder} left");
        var totals=MapStats.Read(Maps);
        text.Append($"\nMap costs {totals.Cost:N0} recorded · net {totals.Proceeds} · outstanding {MapStats.Due(this):N0} gil");
        return text.ToString();
    }
}
public sealed class Journal
{
    public bool ObserveDungeons { get; set; } = true;
    public List<DungeonVisit> Observations { get; set; } = [];
    public Session Current { get; set; } = new();
    public List<Session> Archive { get; set; } = [];
    public bool Close(DateTimeOffset at)
    {
        if (Current.Maps.Count == 0) return false;
        Current.Closed = at;
        Archive.Add(Current);
        Current = new Session { Players = Current.Players };
        return true;
    }
    public bool Reopen()
    {
        if (Current.Maps.Count != 0 || Archive.Count == 0) return false;
        Current = Archive[^1];
        Current.Closed = null;
        Archive.RemoveAt(Archive.Count - 1);
        return true;
    }
}
