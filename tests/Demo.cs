namespace SentinelSpoils;

internal static class Demo
{
    public static Feature Create(Settings settings)
    {
        var time = new DateTimeOffset(2026, 12, 18, 20, 0, 0, TimeSpan.Zero);
        var f = new Feature(settings, () => { }) { Clock = () => time };
        f.SelectCharacter(1);
        var j = f.Book!;
        for (var i = 0; i < 8; ++i)
        {
            var m = new Chest
            {
                At = time.AddMinutes(i * 8 - 64),
                Owner = $"Player {i % 4 + 1}",
                Map = "Timeworn",
                PersonalGil = 3450,
                Pool = i * 2000,
                Result = i == 1 ? Portal.Guaranteed : i % 2 == 1 ? Portal.No : Portal.Open
            };
            if (m.HasPortal) { m.Stage = i == 6 ? 5 : 3; m.Dungeon = "The Shifting Gymnasion Agonon"; m.Clear = i == 6; }
            j.Current.Maps.Add(m);
        }
        j.Current.Players = 4;
        j.Current.Maps[0].Drops.Add(new("Minion", "Player 1", 1, 35000, true, time));
        j.Observations.Add(new DungeonVisit
        {
            Entered = time.AddMinutes(-8),
            Territory = 1123,
            Gil = 8600,
            ObservedGil = true,
            CompletionSignal = true,
            Gains = [new BagGain(122, false, 2, time), new BagGain(192, true, 1, time)]
        });
        return f;
    }
}
