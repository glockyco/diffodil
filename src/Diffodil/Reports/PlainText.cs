using System.Globalization;
using System.Text;

namespace Diffodil.Reports;

/// <summary>
/// Text that is safe to show. Names and texts from a game's files can hold codes that clear a terminal or turn the order of
/// the letters around, so these show as numbers such as \u001b.
/// </summary>
internal static class PlainText
{
    public static void Write(string path, string text) => File.WriteAllText(path, Escape(text));

    public static string Escape(string text)
    {
        if (!text.Any(IsCode))
            return text;
        StringBuilder safe = new(text.Length + 16);
        foreach (char letter in text)
        {
            if (IsCode(letter))
                safe.Append(CultureInfo.InvariantCulture, $"\\u{(int)letter:x4}");
            else
                safe.Append(letter);
        }

        return safe.ToString();
    }

    private static bool IsCode(char letter) =>
        letter switch
        {
            '\n' or '\t' => false,
            // Marks that change the direction of text, and separators that some programs show as a new line.
            '\u200e'
            or '\u200f'
            or (>= '\u2028' and <= '\u202e')
            or (>= '\u2066' and <= '\u2069') => true,
            _ => char.IsControl(letter),
        };
}
