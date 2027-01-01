using System.Security.Cryptography;
using System.Text;
using Diffodil.Mods;
using Diffodil.Projects;
using Diffodil.Results;

namespace Diffodil.Tests;

public sealed class ModCheckTests : IDisposable
{
    private const string Game = """
        public class Npc
        {
            public int Level;
            public string Title { get; set; }
            public void Greet(string who) { }
            public int Hit(int damage) => damage;
            public int Hit(float damage) => 1;
            private void Start() { }
            private int secret;
        }
        public class Boss : Npc { public void Enrage(Npc target) { } }
        """;

    private const string Usings =
        "using System; using HarmonyLib; using System.Reflection; using System.Collections.Generic;\n";

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>Builds a mod against the full game and checks it against another version of the game.</summary>
    private ModCheckResult Check(string mod, string? game = null, string full = Game)
    {
        string built = _folder.Compile("full", "Assembly-CSharp", full);
        string harmony = _folder.Compile("loader", "0Harmony", HarmonyStub.Source);
        _folder.Compile("checked", "Assembly-CSharp", game ?? Game);
        string dll = _folder.Compile("mod", "Mod", Usings + mod, built, harmony);
        using ReferenceFolder references = new([_folder.At("checked"), _folder.At("loader")]);
        return ModCheck.Run(dll, references);
    }

    private static string[] Texts(ModCheckResult result) =>
        [.. result.Problems.Select(problem => problem.Text)];

    [Fact]
    public void AcceptsAModThatFits()
    {
        var result = Check(
            """
            [HarmonyPatch(typeof(Npc), "Greet")]
            class GreetPatch { static void Postfix(Npc __instance, string who, ref int __state) { __instance.Level = 1; } }
            """
        );
        Assert.Empty(result.Problems);
        Assert.Empty(result.CannotCheck);
        Assert.Equal(1, result.Hooks);
        Assert.True(result.References > 0);
    }

    [Fact]
    public void ReportsMissingTypesAndMembers()
    {
        var result = Check(
            "class Use { int A(Npc npc) => npc.Level; void B(Boss boss) => boss.Enrage(null); }",
            "public class Npc { public void Greet(string who) { } }"
        );
        Assert.Equal(["System.Int32 Npc::Level is missing", "type Boss is missing"], Texts(result));
    }

    [Fact]
    public void ReportsAFieldWithAnotherType()
    {
        // As in a real game, the references also hold .NET, where the search for the field ends.
        Directory.CreateDirectory(_folder.At("checked"));
        string runtime = typeof(object).Assembly.Location;
        File.Copy(runtime, _folder.At("checked", Path.GetFileName(runtime)));
        Assert.Equal(
            ["System.Int32 Npc::Level is missing"],
            Texts(
                Check(
                    "class Use { int A(Npc npc) => npc.Level; }",
                    Game.Replace("int Level", "long Level", StringComparison.Ordinal)
                )
            )
        );
    }

    [Fact]
    public void ReadsTargetsFromTheMethodInsideAPatchClass()
    {
        const string mod = """
            [HarmonyPatch]
            class Loose
            {
                [HarmonyPatch(typeof(Npc), "Greet"), HarmonyPrefix] static void One() { }
                [HarmonyPatch(typeof(Boss), "Enrage"), HarmonyPrefix] static void Two() { }
            }
            [HarmonyPatch(typeof(Npc))]
            class Shared { [HarmonyPatch("Gone"), HarmonyPostfix] static void Three() { } }
            """;
        var result = Check(mod);
        Assert.Equal(3, result.Hooks);
        Assert.Equal(["patch Shared.Three: Npc.Gone has 0 matches instead of 1"], Texts(result));
    }

    [Fact]
    public void TellsOverloadsApartByTheirArguments()
    {
        var result = Check(
            """
            [HarmonyPatch(typeof(Npc), "Hit")] class Unclear { static void Postfix() { } }
            [HarmonyPatch(typeof(Npc), "Hit", typeof(float))] class Clear { static void Postfix(float damage) { } }
            [HarmonyPatch(typeof(Npc), "Hit", typeof(string))] class Wrong { static void Postfix() { } }
            [HarmonyPatch(typeof(Npc), "Hit", new[] { typeof(int) }, new[] { ArgumentType.Normal })] class Long { static void Postfix() { } }
            """
        );
        Assert.Equal(
            [
                "patch Unclear.Postfix: Npc.Hit has 2 matches instead of 1",
                "patch Wrong.Postfix: Npc.Hit(System.String) has 0 matches instead of 1",
            ],
            Texts(result)
        );
    }

