using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Diffodil.Builds;

/// <summary>A game that Steam installed on this computer.</summary>
internal sealed record InstalledGame(AppManifest Manifest, string ManifestPath, string Folder);

/// <summary>Finds Steam's games on Windows, Linux and macOS, also those of a Windows Steam in CrossOver.</summary>
internal static partial class Steam
{
    /// <summary>Names a Steam folder to use instead of the usual ones.</summary>
    public const string FolderVariable = "DIFFODIL_STEAM";

    /// <summary>
    /// Each installed game once. The same library often has several names, such as a link to it on Linux or another spelling in
    /// the Windows registry.
    /// </summary>
    public static IReadOnlyList<InstalledGame> Games() =>
        [
            .. Roots()
                .Where(Directory.Exists)
                .SelectMany(Libraries)
                .Distinct(StringComparer.Ordinal)
                .SelectMany(ReadLibrary)
                .DistinctBy(game => game.Manifest.AppId, StringComparer.Ordinal)
                .OrderBy(game => game.Manifest.Name, StringComparer.OrdinalIgnoreCase),
        ];

    public static InstalledGame? Find(long app) =>
        Games()
            .FirstOrDefault(game =>
                game.Manifest.AppId
                == app.ToString(System.Globalization.CultureInfo.InvariantCulture)
            );

    private static IEnumerable<string> Roots()
    {
        if (Environment.GetEnvironmentVariable(FolderVariable) is { Length: > 0 } given)
            return [given];
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
            return
            [
                Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null)
                    as string
                    ?? @"C:\Program Files (x86)\Steam",
            ];
        if (!OperatingSystem.IsMacOS())
            return
            [
                Path.Combine(home, ".local/share/Steam"),
                Path.Combine(home, ".steam/steam"),
                Path.Combine(home, ".var/app/com.valvesoftware.Steam/.local/share/Steam"),
            ];
        string support = Path.Combine(home, "Library/Application Support");
        string bottles = Path.Combine(support, "CrossOver/Bottles");
        return
        [
            Path.Combine(support, "Steam"),
            .. Directory.Exists(bottles)
                ? Directory
                    .GetDirectories(bottles)
                    .Order(StringComparer.Ordinal)
                    .Select(bottle => Path.Combine(bottle, "drive_c/Program Files (x86)/Steam"))
                : [],
        ];
    }

    /// <summary>The folder itself and the libraries on other drives that it lists.</summary>
    private static IEnumerable<string> Libraries(string root)
    {
        yield return Path.GetFullPath(root);
        string list = Path.Combine(root, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(list))
            yield break;
        foreach (Match match in LibraryPath().Matches(File.ReadAllText(list)))
        {
            string path = Translate(
                match.Groups["path"].Value.Replace(@"\\", @"\", StringComparison.Ordinal),
                root
            );
            if (Directory.Exists(path))
                yield return Path.GetFullPath(path);
        }
    }

    /// <summary>Turns a path such as D:\Games of a Windows Steam in CrossOver into the folder on this computer.</summary>
    private static string Translate(string path, string root)
    {
        if (OperatingSystem.IsWindows() || path.Length < 2 || path[1] != ':')
            return path;
        int drive = root.IndexOf("/drive_c/", StringComparison.Ordinal);
        return drive < 0
            ? path
            : Path.Combine(
                root[..drive],
                // C: is a link to drive_c, and a game must not show up under both.
                char.ToLowerInvariant(path[0])
                    is var letter
                        and not 'c'
                    ? $"dosdevices/{letter}:"
                    : "drive_c",
                path[2..].Replace('\\', '/').TrimStart('/')
            );
    }

    private static IEnumerable<InstalledGame> ReadLibrary(string library)
    {
        string apps = Path.Combine(library, "steamapps");
        if (!Directory.Exists(apps))
            yield break;
        foreach (string path in Directory.GetFiles(apps, "appmanifest_*.acf"))
        {
            AppManifest manifest;
            try
            {
                manifest = AppManifest.Read(path);
            }
            catch (UserErrorException)
            {
                // Steam writes a manifest without a build before the first download ends.
                continue;
            }

            string folder = Path.Combine(apps, "common", manifest.InstallFolder);
            if (Directory.Exists(folder))
                yield return new InstalledGame(manifest, path, folder);
        }
    }

    [GeneratedRegex(
        """^\s*"path"\s+"(?<path>[^"]+)"\s*$""",
        RegexOptions.Multiline | RegexOptions.ExplicitCapture
    )]
    private static partial Regex LibraryPath();
}
