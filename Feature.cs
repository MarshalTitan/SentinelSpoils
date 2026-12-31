using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using SentinelCore.Diagnostics;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelSpoils;

internal sealed partial class Feature
{
    public ObsidianPage[] Pages { get; } =
    [
        new(0, "Session", ObsidianIcon.Map), new(1, "Log a map", ObsidianIcon.Plus),
        new(2, "Loot", ObsidianIcon.Bag), new(3, "Party split", ObsidianIcon.Layers),
        new(4, "History", ObsidianIcon.History, true), new(5, "Observations", ObsidianIcon.List)
    ];
    private static readonly string[] Results = ["Unknown", "No portal", "Random portal", "Guaranteed portal", "No portal possible", "Portal · roll unknown"];
    private static readonly string[] Conclusions = ["Not cleared / pending", "Final clear"];
    public static string Territory(uint id) => id switch
    {
        558 => "The Aquapolis",
        712 => "The Lost Canals of Uznair",
        725 => "The Hidden Canals of Uznair",
        794 => "The Shifting Altars of Uznair",
        879 => "The Dungeons of Lyhe Ghiah",
        924 => "The Shifting Oubliettes of Lyhe Ghiah",
        1000 => "The Excitatron 6000",
        1123 => "The Shifting Gymnasion Agonon",
        1209 => "Cenote Ja Ja Gural",
        1279 => "Vault Oneiron",
        _ => ""
    };
    private int queue = -1, pending, hints, result, stage, personal, pool, clear, offset, history, target, price, quantity = 1;
    private string label = "", owner = "", dungeon = "", route = "", item = "", winner = "", location = "";
    private Chest? editing, removed;
    private bool end, wanted;
    private IDisposable? Connect(IDalamudPluginInterface? pi)
    {
        channel=pi;
        if(pi!=null) planning=new PlanningPort(pi,"SentinelSpoils",Propose,
                snapshot:()=>framework?.IsInFrameworkUpdateThread==true ? DisplayBackup.Capture(settings) : "",
                restore:(json,apply)=>{
                    if(framework?.IsInFrameworkUpdateThread!=true || !DisplayBackup.Restore(settings,json,apply))return false;
                    if(apply)SaveSoon();
                    return true;
                });
        if (client != null) client.TerritoryChanged += Zone;
        if (duty != null) duty.DutyCompleted += Completed;
        return pi == null ? null : SentinelSignals.Listen(pi, s =>
        {
            if (s.Source != SignalSource.Hub) return;
            if (s.Kind == SignalKind.MapAdded) Interlocked.Increment(ref pending);
            if (s.Kind == SignalKind.QueueCount && s.Value is >= 0 and <= 200) {Interlocked.Exchange(ref queue, s.Value); Interlocked.Exchange(ref queueAt,Environment.TickCount64);}
        });
    }
    private void Disconnect()
    {
        planning?.Dispose();
        Subscribe(false);
        if (client != null) client.TerritoryChanged -= Zone;
        if (duty != null) duty.DutyCompleted -= Completed;
    }
    private void Fresh()
    {
        Interlocked.Exchange(ref pending, 0);
        queue = -1;report=null;cached=null;analysis=[];earlier.Clear();
        ResetReview();
        hints = offset = history = target = price = 0;
        location = label = item = winner = owner = "";
        end = wanted = false;
        removed = dropMap = null;
        ClearDrop();
        ResetForm();
    }
    private void Tick(Journal book)
    {
        hints += Interlocked.Exchange(ref pending, 0);
        var area = client?.TerritoryType ?? 0;
        InvalidateCheck(area);
        if (book.ObserveDungeons)
        {
            ChangeArea(book, area);
            SampleBags();
        }
        else location = Territory(area);
    }
    public void ExtraDraw() { }
    public bool Command(string args)
    {
        report=null;
        if(args.Trim().Equals("analytics",StringComparison.OrdinalIgnoreCase) && Book!=null){settings.Page=0;OpenStats(Book.Current);}
        if (args.Equals("map", StringComparison.OrdinalIgnoreCase)) { ResetForm(); settings.Page = 1; }
        if (args.Equals("review", StringComparison.OrdinalIgnoreCase)) settings.Page = 5;
        return false;
    }
    // Keep estimates out of proceeds. Hub receives quantities, never item labels or recipients.
    internal static string Describe(Journal j)
    {
        var session = j.Current;
        long loot = 0;
        int portals = 0;
        foreach (var chest in session.Maps)
        {
            if (chest.HasPortal) portals++;
            foreach (var drop in chest.Drops) loot += Math.Max(0, drop.Quantity);
        }
        return $"Maps {session.Maps.Count} · Portals {portals} · Clears {session.Clears} · Loot {loot}\n" +
               $"{session.Pot:N0} pooled · {session.Personal:N0} personal gil";
    }
    private void ResetForm()
    {
        mapCheck=null;
        editing = null;
        preparing = null;
        packed = [];
        purchase=sales=-1;progression=0;
        stage = personal = pool = clear = result = 0;
        route = dungeon = "";
    }
    private void Load(Chest m)
    {
        ResetForm();
        editing = m;
        label = m.Map;
        owner = m.Owner;
        result = (int)m.Result;
        stage = m.Stage;
        clear = m.Clear ? 1 : m.Ended?2:0;
        purchase=m.MapPrice??-1; sales=m.Sold??-1; progression=(int)m.Progression;
        personal = m.PersonalGil;
        pool = m.Pool;
        dungeon = m.Dungeon;
        route = m.Route;
        settings.Page = 1;
    }
    private void Page(int page, ObsidianCanvas c, Journal book)
    {
        if (report!=null && (page==0 && report==book.Current || page==4 && report!=book.Current)) {Analytics(c,report);return;}
        report=null;
        if (page != 0) end = false;
        if (page != 5) discard = false;
        var s = book.Current;
        switch (page)
        {
            case 1: Form(c, s); return;
            case 2: Loot(c, s); return;
            case 3: Split(c, s); return;
            case 4: History(c, book); return;
            case 5: Review(c, book); return;
        }
        Heading(c, "Treasure night", book.Observations.Count > 0
            ? $"Observations  ·  {book.Observations.Count} {(book.Observations.Count == 1 ? "visit" : "visits")} awaiting review"
            : location.Length > 0 ? $"In {location}  ·  Confirm the outcome in Log a map."
            : queue >= 0 ? $"Last Hub queue count · {queue} maps. Confirm opened chests separately."
            : hints > 0 ? $"{hints} Hub queue additions since login  ·  Only confirmed chests count." :
            "Confirm opened chests here. Hub keeps the flag queue.", 190);
        if (c.Button("map", "Log a map", c.Width - 182, 7, 180, 48, ObsidianIcon.Plus, Mint)) { ResetForm(); settings.Page = 1; }
        Metric(c, 108, 0, "Maps opened", s.Maps.Count.ToString());
        Metric(c, 108, 1, "Random portal rate", s.Rate);
        Metric(c, 108, 2, "Final clears", s.Clears.ToString(), Gold);
        var card = Card(c, 230, 168, "Portal outcomes", ObsidianIcon.Target);
        Line(card, 90, "Random portals", $"{s.Opened} of {s.Counted} eligible");
        Line(card, 132, "Guaranteed portals", $"{s.Guaranteed} recorded", Silver);
        const int pageSize = 4;
        var recent = s.Maps.AsEnumerable().Reverse().Skip(offset).Take(pageSize).ToArray();
        var h = 81 + Math.Max(1, recent.Length) * 74;
        card = Card(c, 414, h, "Map log", ObsidianIcon.Map);
        if (recent.Length == 0) card.Text("Your first confirmed map will appear here.", 20, 105, 21, c.Width - 40, Silver);
        int i = 0;
        foreach (var m in recent)
        {
            float y = 72 + i * 74;
            card.Text($"{m.Map}   ·   {m.Owner}", 20, y + 14, 22, c.Width - 258, Ink, true);
            var detail = m.HasPortal ? $"{m.Dungeon}  ·  {(m.Clear ? "Clear" : m.Stage > 0 ? $"Stage {m.Stage}" : "Portal")}" : Results[(int)m.Result];
            card.Text(detail, 20, y + 46, 18, c.Width - 255, m.HasPortal ? Mint : Silver);
            if (card.Button($"loot{i}", "Loot", c.Width - 227, y + 9, 97, 41)) { target = s.Maps.IndexOf(m); settings.Page = 2; }
            if (card.Button($"edit{i}", "Edit", c.Width - 117, y + 9, 97, 41)) Load(m);
            i++;
        }
        float bottom = 430 + h;
        Pager(c, bottom, ref offset, s.Maps.Count, pageSize);
        if (s.Maps.Count > pageSize) bottom += 57;
        if (removed != null && c.Button("restore", "Restore last", 0, bottom, 180, 44))
        {
            s.Maps.Add(removed); removed = null; offset = 0; ResetForm(); Changed("Map restored.");
        }
        else if (removed == null && s.Maps.Count > 0 && c.Button("undo", "Undo map", 0, bottom, 172, 44))
        {
            removed = s.Maps[^1]; s.Maps.RemoveAt(s.Maps.Count - 1); diagnostics?.Emit(SignalKind.MapRemoved); offset = 0; ResetForm(); end = false; Changed("Last map removed. Restore it before logging another.");
        }
        if (s.Maps.Count > 0 && c.Button("close", end ? "Confirm end" : "End session", c.Width - 192, bottom, 190, 44, color: end ? Gold : Ink))
        {
            if (end) { book.Close(Clock()); diagnostics?.Emit(SignalKind.ActivityCompleted); Fresh(); settings.Page = 4; Changed("Session saved to history."); }
            else end = true;
        }
        if (book.Observations.Count > 0)
        {
            if (c.Button("review", "Review visits", 0, bottom + 56, 200, 44, ObsidianIcon.List, Mint)) settings.Page = 5;
        }
        if (s.Maps.Count == 0 && book.Archive.Count > 0 && c.Button("reopen", "Reopen last", c.Width - 192, bottom, 190, 44))
        { book.Reopen(); Fresh(); Changed("Session reopened."); }
        bottom+=book.Observations.Count>0?110:54;
        if(c.Button("analysis","Map analysis",0,bottom,c.Width,46,ObsidianIcon.Clock,Mint)) OpenStats(s);
        End(c,bottom+62);
    }
    private void Form(ObsidianCanvas c, Session s)
    {
        Heading(c, editing == null ? "Log a map" : "Edit map",
            preparing != null ? $"Review dungeon, gil, outcome and {packed.Count} selected gains before saving."
            : "Use an alias for the owner. Each entry represents one opened chest.", 220);
        if (c.Button("hub", "Read Hub map", c.Width - 214, 8, 212, 44, ObsidianIcon.Map, Mint)) ReadHub();
        var checkedMap=mapCheck;
        if(checkedMap!=null)
        {
            bool fresh=checkedMap.Fresh(Environment.TickCount64,client?.TerritoryType??0,queue);
            c.Text(fresh?checkedMap.Guidance:"Map check expired. Read Hub map again.",5,119,18,c.Width-10,Silver);
        }
        int shift=checkedMap==null?0:42;
        bool wasPortal = result is 2 or 3 or 5;
        var box = Card(c, 108+shift, wasPortal ? 671 : 436, "Chest details", ObsidianIcon.Map);
        Field(box, 75, "Map type", () => ImGui.InputText("##map", ref label, 65));
        Field(box, 123, "Owner alias", () => ImGui.InputText("##owner", ref owner, 33));
        Field(box, 171, "Portal result", () => ImGui.Combo("##portal", ref result, Results, Results.Length));
        Field(box, 219, "Personal gil", () => ImGui.InputInt("##mine", ref personal, 0, 0));
        Field(box, 267, "Pooled gil", () => ImGui.InputInt("##pool", ref pool, 0, 0));
        Field(box,315,"Map cost · −1 unknown",()=>ImGui.InputInt("##purchase",ref purchase,0,0));
        Field(box,363,"Extra sales · −1 unknown",()=>ImGui.InputInt("##sales",ref sales,0,0));
        if (wasPortal)
        {
            Field(box, 411, "Dungeon", () => ImGui.InputText("##dungeon", ref dungeon, 65));
            Field(box, 459, "Floor or round", () => ImGui.InputInt("##stage", ref stage, 1, 1));
            Field(box, 507, "Doors / spins", () => ImGui.InputText("##route", ref route, 65));
            Field(box, 555, "Outcome", () => ImGui.Combo("##clear", ref clear, Final, 3));
            Field(box,603,"Progression",()=>ImGui.Combo("##progression",ref progression,Methods,Methods.Length));
        }
        float y = 122 + shift + box.Height;
        if (wasPortal && location.Length > 0)
        {
            if (c.Button("here", "Use current dungeon", 0, y, Math.Min(320, c.Width), 43, color: Mint)) dungeon = location;
            y += 55;
        }
        c.Text("Extra sales are realized gil outside both totals. Enter 0 when none.",4,y+18,18,c.Width-8,Silver);y+=50;
        if (c.Button("submit", editing == null ? "Save map" : "Apply edits", 0, y, 190, 47, ObsidianIcon.BagCheck, Mint))
            SaveMap(s);
        if (c.Button("cancel", "Cancel", 210, y, 116, 47)) { ResetForm(); settings.Page = 0; }
        c.Text("Keep shared proceeds separate from gil paid to you directly.", 3, y + 84, 19, c.Width - 6, Silver);
        End(c, y + 109);
    }

