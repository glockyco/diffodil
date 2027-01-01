using System.Text.Json;

namespace Diffodil.Data;

/// <summary>
/// Reads JSON as tables. A list of objects is a table. An object is a table of its values, and each list in it that holds
/// objects is a table of its own.
/// </summary>
internal static class JsonTables
{
    public static IEnumerable<DataTable> Read(
        string root,
        IReadOnlyList<string> files,
        Predicate<string> isWanted
    ) =>
        files.SelectMany(file =>
        {
            string name = Path.ChangeExtension(Path.GetRelativePath(root, file), null)
                .Replace('\\', '/');
            try
            {
                using var stream = File.OpenRead(file);
                return ReadFile(name, stream, isWanted);
            }
            // The second one means a text with half of a character, such as "\\ud83d" alone.
            catch (Exception error) when (error is JsonException or InvalidOperationException)
            {
                throw new UserErrorException($"{file} can't be read: {error.Message}");
            }
        });

    private static List<DataTable> ReadFile(
        string name,
        FileStream stream,
        Predicate<string> isWanted
    )
    {
        // A list is read entry by entry, because a whole export in memory takes many times its size.
        if (IsList(stream))
            return
            [
                ReadList(
                    name,
                    JsonSerializer
                        .DeserializeAsyncEnumerable(stream, DiffodilJson.Files.JsonElement)
                        .ToBlockingEnumerable(),
                    isWanted
                ),
            ];

        using var document = JsonDocument.Parse(stream);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new UserErrorException($"Expected a list or an object in {name}.json.");

        List<DataTable> tables = [];
        DataTable values = new(name, ["name"], isWanted(name));
        RowBuilder row = new(values);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (
                property.Value.ValueKind == JsonValueKind.Array
                && property.Value.EnumerateArray().Any(IsObject)
            )
            {
                tables.Add(
                    ReadList($"{name}.{property.Name}", property.Value.EnumerateArray(), isWanted)
                );
                continue;
            }

            row.Add("name", property.Name);
            Add(row, "value", property.Value);
            row.Finish();
        }

        if (values.HasRows || tables.Count == 0)
            tables.Add(values);
        return tables;
    }

    /// <summary>Whether the first character is a bracket. Leaves the stream at its start.</summary>
    private static bool IsList(FileStream stream)
    {
        int first;
        do first = stream.ReadByte();
        // White space, and the three bytes that can mark a file as UTF-8.
        while (first is ' ' or '\t' or '\r' or '\n' or 0xEF or 0xBB or 0xBF);
        stream.Position = 0;
        return first == '[';
    }

    private static DataTable ReadList(
        string name,
        IEnumerable<JsonElement> entries,
        Predicate<string> isWanted
    )
    {
        DataTable table = new(name, ["id"], isWanted(name));
        RowBuilder row = new(table);
        foreach (var entry in entries)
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
            // Without the cast, C# makes every whole number a double, and large ones would count as the same.
            JsonValueKind.Number => value.TryGetInt64(out long whole)
                ? (object)whole
                : value.GetDouble(),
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
