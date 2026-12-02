using LastChaos_ToolBoxNG.DimensionGate;
using MySqlConnector;

internal static partial class Program
{
    const string SettingsTable = "t_dimension_gate_settings";
    const string TierTable = "t_dimension_gate_tier";
    const string SpawnTable = "t_dimension_gate_spawn";
    const string RewardTable = "t_dimension_gate_milestone";

    static void ValidateCatalog(GateCatalog catalog)
    {
        var issues = catalog.Validate();
        Check(issues.Count == 0, "authored catalog is valid: " + string.Join(" / ", issues));
        Check(catalog.Tiers.Count == 20 && catalog.Rewards.Count == 10 && catalog.Spawns.Count == 6, "real seed has 20 tiers, 10 stats and six shared positions");
        Check(catalog.Monsters.Any(m => m.Id == 91001 && m.Name == "Test monster" && m.Level == 99)
            && !catalog.Monsters.Any(m => m.Id is (>= 91002 and <= 91004) or 334 or 893), "monster choices use attackable prototypes available on all channels");
        Check(catalog.TitleItems.Select(t => t.Id).Order().SequenceEqual(new[] {9350, 92001}), "title choices require enabled items with enabled matching titles");
        var attack = catalog.Rewards.Single(r => r.Kills == 100);
        var hit = catalog.Rewards.Single(r => r.Kills == 400);
        Check(attack.BonusAt(99) == 0 && attack.BonusAt(100) == 1 && attack.BonusAt(1000) == 901, "whole bonuses include the unlock kill and increase through 1,000");
        Check(hit.BonusAt(399) == 0 && hit.BonusAt(408) == 0 && hit.BonusAt(409) == 1, "fractional bonuses use native whole-stat truncation");

        void Invalid(string description, Action<GateCatalog> edit)
        {
            var candidate = catalog.Clone();
            edit(candidate);
            Check(candidate.Validate().Count > 0, description);
        }
        Invalid("reject a second tier using the same species", d => d.Tiers[1].NpcId = d.Tiers[0].NpcId);
        Invalid("reject a missing tier", d => d.Tiers.RemoveAt(0));
        Invalid("reject a non-attackable NPC reference", d => d.Tiers[0].NpcId = 91004);
        Invalid("reject a title item without a matching title", d => d.Settings.TitleItem = 92004);
        Invalid("reject a level ceiling below the minimum", d => d.Settings.MaximumLevel = d.Settings.MinimumLevel - 1);
        Invalid("reject a zero daily limit", d => d.Settings.DailyLimit = 0);
        Invalid("reject a pack larger than its group", d => d.Tiers[0].PackSize = 7);
        Invalid("reject a pack with no group", d => d.Tiers[0].SpawnGroup = 9999);
        Invalid("reject a zero wave interval", d => d.Tiers[0].IntervalSeconds = 0);
        Invalid("reject a wave interval above the database width", d => d.Tiers[0].IntervalSeconds = 256);
        Invalid("reject spawn slots with gaps", d => d.Spawns[1].Slot = 7);
        Invalid("reject two slots on the same position in one group", d => { d.Spawns[1].X = d.Spawns[0].X; d.Spawns[1].Z = d.Spawns[0].Z; });
        Invalid("reject positions outside the Gate map", d => d.Spawns[0].X = d.MapWidth);
        Invalid("reject an unaddressable layer", d => d.Spawns[0].Layer = 1);
        Invalid("reject coordinates below database precision", d => d.Spawns[0].X += 0.00001m);
        Invalid("reject a duplicated stat identity", d => d.Rewards[1].StatCode = d.Rewards[0].StatCode);
        Invalid("reject two rewards at the same kill count", d => d.Rewards[1].Kills = d.Rewards[0].Kills);
        Invalid("require the first reward at one kill", d => d.Rewards[0].Kills = 2);
        Invalid("reject a fractional rate below database precision", d => d.Rewards[1].Rate = 1.001m);
        Invalid("reject rates above the server maximum", d => d.Rewards[1].Rate = 100.01m);
        Check(catalog.Validate().Count == 0, "editing cloned rows preserved original values");
    }

