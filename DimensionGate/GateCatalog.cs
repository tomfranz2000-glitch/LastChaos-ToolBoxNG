using System.ComponentModel;

namespace LastChaos_ToolBoxNG.DimensionGate;

public sealed record GateSettings
{
    public int Zone { get; set; } = 11;
    public int MinimumLevel { get; set; }
    public int MaximumLevel { get; set; }
    public int DailyLimit { get; set; }
    public int TitleItem { get; set; }
}

public sealed record GateTier
{
    public int Tier { get; set; }
    public int NpcId { get; set; }
    public int PackSize { get; set; }
    public int IntervalSeconds { get; set; }
    public int SpawnGroup { get; set; }
}

public sealed record GateSpawn
{
    public int Group { get; set; }
    public int Slot { get; set; }
    public int Layer { get; set; }
    public decimal X { get; set; }
    public decimal Z { get; set; }
    public decimal Heading { get; set; }
}

public sealed record GateReward
{
    public int Kills { get; set; }
    public int StatCode { get; set; }
    public decimal Rate { get; set; }

    public int BonusAt(int bestKills)
    {
        // The game counts the unlocking kill, then truncates the total to whole stat points.
        if (Kills is < 1 or > GateCatalog.KillLimit || Rate is < 0.01m or > 100m || bestKills < Kills)
            return 0;
        return (int)((Math.Min(bestKills, GateCatalog.KillLimit) - Kills + 1) * Rate);
    }
}

public sealed record GateChoice(int Id, string Name, int Level = 0)
{
    public string Display => Level > 0 ? $"{Name} (Lv. {Level}, #{Id})" : $"{Name} (#{Id})";
}

public sealed class GateCatalog
{
    public const int KillsPerTier = 50;
    public const int TierCount = 20;
    public const int KillLimit = TierCount * KillsPerTier;
    internal const string SettingsTable = "t_dimension_gate_settings";
    internal const string TierTable = "t_dimension_gate_tier";
    internal const string SpawnTable = "t_dimension_gate_spawn";
    internal const string RewardTable = "t_dimension_gate_milestone";

    public static IReadOnlyDictionary<int, string> StatNames { get; } = new Dictionary<int, string>
    {
        [1] = "Max HP", [2] = "Attack", [3] = "Defense", [4] = "Max MP",
        [5] = "Physical Hit", [6] = "Magic Hit", [7] = "Physical Evasion",
        [8] = "Magic Evasion", [9] = "HP Recovery", [10] = "MP Recovery"
    };

    public GateSettings Settings { get; set; } = new();
    public BindingList<GateTier> Tiers { get; set; } = [];
    public BindingList<GateSpawn> Spawns { get; set; } = [];
    public BindingList<GateReward> Rewards { get; set; } = [];
    public List<GateChoice> Monsters { get; set; } = [];
    public List<GateChoice> TitleItems { get; set; } = [];
    public int MapWidth { get; set; }
    public int MapHeight { get; set; }
    public int MapLayers { get; set; }
    internal GateTerrain? Terrain { get; set; }

    public GateCatalog Clone() => new()
    {
        Settings = Settings with { },
        Tiers = new(Tiers.Select(row => row with { }).ToList()),
        Spawns = new(Spawns.Select(row => row with { }).ToList()),
        Rewards = new(Rewards.Select(row => row with { }).ToList()),
        Monsters = [.. Monsters], TitleItems = [.. TitleItems],
        MapWidth = MapWidth, MapHeight = MapHeight, MapLayers = MapLayers, Terrain = Terrain
    };

