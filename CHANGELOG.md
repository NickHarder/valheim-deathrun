# Changelog

All notable changes to **ValheimDeathrun** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.2.0]

### Added
- **+8 New Built-In Courses & Arenas (`5 -> 13` Total)**:
  - **Loki's Gauntlet (`5` courses)**: Added **`MistlandsSpireRun`** (dual vertical grapple chasms & Dvergr turrets) and **`SunkenCryptRun`** (flooded iron-grate causeways & rolling crypt crushers) alongside `BifrostRun`, `AshlandsForgeRun`, and `DeepNorthGlacierRun`.
  - **Draugr Barricade Siege (`4` arenas)**: Added **`AshlandsCharredBastion`**, **`MistlandsDvergrKeep`**, and **`DeepNorthFrosthold`** alongside `MeadhallHoldout` — all with continuous walkable causeways connecting Undead spawns, central holdout, and Valkyrie Extraction.
  - **Knockback Derby / Runic Spleef / Hot Potato (`4` sky grids)**: Added **`AshlandsMagmaDonut`** (pre-carved 3x3 center magma pit), **`BifrostIslandPads`** (4 quadrant islands linked by reinforced rune bridges), and **`DeepNorthShatterRink`** (single-hit glacial ice rink) alongside `GlacierDerbyGrid`, preserving the exact zero-ZDO `3 x 11 x 11` `46`-byte intact bitmask and safe intact Tier-0 ring spawning.
- **2 New Party Submodes (ZERO New Hotkeys)**:
  - **Runic Spleef (`DeathrunGameMode.RunicSpleef`)**: `0.55s` footstep tile decay with warning glow, jitter, and tumbling crumble, `[L]` Runic Frost-Pick Chisel shove (`1.8s` CD), `[;]` single-use Clutch Basalt Save Pad, connected-island AI 2.0 `DerbyBotBrain`, and `DR_SpleefTileWarn` sync.
  - **Hot Potato — Cursed Surtling Core (`DeathrunGameMode.HotPotato`)**: Escalating shrinking fuse cycles (`12–16s` down to `7.0s` floor; dual cores for `>= 7` players), `+18%` carrier sprint boost, `[L]` / melee `4.2m` core passing with `0.75s` anti-ping-pong pass-back immunity, `[;]` 1-per-fuse Smoke Juke Dash for clean runners, overhead spinning `SurtlingCore` + quadratic-Bezier fireball pass arc, and `DR_HotPotatoSync`.
- **Procedural `4x-SSAA` `64x64` SDF Icon Atlas (`DeathrunIconAtlas`)**:
  - 28 bespoke Nordic icons packed in a single `512x512` `RGBA32` headless-gated (`GUIManager.IsHeadless()`) `HideAndDontSave` atlas rendered with zero-GC `GUI.DrawTextureWithTexCoords`: 6 Loki Traps, 4 Siege Undead classes + Nail & Dome Ward badges, 4 Derby/Spleef powerups, 5 Finale Duel crests, 5 `DeathrunGameMode` crests, and 2 utility badges.
  - Wired across `DeathrunHudOverlay` (mode crests, trap reticle & killcam icons, Siege class/Nail/Dome badges, Derby powerups, dedicated `RunicSpleef` & `HotPotato` HUDs, `"CLUTCH SAVE!"` banner pulse), `DeathrunHostMenuModal` (5 mode crests & 13-course selector), and `DeathrunFinaleVoteModal` (5 Finale Duel crest cards).
- **Signature Valheim 1.0 Animations & Visual Polish**:
  - Physical pivoting `LokiTrapLever` arm (`-38° -> +42°` spring), human/AI Loki `"interact"` lever pull & stationary `"laugh"` killcam emote, AI Runner `"grappling"` bool + braided hemp `LineRenderer` rope, Basalt clutch-save `"throw_bomb"` trigger, and continuous golden-cyan Valkyrie Extraction Pillar Beam with Survivor `"gpower"` ascension gesture.
- **Expanded Verification Suite (`140+` Deterministic Tests)**: Added seeded property fuzzing for `DerbyGridSimulation` `46`-byte bitmasks & carved-layout spawn safety, `RunicSpleefSimulation` (`0.55s` decay) + `DerbyBotBrain` fuzzing, `HotPotatoSimulation` (fuse shrink, `0.75s` pass-back immunity, elimination & crown), `DeathrunRpcBus` malformed `ZPackage` fuzzing, 13-course integrity + Siege causeway continuity checks, and `Mono.Cecil 0.11.6` animation/`fireEvents`/headless/zero-`Queue<T>` audits.

