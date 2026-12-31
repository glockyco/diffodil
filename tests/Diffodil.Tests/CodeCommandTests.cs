using System.Text.Json;
using Diffodil.Comparison;

namespace Diffodil.Tests;

public sealed class CodeCommandTests : IDisposable
{
    private const string Old = """
        namespace Mirror { public class NetworkBehaviour { } }
        public class Player : Mirror.NetworkBehaviour
        {
            public int Mana = 10;
            private int secret = 1;
            public int Damage(int level) => level * 3;
            public int Damage(float level) => 1;
            public void CmdFish(int pond) { System.Console.Write("send"); }
            protected void UserCode_CmdFish__Int32(int pond) { System.Console.Write("fish"); }
            private void Tick() { System.Console.Write(1); }
            public class Bag { public int Slots() => 5; }
        }
        public class Table { public static string[] Rows = { "loot", "All loot" }; }
        public class Quiet { public int Same() => 1; }
        public class Assembly_CSharp__SFR { public static void Register() { System.Console.Write(1); } }
        """;

    private static readonly string New = Old.Replace(
            "level * 3",
            "level * 4",
            StringComparison.Ordinal
        )
        .Replace("Mana = 10", "Mana = 12", StringComparison.Ordinal)
        .Replace("secret = 1", "secret = 2", StringComparison.Ordinal)
        .Replace("\"fish\"", "\"carp\"", StringComparison.Ordinal)
        .Replace(
            "Write(1); }\n    public class Bag",
            "Write(2); }\n    public class Bag",
            StringComparison.Ordinal
        )
        .Replace("All loot", "Any loot", StringComparison.Ordinal)
        .Replace("=> 5", "=> 6", StringComparison.Ordinal)
        .Replace(
            "Register() { System.Console.Write(1)",
            "Register() { System.Console.Write(2)",
            StringComparison.Ordinal
        );

    private readonly TestFolder _folder = new();

    public CodeCommandTests()
    {
        _folder.Compile("builds/1", "Assembly-CSharp", Old);
        _folder.Compile("builds/2", "Assembly-CSharp", New);
    }

    public void Dispose() => _folder.Dispose();

    private int Run(params string[] more) =>
        Commands
            .Create()
            .Parse([
                "code",
                _folder.At("builds", "1"),
                _folder.At("builds", "2"),
                "--out",
                _folder.At("out"),
                .. more,
            ])
            .Invoke();

    private JsonElement Report() =>
        JsonDocument.Parse(File.ReadAllText(_folder.At("out", "report.json"))).RootElement;

    /// <summary>The places that depend on a member, as "kind source where".</summary>
    private string[] Places(string type, string name) =>
        [
            .. Report()
                .GetProperty("linked")
                .EnumerateArray()
                .Where(group =>
                    group.GetProperty("type").GetString() == type
                    && group.GetProperty("name").GetString() == name
                )
                .SelectMany(group => group.GetProperty("places").EnumerateArray())
                .Select(place =>
                    $"{place.GetProperty("kind")} {place.GetProperty("source")} {place.GetProperty("where")}".TrimEnd()
                ),
        ];

    private string[] Names(string list) =>
        [
            .. Report()
                .GetProperty(list)
                .EnumerateArray()
                .Select(group => $"{group.GetProperty("type")}.{group.GetProperty("name")}"),
        ];

    private void Links(string toml) => _folder.Write("links.toml", toml);

