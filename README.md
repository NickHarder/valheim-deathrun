# ValheimDeathrun (`v1.2.0`) — Loki's Gauntlet, Draugr Siege, Knockback Derby, Runic Spleef & Hot Potato

**ValheimDeathrun** brings five classic Garry's Mod & arena party gamemodes into **Valheim 1.0** using native Valheim 1.0 physics, building, grappling, ice-skating, Asksvin mounts, Shield Generators, and siege machinery across **13 built-in grounded, coastal & sky courses and arenas**:

1. **Loki's Gauntlet (`LokisGauntlet`)** — Asymmetric trap-master obstacle course (*GMod Deathrun*) across **5** sky courses with 6 authentic Valheim 1.0 traps, pivoting rune levers, native `GrapplingPoint` chasms, `m_iceShoes` glacier speedways, `BombLava` basalt hops, optional **Mistlands Demister Gauntlet**, **PB Racing Ghost Wisp** + live checkpoint split badges, and a selectable **5-room Valhalla 1v1 Finale Duel** (including **Catapult Basket Duel** and **Asksvin Sky Joust**!).
2. **Draugr Barricade Siege (`DraugrSiege`)** — Co-op barricade & holdout (*GMod Zombie Survival*) across **4** fortresses with a `60s` daylight Fortify phase (`200` Nail Budget, destructible `WearNTear` planks/shields/spikes, `[L]` plank repair, refuelable **Shield Generator Dome**, and allied **Einherjar Defender Guards**), `180s` midnight storm undead waves culminating in a **Wave 4 Forsaken Herald** (`Eikthyr` or `Abomination`) **plus** eliminated players respawning as 4 playable Undead classes (`FastDraugr`, `VenomOozer`, `FenringLeaper`, `SiegeBrute`), and a `25s` **Valkyrie Bifrost Extraction** pillar beam sprint.
3. **Ice-Skate & Basalt Knockback Derby (`KnockbackDerby`)** — Fast `90s` multi-tier crumbling tile arena (*GMod MelonBomber*) across **4** zero-ZDO deterministic 3-tier `11 x 11` sky grids (`46-byte` bitmask sync) with `m_iceShoes` carving, cardinal cross-blast `BombSiege` MelonBombs with chain detonations and pickups, knockback sledges & `SpearChitin` harpoons, optional **Asksvin Lava Rodeo** mutator, a clutch `[;]` `BombLava` `FloatingTerrain` save, and Sudden Death perimeter crumble.
4. **Runic Spleef (`RunicSpleef`)** — Pure sky-tile survival across all **4** carved/open sky grids where every footstep triggers a `0.55s` glowing jitter & tumbling crumble, paired with `[L]` Runic Frost-Pick Chisel knockback shoves (`1.8s` CD), `[;]` single-use Clutch Basalt Save Pads, and island-aware AI 2.0 skaters.
5. **Hot Potato (`HotPotato`)** — High-voltage **Cursed Surtling Core** tag across all **4** sky grids with shrinking fuses (`12–16s` down to `7.0s` floor; dual cores for `>= 7` players), `+18%` holder sprint boost, `[L]` / melee `4.2m` core passes with `0.75s` anti-ping-pong pass-back immunity, `[;]` 1-per-fuse Smoke Juke Dash for clean runners, and blazing fireball pass arcs.

Built for Steam PC friend groups (`1–16` players, listen-server and headless dedicated-server compatible) with **full 5-mod suite coexistence** alongside `ValheimPropHunt`, `ValheimTTT`, `ValheimFlood`, and **`ValheimPartyHub`** inside the same r2modman / Gale profile.

---

## Seamless Grounded Siege, Coastal Viaducts & Real-Village Integration

- **Grounded Siege, Coastal Fjord Viaducts & Sea-Coliseums (Default)**: `DraugrSiege` fortresses ground directly on real biome terrain with stone foundation skirts and exterior `stone_stair` steps; `LokisGauntlet` courses span `Y=45m` **Coastal Fjord Viaducts** anchored to the seabed; and `KnockbackDerby`, `RunicSpleef`, and `HotPotato` arenas sit in `Y=36m` **Coastal Sea-Coliseums** over real `Y=30m` ocean waves. All 13 `.blueprint` layouts are rebuilt flush and gap-free, while legacy `SkyCourseFallback` remains available via `CoursePlacementMode`.
- **Open-World & Real Valheim Village Siege**: Launch 1-click **`Defend Right Here (Open-World Siege)`** (`/dr here`) or **`Real Valheim Village Siege`** (`OpenWorldRealVillage`) directly inside `[F8]` with live biome, ward, and nearest-village readiness previews, dry-land perimeter Draugr approach portals flanked by glowing Runestones, and a Hearth War-Banner centerpiece.
- **100% Survival-Safe World Sandbox**: Automatic vanilla `RandEventSystem` raid suppression, zero death pins/skill drain/tombstones, crash-safe inventory/food/status-effect restoration, tamed survival pet protection (`IsTamed` + SiegeMob AI targeting shield), and full player-base/cart/ship immunity.
- **Grounded Bot AI 3.0**: `ObjectDB`-validated `VisEquipment` bots featuring dual-layer deck/stair snapping, 3-ray whisker obstacle steering, and shallow-water recovery in Siege.

