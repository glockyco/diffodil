using System.Text.Json;

namespace GameChanges.Data;

/// <summary>
/// Reads JSON as tables. A list of objects is a table. An object is a table of its values, and each list in it that holds
/// objects is a table of its own.
/// </summary>
internal static class JsonTables
{
    public static IEnumerable<DataTable> Read(string root, IReadOnlyList<string> files) =>
        files.SelectMany(file =>
        {
            string name = Path.ChangeExtension(Path.GetRelativePath(root, file), null)
                .Replace('\\', '/');
            try
            {
                using var stream = File.OpenRead(file);
                using var document = JsonDocument.Parse(stream);
                return ReadFile(name, document.RootElement);
            }
            catch (JsonException error)
            {
                throw new UserErrorException($"{file} can't be read: {error.Message}");
            }
        });

    private static List<DataTable> ReadFile(string name, JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
            return [ReadList(name, root)];
        if (root.ValueKind != JsonValueKind.Object)
            throw new UserErrorException($"{name}.json holds neither a list nor an object.");

        List<DataTable> tables = [];
        DataTable values = new(name, ["name"]);
        RowBuilder row = new(values);
        foreach (var property in root.EnumerateObject())
        {
            if (
                property.Value.ValueKind == JsonValueKind.Array
                && property.Value.EnumerateArray().Any(IsObject)
            )
            {
                tables.Add(ReadList($"{name}.{property.Name}", property.Value));
                continue;
            }

            row.Add("name", property.Name);
            Add(row, "value", property.Value);
            row.Finish();
        }

        if (values.Rows.Count > 0 || tables.Count == 0)
            tables.Add(values);
        return tables;
    }

    private static DataTable ReadList(string name, JsonElement list)
    {
        DataTable table = new(name, ["id"]);
        RowBuilder row = new(table);
        foreach (var entry in list.EnumerateArray())
        {
            if (IsObject(entry))
                foreach (var property in entry.EnumerateObject())
                    Add(row, property.Name, property.Value);
            else
                Add(row, "value", entry);
            row.Finish();
        }

        return table;
    }

    /// <summary>A list or an object that a database keeps as text, or null for any other text.</summary>
    public static JsonElement? TryParse(string text)
    {
        if (text.Length < 2 || (text[0], text[^1]) is not (('[', ']') or ('{', '}')))
            return null;
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            // Plain text can stand in brackets too.
            return null;
        }
    }

    public static void Add(RowBuilder row, string column, JsonElement value)
    {
        if (!IsObject(value))
        {
            row.Add(column, Cell(value));
            return;
        }

        foreach (var property in value.EnumerateObject())
            Add(row, $"{column}.{property.Name}", property.Value);
    }

    private static object? Cell(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => value.TryGetInt64(out long whole) ? whole : value.GetDouble(),
            JsonValueKind.Array => new ListValue([.. value.EnumerateArray().Select(Entry)]),
            _ => value.GetString(),
        };

    /// <summary>An entry of a list as a reader sees it, such as "item_id: iron_ore, amount: 2".</summary>
    private static string Entry(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.Object => string.Join(
                ", ",
                value
                    .EnumerateObject()
                    .Where(property =>
                        IsObject(property.Value) || !Cells.IsNothing(Cell(property.Value))
                    )
                    .Select(property => $"{property.Name}: {Entry(property.Value)}")
            ),
            JsonValueKind.Array => $"[{string.Join("; ", value.EnumerateArray().Select(Entry))}]",
            _ => Cells.Text(Cell(value)),
        };

    private static bool IsObject(JsonElement value) => value.ValueKind == JsonValueKind.Object;
}
