# Mod format

A mod is a folder inside `mods/`. The loader reads the list of active mods, builds
the resulting files and puts them into a separate folder. The game itself is not
changed during the build.

## Layout

```
mods/
  mods_config.json
  example_balance/
    About/
      About.json
    Data/
      gameplay_variables.json
    Patches/
      trade.patch.json
```

The mod folder name is the mod `id`. It is used in dependencies and in the config.

## About/About.json

```json
{
  "name": "Example Balance",
  "author": "you",
  "version": "1.0.0",
  "gameVersion": "0.6157",
  "description": "Short description.",
  "dependencies": [],
  "loadAfter": [],
  "loadBefore": [],
  "incompatibleWith": []
}
```

| Field | Required | Meaning |
|---|---|---|
| `name` | yes | Display name |
| `version` | yes | Mod version, for example `1.0.0` |
| `author` | no | Author, a warning is shown when missing |
| `gameVersion` | no | Game version the mod supports |
| `description` | no | Description |
| `dependencies` | no | Mods this one needs to work |
| `loadAfter` | no | Load after the listed mods |
| `loadBefore` | no | Load before the listed mods |
| `incompatibleWith` | no | Mods this one conflicts with |

`gameVersion` accepts an exact value (`0.6157.10308.0`), a prefix (`0.6157`)
and a wildcard (`0.6157.*`). By default a mismatch is a warning; with `--strict`
it is an error.

## mods_config.json

The order in the list sets the base load order: the lower an entry, the later it
loads and the more it overrides earlier entries.

```json
{
  "activeMods": ["core", "example_balance"]
}
```

## Data/

Files from `Data/` are copied into the game as is, keeping paths relative to the
game root. For example:

```
Data/gameplay_variables.json   -> gameplay_variables.json
Data/localization/main.csv     -> localization/main.csv
Data/maps/flat_210x175.json    -> maps/flat_210x175.json
```

This is a full file replacement. It fits maps, localization and cases where a
ready file is simpler than describing edits.

## Patches/

A patch is a `*.patch.json` file with a target file and a list of operations.

```json
{
  "file": "gameplay_variables.json",
  "ops": [
    { "op": "replace", "path": "/global_map/trade_paper_cost/normal", "value": 2 },
    { "op": "add", "path": "/global_map/trade_paper_cost/hard", "value": 4 }
  ]
}
```

Supported operations:

| `op` | What it does |
|---|---|
| `add` | Adds a key to an object or an item to an array |
| `replace` | Replaces an existing value |
| `remove` | Removes a key or an item |
| `test` | Checks that the value matches, otherwise the patch fails |
| `merge` | Recursively merges an object with the current value |

The path is a JSON Pointer (RFC 6901). Examples:

| Path | Points to |
|---|---|
| `/` | Root, not allowed |
| `/actor` | Top-level `actor` key |
| `/actor/panic_run` | Nested key |
| `/list/0` | First array item |
| `/list/-` | End of an array, `add` only |

In keys, `/` is encoded as `~1` and `~` as `~0`.

Patches are applied in order: first all `Data/` of the current mod, then its
`Patches/`. Patch files inside a mod are sorted by name.

`test` is useful so a mod does not apply on top of someone else's file version:

```json
{ "op": "test", "path": "/global_map/attack_one_target_cooldown_turns", "value": 10 }
```

If the value does not match, the patch is not applied and the report contains an
error. That is better than silently breaking the balance.

Fractional values may fail the comparison because of number precision, so prefer
checking integer fields or taking the exact value from the file.

## Load order

1. Take the `activeMods` list.
2. Apply `loadAfter` and `loadBefore`.
3. A cycle is an error.
4. A required dependency must be installed and enabled.

## Checks

The loader reports codes that can be used to find the cause:

| Code | Meaning |
|---|---|
| `MOD_NOT_FOUND` | A mod from the config is missing |
| `DEP_MISSING` | A dependency is not installed |
| `DEP_INACTIVE` | A dependency is installed but disabled |
| `INCOMPATIBLE` | Two incompatible mods are enabled together |
| `ORDER_CYCLE` | A cycle in the load order |
| `ABOUT_INVALID` | An error in About.json |
| `PATCH_FAILED` | A patch operation failed |
| `PATCH_TARGET_MISSING` | The file the mod patches is missing in the game |

## Commands

```powershell
# check the config and the order
norland-mods validate --game "D:\...\Norland Story Generating Strategy"

# build the resulting files into a separate folder
norland-mods build --game "D:\...\Norland Story Generating Strategy" --out build

# custom folders
norland-mods build --game "<game>" --mods mods --config mods\mods_config.json --out build

# run the built-in tests
norland-mods selftest
```

`build` does not touch the game. The output is a folder with the changed files and
`manifest.json`, which records what each mod changed.

## Apply and rollback

`build` only assembles files. To put them into the game:

```powershell
norland-mods apply --game "<game>" --build build
```

What happens:

1. `manifest.json` and the presence of all build files are checked.
2. Originals are copied to `<game>/_mod_backup/files/`.
3. The build is copied into the game.
4. `<game>/_mod_backup/state.json` is written.

Rollback:

```powershell
norland-mods restore --game "<game>"
```

It returns the originals byte for byte and removes `_mod_backup`. Files that did
not exist before the mod are deleted.

Check the state:

```powershell
norland-mods status --game "<game>"
```

Rules:

- only one apply can be active until `restore` is done;
- close the game before applying, otherwise files may be locked;
- if something goes wrong, `restore` puts everything back.

## Current limits

- Patches work with JSON only. CSV and maps are changed through `Data/`.
- Code mods (`Assemblies/`) are not loaded yet.
- Apply does not check whether the game is running. Locked files produce an error.
- JSON formatting is normalized after patching; comments and key order are not
  preserved.