---

## Game Modes & Courses (13 Built-In + Custom `/dr capture` Courses)

| Mode | Built-In Courses | Core Loop & Signature Valheim 1.0 Mechanics |
| --- | --- | --- |
| **Loki's Gauntlet** (`LokisGauntlet`) | `BifrostRun`, `AshlandsForgeRun`, `DeepNorthGlacierRun`, `MistlandsSpireRun`, `SunkenCryptRun` + custom captured courses | 1–2 **Loki** players sprint on an elevated catwalk pulling pivoting rune levers (`[E]` or `[L]`) to trigger `DrawbridgeDrop`, `TrollSpringTrap`, `DvergrBallistaVolley`, `RollingCrushers` (`TreeLog` & Deep North `SnowRoller`), `ThorObliteratorStrike` (`Incinerator` `1.2s` telegraph), and `AshlandsFlameJet` (`Cinder`). Runners parkour, grapple (`GrapplingPoint`), ice-skate (`m_iceShoes`), race their cyan **PB Ghost Wisp**, and reach the Valhalla End-Portal for a 1v1 Finale (`CrowbarShoveBridge`, `CatapultBasketDuel`, `InstagibArbalest`, `VikingKnifePit`, or **`AsksvinSkyJoust`**) or Loki **Free-Run**. |
| **Draugr Barricade Siege** (`DraugrSiege`) | `MeadhallHoldout`, `AshlandsCharredBastion`, `MistlandsDvergrKeep`, `DeepNorthFrosthold` + custom captured courses | `60s` Daylight Fortify (`200` nails, `WearNTear` planks/beams/shields/spikes, `[L]` repairs `+80` HP for `8` nails, refuelable **Shield Generator Dome**, allied **Einherjar Guards**) -> `180s` Midnight Storm (`4` escalating undead waves + **Wave 4 Forsaken Herald** + fallen Survivors respawning as playable `FastDraugr`, `VenomOozer`, `FenringLeaper`, or `SiegeBrute`) -> `25s` **Valkyrie Bifrost Extraction** run. |
| **Knockback Derby** (`KnockbackDerby`) | `GlacierDerbyGrid`, `AshlandsMagmaDonut`, `BifrostIslandPads`, `DeepNorthShatterRink` + custom captured courses | `90s` rounds on 3 stacked `11 x 11` `Ice` (1-hit) & `Ashstone` (2-hit) zero-ZDO grids over molten lava (`46-byte` bitmask sync). Permanent `m_iceShoes` skating, `[L]` `BombSiege` cardinal cross-blast MelonBombs + chain detonation + `ExtraBomb` / `BlastRange` / `SkateSpeed` pickups, knockback sledges, `SpearChitin` harpoons, optional **Asksvin Lava Rodeo**, `[;]` emergency `BombLava` `FloatingTerrain` tile, and `20s` Sudden Death crumble. |
| **Runic Spleef** (`RunicSpleef`) | `GlacierDerbyGrid`, `AshlandsMagmaDonut`, `BifrostIslandPads`, `DeepNorthShatterRink` | `0.55s` footstep tile crumble with warning glow/jitter, `[L]` Frost-Pick Chisel (`1.8s` CD) to cut bridges and shove rivals, `[;]` single-use Clutch Basalt Save Pad, and Sudden Death ring collapse. |
| **Hot Potato** (`HotPotato`) | `GlacierDerbyGrid`, `AshlandsMagmaDonut`, `BifrostIslandPads`, `DeepNorthShatterRink` | Indestructible parkour sky grids with overhead spinning **Cursed Surtling Core**, shrinking fuses (`12–16s` -> `7.0s`), `+18%` carrier speed, `[L]` / melee `4.2m` pass (`0.75s` pass-back immunity), and `[;]` Smoke Juke Dash for clean runners. |

