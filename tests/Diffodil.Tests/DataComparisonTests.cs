using Diffodil.Data;
using Diffodil.Projects;
using Diffodil.Results;

namespace Diffodil.Tests;

public sealed class DataComparisonTests : IDisposable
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
    private DataChanges _found = null!;
    private IReadOnlyList<Change> _changes = [];

    public DataComparisonTests() => _folder.Database("1.db", Game);

    public void Dispose() => _folder.Dispose();

    /// <summary>Compares the game with a copy that has the planted changes.</summary>
    private void Run(string planted, string toml = "")
    {
        _folder.Database("2.db", Game + planted);
        Compare("1.db", "2.db", toml);
    }

    private void Compare(string older, string newer, string toml = "")
    {
        var project = ProjectFile.Read(_folder.Write(ProjectFile.FileName, toml));
        TableFactory tables = new();
        _found = DataComparer.Compare(
            DataBuild.Read(_folder.At(older), tables),
            DataBuild.Read(_folder.At(newer), tables),
            project.Data
        );
        _changes = DataChangeList.Create(_found, names => TextNames.Find(project, names));
    }

    private string[] Problems() =>
        [.. _changes.Where(change => change.IsProblem).Select(change => change.Text)];

    /// <summary>The changes as "table: changed, new, gone".</summary>
    private string[] Tables() =>
        [
            .. _found.Tables.Select(table =>
                $"{table.Name}: {table.Changed.Count}, {table.Added.Count}, {table.Gone.Count}"
            ),
        ];

    /// <summary>One change as "what: text".</summary>
    private string Shown(string name)
    {
        var change = Assert.Single(_changes, change => change.Name == name);
        return $"{change.What}: {change.Text}";
    }

    [Theory]
    [InlineData("DROP TABLE portals;", "The table portals is gone (40 rows before).")]
    [InlineData("DELETE FROM portals;", "portals is empty now (40 rows before).")]
    [InlineData(
        "ALTER TABLE portals DROP COLUMN is_template;",
        "Column missing from portals: is_template (a value in 20 of 40 rows)"
    )]
    [InlineData(
        "UPDATE portals SET is_template = 0;",
        "portals.is_template is 0 in all 40 rows now. There were 2 different values before."
    )]
    [InlineData(
        "UPDATE items SET tooltip = NULL;",
        "items.tooltip is empty in all 40 rows now. There were 40 different values before."
    )]
    [InlineData(
        "UPDATE items SET tooltip = '' WHERE icon > 1010;",
        "items.tooltip is empty in most rows now. 10 of 40 rows have a value, down from 40 of 40."
    )]
    [InlineData("DELETE FROM drops WHERE rowid <= 10;", "10 of 49 rows are gone from drops.")]
    [InlineData(
        "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 40) INSERT INTO portals SELECT i, 'New ' || i, i % 2 FROM n;",
        "portals grew from 40 to 80 rows."
    )]
    public void ReportsAProblem(string planted, string problem)
    {
        Run(planted);
        Assert.Equal([problem], Problems());
    }

    [Fact]
    public void ShowsWhatChangedInARecord()
    {
        Run(
            """
            UPDATE items SET damage = 9.5, tags = '["heavy","rare"]' WHERE id = 'item:3';
            UPDATE drops SET chance = 0.25 WHERE item IN ('item:5', 'item:7');
            INSERT INTO items VALUES ('item:new', 'Bone Bow', 'Druid', 3, 'Shoots', 7, NULL);
            DELETE FROM drops WHERE item = 'item:9';
            """
        );
        Assert.Equal(["drops: 2, 0, 1", "items: 1, 1, 0"], Tables());
        Assert.Equal(
            "changed: damage: 3.3, now 9.5\ntags: removed `sharp`, added `rare`",
            Shown("items/item:3")
        );
        Assert.Equal(
            "Iron Sword 3",
            _changes.Single(change => change.Name == "items/item:3").Title
        );
        // A row without a name shows the names of the records it connects.
        Assert.Equal("changed: chance: 0.5, now 0.25", Shown("drops/Cave Bear 5 / Iron Sword 5"));
        Assert.Equal("removed: chance: 0.5", Shown("drops/Cave Bear 9 / Iron Sword 9"));
        Assert.Equal(
            "new: class: `Druid`\ndamage: 3\ntooltip: `Shoots`\nicon: 7",
            Shown("items/item:new")
        );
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
        Assert.Equal(
            $"changed: tooltip: `[...] {side} 5 {side} [...]`, now `[...] {side} 6 {side} [...]`",
            Shown("items/item:3")
        );
    }

    [Fact]
    public void ReportsANewClassWithEveryColumnThatHoldsIt()
    {
        Run(
            """
            UPDATE items SET class = 'Bard' WHERE id IN ('item:1', 'item:2');
            UPDATE items SET tags = '["sharp","Bard"]' WHERE id = 'item:3';
            UPDATE items SET tooltip = 'Sings' WHERE id = 'item:4';
            """
        );
        Assert.Equal(
            "new value: in items.class (2 rows), items.tags (1 row)",
            Shown("New values/Bard")
        );
        Assert.Single(_changes, change => change.Group == "New values");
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
        Run(
            more
                + """
                UPDATE items SET id = 'item:3 - 44', damage = 5 WHERE id = 'item:3';
                UPDATE drops SET item = 'item:3 - 44' WHERE item = 'item:3';
                UPDATE sets SET members = '[{"item":"item:3 - 44","count":1}]';
                UPDATE sounds SET id = 'item:3 - 44:sound' WHERE id = 'item:3:sound';
                """
        );
        // Nothing that refers to the item counts as changed.
        Assert.Single(_changes);
        Assert.Equal(
            "renamed: key: `item:3`, now `item:3 - 44`\ndamage: 3.3, now 5",
            Shown("items/item:3 - 44")
        );
    }

    [Fact]
    public void FindsARenamedRecordByItsContent()
    {
        Run("UPDATE items SET id = 'item:x', name = 'Steel Sword' WHERE id = 'item:3';");
        Assert.StartsWith(
            "renamed: key: `item:3`, now `item:x`\nname: `Iron Sword 3`, now `Steel Sword`",
            Shown("items/item:x"),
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
        Assert.StartsWith(
            "renamed: key: `belt - 42 - waistband`, now `belt - 44 - waistband`\n",
            Shown("items/belt - 44 - waistband"),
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
        Assert.Empty(_found.Renames);
        Assert.Contains("items: 0, 2, 2", Tables());
    }

    [Fact]
    public void ReportsANewNameUnderTheSameKey()
    {
        Run("UPDATE items SET name = 'Steel Sword' WHERE id = 'item:3';");
        Assert.Equal("renamed: name: `Iron Sword 3`, now `Steel Sword`", Shown("items/item:3"));
    }

    [Fact]
    public void LeavesOutNoise()
    {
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
        );
        Assert.Empty(_changes);
    }

    [Fact]
    public void CountsAnEmptyValueLikeAMissingOne()
    {
        const string Old = "UPDATE items SET tags = NULL, tooltip = NULL WHERE id < 'item:2';";
        _folder.Database("1.db", Game + Old);
        Run("UPDATE items SET tags = '[]', tooltip = '' WHERE id < 'item:2';");
        Assert.Empty(_changes);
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
        Run(newer);
        Assert.Contains(
            "its key is only a row number",
            Assert.Single(_changes).Text,
            StringComparison.Ordinal
        );

        Run(
            newer,
            """
            [data.keys]
            pools = ["item"]
            [[data.ignore]]
            columns = ["pools.nr"]
            reason = "The number of the row."
            """
        );
        Assert.Equal(["pools: 0, 1, 1"], Tables());
    }

    [Fact]
    public void ComparesWholeRowsWhenNothingTellsThemApart()
    {
        const string Repeated =
            "CREATE TABLE fish(water TEXT, item TEXT); INSERT INTO fish VALUES ('Lake', 'Carp'), ('Lake', 'Carp'), ('Lake', 'Carp'), ('Lake', 'Pike');";
        _folder.Database("1.db", Game + Repeated);
        Run(Repeated + "DELETE FROM fish WHERE rowid <= 2;");
        // Two equal rows are two changes with names of their own, so that each can be handled.
        Assert.Equal(
            ["fish/Lake / Carp", "fish/Lake / Carp #2"],
            _changes.Select(change => change.Name)
        );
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
        Run(
            Prefabs(
                9000,
                """
                UPDATE prefabs SET picture = printf('%032x', 77) WHERE title = 'Bear 1003';
                UPDATE spawns SET zone = 'Cave' WHERE zone = 'Zone 1004';
                """
            )
        );
        // The digest of one picture still counts as a change.
        Assert.Equal(["prefabs: 1, 0, 0", "spawns: 1, 0, 0"], Tables());
        Assert.Equal(2, _changes.Count);
        Assert.Equal(["prefabs.id", "spawns.prefab"], _found.GeneratedIds);
    }

    [Fact]
    public void LooksPastThePlaceOfAnObjectInAScene()
    {
        const string Spawns =
            "CREATE TABLE spawns(id INTEGER PRIMARY KEY, object TEXT); INSERT INTO spawns SELECT icon, printf('GlobalObjectId_V1-2-%032x-%d-0', 7, icon) FROM items;";
        _folder.Database("1.db", Game + Spawns);
        Run(Spawns + "UPDATE spawns SET object = replace(object, '-1003-', '-77-');");
        Assert.Empty(_changes);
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
        Compare("1", "2");
        Assert.Equal(
            [
                "The table pets is gone (1 row before).",
                "Column missing from monsters: is_boss (a value in 1 of 2 rows)",
            ],
            Problems()
        );
        Assert.Equal(["config: 1, 0, 0", "config.seasons: 1, 0, 0", "monsters: 1, 0, 0"], Tables());
        Assert.Equal("changed: position.x: 1.5, now 7", Shown("monsters/bear"));
        Assert.Equal("changed: value: 50, now 60", Shown("config/max_level"));
    }

    [Fact]
    public void LinksTextsThatNameAChangedRecord()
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
        Assert.Equal(
            [
                "items/item:3 docs/guide.md:1",
                "items/item:6 docs/guide.md:2",
                "items/item:7 docs/guide.md:3",
            ],
            _changes
                .SelectMany(change =>
                    change.Places.Select(place => $"{change.Name} {place.Source}:{place.Where}")
                )
                .Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public void LinksRareWordsAndOldNumbersAsGuesses()
    {
        const string Old =
            "UPDATE items SET name = 'Dreg', damage = 835.8672 WHERE id = 'item:3'; UPDATE items SET name = 'Common' WHERE id = 'item:4';";
        _folder.Database("1.db", Game + Old);
        _folder.Write(
            "docs/guide.md",
            "Dreg hits for 835.87.\nNot 1835.87 or Dregs.\nCommon\nCommon\nCommon\nCommon\n"
        );
        Run(
            Old
                + "UPDATE items SET name = 'Thane', damage = 9 WHERE id = 'item:3'; UPDATE items SET damage = 9 WHERE id = 'item:4';",
            """text = { files = ["docs/*.md"] }"""
        );
        Assert.Equal(
            ["items/item:3 MayName 1", "items/item:3 OldValue 1 (835.87)"],
            _changes.SelectMany(change =>
                change.Places.Select(place => $"{change.Name} {place.Kind} {place.Where}")
            )
        );
    }

    [Fact]
    public void NamesWhatNeitherBuildFills()
    {
        const string Empty = "UPDATE portals SET is_template = 0; CREATE TABLE pets(id TEXT);";
        _folder.Database("1.db", Game + Empty);
        Run(Empty + "UPDATE items SET damage = 9 WHERE id = 'item:3';");
        Assert.Equal(["pets has no rows", "portals: is_template"], _found.NeverFilled);
    }

    [Fact]
    public void ReportsAKeyThatDoesNotTellRowsApart()
    {
        Run("UPDATE drops SET chance = 0.4 WHERE rowid = 1;", "data.keys.drops = [\"chance\"]");
        Assert.StartsWith(
            "The key chance from diffodil.toml doesn't tell the rows of drops apart",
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
    public void RefusesARuleThatFitsNothing(string toml) =>
        Assert.Throws<UserErrorException>(() =>
            Run("UPDATE items SET damage = 1 WHERE id = 'item:3';", toml)
        );

    [Fact]
    public void RefusesDataThatShowsNothing()
    {
        _folder.Write("empty.db", "");
        _folder.Write("broken.json", "[{ \"id\": 1 ");
        _folder.Database("tables.db", "CREATE TABLE items(id TEXT);");
        Directory.CreateDirectory(_folder.At("nothing"));
        _folder.Write("half.json", """[{ "id": "a", "name": "\ud83d" }]""");
        _folder.Write("twice/gear.json", """{ "weapons": [{ "id": "a" }] }""");
        _folder.Write("twice/gear.weapons.json", """[{ "id": "b" }]""");
        foreach (
            string path in new[]
            {
                "missing.db",
                "empty.db",
                "broken.json",
                "tables.db",
                "nothing",
                "half.json",
                "twice",
            }
        )
            Assert.Throws<UserErrorException>(() => Compare("1.db", path));
    }

    [Fact]
    public void SeesTheSmallestChangeOfALargeWholeNumber()
    {
        _folder.Write("1.json", """[{ "id": "a", "price": 2000000, "asset": 9007199254740992 }]""");
        _folder.Write("2.json", """[{ "id": "a", "price": 2000001, "asset": 9007199254740993 }]""");
        // A table is named after its file, so both builds need the same name.
        foreach (string build in new[] { "1", "2" })
        {
            Directory.CreateDirectory(_folder.At("whole", build));
            File.Move(_folder.At($"{build}.json"), _folder.At("whole", build, "shop.json"));
        }

        Compare("whole/1", "whole/2");
        Assert.Equal(
            "changed: price: 2000000, now 2000001\nasset: 9007199254740992, now 9007199254740993",
            Shown("shop/a")
        );
    }

    /// <summary>An ignored table can be larger than all others together.</summary>
    [Fact]
    public void DoesNotKeepTheRowsOfAnIgnoredTable()
    {
        _folder.Write("json/big.json", "\ufeff \n[{ \"id\": 1, \"place\": { \"x\": 2 } }]");
        _folder.Write("json/shop.json", """{ "open": true, "items": [{ "id": "a" }] }""");
        foreach (var build in new[] { "json", "1.db" })
        {
            var tables = DataBuild
                .Read(_folder.At(build), new TableFactory(_ => false))
                .Tables.Values;
            Assert.All(tables, table => Assert.Empty(table.Rows));
            Assert.All(tables, table => Assert.True(table.HasRows));
        }

        // A rule can still name its columns.
        Assert.Equal(
            ["id", "place.x"],
            DataBuild.Read(_folder.At("json"), new TableFactory(_ => false)).Tables["big"].Columns
        );
        Assert.Equal(
            ["shop", "shop.items"],
            DataBuild
                .Read(_folder.At("json"), new TableFactory(name => name != "big"))
                .Tables.Values.Where(table => table.Rows.Count > 0)
                .Select(table => table.Name)
                .Order(StringComparer.Ordinal)
        );
    }
}
