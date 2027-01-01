# Sample: Bulb & Barrow

An invented game about a stall for flower bulbs, in two builds, with a small project that depends on
it: two mods, docs, a wiki and exported data. The website shows it, and each release binary has to
handle it.

To try it, you need a clone of this repository, Bash and the .NET 10 SDK. On Windows, use Git Bash.
Run this in the repository's folder:

```bash
sample/build.sh /tmp/sample 100
export DIFFODIL_STEAM=/tmp/sample/steam
cd /tmp/sample/project && diffodil init --store ../builds
cd - && sample/build.sh /tmp/sample 200
cd /tmp/sample/project && diffodil check
```

## What build 200 breaks

| File                  | Needs work because                                                           | Diffodil                        |
| --------------------- | ---------------------------------------------------------------------------- | ------------------------------- |
| `mods/SalesLog`       | `Stall.Sell` calls its parameter `amount` now, so Harmony can't fill `count` | Lists a problem of the mod      |
| `mods/PriceBoard`     | Labels of 1,000 and more have a separator now, which `int.Parse` refuses     | Links the changed method        |
| `docs/watering.md`    | A second watering on the same day does nothing now                           | Links the changed method        |
| `docs/visitors.md`    | 20 % haggle instead of 15 %, and Odalys is called Odette                     | Links the method and the record |
| `docs/seasons.md`     | There is a fourth season, Thaw                                               | Lists the season without a link |
| `wiki/King Alfred.md` | It sells for 1450 instead of 1200                                            | Links the record                |
| `wiki/Snowdrops.md`   | Double Snowdrop is called Twin Snowdrop, and Giant Snowdrop blooms in Thaw   | Links the records               |

`docs/stall.md` and `wiki/Crocuses.md` need nothing. The first one names a changed method, but what
it says is still true.
