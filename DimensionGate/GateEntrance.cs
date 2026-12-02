namespace LastChaos_ToolBoxNG.DimensionGate;

public sealed record GateEntryPosition(int Layer, decimal Left, decimal Top, decimal Right, decimal Bottom)
{
    // Zone.cpp stores half-unit ticks, then EnterGate takes the rectangle midpoint.
    public decimal X => (decimal.Truncate(Left * 2) + decimal.Truncate(Right * 2)) / 4;
    public decimal Z => (decimal.Truncate(Top * 2) + decimal.Truncate(Bottom * 2)) / 4;
}

public sealed record GateEntranceRow(int Width, int Height, int Layers, string Maps, int Count,
    string LayerText, string LeftText, string TopText, string RightText, string BottomText)
{
    private static Match First(string text)
    {
        Match token = Regex.Match(text, @"\S+");
        if (!token.Success) throw new InvalidDataException("A Gate entrance coordinate is missing from the zone row.");
        return token;
    }

    private static decimal Coordinate(string text) => decimal.Parse(First(text).Value, NumberStyles.Float, CultureInfo.InvariantCulture);

    public GateEntryPosition Position => new(int.Parse(First(LayerText).Value, CultureInfo.InvariantCulture),
        Coordinate(LeftText), Coordinate(TopText), Coordinate(RightText), Coordinate(BottomText));

    private static string Replace(string raw, decimal oldValue, decimal newValue)
    {
        if (oldValue == newValue) return raw;
        var first = First(raw);
        string updated = raw[..first.Index] + newValue.ToString("0.#", CultureInfo.InvariantCulture) + raw[(first.Index + first.Length)..];
        if (updated.Length > 255) throw new InvalidOperationException("The zone's entrance list exceeds its 255-character storage limit.");
        return updated;
    }

    internal GateEntranceRow WithPosition(GateEntryPosition entry)
    {
        if (entry.Layer < 0 || entry.Layer > 127 || entry.Layer >= 2 * Layers || entry.Layer % 2 != 0)
            throw new InvalidOperationException("Choose an existing even-numbered map layer.");
        if (entry.Left < 0 || entry.Left > entry.Right || entry.Right >= Width ||
            entry.Top < 0 || entry.Top > entry.Bottom || entry.Bottom >= Height)
            throw new InvalidOperationException($"Use an ordered rectangle inside the {Width} × {Height} world-unit map.");
        var old = Position;
        foreach (var (value, previous) in new[] { (entry.Left,old.Left), (entry.Right,old.Right), (entry.Top,old.Top), (entry.Bottom,old.Bottom) })
            if (value != previous && value % 0.5m != 0)
                throw new InvalidOperationException("Enter coordinates in whole or half world units.");
        return this with {
            LayerText = Replace(LayerText, old.Layer, entry.Layer), LeftText = Replace(LeftText, old.Left, entry.Left),
            TopText = Replace(TopText, old.Top, entry.Top), RightText = Replace(RightText, old.Right, entry.Right),
            BottomText = Replace(BottomText, old.Bottom, entry.Bottom)
        };
    }
}

public sealed class GateEntranceRepository(string connectionString, string? gameCheckout = null)
{
    private static GateEntranceRow Read(MySqlConnection db, MySqlTransaction? tx = null)
    {
        const string select = """
            SELECT a_width,a_height,a_ylayer,a_attrmap,a_poscount,a_posylayer,a_posleft,a_postop,a_posright,a_posbottom
            FROM t_zonedata WHERE a_zone_index=11
            """;
        using var cmd = new MySqlCommand(select + (tx is null ? "" : " FOR UPDATE"), db, tx);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read() || reader.GetInt32(4) < 1)
            throw new InvalidDataException("Zone 11 has no Gate entrance. Check its authored zone row.");
        return new(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetString(3), reader.GetInt32(4),
            reader.GetString(5), reader.GetString(6), reader.GetString(7), reader.GetString(8), reader.GetString(9));
    }

    public GateEntranceRow Load()
    {
        using var db = new MySqlConnection(connectionString);
        db.Open();
        return Read(db);
    }

    public GateEntranceRow Save(GateEntranceRow original, GateEntryPosition entry)
    {
        var updated = original.WithPosition(entry);
        using var db = new MySqlConnection(connectionString);
        db.Open();
        using var tx = db.BeginTransaction();
        if (Read(db, tx) != original)
            throw new InvalidOperationException("The Gate entrance changed in the database. Reload the entrance and reapply your edit.");
        if (updated != original)
        {
            using var storage = new MySqlCommand("""
                SELECT ENGINE FROM information_schema.TABLES WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='t_zonedata'
                """, db, tx);
            if (!string.Equals(storage.ExecuteScalar() as string, "InnoDB", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Saving the entrance requires InnoDB. Check game migration 0009.");
            GateTerrain.Open(gameCheckout, original.Width, original.Height, original.Layers, original.Maps)
                .CheckEntrance(entry.Layer, entry.X, entry.Z);
            using var cmd = new MySqlCommand("""
                UPDATE t_zonedata SET a_posylayer=@layer, a_posleft=@left, a_postop=@top, a_posright=@right,
                    a_posbottom=@bottom WHERE a_zone_index=11
                """, db, tx);
            cmd.Parameters.AddWithValue("@layer", updated.LayerText);
            cmd.Parameters.AddWithValue("@left", updated.LeftText);
            cmd.Parameters.AddWithValue("@top", updated.TopText);
            cmd.Parameters.AddWithValue("@right", updated.RightText);
            cmd.Parameters.AddWithValue("@bottom", updated.BottomText);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Could not update the Gate entrance.");
        }
        tx.Commit();
        return updated;
    }
}
