using System.Text.RegularExpressions;
using Tomlyn.Serialization;

namespace Diffodil.Data;

/// <summary>The part of diffodil.toml that says how to read a project's extracted data.</summary>
internal sealed class DataRules
{
    /// <summary>The path of a build's export, where {build} stands for the build number.</summary>
    public string? Export { get; set; }

    public List<IgnoredData> Ignore { get; set; } = [];

    /// <summary>The columns that name a record of a table, where the data doesn't say it.</summary>
    public Dictionary<string, List<string>> Keys { get; set; } = new(StringComparer.Ordinal);

    [TomlExtensionData]
    public Dictionary<string, object?> Unknown { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Fails for a rule that fits nothing, because it no longer does what its reason says.</summary>
    public void Check(DataBuild older, DataBuild newer)
    {
        DataTable[] tables = [.. older.Tables.Values, .. newer.Tables.Values];
        foreach (var rule in Ignore)
        {
            if (rule.Reason.Trim().Length == 0)
                throw new UserErrorException("An entry of data.ignore has no reason.");
            if (rule.Tables.Count + rule.Columns.Count == 0)
                throw new UserErrorException("An entry of data.ignore names no tables or columns.");
            foreach (string pattern in rule.Tables)
                if (!tables.Any(table => Fits(pattern, table.Name)))
                    throw new UserErrorException(
                        $"data.ignore names the table \"{pattern}\", which neither build has."
                    );
            foreach (string pattern in rule.Columns)
                if (
                    !tables.Any(table =>
                        table.Columns.Any(column => Fits(pattern, $"{table.Name}.{column}"))
                    )
                )
                    throw new UserErrorException(
                        $"data.ignore names the column \"{pattern}\", which neither build has. Write it as Table.Column."
                    );
        }

        foreach (var (table, columns) in Keys)
            if (!tables.Any(item => item.Name == table && columns.All(item.Has)))
                throw new UserErrorException(
                    $"data.keys gives {table} the key {string.Join(", ", columns)}, which neither build has."
                );
    }

    public bool Ignores(string table) =>
        Ignore.Exists(rule => rule.Tables.Exists(pattern => Fits(pattern, table)));

    public bool Ignores(string table, string column) =>
        Ignore.Exists(rule => rule.Columns.Exists(pattern => Fits(pattern, $"{table}.{column}")));

    private static bool Fits(string pattern, string name) =>
        pattern.Contains('*', StringComparison.Ordinal)
            ? Regex.IsMatch(
                name,
                $"^{Regex.Escape(pattern).Replace("\\*", ".*", StringComparison.Ordinal)}$",
                RegexOptions.CultureInvariant
            )
            : pattern == name;
}

/// <summary>Tables and columns that say nothing about the game.</summary>
internal sealed class IgnoredData
{
    /// <summary>Table names, where * stands for any text.</summary>
    public List<string> Tables { get; set; } = [];

    /// <summary>Columns as Table.Column, where * stands for any text.</summary>
    public List<string> Columns { get; set; } = [];
    public string Reason { get; set; } = "";

    [TomlExtensionData]
    public Dictionary<string, object?> Unknown { get; set; } = new(StringComparer.Ordinal);
}
