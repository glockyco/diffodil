namespace Diffodil.Data;

/// <summary>The extracted data of one build: a SQLite database, a JSON file or a folder of JSON files.</summary>
internal sealed record DataBuild(
    string Path,
    IReadOnlyList<string> Files,
    IReadOnlyDictionary<string, DataTable> Tables
)
{
    public static DataBuild Read(string path)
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
            return Create(full, files, JsonTables.Read(full, files));
        }

        if (!File.Exists(full))
            throw new UserErrorException($"The data was not found: {path}");
        if (new FileInfo(full).Length == 0)
            throw new UserErrorException($"{path} is empty.");
        return Create(
            full,
            [full],
            SqliteTables.IsDatabase(full)
                ? SqliteTables.Read(full)
                : JsonTables.Read(System.IO.Path.GetDirectoryName(full)!, [full])
        );
    }

    private static DataBuild Create(
        string path,
        IReadOnlyList<string> files,
        IEnumerable<DataTable> tables
    )
    {
        var found = tables.ToDictionary(table => table.Name, StringComparer.Ordinal);
        if (found.Values.All(table => table.Rows.Count == 0))
            throw new UserErrorException($"There is no data in {path}.");
        return new DataBuild(path, files, found);
    }

    /// <summary>Whether both hold the same bytes, which means that nothing was extracted anew.</summary>
    public bool IsCopyOf(DataBuild other) =>
        Files.Count == other.Files.Count
        && Files
            .Zip(other.Files)
            .All(pair =>
                System.IO.Path.GetRelativePath(Path, pair.First)
                    == System.IO.Path.GetRelativePath(other.Path, pair.Second)
                && File.ReadAllBytes(pair.First)
                    .AsSpan()
                    .SequenceEqual(File.ReadAllBytes(pair.Second))
            );

    /// <summary>Short names for two builds: the last part of their paths that differs.</summary>
    public static (string Old, string New) Labels(DataBuild older, DataBuild newer)
    {
        string[] left = older.Path.Split(System.IO.Path.DirectorySeparatorChar);
        string[] right = newer.Path.Split(System.IO.Path.DirectorySeparatorChar);
        for (int back = 1; back <= Math.Min(left.Length, right.Length); back++)
        {
            string a = System.IO.Path.GetFileName(left[^back]);
            string b = System.IO.Path.GetFileName(right[^back]);
            if (a != b)
                return back == 1 && older.Files is [var file] && file == older.Path
                    ? (
                        System.IO.Path.GetFileNameWithoutExtension(a),
                        System.IO.Path.GetFileNameWithoutExtension(b)
                    )
                    : (a, b);
        }

        return ("old", "new");
    }
}
