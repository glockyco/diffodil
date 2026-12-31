using System.Text;
using DiffPlex.DiffBuilder;
using DiffPlex.DiffBuilder.Model;

namespace Diffodil.Managed;

internal static class LineDiff
{
    private const int Context = 3;

    /// <summary>
    /// The changed lines with a few lines around them. Skipped lines show as "@@". A line that only moved to the right or left
    /// counts as the same, because one new condition indents everything inside it.
    /// </summary>
    public static string Unified(string[] before, string[] after)
    {
        var lines = InlineDiffBuilder
            .Diff(string.Join('\n', before), string.Join('\n', after), ignoreWhiteSpace: true)
            .Lines;
        bool[] near = new bool[lines.Count];
        for (int index = 0; index < lines.Count; index++)
        {
            if (lines[index].Type == ChangeType.Unchanged)
                continue;
            int last = Math.Min(lines.Count - 1, index + Context);
            for (int close = Math.Max(0, index - Context); close <= last; close++)
                near[close] = true;
        }

        StringBuilder text = new();
        bool skipping = false;
        for (int index = 0; index < lines.Count; index++)
        {
            if (!near[index])
            {
                if (!skipping)
                    text.Append("@@\n");
                skipping = true;
                continue;
            }

            skipping = false;
            char mark = lines[index].Type switch
            {
                ChangeType.Inserted => '+',
                ChangeType.Deleted => '-',
                _ => ' ',
            };
            // An empty side of the diff counts as one empty line.
            if (
                mark != ' '
                && lines[index].Text.Length == 0
                && (before.Length == 0 || after.Length == 0)
            )
                continue;
            text.Append(mark).Append(lines[index].Text).Append('\n');
        }

        return text.ToString();
    }
}
