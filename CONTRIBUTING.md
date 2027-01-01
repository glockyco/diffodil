# Contributing

Issues and pull requests are welcome. For a larger change, please open an issue first.

With Nix:

```bash
nix develop
dotnet tool restore
lefthook install
dotnet test Diffodil.slnx
```

Without Nix, for example on Windows, you need the .NET 10 SDK:

```powershell
dotnet tool restore
dotnet test Diffodil.slnx
```

Run `dotnet csharpier format .` before you commit, because unformatted C# doesn't build.

There are no game files in the repository. The tests compare small classes written for them. Add a
case to `ControlledEditTests` or `DataComparisonTests` before you change how Diffodil detects
changes. Never add code or data of a real game, also not in an issue.

A part of [Cpp2IL](https://github.com/SamboyCoding/Cpp2IL) is included in `vendor/Cpp2IL`, because
there is no release yet that can read the newest Unity versions.

The website is in `site/`. Run `bun install` and `bun run dev` there. To change the guide page, edit
`src/Diffodil/guide.md`.

## Releases

Set the version in `src/Diffodil/Diffodil.csproj` and push a tag such as `v1.0.0`. The release
workflow builds and tests the programs for all systems and creates a draft. When somebody publishes
it, the package is sent to NuGet.