---

## What's New in `v1.2.0` (Phase-3 Expansion)

- **+8 New Built-In Courses (`13` Total)**: Added `MistlandsSpireRun` & `SunkenCryptRun` (`LokisGauntlet`), `AshlandsCharredBastion`, `MistlandsDvergrKeep` & `DeepNorthFrosthold` (`DraugrSiege`), and `AshlandsMagmaDonut`, `BifrostIslandPads` & `DeepNorthShatterRink` (carved sky grids for `KnockbackDerby`, `RunicSpleef` & `HotPotato`).
- **2 New Bonus Submodes (`RunicSpleef` & `HotPotato`)**: Zero new hotkeys (`[L]` / `[;]` contextual reuse), dedicated HUD panels, AI 2.0 `DerbyBotBrain` support, and `DR_SpleefTileWarn` / `DR_HotPotatoSync` network channels.
- **28-Icon Procedural `4x-SSAA` SDF Icon Atlas (`DeathrunIconAtlas`)**: Crisp headless-gated `GUI.DrawTextureWithTexCoords` icons across the HUD, `[F8]` Host Menu (5 mode crests), Killcam banners, Siege Undead classes, Derby powerups, and `[1]-[5]` Finale Duel vote cards.
- **Animation & Prefab Hardening**: Fixed Valheim 1.0 case-sensitive `Piece_grausten_*` & `woodwall` prefab aliasing, fixed `VikingVisualCloneFactory` Animator hashes (`"onGround"`, `"swing_longsword0"`, `"knife_stab0"`, `"throw_bomb"`, `"statei"`/`"statef"`), disabled `fireEvents` on stripped mythic visuals, and added pivoting trap levers, Loki killcam laugh, AI grapple ropes, and the continuous Valkyrie Extraction pillar beam.
- **`140+` Automated Tests**: Seeded property fuzzing, malformed `ZPackage` decode tests, 13-course & Siege causeway checks, and `Mono.Cecil 0.11.6` static audits.

## What's New in `v1.1.2` (Hardening Release)

- **Headless Dedicated Server Arena Protection**: Pinned dedicated-server reference positions to the active SE sky course origin and protected active course, barricade, Siege Dome Ward, and Asksvin ZDOs inside `ZNetScene.RemoveObjects`.
- **Remote Client & Dedicated-Server Objective Sync (`DR_ObjectiveReq`)**: Remote clients now trigger Valhalla End-Portals, Siege Valkyrie Extraction portals (with live `[E] Extract to Valhalla!` hover state), Gauntlet checkpoints, and replicated Knockback Derby powerups with server-authoritative ZDO proximity validation.
- **Disconnect Resilience, Mount Safety & Tactical Radar Fix**: Added `1.0s` mid-round disconnect pruning (auto-resolving disconnected Finale duelists), pre-teleport/void-fall Asksvin dismount & fallen-mount ZDO pruning, `Minimap.CenterMap` `_FogTex` material/`uvRect` radar lock, AI Loki 1v1 Finale fallback, Asksvin joust bot knockback + mount cleanup, and PartyHub balance restoration on `/dr stop`.

## What's New in `v1.1.1` (Polish Release)

- **`1440p` / `4K` / Steam Deck UI Scaling**: Added `[UI] UiScale` (`0.75–2.0`, default `1.0`) with resolution-adaptive `GUI.matrix` scaling across the HUD overlay, `[F8]` Host & Live Balance Studio modal, and Valhalla Finale Vote modal.
- **Minimap / Tactical Radar Clearance & Sticky Awards Fix**: Shifted mode HUD cards and PB split badges below Valheim's top-right minimap / `DeathrunTacticalRadar`, and fixed RoundEnd Superlative Match Awards so they never persist after a match ends.
- **Onboarding & Course Builder Polish**: Added live HUD prompts for **Asksvin Lava Rodeo** (`[E] Ride Saddled Asksvin (2.8x Slam)`) and **Siege Hearth Dome** (`[E] Refuel (-25 Nails) | [Shift+E] Shockwave`), guarded **Capture Nearby Course** to Host/Server only, and added a dynamic mode-specific required-signs cheat-sheet.

## What's New in `v1.1.0`

