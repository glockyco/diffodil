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
            assemblies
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
    [InlineData(6)]
    public void RefusesAnUnfinishedUpdate(int flags)
    {
        Manifest("100", flags);
        Assert.Throws<UserErrorException>(() => Keep());
        Assert.False(Directory.Exists(_folder.At("store")));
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
            BuildKeeper.Keep(_folder.At("other"), _folder.At("app.acf"), _folder.At("store"), [])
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
            BuildKeeper.Keep(_folder.At("game", "client"), _folder.At("app.acf"), store, []);
        Assert.Throws<UserErrorException>(() => KeepClient(_folder.At("store")));
        Assert.False(File.Exists(_folder.At("store", "100", "GameAssembly.dll")));
        Assert.True(KeepClient(_folder.At("clients")).Added);
    }
}
