using Dalamud.Game.DutyState;
using Dalamud.Game.ClientState.Conditions;
using SentinelCore;
using SentinelCore.Navigation;
using SentinelCore.UI;
using Dalamud.Game.Inventory;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using System.Globalization;

namespace SentinelSpoils;

// A territory change, a duty signal and personal bag gains are three different facts.
// Keep them out of the player's confirmed ledger until an explicit review.
public sealed class DungeonVisit
{
    public uint Territory { get; set; }
    public DateTimeOffset Entered { get; set; }
    public bool CompletionSignal { get; set; }
    public int Gil { get; set; }
    public bool ObservedGil { get; set; }
    public List<BagGain> Gains { get; set; } = [];
    public bool Incomplete { get; set; }
}

public sealed record BagGain(uint Item, bool HighQuality, int Quantity, DateTimeOffset At);

internal sealed class DungeonObserver
{
    internal const int Capacity = 24;
    public DungeonVisit? Active { get; private set; }
    private uint territory;
    private Dictionary<(uint Item, bool Hq), int>? baseline;
    private int? previousGil;

    public void Reset()
    {
        territory = 0;
        Active = null;
        baseline = null;
        previousGil = null;
    }

    public bool Enter(Journal book, uint area, DateTimeOffset now)
    {
        if (territory == area) return false;
        Reset();
        territory = area;
        if (Feature.Territory(area).Length == 0) return false;
        if (book.Observations.Count >= Capacity) book.Observations.RemoveAt(0);
        Active = new() { Territory = area, Entered = now };
        book.Observations.Add(Active);
        return true;
    }

    public bool Completed(uint area)
    {
        if (Active == null || Active.Territory != area || Active.CompletionSignal) return false;
        Active.CompletionSignal = true;
        return true;
    }

    public bool Missing()
    {
        baseline = null;
        previousGil = null;
        if (Active == null || Active.Incomplete) return false;
        Active.Incomplete = true;
        return true;
    }

    public bool Observe(Dictionary<(uint Item, bool Hq), int> bags, int? gil, DateTimeOffset now)
    {
        if (Active == null) return false;
        var changed = false;
        if (previousGil.HasValue && gil.HasValue && !Active.ObservedGil)
        {
            Active.ObservedGil = true;
            changed = true;
        }
        if (previousGil is { } previous && gil is { } amount && amount > previous)
        {
            Active.Gil = (int)Math.Min(int.MaxValue, (long)Active.Gil + amount - previous);
            changed = true;
        }
        previousGil = gil;
        if (baseline != null)
        {
            foreach (var (key, amountHeld) in bags)
            {
                int delta = amountHeld - baseline.GetValueOrDefault(key);
                if (delta <= 0) continue;
                changed = true;
                int index = Active.Gains.FindIndex(g => g.Item == key.Item && g.HighQuality == key.Hq);
                if (index < 0 && Active.Gains.Count < 128 && delta <= 9999)
                    Active.Gains.Add(new(key.Item, key.Hq, delta, now));
                else if (index >= 0 && (long)Active.Gains[index].Quantity + delta <= 9999)
                    Active.Gains[index] = Active.Gains[index] with { Quantity = Active.Gains[index].Quantity + delta };
                else Active.Incomplete = true;
            }
        }
        baseline = bags;
        return changed;
    }
}

// This hint contains neither map coordinates nor an actionable travel command.
internal sealed record MapCheck(long At,uint Territory,int Count,uint Rank,bool? Key,bool Restricted,bool Busy)
{
    internal bool Fresh(long now,uint territory,int count) => Territory!=0 && Territory==territory &&
        Count==count && now-At is >=0 and <15000;

    internal string Guidance => Restricted ? "Travel restricted. Check again in the open world." :
        Busy ? "Sentinel activity in progress. Finish it before map travel." :
        Rank==0 ? (Count>0?"Hub → Treasure Maps → Next Map. Confirm the flag first.":"No map reported. View or decipher a map first.") :
        Key==false ? "Map key no longer present. View the current map again." :
        Key==null ? "Map key unverified. Wait for key items and check again." :
        "Key found. Hub → Treasure Maps → Open My Map. Verify before Dig.";
}

internal sealed partial class Feature
{
    internal const string HubChannel = "Sentinel.SentinelHub.Treasure.v1";
    private readonly IDataManager? data;
    private readonly IDalamudPluginInterface? hub;
    internal MapCheck? mapCheck;
    private readonly DungeonObserver observer = new();
    private static readonly GameInventoryType[] MainBags =
        [GameInventoryType.Inventory1, GameInventoryType.Inventory2, GameInventoryType.Inventory3, GameInventoryType.Inventory4];
    private volatile bool bagsDirty;
    private bool hooked;
    private void Zone(uint area)
    {
        if(mapCheck!=null)mapCheck=mapCheck with {Territory=0};
        if (!Live || Book == null || !Book.ObserveDungeons) return;
        ChangeArea(Book, area);
    }

    private void ChangeArea(Journal book, uint area)
    {
        location = Territory(area);
        if (observer.Enter(book, area, Clock()))
        {
            bagsDirty = true;
            SaveSoon();
        }
        Subscribe(observer.Active != null);
    }

    private void Subscribe(bool enabled)
    {
        if (inventory == null || hooked == enabled) return;
        if (enabled) inventory.InventoryChangedRaw += Dirty;
        else inventory.InventoryChangedRaw -= Dirty;
        hooked = enabled;
    }

    private void Dirty(IReadOnlyCollection<InventoryEventArgs> _) => bagsDirty = true;

    private void Completed(IDutyStateEventArgs e)
    {
        if (Live && e.TerritoryType.RowId == client?.TerritoryType && observer.Completed(e.TerritoryType.RowId))
            SaveSoon();
    }

