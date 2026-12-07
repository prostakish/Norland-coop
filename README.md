# Norland Mods

Mod system and tools for Norland. A base for future co-op experiments.

## What works

- data mods: file replacement and targeted JSON edits;
- load order, dependencies, game version checks;
- build into a separate folder, the game install is left untouched;
- apply with backup and full rollback;
- window manager and command line;
- function map of the native binary for code mods;
- hooking a direct call and detouring a function entry in a running game, with a counter, argument log and automatic removal.

## Layout

```
src/Norland.ModLoader          library: mods, patches, build, apply
src/Norland.ModLoader.Cli      command line
src/Norland.ModLoader.Manager  WinForms window
mods/                          example mods
docs/                          format and tool documentation
tests/fixtures                 self-test data
```

## Quick start

Requires .NET SDK 8 or the prebuilt files from `dist`.

Build the solution:

```
dotnet build NorlandMods.sln
```

Open the manager:

```
dotnet run --project src/Norland.ModLoader.Manager
```

Or build a single exe without a .NET install:

```
powershell -ExecutionPolicy Bypass -File scripts/publish.ps1
```

The result appears in `dist/`: `NorlandMods.exe` and `norland-mods.exe`.

## Mods

A mod lives in `<game>/mods/<id>` and contains `About/About.json`.

Full file replacement:

```
<id>/Data/localization/main.csv
```

Targeted JSON edit:

```
<id>/Patches/balance.patch.json
```

`mods_config.json` sets the order and the active mods. See `docs/mod-format.md` for details.

## Command line

```
norland-mods validate --game "<game>"
norland-mods build    --game "<game>" --out build
norland-mods apply    --game "<game>" --build build
norland-mods restore  --game "<game>"
norland-mods status   --game "<game>"
norland-mods symbols  --game "<game>" --out symbols.json
norland-mods hook     --game "<game>" --name <function> [--caller <function>] [--entry] [--seconds <n>] [--log]
norland-mods selftest
```

Close the game before `apply` and `restore`. Originals are stored in `<game>/_mod_backup` and restored by `restore`.

## Documentation

- `docs/mod-format.md` - mod and patch format;
- `docs/manager.md` - window manager;
- `docs/code-mods.md` - code mods, YYC build and function map.

## Status

Data mods work and have been tested against the installed game. Code mods are still in the research stage: the game is built with the YoYo Compiler, and the GML lives in `Norland.exe` as machine code. `symbols` extracts function names and addresses; `hook` installs and removes a direct-call hook in a running game.

Hooking was tested on version `0.6157.10308.0`: a direct call produced 2 hits in 20 s on a static menu, and an entry detour on `gml_Object_o_main_menu_Step_0` produced 611 calls in 10 s. The game kept running and the code was restored after removal.

With `--log`, the latest `rcx`, `rdx`, `r8` and `r9` values are printed. `norland-mods selftest` starts a separate process with machine code, installs both hook kinds and checks the counter and arguments. The game is not needed for that check.

Co-op needs a network layer and access to game state. That is a separate large stage, not a ready feature.

## License

MIT, see `LICENSE`.

## Original co-op notes

The repository started as a co-op research log. Those notes are kept here for history.

> Trying to find out if co-op is possible in Norland.
>
> I honestly don't know yet. The devs have said it isn't, there's no official
> modding API and no Steam Workshop, and mods only work through a third-party
> DLL loader. But as far as I can tell nobody has actually sat down and tried,
> so this repo is where I'll dump whatever I find.
>
> ### Where things stand
>
> Nothing works. No mod, no prototype, just research. If that changes, it'll
> be written here.
>
> ### What I know so far
>
> - Norland is in Early Access (Long Jaunt / Hooded Horse).
> - No official modding API and no Steam Workshop.
> - Mods load through a third-party DLL loader.
> - The devs' position is that multiplayer is "not possible in this genre".
> - Someone else is already looking into it: cranebeaker/coop-anything#285
>
> ### What I want to check
>
> - Can the engine be hooked at all, or is it fully locked down?
> - Is the simulation deterministic? If it isn't, co-op is probably dead
>   before it starts.
> - What would multiplayer even mean here: two players running one kingdom,
>   or separate kingdoms on one map?
> - Is there any way to sync state without rewriting half the game?
>
> ### If you know something
>
> Open an issue. Especially if you've poked at the assemblies or tried modding
> the game yourself. I'd rather be corrected than keep guessing.
