namespace Diffodil.Results;

/// <summary>The project's <c>.diffodil</c> folder, which holds the last result.</summary>
internal static class StateFolder
{
    private const string Name = ".diffodil";
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(20);

    public static string PathOf(string project, string file) => Path.Combine(project, Name, file);

    public static void Create(string project)
    {
        Directory.CreateDirectory(Path.Combine(project, Name));
        // The result holds the game's code and data, so keep Git away from it.
        string ignore = PathOf(project, ".gitignore");
        if (!File.Exists(ignore))
            SafeFile.Write(ignore, "*\n");
    }

    /// <summary>Lets only one command at a time change what is done. Several agents can work on the same project.</summary>
    public static FileStream Lock(string project)
    {
        Create(project);
        string path = PathOf(project, "lock");
        long start = Environment.TickCount64;
        while (true)
        {
            try
            {
                return new FileStream(
                    path,
                    FileMode.OpenOrCreate,
                    FileAccess.Write,
                    FileShare.None
                );
            }
            catch (IOException)
                when (Environment.TickCount64 - start < LongestWait.TotalMilliseconds)
            {
                Thread.Sleep(50);
            }
        }
    }
}
