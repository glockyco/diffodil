namespace Diffodil;

/// <summary>Replaces files whole, so that an interrupted command never leaves half a file behind.</summary>
internal static class SafeFile
{
    public static void Write(string path, string text)
    {
        string part = $"{path}.{Guid.NewGuid():N}";
        try
        {
            File.WriteAllText(part, text);
            File.Move(part, path, overwrite: true);
        }
        finally
        {
            File.Delete(part);
        }
    }
}
