using Diffodil.Comparison;
using Diffodil.Projects;
using Diffodil.Results;

namespace Diffodil.Tests;

public sealed class CodeComparisonTests : IDisposable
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

    public CodeComparisonTests()
    {
        Compile("1", Old);
        Compile("2", New);
    }

    public void Dispose() => _folder.Dispose();

    private void Compile(string build, string source) =>
        _folder.Compile($"builds/{build}", "Assembly-CSharp", source);

    private Result Run(string toml = "")
    {
        var project = ProjectFile.Read(
            _folder.Write(ProjectFile.FileName, $"game.store = \"builds\"\n{toml}")
        );
        return Checker.Run(project, new CheckOptions("1", "2"));
    }

    /// <summary>The places that depend on a member, as "kind source where".</summary>
    private static string[] Places(Result result, string name) =>
        [
            .. result
                .Changes.Single(change => change.Name == name)
                .Places.Select(place => $"{place.Kind} {place.Source} {place.Where}".TrimEnd()),
        ];

    private static string[] Names(Result result, bool linked) =>
        [
            .. result
                .Changes.Where(change => change.IsLinked == linked)
                .Select(change => change.Name)
                .Order(StringComparer.Ordinal),
        ];

    private static string Text(Result result, string name) =>
        result.Changes.Single(change => change.Name == name).Text;

    [Fact]
    public void NamesEachChangedMemberWithItsDiff()
    {
        var result = Run();
        Assert.Equal(
            [
                "Player.Bag.Slots",
                "Player.Damage",
                "Player.Mana",
                "Player.Tick",
                "Player.UserCode_CmdFish__Int32",
                "Player.secret",
                "Table.Rows",
            ],
            Names(result, linked: false)
        );
        Assert.Contains(
            "-\treturn level * 3;\n+\treturn level * 4;",
            Text(result, "Player.Damage"),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void LeavesOutLinesThatOnlyMovedToTheRight()
    {
        const string Body =
            "System.Console.Write(1); System.Console.Write(2); System.Console.Write(3);";
        Compile("1", $"public class Guild {{ public void Invite(bool open) {{ {Body} }} }}");
        Compile(
            "2",
            $"public class Guild {{ public void Invite(bool open) {{ if (open) {{ {Body} }} }} }}"
        );
        string diff = Text(Run(), "Guild.Invite");
        Assert.Contains("+\tif (open)", diff, StringComparison.Ordinal);
        Assert.Contains(" \t\tConsole.Write(1);", diff, StringComparison.Ordinal);
    }

    [Fact]
    public void ReportsANewTypeOnce()
    {
        Compile("2", Old + "public class Fresh { public int One; public int Two() => 2; }");
        var change = Assert.Single(Run().Changes);
        Assert.Equal(("Fresh", "new"), (change.Name, change.What));
        Assert.Contains("+public int One;", change.Text, StringComparison.Ordinal);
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
        var result = Run("""mods = { files = ["mods/*.dll"] }""");
        Assert.Equal(
            ["Player.Damage", "Player.Mana", "Player.Tick", "Player.secret"],
            Names(result, linked: true)
        );
        Assert.Equal(["Patches Mod.dll TickPatch.Postfix"], Places(result, "Player.Tick"));
        // Other.Damage calls the overload that stayed the same.
        Assert.Equal(["Calls Mod.dll Use.Later"], Places(result, "Player.Damage"));
        Assert.Equal(["Reads Mod.dll Use.Read"], Places(result, "Player.Mana"));
        Assert.Equal(["NamedInString Mod.dll Use.Secret"], Places(result, "Player.secret"));
    }

    [Fact]
    public void FindsMembersWhoseTypeIsInTheTextOrATypeArgument()
    {
        string harmony = _folder.Compile("loader", "0Harmony", HarmonyStub.Source);
        _folder.Compile(
            "mods",
            "Mod",
            """
            using HarmonyLib;
            class Use
            {
                object Text() => AccessTools.Method("Player:Tick");
                object Nested() => AccessTools.Method("Player+Bag:Slots");
                object Argument() => AccessTools.FieldRefAccess<Player, int>("secret");
            }
            """,
            _folder.At("builds", "1", "Assembly-CSharp.dll"),
            harmony
        );
        var result = Run("""mods = { files = ["mods/*.dll"] }""");
        Assert.Equal(["NamedInString Mod.dll Use.Text"], Places(result, "Player.Tick"));
        Assert.Equal(["NamedInString Mod.dll Use.Nested"], Places(result, "Player.Bag.Slots"));
        Assert.Equal(["NamedInString Mod.dll Use.Argument"], Places(result, "Player.secret"));
    }

    [Fact]
    public void LinksAModThatReadsWhatAChangedMethodWrites()
    {
        static string Shop(int factor) =>
            $"public class Shop {{ public int Tag; public int Busy; public void Label() {{ Tag = {factor}; Busy = {factor}; }} "
            + string.Concat(Enumerable.Range(0, 9).Select(index => $"int Use{index}() => Busy; "))
            + "}";
        Compile("1", Shop(1));
        Compile("2", Shop(2));
        _folder.Compile(
            "mods",
            "Mod",
            "class Reader { int Read(Shop shop) => shop.Tag; int Other(Shop shop) => shop.Busy; }",
            _folder.At("builds", "1", "Assembly-CSharp.dll")
        );
        // Ten methods use Busy, so it says nothing.
        Assert.Equal(
            ["SharesField Mod.dll Reader.Read through Shop.Tag"],
            Places(Run("""mods = { files = ["mods/*.dll"] }"""), "Shop.Label")
        );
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
        var result = Run(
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
        Assert.Empty(result.DeadLinks);
        Assert.Equal(
            ["Structured code/page.py 2 (player.damage)", "Structured facts.json player.damage"],
            Places(result, "Player.Damage")
        );
    }

    [Fact]
    public void FindsEveryTagInALine()
    {
        _folder.Write(
            "facts.json",
            """
            [
              { "id": "player", "type": "Player", "member": "Mana" },
              { "id": "player.damage", "type": "Player", "member": "Damage" },
              { "id": "player.tick", "type": "Player", "member": "Tick" },
              { "id": "table", "type": "Table", "member": "Rows" }
            ]
            """
        );
        _folder.Write(
            "docs/a.md",
            """
            `fact:player.damage` and (fact:player.tick), fact: table.
            [fact:player.damage] <!-- fact:player-->
            fact:player.gone fact:player.damages fact:table_2
            """
        );
        var result = Run(
            """
            text = { files = ["docs/*.md"] }
            structured = [{ files = ["facts.json"], id = "id", tag = "fact:" }]
            """
        );
        string[] Lines(string name) =>
            [
                .. Places(result, name)
                    .Where(place => place.Contains("a.md", StringComparison.Ordinal)),
            ];
        Assert.Equal(
            ["Structured docs/a.md 1 (player.damage)", "Structured docs/a.md 2 (player.damage)"],
            Lines("Player.Damage")
        );
        Assert.Equal(["Structured docs/a.md 1 (player.tick)"], Lines("Player.Tick"));
        Assert.Equal(["Structured docs/a.md 1 (table)"], Lines("Table.Rows"));
        Assert.Equal(["Structured docs/a.md 2 (player)"], Lines("Player.Mana"));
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
        var result = Run("""text = { files = ["docs/**/*.ts"] }""");
        Assert.Empty(result.DeadLinks);
        Assert.Equal(["Citation docs/a.ts 1"], Places(result, "Player.Damage"));
        Assert.Equal(["Citation docs/a.ts 1"], Places(result, "Player.UserCode_CmdFish__Int32"));
        Assert.Equal(["Citation docs/a.ts 2"], Places(result, "Player.Bag.Slots"));
        // The key of a text table stands for the table.
        Assert.Equal(["Citation docs/a.ts 2"], Places(result, "Table.Rows"));
        Assert.Equal(["Mention docs/a.ts 3"], Places(result, "Player.Mana"));
        Assert.Equal(["Player.Tick", "Player.secret"], Names(result, linked: false));
    }

    [Fact]
    public void LinksAClassWithoutAMemberAsAGuess()
    {
        _folder.Write(
            "docs/a.md",
            "`Player` is the hero.\nA Player walks. `Nobody` and `player` mean nothing.\n"
        );
        _folder.Write("docs/b.cs", "/// <see cref=\"Player\"/>\n// `Player` has Player.Mana\n");
        var result = Run("""text = { files = ["docs/*"] }""");
        Assert.Equal(
            ["NamesType docs/a.md 1", "NamesType docs/b.cs 1", "NamesType docs/b.cs 2"],
            Places(result, "Player.Damage")
        );
        // The second file says exactly what it depends on here.
        Assert.Equal(
            ["Mention docs/b.cs 2", "NamesType docs/a.md 1"],
            Places(result, "Player.Mana")
        );
        // A class inside of it is another class.
        Assert.Empty(Places(result, "Player.Bag.Slots"));
    }

    [Fact]
    public void AcceptsACitationOfWhatOnlyTheNewBuildHas()
    {
        Compile("2", New.Replace("Tick()", "Tock()", StringComparison.Ordinal));
        _folder.Write("docs/a.md", "Source: server-scripts/Player.cs:Tock\n");
        var result = Run("""text = { files = ["docs/*.md"] }""");
        Assert.Empty(result.DeadLinks);
        Assert.Equal(["Player.Tock"], Names(result, linked: true));
    }

    [Theory]
    [InlineData("server-scripts/Player.cs:Gone", "Player.cs:Gone")]
    [InlineData("server-scripts/Player.cs:120", "Player.cs:120")]
    [InlineData("server-scripts/Player.cs", "Player.cs without a member")]
    [InlineData("server-scripts/Nobody.cs:Damage", "Nobody.cs:Damage")]
    public void ReportsACitationThatNamesNoMember(string citation, string target)
    {
        _folder.Write(
            "docs/a.md",
            $"Source: {citation}\nPlain text about Player.Gone and Nobody.cs:Damage2.\n"
        );
        Assert.Equal(
            [$"{target} in docs/a.md:1"],
            Run("""text = { files = ["docs/*.md"] }""").DeadLinks
        );
    }

    [Fact]
    public void ReportsAStructuredEntryThatNamesNoMember()
    {
        _folder.Write("facts.json", """[{ "type": "Player", "member": "Gone" }]""");
        Assert.Single(Run("structured = [{ files = [\"facts.json\"] }]").DeadLinks);
    }

    [Theory]
    [InlineData("""text = { files = ["nothing/*.md"] }""", "nothing/*.md")]
    [InlineData("""text = { files = ["/elsewhere/*.md"] }""", "outside the root")]
    [InlineData("""texts = { files = ["diffodil.toml"] }""", "It can have root, game, mods, text")]
    [InlineData("""text = { files = ["docs\guide.md"] }""", "single quotes")]
    public void RefusesAFileThatWouldHideLinks(string toml, string message) =>
        Assert.Contains(
            message,
            Assert.Throws<UserErrorException>(() => Run(toml)).Message,
            StringComparison.Ordinal
        );

    [Fact]
    public void AcceptsAnAbsolutePathInsideTheRoot()
    {
        string path = _folder.Write("docs/a.md", "See Player.Mana.").Replace('\\', '/');
        Assert.Equal(
            ["Mention docs/a.md 1"],
            Places(Run($"text = {{ files = [\"{path}\"] }}"), "Player.Mana")
        );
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