### Fixed
- **Valheim 1.0 Case-Sensitive Prefab Aliasing**: Added canonical `ResolvePrefabAlias` mapping (`grausten_floor_2x2` -> `Piece_grausten_floor_2x2`, `grausten_wall_2x2` -> `Piece_grausten_wall_2x2`, `grausten_pillar_medium` -> `Piece_grausten_pillarbase_medium`, `wood_wall` -> `woodwall`) so Ashlands Grausten courses and Siege plank barricades never silently fail `ZNetScene.GetPrefab`.
- **AI 2.0 `VikingVisualCloneFactory` Animator Hashes & Stripped Mythic `fireEvents`**: Fixed lowercase `"onground"` -> `"onGround"`, bare `"swing_longsword"` -> `"swing_longsword0"`, `"knife_stab"` -> `"knife_stab0"`, `"throw"` -> `"throw_bomb"`, added `"statei"`/`"statef"` weapon stances, and set `animator.fireEvents = false` before activation in `DeathrunMythicTwistsController.SpawnStrippedMythicVisual`.
- **Removed Legacy `"spleef"` Alias**: Routed `/dr start spleef` and `/dr practice spleef` directly to `DeathrunGameMode.RunicSpleef` instead of `KnockbackDerby`.

## [1.1.2]

### Fixed
- **Headless Dedicated Server Arena Pinning (`ZNetScene.RemoveObjects`)**: Pinned headless dedicated server `ZNet.SetReferencePosition` to `DeathrunCourseManager.CourseOrigin` during active matches (resetting to `Vector3.zero` on stop/shutdown) and added a `ZNetScene.RemoveObjects` Harmony prefix protecting active Deathrun course, trap, barricade, Siege Dome Ward, and Asksvin ZDOs within `220m` 2D so dedicated servers never despawn active sky arenas.
- **Remote Client & Dedicated-Server Objectives (`DR_ObjectiveReq`)**: Added the `DR_ObjectiveReq` RPC channel wiring remote client Valhalla End-Portal finishes (`opCode=0`), Draugr Siege Valkyrie Extraction finishes (`opCode=1`), Gauntlet checkpoint progression (`opCode=2`), and Knockback Derby powerup claims (`opCode=3`) with server-authoritative ZDO proximity validation, dynamic `ValkyrieExtractionPortal.IsExtractionOpen` prompt syncing, and client-replicated Derby powerup pickup visuals (`DR_DerbyPowerupPickup`).
- **Mid-Round Disconnect Pruning & Mounted Asksvin Void-Fall Cleanup**: Added a `1.0s` server disconnect pruner that marks dropped human peers dead/disconnected and resolves active `FinaleSelect`/`FinaleDuel` rounds immediately if either duelist disconnects. Forced mount dismount (`ForceLocalDismount` / unicast `DR_ForceDismount`) before teleports and void-fall eliminations, and pruned fallen Rodeo/Joust Asksvin ZDOs below `KillFloorY` mid-round.
- **Tactical Minimap Radar `_FogTex` Material & `uvRect` Lock**: Cleared and locked `Minimap.m_mapImageSmall.material` (`null`) and `uvRect` (`Rect(0, 0, 1, 1)`) on swap, every radar tick, and via a `Minimap.CenterMap` Harmony postfix, restoring the original texture, material, and `uvRect` on teardown.
- **AI Loki 1v1 Finale Duels, Asksvin Joust Foot-Bot Mounts & PartyHub Balance Restore**: Enabled `BeginFinaleSelectionServer` to fall back to alive AI Loki bots for solo/co-op 1v1 Finale Duels, skipped spawning unmounted Asksvin obstacles for foot-simulated bot duelists in `AsksvinSkyJoust`, applied bot knockback impulses to mounted Asksvin characters when `targetPlayer.IsAttached()`, aligned `DeathrunStateMachine` `PartyHubBridge.Register` metadata with `Plugin.Awake()`, and ensured `StopMatchServer` restores pre-PartyHub `DeathrunBalanceConfig` snapshots.

## [1.1.1]

