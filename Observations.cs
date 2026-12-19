using Dalamud.Game.DutyState;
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

internal sealed partial class Feature
{
    internal const string HubChannel = "Sentinel.SentinelHub.Treasure.v1";
    private readonly IDataManager? data;
    private readonly IDalamudPluginInterface? hub;
    private readonly DungeonObserver observer = new();
    private static readonly GameInventoryType[] MainBags =
        [GameInventoryType.Inventory1, GameInventoryType.Inventory2, GameInventoryType.Inventory3, GameInventoryType.Inventory4];
    private volatile bool bagsDirty;
    private bool hooked;
    private void Zone(uint area)
    {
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

    private void ReadHub()
    {
        try
        {
            var reader = hub?.GetIpcSubscriber<string>(HubChannel);
            if (reader?.HasFunction == true && TryReadHub(reader.InvokeFunc(), out var count, out var rank))
            {
                queue = count;
                var row = rank == 0 ? null : data?.GetExcelSheet<TreasureHuntRank>().GetRowOrDefault(rank);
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
