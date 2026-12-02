using LastChaos_ToolBoxNG.DimensionGate;
using MySqlConnector;

internal static partial class Program
{
    const string Endpoint = "Server=127.0.0.1;Port=33329;User ID=root;Password=dimension-gate-fixture-only;Connection Timeout=4;Default Command Timeout=15;";
    const string Connection = Endpoint + "Database=ep4_data;";
    static int checks;

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Usage: DimensionGateVerification <game-checkout>");
            return 2;
        }
        try
        {
            SetupFixture(Path.GetFullPath(args[0]));
            using var db = new MySqlConnection(Connection);
            db.Open();
            var repository = new GateRepository(Connection, "usa");
            string playerState = Players(db);
            CheckEntrance(db, Connection);
            ValidateCatalog(repository.Load());
            CheckPersistence(db, repository);
            CheckEditor(repository);
            Check(Players(db) == playerState, "best kill count, claimed title and daily entry receipt survived all content writes");
            Console.WriteLine($"Passed {checks} Dimension Gate checks.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    static partial void CheckEntrance(MySqlConnection db, string connectionString);

    static void Check(bool success, string description)
    {
        if (!success) throw new InvalidOperationException(description);
        checks++;
        Console.WriteLine("PASS " + description);
    }

    static void Exec(MySqlConnection db, string sql)
    {
        using var command = new MySqlCommand(sql, db);
        command.ExecuteNonQuery();
    }

    static string Value(MySqlConnection db, string sql)
    {
        using var command = new MySqlCommand(sql, db);
        return Convert.ToString(command.ExecuteScalar()) ?? "";
    }

    static string Players(MySqlConnection db) => Value(db, """
        SELECT CONCAT(
          (SELECT GROUP_CONCAT(CONCAT_WS(':',a_char_index,a_best_kills,a_title_claimed) ORDER BY a_char_index) FROM ep4_db.t_dimension_gate_character),
          '|',
          (SELECT GROUP_CONCAT(CONCAT_WS(':',a_char_index,a_process_id,a_session_id,a_request_id,a_entry_day)
            ORDER BY a_char_index,a_process_id,a_session_id,a_request_id) FROM ep4_db.t_dimension_gate_entry))
        """);

    static void SetupFixture(string game)
    {
        string source = Path.Combine(game, "x64-server", "db");
        string migration = File.ReadAllText(Path.Combine(source, "migrations", "0047-dimension-gate.sql"));
        string entrance = File.ReadAllText(Path.Combine(source, "migrations", "0048-dimension-gate-entry.sql"));
        string[] tables = ["settings", "spawn", "tier", "milestone"];
        var seeds = tables.Select(t => File.ReadAllText(Path.Combine(source, "seeds", "ep4_data", $"t_dimension_gate_{t}.sql"))).ToList();
        using var db = new MySqlConnection(Endpoint + "Database=dimension_gate_verification_only;");
        db.Open();
        Exec(db, """
            DROP DATABASE IF EXISTS ep4_db;
            DROP DATABASE IF EXISTS ep4_data;
            CREATE DATABASE ep4_db CHARACTER SET utf8mb4;
            CREATE DATABASE ep4_data CHARACTER SET utf8mb4;
            USE ep4_data;
            CREATE TABLE t_quest (a_index INT PRIMARY KEY,a_type1 INT,a_enable INT);
            CREATE TABLE t_zonedata (a_zone_index INT PRIMARY KEY,a_name VARCHAR(80),a_width INT,a_height INT,a_ylayer INT,
              a_poscount INT,a_posylayer VARCHAR(100),a_posleft VARCHAR(100),a_postop VARCHAR(100),a_posright VARCHAR(100),a_posbottom VARCHAR(100),
              a_attrmap VARCHAR(150)) ENGINE=InnoDB;
            INSERT INTO t_zonedata VALUES (11,'Dimension Gate',516,516,1,1,'0','42','42','42','42','data/S_Dungeon4_516_516_0.sat'),
              (12,'Other zone',516,516,1,1,'0','7','8','9','10','other.sat');
            CREATE TABLE t_npc (a_index INT PRIMARY KEY,a_name VARCHAR(100),a_name_usa VARCHAR(100),a_level INT,a_enable INT,a_flag INT);
            CREATE TABLE t_title (a_index INT PRIMARY KEY,a_enable INT);
            CREATE TABLE t_item (a_index INT PRIMARY KEY,a_name VARCHAR(100),a_name_usa VARCHAR(100),a_enable INT,
                a_type_idx INT,a_subtype_idx INT,a_num_0 INT,a_flag BIGINT DEFAULT 0);
            """);
        Exec(db, migration);
        Exec(db, entrance);
        foreach (string seed in seeds) Exec(db, seed);
        Exec(db, """
            USE ep4_data;
            INSERT INTO t_npc SELECT a_npc_index,'Monster',CONCAT('Gate monster ',a_npc_index),a_tier+34,1,4 FROM t_dimension_gate_tier;
            INSERT INTO t_npc VALUES (91001,'Replacement','Test monster',99,1,4),(91002,'Peaceful','Peaceful',1,1,20),
              (91003,'Disabled','Disabled',1,0,4),(91004,'Cannot attack','Cannot attack',1,1,0),
              (334,'Omitted','Omitted',1,1,4),(893,'Channel-specific','Channel-specific',1,1,4);
            INSERT INTO t_title VALUES (91,1),(92,0);
            INSERT INTO t_item VALUES (9350,'Title','Defender of Iris',1,2,11,91,0),(92001,'Alternate','Test title',1,2,11,91,0),
              (92002,'Wrong subtype','Wrong subtype',1,2,9,91,0),(92003,'Disabled','Disabled',0,2,11,91,0),
              (92004,'Missing title','Missing title',1,2,11,404,0),(92005,'Disabled title','Disabled title',1,2,11,92,0),
              (92006,'Invalid flags','Invalid flags',1,2,11,91,32769);
            INSERT INTO ep4_db.t_dimension_gate_character VALUES (1001,1000,1),(1002,210,0);
            INSERT INTO ep4_db.t_dimension_gate_entry VALUES (1002,998,221,17,'2026-03-04');
            """);
    }
}