### Added
- **Resolution-Adaptive UI Scaling (`[UI] UiScale`)**: Added `DeathrunConfig.UiScale` (`0.75–2.0`, default `1.0`) and `GUI.matrix` virtual-viewport scaling (`0.80x–2.25x`) across `DeathrunHudOverlay`, `DeathrunHostMenuModal`, and `DeathrunFinaleVoteModal` for crisp readability on `1440p`, `4K`, and Steam Deck displays.
- **Mode Twist Onboarding Hints**:
  - **Knockback Derby**: Displays `"[E] Ride Saddled Asksvin (2.8x Slam)"` on the mode HUD when `EnableAsksvinLavaRodeoMutator` is active.
  - **Draugr Siege**: Displays `"Hearth Dome: [E] Refuel (-25 Nails) | [Shift+E] Shockwave"` on the mode HUD when `EnableSiegeShieldGeneratorDome` is active.
- **Capture Nearby Course Dynamic Sign Cheat-Sheet**: Displays mode-specific required/optional sign tags (`gauntlet`, `siege`, `derby`) directly below the Capture row in `[F8]` Tab 1.

### Fixed
- **Sticky Post-Match Awards Card (P0)**: Guarded `DeathrunHudOverlay` match awards rendering with `inMatch` so the RoundEnd Superlative Awards card never persists on screen after `/dr stop` or returning to free-roam.
- **Top-Right Minimap / Tactical Radar Clearance**: Shifted Gauntlet, Siege, Derby HUD cards and PB checkpoint split badges down to `y = 228f` (below Valheim's minimap and `DeathrunTacticalRadar`) so mode cards never overlap radar pins.
- **Remote Client Course Capture Guard**: Disabled and guarded the **Capture** button in `DeathrunHostMenuModal` on non-host remote clients (`(Host / Server only)`) so clients cannot accidentally capture courses locally to the wrong machine.
- **4-Way Version Parity (`1.1.1`)**: Updated test suite assertions and metadata parity across `.csproj`, `Plugin.cs`, `manifest.json`, and `thunderstore.toml`.

## [1.1.0]

### Added
- **Hardening & Multiplayer Reliability (DR-1 – DR-6)**:
  - **DR-1 Deterministic Client Interactables**: Clients reconstruct course grapples, checkpoints, portals, and trap lever stations deterministically per course instance without listen-host duplication.
  - **DR-2 Piece Removal & Deconstruction Firewall**: Added `Player.RemovePiece` and `WearNTear.RPC_Remove` Harmony guards protecting active sky-course pieces and Derby arenas from accidental hammer dismantling.
  - **DR-3 Sky-Arena Pathfinding Patches**: Added `Pathfinding.GetTilePos` and `Pathfinding.IsUnderTerrain` patches plus NavMesh poking so AI runners, Einherjar guards, and Siege hordes navigate elevated sky-sector geometry reliably at `Y = 5600`.
  - **DR-4 Zero-ZDO 363-Tile Knockback Derby Grid**: Replaced 363 networked tile ZDOs with a deterministic zero-ZDO local tile grid synchronized via a compact `46-byte` intact-tile bitmask (`ExportIntactBitmask` / `ApplyIntactBitmask`).
  - **DR-5 Enhanced Catapult Basket Duel**: Widened `10m x 10m` elevated duel platforms (`dr_catapult_duel`), anchored catapult leg state (`ZDOVars.s_state = 1`), and peer ownership assignment for responsive launches.
  - **DR-6 Near-Zero-GC IMGUI HUD**: Cached static `GUILayoutOption[]` arrays and dirty-checked HUD strings (timer, phase, wave, nails, checkpoint, bombs, hotkeys) in `DeathrunHudOverlay`.
- **AI 2.0 (VisEquipment Bots, Tactical Predictors & Einherjar Guards)**:
  - **VisEquipment Viking Bot Avatars (`DR_BotSync`)**: Replicated full Viking armor, weapon, shield, hair/beard hashes, and action flags across clients for AI Runners, AI Loki, Einherjar Guards, and Derby Skaters.
  - **AI Loki TrapBot (`LokiTrapPredictor`)**: Velocity-leading interception (`reactionDelay + telegraph * 0.85`), anti-bait sudden-brake detection (`>= 3.2 m/s` deceleration hold), and single-use trap cluster conservation when `>= 3` runners are alive.
  - **AI Derby Skaters (`DerbyBotBrain`)**: `11x11` blast-lane & void danger heatmap, 3-step `List<int>` BFS reachable-tile scoring (powerup priority, open safe neighbors, center bias), safe-escape verification before placing MelonBombs, sledge knockback swings, and `65%` clutch Tier-2 Basalt pad saves over the void.
  - **AI Siege Einherjar Defender Guards**: Configurable `SiegeEinherjarCount` (`0–2`) allied Viking defenders holding the Meadhall alongside Survivors.
- **Audio, 6-DOF Camera, Killcam, PB Ghost Wisp, Tactical Radar & Zero-JSON Course Builder**:
  - **Dynamic Music & Indoor Audio (`AudioMan.SetIndoor`)**: Context-driven phase music stingers and Meadhall indoor reverb acoustics.
  - **Tactical Minimap Radar (`Minimap.UpdateExplore`)**: Live arena minimap pins for players, traps, checkpoints, extraction portals, and Derby hazards.
  - **Dual-Mode Spectator Camera (`GameCamera.UpdateCamera`)**: Smooth Target Orbit (`[LMB]` / `[;]` cycle, scroll zoom `2.5m–14m`) and 6-DOF Freecam (`[RMB]` toggle, `WASD`/`Shift`/`Space`/`Ctrl`) with parameterless Valheim 1.0 right-stick support and SE sky-sector clamping.
  - **Multiplayer-Safe Slow-Mo Killcam (`DR_KillcamEvent`)**: `2.5s` client-side cinematic FOV zoom (`65° -> 42°`), dolly zoom (`8m -> 4.2m`), damped orbit pan, edge vignette, and attribution banner (`[Space]` skip) with **zero `Time.timeScale` mutation**.
  - **PB Racing Ghost Wisp (`DeathrunGhostData` / `DeathrunGhostController`)**: `10 Hz` (capped at `3000` samples) Personal Best recording persisted under `BepInEx/config/ValheimDeathrun/Ghosts/<course>.ghost.json`, zero-ZDO translucent cyan Wisp racer playback, and color-coded checkpoint split badges (`#44FF88` ahead / `#FF6655` behind).
  - **Zero-JSON Custom Course Capture (`/dr capture` & Host Menu UI)**: Build courses in-world with wooden marker signs (`#runner`, `#loki`, `#portal`, `#extract`, `#spectator`, `#lever:<id>:<Archetype>`, `#trap:<id>`, `#grapple`, `#cp:<n>`, `#wp:<n>`, `#siegespawn`, `#ice:<hx>:<hz>`), capture via `/dr capture` or the `[F8]` Host Menu **Capture Nearby Course** row, auto-discover in the Course Picker, and sync to clients via `DR_CustomCourseSync`.
  - **RoundEnd Superlative Match Awards (`DR_MatchAwardsSync`)**: Displays post-round awards card alongside the scoreboard.
- **Mythic Valheim 1.0 Twists & Balance Studio v2**:
  - **5th Finale Duel — Asksvin Sky Joust (`DeathrunFinaleMode.AsksvinSkyJoust`)**: Saddled Asksvin mounts with `2.8x` charge knockback on a sky causeway, selectable from the Valhalla Finale Vote modal (`[1]-[5]`).
  - **Asksvin Lava Rodeo Mutator**: Optional Knockback Derby twist (`EnableAsksvinLavaRodeoMutator`).
  - **Siege Shield Generator Dome & Wave 4 Forsaken Herald**: Refuelable Meadhall shield dome (`EnableSiegeShieldGeneratorDome`, configurable nail cost & fuel amount) and Wave 4 Forsaken Herald boss (`Eikthyr` or `Abomination`).
  - **Valkyrie Extraction & Munin Raven Cast**: Dramatic Valheim 1.0 Valkyrie/Raven cues (`EnableValkyrieExtractionAndRavenCast`).
  - **Mistlands Demister Gauntlet**: Optional leader-lantern visibility mutator (`EnableMistlandsDemisterGauntlet`, configurable leader radius).
  - **Balance Studio Schema v2**: Added 16 new configuration fields to `DeathrunBalance.json` with automatic v1 JSON migration and live toggles in `[F8]` Tab 2.
- **ValheimPartyHub Integration (`PartyHubBridge`)**: Zero-dependency AppDomain bus bridge registering `"Deathrun"` under `"ValheimPartyMods.Providers"`, publishing round results to `"ValheimPartyMods.OnRoundCompleted"` with `"Steam_<id64>"` normalization, and unregistering cleanly on teardown.
- **Expanded Verification Suite (`ExpansionsV11Tests` & `HookCheckTests`)**: Added unit tests for 46-byte Derby bitmasks, `LokiTrapPredictor`, `DerbyBotBrain`, `CourseSignTagParser`, `DeathrunGhostData`, Balance v2 migration, `PartyHubBridge`, v1.1.0 Harmony targets, and `Mono.Cecil` static invariants (zero `Queue<T>`, zero `ZNet.IsDedicated`, zero `Time.set_timeScale`, 3-method `Hoverable`, and 4-way `1.1.0` version parity).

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
