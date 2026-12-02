using System.Data;
using MySqlConnector;

namespace LastChaos_ToolBoxNG.DimensionGate;

public interface IGateRepository
{
    GateCatalog Load();
    IReadOnlyList<string> Save(GateCatalog original, GateCatalog edited);
    string TerrainStatus => "Terrain not checked.";
}

public sealed class GateRepository : IGateRepository
{
    private readonly string connectionString;
    private readonly string localeColumn;
    private readonly string? gameCheckout;
    public string TerrainStatus { get; private set; } = "Terrain not checked.";

    public GateRepository(string connectionString, string locale, string? gameCheckout = null)
    {
        this.connectionString = connectionString;
        this.gameCheckout = gameCheckout;
        if (string.IsNullOrWhiteSpace(locale) || locale.Length > 50 ||
            !locale.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            throw new ArgumentException("Invalid working locale.", nameof(locale));
        localeColumn = "a_name_" + locale.ToLowerInvariant();
    }

    public GateCatalog Load()
    {
        using var db = new MySqlConnection(connectionString);
        db.Open();
        using var tx = db.BeginTransaction(IsolationLevel.RepeatableRead);
        var catalog = ReadContent(tx, false);
        RequireTransactionalTables(tx);
        ReadReferences(tx, catalog, false);
        tx.Commit();
        TerrainStatus = catalog.Terrain!.Status;
        return catalog;
    }

    public IReadOnlyList<string> Save(GateCatalog original, GateCatalog edited)
    {
        using var db = new MySqlConnection(connectionString);
        db.Open();
        using var tx = db.BeginTransaction(IsolationLevel.RepeatableRead);
        var current = ReadContent(tx, true);
        RequireTransactionalTables(tx);
        var conflicts = original.ChangedTables(current);
        if (conflicts.Count != 0)
            throw new InvalidOperationException($"Dimension Gate data changed in another editor ({string.Join(", ", conflicts)}). Reload and reapply your edits.");

        var draft = edited.Clone();
        ReadReferences(tx, draft, true);
        var errors = draft.Validate();
        if (errors.Count != 0)
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors));

