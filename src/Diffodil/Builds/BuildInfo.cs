using System.Security.Cryptography;
using System.Text.Json;

namespace Diffodil.Builds;

internal sealed record KeptFile(string Sha256, long Size);

/// <summary>The <c>build.json</c> beside the files of a kept build.</summary>
internal sealed record BuildInfo(
    string AppId,
    string Name,
    string BuildId,
    string? UnityVersion,
    SortedDictionary<string, KeptFile> Files
)
{
    public const string FileName = "build.json";

    public static BuildInfo? Read(string folder)
    {
        string path = Path.Combine(folder, FileName);
        if (!File.Exists(path))
            return null;
        try
        {
            var info = JsonSerializer.Deserialize(
                File.ReadAllText(path),
                DiffodilJson.Files.BuildInfo
            );
            return info?.Files is null ? throw new JsonException("it has no \"files\"") : info;
        }
        catch (JsonException error)
        {
            throw new UserErrorException($"{path} is unreadable: {error.Message}");
        }
    }

    public void Write(string folder) =>
        SafeFile.Write(
            Path.Combine(folder, FileName),
            JsonSerializer.Serialize(this, DiffodilJson.Files.BuildInfo) + "\n"
        );

    public static KeptFile Describe(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return new KeptFile(Convert.ToHexStringLower(SHA256.HashData(stream)), stream.Length);
    }
}
