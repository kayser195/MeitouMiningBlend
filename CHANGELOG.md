# Changelog

## 1.1.0

The mod no longer turns itself off when MeitouClient is updated.

- A new version or changed code only gives a log line. The mining speed and the experience split are now two parts; one turns off, alone and
  with a notice, only when a method it hooks into is gone or no longer fits, or its code fails three times.
- The hooked methods are found by name and by the values the mod needs. The speed is multiplied when the game's own is not the expected one, and
  the second skill's experience is added only after the game's own.
- The settings page no longer mentions the KPAF setting that KPAF 0.2.3 removed.
- Tested on MeitouClient 0.49.1, 0.50.0 and 0.52.0. Settings and game results are unchanged. `.mod` header version 2.

## 1.0.0 (2026-12-25)

First release, for MeitouClient 0.49.1. Works by itself; KPAF is not needed.

- Hand mining works at a blend of Strength and Labouring and trains both: work speed from `share x Strength + (1 - share) x Labouring`,
  experience through the game's own step once per skill, split exactly by the game's experience-filter API. Player operators, NPC workers
  and slaves.
- Hand mines: the base game's (the Ore, Stone and Quarry mines and the iron, stone and copper rocks, whose jobs Ore mine, Stone mine and
  copper mine use Labouring), found in the game data at start; and any mine or rock whose job uses Strength on iron, stone or copper (KPAF
  0.2.2's "Hard labor uses strength", lucidmadness's original). Drills share the base jobs and are told apart by building (they draw power):
  Ore Drill I-III, the Copper Ore Drills and Stone Mine V-VII stay as they are, also when KPAF puts them on Strength. No mine blends twice; no game data changes.
- Equal to the game, world hash included: off; a Labouring mine at 0 % Strength; a Strength mine at 100 %. The world hash holds no setting.
- Settings: on/off (default on) and the Strength share (default 50 %), host-controlled in multiplayer; a short read-only status row whose
  label names the mod's version.
- Version gate: the canonical IL fingerprints of 13 game methods (with `MachineData.From`, which the hand-mine match relies on) and the
  reader list must equal MeitouClient 0.49.1's, or the mod installs nothing and says so. Run-time faults (a failed patch, a work-step speed
  that is not the game's for the job's own skill) keep the game's value; three turn the mod off.
- Patches `ProductionSystem.WorkStep` and `ProduceStep` only. `OperatingXp` is called, not patched (70 IL bytes, too small to patch reliably).
- The released DLL carries no test code. `.mod` header version 1; description 2,170 bytes. The `.mod`, `.info` and `.img` are the
  Workshop item's own (item 3863276862).
