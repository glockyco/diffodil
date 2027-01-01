using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace Diffodil.Data;

internal static class SqliteTables
{
    public static bool IsDatabase(string file)
    {
        Span<byte> start = stackalloc byte[16];
        using var stream = File.OpenRead(file);
        return stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) == start.Length
            && start.SequenceEqual("SQLite format 3\0"u8);
    }

    public static IReadOnlyList<DataTable> Read(string file, TableFactory factory)
    {
        try
        {
            using SqliteConnection connection = new(
                new SqliteConnectionStringBuilder
                {
                    DataSource = file,
                    Mode = SqliteOpenMode.ReadOnly,
                    Pooling = false,
                }.ToString()
            );
            connection.Open();
            return
            [
                .. Names(
                        connection,
                        "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\' ORDER BY name"
                    )
                    .Select(name => ReadTable(connection, name, factory)),
            ];
        }
        catch (SqliteException error)
        {
            throw new UserErrorException($"{file} can't be read: {error.Message}");
        }
    }

    private static List<string> Names(
        SqliteConnection connection,
        string query,
        string? table = null
    )
    {
        using var command = connection.CreateCommand();
        command.CommandText = query;
        if (table is not null)
            command.Parameters.AddWithValue("$table", table);
        using var reader = command.ExecuteReader();
        List<string> names = [];
        while (reader.Read())
            names.Add(reader.GetString(0));
        return names;
    }

    private static DataTable ReadTable(
        SqliteConnection connection,
        string name,
        TableFactory factory
    )
    {
        var table = factory.Create(
            name,
            Names(
                connection,
                "SELECT name FROM pragma_table_info($table) WHERE pk > 0 ORDER BY pk",
                name
            )
        );
        using var command = connection.CreateCommand();
        // The name comes from the database itself and can't be a parameter.
#pragma warning disable CA2100
        command.CommandText =
            $"SELECT * FROM \"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
#pragma warning restore CA2100
        using var reader = command.ExecuteReader();
        string[] columns = [.. Enumerable.Range(0, reader.FieldCount).Select(reader.GetName)];
        foreach (string column in columns)
            table.Place(column);
        RowBuilder row = new(table);
        while (reader.Read())
        {
            for (int index = 0; index < columns.Length; index++)
                Add(row, columns[index], reader.GetValue(index));
            row.Finish();
        }

        return table;
    }

    private static void Add(RowBuilder row, string column, object value)
    {
        switch (value)
        {
            case string text when JsonTables.TryParse(text) is { } json:
                JsonTables.Add(row, column, json);
                break;
            case byte[] bytes:
                row.Add(
                    column,
                    $"{bytes.Length} bytes with SHA-256 {Convert.ToHexStringLower(SHA256.HashData(bytes))}"
                );
                break;
            default:
                row.Add(column, value is DBNull ? null : value);
                break;
        }
    }
}
