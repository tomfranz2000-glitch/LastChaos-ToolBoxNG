using LastChaos_ToolBoxNG.DimensionGate;
using MySqlConnector;

internal static partial class Program
{
    static partial void CheckEntrance(MySqlConnection db, string connectionString)
    {
        var repo = new GateEntranceRepository(connectionString);
        var start = repo.Load();
        Check(start.Position == new GateEntryPosition(0, 256, 256, 256, 256), "corrected default entrance loads in world coordinates");
        Check(repo.Save(start, start.Position) == start, "unmodified entrance round-trips exactly");
        Exec(db, """
            UPDATE t_zonedata SET a_poscount=2,a_posylayer='0  0',a_posleft='256.00  92',
            a_postop='256  15',a_posright='256  101',a_posbottom='256  19' WHERE a_zone_index=11
            """);
        var two = repo.Load();
        var edited = two.Position with { Left = 255.5m, Bottom = 257 };
        var after = repo.Save(two, edited);
        Check(after.Position.X == 255.75m && after.Position.Z == 256.5m && repo.Load() == after,
            "saved arrival rectangle uses the server tick midpoint");
        Check(after.LeftText == "255.5  92" && after.RightText == "256  101" && after.LayerText == "0  0",
            "entrance updates preserve the other positions and original whitespace");
        void MustReject(Action save, string description)
        {
            try { save(); }
            catch (InvalidOperationException) { Check(true, description); return; }
            throw new Exception("Unexpectedly accepted " + description);
        }
        MustReject(() => repo.Save(two, two.Position), "stale entrance saves rejected");
        MustReject(() => repo.Save(after, edited with { Layer = 1 }), "invalid entrance layer rejected");
        MustReject(() => repo.Save(after, edited with { Left = 300 }), "reversed rectangle rejected");
        MustReject(() => repo.Save(after, edited with { Right = start.Width }), "out-of-bounds entrance rejected");
        MustReject(() => repo.Save(after, edited with { Left = 250.25m }), "unrepresentable coordinate change rejected");
        Check(repo.Load() == after && Value(db, "SELECT a_posleft FROM t_zonedata WHERE a_zone_index=12") == "7",
            "failed saves and unrelated zones preserve stored values");
        // Two layers exercise both map formats, including row-major orientation
        // and walkable-plus-unwalkable flags where the high bit takes precedence.
        var temp = Directory.CreateTempSubdirectory("toolbox-gate-terrain-");
        try
        {
            var maps = Directory.CreateDirectory(Path.Combine(temp.FullName, ".local/runtime/ServerRelease-x64-Release/Gameserver/data"));
            File.WriteAllBytes(Path.Combine(maps.FullName, "a.sat"), [0, 1, 0, 3, 0, 0]);
            File.WriteAllBytes(Path.Combine(maps.FullName, "b.sat"), [0, 0, 1, 128, 1, 0, 0, 0, 0, 0, 0, 0]);
            var terrain = GateTerrain.Open(temp.FullName, 3, 2, 2, "data/a.sat data/b.sat");
            terrain.CheckSpawn(0, 1.99m, 0.3m);
            terrain.CheckEntrance(0, 0, 1);
            terrain.CheckSpawn(2, 2, 0);
            Check(terrain.Status.StartsWith("Server terrain available"), "both 8-bit and 16-bit terrain are usable");
            MustReject(() => terrain.CheckSpawn(0, 0, 1), "monsters cannot spawn on a walkable peace tile");
            MustReject(() => terrain.CheckEntrance(2, 1, 0), "unwalkable high bit blocks player arrival");
            MustReject(() => terrain.CheckSpawn(0, 2, 1), "empty tile blocks monster spawn");
        }
        finally { temp.Delete(true); }
        CheckEntranceForm(connectionString, repo);
    }

    private static void CheckEntranceForm(string connection, GateEntranceRepository repo)
    {
        var type = typeof(LastChaos_ToolBoxNG.DimensionGateEditor).Assembly.GetType("LastChaos_ToolBoxNG.DimensionGateEntrancePage", true)!;
        using var page = (UserControl)Activator.CreateInstance(type, System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic, null, [connection, null], null)!;
        using var form = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new(-3000,-3000) };
        form.Controls.Add(page);
        form.Show();
        var left = (TextBox)page.Controls.Find("EntranceLeft", true).Single();
        var save = (Button)page.Controls.Find("SaveEntrance", true).Single();
        void WaitFor(Func<bool> ready)
        {
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            while (!ready() && timeout.Elapsed < TimeSpan.FromSeconds(8)) { Application.DoEvents(); Thread.Sleep(10); }
            if (!ready()) throw new TimeoutException("Gate entrance form did not finish its database operation.");
        }
        WaitFor(() => left.TextLength > 0 && left.Enabled);
        left.Text = "200.25";
        Check(!save.Enabled, "entrance tab rejects a draft the server cannot represent");
        left.Text = "250";
        Check(save.Enabled, "entrance tab enables Save for valid changes");
        save.PerformClick();
        WaitFor(() => left.Enabled && !save.Enabled);
        Check(repo.Load().Position.Left == 250, "entrance tab saves to the fixture through its own button");
    }
}
