## Manager

Besides the command line there is a `Norland.ModLoader.Manager` window. It does
the same thing with a mouse.

- `Game` field - the folder with `Norland.exe`, remembered between runs;
- mod list: a checkbox enables a mod, `Up` / `Down` change the order;
- `Apply` builds and installs mods, `Restore` returns the originals;
- `Launch game` starts Norland;
- the log at the bottom shows errors and warnings.

The mod folder is `<game>/mods`. The manager creates it on first run.
A mod is placed there as a whole folder with `About/About.json`.

If the game is running, `Apply` and `Restore` are not performed: close Norland first.