    static void CheckPersistence(MySqlConnection db, GateRepository repository)
    {
        var original = repository.Load();
        Check(repository.Save(original, original.Clone()).Count == 0, "unchanged save reports no authoring tables");
        var edited = original.Clone();
        edited.Settings.MinimumLevel++;
        edited.Settings.MaximumLevel = 120;
        edited.Settings.DailyLimit++;
        edited.Settings.TitleItem = 92001;
        var tier = edited.Tiers[0];
        tier.NpcId = 91001;
        tier.IntervalSeconds = 17;
        tier.PackSize = 2;
        tier.SpawnGroup = 2;
        foreach (var point in original.Spawns.Take(2))
            edited.Spawns.Add(new GateSpawn { Group = 2, Slot = point.Slot, X = point.X, Z = point.Z, Layer = point.Layer, Heading = point.Heading });
        edited.Spawns[^1].Heading = -123.456789m;
        var reward = edited.Rewards.Single(r => r.Kills == 100);
        reward.Kills++;
        reward.Rate = 1.25m;
        // A stat swap must not violate the table's UNIQUE key mid-save.
        (edited.Rewards[0].StatCode, reward.StatCode) = (reward.StatCode, edited.Rewards[0].StatCode);
        var changed = repository.Save(original, edited);
        Check(changed.ToHashSet().SetEquals([SettingsTable, TierTable, SpawnTable, RewardTable]), "saving all balancing controls reports exactly their four content tables");
        var saved = repository.Load();
        Check(saved.ChangedTables(edited).Count == 0 && saved.Settings.TitleItem == 92001 && saved.Tiers[0].NpcId == 91001,
            "edited rules, monster choice, seconds, pack, and shared group round-trip");
        Check(saved.Spawns.Single(p => p.Group == 2 && p.Slot == 2).Heading == -123.456789m &&
            Value(db, "SELECT a_rate_hundredths FROM t_dimension_gate_milestone WHERE a_kills=101") == "125", "database preserves six heading decimals and native reward hundredths");

        var stale = saved.Clone();
        stale.Settings.MinimumLevel++;
        Exec(db, "UPDATE t_dimension_gate_tier SET a_pack_delay_seconds=18 WHERE a_tier=1");
        ExpectFailure(() => repository.Save(saved, stale), "reject a stale cross-table draft");
        var afterConflict = repository.Load();
        Check(afterConflict.Settings.MinimumLevel == saved.Settings.MinimumLevel && afterConflict.Tiers[0].IntervalSeconds == 18,
            "conflict preserves the other writer and applies none of the stale draft");

        var failing = afterConflict.Clone();
        failing.Settings.DailyLimit++;
        failing.Tiers[1].IntervalSeconds = 24;
        failing.Rewards.Single(r => r.Kills == 101).Rate = 1.27m;
        Exec(db, "ALTER TABLE t_dimension_gate_milestone ADD CONSTRAINT fixture_reject_rate CHECK(a_rate_hundredths <> 127)");
        try
        {
            var cause = ExpectFailure(() => repository.Save(afterConflict, failing), "reject injected SQL constraint during save");
            Check(cause.ToString().Contains("fixture_reject_rate", StringComparison.OrdinalIgnoreCase), "failure came from the injected database constraint");
            Check(repository.Load().ChangedTables(afterConflict).Count == 0, "failed save rolled back all authored tables");
        }
        finally { Exec(db, "ALTER TABLE t_dimension_gate_milestone DROP CONSTRAINT fixture_reject_rate"); }

        var isolated = afterConflict.Clone();
        isolated.Tiers[0].IntervalSeconds = 255;
        Check(repository.Save(afterConflict, isolated).SequenceEqual([TierTable]) && repository.Load().Tiers[0].IntervalSeconds == 255,
            "a one-field timer edit at the upper boundary affects only wave tiers");

        var basis = repository.Load();
        using var start = new ManualResetEventSlim();
        Task<bool> Writer(int limit) => Task.Run(() => {
            var candidate = basis.Clone();
            candidate.Settings.DailyLimit = limit;
            start.Wait();
            try { repository.Save(basis, candidate); return true; }
            catch { return false; }
        });
        var left = Writer(6);
        var right = Writer(7);
        start.Set();
        Task.WaitAll(left, right);
        Check(left.Result != right.Result && repository.Load().Settings.DailyLimit == (left.Result ? 6 : 7),
            "two writers racing from the same original cannot silently overwrite one another");

        var available = repository.Load();
        var pending = available.Clone();
        pending.Settings.MinimumLevel++;
        Exec(db, "UPDATE t_npc SET a_enable=0 WHERE a_index=91001");
        try
        {
            ExpectFailure(() => repository.Save(available, pending), "recheck references if a selected monster was disabled after Load");
            Check(Value(db, "SELECT a_minimum_level FROM t_dimension_gate_settings WHERE a_index=1") == available.Settings.MinimumLevel.ToString(),
                "newly invalid live reference stops other catalog writes");
        }
        finally { Exec(db, "UPDATE t_npc SET a_enable=1 WHERE a_index=91001"); }
    }

    static Exception ExpectFailure(Action action, string description)
    {
        try { action(); }
        catch (Exception error) { Check(true, description); return error; }
        throw new InvalidOperationException(description);
    }
}
