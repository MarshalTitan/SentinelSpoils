using SentinelSpoils;
using Newtonsoft.Json;

void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException(label);
    Console.WriteLine("PASS " + label);
}
{
    var prefsToTest=new Settings{Theme=4,Opacity=.75f};
    prefsToTest.Design.TextScale=1.12f;
    prefsToTest.Design.ReducedMotion=true;
    var portable=DisplayBackup.Capture(prefsToTest);
    prefsToTest.Theme=1; prefsToTest.Design.TextScale=1;
    Check(DisplayBackup.Restore(prefsToTest,portable,false) && prefsToTest.Theme==1 &&
        DisplayBackup.Restore(prefsToTest,portable,true) && prefsToTest.Theme==4 &&
        prefsToTest.Design.TextScale==1.12f && prefsToTest.Design.ReducedMotion,"Safe preview and display restore");
    Check(!DisplayBackup.Restore(prefsToTest,portable.Replace("0.75","2.6"),true) &&
        !DisplayBackup.Restore(prefsToTest,portable.Replace("Opacity","Webhook"),true) &&
        !DisplayBackup.Restore(prefsToTest,"{}",true) && !portable.Contains("Profiles") &&
        !portable.Contains("Characters") && prefsToTest.Opacity==.75f,"No personal data, partial or unsafe input");
}
var t = new DateTimeOffset(2026, 12, 18, 20, 0, 0, TimeSpan.Zero);
var study=new Session {Players=2,Maps=[
    new Chest { At=t, MapPrice=50, Sold=20, PersonalGil=100, Pool=500, Stage=4, Clear=true, Result=Portal.Guaranteed },
    new Chest { At=t, MapPrice=40, Stage=2, Ended=true, Result=Portal.Open },
    new Chest { At=t, MapPrice=0, Stage=2, Result=Portal.Entered },
    new Chest { At=t, MapPrice=70, Result=Portal.No }]};
var measured=MapStats.Read(study.Maps,t.AddHours(2));
Check(measured is {Net:460,Random:2,Opens:1,Guaranteed:1,Clears:1,Concluded:2,PerHour:50},"Map net and eligible portal denominator");
Check(MapStats.Advance(study.Maps,2)==(1,2),"Pending floors excluded");
{
    var pastMaps=new Session {Closed=t.AddDays(-1),Maps=[new(){Map="Example",Pool=250,MapPrice=50},
        new(){Map="example ",Pool=0,MapPrice=100,Result=Portal.Guaranteed}]};
    var prior=MapStats.Earlier(new Journal {Archive=[pastMaps,study,new Session{Closed=t.AddDays(1),Maps=[new(){Map="Example"}]}]},study);
    Check(prior["EXAMPLE"] is {Random:0,Guaranteed:1,NetPerMap:50,Count:2},"Case-insensitive earlier maps only, no guaranteed probability");
}
study.Maps[0].MapPrice=null;
Check(MapStats.Read(study.Maps).Net==null,"Missing costs prevent a net claim");
study.Paid[1]=250;
Check(MapStats.Due(study)==250,"Outstanding shares");
study.Maps[0].Pool=600;
Check(MapStats.Due(study)==350,"Updated pool preserves earlier payments");
var options = new Settings();
Check(options.Theme == SentinelCore.UI.Obsidian.Theme, "Obsidian default");
Check(options.Open(11) != options.Open(22) && options.Open(11) == options.Open(11), "Character isolation");
var settings = new Settings();
using var fixture = Demo.Create(settings);
var book = fixture.Book!;
var data = JsonConvert.SerializeObject(settings);
var again = JsonConvert.DeserializeObject<Settings>(data)!;
Check(JsonConvert.SerializeObject(again.Open(1)) == JsonConvert.SerializeObject(book), "Per-character JSON roundtrip");
var mapCheck=new MapCheck(1000,128,2,27,true,false,false);
Check(mapCheck.Fresh(15999,128,2) && !mapCheck.Fresh(16000,128,2) && !mapCheck.Fresh(999,128,2) &&
    !mapCheck.Fresh(1200,128,1) && !mapCheck.Fresh(1200,129,2),"Map check expires on time, queue or zone mismatch");
