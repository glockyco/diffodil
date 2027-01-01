using System.Security.Cryptography;

namespace Diffodil.Data;

/// <summary>The extracted data of one build: a SQLite database, a JSON file or a folder of JSON files.</summary>
internal sealed record DataBuild(
    string Path,
    IReadOnlyList<string> Files,
    IReadOnlyDictionary<string, DataTable> Tables
)
{
    public static DataBuild Read(string path, TableFactory tables)
    {
        string full = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
        if (Directory.Exists(full))
        {
            string[] files =
            [
                .. Directory
                    .EnumerateFiles(full, "*.json", SearchOption.AllDirectories)
                    .Order(StringComparer.Ordinal),
            ];
            if (files.Length == 0)
                throw new UserErrorException($"{path} has no JSON files.");
            return Create(full, files, JsonTables.Read(full, files, tables));
        }

        if (!File.Exists(full))
            throw new UserErrorException($"The data was not found: {path}");
        if (new FileInfo(full).Length == 0)
            throw new UserErrorException($"{path} is empty.");
        return Create(
            full,
            [full],
            SqliteTables.IsDatabase(full)
                ? SqliteTables.Read(full, tables)
                : JsonTables.Read(System.IO.Path.GetDirectoryName(full)!, [full], tables)
        );
    }

    private static DataBuild Create(
        string path,
        IReadOnlyList<string> files,
        IEnumerable<DataTable> tables
    )
    {
        Dictionary<string, DataTable> found = new(StringComparer.Ordinal);
        foreach (var table in tables)
            if (!found.TryAdd(table.Name, table))
                throw new UserErrorException(
                    $"{path} has two tables named {table.Name}, a file and a list inside of another file. Rename one of them."
                );
        if (!found.Values.Any(table => table.HasRows))
            throw new UserErrorException($"There is no data in {path}.");
        return new DataBuild(path, files, found);
    }

    /// <summary>Whether both hold the same bytes, which mostly means that nothing was extracted anew.</summary>
    public bool IsCopyOf(DataBuild other) =>
        Files.Count == other.Files.Count
        && Files
            .Zip(other.Files)
            .All(pair =>
                System.IO.Path.GetRelativePath(Path, pair.First)
                    == System.IO.Path.GetRelativePath(other.Path, pair.Second)
                && HaveSameBytes(pair.First, pair.Second)
            );

    private static bool HaveSameBytes(string left, string right)
    {
        using var one = File.OpenRead(left);
        using var other = File.OpenRead(right);
        return one.Length == other.Length
            && SHA256.HashData(one).AsSpan().SequenceEqual(SHA256.HashData(other));
    }
}
