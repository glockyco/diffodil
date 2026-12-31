using System.CommandLine;
using GameChanges.Builds;
using GameChanges.Comparison;
using GameChanges.Data;
using GameChanges.Mods;

namespace GameChanges;

internal static class Commands
{
    public static RootCommand Create() =>
        new(
            "Shows what changed in a Unity game's code and data and which of our mods and texts depend on it."
        )
        {
            Keep(),
            Code(),
            Mods(),
            Data(),
        };

    private static Command Keep()
    {
        Option<string> game = new("--game-dir")
        {
            Description = "The folder of the installed game, which holds its _Data folder",
            Required = true,
        };
        Option<string> manifest = new("--app-manifest")
        {
            Description = "Steam's appmanifest_<app>.acf for the game",
            Required = true,
        };
        Option<string> store = new("--store")
        {
            Description = "The folder that keeps the builds of this game",
            Required = true,
        };
        Option<string[]> assemblies = new("--assembly")
        {
            AllowMultipleArgumentsPerToken = true,
            Description = "Another assembly of the game's own code, for a Mono game.",
            DefaultValueFactory = _ => [],
        };
        Command command = new(
            "keep",
            "Copy the code files of the installed build, before the next update deletes them"
        )
        {
            game,
            manifest,
            store,
            assemblies,
        };
        command.SetAction(parsed =>
            Guard(() =>
            {
                var kept = BuildKeeper.Keep(
                    parsed.GetRequiredValue(game),
                    parsed.GetRequiredValue(manifest),
                    parsed.GetRequiredValue(store),
                    parsed.GetRequiredValue(assemblies)
                );
                Console.WriteLine(
                    kept.Added
                        ? $"Kept build {kept.BuildId} in {kept.Folder}"
                        : $"Build {kept.BuildId} is already in {kept.Folder}"
                );
                return 0;
            })
        );
        return command;
    }

    private static Command Code()
    {
        Argument<string> older = new("old")
        {
            Description = "The folder of the older build, or its Assembly-CSharp.dll",
        };
        Argument<string> newer = new("new")
        {
            Description = "The folder of the newer build, or its Assembly-CSharp.dll",
        };
        Option<string?> links = new("--links")
        {
            Description = "A TOML file that says where a project names members of the game",
        };
        Option<string?> output = new("--out")
        {
            Description = "The report folder. Default: .game-changes/<old>-<new>",
        };
        Option<string[]> references = new("--references")
        {
            AllowMultipleArgumentsPerToken = true,
            Description =
                "A folder with the game's other assemblies, which makes the C# easier to read.",
            DefaultValueFactory = _ => [],
        };
        Option<string?> unity = new("--unity-version")
        {
            Description = "The Unity version of an IL2CPP game, when build.json doesn't name it",
        };
        Command command = new("code", "Compare the code of two builds")
        {
            older,
            newer,
            links,
            output,
            references,
            unity,
        };
        command.SetAction(parsed =>
            Guard(() =>
            {
                var (report, folder, summary) = CodeCommand.Run(
                    new CodeOptions(
                        parsed.GetRequiredValue(older),
                        parsed.GetRequiredValue(newer),
                        parsed.GetValue(links),
                        parsed.GetValue(output),
                        parsed.GetRequiredValue(references),
                        parsed.GetValue(unity)
                    )
                );
                Console.WriteLine(summary);
                Console.WriteLine($"Report: {Path.Combine(folder, "report.md")}");
                foreach (var dead in report.Dead)
                    Console.Error.WriteLine($"error: {dead.Message}");
                return report.Dead.Count == 0 ? 0 : 1;
            })
        );
        return command;
    }

    private static Command Mods()
    {
        Argument<string[]> mods = new("dll")
        {
            Description = "The built mods, before the options",
            Arity = ArgumentArity.OneOrMore,
        };
        Option<string[]> references = new("--references")
        {
            AllowMultipleArgumentsPerToken = true,
            Description = "A folder with the assemblies of the game version and its mod loader.",
            Required = true,
        };
        Command command = new("mods", "Check that built mods fit a version of the game")
        {
            mods,
            references,
        };
        command.SetAction(parsed =>
            Guard(() =>
            {
                using ReferenceFolder folder = new(parsed.GetRequiredValue(references));
                bool fits = true;
                foreach (string path in parsed.GetRequiredValue(mods))
                {
                    var result = ModCheck.Run(path, folder);
                    Console.WriteLine(
                        $"{result.Mod}: {result.References} references, {result.Hooks} hooks, {result.Problems.Count} problems, {result.CannotCheck.Count} not checked"
                    );
                    foreach (string problem in result.Problems)
                        Console.WriteLine($"  problem: {problem}");
                    foreach (string item in result.CannotCheck)
                        Console.WriteLine($"  cannot check: {item}");
                    if (result.AssembliesWithoutReference.Count > 0)
                        Console.WriteLine(
                            $"  no reference given for: {string.Join(", ", result.AssembliesWithoutReference)}"
                        );
                    fits &= result.Problems.Count == 0;
                }

                return fits ? 0 : 1;
            })
        );
        return command;
    }

    private static Command Data()
    {
        Argument<string> older = new("old")
        {
            Description = "The older build's data: a SQLite database or a folder of JSON files",
        };
        Argument<string> newer = new("new") { Description = "The newer build's data" };
        Option<string?> links = new("--links")
        {
            Description = "A TOML file that says what to ignore in a project's data",
        };
        Option<string?> output = new("--out")
        {
            Description = "The report folder. Default: .game-changes/data-<old>-<new>",
        };
        Command command = new("data", "Compare the extracted data of two builds")
        {
            older,
            newer,
            links,
            output,
        };
        command.SetAction(parsed =>
            Guard(() =>
            {
                var (changes, folder, summary) = DataCommand.Run(
                    new DataOptions(
                        parsed.GetRequiredValue(older),
                        parsed.GetRequiredValue(newer),
                        parsed.GetValue(links),
                        parsed.GetValue(output)
                    )
                );
                Console.WriteLine(summary);
                Console.WriteLine($"Report: {Path.Combine(folder, "report.md")}");
                foreach (string problem in changes.Problems)
                    Console.Error.WriteLine($"problem: {problem}");
                return changes.Problems.Count == 0 ? 0 : 1;
            })
        );
        return command;
    }

    private static int Guard(Func<int> run)
    {
        try
        {
            return run();
        }
        catch (UserErrorException error)
        {
            Console.Error.WriteLine($"error: {error.Message}");
            return 2;
        }
    }
}
