# Diffodil

Diffodil is a command-line tool for coding agents that maintain mods, wikis or databases of Unity
games. After an update of the game, it lists what changed in the code and in the data that you
export from the game, and which of your files depend on it. It also finds patches and calls in your
mods that no longer match the game.

It reads the game's files. It doesn't change them or start the game.

## Install

Open your project in your coding agent and paste this:

> Read https://diffodil.glockyco.com/get-started.md and set up Diffodil in this repository.

You can also install it yourself. On macOS (Apple silicon) and Linux (x64):

```bash
curl -fsSL https://diffodil.glockyco.com/install.sh | sh
```

On Windows (x64), in PowerShell:

```powershell
irm https://diffodil.glockyco.com/install.ps1 | iex
```

On other systems, with the .NET 10 SDK: `dotnet tool install --global Diffodil`

## Use it

The game has to be installed through Steam, and your mods have to be built, because Diffodil reads
their DLLs. Run this once in your project's folder, before the next update of the game:

```bash
diffodil init
```

It writes the settings file `diffodil.toml`, saves a copy of the game's code and prints a line for
your `AGENTS.md`. Steam deletes the old files with each update, so Diffodil needs this copy to
compare the update with.

After an update, tell your agent:

> The game was updated. Run `diffodil check` and fix what it affects.

The agent gets a list like this:

```text
Marsh, build 100 to 200: 3 open changes, 2 linked to your files, 0 handled.

Mods in build 200:
  PriceTag.dll no longer matches the game, 1 problem:
    hook PricePatch.Postfix: Shop.Price has no parameter named coins

Linked to your files (2):
  Shop.Price +2 -2
    PriceTag.dll patches it in PricePatch.Postfix
    docs/shop.md names it in line 1
  items/cap (Moss Cap) changed: price: 3, now 4
    docs/shop.md names it in line 2

Not linked (1). Read these too. A text or a mod can depend on them without naming them:
  Shop: Stock +1 -1
```

The agent reads the code of a change with `diffodil show` and records with `diffodil done` what it
did. You can read its notes in `diffodil.done.json`.

`diffodil guide` explains all commands, the settings in `diffodil.toml` and the limits.
[`skills/diffodil`](skills/diffodil/SKILL.md) is a skill for agents that support skills.

Do not publish the folder `.diffodil`. It contains code and data of the game. Git ignores it.

## Supported games

If there is a `GameAssembly.dll` in the game's folder, the game uses IL2CPP. Otherwise it uses Mono.

| Game   | Changes in the code                                                             | Your mods                                                           |
| ------ | ------------------------------------------------------------------------------- | ------------------------------------------------------------------- |
| Mono   | Every change, with a C# diff                                                    | Checked                                                             |
| IL2CPP | Methods that may have changed, without a diff. Works up to metadata version 106 | Checked, once you have started the updated game with its mod loader |

Exported data can be a SQLite file or a folder of JSON files. Comparing a large game takes up to
half a minute and 0.7 GB of memory.

## Development

```bash
nix develop
dotnet tool restore
lefthook install
dotnet test Diffodil.slnx
```

The website is in `site/`. Run `bun install` and `bun run dev` there. Its guide page prints
`src/Diffodil/guide.md`.

The tests compile small classes, so the repository holds no game files. Add a case to
`ControlledEditTests` or `DataComparisonTests` before you change what counts as a change.