Check(mapCheck.Guidance.Contains("Open My Map") && (mapCheck with {Rank=0}).Guidance.Contains("Next Map") &&
    (mapCheck with {Rank=0,Count=0}).Guidance.Contains("decipher"),"Distinguish held, queued and missing map");
Check((mapCheck with {Key=false}).Guidance.Contains("no longer") && (mapCheck with {Key=null}).Guidance.Contains("unverified"),
    "Never imply a missing or unverified key is ready");
Check((mapCheck with {Busy=true}).Guidance.Contains("activity") && (mapCheck with {Busy=true,Restricted=true}).Guidance.Contains("restricted"),
    "Respect game restrictions and active ownership");
fixture.mapCheck=mapCheck;
Check(JsonConvert.SerializeObject(settings)==data,"Readiness never writes to the journal");
fixture.SelectCharacter(0);
Check(fixture.mapCheck==null,"Logout clears the one-shot map check");
Check(fixture.Book == null && fixture.Summary() == "Waiting for character", "Logout clears live state");
fixture.SelectCharacter(1);
Check(fixture.Book == book, "Login restores data");

var s = book.Current;
Check(s.Counted == 7 && s.Guaranteed == 1 && s.Opened == 4 && s.Rate.StartsWith("57"), "Guaranteed portals excluded from random rolls");
s.Maps.Add(new Chest { Result = Portal.Unknown, Owner = "@everyone", Map = "PRIVATE", Pool = 3 });
s.Maps.Add(new Chest { Result = Portal.Ineligible, Pool = 0, Clear = true });
Check(s.Counted == 7 && s.Clears == 1, "Unknown and ineligible maps excluded");
Check(s.Pot == 56003 && s.Personal == 27600 && s.Estimates == 35000 && s.Share == 14000 && s.Remainder == 3, "Pooled, personal and estimates kept separate");
var summary = Feature.Describe(book);
Check(summary.StartsWith("Maps 10 · Portals 5 · Clears 1 · Loot 1") && summary.Length <= 160 &&
    summary.Split('\n').Length == 2 && summary.Contains($"{s.Pot:N0} pooled") &&
    summary.Contains($"{s.Personal:N0} personal") && !summary.Contains("PRIVATE") &&
    !summary.Contains("Player") && !summary.Contains("Minion"), "Private Hub totals omit names, labels and loot estimates");
Check(!s.Recap().Contains("PRIVATE") && !s.Recap().Contains('@') && !s.Recap().Contains("Player"), "Anonymous recap");
Check(book.Close(t) && !book.Close(t) && book.Archive.Count == 1 && book.Current.Players == 4, "No empty sessions");
Check(book.Reopen() && !book.Reopen() && book.Current.Maps.Count == 10, "Session recovery");
Check(Feature.Territory(725).Contains("Hidden") && Feature.Territory(1) == "", "Dungeon hint with unknown fallback");
Check(new Session().Rate == "No rolls", "No divide by zero");

Check(Feature.TryReadHub("2|27", out var queue, out var rank) && queue == 2 && rank == 27, "Hub queue and rank");
Check(Feature.TryReadHub("0|0", out _, out _) && !Feature.TryReadHub(null, out _, out _)
    && !Feature.TryReadHub("-1|20", out _, out _) && !Feature.TryReadHub("5|6|7", out _, out _)
    && !Feature.TryReadHub("3|100000", out _, out _) && !Feature.TryReadHub("201|1", out _, out _),
    "Unknown and malformed queue values rejected without a guess");

