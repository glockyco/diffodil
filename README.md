# Diffodil

A command-line tool for people who maintain mods, wikis or databases for Unity games. After a game
update it shows what changed in the game's code and in the data you extracted from it, and lists
first what your own mods and texts depend on. It also checks that built mods still fit the new
version.

It reads files only. It never starts a game or changes an installation.

## Setup

Install the .NET 10 SDK, or enter the pinned environment with `nix develop`. Then install the tool
from a checkout:

```bash
dotnet pack src/Diffodil
dotnet tool install --global Diffodil --add-source artifacts
```

## Keep a build

Steam deletes the old code files when it updates a game. Copy them while they are installed:

```bash
diffodil keep \
  --game-dir "<Steam>/steamapps/common/Erenshor" \
  --app-manifest "<Steam>/steamapps/appmanifest_2382520.acf" \
  --store ~/Documents/game-builds/erenshor
```

This creates `~/Documents/game-builds/erenshor/<build number>` with the code files and a
`build.json` that records their SHA-256, the build number and the Unity version.

| Kind of game | Files                                                                                           |
| ------------ | ----------------------------------------------------------------------------------------------- |
| Mono         | `Assembly-CSharp.dll`, and each assembly of the game's own code that you name with `--assembly` |
| IL2CPP       | `GameAssembly.dll` and `global-metadata.dat`                                                    |

The command stops when Steam has not finished an update, and when the store already holds other
files for the same build. Running it twice for one build does no harm. Use one store folder for each
game.

## Compare two builds

```bash
diffodil code \
  ~/Documents/game-builds/erenshor/27450925 \
  ~/Documents/game-builds/erenshor/27574246 \
  --links diffodil.toml \
  --references "<Steam>/steamapps/common/Erenshor/Erenshor_Data/Managed"
```

`--references` names a folder with the game's other assemblies. It only makes the C# in the report
easier to read.

The report goes to `.diffodil/<old>-<new>/`, or to the folder that you pass with `--out`:

| File          | Content                                                                                                            |
| ------------- | ------------------------------------------------------------------------------------------------------------------ |
| `report.md`   | Changes that something of yours depends on, each with the places and the C# diff. Then the other changes, by type. |
| `diffs/`      | The C# diffs of the other changes, one file for each type                                                          |
| `report.json` | The same for other tools                                                                                           |

**Do not publish a report.** It holds the game's code. The folder has its own `.gitignore`, so Git
leaves it out.

### Say what depends on the game

A links file tells the tool where your project names the game's code. Paths count from `root`, which
counts from the links file. [`examples/`](examples) has the files for Erenshor and Ancient Kingdoms.

```toml
root = "."

# Built mods. The tool finds every game member that they call, read, write or patch with Harmony, and members that they
# look up by name.
[mods]
files = ["src/mods/*/bin/Release/**/*.dll"]

# Texts and code.
[text]
files = ["docs/**/*.md", "website/src/**/*.ts"]
exclude = ["**/tests/**"]

# JSON files whose entries name a type and a member.
[[structured]]
files = ["facts.json"]
items = "facts" # the property that holds the list
type = "type"
member = "method"
id = "id"
tag = "code-fact:" # optional: text before an entry's ID where [text] files use it
only = { variants = "main" } # optional: skip entries for other variants
```

In texts, the tool finds these forms:

| Form                                                | Meaning                                                             |
| --------------------------------------------------- | ------------------------------------------------------------------- |
| `server-scripts/Player.cs:Attack`                   | A citation. It must name a member, a type or a key of a text table. |
| `Source: server-scripts/Player.cs:Attack,Heal`      | Several citations. Comment lines below can add `Pet.cs:Attack`.     |
| `Player.Attack` or `Player.cs:Attack` anywhere else | A mention. It counts when the old build has the member.             |

The command ends with exit code 1 when a citation or a structured entry names something that neither
build has. A mention that matches nothing is ignored. A pattern that matches no file and an unknown
key are errors, because they would hide links.

A citation of a Mirror command such as `CmdFishing` also covers `UserCode_CmdFishing`, which holds
its code in the build.

## Compare the extracted data

```bash
diffodil data \
  variants/main/backups/build-27450925/database/erenshor-main-raw.sqlite \
  variants/main/backups/build-27574246/database/erenshor-main-raw.sqlite \
  --links diffodil.toml
```

Each build is a SQLite database or a folder of JSON files. Compare what you extracted before your
own code processes it, or changes in that code show up as changes in the game. Keep the data of the
old build, because an update can't be compared without it.

The report goes to `.diffodil/data-<old>-<new>/`, or to the folder that you pass with `--out`.
`report.md` starts with what needs a look and then lists the changed records, each with its name and
with the old and new value of every field. `tables/` has a file for each table with all of its
changes, and `report.json` has the same for other tools.

| Section         | Content                                                                                                                                                                              |
| --------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Problems        | Tables and columns that are gone or lost their values, a table that lost a tenth of its rows or doubled, and tables that can't be compared                                           |
| New values      | A value that is new in a column with at most 20 different texts, such as a new class, with every column that holds it. New tables and columns follow in their own list.              |
| Renamed records | The same thing under another key or another name. Rows that refer to it by its key count as unchanged.                                                                               |
| Texts           | The files of `[text]` in the links file that hold the name of a changed record or a key that no longer exists. Names of one word are left out, because they stand in too many texts. |
| Changes         | The changed, new and gone records of each table                                                                                                                                      |
| Never filled    | Tables and columns that hold nothing or 0 in both builds. A part of the export can have broken long ago.                                                                             |