    private void SampleBags()
    {
        if (!bagsDirty || inventory == null || observer.Active == null) return;
        bagsDirty = false;
        try
        {
            Dictionary<(uint, bool), int> bags = [];
            foreach (var bag in MainBags)
            {
                var entries = inventory.GetInventoryItems(bag);
                if (entries.Length != 35) { Unavailable(); return; }
                foreach (ref readonly var entry in entries)
                {
                    if (entry.IsEmpty || entry.Quantity <= 0 || entry.BaseItemId == 0) continue;
                    var key = (entry.BaseItemId, entry.IsHq);
                    bags[key] = checked(bags.GetValueOrDefault(key) + entry.Quantity);
                }
            }
            int? gil = null;
            foreach (ref readonly var entry in inventory.GetInventoryItems(GameInventoryType.Currency))
                if (entry.BaseItemId == 1 && entry.Quantity >= 0) { gil = entry.Quantity; break; }
            if (observer.Observe(bags, gil, Clock())) SaveSoon();
        }
        catch { Unavailable(); }
    }

    private void Unavailable()
    {
        if (observer.Missing()) SaveSoon();
        bagsDirty = true;
    }

    internal static bool TryReadHub(string? payload, out int count, out uint rank)
    {
        count = 0;
        rank = 0;
        if (payload is not { Length: > 2 and <= 16 }) return false;
        var split = payload.IndexOf('|');
        return split > 0
            && int.TryParse(payload.AsSpan(0, split), NumberStyles.None, CultureInfo.InvariantCulture, out count)
            && count is >= 0 and <= 200
            && uint.TryParse(payload.AsSpan(split + 1), NumberStyles.None, CultureInfo.InvariantCulture, out rank)
            && rank <= ushort.MaxValue;
    }

    private bool? MapKey(uint item)
    {
        if(inventory==null || item==0)return null;
        try
        {
            var slots=inventory.GetInventoryItems(GameInventoryType.KeyItems);
            if(slots.Length==0)return null;
            foreach(ref readonly var slot in slots)
                if(slot.ItemId==item && slot.Quantity>0)return true;
            return false;
        }
        catch{return null;}
    }

    private bool RestrictedMapTravel(uint area)=>area==0 || Territory(area)!="" || client?.IsPvP!=false ||
        conditions==null || conditions[ConditionFlag.BetweenAreas] || conditions[ConditionFlag.BetweenAreas51] ||
        conditions[ConditionFlag.InCombat] || conditions[ConditionFlag.BoundByDuty] || conditions[ConditionFlag.BoundByDuty56] ||
        conditions[ConditionFlag.BoundByDuty95] || conditions[ConditionFlag.Unconscious] ||
        conditions[ConditionFlag.WatchingCutscene] || conditions[ConditionFlag.OccupiedInCutSceneEvent];

    private static bool RouteBusy()=>MtrLease.Owner.Length!=0 || SentinelActivityLease.CurrentOwner.Length!=0;

    private void InvalidateCheck(uint area)
    {
        // Invalidate a one-shot hint on a change. Never poll Hub for a map or
        // assume that a previous rank can identify the current dig spot.
        if(mapCheck is {Territory:>0} check && (!check.Fresh(Environment.TickCount64,area,queue) ||
            check.Restricted!=RestrictedMapTravel(area) || check.Busy!=RouteBusy()))
            mapCheck=check with {Territory=0};
    }

    private void ReadHub()
    {
        mapCheck=null;
        try
        {
            if(!Live || hub==null || PlanningPort.Private(hub))
            {Tell("Hub map check unavailable. Check login and privacy mode.");return;}
            var reader = hub?.GetIpcSubscriber<string>(HubChannel);
            if (reader?.HasFunction == true && TryReadHub(reader.InvokeFunc(), out var count, out var rank))
            {
                var now=Environment.TickCount64;
                Interlocked.Exchange(ref queue,count);
                Interlocked.Exchange(ref queueAt,now);
                uint area=client?.TerritoryType??0;
                bool restricted=RestrictedMapTravel(area);
                bool busy=RouteBusy();
                var row = rank == 0 ? null : data?.GetExcelSheet<TreasureHuntRank>().GetRowOrDefault(rank);
                bool? key=!restricted && row is {} candidate ? MapKey(candidate.KeyItemName.RowId) : null;
                mapCheck=new(now,area,count,rank,key,restricted,busy);
                if(key==false){Tell("This map key is missing. The current entry was kept.");return;}
                if (row is { } r && r.ItemName.RowId > 0)
                {
                    var mapName = r.ItemName.Value.Name.ExtractText();
                    if (!string.IsNullOrWhiteSpace(mapName))
                    {
                        label = Clean(mapName);
                        Tell($"{count} queued · Confirm the map and owner before saving.");
                        return;
                    }
                }
                Tell($"{count} queued · No deciphered map type available.");
                return;
            }
        }
        catch { /* Hub is optional. Never modify the queue. */ }
        queue = -1;
        mapCheck=null;
        Tell("Hub Treasure Maps unavailable. Enter your map manually.");
    }

    private readonly Dictionary<uint, string> itemNames = [];
    private string ItemLabel(BagGain gain)
    {
        if (!itemNames.TryGetValue(gain.Item, out string? name))
        {
            try { name = data?.GetExcelSheet<Item>().GetRowOrDefault(gain.Item)?.Name.ExtractText(); }
            catch { name = null; }
            if (string.IsNullOrWhiteSpace(name)) name = $"Item #{gain.Item}";
            if (itemNames.Count >= 256) itemNames.Clear();
            itemNames[gain.Item] = name;
        }
        return Clean(gain.HighQuality ? $"{name} (HQ)" : name);
    }
}