    [Fact]
    public void FindsAccessorsAndConstructors()
    {
        var result = Check(
            """
            [HarmonyPatch(typeof(Npc))]
            class Parts
            {
                [HarmonyPatch("Title", MethodType.Getter), HarmonyPostfix] static void Get(ref string __result) { }
                [HarmonyPatch("Level", MethodType.Setter), HarmonyPostfix] static void Set() { }
                [HarmonyPatch(MethodType.Constructor), HarmonyPostfix] static void Make() { }
            }
            """
        );
        Assert.Equal(["patch Parts.Set: Npc.set_Level has 0 matches instead of 1"], Texts(result));
    }

    [Fact]
    public void ReportsParametersThatTheGameCannotFill()
    {
        var result = Check(
            """
            [HarmonyPatch(typeof(Boss), "Enrage")]
            class Patch
            {
                static void Prefix(Npc __instance, object target, string mood, ref int ___secret, string ___gone) { }
                static IEnumerable<object> Transpiler(IEnumerable<object> instructions) => instructions;
            }
            [HarmonyPatch(typeof(Npc), "Greet")] class Wrong { static void Prefix(int who) { } }
            """
        );
        Assert.Equal(
            [
                "patch Patch: no field named gone in Boss",
                "patch Patch: no parameter named mood in Boss.Enrage",
                "patch Wrong.Prefix: who is System.Int32 in the patch, but System.String in Npc.Greet",
            ],
            Texts(result)
        );
    }

    [Fact]
    public void SaysWhatNamesOnlyReferencesCannotShow()
    {
        const string names = """
            [assembly: System.Runtime.CompilerServices.ReferenceAssembly]
            public class Npc { public void Greet(string who) { } }
            """;
        var result = Check(
            """
            [HarmonyPatch(typeof(Npc), "Start")] class Hidden { static void Postfix() { } }
            [HarmonyPatch(typeof(Npc), "Greet")] class Field { static void Postfix(int ___secret) { } }
            """,
            names
        );
        Assert.Empty(result.Problems);
        Assert.Equal(2, result.CannotCheck.Count);
        Assert.Contains(result.CannotCheck, item =>
            item.StartsWith(
                "patch Hidden.Postfix: Npc.Start is private or missing",
                StringComparison.Ordinal
            )
        );
        Assert.Contains(result.CannotCheck, item =>
            item.Contains("the field secret of Npc", StringComparison.Ordinal)
        );
    }

    private const string Lookups = """
        [HarmonyPatch]
        class Computed
        {
            static IEnumerable<MethodBase> TargetMethods() { yield return AccessTools.Method(typeof(Npc), "Start"); }
            static void Postfix() { }
        }
        class Look
        {
            static readonly FieldInfo Secret = typeof(Boss).GetField("secret");
            static readonly FieldInfo Gone = AccessTools.Field(typeof(Npc), "gone");
            static int Read(Npc npc) => Traverse.Create(npc).Field("secret").GetValue<int>();
        }
        """;

    [Fact]
    public void ChecksMembersThatAStringNames()
    {
        var result = Check(Lookups);
        Assert.Equal(
            ["Look..cctor: AccessTools.Field looks up Npc.gone, which is missing"],
            Texts(result)
        );
        Assert.Equal(
            [
                "Look.Read: Traverse.Field looks up \"secret\" of a type that only runs show",
                "patch Computed.Postfix: finds its target in code",
            ],
            result.CannotCheck
        );
    }

    [Fact]
    public void CannotCheckPrivateLookupsAgainstNames()
    {
        var result = Check(
            Lookups,
            "[assembly: System.Runtime.CompilerServices.ReferenceAssembly] public class Npc { } public class Boss : Npc { }"
        );
        Assert.Empty(result.Problems);
        Assert.Equal(5, result.CannotCheck.Count);
    }

    [Fact]
    public void LeavesOutWhatNoGameUpdateBreaks()
    {
        var result = Check(
            """
            class Own
            {
                static int Grid(Npc[,] grid) { grid[0, 0] = null; var bytes = new byte[2, 2]; return bytes[1, 1]; }
                static MethodInfo OfText() => typeof(string).GetMethod("GetMember");
                static MethodInfo Later(Npc npc) { Console.Write(typeof(string)); return npc.GetType().GetMethod("Gone"); }
            }
            """
        );
        Assert.Empty(result.Problems);
        Assert.Empty(result.CannotCheck);
    }

