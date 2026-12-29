# Changelog

All notable changes to **ValheimDeathrun** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.0]

### Added
- **Loki's Gauntlet (`DeathrunGameMode.LokisGauntlet`)**: Classic asymmetric GMod *Deathrun* obstacle courses built on native Valheim 1.0 mechanics across 3 embedded sky courses (`BifrostRun`, `AshlandsForgeRun`, `DeepNorthGlacierRun`).
  - **6 Authentic Valheim 1.0 Trap Archetypes**: `DrawbridgeDrop` (`piece_drawbridge` / hinged deck drops), `TrollSpringTrap` (`piece_trap_troll`), `DvergrBallistaVolley` (`piece_turret` tracking bursts), `RollingCrushers` (downhill `TreeLog` & Deep North growing `SnowRoller` boulders), `ThorObliteratorStrike` (`Incinerator` `1.2s` telegraph lightning), and `AshlandsFlameJet` (`Cinder` flame streams), triggered via 3-method `Hoverable` + `Interactable` `LokiTrapLever` stations (`[E]` or `[L]`).
  - **Valheim 1.0 Parkour & Speedrunning**: Tuned air control, native `GrapplingPoint` chasm anchors, `Character.m_iceShoes` glacier speedways, `BombLava` `FloatingTerrain` basalt stepping-stones, configurable Checkpoint Lives (`0–3`), Loki Free-Run toggle (`/dr freerun`), millisecond split timer with persisted `PersonalBests.json`, and 4 selectable Valhalla 1v1 Finale Duels (`CrowbarShoveBridge`, `CatapultBasketDuel`, `InstagibArbalest`, `VikingKnifePit`).
- **Draugr Barricade Siege (`DeathrunGameMode.DraugrSiege`)**: Classic GMod *Zombie Survival* holdout on `MeadhallHoldout`.
  - **`60s` Daylight Fortify Phase**: `200` Nail Budget per Survivor to nail destructible `WearNTear` planks, cross-braces, shield walls, spike traps, and stakes with `[L]` repair (`8` nails -> `+80` HP).
  - **`180s` Midnight Storm Siege & Playable Undead**: `4` escalating AI undead waves plus eliminated Survivors respawning as playable `FastDraugr`, `VenomOozer`, `FenringLeaper`, or `SiegeBrute` classes, culminating in a `25s` Valkyrie Bifrost Extraction sprint.
- **Ice-Skate & Basalt Knockback Derby (`DeathrunGameMode.KnockbackDerby`)**: Fast `90s` GMod *MelonBomber / Spleef* rounds on `GlacierDerbyGrid` (3 stacked `11 x 11` `Ice` & `Ashstone` `WearNTear` tile grids over lava).
  - Permanent `m_iceShoes` ice-skating, `[L]` `BombSiege` cardinal cross-blast MelonBombs with chain detonations, `ExtraBomb` / `BlastRange` / `SkateSpeed` pickups, knockback sledges, `SpearChitin` harpoons, single-use `[;]` `BombLava` `FloatingTerrain` emergency save, and `20s` Sudden Death perimeter crumble.
- **AI Bots for Solo & Small-Group Play**: AI Loki TrapBot, AI Runner Bots, AI Siege Undead Horde director, and AI Derby Bots (`/dr practice`).
- **Live Balance Studio & Profiles**: Hot-reloadable `DeathrunBalance.json`, 4 built-in presets (`Default`, `HardcoreClassic`, `ChaosParty`, `SiegeNightmare`), `/dr profile <save|load|list|reset>`, `DR_BalanceSync` RPC broadcast, and the `[F8]` 3-tab Host & Live Balance Studio UI.
- **4-Mod Coexistence & World Safety**: Pinned SE sky quadrant `(4096, 5600, -4096)`, `"ValheimPartyMods.ActiveGamemode" = "Deathrun"` AppDomain mutex, 4 zero-overlap hotkeys (`F8`, `F9`, `L`, `;`), crash-safe pre-match character snapshots, `Game.SavePlayerProfile(bool, bool)` / `Skills.OnDeath()` / `Player.CreateTombStone()` firewalls, `dr_*` ZDO ownership-claiming cleanup, and full `EnvMan` / physics restore.
- **Static Valheim 1.0 Audit & Thunderstore Packaging**: Added xUnit + `Mono.Cecil 0.11.6` static Harmony target and full CIL `assembly_*` audit suite, 5-course blueprint/sidecar integrity tests, mode/siege/derby simulation tests, 256x256 PNG icon, and POSIX Thunderstore packager (`scripts/package-thunderstore.py --verify-versions`).
