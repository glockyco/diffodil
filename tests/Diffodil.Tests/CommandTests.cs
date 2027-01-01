using Diffodil.Builds;
using Diffodil.Projects;
using Diffodil.Results;

namespace Diffodil.Tests;

/// <summary>Runs the commands as an agent does, for an invented game in an invented Steam folder.</summary>
[Collection(nameof(CommandTests))]
public sealed class CommandTests : IDisposable
{
    private const string Game = """
        public class Shop
        {
            public string Price(int coins) => coins + " coins";
            public int Stock = 3;
            public void Open() { System.Console.Write("open"); }
        }
        """;

    private const string Exported =
        "CREATE TABLE items(id TEXT PRIMARY KEY, name TEXT, price INTEGER); INSERT INTO items VALUES ('bell', 'Tin Bell', 5), ('cap', 'Moss Cap', 3), ('oar', 'Long Oar', 9);";

    private readonly TestFolder _folder = new();

    public CommandTests()
    {
        Environment.SetEnvironmentVariable(Steam.FolderVariable, _folder.At("steam"));
        Update("100", Game, Exported);
        string harmony = _folder.Compile(
            "steam/steamapps/common/Marsh/BepInEx/core",
            "0Harmony",
            HarmonyStub.Source
        );
        _folder.Compile(
            "project/mods/PriceTag/bin/Release",
            "PriceTag",
            """
            using HarmonyLib;
            [HarmonyPatch(typeof(Shop), "Price")] class PricePatch { static void Postfix(int coins) { } }
            """,
            Installed,
            harmony
        );
        _folder.Write(
            "project/docs/shop.md",
            "Shop.Price writes the coins.\nThe Moss Cap costs 3.\n"
        );
    }