    [Fact]
    public void TakesOnlyAConstantForAName()
    {
        var result = Check(
            """
            class Look
            {
                static FieldInfo Joined(string end) => AccessTools.Field(typeof(Npc), "se" + end);
                static FieldInfo Either(bool first) => AccessTools.Field(typeof(Npc), first ? "secret" : "gone");
                static MethodInfo Exact() => AccessTools.Method(typeof(Npc), "Lost", new[] { typeof(Boss) });
            }
            """
        );
        Assert.Equal(
            ["Look.Exact: AccessTools.Method looks up Npc.Lost, which is missing"],
            Texts(result)
        );
        Assert.Equal(
            [
                "Look.Either: AccessTools.Field looks up a computed name of a type that only runs show",
                "Look.Joined: AccessTools.Field looks up a computed name of Npc",
            ],
            result.CannotCheck
        );
    }

    [Fact]
    public void RefusesReferencesWithoutTheGame()
    {
        Check("class Use { int A(Npc npc) => npc.Level; }");
        using ReferenceFolder references = new([_folder.At("loader")]);
        Assert.Throws<UserErrorException>(() =>
            ModCheck.Run(_folder.At("mod", "Mod.dll"), references)
        );
    }

    [Fact]
    public void RefusesAssembliesThatMelonLoaderMadeFromAnOlderBuild()
    {
        const string Assemblies = "game/MelonLoader/Il2CppAssemblies";
        _folder.Compile(Assemblies, "Assembly-CSharp", Game);
        _folder.Write("game/GameAssembly.dll", "build 1");
        string hash = Convert.ToHexString(SHA512.HashData("build 1"u8));
        _folder.Write(
            "game/MelonLoader/Dependencies/Il2CppAssemblyGenerator/Config.cfg",
            $"[Il2CppAssemblyGenerator]\nGameAssemblyHash = \"{hash}\"\n"
        );
        new ReferenceFolder([_folder.At(Assemblies)]).Dispose();
        _folder.Write("game/GameAssembly.dll", "build 2");
        Assert.Throws<UserErrorException>(() => new ReferenceFolder([_folder.At(Assemblies)]));
    }

    /// <summary>Writes the files of a game with BepInEx and returns what its assembly-hash.txt has to hold.</summary>
    private string WriteBepInEx(string game)
    {
        _folder.Compile("game/BepInEx/interop", "Assembly-CSharp", Game);
        _folder.Write("game/GameAssembly.dll", game);
        _folder.Write("game/BepInEx/unity-libs/b.dll", "second");
        _folder.Write("game/BepInEx/unity-libs/A.dll", "first");
        _folder.Write("game/BepInEx/DeobfuscationMap.csv.gz", "names");
        foreach (
            var (tool, version) in new[]
            {
                ("Il2CppInterop.Generator", "1.5.0.0"),
                ("Cpp2IL.Core", "2022.1.0.0"),
            }
        )
            _folder.Compile(
                "game/BepInEx/core",
                tool,
                $"[assembly: System.Reflection.AssemblyVersion(\"{version}\")]"
            );
        string hashed = $"{game}A.dllfirstb.dllsecondnames1.5.0.02022.1.0.0";
#pragma warning disable CA5351 // BepInEx uses MD5.
        return Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(hashed)));