- **Hardening (DR-1 – DR-6)**: Deterministic client interactables, `Player.RemovePiece` / `WearNTear.RPC_Remove` piece-protection firewall, sky-arena `Pathfinding.GetTilePos` / `Pathfinding.IsUnderTerrain` NavMesh support, zero-ZDO `363-tile` Derby grid (`46-byte` bitmask sync), widened `CatapultBasketDuel` arenas with anchored catapult legs, and near-zero-GC `OnGUI` HUD rendering.
- **AI 2.0**:
  - Replicated **VisEquipment Viking Bot Avatars** (`DR_BotSync`) for AI Runners, AI Loki, Einherjar Guards, and Derby Skaters.
  - **Loki TrapBot 2.0 (`LokiTrapPredictor`)**: Velocity-leading interception, anti-bait sudden-brake detection, and single-use cluster conservation when `>= 3` runners are alive.
  - **Derby Skater AI 2.0 (`DerbyBotBrain`)**: Blast-lane & void danger heatmap, safe powerup pursuit, safe-escape verification before placing bombs, sledge swings, and `65%` clutch Tier-2 Basalt saves.
  - **Siege Einherjar Defender Guards**: Configurable `0–2` allied defenders assisting Survivors in the Meadhall.
- **Audio, 6-DOF Spectator Camera, Killcam, PB Ghost Wisp & Tactical Radar**:
  - Dynamic phase music & `AudioMan.SetIndoor` Meadhall acoustics.
  - Live **Tactical Minimap Radar** (`Minimap.UpdateExplore`) marking traps, checkpoints, portals, and hazards.
  - **Dual-Mode Spectator Camera** (`GameCamera.UpdateCamera`): Target Orbit (`[LMB]` / `[;]` cycle, scroll zoom `2.5m–14m`) and 6-DOF Freecam (`[RMB]` toggle, `WASD`/`Shift`/`Space`/`Ctrl`) with parameterless Valheim 1.0 right-stick look.
  - **Multiplayer-Safe Slow-Mo Killcam** (`DR_KillcamEvent`): `2.5s` eased FOV/dolly zoom, damped orbit, edge vignette, and attribution banner (`[Space]` skip) with **zero `Time.timeScale` mutation**.
  - **PB Racing Ghost Wisp**: `10 Hz` Personal Best trajectory saved under `BepInEx/config/ValheimDeathrun/Ghosts/<course>.ghost.json` (capped at `3000` samples), translucent cyan Wisp playback, and `#44FF88` / `#FF6655` checkpoint split badges.
  - **RoundEnd Superlative Match Awards (`DR_MatchAwardsSync`)**: Post-round awards summary displayed alongside the scoreboard.
- **Zero-JSON Custom Course Builder (`/dr capture`)**:
  - Build any arena in-game and place standard wooden signs tagged with `#runner`, `#loki`, `#portal`, `#extract`, `#spectator`, `#lever:<id>:<Archetype>[:snow][:once]`, `#trap:<id>[:<radius>]`, `#grapple[:<id>]`, `#cp:<n>`, `#wp:<n>`, `#siegespawn`, or `#ice:<hx>:<hz>`.
  - Run `/dr capture <courseName> [gauntlet|siege|derby]` or use the **Capture Nearby Course** row in `[F8]` Tab 1. Captured courses appear immediately in the Course Picker and replicate to clients via `DR_CustomCourseSync`.
- **Mythic Valheim 1.0 Twists**: 5th Finale Duel (`AsksvinSkyJoust`), `AsksvinLavaRodeoMutator`, refuelable `SiegeShieldGeneratorDome`, `SiegeWave4ForsakenHerald` (`Eikthyr` / `Abomination`), `ValkyrieExtractionAndRavenCast`, and `MistlandsDemisterGauntlet` — all toggleable live in `[F8]` Tab 2!
- **ValheimPartyHub Integration**: Zero-dependency AppDomain bridge (`PartyHubBridge`) registering `"Deathrun"` under `"ValheimPartyMods.Providers"` and publishing round results to `"ValheimPartyMods.OnRoundCompleted"` with `"Steam_<id64>"` normalization.

---

## Live Balance Studio (`DeathrunBalance.json` Schema v2 & `/dr profile`)

- Auto-generates `BepInEx/config/ValheimDeathrun/DeathrunBalance.json` (Schema v2 with automatic v1 migration), debounced hot-reload, and live `DR_BalanceSync` broadcast to all connected clients.
- Ships with **4 built-in presets** (`Default`, `HardcoreClassic`, `ChaosParty`, `SiegeNightmare`) plus custom named profiles saved under `BepInEx/config/ValheimDeathrun/Profiles/<name>.json`.
- Press **`[F8]`** to open the 3-tab Host & Live Balance Studio modal with dynamic built-in + custom course picker, **Capture Nearby Course** builder row, **Valheim 1.0 Twists & Polish** toggle checkboxes, real-time `[-]` / `[+]` steppers, and per-course Speedrun PB leaderboards.

