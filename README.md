# ValheimDeathrun (`v1.0.0`) — Loki's Gauntlet, Draugr Barricade Siege & Ice-Skate Knockback Derby

**ValheimDeathrun** brings three classic Garry's Mod party gamemodes into **Valheim 1.0** using native Valheim 1.0 physics, building, grappling, ice-skating, and siege machinery:

1. **Loki's Gauntlet (`LokisGauntlet`)** — Asymmetric trap-master obstacle course (*GMod Deathrun*) with 6 authentic Valheim 1.0 traps, native `GrapplingPoint` chasms, `m_iceShoes` glacier speedways, `BombLava` basalt hops, live millisecond Personal Best speedrun splits, and a selectable 4-room Valhalla 1v1 Finale Duel (including a human **Catapult** basket launch duel!).
2. **Draugr Barricade Siege (`DraugrSiege`)** — Co-op barricade & holdout (*GMod Zombie Survival*) with a `60s` daylight Fortify phase (`200` Nail Budget, destructible `WearNTear` planks/shields/spikes, `[L]` plank repair), `180s` midnight storm undead waves **plus** eliminated players respawning as 4 playable Undead classes (`FastDraugr`, `VenomOozer`, `FenringLeaper`, `SiegeBrute`), and a `25s` Valkyrie Bifrost Extraction sprint.
3. **Ice-Skate & Basalt Knockback Derby (`KnockbackDerby`)** — Fast `90s` multi-tier crumbling tile arena (*GMod MelonBomber / Spleef*) across 3 stacked `11 x 11` `MaterialType.Ice` & `MaterialType.Ashstone` grids with `m_iceShoes` carving, cardinal cross-blast `BombSiege` MelonBombs with chain detonations and pickups, knockback sledges & `SpearChitin` harpoons, a clutch `[;]` `BombLava` `FloatingTerrain` save, and Sudden Death perimeter crumble.

Built for Steam PC friend groups (`1–16` players, listen-server and headless dedicated-server compatible) with **full 4-mod suite coexistence** alongside `ValheimPropHunt`, `ValheimTTT`, and `ValheimFlood` inside the same r2modman / Gale profile.

---

## Game Modes & Built-In Courses (5 Embedded Blueprints)

| Mode | Arena / Courses | Core Loop & Signature Valheim 1.0 Mechanics |
| --- | --- | --- |
| **Loki's Gauntlet** (`LokisGauntlet`) | `BifrostRun`, `AshlandsForgeRun`, `DeepNorthGlacierRun` | 1–2 **Loki** players sprint on an elevated catwalk pulling glowing rune levers (`[E]` or `[L]`) to trigger `DrawbridgeDrop`, `TrollSpringTrap`, `DvergrBallistaVolley`, `RollingCrushers` (`TreeLog` & Deep North `SnowRoller`), `ThorObliteratorStrike` (`Incinerator` `1.2s` telegraph), and `AshlandsFlameJet` (`Cinder`). Runners parkour, grapple (`GrapplingPoint`), ice-skate (`m_iceShoes`), and race to the Valhalla End-Portal for a 1v1 Finale (`CrowbarShoveBridge`, `CatapultBasketDuel`, `InstagibArbalest`, `VikingKnifePit`) or Loki **Free-Run**. |
| **Draugr Barricade Siege** (`DraugrSiege`) | `MeadhallHoldout` | `60s` Daylight Fortify (`200` nails, `WearNTear` planks/beams/shields/spikes, `[L]` repairs `+80` HP for `8` nails) -> `180s` Midnight Storm (`4` escalating undead waves + fallen Survivors respawning as playable `FastDraugr`, `VenomOozer`, `FenringLeaper`, or `SiegeBrute`) -> `25s` Valkyrie Bifrost Extraction run. |
| **Knockback Derby** (`KnockbackDerby`) | `GlacierDerbyGrid` | `90s` rounds on 3 stacked `11 x 11` `Ice` (1-hit) & `Ashstone` (2-hit) grids over molten lava. Permanent `m_iceShoes` skating, `[L]` `BombSiege` cardinal cross-blast MelonBombs + chain detonation + `ExtraBomb` / `BlastRange` / `SkateSpeed` pickups, knockback sledges, `SpearChitin` harpoons, `[;]` emergency `BombLava` `FloatingTerrain` tile, and `20s` Sudden Death crumble. |