using var reviewer = new Feature(new Settings(), () => { });
reviewer.SelectCharacter(9);
var reviewBook = reviewer.Book!;
var observe = new DungeonObserver();
Check(!observe.Enter(reviewBook, 128, t) && !observe.Completed(128), "Unrelated territory ignored");
Check(observe.Enter(reviewBook, 558, t) && !observe.Enter(reviewBook, 558, t), "One draft per visit");
var visit = observe.Active!;
Check(!observe.Completed(725) && observe.Completed(558) && !observe.Completed(558), "Matching completion signal only once");
Check(!observe.Observe(new() { [(12, false)] = 3 }, 1200, t), "Starting stock excluded");
observe.Observe(new() { [(12, false)] = 3 }, 1200, t);
Check(visit.Gil == 0 && visit.Gains.Count == 0, "Moves and stable inventory produce no gains");
observe.Observe(new() { [(12, false)] = 5, [(12, true)] = 1 }, 9900, t);
observe.Observe(new() { [(12, false)] = 6, [(12, true)] = 1 }, 8000, t);
Check(visit.Gil == 8700 && visit.Gains.Count == 2 && visit.Gains[0].Quantity == 3 && visit.Gains[1].HighQuality,
    "Only positive gains and HQ/NQ tracked independently");
observe.Missing();
observe.Observe(new() { [(12, false)] = 100 }, 99000, t);
Check(visit.Gil == 8700 && visit.Gains.Count == 2 && visit.Incomplete, "Incomplete inventory resets the baseline");
Check(!observe.Enter(reviewBook, 128, t) && observe.Active == null && !observe.Completed(558), "Exit detaches observation");
var session = reviewBook.Current;
Check(session.Maps.Count == 0 && session.Pot == 0 && session.Personal == 0 && session.Clears == 0,
    "Visits and duty signals do not silently create confirmed results");
session.Maps.Add(new Chest { Map = "Local map", Result = Portal.Unknown, Owner = "@alias", Pool = 150, PersonalGil = 20 });
var chest = session.Maps[0];
reviewer.Prepare(visit, chest, true, [1]);
Check(chest.PersonalGil == 20 && chest.Drops.Count == 0 && reviewBook.Observations.Count == 1, "Draft is non-destructive");
reviewer.SaveMap(session);
Check(reviewBook.Observations.Count == 0 && session.Maps.Count == 1 && session.Personal == 8720 && session.Pot == 150
    && chest.Drops.Count == 1 && chest.Drops[0].Quantity == 1 && chest.Drops[0].Winner == "Self",
    "Only selected gains applied once and personal gil stays separate");
Check(chest.HasPortal && !chest.Clear && chest.Stage == 1 && session.Counted == 0 && !session.Recap().Contains("@alias"),
    "Observed visit has an unknown roll until classified and no automatic final credit");
reviewer.Prepare(visit, chest, true, [1]);
reviewer.SaveMap(session);
Check(chest.Drops.Count == 1 && session.Personal == 8720, "Consumed visit cannot be applied again");
for (int i = 0; i < DungeonObserver.Capacity + 10; i++)
{
    observe.Enter(reviewBook, 128, t);
    observe.Enter(reviewBook, 712, t.AddMinutes(i));
}
Check(reviewBook.Observations.Count == DungeonObserver.Capacity && reviewBook.Observations[0].Entered == t.AddMinutes(10),
    "Draft retention is bounded independently of the ledger");
var kept = JsonConvert.DeserializeObject<Journal>(JsonConvert.SerializeObject(reviewBook))!;
Check(kept.Current.Maps[0].Result == Portal.Entered && kept.Observations.Count == DungeonObserver.Capacity,
    "Observation state and new portal classification persist");
reviewer.SelectCharacter(10);
Check(reviewer.Book!.Observations.Count == 0 && reviewer.Book.Current.Maps.Count == 0, "No cross-character visit leak");

if (!args.Contains("--logic-only")) SurfaceTests.Run();