    internal void SaveMap(Session s)
    {
        if (Book == null || Book.Current != s || (editing != null && !s.Maps.Contains(editing))) return;
        if (purchase< -1 || sales< -1) Tell("Costs and sales use −1 for unknown or nonnegative gil.");
        else if (preparing != null && (!Book.Observations.Contains(preparing) || result is not (2 or 3 or 5)))
            Tell("Review a saved dungeon visit and choose a portal outcome.");
        else if ((editing?.Drops.Count ?? 0) + packed.Count > 128) Tell("Select fewer gains. A map can hold 128 entries.");
        else if (string.IsNullOrWhiteSpace(label) || personal < 0 || pool < 0 || ((result is 2 or 3 or 5) && stage is < 0 or > 99))
            Tell("Enter a map type, nonnegative gil and a stage from 0 to 99.");
        else
        {
            var m = editing ?? new Chest { At = preparing?.Entered ?? Clock() };
            m.Map = Clean(label); m.Owner = string.IsNullOrWhiteSpace(owner) ? "Unknown" : Clean(owner, 32);
            m.MapPrice=purchase<0?null:purchase; m.Sold=sales<0?null:sales;
            m.PersonalGil = personal; m.Pool = pool; m.Result = (Portal)result;
            m.Stage = m.HasPortal ? stage : 0; m.Clear = m.HasPortal && clear == 1;
            m.Progression=m.HasPortal?(Progression)progression:Progression.Unknown; m.Ended=m.HasPortal && clear==2;
            m.Dungeon = m.HasPortal ? (string.IsNullOrWhiteSpace(dungeon) ? "Unknown dungeon" : Clean(dungeon)) : "";
            m.Route = m.HasPortal ? Clean(route) : "";
            if (editing == null) { s.Maps.Add(m); diagnostics?.Emit(SignalKind.MapAdded); }
            else diagnostics?.Emit(SignalKind.StateChanged);
            if (preparing != null)
            {
                m.Drops.AddRange(packed);
                Book.Observations.Remove(preparing);
                ResetReview();
            }
            removed = null; target = s.Maps.IndexOf(m); offset = 0; ResetForm(); owner = ""; settings.Page = 0;
            Changed("Map saved. Use Loot to add items.");
        }
    }