    public IReadOnlyList<string> ChangedTables(GateCatalog other)
    {
        var changed = new List<string>();
        if (Settings != other.Settings)
            changed.Add(SettingsTable);
        if (!Tiers.OrderBy(row => row.Tier).SequenceEqual(other.Tiers.OrderBy(row => row.Tier)))
            changed.Add(TierTable);
        if (!Spawns.OrderBy(row => row.Group).ThenBy(row => row.Slot)
                .SequenceEqual(other.Spawns.OrderBy(row => row.Group).ThenBy(row => row.Slot)))
            changed.Add(SpawnTable);
        if (!Rewards.OrderBy(row => row.Kills).SequenceEqual(other.Rewards.OrderBy(row => row.Kills)))
            changed.Add(RewardTable);
        return changed;
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Settings.Zone != 11)
            errors.Add("The Dimension Gate requires zone 11.");
        if (Settings.MinimumLevel is < 1 or > ushort.MaxValue)
            errors.Add("Minimum level must be between 1 and 65535.");
        if (Settings.MaximumLevel != 0 && (Settings.MaximumLevel < Settings.MinimumLevel || Settings.MaximumLevel > ushort.MaxValue))
            errors.Add("Use 0 for an unlimited maximum level, or a level from the minimum through 65535.");
        if (Settings.DailyLimit is < 1 or > byte.MaxValue)
            errors.Add("Daily entries must be between 1 and 255.");
        if (!TitleItems.Any(item => item.Id == Settings.TitleItem))
            errors.Add($"Title item #{Settings.TitleItem} must be an enabled title item linked to an enabled title.");
        ValidateSpawns(errors);
        ValidateTiers(errors);
        ValidateRewards(errors);
        return errors;
    }

    private void ValidateSpawns(List<string> errors)
    {
        if (MapWidth < 1 || MapHeight < 1 || MapLayers < 1)
            errors.Add("Zone 11 needs positive map dimensions and a layer count.");
        foreach (var group in Spawns.GroupBy(row => row.Group))
        {
            if (group.Key < 1)
                errors.Add($"Spawn group {group.Key} needs a positive ID.");
            var slots = group.OrderBy(row => row.Slot).Select(row => row.Slot);
            if (group.Count() > KillsPerTier || !slots.SequenceEqual(Enumerable.Range(1, group.Count())))
                errors.Add($"Group {group.Key} must have consecutive slots starting at 1, with at most {KillsPerTier} slots.");
            var positions = new HashSet<(int Layer, float X, float Z)>();
            foreach (var point in group)
            {
                string label = $"Group {group.Key}, slot {point.Slot}";
                if (point.Layer is < 0 or > 126 || point.Layer % 2 != 0 || point.Layer / 2 >= MapLayers)
                    errors.Add($"{label} needs an available even map layer (0–126).");
                float x = (float)(double)point.X;
                float z = (float)(double)point.Z;
                if (point.X is < 0m or > 999999.9999m || point.Z is < 0m or > 999999.9999m ||
                    x >= MapWidth || z >= MapHeight)
                    errors.Add($"{label} must lie within the {MapWidth} × {MapHeight} map.");
                else if (point.Layer is >= 0 and <= 126 && point.Layer % 2 == 0 && point.Layer / 2 < MapLayers)
                {
                    try { Terrain?.CheckSpawn(point.Layer, point.X, point.Z); }
                    catch (InvalidOperationException ex) { errors.Add($"{label}: {ex.Message}"); }
                }
                if (decimal.Round(point.X, 4) != point.X || decimal.Round(point.Z, 4) != point.Z)
                    errors.Add($"{label} coordinates support up to four decimal places.");
                if (point.Heading is < -99999.999999m or > 99999.999999m || decimal.Round(point.Heading, 6) != point.Heading)
                    errors.Add($"{label} heading must fit five integer and six fractional digits.");
                if (!positions.Add((point.Layer, x, z)))
                    errors.Add($"{label} repeats a position on this layer at game precision.");
            }
        }
    }

    private void ValidateTiers(List<string> errors)
    {
        if (!Tiers.Select(row => row.Tier).Order().SequenceEqual(Enumerable.Range(1, TierCount)))
            errors.Add($"The Gate requires one of each monster tier from 1 to {TierCount}.");
        var enabled = Monsters.Select(monster => monster.Id).ToHashSet();
        var assigned = new HashSet<int>();
        var groupSizes = Spawns.GroupBy(row => row.Group).ToDictionary(group => group.Key, group => group.Count());
        foreach (var row in Tiers)
        {
            if (!enabled.Contains(row.NpcId))
                errors.Add($"Tier {row.Tier}: choose an enabled, attackable, non-peaceful monster.");
            if (!assigned.Add(row.NpcId))
                errors.Add($"Tier {row.Tier}: monster #{row.NpcId} is already assigned to another tier.");
            if (row.PackSize is < 1 or > KillsPerTier)
                errors.Add($"Tier {row.Tier}: pack size must be between 1 and {KillsPerTier}.");
            if (row.IntervalSeconds is < 1 or > byte.MaxValue)
                errors.Add($"Tier {row.Tier}: wave timer must be between 1 and 255 seconds.");
            if (!groupSizes.TryGetValue(row.SpawnGroup, out int size) || size < row.PackSize)
                errors.Add($"Tier {row.Tier}: spawn group {row.SpawnGroup} needs at least {row.PackSize} slots.");
        }
    }

    private void ValidateRewards(List<string> errors)
    {
        if (!Rewards.Select(row => row.StatCode).Order().SequenceEqual(StatNames.Keys.Order()))
            errors.Add("Assign each of the ten bonus stats to exactly one reward.");
        var thresholds = Rewards.Select(row => row.Kills).ToHashSet();
        if (!thresholds.Contains(1) || thresholds.Count != Rewards.Count || thresholds.Any(kills => kills is < 1 or > KillLimit))
            errors.Add($"Reward thresholds must be unique from 1 to {KillLimit}, with the first reward starting at 1 kill.");
        foreach (var row in Rewards)
            if (row.Rate is < 0.01m or > 100m || decimal.Round(row.Rate, 2) != row.Rate)
                errors.Add($"Reward at {row.Kills} kills: points per kill must be 0.01–100.00 in steps of 0.01.");
    }
}
