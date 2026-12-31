namespace Diffodil.Data;

/// <summary>What the old and the new build hold in one column of a record.</summary>
internal sealed record FieldChange(string Column, object? Old, object? New);

/// <summary>A record as a reader knows it.</summary>
/// <param name="Name">Its name, or the names and values of its key.</param>
/// <param name="Key">Its key in the data. Null when the name already says it.</param>
/// <param name="Subjects">The names of the records that it is about, as texts write them.</param>
internal sealed record RecordName(string Name, string? Key, IReadOnlyList<string> Subjects);

internal sealed record ChangedRecord(RecordName Record, IReadOnlyList<FieldChange> Fields);

/// <summary>A record that only one build has, with the values that say something.</summary>
internal sealed record LoneRecord(RecordName Record, IReadOnlyList<FieldChange> Fields);

/// <summary>The same thing under another key, or under another name.</summary>
internal sealed record Rename(
    string Table,
    string? OldName,
    string? NewName,
    string OldKey,
    string NewKey
);

/// <summary>A value that a column with few different values never had before.</summary>
internal sealed record NewValue(string Value, IReadOnlyList<ValuePlace> Places);

internal sealed record ValuePlace(string Column, int Rows);

/// <summary>A column whose values differ in most rows, such as a price in an update that changes every price.</summary>
internal sealed record WideChange(string Column, int Rows, FieldChange Example);

internal sealed record TableChange(string Name, int OldRows, int NewRows)
{
    /// <summary>False when the key doesn't tell which rows belong together. A problem says so too.</summary>
    public bool Compared { get; init; } = true;

    /// <summary>The columns that tell which rows belong together. Empty when only whole rows could be compared.</summary>
    public IReadOnlyList<string> Key { get; init; } = [];
    public IReadOnlyList<ChangedRecord> Changed { get; init; } = [];
    public IReadOnlyList<LoneRecord> Added { get; init; } = [];
    public IReadOnlyList<LoneRecord> Gone { get; init; } = [];
    public IReadOnlyList<WideChange> Wide { get; init; } = [];
}

/// <summary>Something to know about a whole table or column.</summary>
/// <param name="Where">The table, or the column as Table.Column.</param>
internal sealed record DataNote(string Where, string Text);

internal sealed record DataChanges(
    IReadOnlyList<DataNote> Problems,
    IReadOnlyList<NewValue> NewValues,
    IReadOnlyList<DataNote> NewColumns,
    IReadOnlyList<Rename> Renames,
    IReadOnlyList<TableChange> Tables,
    IReadOnlyList<string> NeverFilled,
    IReadOnlyList<string> GeneratedIds
);