---

## 4-Mod Suite Coexistence Contract (Zero Collisions)

`ValheimDeathrun v1.2.0` installs cleanly alongside `ValheimPropHunt`, `ValheimTTT`, `ValheimFlood`, and `ValheimPartyHub`:

- **BepInEx GUID**: `com.nharder.valheimdeathrun` (depends on `BepInExPack_Valheim 5.4.2360` & `Jötunn 2.30.3`).
- **4 Conflict-Free Default Hotkeys** (rebindable via BepInEx config):
  - **`F8`** — Host Control & Live Balance Studio Menu
  - **`F9`** — Live Match Scoreboard, Speedrun Splits & Match Awards
  - **`L`** — Primary Action (Loki quick-trigger lever / Runner `GrapplingPoint` cast / Siege `+80 HP` barricade repair / Derby drop `BombSiege` MelonBomb / Runic Spleef Frost-Pick Chisel / Hot Potato pass Cursed Core)
  - **`;` (`Semicolon`)** — Secondary Action (Spectator orbit cycle alongside `LMB` & `RMB` Freecam / Siege Undead class cycle / Derby & Spleef clutch `BombLava` `FloatingTerrain` save / Hot Potato Smoke Juke Dash)
- **Disjoint World Sector (SE Quadrant)**: Sky sector centered at **`(4096, 5600, -4096)`** (`>= 8,192m` from Prop Hunt & TTT, `11,585m` from Flood, `5,793m` from world spawn `(0, 0)`).
- **AppDomain Cross-Mod Mutex**: Guards `AppDomain.CurrentDomain` key `"ValheimPartyMods.ActiveGamemode"` with token `"Deathrun"` and stays 100% dormant when idle.
- **Character & World Safety**: Crash-safe pre-match snapshots (`BepInEx/config/ValheimDeathrun/Snapshots/`), `Game.SavePlayerProfile(bool, bool)` / `Skills.OnDeath()` / `Player.CreateTombStone()` protection during matches, `Player.RemovePiece` / `WearNTear.RPC_Remove` piece firewall, strict `dr_*` ZDO keys, ownership-claiming ZDO teardown, and full `EnvMan` & `m_iceShoes` physics restoration.

---

## Commands

- `/dr start [gauntlet|siege|derby|spleef|hotpotato] [course]` — Start selected mode & built-in/custom course.
- `/dr here` — Launch a 1-click Open-World Draugr Siege right at your current location.
- `/dr stop` — Gracefully end match, restore player snapshots, sweep sky ZDOs, and release the suite mutex.
- `/dr practice [runner|loki|siege|derby|spleef|hotpotato]` — Launch solo or co-op practice with AI 2.0 bots.
- `/dr capture <courseName> [gauntlet|siege|derby]` — Capture nearby world pieces & `#` marker signs into a playable custom course.
- `/dr freerun` — Loki toggles Free-Run mode (disables traps for a pure race + melee finale).
- `/dr pb [course]` — Display Personal Best speedrun records.
- `/dr profile <save|load|list|reset> [name]` — Manage `DeathrunBalance.json` profiles live with RPC sync.
- `/dr status` — Show active mode, phase, players, bots, ZDO count, and mutex owner.
- Console equivalents are also available via `dr_*` commands.

---

## Installation

1. Install **`denikson-BepInExPack_Valheim` (`5.4.2360`)** and **`ValheimModding-Jotunn` (`2.30.3`)** in r2modman, Gale, or your Valheim dedicated server.
2. Import `ValheimDeathrun-1.2.0.zip` or copy `plugins/ValheimDeathrun/ValheimDeathrun.dll` into `BepInEx/plugins/ValheimDeathrun/`.
3. For dedicated servers, launch via `./start_server_bepinex.sh` with `-crossplay` disabled.

---

## Building, Testing & Packaging from Source

Requires .NET 8 SDK and fresh Valheim 1.0 Managed DLLs (Steam AppID `896660` / Depot `896662`):

```bash
export MANAGED_DIR="/path/to/.valheim-server/valheim_server_Data/Managed"
dotnet build ValheimDeathrun.sln -c Release -p:ManagedDir="$MANAGED_DIR"
MANAGED_DIR="$MANAGED_DIR" dotnet test tests/ValheimDeathrun.Tests/ValheimDeathrun.Tests.csproj -c Release --no-build
python3 scripts/package-thunderstore.py --verify-versions
```
