using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelSpoils;

internal sealed partial class Feature
{
    private DungeonVisit? reviewing, preparing;
    private List<Drop> packed = [];
    private readonly HashSet<int> take = [];
    private int mergeInto, visitIndex, gainOffset;
    private bool discard, includeGil;

    private void ResetReview()
    {
        reviewing = null;
        mergeInto = visitIndex = gainOffset = 0;
        discard = includeGil = false;
        take.Clear();
    }

    private void Review(ObsidianCanvas c, Journal j)
    {
        Heading(c, "Observations", "Review personal bag gains. A duty completion signal alone cannot prove a final clear.");
        bool enabled = j.ObserveDungeons;
        if (c.Button("watch", enabled ? "Watching dungeons" : "Watching paused", 0, 107, 273, 45,
            ObsidianIcon.Target, enabled ? Mint : Silver))
        {
            j.ObserveDungeons = !enabled;
            if (enabled) { Subscribe(false); observer.Reset(); }
            Changed(enabled ? "Observation paused. Saved visits remain available." : "Dungeon observation enabled.");
        }
        c.Text($"{j.Observations.Count} of {DungeonObserver.Capacity} recent visits", 292, 129, 20, c.Width - 302, Silver, align: 1);
        if (j.Observations.Count == 0)
        {
            c.Text("Visit a treasure dungeon to start a review.", 8, 214, 23, c.Width - 16, Ink, true);
            c.Text("No chest, drop or gil enters your ledger until you confirm it.", 8, 256, 20, c.Width - 16, Silver);
            End(c, 305);
            return;
        }
        int count = j.Observations.Count;
        visitIndex = Math.Clamp(visitIndex, 0, count - 1);
        var box = Card(c, 171, 318, "Dungeon visit", ObsidianIcon.Map);
        Field(box, 72, "Visit", () =>
        {
            var options = j.Observations.Select(x => $"{x.Entered.LocalDateTime:MMM d HH:mm} · {Territory(x.Territory)}").ToArray();
            ImGui.Combo("##visit", ref visitIndex, options, options.Length);
        });
        var v = j.Observations[visitIndex];
        if (reviewing != v)
        {
            reviewing = v;
            take.Clear();
            mergeInto = gainOffset = 0;
            includeGil = discard = false;
        }
        bool active = observer.Active == v;
        Line(box, 143, "Duty completion", v.CompletionSignal ? "Signal received" : "Unconfirmed", v.CompletionSignal ? Mint : Silver);
        Line(box, 185, "Observed gil gains", v.ObservedGil ? $"{v.Gil:N0} gil" : "Unconfirmed", Gold);
        int maps = j.Current.Maps.Count;
        mergeInto = Math.Clamp(mergeInto, 0, maps);
        Field(box, 211, "Destination", () =>
        {
            var options = j.Current.Maps.Select((x, i) => $"{i + 1}. {x.Map} · {x.Owner}").Prepend("New map").ToArray();
            ImGui.Combo("##attach", ref mergeInto, options, options.Length);
        });
        Field(box, 259, "Add gil to personal", () => ImGui.Checkbox("##gil", ref includeGil));

        c.Text(v.Incomplete ? "Partial reading. Check your bag and gil changes before using them."
            : "Select only dungeon rewards. Other bag changes can appear here.",
            4, 518, 19, c.Width - 8, v.Incomplete ? Gold : Silver);

        float y = 551;
        int first = gainOffset;
        if (v.Gains.Count == 0)
        {
            c.Text("No item gains observed.", 8, y + 16, 20, c.Width - 16, Silver);
            y += 57;
        }
        for (int i = first; i < Math.Min(first + 6, v.Gains.Count); i++)
        {
            var gain = v.Gains[i];
            bool selected = take.Contains(i);
            if (c.Button($"gain{i}", selected ? "Selected" : "Include", 0, y, 138, 40, color: selected ? Mint : Silver))
            {
                if (selected) take.Remove(i); else take.Add(i);
            }
            c.Text($"{gain.Quantity:N0} × {ItemLabel(gain)}", 154, y + 20, 21, c.Width - 159, selected ? Mint : Ink);
            y += 48;
        }
        Pager(c, y, ref gainOffset, v.Gains.Count, 6);
        if (v.Gains.Count > 6) y += 56;

        if (active)
            c.Text("Still observing. Leave the dungeon or pause before review.", 4, y + 26, 20, c.Width - 8, Mint);
        else
        {
            if (c.Button("review", "Review map", 0, y + 4, 205, 44, ObsidianIcon.Map, Mint))
            {
                var dest = mergeInto == 0 ? null : j.Current.Maps[mergeInto - 1];
                if (dest != null && !dest.HasPortal && dest.Result != Portal.Unknown)
                    Tell("That map has no portal. Check the selected map or edit it first.");
                else if (includeGil && (long)(dest?.PersonalGil ?? 0) + v.Gil > int.MaxValue)
                    Tell("Gil exceeds the entry limit. Record the amount manually.");
                else
                    Prepare(v, dest, includeGil, take);
            }
            if (c.Button("discard", discard ? "Confirm remove" : "Remove", c.Width - 201, y + 4, 200, 44, color: discard ? Gold : Silver))
            {
                if (!discard) discard = true;
                else
                {
                    if (preparing == v) ResetForm();
                    j.Observations.Remove(v);
                    ResetReview();
                    Changed("Visit removed. Confirmed maps are unchanged.");
                }
            }
        }
        End(c, y + 67);
    }

    internal void Prepare(DungeonVisit visit, Chest? dest, bool addGil, IEnumerable<int> selected)
    {
        if (dest != null) Load(dest);
        else { ResetForm(); label = owner = ""; }
        preparing = visit;
        if (dest?.HasPortal != true) result = (int)Portal.Entered;
        if (string.IsNullOrWhiteSpace(dungeon) || dungeon == "Unknown dungeon") dungeon = Territory(visit.Territory);
        if (stage == 0) stage = 1;
        if (addGil) personal += visit.Gil;
        // Final clears and stage numbers beyond entry always need confirmation.
        packed = selected.Order().Select(i => visit.Gains[i])
            .Select(g => new Drop(ItemLabel(g), "Self", g.Quantity, 0, false, g.At)).ToList();
        settings.Page = 1;
    }
}
