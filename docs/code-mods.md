## Code mods

Regular mods change data files. Code mods change the game logic itself. In Norland this is harder than in games with an open scripting layer.

### YYC build

Norland is built with the YoYo Compiler (YYC). The GML code from `data.win` is compiled into machine code and lives in `Norland.exe`, not in bytecode.

Check with the UndertaleModTool CLI:

```
UndertaleModCli info data.win
  Is GMS2 - True
  Is YYC - True

UndertaleModCli dump data.win
  The game was made with YYC (YoYo Compiler), which means that the code
  was compiled into the executable. There is thus no code to dump.
```

What this means in practice:

- `data.win` holds resources: sprites, sounds, fonts, strings, names, rooms. It has no GML bytecode.
- GML cannot be edited through `data.win` as in a regular GameMaker game.
- Code can only be changed at the native binary level: patch `Norland.exe`, detour functions or inject a DLL.

### Function map

GML function names are kept in `Norland.exe`. The `.data` section holds a table of 24-byte records:

- a pointer to the function name;
- a pointer to the function start in `.text`;
- a third service pointer.

The `symbols` command reads that table and checks the found addresses against the `.pdata` unwind table. A match means the address is a real function entry point.

```
norland-mods symbols --game "<game>" --out symbols.json
```

Example output for version `0.6157.10308.0`:

```
Functions:  41345
Extents:    40172 matched against .pdata
```

Table contents:

- `gml_Script_*` - regular scripts, about 39 thousand;
- `gml_GlobalScript_*` - global scripts, about 2 thousand;
- `gml_Object_*` - object events;
- `gml_Room_*` - room creation code.

Each record in `symbols.json` has `Name`, `Rva` and, if the address was found in `.pdata`, `EndRva`. The `Rva`-`EndRva` pair gives the function bounds.

Search by name:

```
norland-mods symbols --game "<game>" --name building_rotation_to_angle
```

```
0x0019D6D0-0x19D977  gml_Script_building_rotation_to_angle
```

### What the map gives

The function map is the base for tools:

- a hook point for logs and debug windows;
- finding the right logic by name without full decompilation;
- testing hypotheses about where a specific rule is calculated.

To compare functions between game versions, rebuild the map and match records by name.

### Calling conventions

Functions are built by MSVC for x64: arguments in `rcx`, `rdx`, `r8`, `r9`, then the stack. The prologue is standard:

```
mov qword ptr [rsp + 8], rbx
mov qword ptr [rsp + 0x10], rbp
...
push rdi
sub rsp, 0x50
```

GML functions also use the `YYRValue` structure for arguments and return values. Before hooking a specific function, its prologue must be parsed to understand which registers it reads and where it writes the result.

### Hook check

The `hook` command installs and removes a hook on one direct call. It does not change files on disk and only works with a running process.

```
norland-mods hook --game "<game>" --name gml_Script_gui_main_menu_base --caller gml_Script_gui_main_menu --seconds 20
```

How it works:

- the function RVA is found by name in the symbol table;
- the `.text` section is scanned for direct `call rel32` instructions to that address;
- the call inside the function given by `--caller` is selected;
- executable memory is allocated next to the call site;
- a cave is written there: it saves the arguments, increments the counter, then jumps to the target function start;
- the five call bytes are replaced with a `call` into the cave;
- the game threads are suspended while writing and then resumed;
- after `--seconds` the original five bytes are restored and the memory is freed.

The cave counts calls and passes control to the original function, so the prologue and return are unchanged. The counter is read from the process and printed to the console.

### Call arguments

The cave stores the four integer arguments that live in `rcx`, `rdx`, `r8` and `r9` on x64. The write happens before the jump into the function and does not change the registers, so the function receives them as usual.

The `--log` flag adds the latest values of those registers to every counter line:

```
norland-mods hook --game "<game>" --name gml_Script_gui_main_menu_base --caller gml_Script_gui_main_menu --seconds 20 --log
```

```
  +     2  total 2  rcx=0x1 rdx=0x0 r8=0x7FF6A1C03120 r9=0x0
```

The values update on every poll, not on every call: between polls you see the state of the latest hit. For functions that use `YYRValue`, the register holds a pointer to the structure, not the number itself. Parsing that structure is the next step.

Both hook kinds are checked automatically. `norland-mods selftest` starts a separate process with a small machine-code loop, installs a direct call hook and an entry detour, and checks the counter and arguments. A hook inside a live game process is not needed for that.

List call sites without installing anything:

```
norland-mods hook --game "<game>" --name gml_Script_gui_main_menu_base --list
```

```
Function:   gml_Script_gui_main_menu_base (rva 0x3817210)
Call sites: 2
  * rva 0x388ABCE  in gml_Script_gui_main_menu
    rva 0x392D767  in gml_Script_gui_pause_menu
```

Check on version `0.6157.10308.0`: hooking the call from `gml_Script_gui_main_menu` worked, the counter grew, the game kept running, and the call was restored after removal. On a static main menu the function is called rarely, so the counter is small. For frequent calls, pick a function of the active screen with `--list` and `symbols`.

`hook` only changes code in the memory of a running process. Restarting the game restores everything.

### Function entry detour

A direct call is not always caught: the engine calls object events through a function table, not through `call rel32`. For those places there is the `--entry` mode. It replaces the first bytes of the function with a jump into the cave.

```
norland-mods hook --game "<game>" --name gml_Object_o_main_menu_Step_0 --entry --seconds 10
```

The cave in this mode:

- saves the arguments;
- increments the counter;
- runs the copied first instructions of the function;
- jumps to the rest of the function after them.

The first instructions must be whole and must not depend on their address. The usual prologue `mov [rsp + 8], rbx` works: it does not use RIP. If the prologue cannot be parsed, the command refuses to install the hook and changes nothing.

Check on version `0.6157.10308.0`: an entry detour on `gml_Object_o_main_menu_Step_0` gave 611 calls in 10 seconds, about 60 per second. The game kept running, and after removal the function was called as usual.

### Limits

- Addresses are tied to the game version. After a Steam update the map must be rebuilt.
- Hooks run inside the game process. A hook bug crashes the game, so tests run separately from the main install.
- A direct-call hook only catches `call rel32`. Calls through pointers, tables and a virtual machine are only caught by an entry detour.
- An entry detour needs a supported prologue. Functions that start with a RIP-relative instruction or unusual code are not supported yet.
- `symbols.json` is not stored in the repository: it is derived from the binary of a specific version. Get it with the `symbols` command.
- A function map alone is not enough for co-op. State structures and a way to read and change them are needed, then a network layer.

### Work order

1. Direct and function-entry hooking. Done and tested on a running game.
2. Argument logging for the hooked function. Done for `rcx`, `rdx`, `r8`, `r9`; the return value and `YYRValue` parsing are not done yet.
3. State dump: find the serialization functions and the structures they read.
4. State sync between two processes. This is a separate large layer, not a single change.
