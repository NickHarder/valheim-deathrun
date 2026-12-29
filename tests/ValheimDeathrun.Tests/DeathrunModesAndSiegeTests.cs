#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using Xunit;

namespace ValheimDeathrun.Tests
{
    public class DeathrunModesAndSiegeTests
    {
        // =========================================================================
        // 1. DeathrunCrossModMutex & Peer Identity Normalization
        // =========================================================================

        [Fact]
        public void CrossModMutex_AcquireReleaseAndConflictHandling_FollowsSuiteContract()
        {
            object? priorValue = AppDomain.CurrentDomain.GetData(DeathrunConstants.CrossModMutexKey);
            try
            {
                AppDomain.CurrentDomain.SetData(DeathrunConstants.CrossModMutexKey, null);

                Assert.Equal(string.Empty, DeathrunCrossModMutex.GetCurrentOwner());
                Assert.False(DeathrunCrossModMutex.IsOwnedByDeathrun());
                Assert.False(DeathrunCrossModMutex.IsOtherModActive(out _));

                // Acquire when free
                Assert.True(DeathrunCrossModMutex.TryAcquire(out string blocking));
                Assert.Equal(string.Empty, blocking);
                Assert.True(DeathrunCrossModMutex.IsOwnedByDeathrun());
                Assert.Equal("Deathrun", DeathrunCrossModMutex.GetCurrentOwner());

                // Idempotent re-acquire by Deathrun
                Assert.True(DeathrunCrossModMutex.TryAcquire(out blocking));
                Assert.Equal(string.Empty, blocking);

                // Release when owned
                DeathrunCrossModMutex.ReleaseIfOwned();
                Assert.Equal(string.Empty, DeathrunCrossModMutex.GetCurrentOwner());
                Assert.False(DeathrunCrossModMutex.IsOwnedByDeathrun());

                // Blocked when another suite mod (PropHunt / TTT / Flood) holds the mutex
                foreach (string siblingMod in new[] { "PropHunt", "TTT", "Flood" })
                {
                    AppDomain.CurrentDomain.SetData(DeathrunConstants.CrossModMutexKey, siblingMod);
                    Assert.True(DeathrunCrossModMutex.IsOtherModActive(out string activeMod));
                    Assert.Equal(siblingMod, activeMod);
                    Assert.False(DeathrunCrossModMutex.TryAcquire(out string blocker));
                    Assert.Equal(siblingMod, blocker);

                    // ReleaseIfOwned MUST NOT clobber sibling mod's active lock
                    DeathrunCrossModMutex.ReleaseIfOwned();
                    Assert.Equal(siblingMod, DeathrunCrossModMutex.GetCurrentOwner());
                }
            }
            finally
            {
                AppDomain.CurrentDomain.SetData(DeathrunConstants.CrossModMutexKey, priorValue);
            }
        }

        [Fact]
        public void PeerIdHelper_NormalizesValheim10PlatformUserIds()
        {
            Assert.Equal("76561198012345678", DeathrunPeerIdHelper.NormalizePeerId("Steam_76561198012345678"));
            Assert.Equal("ABCDEF123456", DeathrunPeerIdHelper.NormalizePeerId("PlayFab_ABCDEF123456"));
            Assert.True(DeathrunPeerIdHelper.AreSamePeer("Steam_76561198012345678", "76561198012345678"));
            Assert.False(DeathrunPeerIdHelper.AreSamePeer("Steam_76561198012345678", "Steam_76561198099999999"));
        }

        // =========================================================================
        // 2. SiegeNailBudgetTracker
        // =========================================================================

