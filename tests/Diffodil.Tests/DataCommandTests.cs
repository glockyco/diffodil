using System.Text.Json;

namespace Diffodil.Tests;

public sealed class DataCommandTests : IDisposable
{
    /// <summary>A game with 40 items, 20 of them for each of two classes, and what 40 monsters drop. Nine of them drop two items.</summary>
    private const string Game = """
        CREATE TABLE items(id TEXT PRIMARY KEY, name TEXT, class TEXT, damage REAL, tooltip TEXT, icon INTEGER, tags TEXT);
        CREATE TABLE drops(monster TEXT, item TEXT, chance REAL);
        CREATE TABLE portals(id INTEGER PRIMARY KEY, zone TEXT, is_template INTEGER);
        CREATE TABLE monsters(id TEXT PRIMARY KEY, name TEXT);
        WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 40)
        INSERT INTO items SELECT 'item:' || i, 'Iron Sword ' || i, CASE i % 2 WHEN 1 THEN 'Druid' ELSE 'Paladin' END, i * 1.1,
          'Deals ' || i || ' damage', 1000 + i, '["sharp","heavy"]' FROM n;
        INSERT INTO monsters SELECT replace(id, 'item', 'monster'), replace(name, 'Iron Sword', 'Cave Bear') FROM items;
        INSERT INTO drops SELECT replace(id, 'item', 'monster'), id, 0.5 FROM items;
        INSERT INTO drops SELECT monster, 'item:1' || substr(item, 6), 0.1 FROM drops WHERE length(item) = 6;
        INSERT INTO portals SELECT icon, 'Zone ' || icon, icon % 2 FROM items;
        """;

    private readonly TestFolder _folder = new();

    public DataCommandTests() => _folder.Database("1.db", Game);

    public void Dispose() => _folder.Dispose();

    /// <summary>Compares the game with a copy that has the planted changes.</summary>
    private int Run(string planted, string? links = null)
    {
        _folder.Database("2.db", Game + planted);
        return Compare("1.db", "2.db", links);
    }

    private int Compare(string older, string newer, string? links = null)
    {
        string[] more = links is null ? [] : ["--links", _folder.Write("links.toml", links)];
        return Commands
            .Create()
            .Parse([
                "data",
                _folder.At(older),
                _folder.At(newer),
                "--out",
                _folder.At("out"),
                .. more,
            ])
            .Invoke();
    }

    private string Report() => File.ReadAllText(_folder.At("out", "report.md"));

    private JsonElement Data() =>
        JsonDocument.Parse(File.ReadAllText(_folder.At("out", "report.json"))).RootElement;

    private string[] Problems() =>
        [.. Data().GetProperty("problems").EnumerateArray().Select(item => item.GetString()!)];

    /// <summary>The changes as "table: changed, new, gone".</summary>
    private string[] Tables() =>
        [
            .. Data()
                .GetProperty("tables")
                .EnumerateArray()
                .Select(table =>
                    $"{table.GetProperty("name")}: {Count(table, "changed")}, {Count(table, "added")}, {Count(table, "gone")}"
                ),
        ];

    private static int Count(JsonElement table, string list) =>
        table.GetProperty(list).GetArrayLength();

    [Theory]
    [InlineData("DROP TABLE portals;", "The table portals is gone. It had 40 rows.")]
    [InlineData("DELETE FROM portals;", "portals is empty. It had 40 rows.")]
    [InlineData(
        "ALTER TABLE portals DROP COLUMN is_template;",
        "portals lost the column is_template (a value in 20 of 40 rows)."
    )]
    [InlineData(
        "UPDATE portals SET is_template = 0;",
        "portals.is_template holds 0 in all 40 rows. Before it held 2 different values."
    )]
    [InlineData(
        "UPDATE items SET tooltip = NULL;",
        "items.tooltip holds nothing in all 40 rows. Before it held 40 different values."
    )]
    [InlineData(
        "UPDATE items SET tooltip = '' WHERE icon > 1010;",
        "items.tooltip lost most of its values. 10 of 40 rows have one, before 40 of 40."
    )]
    [InlineData("DELETE FROM drops WHERE rowid <= 10;", "drops lost 10 of 49 rows.")]
    [InlineData(
        "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 40) INSERT INTO portals SELECT i, 'New ' || i, i % 2 FROM n;",
        "portals grew from 40 to 80 rows."
    )]
    public void ReportsAProblemFirst(string planted, string problem)
    {
        Assert.Equal(1, Run(planted));
        Assert.Equal([problem], Problems());
        Assert.Contains($"## Problems (1)\n\n- {problem}", Report(), StringComparison.Ordinal);
    }

