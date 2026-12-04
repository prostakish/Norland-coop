# Norland co-op

Trying to find out if co-op is possible in Norland.

I honestly don't know yet. The devs have said it isn't, there's no official
modding API and no Steam Workshop, and mods only work through a third-party
DLL loader. But as far as I can tell nobody has actually sat down and tried,
so this repo is where I'll dump whatever I find.

## Where things stand

Nothing works. No mod, no prototype, just research. If that changes, it'll
be written here.

## What I know so far

- Norland is in Early Access (Long Jaunt / Hooded Horse).
- No official modding API and no Steam Workshop.
- Mods load through a third-party DLL loader.
- The devs' position is that multiplayer is "not possible in this genre".
- Someone else is already looking into it: cranebeaker/coop-anything#285

## What I want to check

- Can the engine be hooked at all, or is it fully locked down?
- Is the simulation deterministic? If it isn't, co-op is probably dead
  before it starts.
- What would multiplayer even mean here: two players running one kingdom,
  or separate kingdoms on one map?
- Is there any way to sync state without rewriting half the game?

## If you know something

Open an issue. Especially if you've poked at the assemblies or tried modding
the game yourself. I'd rather be corrected than keep guessing.

## License

MIT