Solo and small-group play is supported out of the box with **AI Loki TrapBot**, **AI Runner Bots**, **AI Siege Undead Horde**, and **AI Derby Bots**.

---

## Live Balance Studio (`DeathrunBalance.json` & `/dr profile`)

- Auto-generates `BepInEx/config/ValheimDeathrun/DeathrunBalance.json` with hot-reload and live `DR_BalanceSync` broadcast to all connected clients.
- Ships with **4 built-in presets** (`Default`, `HardcoreClassic`, `ChaosParty`, `SiegeNightmare`) plus custom named profiles saved under `BepInEx/config/ValheimDeathrun/Profiles/<name>.json`.
- Press **`[F8]`** to open the 3-tab Host & Live Balance Studio modal with real-time `[-]` / `[+]` steppers, match launcher, and per-course Speedrun PB leaderboard.

---

## 4-Mod Suite Coexistence Contract (Zero Collisions)

`ValheimDeathrun v1.0.0` installs cleanly alongside `ValheimPropHunt`, `ValheimTTT`, and `ValheimFlood`:

- **BepInEx GUID**: `com.nharder.valheimdeathrun` (depends on `BepInExPack_Valheim 5.4.2360` & `Jötunn 2.30.3`).
- **4 Conflict-Free Default Hotkeys** (rebindable via BepInEx config):
  - **`F8`** — Host Control & Live Balance Studio Menu
  - **`F9`** — Live Match Scoreboard & Speedrun Splits
  - **`L`** — Primary Action (Loki quick-trigger lever / Runner `GrapplingPoint` cast / Siege `+80 HP` barricade repair / Derby drop `BombSiege` MelonBomb)
  - **`;` (`Semicolon`)** — Secondary Action (Spectator cycle / Undead class cycle / Derby clutch `BombLava` `FloatingTerrain` save)
- **Disjoint World Sector (SE Quadrant)**: Sky sector centered at **`(4096, 5600, -4096)`** (`>= 8,192m` from Prop Hunt & TTT, `11,585m` from Flood, `5,793m` from world spawn `(0, 0)`).
- **AppDomain Cross-Mod Mutex**: Guards `AppDomain.CurrentDomain` key `"ValheimPartyMods.ActiveGamemode"` with token `"Deathrun"` and stays 100% dormant when idle.
- **Character & World Safety**: Crash-safe pre-match snapshots (`BepInEx/config/ValheimDeathrun/Snapshots/`), `Game.SavePlayerProfile(bool, bool)` / `Skills.OnDeath()` / `Player.CreateTombStone()` protection during matches, strict `dr_*` ZDO keys, ownership-claiming ZDO teardown, and full `EnvMan` & `m_iceShoes` physics restoration.

---

## Commands

- `/dr start [gauntlet|siege|derby] [course]` — Start selected mode & course.
- `/dr stop` — Gracefully end match, restore player snapshots, sweep sky ZDOs, and release the suite mutex.
- `/dr practice [runner|loki|siege|derby]` — Launch solo or co-op practice with AI bots.
- `/dr freerun` — Loki toggles Free-Run mode (disables traps for a pure race + melee finale).
- `/dr pb [course]` — Display Personal Best speedrun records.
- `/dr profile <save|load|list|reset> [name]` — Manage `DeathrunBalance.json` profiles live with RPC sync.
- `/dr status` — Show active mode, phase, players, bots, ZDO count, and mutex owner.
- Console equivalents are also available via `dr_*` commands.

---

## Installation

1. Install **`denikson-BepInExPack_Valheim` (`5.4.2360`)** and **`ValheimModding-Jotunn` (`2.30.3`)** in r2modman, Gale, or your Valheim dedicated server.
2. Import `ValheimDeathrun-1.0.0.zip` or copy `plugins/ValheimDeathrun/ValheimDeathrun.dll` into `BepInEx/plugins/ValheimDeathrun/`.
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
