using Diffodil.Builds;

namespace Diffodil.Tests;

public sealed class KeepTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public KeepTests()
    {
        _folder.Write("game/Game_Data/Managed/Assembly-CSharp.dll", "code 1");
        _folder.Write("game/Game_Data/Managed/Extra.dll", "extra");
        _folder.Write("game/Game_Data/globalgamemanagers", "\0\0\u00166000.3.23f1\0");
        Manifest("100", 4);
    }

    public void Dispose() => _folder.Dispose();

    private void Manifest(string build, int flags) =>
        _folder.Write(
            "app.acf",
            $$"""
            "AppState"
            {
            	"appid"		"42"
            	"name"		"Test Game"
            	"installdir"		"game"
            	"StateFlags"		"{{flags}}"
            	"buildid"		"{{build}}"
            	"InstalledDepots"
            	{
            		"7" { "manifest" "1" }
            	}
            }
            """
        );

    private KeepResult Keep(params string[] assemblies) =>
        BuildKeeper.Keep(
            _folder.At("game"),
            _folder.At("app.acf"),
            _folder.At("store"),
            GameInstall.Find(_folder.At("game"), assemblies)
        );

    [Fact]
    public void CopiesTheCodeWithItsOrigin()
    {
        Assert.True(Keep("Extra").Added);
        var info = BuildInfo.Read(_folder.At("store", "100"))!;
        Assert.Equal(
            ("42", "Test Game", "100", "6000.3.23f1"),
            (info.AppId, info.Name, info.BuildId, info.UnityVersion)
        );
        Assert.Equal(["Assembly-CSharp.dll", "Extra.dll"], info.Files.Keys);
        Assert.Equal(
            BuildInfo.Describe(_folder.At("store", "100", "Extra.dll")),
            info.Files["Extra.dll"]
        );
        Assert.Single(Directory.GetFileSystemEntries(_folder.At("store")));
        Assert.False(Keep("Extra").Added);
    }

    [Fact]
    public void WritesNothingWhenTheBuildIsThere()
    {
        Keep();
        string kept = _folder.At("store", "100");
        DateTime before = Directory.GetLastWriteTimeUtc(_folder.At("store"));
        Assert.False(Keep().Added);
        Assert.Equal(before, Directory.GetLastWriteTimeUtc(_folder.At("store")));
        // A damaged copy still shows.
        File.WriteAllText(Path.Combine(kept, "Assembly-CSharp.dll"), "code 2");
        Assert.Throws<UserErrorException>(() => Keep());
    }

    [Theory]
    [InlineData("game/Game_Data")]
    [InlineData("game")] // Unity 7
    public void KeepsBothFilesOfAnIl2CppGame(string parent)
    {
        _folder.Write("game/GameAssembly.dll", "native");
        _folder.Write($"{parent}/il2cpp_data/Metadata/global-metadata.dat", "metadata");
        Keep();
        Assert.Equal(
            ["GameAssembly.dll", "global-metadata.dat"],
            BuildInfo.Read(_folder.At("store", "100"))!.Files.Keys
        );
    }

    [Fact]
    public void DescribesABuildThatWasKeptByHand()
    {
        _folder.Write("store/100/Assembly-CSharp.dll", "code 1");
        Assert.False(Keep().Added);
        Assert.Equal("Test Game", BuildInfo.Read(_folder.At("store", "100"))!.Name);
    }

    [Theory]
    [InlineData(1026)]
    [InlineData(1030)]
    public void RefusesAnUnfinishedUpdate(int flags)
    {
        Manifest("100", flags);
        Assert.Throws<UserErrorException>(() => Keep());
        Assert.False(Directory.Exists(_folder.At("store")));
    }

    /// <summary>The last moment to save a build is while Steam knows a newer one and hasn't started to install it.</summary>
    [Fact]
    public void KeepsAGameThatWaitsForItsUpdate()
    {
        Manifest("100", 6);
        Assert.True(Keep().Added);
    }

    [Theory]
    [InlineData("game")]
    [InlineData("game/Game.app")]
    public void KeepsAMonoGameForMacOs(string folder)
    {
        Directory.Delete(_folder.At("game", "Game_Data"), recursive: true);
        _folder.Write("game/Game.app/Contents/Resources/Data/Managed/Assembly-CSharp.dll", "code");
        _folder.Write(
            "game/Game.app/Contents/Resources/Data/globalgamemanagers",
            "\0\0\u00162019.4.41f1\0"
        );
        BuildKeeper.Keep(
            _folder.At(folder),
            _folder.At("app.acf"),
            _folder.At("store"),
            GameInstall.Find(_folder.At(folder), [])
        );
        Assert.Equal("2019.4.41f1", BuildInfo.Read(_folder.At("store", "100"))!.UnityVersion);
    }

    [Theory]
    [InlineData(
        "Game.app/Contents/Resources/Data",
        "Game.app/Contents/Frameworks/GameAssembly.dylib",
        "macOS"
    )]
    [InlineData("Game_Data", "GameAssembly.so", "Linux")]
    public void SaysWhichIl2CppGamesItCannotRead(string data, string code, string system)
    {
        Directory.Delete(_folder.At("game", "Game_Data"), recursive: true);
        _folder.Write($"game/{data}/il2cpp_data/Metadata/global-metadata.dat", "metadata");
        _folder.Write($"game/{code}", "native");
        var error = Assert.Throws<UserErrorException>(() => Keep());
        Assert.Contains($"IL2CPP game for {system}", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RefusesOtherFilesUnderTheSameBuild()
    {
        Keep();
        _folder.Write("game/Game_Data/Managed/Assembly-CSharp.dll", "code 2");
        Assert.Throws<UserErrorException>(() => Keep("Extra"));
        Assert.Equal("code 1", File.ReadAllText(_folder.At("store", "100", "Assembly-CSharp.dll")));
        Assert.False(File.Exists(_folder.At("store", "100", "Extra.dll")));
    }

    [Fact]
    public void RefusesTheManifestOfAnotherGame()
    {
        Directory.Move(_folder.At("game"), _folder.At("other"));
        Assert.Throws<UserErrorException>(() =>
            BuildKeeper.Keep(
                _folder.At("other"),
                _folder.At("app.acf"),
                _folder.At("store"),
                GameInstall.Find(_folder.At("other"), [])
            )
        );
        Assert.False(Directory.Exists(_folder.At("store")));
    }

    [Fact]
    public void KeepsClientAndServerApart()
    {
        Keep();
        _folder.Write("game/client/GameAssembly.dll", "native");
        _folder.Write("game/client/Game_Data/il2cpp_data/Metadata/global-metadata.dat", "metadata");
        KeepResult KeepClient(string store) =>
            BuildKeeper.Keep(
                _folder.At("game", "client"),
                _folder.At("app.acf"),
                store,
                GameInstall.Find(_folder.At("game", "client"), [])
            );
        Assert.Throws<UserErrorException>(() => KeepClient(_folder.At("store")));
        Assert.False(File.Exists(_folder.At("store", "100", "GameAssembly.dll")));
        Assert.True(KeepClient(_folder.At("clients")).Added);
    }

    [Fact]
    public void DeletesOnlyOldBuildsThatItSaved()
    {
        foreach (string build in new[] { "100", "200", "300", "400", "500" })
        {
            Manifest(build, 4);
            Keep();
        }

        // Somebody put notes beside the second one.
        _folder.Write("store/200/notes.txt", "mine");
        Directory.CreateDirectory(_folder.At("store", "50"));
        BuildStore store = new(_folder.At("store"));
        Assert.Equal(["100"], store.DeleteOld(2, ["300"]));
        Assert.Equal(
            ["50", "200", "300", "400", "500"],
            new BuildStore(_folder.At("store")).Builds
        );
    }

    [Fact]
    public void KeepsTheNamedFilesOfAGameWithoutUnity()
    {
        _folder.Write("game/resources/app.asar", "code");
        BuildKeeper.Keep(
            _folder.At("game"),
            _folder.At("app.acf"),
            _folder.At("store"),
            GameInstall.Of(_folder.At("game"), ["resources/app.asar"])
        );
        Assert.Equal(["app.asar"], BuildInfo.Read(_folder.At("store", "100"))!.Files.Keys);
        Assert.Throws<UserErrorException>(() => GameInstall.Of(_folder.At("game"), ["gone"]));
    }
}
