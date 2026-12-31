# Diffodil

A command-line tool for coding agents that maintain mods, wikis or databases of Unity games. After a
game update it shows what changed in the game's code and in the data you extract from it, and which
of your files that affects. It also checks that your built mods still fit.

It only reads the game's files. It never starts or changes a game.

## Install

Let your agent do it. Tell it this in your project's folder:

> Read https://diffodil.glockyco.com/get-started.md and set up Diffodil in this repository.

Or install it yourself. On macOS (Apple silicon) and Linux (x64):

```bash
curl -fsSL https://diffodil.glockyco.com/install.sh | sh
```

On Windows (x64), in PowerShell:

```powershell
irm https://diffodil.glockyco.com/install.ps1 | iex
```

Elsewhere, with the .NET 10 SDK: `dotnet tool install --global Diffodil`

## Use it

Do this once in your project's folder, while the game version that your files fit is installed:

```bash
diffodil init
```

It writes `diffodil.toml`, keeps the installed build and prints a line for your `AGENTS.md`. Steam
deletes the old files with each update, so an update can only be compared with a build that was
kept.

After an update, tell your agent:

> The game was updated. Run `diffodil check` and fix what it affects.

The answer looks like this:

```text
Marsh, build 100 to 200: 3 open changes, 2 linked to your files, 0 handled.

Mods in build 200:
  PriceTag.dll no longer fits, 1 problem:
    hook PricePatch.Postfix: Shop.Price gives nothing for System.Int32 coins

Linked to your files (2):
  Shop.Price +2 -2
    PriceTag.dll patches it in PricePatch.Postfix
    docs/shop.md names it in line 1
  items/cap (Moss Cap) changed: price: 3, now 4
    docs/shop.md names it in line 2

Not linked (1). Read these too, because a text or a mod can depend on them without naming them:
  Shop: Stock +1 -1
```

The agent reads single changes with `diffodil show` and records each one with `diffodil done`, so
another session can continue. You check its notes in `diffodil.done.json`.

`diffodil guide` explains every command, every key of `diffodil.toml` and what the tool can't see.
[`skills/diffodil`](skills/diffodil/SKILL.md) is a skill for agents that load skills.

**Do not publish the folder `.diffodil`.** It holds the game's code and data. Git ignores it.

## What it can compare

| Game   | Code                                                                     | Mods                                               |
| ------ | ------------------------------------------------------------------------ | -------------------------------------------------- |
| Mono   | Exactly, with C# diffs                                                   | Yes                                                |
| IL2CPP | Up to metadata version 106, as "possibly changed" methods without a diff | Yes, once the game was started with its mod loader |

For extracted data it reads SQLite files and folders of JSON files. Large games take up to half a
minute and 0.7 GB of memory.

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