    [Fact]
    public void ShowsWhatChangedInARecord()
    {
        Assert.Equal(
            0,
            Run(
                """
                UPDATE items SET damage = 9.5, tags = '["heavy","rare"]' WHERE id = 'item:3';
                UPDATE drops SET chance = 0.25 WHERE item IN ('item:5', 'item:7');
                INSERT INTO items VALUES ('item:new', 'Bone Bow', 'Druid', 3, 'Shoots', 7, NULL);
                DELETE FROM drops WHERE item = 'item:9';
                """
            )
        );
        Assert.Equal(["drops: 2, 0, 1", "items: 1, 1, 0"], Tables());
        string report = Report();
        Assert.Contains(
            "- Iron Sword 3 (`item:3`)\n  - damage: 3.3, now 9.5\n  - tags: removed `sharp`, added `rare`",
            report,
            StringComparison.Ordinal
        );
        // Records that changed in the same way share an entry, and a row without a name shows those it connects.
        Assert.Contains(
            "- Cave Bear 5 / Iron Sword 5; Cave Bear 7 / Iron Sword 7\n  - chance: 0.5, now 0.25",
            report,
            StringComparison.Ordinal
        );
        Assert.Contains("New:\n\n- Bone Bow (`item:new`)", report, StringComparison.Ordinal);
        Assert.Contains("Gone:\n\n- Cave Bear 9 / Iron Sword 9", report, StringComparison.Ordinal);
        Assert.Contains(
            "- Bone Bow (`item:new`): class `Druid`, damage 3, tooltip `Shoots`, icon 7",
            File.ReadAllText(_folder.At("out", "tables", "items.md")),
            StringComparison.Ordinal
        );
        Assert.Equal("*\n", File.ReadAllText(_folder.At("out", ".gitignore")));
    }