    [Fact]
    public void WritesAReportThatGitIgnores()
    {
        Assert.Equal(0, Run());
        Assert.Equal(
            [
                "Player.Damage",
                "Player.Mana",
                "Player.Tick",
                "Player.UserCode_CmdFish__Int32",
                "Player.secret",
                "Player.Bag.Slots",
                "Table.Rows",
            ],
            Names("other")
        );
        Assert.Equal("*\n", File.ReadAllText(_folder.At("out", ".gitignore")));
        Assert.Contains(
            "+\treturn level * 4;",
            File.ReadAllText(_folder.At("out", "diffs", "Player.diff")),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void LeavesOutLinesThatOnlyMovedToTheRight()
    {
        const string Body =
            "System.Console.Write(1); System.Console.Write(2); System.Console.Write(3);";
        _folder.Compile(
            "builds/1",
            "Assembly-CSharp",
            $"public class Guild {{ public void Invite(bool open) {{ {Body} }} }}"
        );
        _folder.Compile(
            "builds/2",
            "Assembly-CSharp",
            $"public class Guild {{ public void Invite(bool open) {{ if (open) {{ {Body} }} }} }}"
        );
        Assert.Equal(0, Run());
        string diff = File.ReadAllText(_folder.At("out", "diffs", "Guild.diff"));
        Assert.Contains("+\tif (open)", diff, StringComparison.Ordinal);
        Assert.DoesNotContain("-\tSystem.Console", diff, StringComparison.Ordinal);
        Assert.DoesNotContain("+\t\tConsole.Write", diff, StringComparison.Ordinal);
    }

    [Fact]
    public void FindsWhatAModUsesPatchesAndNamesInStrings()
    {
        string harmony = _folder.Compile("loader", "0Harmony", HarmonyStub.Source);
        _folder.Compile(
            "mods",
            "Mod",
            """
            using System; using HarmonyLib;
            class Use
            {
                int Read(Player player) => player.Mana;
                Func<int> Later(Player player) => () => player.Damage(2);
                object Secret() => AccessTools.Field(typeof(Player), "secret");
            }
            class Other { int Damage(Player player) => player.Damage(2f); }
            [HarmonyPatch(typeof(Player), "Tick")] class TickPatch { static void Postfix() { } }
            """,
            _folder.At("builds", "1", "Assembly-CSharp.dll"),
            harmony
        );
        Links("""mods = { files = ["mods/*.dll"] }""");
        Assert.Equal(0, Run("--links", _folder.At("links.toml")));
        Assert.Equal(
            ["Player.Tick", "Player.Damage", "Player.Mana", "Player.secret"],
            Names("linked")
        );
        Assert.Equal(["patches Mod.dll TickPatch.Postfix"], Places("Player", "Tick"));
        // Other.Damage calls the overload that stayed the same.
        Assert.Equal(["calls Mod.dll Use.Later"], Places("Player", "Damage"));
        Assert.Equal(["reads Mod.dll Use.Read"], Places("Player", "Mana"));
        Assert.Equal(["namedInString Mod.dll Use.Secret"], Places("Player", "secret"));
    }

    [Fact]
    public void ReadsStructuredFilesAndTheUsesOfTheirEntries()
    {
        _folder.Write(
            "facts.json",
            """
            { "facts": [
              { "id": "player.damage", "type": "Player", "method": "Damage", "variants": ["main"] },
              { "id": "player.beta", "type": "Player", "method": "Beta", "variants": ["playtest"] }
            ] }
            """
        );
        _folder.Write("code/page.py", "x = 1\n# code-fact: player.damage\n");
        Links(
            """
            text = { files = ["code/*.py"] }
            [[structured]]
            files = ["facts.json"]
            items = "facts"
            member = "method"
            id = "id"
            tag = "code-fact:"
            only = { variants = "main" }
            """
        );
        Assert.Equal(0, Run("--links", _folder.At("links.toml")));
        Assert.Equal(
            ["structured code/page.py 2 (player.damage)", "structured facts.json player.damage"],
            Places("Player", "Damage")
        );
    }

    [Fact]
    public void ReadsCitationsAndMentions()
    {
        _folder.Write(
            "docs/a.ts",
            """
            // Source: server-scripts/Player.cs:Damage,CmdFish
            //   Quiet.cs:Same, Player.cs:Bag, Table.cs:loot - more on the next line
            See Player.Mana and Player.Missing and player.damage.
            """
        );
        Links("""text = { files = ["docs/**/*.ts"] }""");
        Assert.Equal(0, Run("--links", _folder.At("links.toml")));
        Assert.Equal(["citation docs/a.ts 1"], Places("Player", "Damage"));
        Assert.Equal(["citation docs/a.ts 1"], Places("Player", "UserCode_CmdFish__Int32"));
        Assert.Equal(["citation docs/a.ts 2"], Places("Player.Bag", "Slots"));
        // The key of a text table stands for the table.
        Assert.Equal(["citation docs/a.ts 2"], Places("Table", "Rows"));
        Assert.Equal(["mention docs/a.ts 3"], Places("Player", "Mana"));
        Assert.Equal(["Player.Tick", "Player.secret"], Names("other"));
    }

    [Fact]
    public void AcceptsACitationOfWhatOnlyTheNewBuildHas()
    {
        _folder.Compile(
            "builds/2",
            "Assembly-CSharp",
            New.Replace("Tick()", "Tock()", StringComparison.Ordinal)
        );
        _folder.Write("docs/a.md", "Source: server-scripts/Player.cs:Tock\n");
        Links("""text = { files = ["docs/*.md"] }""");
        Assert.Equal(0, Run("--links", _folder.At("links.toml")));
        Assert.Equal(["Player.Tock"], Names("linked"));
    }

    [Theory]
    [InlineData("server-scripts/Player.cs:Gone", "Player.cs:Gone")]
    [InlineData("server-scripts/Player.cs:120", "Player.cs:120")]
    [InlineData("server-scripts/Player.cs", "Player.cs without a member")]
    [InlineData("server-scripts/Nobody.cs:Damage", "Nobody.cs:Damage")]
    public void FailsForACitationThatNamesNoMember(string citation, string target)
    {
        _folder.Write(
            "docs/a.md",
            $"Source: {citation}\nPlain text about Player.Gone and Nobody.cs:Damage2.\n"
        );
        Links("""text = { files = ["docs/*.md"] }""");
        Assert.Equal(1, Run("--links", _folder.At("links.toml")));
        var dead = Assert.Single(Report().GetProperty("dead").EnumerateArray());
        Assert.Equal(target, dead.GetProperty("target").GetString());
        Assert.Contains(
            $"docs/a.md:1 names {target}",
            File.ReadAllText(_folder.At("out", "report.md")),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void FailsForAStructuredEntryThatNamesNoMember()
    {
        _folder.Write("facts.json", """[{ "type": "Player", "member": "Gone" }]""");
        Links("structured = [{ files = [\"facts.json\"] }]");
        Assert.Equal(1, Run("--links", _folder.At("links.toml")));
    }

    [Theory]
    [InlineData("""text = { files = ["nothing/*.md"] }""")]
    [InlineData("""texts = { files = ["links.toml"] }""")]
    public void RefusesALinksFileThatWouldFindNothing(string toml)
    {
        Links(toml);
        Assert.Equal(2, Run("--links", _folder.At("links.toml")));
    }

    [Fact]
    public void KnowsMirrorCodeByItsSourceNameAndSkipsUnityRegistration()
    {
        using Managed.MonoReader reader = new(_folder.At("builds", "1", "Assembly-CSharp.dll"));
        MemberCatalog catalog = new([.. reader.ReadMembers()]);
        Assert.Equal(
            ["CmdFish", "UserCode_CmdFish__Int32"],
            catalog.Find("Player", "CmdFish").Select(member => member.Key.Name)
        );
        Assert.False(catalog.HasType("Assembly_CSharp__SFR"));
    }
}
