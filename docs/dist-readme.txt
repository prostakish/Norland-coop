Norland Mods
============

NorlandMods.exe   window manager
norland-mods.exe  command line version

Mods live in <game>\mods, each mod is a folder with About\About.json.
Close the game before applying.

Manager:
  1. Point to the folder with Norland.exe.
  2. Tick the mods you need and set the order with the Up and Down buttons.
  3. Apply - install, Restore - return the originals.
  4. Launch game - start Norland.

Command line:
  norland-mods.exe validate --game "<game>"
  norland-mods.exe build    --game "<game>" --out build
  norland-mods.exe apply    --game "<game>" --build build
  norland-mods.exe restore  --game "<game>"
  norland-mods.exe status   --game "<game>"
  norland-mods.exe symbols  --game "<game>" --out symbols.json
  norland-mods.exe hook     --game "<game>" --name <function> [--caller <function>] [--entry] [--seconds <n>] [--log]

Originals are stored in <game>\_mod_backup and returned by restore.

The code tools symbols and hook work with the installed game. hook changes code
only in the memory of a running process and removes the hook itself.
