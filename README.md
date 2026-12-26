# Strength Mining Blend Meitou

`MeitouMiningBlend`: a MeitouClient code mod for Kenshi. **Hand mining uses and trains Strength and Labouring, half and half** (the ratio can be changed). **It
works by itself: KPAF is not needed.** Published on the Steam Workshop as item
[3863276862](https://steamcommunity.com/sharedfiles/filedetails/?id=3863276862).

In Kenshi a job has a single skill. It sets both how fast the work goes and which skill gains the experience. Hand mining uses Labouring.
Without a code mod, a 50/50 split of two skills is not possible. This mod adds the split.

## Which mines

**The base game's hand mines.** These are buildings whose job is one of the base game's three hand-mining jobs and that a character works by
hand. The jobs are *Ore mine* (iron, `1869`), *Stone mine* (`1517`) and *copper mine* (`42251`), all on Labouring. The buildings are found in
the game data at start. In the base game, as MeitouClient 0.49.1 loads it, there are 14:

| Building | Id | Job |
|---|---|---|
| Ore Mine, Ore Mine II | 2056, 2094 | Ore mine |
| Iron Resource, Iron Rock, Small Iron Resource | 42248, 14521-rebirth, 99107 | Ore mine |
| Stone Mine, Stone Mine II, III, IV | 1509, 2071, 2072, 2073 | Stone mine |
| Quarry Mine A, B | 47945-Newwworld, 47948-Newwworld | Stone mine |
| Stone Resource | 42250 | Stone mine |
| Copper Resource, Small Copper Resource | 42249, 99106 | copper mine |

**Drills are not hand mines.** They share these jobs, so the mod tells them apart by building: **a drill draws power** (its building's
`power output` is negative). The mod leaves these 9 alone:

- Ore Drill, Ore Drill II, Ore Drill III (Automated): Ore mine;
- MeitouClient's own Copper Ore Drill, II, III: copper mine;
- Stone Mine V, VI, VII (powered): Stone mine.

The mod never matches "any Labouring job that mines ore". A mod's own Labouring mining job on another functionality is not a hand mine.

**Strength jobs.** A mine or rock whose job uses **Strength** and mines iron, stone or copper blends too. Examples are KPAF 0.2.2's "Hard
labor uses strength" and lucidmadness's original mod. The same building test applies, so a drill never blends. KPAF 0.2.2 also puts the
powered Stone Mine V–VII on Strength, and they stay as they are. No base-game job uses Strength. A job is one kind or the other, never both,
so no mine blends twice.

Caged prisoners do not work machines, so they are not affected.

## What it does at a hand mine

- **Work speed** comes from the blended skill: `Strength share x Strength + (1 - share) x Labouring`, 50/50 by default. The game turns that
  skill into a speed with its own formula (`0.5 + 0.9 x skill / 100`).
- **Experience** runs through the game's own experience step twice, once per skill:
  - the game's own call, for the job's own skill (Labouring at a base-game mine, Strength at a KPAF mine);
  - one call the mod adds, for the other skill.

  The game's experience-filter API gives each call its skill's share. It touches only these two gains of that worker, skill and tick, each
  once. The two parts add up exactly to what the game alone would have given, so no experience is created or lost, including rounding and
  very small gains. Experience settings and other mods' experience filters apply as usual.
- **Who:** player operators, NPC workers and slaves (`TownOperate`).
- **When it equals the game:**
  - the mod switched off;
  - a base-game (Labouring) mine at 0 % Strength;
  - a Strength mine at 100 % Strength.

  The outcome is then byte for byte the game's, world hash included.

**Nothing else changes:** no other job, no other experience, and no game data (hunger rate, output, storage and the jobs themselves stay as
they are).

## Settings (Mods page)

| Setting | Default | What it does |
|---|---|---|
| Blend Strength and Labouring for hand mining | On | Off: the game's own single-skill job. |
| Strength share (%) | 50 | 0 to 100 in steps of 5. Labouring gets the rest. 0: Labouring only, the base game's job. 100: Strength only. |
| Status (MeitouMiningBlend 1.0.0), read-only | — | Whether the blend runs, how many hand mines blend at this share, and faults. |

The status row is kept short so the page shows it whole. Its label names the mod's version. Examples:

- `Active: 14 hand mines blend`
- `Off: switched off`
- `Off: at 0 % every mine is the game's job`
- `Off: this MeitouClient version is not checked`

The notice and the log name the MeitouClient version.

Settings take effect at once. Nothing is written into saves, so the mod can be added or removed at any time.

## Requirements

- MeitouClient **0.49.1** (code-mod API 10). The mod is built and tested for that version only (see the version check below).
- No other mod.
- To build: the .NET 11 SDK and an installed MeitouClient 0.49.1 (`~/.local/share/Meitou/versions/0.49.1`; otherwise pass
  `-p:MeitouGameDir=<folder>`).

## Install

Copy `bin/Release/MeitouMiningBlend/` to `<Kenshi>/mods/MeitouMiningBlend/` and enable the mod in the launcher. The folder holds:

- `MeitouMiningBlend.dll`
- `meitou.json`
- `MeitouMiningBlend.mod`
- `_MeitouMiningBlend.info`
- `_MeitouMiningBlend.img`

Load order does not matter for the blend. The mod reads the hand mines from the game data as loaded, after every data mod.

Build with `~/.dotnet/dotnet build -c Release`. The build stops if any text in the `.mod` header is over 8,000 bytes, because FCS cannot read
a header text over 8,192 bytes and crashes. The description is 2,170 bytes. The released DLL carries no test code: the tests' hooks are
compiled into Debug builds only.

The `.info`, `.img` and `.mod` are the Workshop item's own (item 3863276862). The `.info` carries that id, so FCS updates the item instead of
making a new one. `tools/description.txt` holds the same description as the `.mod`.

## The version check, and its limit

The mod changes the inside of two game methods with Harmony:

- `ProductionSystem.WorkStep`: prefix, postfix and finalizer;
- `ProductionSystem.ProduceStep`: prefix.

It also calls the game's own `OperatingXp` and `Effective`, and matches a running machine by the building id and job that
`MachineData.From` sets. It is safe only where all of these behave as in the version it was checked against.

So, once at start, the mod reads the IL of **13 game methods** and makes a fingerprint of each: the two it patches, the methods it calls, the
callers it relies on, and `MachineData.From`. It also lists every method in the game that calls `WorkStep`, `ProduceStep`, `OperatingXp` or
`Effective`. This is the same canonical fingerprint check as MeitouPathfinding 2.1.1. Both must equal MeitouClient 0.49.1's exactly.

- **Same fingerprints:** the mod installs. A later MeitouClient release whose methods have not changed keeps working without an update.
- **Anything else** (an older version, or a newer one in which any of these methods changed): **the mod installs nothing**. It shows a short
  notice naming the MeitouClient version and the mod version, and the status row says so. Hard labour then works as in the base game (one
  skill per job) until an updated MeitouMiningBlend is out.
- **At run time:** if a patch fails to install, or the speed patch finds that the work step's speed is not the game's value for the job's own
  skill, the mod leaves the game's own value alone, logs it once and counts it. Three faults turn it off for the session.

**The honest limit:** the production methods changed in 1 of the last 2 MeitouClient releases checked:

- 0.47.1 to 0.48.0: no change;
- 0.48.0 to 0.49.1: `WorkStep` changed, and `ProduceStep` gained a parameter.

Expect the mod to need an update after roughly every other MeitouClient release. Until the update is out it turns itself off safely; it
never runs on code it has not checked.

**Why `OperatingXp` is not patched:** its IL is 70 bytes, too small to patch reliably. The game runs with tiered compilation off, and a
caller may inline a small method, so the patch could be skipped. Instead the mod calls `OperatingXp` itself for the added skill. It scales
the game's own call, which follows `WorkStep`, through the experience filter.

## Multiplayer

- **Every player needs the mod**: the game checks that code mods match.
- **The settings belong to the host.** The host sends the switch and the Strength share to every player as a networked command
  (`mining-blend`, taken only from the host, seat 0). Every machine that runs the world uses the same values; a joined player's own settings
  do not apply.
- **The world hash holds no setting.** Everything the blend changes (the workers' skills, the output, the skill-in-use mark) is world state
  the game hashes anyway. So a world whose jobs all ran as the game's hashes as the game's (tested); if a player's tuning differed, the hash
  would differ at the first blended step.

## How it relates to KPAF

The mod works by itself, and KPAF is not needed. KPAF 0.2.2's "Hard labor uses strength" moves 14 hand mines onto Strength jobs of its own.
This mod blends those as Strength jobs, and the base game's hand mines that KPAF leaves on Labouring (Ore Mine and Ore Mine II) as Labouring
jobs. Without KPAF (and from KPAF 0.2.3, which removes that setting), all 14 base hand mines blend as Labouring jobs. Drills are untouched
either way.

## Tests

Build with `~/.dotnet/dotnet build tests/MeitouMiningBlend.Tests -c Debug`. Then run
`cd tests/MeitouMiningBlend.Tests/bin/Debug/net11.0 && ~/.dotnet/dotnet MeitouMiningBlend.Tests.dll`. This is a console runner whose exit
code is the number of failed checks. Do not use the apphost, and do not build with `-o` into another folder. One test reads the real base
game data, so set `KENSHI_PATH`. The runner works on MeitouClient 0.49.1 and checks:

- **Speed:** Strength jobs and base-game Labouring jobs (iron, stone, copper) at several Strength/Labouring pairs and at 0 %, 50 % and 100 %.
  The run uses a real world with the game's ProductionSystem. Each job is bitwise the game's at its own end (0 % for a Labouring job, 100 % for
  a Strength job).
- **Experience:** at 0 %, 30 %, 50 % and 100 %, each gain is exactly its skill's share, the parts add up to the game's own amount tick by tick,
  and other experience filters run before and after. Separate checks cover the smallest gains and 200,000 random amount/share pairs.
- **Scope:**
  - drills worked through `TownOperate` are unchanged, including a powered mine on a Strength job;
  - a Labouring mine on another functionality is unchanged;
  - other jobs and other experience are unchanged;
  - no job blends twice;
  - NPC workers blend through `TownOperate`.
- **No KPAF:** the data without any Strength mining job blends the base mines. The real base data gives exactly the 14 hand mines and 9 drills
  listed above.
- **Patches:** every patch is actually hit, at a Strength mine and at a base-game mine (the test fails if a hook never runs).
- **Hash and threads:** each job kind, off and at its own end, equals the game's world hash. The world hash is the same on 1 and 4 threads.
- **Faults:** the speed check for both kinds keeps the game's value, and three faults turn the mod off.
- **Version gate:** an unknown fingerprint turns the mod off, and the notice names both versions. Changes to the reader list are also caught.
- **Settings:** the settings pass the game's own settings reader. The command codec and the host-only rule work. Every status row fits the
  page.
- **Workshop files:** the `.mod` header (every text at most 8,000 bytes, description at most 7,700) and the `.info`, `.img`, versions and
  licence.

`print-known <file>` regenerates `Engine/KnownPrints.cs` from the installed version, for an update.

## Changes

See [`CHANGELOG.md`](CHANGELOG.md).

## Licence

MIT ([`LICENSE`](LICENSE)), copyright 2026 kayser195. MeitouClient, which the mod runs in, is GPLv3 and its own. The mod calls MeitouClient's
code and contains none of it.