    private Chest? dropMap;
    private int editIndex = -1;
    private bool rare;
    private void ClearDrop()
    {
        editIndex = -1;
        price = 0;
        quantity = 1;
        wanted = rare = false;
        item = winner = "";
    }
    private void Loot(ObsidianCanvas c, Session s)
    {
        Heading(c, "Loot ledger", "Prices are optional estimates. Only pooled gil enters the split.");
        if (s.Maps.Count == 0) { c.Text("Log a chest before adding loot.", 5, 145, 23, c.Width - 10, Mint); End(c, 190); return; }
        target = Math.Clamp(target, 0, s.Maps.Count - 1);
        var box = Card(c, 108, 476, "Drops and recipients", ObsidianIcon.Bag);
        Field(box, 75, "Map", () =>
        {
            var options = s.Maps.Select((m, i) => $"{i + 1}. {m.Map} · {m.Owner}").ToArray();
            ImGui.Combo("##map", ref target, options, options.Length);
        });
        var m = s.Maps[target];
        if (dropMap != m || editIndex >= m.Drops.Count) { ClearDrop(); dropMap = m; }
        Field(box, 123, "Item", () => ImGui.InputText("##item", ref item, 65));
        Field(box, 171, "Winner alias", () => ImGui.InputText("##winner", ref winner, 33));
        Field(box, 219, "Quantity", () => ImGui.InputInt("##qty", ref quantity, 1, 10));
        Field(box, 267, "Est. per item", () => ImGui.InputInt("##value", ref price, 0, 0));
        Field(box, 315, "Missing collectible", () => ImGui.Checkbox("##missing", ref wanted));
        Field(box, 363, "Rare drop", () => ImGui.Checkbox("##rare", ref rare));
        if (box.Button("save", editIndex < 0 ? "Add drop" : "Save drop", 18, 414, 175, 44, ObsidianIcon.Plus, Mint))
        {
            if (string.IsNullOrWhiteSpace(item) || quantity is < 1 or > 9999 || price < 0 || (editIndex < 0 && m.Drops.Count >= 128))
                Tell("Check item, quantity (1–9,999) and value. Each map can hold 128 entries.");
            else
            {
                var entry = new Drop(Clean(item), string.IsNullOrWhiteSpace(winner) ? "Unknown" : Clean(winner, 32),
                    quantity, price, wanted, editIndex < 0 ? Clock() : m.Drops[editIndex].At, rare);
                if (editIndex < 0) m.Drops.Add(entry);
                else m.Drops[editIndex] = entry;
                ClearDrop();
                diagnostics?.Emit(SignalKind.StateChanged);
                Changed("Drop saved.");
            }
        }
        if (editIndex >= 0)
        {
            if (box.Button("cancelDrop", "Cancel", 210, 414, 132, 44)) ClearDrop();
            else if (box.Button("removeDrop", "Remove", 357, 414, 132, 44, color: Gold))
            {
                m.Drops.RemoveAt(editIndex);
                ClearDrop();
                Changed("Drop removed.");
            }
        }
        else if (m.Drops.Count > 0 && box.Button("undo", "Undo last", 210, 414, 146, 44))
        { m.Drops.RemoveAt(m.Drops.Count - 1); Changed(); }
        float y = 620;
        for (int i = m.Drops.Count - 1; i >= 0; i--)
        {
            var d = m.Drops[i];
            Line(c.At(0, 0, c.Width - 134, c.Height), y, $"{d.Quantity} × {d.Item}",
                d.Winner, d.Wanted || d.Rare ? Gold : Mint);
            var flags = (d.Rare ? " · Rare" : "") + (d.Wanted ? " · Missing" : "");
            c.Text($"{d.At.LocalDateTime:MMM d HH:mm}   ·   {(d.UnitEstimate > 0 ? $"{d.UnitEstimate:N0} gil each, estimated" : "No estimate")}{flags}",
                20, y + 32, 17, c.Width - 163, Silver);
            if (c.Button($"editDrop{i}", "Edit", c.Width - 124, y - 6, 113, 42))
            {
                editIndex = i;
                (item, winner, quantity, price, wanted, rare) = (d.Item, d.Winner, d.Quantity, d.UnitEstimate, d.Wanted, d.Rare);
            }
            y += 78;
        }
        End(c, y + 8);
    }
    private void Split(ObsidianCanvas c, Session s)
    {
        Heading(c, "Party split", "Only realized pooled proceeds are shared. No gil is transferred.");
        Metric(c, 108, 0, "Pooled gil", $"{s.Pot:N0}");
        Metric(c, 108, 1, "Personal gil", $"{s.Personal:N0}", Ink);
        Metric(c, 108, 2, "Loot estimate", $"{s.Estimates:N0}", Gold);
        var box = Card(c, 230, 234, "Equal shares", ObsidianIcon.Layers);
        int players = s.Players;
        Field(box, 76, "Participants", () => { if (ImGui.SliderInt("##size", ref players, 1, 8)) { s.Players = Math.Clamp(players, 1, 8); Changed(); } });
        Line(box, 151, "Each player", $"{s.Share:N0} gil");
        Line(box, 197, "Unallocated", $"{s.Remainder:N0} gil", Silver);
        if (c.Button("copy", "Copy anonymous recap", 0, 484, 316, 46, ObsidianIcon.List, Mint)) { ImGui.SetClipboardText(s.Recap()); Tell("Recap copied. Nothing was sent."); }
        var groups = s.Maps.GroupBy(m => m.Owner, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ToArray();
        float y = 580;
        Line(c,y,"Unpaid shares",$"{MapStats.Due(s):N0} gil"); y+=45;
        for (var slot=1;slot<=Math.Clamp(s.Players,1,8);slot++)
        {
            var paid=s.Paid.GetValueOrDefault(slot);
            if(c.Button($"paid{slot}",$"Player {slot} · paid {paid:N0} · "+(paid>=s.Share?"Clear paid":"Mark paid"),4,y,c.Width-8,42))
            {
                if (paid>=s.Share) s.Paid.Remove(slot); else s.Paid[slot]=s.Share;
                Changed();
            }
            y+=51;
        }
        y+=25;
        foreach (var g in groups) { Line(c, y, g.Key, $"{g.Count()} maps · {g.Sum(m => (long)m.Pool):N0} pooled"); y += 44; }
        End(c, y + 6);
    }
    private void History(ObsidianCanvas c, Journal j)
    {
        Heading(c, "Map history", "Completed sessions and lifetime results. Reopen the latest from an empty session.");
        var all = j.Archive.Append(j.Current).SelectMany(x => x.Maps).ToArray();
        Metric(c, 108, 0, "Maps", all.Length.ToString());
        Metric(c, 108, 1, "Portals", all.Count(m => m.HasPortal).ToString());
        Metric(c, 108, 2, "Final clears", all.Count(m => m.HasPortal && m.Clear).ToString(), Gold);
        float y = 260;
        foreach (var s in j.Archive.AsEnumerable().Reverse().Skip(history).Take(5))
        {
            c.Text($"{s.Closed?.LocalDateTime:MMM d yyyy HH:mm}   ·   {s.Maps.Count} maps  ·  {s.Clears} clears", 4, y, 21, c.Width - 152);
            if (c.Button($"copy{y}", "Copy", c.Width - 130, y - 19, 126, 39)) { ImGui.SetClipboardText(s.Recap()); Tell("Anonymous recap copied."); }
            var totals=MapStats.Read(s.Maps,s.Closed);
            c.Text($"Net {totals.Proceeds} · {totals.Average} gil/map · random {totals.RandomRate}",4,y+40,18,c.Width-167,Silver);
            if(c.Button($"stats{y}","Details",c.Width-130,y+28,126,39)) OpenStats(s);
            y+=100;
        }
        Pager(c, y, ref history, j.Archive.Count, 5); if (j.Archive.Count > 5) y += 56;
        c.Text("By map", 4, y + 19, 25, c.Width - 10, Ink, true); y += 70;
        foreach (var g in all.GroupBy(x => x.Map, StringComparer.OrdinalIgnoreCase))
        {
            var a=MapStats.Read(g);
            Line(c,y,g.Key,$"{a.Count} maps · {a.RandomRate}");y+=42;
            Line(c,y,$"Guaranteed {a.Guaranteed}",$"{a.Average} gil/map · net {a.Proceeds}",Silver);y+=48;
        }
        c.Text("By dungeon", 4, y + 20, 25, c.Width - 10, Ink, true); y += 70;
        foreach (var g in all.Where(x => x.HasPortal).GroupBy(x => x.Dungeon, StringComparer.OrdinalIgnoreCase))
        { Line(c, y, g.Key, $"{g.Count(x => x.Clear)} clears · best {g.Max(x => x.Stage)}"); y += 44; }
        End(c, y + 14);
    }
}