        [Fact]
        public void SiegeNailBudgetTracker_Default200Nails_AllBarricadeCosts_RepairAndRejection()
        {
            var tracker = new SiegeNailBudgetTracker();
            Assert.Equal(200, tracker.StartingNails);
            Assert.Equal(8, tracker.RepairCostNails);
            Assert.Equal(80, tracker.RepairHpAmount);

            const string steamPeer = "Steam_76561198000000042";
            const string rawPeer = "76561198000000042";
            tracker.InitializePlayer(steamPeer);
            Assert.Equal(200, tracker.GetNails(rawPeer));

            // Verify every barricade spec cost & max HP
            var expectedSpecs = new (string Prefab, int Cost, int MaxHp)[]
            {
                ("wood_wall", 15, 320),
                ("wood_floor_1x1", 15, 320),
                ("wood_beam_26", 10, 240),
                ("piece_table_oak", 25, 520),
                ("piece_trap_troll", 35, 180),
                ("piece_sharpstakes", 20, 260)
            };

            int remaining = 200;
            foreach (var (prefab, expectedCost, expectedHp) in expectedSpecs)
            {
                Assert.True(SiegeNailBudgetTracker.TryGetBarricadeSpec(prefab, out BarricadePrefabSpec spec));
                Assert.Equal(expectedCost, spec.NailCost);
                Assert.Equal(expectedHp, spec.MaxHp);

                Assert.True(tracker.TrySpendNails(steamPeer, prefab, out int spent));
                Assert.Equal(expectedCost, spent);
                remaining -= expectedCost;
                Assert.Equal(remaining, tracker.GetNails(rawPeer));
            }

            // Remaining nails: 200 - 120 = 80. Spend 8 nails to repair +80 HP.
            Assert.Equal(80, remaining);
            Assert.True(tracker.TryRepairBarricade(rawPeer, out int hpRestored, out int repairCost));
            Assert.Equal(80, hpRestored);
            Assert.Equal(8, repairCost);
            Assert.Equal(72, tracker.GetNails(steamPeer));

            // Unknown prefab rejected without deducting nails
            Assert.False(tracker.TrySpendNails(steamPeer, "nonexistent_prefab", out int badCost));
            Assert.Equal(0, badCost);
            Assert.Equal(72, tracker.GetNails(steamPeer));

            // Drain down to 7 nails -> insufficient nails rejection for both repair (8) and cheapest barricade (10)
            tracker.InitializePlayer(steamPeer, overrideStartingNails: 7);
            Assert.Equal(7, tracker.GetNails(steamPeer));

            Assert.False(tracker.TryRepairBarricade(steamPeer, out int rejectedHp, out int rejectedRepairCost));
            Assert.Equal(0, rejectedHp);
            Assert.Equal(0, rejectedRepairCost);
            Assert.Equal(7, tracker.GetNails(steamPeer));

            Assert.False(tracker.TrySpendNails(steamPeer, "wood_beam_26", out int rejectedBuildCost));
            Assert.Equal(0, rejectedBuildCost);
            Assert.Equal(7, tracker.GetNails(steamPeer));

            // Refund restores nails cleanly
            tracker.RefundNails(steamPeer, 15);
            Assert.Equal(22, tracker.GetNails(steamPeer));
        }

        // =========================================================================
        // 3. DerbyGridSimulation
        // =========================================================================