#pragma warning restore CA5351
    }

    [Fact]
    public void RefusesAssembliesThatBepInExMadeFromAnOlderBuild()
    {
        string folder = _folder.At("game", "BepInEx", "interop");
        string saved = _folder.Write(
            "game/BepInEx/interop/assembly-hash.txt",
            WriteBepInEx("build 1")
        );
        // A copied game has new file times, which say nothing about its builds.
        File.SetLastWriteTimeUtc(saved, DateTime.UtcNow.AddDays(-1));
        new ReferenceFolder([folder]).Dispose();
        WriteBepInEx("build 2");
        File.SetLastWriteTimeUtc(saved, DateTime.UtcNow.AddDays(1));
        Assert.Contains(
            "BepInEx creates new assemblies",
            Assert.Throws<UserErrorException>(() => new ReferenceFolder([folder])).Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void TakesAConstructorWithoutArgumentsForTheOneWithoutParameters()
    {
        var result = Check(
            """
            [HarmonyPatch(typeof(Two), MethodType.Constructor)] class Both { static void Postfix() { } }
            [HarmonyPatch(typeof(Two), MethodType.Constructor, typeof(int))] class Named { static void Postfix(int size) { } }
            [HarmonyPatch(typeof(One), MethodType.Constructor)] class Missing { static void Postfix() { } }
            """,
            Constructors,
            Constructors
        );
        Assert.Equal(
            ["patch Missing.Postfix: One..ctor() has 0 matches instead of 1"],
            Texts(result)
        );
    }

    private const string Constructors = """
        public class Two { public Two() { } public Two(int size) { } }
        public class One { public One(int size) { } }
        """;

    [Fact]
    public void ComparesTheResultOfAPassThroughPostfix()
    {
        var result = Check(
            """
            [HarmonyPatch(typeof(Npc), "Hit", typeof(int))] class Fits { static int Postfix(int value, Npc __instance, int damage) => value; }
            [HarmonyPatch(typeof(Npc), "Hit", typeof(int))] class Rest { static int Postfix(int value, int gone) => value; }
            [HarmonyPatch(typeof(Npc), "Greet")] class Wrong { static string Postfix(string value) => value; }
            [HarmonyPatch(typeof(Npc), "Hit", typeof(int))] class Before { static bool Prefix(bool value) => value; }
            """
        );
        Assert.Equal(
            [
                "patch Before.Prefix: no parameter named value in Npc.Hit(System.Int32)",
                "patch Rest.Postfix: no parameter named gone in Npc.Hit(System.Int32)",
                "patch Wrong.Postfix: the result is System.String in the patch, but System.Void in Npc.Greet",
            ],
            Texts(result)
        );
    }

    [Fact]
    public void RespectsRenamedParameters()
    {
        var result = Check(
            """
            [HarmonyPatch(typeof(Npc), "Hit", typeof(int))]
            class OnParameter
            {
                static void Prefix(
                    [HarmonyArgument("damage")] int a, [HarmonyArgument(0)] int b, [HarmonyArgument("__instance")] Npc c,
                    [HarmonyArgument("___secret")] int d, [HarmonyArgument(9)] int damage) { }
            }
            [HarmonyPatch(typeof(Npc), "Hit", typeof(int)), HarmonyArgument("amount", "damage")]
            class OnClass
            {
                static void Prefix(int amount) { }
                [HarmonyArgument("self", "__instance")] static void Postfix(Npc self, int amount) { }
            }
            [HarmonyPatch(typeof(Npc), "Hit", typeof(int)), HarmonyArgument(0, "amount")]
            class Wrong
            {
                static void Prefix([HarmonyArgument("gone")] int damage) { }
                static void Postfix([HarmonyArgument(3)] int value, int amount) { }
                static void Finalizer([HarmonyArgument("__instance", ArgumentMode.Original)] Npc exact) { }
            }
            """
        );
        Assert.Equal(
            [
                "patch Wrong: no parameter named __instance in Npc.Hit(System.Int32)",
                "patch Wrong: no parameter named amount in Npc.Hit(System.Int32)",
                "patch Wrong: no parameter named gone in Npc.Hit(System.Int32)",
                "patch Wrong: no parameter number 3 in Npc.Hit(System.Int32)",
            ],
            Texts(result)
        );
    }

    [Fact]
    public void ChecksMembersWhoseTypeIsInTheTextOrATypeArgument()
    {
        _folder.Write("loader/native.dll", "not .NET");
        var result = Check(
            """
            class Own { void Run() { AccessTools.Method("Own:Gone"); } }
            class Look
            {
                void Good(Npc npc)
                {
                    AccessTools.Method("Npc:Start"); AccessTools.Field("Camp+Tent:size"); AccessTools.PropertyGetter("Npc:Title");
                    AccessTools.Field("Shop:Open"); AccessTools.FieldRefAccess<Npc, int>("secret"); AccessTools.FieldRefAccess<int>("Npc:secret");
                    CodeInstruction.Call("Npc, Assembly-CSharp:Greet");
                }
                void Text() { AccessTools.Method("Npc:Gone"); }
                void Argument() { AccessTools.FieldRefAccess<Npc, int>("lost"); }
                void Instance(Npc npc) { AccessTools.FieldRefAccess<Npc, int>(npc, "away"); }
                void Code() { CodeInstruction.Call("Npc:Left"); CodeInstruction.LoadField(typeof(Npc), "right"); }
                void Other() { AccessTools.Method("OtherMod.Api:Call"); }
                void Open<T>() { AccessTools.FieldRefAccess<T, int>("any"); }
            }
            """,
            Game
                + """
                public class Camp { public class Tent { private int size; } }
                namespace Town { public class Shop { public bool Open; } }
                """
        );
        Assert.Equal(
            [
                "Look.Argument: AccessTools.FieldRefAccess looks up Npc.lost, which is missing",
                "Look.Code: CodeInstruction.Call looks up Npc.Left, which is missing",
                "Look.Code: CodeInstruction.LoadField looks up Npc.right, which is missing",
                "Look.Instance: AccessTools.FieldRefAccess looks up Npc.away, which is missing",
                "Look.Text: AccessTools.Method looks up Npc.Gone, which is missing",
            ],
            Texts(result)
        );
        Assert.Equal(
            [
                "Look.Open: AccessTools.FieldRefAccess looks up \"any\" of a type that only runs show",
                "Look.Other: AccessTools.Method looks up OtherMod.Api.Call, but the reference folders have no type OtherMod.Api",
            ],
            result.CannotCheck
        );
    }

    private Result CheckProject(string toml) =>
        Checker.Run(
            ProjectFile.Read(
                _folder.Write(
                    ProjectFile.FileName,
                    $"game.store = \"builds\"\nmods.files = [\"mods/*.dll\"]\n{toml}"
                )
            ),
            new CheckOptions("1", "2")
        );

    [Fact]
    public void ReportsADamagedModBesideTheOthers()
    {
        string game = _folder.Compile("builds/1", "Assembly-CSharp", Game);
        _folder.Compile("builds/2", "Assembly-CSharp", Game + "public class More { }");
        const string Mod = "class Use { int A(Npc npc) => npc.Level; }";
        _folder.Compile("mods", "Whole", Mod, game);
        _folder.Write("mods/native.dll", "not .NET");
        string cut = _folder.Compile("mods", "Cut", Mod, game);
        byte[] bytes = File.ReadAllBytes(cut);
        File.WriteAllBytes(cut, bytes[..(bytes.Length / 2)]);
        // The code of the only method lies behind the headers, at 0x250. Cecil reads it long after it opened the file.
        string hole = _folder.Compile("mods", "Hole", Mod, game);
        bytes = File.ReadAllBytes(hole);
        bytes.AsSpan(0x250, 8).Clear();
        File.WriteAllBytes(hole, bytes);

        var result = CheckProject("");
        Assert.Empty(result.NotChecked);
        Assert.Equal(["Cut.dll", "Hole.dll", "Whole.dll"], result.Mods.Select(mod => mod.Mod));
        Assert.Contains(cut, Assert.Single(result.Mods[0].Problems), StringComparison.Ordinal);
        Assert.Contains(hole, Assert.Single(result.Mods[1].Problems), StringComparison.Ordinal);
        Assert.Empty(result.Mods[2].Problems);
        Assert.Equal(2, result.Mods[2].References);
    }

    [Fact]
    public void NamesADamagedAssemblyOfTheGame()
    {
        Check("class Use { int A(Npc npc) => npc.Level; }");
        string game = _folder.At("checked", "Assembly-CSharp.dll");
        File.WriteAllBytes(game, File.ReadAllBytes(game)[..1000]);
        using ReferenceFolder references = new([_folder.At("checked")]);
        foreach (
            var read in new Action[]
            {
                () => ModCheck.Run(_folder.At("mod", "Mod.dll"), references),
                () => new Managed.MonoReader(game).Dispose(),
            }
        )
            Assert.Contains(
                game,
                Assert.Throws<UserErrorException>(read).Message,
                StringComparison.Ordinal
            );
    }

    [Fact]
    public void ChecksAModThatUsesOnlyAnotherAssemblyOfTheGame()
    {
        foreach (string build in new[] { "builds/1", "builds/2" })
            _folder.Compile(build, "Assembly-CSharp", Game);
        string core = _folder.Compile(
            "builds/1",
            "Game.Core",
            "public class Bank { public int Gold; }"
        );
        _folder.Compile("builds/2", "Game.Core", "public class Bank { }");
        _folder.Compile("mods", "Mod", "class Use { int A(Bank bank) => bank.Gold; }", core);
        var mod = Assert.Single(CheckProject("game.assemblies = [\"Game.Core\"]").Mods);
        Assert.Equal(["System.Int32 Bank::Gold is missing"], mod.Problems);
    }

    [Fact]
    public void ListsAProblemWithAnInstalledAssemblyAsNew()
    {
        string old = _folder.Compile("full", "Assembly-CSharp", Game + "public class Older { }");
        string net = _folder.Compile("full", "Mirror", "public class Sync { public int Bit; }");
        foreach (string build in new[] { "builds/1", "builds/2" })
            _folder.Compile(build, "Assembly-CSharp", Game);
        // The store has no copy of this assembly, so the check of build 1 reads the updated one too.
        _folder.Compile("installed", "Mirror", "public class Other { }");
        _folder.Compile(
            "mods",
            "Mod",
            "class Use { int A(Sync sync) => sync.Bit; Older B() => new Older(); }",
            old,
            net
        );
        var mod = Assert.Single(CheckProject("game.references = [\"installed\"]").Mods);
        Assert.Equal(["type Sync is missing"], mod.Problems);
        Assert.Equal(["type Older is missing"], mod.Known);
    }
}