    private string Installed =>
        _folder.At("steam/steamapps/common/Marsh/Marsh_Data/Managed/Assembly-CSharp.dll");

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(Steam.FolderVariable, null);
        _folder.Dispose();
    }

    /// <summary>Installs a build of the game and exports its data.</summary>
    private void Update(string build, string code, string data)
    {
        _folder.Compile("steam/steamapps/common/Marsh/Marsh_Data/Managed", "Assembly-CSharp", code);
        _folder.Write(
            "steam/steamapps/appmanifest_42.acf",
            $$"""
            "AppState"
            {
            	"appid"		"42"
            	"name"		"Marsh"
            	"installdir"		"Marsh"
            	"StateFlags"		"4"
            	"buildid"		"{{build}}"
            }
            """
        );
        Directory.CreateDirectory(_folder.At("project", "exports"));
        _folder.Database($"project/exports/{build}.sqlite", data);
    }

    private (int Exit, string Output) Run(params string[] arguments)
    {
        using StringWriter output = new();
        var (console, errors) = (Console.Out, Console.Error);
        try
        {
            Console.SetOut(output);
            Console.SetError(output);
            int exit = Commands.Run([.. arguments, "--project", _folder.At("project")]);
            return (exit, output.ToString());
        }
        finally
        {
            Console.SetOut(console);
            Console.SetError(errors);
        }
    }

    private string Expect(int exit, params string[] arguments)
    {
        var result = Run(arguments);
        Assert.True(exit == result.Exit, result.Output);
        return result.Output;
    }

    private string Init() => Expect(0, "init", "--store", "../builds");

    private void UpdateWithChanges() =>
        Update(
            "200",
            Game.Replace(
                    "Price(int coins) => coins",
                    "Price(int gold) => gold",
                    StringComparison.Ordinal
                )
                .Replace("Stock = 3", "Stock = 4", StringComparison.Ordinal),
            Exported + "UPDATE items SET price = 4 WHERE id = 'cap';"
        );

    [Fact]
    public void WritesAFileFromWhatTheProjectHolds()
    {
        string answer = Init();
        Assert.Equal(
            """
            # What Diffodil compares after an update of the game. `diffodil guide` explains every key.
            [game]
            app = 42 # Marsh in Steam
            store = "../builds"

            # Built mods.
            [mods]
            files = [
              "mods/*/bin/Release/*.dll",
            ]

            # Texts and code that name the game's code or its items, characters and places.
            [text]
            files = [
              "docs/**/*.md",
            ]

            # The game's data that you extract from each build, as a SQLite file or a folder of JSON files.
            [data]
            export = "exports/{build}.sqlite"

            """,
            File.ReadAllText(_folder.At("project", ProjectFile.FileName))
        );
        Assert.Contains(
            "docs/**/*.md (files: 1, with names from the game's code: 1",
            answer,
            StringComparison.Ordinal
        );
        Assert.True(File.Exists(_folder.At("builds", "100", "Assembly-CSharp.dll")));
        // It never replaces a file that somebody may have edited.
        Assert.Contains("already exists", Expect(2, "init"), StringComparison.Ordinal);
    }

    [Fact]
    public void FindsAnExportOfJsonFiles()
    {
        File.Delete(_folder.At("project/exports/100.sqlite"));
        _folder.Write("project/data/100/items.json", "[]");
        _folder.Write("project/data/100/shops.json", "[]");
        Assert.Contains("Data: data/{build} (builds: 100).", Init(), StringComparison.Ordinal);
    }

    [Fact]
    public void ListsTheGamesWhenItCannotTellWhichOneIsMeant()
    {
        _folder.Write(
            "steam/steamapps/appmanifest_43.acf",
            File.ReadAllText(_folder.At("steam/steamapps/appmanifest_42.acf"))
                .Replace("42", "43", StringComparison.Ordinal)
                .Replace("Marsh", "Dune", StringComparison.Ordinal)
        );
        _folder.Compile("steam/steamapps/common/Dune/Dune_Data/Managed", "Assembly-CSharp", Game);
        string answer = Expect(2, "init");
        Assert.Contains("42  Marsh", answer, StringComparison.Ordinal);
        Assert.Contains("43  Dune", answer, StringComparison.Ordinal);
        Assert.Contains(
            "no installed game Swamp here",
            Expect(2, "init", "--game", "Swamp"),
            StringComparison.Ordinal
        );
        Expect(0, "init", "--game", "marsh", "--store", "../builds");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FindsCodeThatIsNotInAssemblyCSharp(bool hasMain)
    {
        const string Managed = "steam/steamapps/common/Marsh/Marsh_Data/Managed";
        File.Delete(Installed);
        if (hasMain)
            _folder.Compile(Managed, "Assembly-CSharp", "");
        _folder.Write($"{Managed}/UnityEngine.dll", "");
        string code = _folder.Compile(Managed, "assembly_marsh", Game);
        _folder.Compile(Managed, "SomeLibrary", "public class Helper { }");
        File.Delete(_folder.At("project/mods/PriceTag/bin/Release/PriceTag.dll"));
        _folder.Compile(
            "project/mods/Sign/bin/Release",
            "Sign",
            "class Sign { string Text() => new Shop().Price(1); }",
            code
        );
        _folder.Compile(
            Managed,
            "Bog.Other",
            $"public class Large {{ string Text = \"{new string('x', 5000)}\"; }}"
        );
        string first = Init();
        Assert.Contains("more code in Bog.Other than in these", first, StringComparison.Ordinal);
        Assert.Contains("also in assembly_marsh,", first, StringComparison.Ordinal);
        Assert.Contains("mods/*/bin/Release/*.dll", first, StringComparison.Ordinal);
        Assert.Contains(
            "assemblies = [\"assembly_marsh\"]",
            File.ReadAllText(_folder.At("project", ProjectFile.FileName)),
            StringComparison.Ordinal
        );

        UpdateWithChanges();
        File.Move(Installed, code, overwrite: true);
        _folder.Compile(
            Managed,
            "assembly_marsh",
            Game.Replace("string Price(", "string Cost(", StringComparison.Ordinal)
        );
        if (hasMain)
            _folder.Compile(Managed, "Assembly-CSharp", "");
        string answer = Expect(0, "check");
        Assert.Contains("Shop.Price", answer, StringComparison.Ordinal);
        Assert.Contains("Sign.dll", answer, StringComparison.Ordinal);
    }

    [Fact]
    public void AsksAboutLargerAssembliesWithoutTheNameOfTheGame()
    {
        const string Managed = "steam/steamapps/common/Marsh/Marsh_Data/Managed";
        File.Delete(Installed);
        _folder.Write($"{Managed}/UnityEngine.dll", "");
        _folder.Compile(Managed, "Bog.Other", Game);
        string answer = Init();
        Assert.Contains("more code in Bog.Other than", answer, StringComparison.Ordinal);
        Assert.Contains("NOT SAVED", answer, StringComparison.Ordinal);
        string path = _folder.At("project", ProjectFile.FileName);
        File.WriteAllText(
            path,
            File.ReadAllText(path)
                .Replace(
                    "app = 42",
                    "assemblies = [\"Bog.Other\"]\napp = 42",
                    StringComparison.Ordinal
                )
        );
        Assert.Contains("Saved build 100", Expect(0, "keep"), StringComparison.Ordinal);
    }

    [Fact]
    public void RemindsOldProjectsOfCodeInAnotherAssembly()
    {
        Init();
        UpdateWithChanges();
        _folder.Compile(
            "steam/steamapps/common/Marsh/Marsh_Data/Managed",
            "Marsh.Core",
            "public class Extra { }"
        );
        Assert.Contains(
            "The code in Marsh.Core was not",
            Expect(0, "check"),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void FindsAGameInAFolderOfItsOwn()
    {
        string game = _folder.At("steam/steamapps/common/Marsh");
        Directory.Move(Path.Combine(game, "Marsh_Data"), _folder.At("moved"));
        Directory.CreateDirectory(Path.Combine(game, "Windows"));
        Directory.Move(_folder.At("moved"), Path.Combine(game, "Windows", "Marsh_Data"));
        // Windows would take this for the data of a game.
        Directory.CreateDirectory(Path.Combine(game, "Windows", "extra_Data"));
        Assert.Contains(
            "game in the folder Windows",
            Expect(2, "init", "--game", "Marsh"),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "folder Windows",
            Expect(0, "init", "--store", "../builds", "--game", Path.Combine(game, "Windows")),
            StringComparison.Ordinal
        );
        Assert.Contains("already in", Expect(0, "keep"), StringComparison.Ordinal);
    }

    [Fact]
    public void ComparesCopiesOfAGameWithoutSteam()
    {
        _folder.Compile("copies/101/Dune_Data/Managed", "Assembly-CSharp", Game);
        _folder.Compile(
            "copies/102/Dune_Data/Managed",
            "Assembly-CSharp",
            Game + " public class Added { }"
        );
        _folder.Write("project/diffodil.toml", "[game]\nstore = \"../copies\"\n");
        string answer = Expect(0, "check");
        Assert.Contains("101", answer, StringComparison.Ordinal);
        Assert.Contains("102", answer, StringComparison.Ordinal);
        Assert.Contains("Added", answer, StringComparison.Ordinal);
        Assert.Contains("no game number", Expect(2, "keep"), StringComparison.Ordinal);
    }

    [Fact]
    public void FindsAGameOnceWhenItsLibraryHasTwoNames()
    {
        string link = _folder.At("link");
        Directory.CreateSymbolicLink(link, _folder.At("steam"));
        _folder.Write(
            "steam/steamapps/libraryfolders.vdf",
            $"\"libraryfolders\"\n{{\n\t\"path\"\t\t\"{link.Replace("\\", "\\\\", StringComparison.Ordinal)}\"\n}}\n"
        );
        Assert.Single(Steam.Games());
        Init();
    }

    [Fact]
    public void FollowsAnUpdateFromCheckToDone()
    {
        Init();
        string first = Expect(0, "check");
        Assert.Contains("Not checked:\n  Code and data", first, StringComparison.Ordinal);
        Assert.Contains("No problems: PriceTag.dll.", first, StringComparison.Ordinal);

        UpdateWithChanges();
        string answer = Expect(0, "check");
        Assert.Contains(
            "Marsh, build 100 to 200: 3 open changes, 2 linked to your files, 0 done.",
            answer,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "PriceTag.dll: 1 problem\n    patch PricePatch.Postfix: no parameter named coins in Shop.Price",
            answer,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Shop.Price +2 -2\n    patched in PriceTag.dll (PricePatch.Postfix)\n    mentioned in docs/shop.md:1",
            answer,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "items/cap (Moss Cap) changed: price: 3, now 4\n    mentioned in docs/shop.md:2",
            answer,
            StringComparison.Ordinal
        );
        Assert.Contains("  Shop: Stock +1 -1", answer, StringComparison.Ordinal);

        Assert.Contains(
            "2 changes",
            Expect(0, "done", "Shop.Price", "--note", "Renamed the parameter"),
            StringComparison.Ordinal
        );
        Assert.Contains("1 done", Expect(0, "check"), StringComparison.Ordinal);
        Assert.Contains(
            "Done: Renamed the parameter",
            Expect(0, "show", "Shop.Price"),
            StringComparison.Ordinal
        );
        Expect(0, "done", "--rest", "--note", "Nothing to do");
        // Everything is handled, so the next update is compared with build 200.
        Assert.Contains(
            "All changes up to build 200 are done",
            Expect(0, "check"),
            StringComparison.Ordinal
        );
        Update("300", Game, Exported);
        Assert.Contains(
            "build 200 to 300: 3 open changes",
            Expect(0, "check"),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void OpensAHandledChangeThatChangesAgain()
    {
        Init();
        UpdateWithChanges();
        Expect(0, "check");
        Expect(0, "done", "Shop.Price", "Shop.Stock", "--note", "Done");
        Update(
            "300",
            Game.Replace("Stock = 3", "Stock = 5", StringComparison.Ordinal),
            Exported + "UPDATE items SET price = 4 WHERE id = 'cap';"
        );
        // Build 100 stays the start, because the change of the cap is still open.
        string answer = Expect(0, "check");
        Assert.Contains("build 100 to 300: 2 open changes", answer, StringComparison.Ordinal);
        Assert.Contains("Shop.Stock", Expect(0, "show", "--not-linked"), StringComparison.Ordinal);
    }

    [Fact]
    public void KeepsOpenChangesWhenAnotherUpdateArrives()
    {
        Init();
        UpdateWithChanges();
        Expect(0, "check");
        Update("300", Game, Exported + "UPDATE items SET price = 4 WHERE id = 'cap';");
        Assert.Contains(
            "build 100 to 300: 1 open change,",
            Expect(0, "check"),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void ShowsWhatDidNotChange()
    {
        Init();
        UpdateWithChanges();
        Expect(0, "check");
        Assert.Contains(
            "=== Shop.Open: the same in builds 100 and 200\npublic void Open()",
            Expect(0, "show", "Shop.Open"),
            StringComparison.Ordinal
        );
        foreach (string name in new[] { "Tin Bell", "items/bell" })
            Assert.Contains(
                "the same in builds 100 and 200\nid: `bell`\nname: `Tin Bell`\nprice: 5",
                Expect(0, "show", name),
                StringComparison.Ordinal
            );
        Assert.Contains(
            "nothing named Shop.Gone",
            Expect(0, "show", "Shop.Gone"),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "+\treturn gold",
            Expect(0, "show", "PriceTag.dll"),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void TellsModsWithTheSameFileNameApart()
    {
        void Build(string loader, string more) =>
            _folder.Compile(
                $"project/mods/Tag/bin/Release/{loader}",
                "Tag",
                $"using HarmonyLib; public class Tag {{ public static string Run(Shop shop) => shop.Price(1); }} {more}",
                Installed,
                _folder.At("steam/steamapps/common/Marsh/BepInEx/core/0Harmony.dll")
            );
        Build("bepinex", "");
        Build(
            "lunaris",
            "[HarmonyPatch(typeof(Shop), \"Price\")] class TagPatch { static void Postfix(int coins) { } }"
        );
        _folder.Write(
            "project/diffodil.toml",
            "game = { app = 42, store = \"../builds\" }\nmods = { files = [\"mods/**/*.dll\"] }\ntext = { files = [\"docs/*.md\"] }\n"
        );
        Assert.Contains(
            "No problems: PriceTag.dll, bepinex/Tag.dll, lunaris/Tag.dll.",
            Expect(0, "check"),
            StringComparison.Ordinal
        );

        UpdateWithChanges();
        string answer = Expect(0, "check");
        Assert.Contains(
            "    called in bepinex/Tag.dll, lunaris/Tag.dll (Tag.Run)\n",
            answer,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "    patched in lunaris/Tag.dll (TagPatch.Postfix)\n",
            answer,
            StringComparison.Ordinal
        );
        Assert.Contains("  lunaris/Tag.dll: 1 problem\n", answer, StringComparison.Ordinal);
        Assert.Contains("No new problems: bepinex/Tag.dll.", answer, StringComparison.Ordinal);
        // The file name alone means both.
        string both = Expect(0, "show", "Tag.dll");
        Assert.Contains("=== bepinex/Tag.dll: checked", both, StringComparison.Ordinal);
        Assert.Contains("=== lunaris/Tag.dll: checked", both, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "bepinex/Tag.dll: checked",
            Expect(0, "show", "lunaris/Tag.dll"),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void CountsTheChangesInALine()
    {
        Init();
        Update(
            "200",
            Game.Replace("Stock = 3", "Stock = 4", StringComparison.Ordinal)
                .Replace("\"open\"", "\"opened\"", StringComparison.Ordinal)
                + "public class Bank { public int Vault; }",
            Exported
                + string.Concat(
                    Enumerable
                        .Range(0, 6)
                        .Select(index =>
                            $"INSERT INTO items VALUES ('n{index}', 'Reed {index}', 1);"
                        )
                )
        );
        string answer = Expect(0, "check");
        Assert.Contains("Not linked (9)", answer, StringComparison.Ordinal);
        Assert.Contains("  Shop (2): ", answer, StringComparison.Ordinal);
        Assert.Contains("  Bank: new", answer, StringComparison.Ordinal);
        Assert.Contains("  items (6): 6 new", answer, StringComparison.Ordinal);
    }

    [Fact]
    public void ChecksTheInstalledGameWhenItCannotBeSaved()
    {
        Init();
        string builds = _folder.At("builds");
        string config = _folder.At("project", ProjectFile.FileName);
        string text = File.ReadAllText(config);
        UpdateWithChanges();
        // A file where the builds belong stands for a folder that a sandbox protects.
        Directory.Move(builds, _folder.At("kept"));
        File.WriteAllText(builds, "");
        string answer = Expect(0, "check", "--from", "100=" + _folder.At("kept", "100"));
        Assert.Contains("build 100 to 200: 3 open changes", answer, StringComparison.Ordinal);
        Assert.Contains("Build 200 could not be saved", answer, StringComparison.Ordinal);
        Assert.Contains("diffodil keep", answer, StringComparison.Ordinal);
        Assert.Contains("return gold", Expect(0, "show", "Shop.Price"), StringComparison.Ordinal);
        string error = Expect(2, "keep");
        Assert.StartsWith("error: ", error, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", error, StringComparison.Ordinal);
        Assert.Equal(text, File.ReadAllText(config));
    }

    [Fact]
    public void TakesTheNumberOfTheInstalledBuild()
    {
        Init();
        UpdateWithChanges();
        Assert.Contains(
            "build 100 to 200: 3 open changes",
            Expect(0, "check", "--from", "100", "--to", "200"),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void CutsALongListOfFiles()
    {
        for (int index = 0; index < 9; index++)
            _folder.Write($"project/docs/note{index}.md", "Shop.Price\n");
        Init();
        UpdateWithChanges();
        string answer = Expect(0, "check");
        Assert.Contains(
            "    and 6 more: diffodil show Shop.Price",
            answer,
            StringComparison.Ordinal
        );
        Assert.Contains("docs/note8.md", Expect(0, "check", "--all"), StringComparison.Ordinal);
        Assert.Contains("docs/note8.md", Expect(0, "show", "Shop.Price"), StringComparison.Ordinal);
    }

    [Fact]
    public void EndsWithOneOnlyWhenAskedTo()
    {
        Init();
        UpdateWithChanges();
        Expect(1, "check", "--exit-code");
        Expect(0, "check");
        Assert.Contains("--help", Expect(2, "check", "--form", "100"), StringComparison.Ordinal);
        Assert.Contains(
            "only 100, 200",
            Expect(2, "check", "--from", "99"),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void KeepsAnswersShortAndSafe()
    {
        Init();
        string many = string.Concat(
            Enumerable
                .Range(0, 400)
                .Select(index => $"public class Creature{index} {{ public int Age = {{0}}; }}\n")
        );
        Update("200", Game + many.Replace("{0}", "1", StringComparison.Ordinal), Exported);
        Expect(0, "check");
        Expect(0, "done", "--rest", "--note", "Start here");
        Update(
            "300",
            Game + many.Replace("{0}", "2", StringComparison.Ordinal),
            Exported + "UPDATE items SET name = 'Tin' || char(27) || '[2J Bell' WHERE id = 'bell';"
        );
        string answer = Expect(0, "check");
        Assert.InRange(answer.Length, 4000, 8000);
        Assert.Matches(@"and \d+ changes in \d+ more: Creature", answer);
        Assert.Contains("Next:", answer, StringComparison.Ordinal);
        Assert.InRange(Expect(0, "show", "--not-linked").Length, 4000, 8000);
        Assert.Contains(
            "Creature399.Age",
            Expect(0, "show", "--not-linked", "--all"),
            StringComparison.Ordinal
        );
        string bell = Expect(0, "show", "items/bell");
        Assert.Contains("`Tin\\u001b[2J Bell`", bell, StringComparison.Ordinal);
        Assert.DoesNotContain('\u001b', bell);
        // The JSON holds the same text, and a program reads the code back.
        using var json = System.Text.Json.JsonDocument.Parse(
            Expect(0, "show", "items/bell", "--json")
        );
        Assert.Contains(
            "\u001b",
            json.RootElement.GetProperty("changes")[0].GetProperty("text").GetString()!,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void ChecksTheRestWhenOnePartCannotRun()
    {
        Init();
        UpdateWithChanges();
        File.Delete(_folder.At("project/exports/200.sqlite"));
        string answer = Expect(0, "check");
        Assert.Contains(
            "Data: there is no export of build 200 at",
            answer,
            StringComparison.Ordinal
        );
        Assert.Contains("2 open changes", answer, StringComparison.Ordinal);
    }

    [Fact]
    public void ChecksModsAgainstTheClientOfAGameWithAMonoServer()
    {
        const string Client = "steam/steamapps/common/Marsh";
        _folder.Compile($"{Client}/server/server_Data/Managed", "Assembly-CSharp", Game);
        _folder.Write($"{Client}/GameAssembly.dll", "native");
        _folder.Write(
            "project/diffodil.toml",
            "game = { app = 42, folder = \"server\", store = \"../builds\" }\nmods = { files = [\"mods/**/*.dll\"] }\n"
        );
        Assert.Contains(
            "assemblies from the mod loader are missing",
            Expect(0, "check"),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Name the folder of the game instead",
            Expect(2, "check", "--from", _folder.At(Client, "GameAssembly.dll")),
            StringComparison.Ordinal
        );
        // The client lacks what the server has, and the mod runs in the client.
        _folder.Compile(
            $"{Client}/MelonLoader/Il2CppAssemblies",
            "Assembly-CSharp",
            "public class Shop { }"
        );
        Assert.Contains("PriceTag.dll: 1 problem", Expect(0, "check"), StringComparison.Ordinal);
    }

    [Fact]
    public void ListsNewDataFieldsAndWhoNamesThem()
    {
        const string unity = """
            using System;
            public class ScriptableObject { }
            [AttributeUsage(AttributeTargets.Field)] public class SerializeField : Attribute { }
            """;
        const string skill = "public class Skill : ScriptableObject { public int Power; }";
        Update("100", Game, Exported);
        Init();
        string library = _folder.Compile("unity", "UnityEngine.CoreModule", unity);
        void Install(string build, string code)
        {
            Update(build, Game, Exported);
            _folder.Compile(
                "steam/steamapps/common/Marsh/Marsh_Data/Managed",
                "Assembly-CSharp",
                Game + code,
                library
            );
        }

        Install("150", skill);
        Expect(0, "check");
        Expect(0, "done", "--rest", "--note", "nothing");
        _folder.Write("project/docs/skill.md", "Source: server-scripts/Skill.cs:Reach.\n");
        Install(
            "200",
            """
            public class Skill : ScriptableObject
            {
                public int Power; public float Reach; [SerializeField] private string[] tags;
                private int cache; public static int Count; public readonly int Fixed; [System.NonSerialized] public int Now;
                public System.Collections.Generic.Dictionary<int, int> Lookup;
            }
            public class Aegis : Skill { public System.Collections.Generic.List<int> Wards; }
            public class Helper { public int Plain; }
            """
        );
        string answer = Expect(0, "check");
        Assert.Contains(
            """
            New data fields (3). If you export the game's data, you may want to add them:
              Not used yet: Aegis (new, extends Skill): Wards List<int>
              Not used yet: Skill: tags string[]
              Already used: Skill: Reach float (docs/skill.md)
            """,
            answer,
            StringComparison.Ordinal
        );
        Assert.Contains("Aegis: new, extends Skill", answer, StringComparison.Ordinal);
        Assert.StartsWith(
            "Not used yet: Aegis",
            Expect(0, "show", "--new-fields"),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void ComparesCopiesOfTheWholeGame()
    {
        Init();
        void Copy(string name, string build, string code, string manifest)
        {
            // The game's own folder has no code to compare, as with an IL2CPP game that is too new.
            Directory.CreateDirectory(_folder.At("copies", name, "Marsh_Data"));
            _folder.Compile($"copies/{name}/server/server_Data/Managed", "Assembly-CSharp", code);
            _folder.Compile(
                $"copies/{name}/server/server_Data/Managed",
                "Other",
                "class Other { }"
            );
            if (manifest.Length > 0)
                _folder.Write(
                    $"copies/{name}/{manifest}",
                    $"\"appid\" \"42\"\n\"name\" \"Marsh\"\n\"installdir\" \"Marsh\"\n\"StateFlags\" \"4\"\n\"buildid\" \"{build}\"\n"
                );
        }

        _folder.Write(
            "project/diffodil.toml",
            "[game]\napp = 42\nfolder = \"server\"\nstore = \"../none\"\n[text]\nfiles = [\"docs/*.md\"]\n[data]\nexport = \"exports/{build}.sqlite\"\n"
        );
        Copy("old", "100", Game, "appmanifest_42.acf");
        Copy("new", "200", Game.Replace("Stock = 3", "Stock = 4", StringComparison.Ordinal), "");
        _folder.Database(
            "project/exports/200.sqlite",
            Exported + "UPDATE items SET price = 4 WHERE id = 'cap';"
        );

        // The first is named by its manifest, the second by hand.
        string answer = Expect(
            0,
            "check",
            "--from",
            _folder.At("copies/old"),
            "--to",
            "200=" + _folder.At("copies/new/server")
        );
        Assert.Contains("build 100 to 200: 2 open changes", answer, StringComparison.Ordinal);
        Assert.Contains("Shop: Stock +1 -1", answer, StringComparison.Ordinal);
        Assert.Contains("price: 3, now 4", answer, StringComparison.Ordinal);
        Assert.Contains(
            "Shop.Open: the same",
            Expect(0, "show", "Shop.Open"),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void NamesTheNextStepWithoutAProject()
    {
        Assert.Contains("diffodil init", Expect(2, "check"), StringComparison.Ordinal);
        Init();
        Assert.Contains("diffodil check", Expect(2, "show", "Shop"), StringComparison.Ordinal);
    }

    private string Export(string build) => _folder.At("project", "exports", $"{build}.sqlite");

    private DoneFile Done() => DoneFile.Load(_folder.At("project"));

    [Fact]
    public void WaitsForDataThatWasNotExportedYet()
    {
        Init();
        UpdateWithChanges();
        File.Move(Export("200"), _folder.At("later"));
        Expect(0, "check");
        string answer = Expect(0, "done", "--rest", "--note", "Code only");
        Assert.Contains("there is no export of build 200", answer, StringComparison.Ordinal);
        Assert.Equal("100", Done().Build);

        File.Move(_folder.At("later"), Export("200"));
        Assert.Contains("1 open change,", Expect(0, "check"), StringComparison.Ordinal);
        Expect(0, "done", "--rest", "--note", "Data too");
        Assert.Equal("200", Done().Build);
    }

    [Fact]
    public void GoesOnWithoutAPartWhenToldTo()
    {
        Init();
        UpdateWithChanges();
        File.Delete(Export("200"));
        Expect(0, "check");
        Expect(0, "done", "--rest", "--accept-unchecked", "--note", "No export possible");
        Assert.Equal("200", Done().Build);
    }

    [Fact]
    public void DoesNotWaitForAnOldExportThatNobodyHas()
    {
        Init();
        UpdateWithChanges();
        File.Delete(Export("100"));
        Assert.Contains(
            "no export of the old build 100",
            Expect(0, "check"),
            StringComparison.Ordinal
        );
        Expect(0, "done", "--rest", "--note", "Done");
        Assert.Equal("200", Done().Build);
    }

    [Fact]
    public void KeepsWhatOthersMarkedAsDone()
    {
        Init();
        UpdateWithChanges();
        Expect(0, "check");
        string project = _folder.At("project");
        string[] names = ["Shop.Price", "Shop.Stock", "items/cap"];
        Parallel.ForEach(names, name =>
            Recorder.Run(project, new DoneOptions([name], false, false, $"Did {name}"))
        );
        Assert.Equal(names, Done().Changes.Select(item => item.Name).Order(StringComparer.Ordinal));
        Assert.Equal("200", Done().Build);

        // What a colleague committed counts without another check.
        Update("300", Game, Exported);
        Expect(0, "check");
        var open = Result.Load(project).Changes;
        new DoneFile("200", [new Handled(open[0].Name, open[0].Id, "By a colleague")]).Save(
            project
        );
        Assert.Contains(
            "2 changes are still open",
            Expect(0, "done", open[0].Name, "--note", "@me too"),
            StringComparison.Ordinal
        );
        Assert.Contains("Done: @me too", Expect(0, "show", open[0].Name), StringComparison.Ordinal);
    }

    [Fact]
    public void KeepsTheStartWhenOtherBuildsWereCompared()
    {
        Init();
        UpdateWithChanges();
        Expect(0, "check");
        Expect(0, "done", "Shop.Price", "--note", "Done");
        Update("300", Game, Exported);
        Expect(0, "check", "--from", "200", "--to", "300");
        string answer = Expect(0, "done", "--rest", "--note", "Done");
        Assert.Contains("since build 100 are not all done", answer, StringComparison.Ordinal);
        Assert.Equal("100", Done().Build);
        Assert.Contains("build 100 to 300", Expect(0, "check"), StringComparison.Ordinal);
    }

    [Fact]
    public void SaysThatTheStartIsNotHere()
    {
        Init();
        UpdateWithChanges();
        // Somebody solved a merge conflict by keeping both sides.
        _folder.Write(
            "project/diffodil.done.json",
            """{ "build": "50", "changes": [{ "name": "a", "id": "1", "note": "x" }, { "name": "a", "id": "1", "note": "y" }] }"""
        );
        string answer = Expect(0, "check");
        Assert.Contains("The changes since build 50", answer, StringComparison.Ordinal);
        Assert.Contains("build 100 to 200", answer, StringComparison.Ordinal);
        Expect(0, "done", "--rest", "--note", "Done");
        Assert.Equal("50", Done().Build);

        _folder.Write("project/diffodil.done.json", """{ "build": "50" }""");
        Assert.Contains("unreadable", Expect(2, "check"), StringComparison.Ordinal);
    }

    [Fact]
    public void ChecksTheInstalledBuildAfterAReturnToAnOlderOne()
    {
        Init();
        UpdateWithChanges();
        Expect(0, "check");
        Expect(0, "done", "--rest", "--note", "Done");
        Update("100", Game, Exported);
        File.Copy(_folder.At("builds/100/Assembly-CSharp.dll"), Installed, overwrite: true);
        Assert.Contains(
            "build 200 to 100: 3 open changes",
            Expect(0, "check"),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void DoesNotClaimToHaveSavedWhatItDidNot()
    {
        Init();
        string answer = Expect(0, "check", "--to", "50=" + Installed);
        Assert.Contains("no build before 50", answer, StringComparison.Ordinal);
        Assert.DoesNotContain("is saved now", answer, StringComparison.Ordinal);
    }

    [Fact]
    public void TellsWhatToDoWhenTheBuildIsNotSaved()
    {
        string manifest = _folder.At("steam/steamapps/appmanifest_42.acf");
        string text = File.ReadAllText(manifest);
        File.WriteAllText(manifest, text.Replace("\"4\"", "\"1026\"", StringComparison.Ordinal));
        string answer = Init();
        Assert.Contains("Build: NOT SAVED.", answer, StringComparison.Ordinal);
        Assert.Contains("Next:\n  diffodil keep", answer, StringComparison.Ordinal);
    }

    /// <summary>Only the data of a game with another engine can be compared, when somebody exports it.</summary>
    [Fact]
    public void ComparesTheDataOfAGameWithoutUnity()
    {
        Directory.Delete(_folder.At("steam/steamapps/common/Marsh/Marsh_Data"), recursive: true);
        Assert.Contains("--export", Expect(2, "init"), StringComparison.Ordinal);
        Assert.Contains("--export", Expect(2, "init", "--game", "Marsh"), StringComparison.Ordinal);
        string first = Expect(0, "init", "--game", "Marsh", "--export", "exports/{build}.sqlite");
        Assert.Contains("builds: 100", first, StringComparison.Ordinal);
        Assert.Contains("no export before build 100", Expect(0, "check"), StringComparison.Ordinal);

        _folder.Write(
            "steam/steamapps/appmanifest_42.acf",
            File.ReadAllText(_folder.At("steam/steamapps/appmanifest_42.acf"))
                .Replace("\"100\"", "\"200\"", StringComparison.Ordinal)
        );
        Assert.Contains("no export of build 200", Expect(0, "check"), StringComparison.Ordinal);
        _folder.Database(
            "project/exports/200.sqlite",
            Exported + "UPDATE items SET price = 4 WHERE id = 'cap';"
        );
        string answer = Expect(0, "check");
        Assert.Contains(
            "Marsh, build 100 to 200: 1 open change, 1 linked",
            answer,
            StringComparison.Ordinal
        );
        Assert.Contains("mentioned in docs/shop.md:2", answer, StringComparison.Ordinal);
        Assert.Contains("not a Unity game", answer, StringComparison.Ordinal);
        Assert.Contains("nothing named Shop", Expect(0, "show", "Shop"), StringComparison.Ordinal);
        Expect(0, "done", "--rest", "--note", "Done");
        Assert.Contains("up to build 200 are done", Expect(0, "check"), StringComparison.Ordinal);
    }

    [Fact]
    public void KeepsTheBuildThatTheNextCheckNeeds()
    {
        Init();
        UpdateWithChanges();
        Expect(0, "check");
        Expect(0, "done", "Shop.Price", "--note", "Done");
        foreach (string build in new[] { "300", "400" })
        {
            Update(build, Game, Exported);
            Expect(0, "keep");
        }

        // The changes since build 100 are still open.
        Assert.Contains(
            "old builds 200.",
            Expect(0, "keep", "--newest", "2"),
            StringComparison.Ordinal
        );
        Assert.True(Directory.Exists(_folder.At("builds", "100")));
        Expect(2, "keep", "--newest", "1");
    }

    [Fact]
    public void WritesAFileThatItCanRead()
    {
        _folder.Write("project/docs/OLD.MD", "Shop.Price\n");
        Expect(0, "init", "--store", "..\\O'Brien \"x\"");
        string text = File.ReadAllText(_folder.At("project", ProjectFile.FileName));
        Assert.Contains("docs/**/*.MD", text, StringComparison.Ordinal);
        Assert.Equal(
            "..\\O'Brien \"x\"",
            ProjectFile.Read(_folder.At("project", ProjectFile.FileName)).Game.Store
        );
    }

    [Fact]
    public void ShowsRowsWithANumberAsTheirKey()
    {
        Init();
        _folder.Write(
            "project/diffodil.toml",
            "[game]\napp = 42\nstore = \"../builds\"\n[data]\nexport = \"json/{build}\"\n"
        );
        foreach (string build in new[] { "100", "200" })
            _folder.Write(
                $"project/json/{build}/sub/gear.json",
                $$"""[{ "id": 1, "name": "Axe" }, { "id": 2, "name": "Saw", "price": {{build}} }]"""
            );
        UpdateWithChanges();
        Expect(0, "check");
        Assert.Contains("Axe", Expect(0, "show", "sub/gear/1"), StringComparison.Ordinal);
        Assert.Contains("nothing named 1", Expect(0, "show", "1"), StringComparison.Ordinal);
    }
}