        [Fact]
        public void DerbyGridSimulation_3x11x11Grid_Ice1Hit_Ashstone2Hit_AndCardinalCrossBlast()
        {
            var sim = new DerbyGridSimulation(powerupDropChance: 0.0f);
            Assert.Equal(3, sim.Tiers);
            Assert.Equal(11, sim.Rows);
            Assert.Equal(11, sim.Cols);
            Assert.Equal(363, sim.AllCells.Count);
            Assert.Equal(363, sim.CountAliveCells());
            Assert.Equal(121, sim.CountAliveCells(0));
            Assert.Equal(121, sim.CountAliveCells(1));
            Assert.Equal(121, sim.CountAliveCells(2));

            // Verify vertical tier altitudes: 5624, 5612, 5600
            Assert.Equal(5624f, sim.GetCell(0, 5, 5).WorldY);
            Assert.Equal(5612f, sim.GetCell(1, 5, 5).WorldY);
            Assert.Equal(5600f, sim.GetCell(2, 5, 5).WorldY);

            // (0, 5, 5) has (0+5+5)%2 == 0 -> Ice (1 HP); (0, 5, 6) has (0+5+6)%2 == 1 -> Ashstone (2 HP)
            DerbyGridCell iceCenter = sim.GetCell(0, 5, 5);
            DerbyGridCell ashRight = sim.GetCell(0, 5, 6);
            DerbyGridCell iceFarRight = sim.GetCell(0, 5, 7);
            DerbyGridCell diagCell = sim.GetCell(0, 4, 4);

            Assert.False(iceCenter.IsAshstone);
            Assert.Equal(1, iceCenter.Hp);
            Assert.True(ashRight.IsAshstone);
            Assert.Equal(2, ashRight.Hp);

            // Drop MelonBomb at center (0, 5, 5) with range 2
            Assert.True(sim.DropBomb("Steam_1001", 0, 5, 5, fuseSec: 2.0f, blastRange: 2, maxActiveBombs: 1, out DerbyBombRecord bomb1));
            Assert.NotNull(bomb1);
            Assert.Equal(1, sim.CountActiveBombsForOwner("1001"));

            // Second bomb rejected when maxActiveBombs == 1
            Assert.False(sim.DropBomb("Steam_1001", 0, 5, 6, fuseSec: 2.0f, blastRange: 2, maxActiveBombs: 1, out _));

            // Tick 1.0s: bomb still ticking
            DerbyDetonationResult midTick = sim.TickBombs(1.0f);
            Assert.Empty(midTick.DetonatedBombs);
            Assert.False(iceCenter.IsDestroyed);

            // Tick another 1.1s: detonates cardinal cross of range 2
            DerbyDetonationResult boom1 = sim.TickBombs(1.1f);
            Assert.Single(boom1.DetonatedBombs);
            Assert.True(iceCenter.IsDestroyed);
            Assert.True(iceFarRight.IsDestroyed);
            Assert.True(sim.GetCell(0, 5, 3).IsDestroyed);
            Assert.True(sim.GetCell(0, 3, 5).IsDestroyed);
            Assert.True(sim.GetCell(0, 7, 5).IsDestroyed);

            // Ashstone cells at distance 1 took 1 damage (cracked, NOT destroyed yet)
            Assert.False(ashRight.IsDestroyed);
            Assert.Equal(1, ashRight.Hp);
            Assert.Equal(1, sim.GetCell(0, 4, 5).Hp);
            Assert.Equal(1, sim.GetCell(0, 6, 5).Hp);
            Assert.Equal(1, sim.GetCell(0, 5, 4).Hp);

            // Diagonal cell strictly untouched by cardinal cross
            Assert.False(diagCell.IsDestroyed);
            Assert.Equal(1, diagCell.Hp);

            // Drop second bomb directly on cracked Ashstone cell (0, 5, 6) -> shatters on 2nd hit!
            Assert.True(sim.DropBomb("Steam_1001", 0, 5, 6, fuseSec: 1.0f, blastRange: 1, maxActiveBombs: 1, out _));
            DerbyDetonationResult boom2 = sim.TickBombs(1.1f);
            Assert.Single(boom2.DetonatedBombs);
            Assert.True(ashRight.IsDestroyed);
            Assert.Equal(0, ashRight.Hp);
        }

        [Fact]
        public void DerbyGridSimulation_BombChaining_Powerups_AndCaps()
        {
            var sim = new DerbyGridSimulation(powerupDropChance: 1.0f, randomSeed: 42);

            // Place Bomb A (1.0s fuse) at (0, 5, 5) and Bomb B (5.0s fuse) at (0, 5, 7) within BlastRange=2
            Assert.True(sim.DropBomb("Steam_2001", 0, 5, 5, fuseSec: 1.0f, blastRange: 2, maxActiveBombs: 5, out _));
            Assert.True(sim.DropBomb("Steam_2002", 0, 5, 7, fuseSec: 5.0f, blastRange: 2, maxActiveBombs: 5, out _));

            // Duplicate bomb on same tile rejected
            Assert.False(sim.DropBomb("Steam_2002", 0, 5, 7, fuseSec: 2.0f, blastRange: 2, maxActiveBombs: 5, out _));

            // Detonating Bomb A chains Bomb B immediately in the same tick!
            DerbyDetonationResult chainResult = sim.TickBombs(1.1f);
            Assert.Equal(2, chainResult.DetonatedBombs.Count);
            Assert.Empty(sim.ActiveBombs);

            // Bomb B's chained blast reaches (0, 5, 9) which is Ice (0+5+9=14 even)
            Assert.True(sim.GetCell(0, 5, 9).IsDestroyed);

            // With PowerupDropChance=1.0, every shattered cell spawned a powerup
            Assert.NotEmpty(chainResult.SpawnedPowerupCells);
            DerbyGridCell powerupCell = chainResult.SpawnedPowerupCells[0];
            Assert.True(sim.TryPickupPowerup(powerupCell.Tier, powerupCell.Row, powerupCell.Col, out DerbyPowerupType picked));
            Assert.True(Enum.IsDefined(typeof(DerbyPowerupType), picked));
            // Second pickup on same cell returns false
            Assert.False(sim.TryPickupPowerup(powerupCell.Tier, powerupCell.Row, powerupCell.Col, out _));

            // Verify max active bombs cap enforcement (cap 5)
            for (int i = 0; i < 5; i++)
            {
                Assert.True(sim.DropBomb("Steam_3001", 1, 1, 1 + i, fuseSec: 2.0f, blastRange: 2, maxActiveBombs: 5, out _));
            }
            Assert.Equal(5, sim.CountActiveBombsForOwner("Steam_3001"));
            Assert.False(sim.DropBomb("Steam_3001", 1, 2, 1, fuseSec: 2.0f, blastRange: 2, maxActiveBombs: 5, out _));
        }