        var changed = current.ChangedTables(draft);
        if (current.Settings != draft.Settings)
        {
            var settings = draft.Settings;
            Execute(tx, """
                UPDATE t_dimension_gate_settings SET a_zone_index=@p0, a_minimum_level=@p1,
                    a_maximum_level=@p2, a_daily_limit=@p3, a_title_item_index=@p4 WHERE a_index=1
                """, settings.Zone, settings.MinimumLevel, settings.MaximumLevel, settings.DailyLimit, settings.TitleItem);
        }
        WriteSpawns(tx, current, draft);
        WriteTiers(tx, current, draft);
        WriteRewards(tx, current, draft);
        tx.Commit();
        TerrainStatus = draft.Terrain!.Status;
        return changed;
    }

    private static GateCatalog ReadContent(MySqlTransaction tx, bool locked)
    {
        var catalog = new GateCatalog();
        string suffix = locked ? " FOR UPDATE" : "";
        try
        {
            bool hasSettings = false;
            Read(tx, """
                SELECT a_zone_index,a_minimum_level,a_maximum_level,a_daily_limit,a_title_item_index
                FROM t_dimension_gate_settings WHERE a_index=1
                """ + suffix, row =>
            {
                hasSettings = true;
                catalog.Settings = new()
                {
                    Zone = row.GetInt32(0), MinimumLevel = row.GetInt32(1), MaximumLevel = row.GetInt32(2),
                    DailyLimit = row.GetInt32(3), TitleItem = row.GetInt32(4)
                };
            });
            if (!hasSettings)
                throw new InvalidOperationException("Dimension Gate settings row 1 is missing. Restore the authored Gate settings seed.");
            Read(tx, """
                SELECT a_group_index,a_slot,a_pos_x,a_pos_z,a_pos_r,a_y_layer
                FROM t_dimension_gate_spawn ORDER BY a_group_index,a_slot
                """ + suffix, row => catalog.Spawns.Add(new()
                {
                    Group = row.GetInt32(0), Slot = row.GetInt32(1), X = row.GetDecimal(2), Z = row.GetDecimal(3),
                    Heading = row.GetDecimal(4), Layer = row.GetInt32(5)
                }));
            Read(tx, """
                SELECT a_tier,a_npc_index,a_pack_size,a_pack_delay_seconds,a_spawn_group
                FROM t_dimension_gate_tier ORDER BY a_tier
                """ + suffix, row => catalog.Tiers.Add(new()
                {
                    Tier = row.GetInt32(0), NpcId = row.GetInt32(1), PackSize = row.GetInt32(2),
                    IntervalSeconds = row.GetInt32(3), SpawnGroup = row.GetInt32(4)
                }));
            Read(tx, """
                SELECT a_kills,a_stat_code,a_rate_hundredths FROM t_dimension_gate_milestone ORDER BY a_kills
                """ + suffix, row => catalog.Rewards.Add(new()
                {
                    Kills = row.GetInt32(0), StatCode = row.GetInt32(1), Rate = row.GetInt32(2) / 100m
                }));
        }
        catch (MySqlException ex) when (ex.Number is 1054 or 1146)
        {
            throw new InvalidOperationException("The selected game data database needs Dimension Gate migration 0047 and its four authored tables.", ex);
        }
        return catalog;
    }

    private static void RequireTransactionalTables(MySqlTransaction tx)
    {
        // The content queries already hold metadata locks through commit, including for empty tables.
        using var cmd = Command(tx, """
            SELECT COUNT(*) FROM information_schema.TABLES WHERE TABLE_SCHEMA=DATABASE() AND ENGINE='InnoDB'
            AND TABLE_NAME IN (@p0,@p1,@p2,@p3)
            """, GateCatalog.SettingsTable, GateCatalog.SpawnTable, GateCatalog.TierTable, GateCatalog.RewardTable);
        if (Convert.ToInt32(cmd.ExecuteScalar()) != 4)
            throw new InvalidOperationException("All four Dimension Gate content tables must use InnoDB for a transactional edit.");
    }

    private void ReadReferences(MySqlTransaction tx, GateCatalog catalog, bool locked)
    {
        string suffix = locked ? " LOCK IN SHARE MODE" : "";
        string? attrMaps = null;
        Read(tx, "SELECT a_width,a_height,a_ylayer,a_attrmap FROM t_zonedata WHERE a_zone_index=11" + suffix, row =>
        {
            catalog.MapWidth = row.GetInt32(0);
            catalog.MapHeight = row.GetInt32(1);
            catalog.MapLayers = row.GetInt32(2);
            attrMaps = row.IsDBNull(3) ? "" : row.GetString(3);
        });
        if (attrMaps is null)
            throw new InvalidOperationException("Dimension Gate zone 11 is missing from t_zonedata.");
        catalog.Terrain = GateTerrain.Open(gameCheckout, catalog.MapWidth, catalog.MapHeight, catalog.MapLayers, attrMaps);

        // SQL cannot bind column identifiers. Use only a verified locale column from the selected database.
        var localizedTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Read(tx, """
            SELECT TABLE_NAME FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE()
            AND TABLE_NAME IN ('t_item','t_npc') AND COLUMN_NAME=@p0
            """, row => localizedTables.Add(row.GetString(0)), localeColumn);
        string npcName = localizedTables.Contains("t_npc") ? localeColumn : "a_name";
        string itemName = localizedTables.Contains("t_item") ? localeColumn : "a_name";
        catalog.Monsters = [];
        catalog.TitleItems = [];

        // NPCProto.cpp skips 334–336 and makes 893 and 1254 channel-specific.
        // The Gate catalog must resolve on every gameserver.
        // When saving, lock just the references in the draft; the picker needs the full list only on load.
        object[] ids = locked ? catalog.Tiers.Select(row => (object)row.NpcId).Distinct().ToArray() : [];
        string monsterFilter = locked && ids.Length > 0
            ? " AND a_index IN (" + string.Join(",", Enumerable.Range(0, ids.Length).Select(i => "@p" + i)) + ")"
            : "";
        if (!locked || ids.Length > 0)
            Read(tx, $"SELECT a_index,`{npcName}`,a_name,a_level FROM t_npc " +
                "WHERE a_enable=1 AND (a_flag & 4) <> 0 AND (a_flag & 16)=0 " +
                "AND a_index NOT IN (334,335,336,893,1254)" + monsterFilter +
                " ORDER BY a_level,a_index" + suffix, row =>
                    catalog.Monsters.Add(new(row.GetInt32(0), Name(row, "Unnamed monster"), row.GetInt32(3))), ids);

        // Item.cpp excludes any item with both ITEM_FLAG_COUNT and ITEM_FLAG_RARE.
        string titleFilter = locked ? " AND i.a_index=@p0" : "";
        Read(tx, $"SELECT i.a_index,i.`{itemName}`,i.a_name FROM t_item i " +
            "JOIN t_title t ON t.a_index=i.a_num_0 AND t.a_enable=1 " +
            "WHERE i.a_enable=1 AND i.a_type_idx=2 AND i.a_subtype_idx=11 AND (i.a_flag & 32769)<>32769" + titleFilter +
            " ORDER BY i.a_index" + suffix, row => catalog.TitleItems.Add(new(row.GetInt32(0), Name(row, "Unnamed title item"))),
            locked ? [catalog.Settings.TitleItem] : []);
    }

    private static string Name(MySqlDataReader row, string fallback)
    {
        for (int i = 1; i <= 2; i++)
            if (!row.IsDBNull(i) && !string.IsNullOrWhiteSpace(row.GetString(i)))
                return row.GetString(i);
        return fallback;
    }

    private static void WriteSpawns(MySqlTransaction tx, GateCatalog current, GateCatalog draft)
    {
        foreach (var row in current.Spawns.Except(draft.Spawns))
            Execute(tx, "DELETE FROM t_dimension_gate_spawn WHERE a_group_index=@p0 AND a_slot=@p1", row.Group, row.Slot);
        foreach (var row in draft.Spawns.Except(current.Spawns))
            Execute(tx, """
                INSERT INTO t_dimension_gate_spawn(a_group_index,a_slot,a_pos_x,a_pos_z,a_pos_r,a_y_layer)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5)
                """, row.Group, row.Slot, row.X, row.Z, row.Heading, row.Layer);
    }

    private static void WriteTiers(MySqlTransaction tx, GateCatalog current, GateCatalog draft)
    {
        foreach (var row in current.Tiers.Except(draft.Tiers))
            Execute(tx, "DELETE FROM t_dimension_gate_tier WHERE a_tier=@p0", row.Tier);
        foreach (var row in draft.Tiers.Except(current.Tiers))
            Execute(tx, """
                INSERT INTO t_dimension_gate_tier(a_tier,a_npc_index,a_pack_size,a_pack_delay_seconds,a_spawn_group)
                VALUES(@p0,@p1,@p2,@p3,@p4)
                """, row.Tier, row.NpcId, row.PackSize, row.IntervalSeconds, row.SpawnGroup);
    }

    private static void WriteRewards(MySqlTransaction tx, GateCatalog current, GateCatalog draft)
    {
        // Both kill threshold and stat code are unique. Free the old keys before inserting swaps.
        foreach (var row in current.Rewards.Except(draft.Rewards))
            Execute(tx, "DELETE FROM t_dimension_gate_milestone WHERE a_kills=@p0", row.Kills);
        foreach (var row in draft.Rewards.Except(current.Rewards))
            Execute(tx, """
                INSERT INTO t_dimension_gate_milestone(a_kills,a_stat_code,a_rate_hundredths) VALUES(@p0,@p1,@p2)
                """, row.Kills, row.StatCode, (int)(row.Rate * 100m));
    }

    private static MySqlCommand Command(MySqlTransaction tx, string sql, params object[] values)
    {
        var command = new MySqlCommand(sql, tx.Connection, tx);
        for (int i = 0; i < values.Length; i++)
            command.Parameters.AddWithValue("@p" + i, values[i]);
        return command;
    }

    private static void Read(MySqlTransaction tx, string sql, Action<MySqlDataReader> read, params object[] values)
    {
        using var command = Command(tx, sql, values);
        using var rows = command.ExecuteReader();
        while (rows.Read())
            read(rows);
    }

    private static void Execute(MySqlTransaction tx, string sql, params object[] values)
    {
        using var command = Command(tx, sql, values);
        command.ExecuteNonQuery();
    }
}
