namespace Diffodil.Builds;

internal sealed record KeepResult(string Folder, string BuildId, bool Added);

/// <summary>Copies the code files of the installed build into the store, because Steam deletes them with the next update.</summary>
internal static class BuildKeeper
{
    public static KeepResult Keep(
        string gameDirectory,
        string manifestPath,
        string store,
        IReadOnlyList<string> assemblies
    )
    {
        var manifest = AppManifest.Read(manifestPath);
        manifest.RequireFolder(gameDirectory);
        manifest.RequireFinishedUpdate();
        var install = GameInstall.Find(gameDirectory, assemblies);
        string target = Path.Combine(store, manifest.BuildId);
        // Most checks find the build already there. They must not need to write, because the sandbox of a coding agent often
        // allows that only in the project.
        if (Has(target, manifest, install))
            return new KeepResult(target, manifest.BuildId, false);
        Directory.CreateDirectory(store);
        string staging = Path.Combine(store, $".{manifest.BuildId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            SortedDictionary<string, KeptFile> files = new(StringComparer.Ordinal);
            foreach (string source in install.CodeFiles)
            {
                string name = Path.GetFileName(source);
                string copy = Path.Combine(staging, name);
                File.Copy(source, copy);
                files[name] = BuildInfo.Describe(copy);
            }

            // Steam may have started an update while the files were copied.
            if (AppManifest.Read(manifestPath) != manifest)
                throw new UserErrorException(
                    "Steam changed the game during the copy. Run the command again."
                );

            bool added = Merge(staging, target, manifest, install, files);
            return new KeepResult(target, manifest.BuildId, added);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    /// <summary>Whether a folder holds exactly the installed code files, also by its own list.</summary>
    private static bool Has(string target, AppManifest manifest, GameInstall install) =>
        Directory.Exists(target)
        && BuildInfo.Read(target) is { } known
        && known.AppId == manifest.AppId
        && install.CodeFiles.All(source =>
        {
            string name = Path.GetFileName(source);
            string kept = Path.Combine(target, name);
            return known.Files.TryGetValue(name, out var recorded)
                && File.Exists(kept)
                && BuildInfo.Describe(kept) == recorded
                && BuildInfo.Describe(source) == recorded;
        });

    private static bool Merge(
        string staging,
        string target,
        AppManifest manifest,
        GameInstall install,
        SortedDictionary<string, KeptFile> files
    )
    {
        BuildInfo Info() =>
            new(manifest.AppId, manifest.Name, manifest.BuildId, install.UnityVersion, files);
        if (!Directory.Exists(target))
        {
            Info().Write(staging);
            Directory.Move(staging, target);
            return true;
        }

        var known = BuildInfo.Read(target);
        if (known is not null && known.AppId != manifest.AppId)
            throw new UserErrorException(
                $"{target} belongs to {known.Name}, not to {manifest.Name}."
            );
        string other = files.ContainsKey(BuildFolder.NativeBinary)
            ? BuildFolder.MainAssembly
            : BuildFolder.NativeBinary;
        if (File.Exists(Path.Combine(target, other)))
            throw new UserErrorException(
                $"There is already a {other} in {target}, so the client and the server of the game would end up in the same place. Use a different store for each."
            );
        foreach (
            string path in Directory
                .GetFiles(target)
                .Where(path => Path.GetFileName(path) != BuildInfo.FileName)
        )
        {
            string name = Path.GetFileName(path);
            var kept = BuildInfo.Describe(path);
            if (
                known is not null
                && known.Files.TryGetValue(name, out var recorded)
                && recorded != kept
            )
                throw new UserErrorException($"{path} no longer matches its {BuildInfo.FileName}.");
            if (files.TryGetValue(name, out var current) && current != kept)
                throw new UserErrorException(
                    $"There is already a different {name} in {target}. Nothing was changed."
                );
            files.TryAdd(name, kept);
        }

        string[] missing = [.. files.Keys.Where(name => !File.Exists(Path.Combine(target, name)))];
        foreach (string name in missing)
            File.Move(Path.Combine(staging, name), Path.Combine(target, name));
        Info().Write(target);
        return missing.Length > 0;
    }
}