        [Fact]
        public void DerbyGridSimulation_SuddenDeathPerimeterCrumble_CollapsesRingByRingToZero()
        {
            var sim = new DerbyGridSimulation(powerupDropChance: 0.0f);
            int[] expectedRingCrumbles = { 120, 96, 72, 48, 24, 3 };
            int expectedAlive = 363;

            for (int ring = 0; ring < expectedRingCrumbles.Length; ring++)
            {
                List<DerbyGridCell> crumbled = sim.AdvanceSuddenDeathRing();
                Assert.Equal(expectedRingCrumbles[ring], crumbled.Count);
                expectedAlive -= expectedRingCrumbles[ring];
                Assert.Equal(expectedAlive, sim.CountAliveCells());
                Assert.Equal(ring + 1, sim.CurrentSuddenDeathRing);
            }

            Assert.Equal(0, sim.CountAliveCells());

            // Advancing past center is a safe no-op
            List<DerbyGridCell> extra = sim.AdvanceSuddenDeathRing();
            Assert.Empty(extra);
        }

        // =========================================================================
        // 4. PersonalBestStore JSON Round-Trip
        // =========================================================================

        [Fact]
        public void PersonalBestStore_RecordsFasterTimesOnly_AndRoundTripsJsonAndDisk()
        {
            var store = new PersonalBestStore();

            // First run sets PB
            Assert.True(store.RecordRun("BifrostRun", "Steam_111", "Ragnar", 42.75f, out float prev1, out bool isNew1));
            Assert.Equal(0f, prev1);
            Assert.True(isNew1);

            // Slower run does not overwrite PB
            Assert.True(store.RecordRun("BifrostRun", "111", "Ragnar", 48.10f, out float prev2, out bool isNew2));
            Assert.Equal(42.75f, prev2);
            Assert.False(isNew2);

            // Faster run updates PB
            Assert.True(store.RecordRun("BifrostRun", "Steam_111", "Ragnar", 39.125f, out float prev3, out bool isNew3));
            Assert.Equal(42.75f, prev3);
            Assert.True(isNew3);

            // Second runner with faster time sorts first on leaderboard
            Assert.True(store.RecordRun("BifrostRun", "Steam_222", "Lagertha", 35.5f, out _, out bool isNew4));
            Assert.True(isNew4);
            Assert.True(store.RecordRun("DeepNorthGlacierRun", "Steam_222", "Lagertha", 51.25f, out _, out _));

            // Invalid negative / zero run rejected
            Assert.False(store.RecordRun("BifrostRun", "Steam_111", "Ragnar", 0f, out _, out _));
            Assert.False(store.RecordRun("BifrostRun", "Steam_111", "Ragnar", -5f, out _, out _));

            // JSON string round-trip
            string json = store.ToJson();
            var reloaded = new PersonalBestStore();
            Assert.True(reloaded.LoadFromJson(json));

            List<PersonalBestEntry> board = reloaded.GetCourseLeaderboard("BifrostRun");
            Assert.Equal(2, board.Count);
            Assert.Equal("222", board[0].PeerId);
            Assert.Equal("Lagertha", board[0].DisplayName);
            Assert.Equal(35.5f, board[0].BestTimeSec, 3);
            Assert.Equal("111", board[1].PeerId);
            Assert.Equal(39.125f, board[1].BestTimeSec, 3);

            Assert.True(reloaded.TryGetBest("DeepNorthGlacierRun", "Steam_222", out PersonalBestEntry glacierPb));
            Assert.Equal(51.25f, glacierPb.BestTimeSec, 3);

            // Disk round-trip
            string tempDir = Path.Combine(Path.GetTempPath(), "ValheimDeathrunPbTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                string filePath = Path.Combine(tempDir, "PersonalBests.json");
                Assert.True(store.SaveToFile(filePath));
                var fromDisk = new PersonalBestStore();
                Assert.True(fromDisk.LoadFromFile(filePath));
                Assert.Equal(2, fromDisk.GetCourseLeaderboard("BifrostRun").Count);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }

        // =========================================================================
        // 5. DeathrunBalanceConfig JSON Round-Trip & Sanitization
        // =========================================================================

        [Fact]
        public void DeathrunBalanceConfig_JsonRoundTrip_AndSanitizationClamps()
        {
            var custom = new DeathrunBalanceData
            {
                SchemaVersion = 1,
                PrepDurationSec = 10f,
                GauntletDurationSec = 300f,
                FinaleSelectDurationSec = 15f,
                FinaleDuelDurationSec = 75f,
                RoundEndDurationSec = 12f,
                CheckpointLives = 2,
                LokiRatioThreshold = 6,
                LokiCatwalkSpeedMultiplier = 1.65f,
                RunnerAirControl = 0.8f,
                RunnerStaminaCostMultiplier = 0.15f,
                TrapCooldownScale = 0.85f,
                ThorTelegraphSec = 1.4f,
                BotLokiReactionDelaySec = 0.22f,
                SiegeFortifyDurationSec = 70f,
                SiegeNightDurationSec = 200f,
                SiegeExtractionDurationSec = 30f,
                SiegeStartingNails = 250,
                SiegeRepairCostNails = 6,
                SiegeRepairHpAmount = 95f,
                SiegeUndeadRespawnSec = 4.5f,
                SiegeHordeScale = 1.25f,
                DerbyDurationSec = 110f,
                DerbySuddenDeathSec = 25f,
                DerbyBombFuseSec = 1.75f,
                DerbyDefaultBlastRange = 3,
                DerbyDefaultMaxBombs = 2,
                DerbyPowerupDropChance = 0.35f,
                DerbyKnockbackMultiplier = 3.1f,
                BasaltPadLifetimeSec = 9.0f,
                DerbyBasaltPadLifetimeSec = 11.5f,
                CrowbarShoveMultiplier = 2.8f
            };

            string json = DeathrunBalanceConfig.SerializeToJson(custom);
            Assert.True(DeathrunBalanceConfig.TryDeserializeFromJson(json, out DeathrunBalanceData parsed, out string err), err);

            Assert.Equal(custom.CheckpointLives, parsed.CheckpointLives);
            Assert.Equal(custom.LokiCatwalkSpeedMultiplier, parsed.LokiCatwalkSpeedMultiplier, 3);
            Assert.Equal(custom.ThorTelegraphSec, parsed.ThorTelegraphSec, 3);
            Assert.Equal(custom.SiegeStartingNails, parsed.SiegeStartingNails);
            Assert.Equal(custom.SiegeRepairCostNails, parsed.SiegeRepairCostNails);
            Assert.Equal(custom.SiegeRepairHpAmount, parsed.SiegeRepairHpAmount, 3);
            Assert.Equal(custom.DerbyDefaultBlastRange, parsed.DerbyDefaultBlastRange);
            Assert.Equal(custom.DerbyDefaultMaxBombs, parsed.DerbyDefaultMaxBombs);
            Assert.Equal(custom.DerbyPowerupDropChance, parsed.DerbyPowerupDropChance, 3);
            Assert.Equal(custom.CrowbarShoveMultiplier, parsed.CrowbarShoveMultiplier, 3);

            // Sanitization clamps extreme, negative, NaN, and Infinity inputs
            var extreme = new DeathrunBalanceData
            {
                SchemaVersion = -5,
                CheckpointLives = 999,
                LokiCatwalkSpeedMultiplier = float.NaN,
                ThorTelegraphSec = 0.01f,
                SiegeStartingNails = -100,
                DerbyDurationSec = 30f,
                DerbySuddenDeathSec = 99f, // must clamp to DerbyDurationSec (30f)
                DerbyDefaultMaxBombs = 42, // cap 5
                DerbyDefaultBlastRange = 99, // cap 6
                DerbyPowerupDropChance = float.PositiveInfinity
            };

            DeathrunBalanceData clean = DeathrunBalanceConfig.Sanitize(extreme);
            Assert.Equal(1, clean.SchemaVersion);
            Assert.Equal(10, clean.CheckpointLives);
            Assert.Equal(1.45f, clean.LokiCatwalkSpeedMultiplier, 3);
            Assert.Equal(0.4f, clean.ThorTelegraphSec, 3);
            Assert.Equal(20, clean.SiegeStartingNails);
            Assert.Equal(30f, clean.DerbySuddenDeathSec, 3);
            Assert.Equal(5, clean.DerbyDefaultMaxBombs);
            Assert.Equal(6, clean.DerbyDefaultBlastRange);
            Assert.Equal(0.28f, clean.DerbyPowerupDropChance, 3);

            // Malformed JSON rejected cleanly
            Assert.False(DeathrunBalanceConfig.TryDeserializeFromJson("{ not valid json", out _, out string badErr));
            Assert.False(string.IsNullOrEmpty(badErr));
        }

        // =========================================================================
        // 6. DeathrunProfileManager — 4 Built-In Presets & Save/Load
        // =========================================================================

        [Fact]
        public void DeathrunProfileManager_AllFourPresets_AndDiskSaveLoadRoundTrip()
        {
            Assert.Equal(4, DeathrunProfileManager.BuiltInPresetNames.Length);
            Assert.Contains("Default", DeathrunProfileManager.BuiltInPresetNames);
            Assert.Contains("HardcoreClassic", DeathrunProfileManager.BuiltInPresetNames);
            Assert.Contains("ChaosParty", DeathrunProfileManager.BuiltInPresetNames);
            Assert.Contains("SiegeNightmare", DeathrunProfileManager.BuiltInPresetNames);

            Assert.True(DeathrunProfileManager.TryGetBuiltInPreset("Default", out DeathrunBalanceData def));
            Assert.Equal(0, def.CheckpointLives);
            Assert.Equal(200, def.SiegeStartingNails);

            Assert.True(DeathrunProfileManager.TryGetBuiltInPreset("HardcoreClassic", out DeathrunBalanceData hc));
            Assert.Equal(0, hc.CheckpointLives);
            Assert.Equal(0.75f, hc.TrapCooldownScale, 3);
            Assert.Equal(0.9f, hc.ThorTelegraphSec, 3);

            Assert.True(DeathrunProfileManager.TryGetBuiltInPreset("ChaosParty", out DeathrunBalanceData chaos));
            Assert.Equal(3, chaos.CheckpointLives);
            Assert.Equal(3, chaos.DerbyDefaultMaxBombs);
            Assert.Equal(3, chaos.DerbyDefaultBlastRange);
            Assert.Equal(3.9f, chaos.DerbyKnockbackMultiplier, 3);

            Assert.True(DeathrunProfileManager.TryGetBuiltInPreset("SiegeNightmare", out DeathrunBalanceData nightmare));
            Assert.Equal(120, nightmare.SiegeStartingNails);
            Assert.Equal(1.5f, nightmare.SiegeHordeScale, 3);
            Assert.Equal(240f, nightmare.SiegeNightDurationSec, 3);

            // Profile name sanitization
            Assert.Equal("Friday_Night-01", DeathrunProfileManager.SanitizeProfileName("  Friday_Night-01!!/..\\ "));
            Assert.Equal(string.Empty, DeathrunProfileManager.SanitizeProfileName("///..."));

            string tempRoot = Path.Combine(Path.GetTempPath(), "ValheimDeathrunProfileTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var customProfile = new DeathrunBalanceData
                {
                    CheckpointLives = 2,
                    SiegeStartingNails = 310,
                    DerbyDefaultMaxBombs = 4,
                    CrowbarShoveMultiplier = 4.2f
                };

                Assert.True(DeathrunProfileManager.SaveProfile("ClanNight_1", customProfile, out string saveMsg, tempRoot), saveMsg);
                Assert.Contains("ClanNight_1", saveMsg);

                List<string> profiles = DeathrunProfileManager.ListProfiles(tempRoot);
                Assert.Contains("Default", profiles);
                Assert.Contains("HardcoreClassic", profiles);
                Assert.Contains("ChaosParty", profiles);
                Assert.Contains("SiegeNightmare", profiles);
                Assert.Contains("ClanNight_1", profiles);

                Assert.True(DeathrunProfileManager.TryLoadProfile("ClanNight_1", out DeathrunBalanceData loaded, out string loadMsg, tempRoot), loadMsg);
                Assert.Equal(2, loaded.CheckpointLives);
                Assert.Equal(310, loaded.SiegeStartingNails);
                Assert.Equal(4, loaded.DerbyDefaultMaxBombs);
                Assert.Equal(4.2f, loaded.CrowbarShoveMultiplier, 3);

                // Built-in preset loads even without a disk file
                Assert.True(DeathrunProfileManager.TryLoadProfile("SiegeNightmare", out DeathrunBalanceData presetLoaded, out _, tempRoot));
                Assert.Equal(120, presetLoaded.SiegeStartingNails);

                // Missing profile returns false
                Assert.False(DeathrunProfileManager.TryLoadProfile("DoesNotExist99", out _, out _, tempRoot));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }
    }
}