The command ends with exit code 1 when it finds a problem, also one that the game's update explains.
It ends with exit code 2 when it can't compare at all, such as when both builds are the same export.

### Say what to leave out

The order of rows and of the entries in a list doesn't count, nor does a difference below a
millionth in a number. Random IDs that every export of a Unity project makes anew, such as GUIDs and
`GlobalObjectId`, show as `*` and don't count either. The report names their columns. The rest of
the noise depends on the export, so name it in the links file:

```toml
[[data.ignore]]
tables = ["ObjectHierarchy"]
columns = ["*.Guid", "LootTablePoolSlots.Position"] # Table.Column, where * stands for any text
reason = "Every export numbers the objects anew." # required

[data.keys]
item_class_requirements = ["item_id", "class_id"]
```

`data.keys` names the columns that tell the rows of a table apart. Without it the tool takes the
table's primary key, the `id` of a JSON entry, or the first columns that are unique together. A rule
that fits no table or column of either build is an error.

When a key turns out to be only a row number, the tool reports the table as a problem and doesn't
compare its rows.

## Check mods

```bash
diffodil mods Sprint.dll AdventureGuide.dll \
  --references ~/Documents/game-builds/erenshor/27574246 references/game references/lunaris
```

The command reports missing types and members, Harmony targets that don't exist or fit several
overloads, patch parameters that the game can't fill, and members that a mod looks up by a constant
string on a known type. It ends with exit code 1 when it finds a problem.

When two reference folders have the same assembly, the first one counts. Put the kept build first.
Reference assemblies that hold only public names can't show whether a private member exists, so the
command lists those targets as "cannot check".

## How it decides

For a Mono game the tool compares what the compiler wrote for each member, not decompiled text.
Another decompiler version, another order of members or a new lambda elsewhere in the class changes
nothing. Code of lambdas, coroutines and local functions counts as part of the method that contains
it, and a field's default value as part of the field.

For an IL2CPP game it compares machine code, after it replaced addresses with the names and values
they stand for. Such changes are called "possibly changed":

|                                               | Ancient Kingdoms 0.10.9.4 to 0.10.9.5 | 0.10.9.5 to 0.10.9.6 |
| --------------------------------------------- | ------------------------------------- | -------------------- |
| Methods compared                              | 11,567                                | 11,788               |
| Methods whose code really changed             | 159                                   | 43                   |
| Of those, reported                            | all                                   | all                  |
| Share of reported methods that really changed | 44 %                                  | 58 %                 |

The truth came from the game's Mono server, which shares the code. The report has no C# for an
IL2CPP game.

## Limits

- A link says that you depend on a changed member. Read the diff to see whether your text or mod is
  affected.
- A text that explains the game without naming its code has no link. Read the other changes too.
- The compiler copies constants and enum numbers into a mod, so a mod that uses one has no link to
  it.
- A change on a game's server is in no file and can't be seen.
- The data comparison sees only what your export holds. A field that the export never read is
  missing in both builds, and no report mentions it.
- A text that states a number without the full name of its record has no link to it.
- When a table has no key and no unique columns, a changed row shows as one gone and one new row.
- An IL2CPP comparison was measured with the same Unity version on both sides. Expect many more
  false reports after a Unity upgrade.
- IL2CPP support ends at metadata version 106, because the LibCpp2IL on NuGet reads no newer one.
  Its unreleased version reads 112, which Unity 6000.7 writes, so update the package once it is
  published. For Ancient Kingdoms compare the assemblies of its server.

## Memory and time

One comparison of the code of two builds on an Apple M5 Pro:

| Game                     | Peak memory | Time       |
| ------------------------ | ----------- | ---------- |
| Erenshor                 | 0.3 GB      | 4 to 10 s  |
| Ancient Kingdoms, server | 0.4 GB      | 14 to 18 s |
| Hoofprint Bay            | 0.5 GB      | 3 s        |
| Afallon                  | 0.7 GB      | 7 s        |

And of their data, with the links files in `examples/`:

| Game                               | Rows in each build | Peak memory | Time     |
| ---------------------------------- | ------------------ | ----------- | -------- |
| Erenshor, raw database             | 80,133             | 0.2 GB      | 3 to 6 s |
| Ancient Kingdoms, JSON export      | 16,287             | 0.2 GB      | 3 s      |
| Ancient Kingdoms, built `.db` file | 118,553            | 0.4 GB      | 3 s      |

The tool reads one IL2CPP build after the other and keeps only its digests. It stops when it needs
more than 2 GB.

## Development

```bash
nix develop
dotnet tool restore
lefthook install
dotnet test Diffodil.slnx
```

The tests compile small classes, so the repository holds no game files. `ControlledEditTests` has 39
known edits that guard the comparison of code, and `DataCommandTests` plants each kind of change in
a small database. Add a case there before you change what counts as a change.