    [Fact]
    public void ShowsOnlyThePartOfALongTextThatDiffers()
    {
        string start = new('a', 200);
        _folder.Database(
            "1.db",
            Game + $"UPDATE items SET tooltip = '{start} 5 {start}' WHERE id = 'item:3';"
        );
        Run($"UPDATE items SET tooltip = '{start} 6 {start}' WHERE id = 'item:3';");
        string side = new('a', 39);
        Assert.Contains(
            $"tooltip: `[...] {side} 5 {side} [...]`, now `[...] {side} 6 {side} [...]`",
            Report(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void ReportsANewClassWithEveryColumnThatHoldsIt()
    {
        Assert.Equal(
            0,
            Run(
                """
                UPDATE items SET class = 'Bard' WHERE id IN ('item:1', 'item:2');
                UPDATE items SET tags = '["sharp","Bard"]' WHERE id = 'item:3';
                UPDATE items SET tooltip = 'Sings' WHERE id = 'item:4';
                """
            )
        );
        Assert.Contains(
            "(1)\n\n- `Bard` in items.class (2 rows), items.tags (1 row)\n",
            Report(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void FollowsARecordToItsNewKey()
    {
        string more = """
            CREATE TABLE sets(id TEXT PRIMARY KEY, members TEXT);
            INSERT INTO sets VALUES ('iron', '[{"item":"item:3","count":1}]');
            CREATE TABLE sounds(id TEXT PRIMARY KEY, file TEXT);
            INSERT INTO sounds SELECT id || ':sound', 'hit.wav' FROM items;
            """;
        _folder.Database("1.db", Game + more);
        Assert.Equal(
            0,
            Run(
                more
                    + """
                    UPDATE items SET id = 'item:3 - 44', damage = 5 WHERE id = 'item:3';
                    UPDATE drops SET item = 'item:3 - 44' WHERE item = 'item:3';
                    UPDATE sets SET members = '[{"item":"item:3 - 44","count":1}]';
                    UPDATE sounds SET id = 'item:3 - 44:sound' WHERE id = 'item:3:sound';
                    """
            )
        );
        Assert.Contains(
            "## Renamed records (1)\n\n- items: Iron Sword 3, `item:3`, now `item:3 - 44`\n",
            Report(),
            StringComparison.Ordinal
        );
        // Nothing that refers to the item counts as changed.
        Assert.Equal(["items: 1, 0, 0"], Tables());
    }

    [Fact]
    public void FindsARenamedRecordByItsContent()
    {
        Run("UPDATE items SET id = 'item:x', name = 'Steel Sword' WHERE id = 'item:3';");
        Assert.Contains(
            "- items: Iron Sword 3, now Steel Sword, `item:3`, now `item:x`\n",
            Report(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void FindsARenamedRecordByTheWordsInItsKey()
    {
        const string Belt =
            "INSERT INTO items VALUES ('belt - {0}', '{1}', 'Druid', {2}, '{1}', {2}, NULL);";
        static string Row(string level, string name, string value) =>
            Belt.Replace("{0}", level, StringComparison.Ordinal)
                .Replace("{1}", name, StringComparison.Ordinal)
                .Replace("{2}", value, StringComparison.Ordinal);
        _folder.Database("1.db", Game + Row("42 - waistband", "Creeping Waistband", "1"));
        Run(Row("44 - waistband", "Observer Waistband", "2"));
        Assert.Contains(
            "- items: Creeping Waistband, now Observer Waistband, `belt - 42 - waistband`, now `belt - 44 - waistband`\n",
            Report(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void DoesNotGuessBetweenEqualRecords()
    {
        const string Twins =
            "UPDATE items SET name = 'Dummy', damage = 1, tooltip = 'Same', icon = 1, class = 'Druid' WHERE id IN ('item:3', 'item:4');";
        _folder.Database("1.db", Game + Twins);
        Run(Twins + "UPDATE items SET id = id || 'x' WHERE id IN ('item:3', 'item:4');");
        Assert.Equal(0, Data().GetProperty("renames").GetArrayLength());
        Assert.Contains("items: 0, 2, 2", Tables());
    }

    [Fact]
    public void ReportsANewNameUnderTheSameKey()
    {
        Assert.Equal(0, Run("UPDATE items SET name = 'Steel Sword' WHERE id = 'item:3';"));
        Assert.Contains(
            "- items: Iron Sword 3, now Steel Sword, `item:3`\n",
            Report(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void LeavesOutNoise()
    {
        Assert.Equal(
            0,
            Run(
                """
                CREATE TABLE sorted AS SELECT * FROM drops ORDER BY item DESC;
                DELETE FROM drops;
                INSERT INTO drops SELECT * FROM sorted;
                DROP TABLE sorted;
                UPDATE items SET damage = damage * 1.0000001, tags = '["heavy","sharp"]', icon = icon + 1;
                """,
                """
                [[data.ignore]]
                columns = ["*.icon"]
                reason = "Every export numbers the icons anew."
                """
            )
        );
        Assert.Empty(Tables());
    }

    [Fact]
    public void CountsAnEmptyValueLikeAMissingOne()
    {
        const string Old = "UPDATE items SET tags = NULL, tooltip = NULL WHERE id < 'item:2';";
        _folder.Database("1.db", Game + Old);
        Assert.Equal(0, Run("UPDATE items SET tags = '[]', tooltip = '' WHERE id < 'item:2';"));
        Assert.Empty(Tables());
    }

    [Theory]
    [InlineData("i")]
    [InlineData("'pool:' || i")]
    public void RefusesToMatchRowsByTheirNumber(string key)
    {
        const string Numbered =
            "CREATE TABLE pools(nr PRIMARY KEY, item TEXT, chance INTEGER); WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 30) INSERT INTO pools SELECT {0}, 'item:' || (i + {1}), i + {1} FROM n;";
        string older = Numbered
            .Replace("{0}", key, StringComparison.Ordinal)
            .Replace("{1}", "0", StringComparison.Ordinal);
        string newer = Numbered
            .Replace("{0}", key, StringComparison.Ordinal)
            .Replace("{1}", "1", StringComparison.Ordinal);
        _folder.Database("1.db", Game + older);
        Assert.Equal(1, Run(newer));
        Assert.Contains(
            "their key is only a row number",
            Assert.Single(Problems()),
            StringComparison.Ordinal
        );
        Assert.Equal(["pools: 0, 0, 0"], Tables());

        const string Links = """
            [data.keys]
            pools = ["item"]
            [[data.ignore]]
            columns = ["pools.nr"]
            reason = "The number of the row."
            """;
        Assert.Equal(0, Run(newer, Links));
        Assert.Equal(["pools: 0, 1, 1"], Tables());
    }

    [Fact]
    public void ComparesWholeRowsWhenNothingTellsThemApart()
    {
        const string Repeated =
            "CREATE TABLE fish(water TEXT, item TEXT); INSERT INTO fish VALUES ('Lake', 'Carp'), ('Lake', 'Carp'), ('Lake', 'Pike');";
        _folder.Database("1.db", Game + Repeated);
        Assert.Equal(0, Run(Repeated + "DELETE FROM fish WHERE rowid = 1;"));
        Assert.Equal(["fish: 0, 0, 1"], Tables());
    }

    /// <summary>40 prefabs under random IDs, a reference to each, and the digest of its picture.</summary>
    private static string Prefabs(int firstId, string planted = "") => $"""
        CREATE TABLE prefabs(id TEXT PRIMARY KEY, title TEXT, picture TEXT);
        CREATE TABLE spawns(prefab TEXT, place INTEGER, zone TEXT);
        INSERT INTO prefabs SELECT printf('prefab:%032x:%d', {firstId} + icon, icon), 'Bear ' || icon, printf('%032x', icon) FROM items;
        INSERT INTO spawns SELECT printf('prefab:%032x:%d', {firstId} + icon, icon), 0, 'Zone ' || icon FROM items;
        {planted}
        """;

    [Fact]
    public void LooksPastIdsThatEachExportMakesAnew()
    {
        _folder.Database("1.db", Game + Prefabs(5000));
        Assert.Equal(
            0,
            Run(
                Prefabs(
                    9000,
                    """
                    UPDATE prefabs SET picture = printf('%032x', 77) WHERE title = 'Bear 1003';
                    UPDATE spawns SET zone = 'Cave' WHERE zone = 'Zone 1004';
                    """
                )
            )
        );
        // The digest of one picture still counts as a change.
        Assert.Equal(["prefabs: 1, 0, 0", "spawns: 1, 0, 0"], Tables());
        Assert.Equal(0, Data().GetProperty("renames").GetArrayLength());
        Assert.Contains(
            "not compared (2)\n\n- prefabs.id\n- spawns.prefab\n",
            Report(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void ShowsControlCodesAsNumbers()
    {
        Run(
            "UPDATE items SET tooltip = 'a' || char(27) || '[2J' || char(8238) WHERE id = 'item:3';"
        );
        Assert.Contains("`a\\u001b[2J\\u202e`", Report(), StringComparison.Ordinal);
        Assert.DoesNotContain('\u001b', Report());
        Assert.Contains(
            "a\u001b[2J\u202e",
            Data()
                .GetProperty("tables")[0]
                .GetRawText()
                .Replace("\\u001b", "\u001b", StringComparison.OrdinalIgnoreCase)
                .Replace("\\u202e", "\u202e", StringComparison.OrdinalIgnoreCase),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void ReadsAFolderOfJsonFiles()
    {
        const string Monsters = """
            [{ "id": "bear", "name": "Cave Bear", "position": { "x": 1.5, "y": 2 }, "is_boss": true },
             { "id": "wolf", "name": "Grey Wolf", "position": { "x": 3, "y": 4 }, "is_boss": false }]
            """;
        _folder.Write("1/monsters.json", Monsters);
        _folder.Write(
            "1/config.json",
            """{ "max_level": 50, "seasons": [{ "id": "winter", "days": 9 }] }"""
        );
        _folder.Write("1/pets.json", """[{ "id": "cat" }]""");
        _folder.Write(
            "2/monsters.json",
            Monsters
                .Replace("1.5", "7", StringComparison.Ordinal)
                .Replace(", \"is_boss\": true", "", StringComparison.Ordinal)
                .Replace(", \"is_boss\": false", "", StringComparison.Ordinal)
        );
        _folder.Write(
            "2/config.json",
            """{ "seasons": [{ "id": "winter", "days": 8 }], "max_level": 60 }"""
        );
        Assert.Equal(1, Compare("1", "2"));
        Assert.Equal(
            [
                "The table pets is gone. It had 1 row.",
                "monsters lost the column is_boss (a value in 1 of 2 rows).",
            ],
            Problems()
        );
        Assert.Equal(["config: 1, 0, 0", "config.seasons: 1, 0, 0", "monsters: 1, 0, 0"], Tables());
        Assert.Contains(
            "- Cave Bear (`bear`)\n  - position.x: 1.5, now 7",
            Report(),
            StringComparison.Ordinal
        );
        Assert.Contains("- max_level\n  - value: 50, now 60", Report(), StringComparison.Ordinal);
    }

    [Fact]
    public void ListsTextsThatNameAChangedRecord()
    {
        _folder.Write(
            "docs/guide.md",
            """
            The Iron Sword 3 deals 3.3 damage, and the Iron Sword 30 deals 33.
            Nothing changed for the Iron Sword 5. The Shield is new.
            Its key is item:7 - old.
            """
        );
        const string Old = """
            UPDATE items SET name = 'Shield' WHERE id = 'item:6';
            UPDATE items SET id = 'item:7 - old' WHERE id = 'item:7';
            """;
        _folder.Database("1.db", Game + Old);
        Run(
            """
            UPDATE items SET damage = 9 WHERE id IN ('item:3', 'item:6');
            UPDATE items SET name = 'Shield' WHERE id = 'item:6';
            """,
            """text = { files = ["docs/*.md"] }"""
        );
        Assert.Contains(
            """
            ## Texts of ours that name a changed record (2)

            - `Iron Sword 3`, items.damage: docs/guide.md:1
            - `item:7 - old`, items (old key): docs/guide.md:3

            """,
            Report(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void NamesWhatNeitherBuildFills()
    {
        const string Empty = "UPDATE portals SET is_template = 0; CREATE TABLE pets(id TEXT);";
        _folder.Database("1.db", Game + Empty);
        Assert.Equal(0, Run(Empty + "UPDATE items SET damage = 9 WHERE id = 'item:3';"));
        Assert.Contains(
            "- pets has no rows\n- portals: is_template\n",
            Report(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void FailsForAKeyThatDoesNotTellRowsApart()
    {
        Assert.Equal(
            1,
            Run("UPDATE drops SET chance = 0.4 WHERE rowid = 1;", "data.keys.drops = [\"chance\"]")
        );
        Assert.StartsWith(
            "The key chance from the links file doesn't tell the rows of drops apart",
            Assert.Single(Problems()),
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("""data.ignore = [{ tables = ["gone"], reason = "x" }]""")]
    [InlineData("""data.ignore = [{ columns = ["items.gone"], reason = "x" }]""")]
    [InlineData("""data.ignore = [{ columns = ["items.icon"] }]""")]
    [InlineData("""data.ignore = [{ reason = "x" }]""")]
    [InlineData(
        """data.ignore = [{ column = ["items.icon"], tables = ["items"], reason = "x" }]"""
    )]
    [InlineData("""data.keys.items = ["gone"]""")]
    [InlineData("""data.key.items = ["id"]""")]
    public void RefusesARuleThatFitsNothing(string links) =>
        Assert.Equal(2, Run("UPDATE items SET damage = 1 WHERE id = 'item:3';", links));

    [Fact]
    public void RefusesDataThatShowsNothing()
    {
        _folder.Write("empty.db", "");
        _folder.Write("broken.json", "[{ \"id\": 1 ");
        _folder.Database("tables.db", "CREATE TABLE items(id TEXT);");
        Directory.CreateDirectory(_folder.At("nothing"));
        foreach (
            string path in new[] { "missing.db", "empty.db", "broken.json", "tables.db", "nothing" }
        )
            Assert.Equal(2, Compare("1.db", path));
        // Both builds are the same export.
        File.Copy(_folder.At("1.db"), _folder.At("copy.db"));
        Assert.Equal(2, Compare("1.db", "copy.db"));
        Assert.False(Directory.Exists(_folder.At("out")));
    }
}
