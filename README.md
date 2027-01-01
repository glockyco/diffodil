# Diffodil

Diffodil is a command-line tool for people who make wikis, maps or mods for Unity games. After an
update, you or your coding agent can use it to find out what changed in the game's code and data,
and which of your files may be out of date.

Diffodil only reads the game's files. It doesn't change them or start the game.

## Background

Diffodil was made for the wikis, maps and mods on [compendiums.org](https://compendiums.org/).
Coding agents do most of the work on them, and the games are updated a lot. After every update, the
agents had to find out which pages and mods were out of date, and some things were missed. After one
update of Ancient Kingdoms, for example, a rule was corrected on the website, but the old one was
still in a mod almost two months later.

## Install

Paste this into your coding agent:

> Read https://diffodil.glockyco.com/get-started.md and set up Diffodil in this repository.

If you'd rather do it yourself, run this on macOS (Apple silicon) or Linux (x64):

```bash
curl -fsSL https://diffodil.glockyco.com/install.sh | sh
```

On Windows (x64), use PowerShell:

```powershell
irm https://diffodil.glockyco.com/install.ps1 | iex
```

On other systems you need the .NET 10 SDK: `dotnet tool install --global Diffodil`

To update, run the same command again, or `dotnet tool update --global Diffodil`. Your saved builds
stay where they are. To remove Diffodil, delete `~/.local/lib/diffodil` and `~/.local/bin/diffodil`,
or `%LOCALAPPDATA%\Programs\diffodil` on Windows.

## Usage

You need a game that is installed through Steam. If you have mods, build them first. Docs and wiki
pages have to be files in your project, so export them first if your wiki is only online. Then run
this in your project's folder:

```bash
diffodil init
```

Do this before the next update. Steam replaces the old files, and without a copy there is nothing to
compare with. Add the line it prints to your `AGENTS.md`, or to `CLAUDE.md` for Claude Code, so that
your agent uses Diffodil after an update.

After the update, tell your agent:

> The game was updated. Run `diffodil check` and fix what it affects.

The agent then sees something like this:

```text
Marsh, build 100 to 200: 3 open changes, 2 linked to your files, 0 done.

Mods in build 200:
  PriceTag.dll: 1 problem
    patch PricePatch.Postfix: no parameter named coins in Shop.Price

Linked to your files (2):
  Shop.Price +2 -2
    patched in PriceTag.dll (PricePatch.Postfix)
    mentioned in docs/shop.md:1
  items/cap (Moss Cap) changed: price: 3, now 4
    mentioned in docs/shop.md:2

Not linked (1). Read these too, since your files can still be affected:
  Shop: Stock +1 -1
```

When the agent is done, you can read its notes about each change in `diffodil.done.json`.

Run `diffodil guide` for all commands and settings. If your agent supports skills, you can also use
the one in
[`skills/diffodil`](https://github.com/glockyco/diffodil/blob/main/skills/diffodil/SKILL.md).

Don't publish the `.diffodil` folder, because there is code from the game in it. It is ignored by
Git.

## Supported games

Mono games work best, because you get a C# diff of every change. For IL2CPP games, there is only a
list of methods that may have changed, and about half of them were false alarms in tests with three
updates of one game. If there is a `GameAssembly.dll` in the game's folder, it's IL2CPP.

You can check your mods either way. For an IL2CPP game, start the updated game once with MelonLoader
or BepInEx first.

For games with another engine, you can compare the data that you export from them, as SQLite or JSON
files.

Comparing a large game takes up to a minute and about 1 GB of memory. Large data exports can take
more.

## Problems

If something doesn't work, [open an issue](https://github.com/glockyco/diffodil/issues). Please
leave out code and data of the game. For security problems, see [SECURITY.md](SECURITY.md).

## Development

See [CONTRIBUTING.md](CONTRIBUTING.md).
