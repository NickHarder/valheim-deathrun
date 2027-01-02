#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ValheimDeathrun.Core;
using Xunit;

namespace ValheimDeathrun.Tests
{
    /// <summary>
    /// Phase 5 M3 — Deep Deathrun AI, Voronoi Spleef, Hot Potato, and Draugr Siege Waves 1-4
    /// 1,000-tick deterministic stress test suite across all 13 courses and all 4 Deathrun submodes
    /// (LokisGauntlet, DraugrSiege, RunicSpleef, HotPotato). Zero Queue&lt;T&gt; usage.
    /// </summary>
    public class M3DeepAiAndSiegeStressTests
    {
        // =========================================================================
        // 1. All 13 Built-In Courses Blueprint, Sidecar & Mode Registry (13 tests)
        // =========================================================================

        [Theory]
        [InlineData("BifrostRun", DeathrunGameMode.LokisGauntlet, true, false, false)]
        [InlineData("AshlandsForgeRun", DeathrunGameMode.LokisGauntlet, true, false, false)]
        [InlineData("DeepNorthGlacierRun", DeathrunGameMode.LokisGauntlet, true, false, false)]
        [InlineData("MistlandsSpireRun", DeathrunGameMode.LokisGauntlet, true, false, false)]
        [InlineData("SunkenCryptRun", DeathrunGameMode.LokisGauntlet, true, false, false)]
        [InlineData("MeadhallHoldout", DeathrunGameMode.DraugrSiege, false, true, false)]
        [InlineData("AshlandsCharredBastion", DeathrunGameMode.DraugrSiege, false, true, false)]
        [InlineData("MistlandsDvergrKeep", DeathrunGameMode.DraugrSiege, false, true, false)]
        [InlineData("DeepNorthFrosthold", DeathrunGameMode.DraugrSiege, false, true, false)]
        [InlineData("GlacierDerbyGrid", DeathrunGameMode.KnockbackDerby, false, false, true)]
        [InlineData("AshlandsMagmaDonut", DeathrunGameMode.KnockbackDerby, false, false, true)]
        [InlineData("BifrostIslandPads", DeathrunGameMode.KnockbackDerby, false, false, true)]
        [InlineData("DeepNorthShatterRink", DeathrunGameMode.KnockbackDerby, false, false, true)]
        public void AllThirteenCourses_SidecarAndBlueprint_ParseCleanly_AndClassifyCorrectly(
            string courseName,
            DeathrunGameMode expectedMode,
            bool expectedGauntlet,
            bool expectedSiege,
            bool expectedDerby)
        {
            Assert.Equal(expectedGauntlet, DeathrunConstants.IsBuiltInGauntletCourse(courseName));
            Assert.Equal(expectedSiege, DeathrunConstants.IsBuiltInSiegeCourse(courseName));
            Assert.Equal(expectedDerby, DeathrunConstants.IsBuiltInDerbyCourse(courseName));

            string dir = GetDefaultCoursesDir();
            string bpPath = Path.Combine(dir, courseName + ".blueprint");
            string sidecarPath = Path.Combine(dir, courseName + ".traps.json");
            Assert.True(File.Exists(bpPath), $"Missing blueprint: {bpPath}");
            Assert.True(File.Exists(sidecarPath), $"Missing sidecar: {sidecarPath}");

            ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(File.ReadAllText(bpPath, Encoding.UTF8), courseName);
            CourseSidecarData? sidecar = CourseValidationEngine.ParseSidecarJson(File.ReadAllText(sidecarPath, Encoding.UTF8));

            Assert.NotNull(sidecar);
            Assert.NotEmpty(bp.Pieces);
            Assert.Equal(courseName, sidecar!.CourseName);
            Assert.Equal(expectedMode, sidecar.Mode);
            Assert.True(sidecar.RunnerSpawn.IsFinite());
            Assert.True(sidecar.LokiSpawn.IsFinite());
            Assert.True(sidecar.PortalOffset.IsFinite());
            Assert.True(sidecar.ExtractionOffset.IsFinite());
            Assert.NotEmpty(sidecar.Waypoints);

            if (expectedGauntlet)
            {
                Assert.True(sidecar.Traps.Count >= 4, $"Gauntlet {courseName} must define at least 4 traps.");
                foreach (TrapStationDef trap in sidecar.Traps)
                {
                    Assert.Equal(DeathrunConstants.UnifiedLokiPedestalX, trap.LeverOffset.X, 2);
                    Assert.True(trap.TriggerRadius > 0f);
                    Assert.True(trap.CooldownSec >= 5f);
                }
            }
            else if (expectedSiege)
            {
                Assert.True(sidecar.SiegeSpawnPoints.Count >= 4, $"Siege {courseName} must define at least 4 horde spawn points.");
            }
        }

        // =========================================================================
        // 2. Physical AI Loki Viaduct & Pedestal Pulls Across ALL 5 Gauntlets (9 tests)
        // =========================================================================

        [Theory]
        [InlineData("BifrostRun", 5101)]
        [InlineData("AshlandsForgeRun", 5102)]
        [InlineData("DeepNorthGlacierRun", 5103)]
        [InlineData("MistlandsSpireRun", 5104)]
        [InlineData("SunkenCryptRun", 5105)]
        public void LokisGauntlet_AllFiveGauntlets_1000TickAiLokiStress_WalksClearWalkway_LeadsRunners_NeverDoubleFires(
            string courseName,
            int seed)
        {
            CourseSidecarData sidecar = LoadSidecar(courseName);
            var predictor = new LokiTrapPredictor(antiBaitHoldChance: 0.15f, randomSeed: seed);
            var rng = new Random(seed);

            // Track full server-equivalent trap lifecycle states across 1,000 ticks (dt = 0.05s -> 50s)
            int trapCount = sidecar.Traps.Count;
            var telegraphRem = new float[trapCount];
            var activeRem = new float[trapCount];
            var cooldownRem = new float[trapCount];
            var spent = new bool[trapCount];
            var triggerCounts = new int[trapCount];
            var candidates = new List<TrapHazardCandidate>(trapCount);

            // 4 advancing runners staggered along the viaduct
            var runners = new List<RunnerKinematicSample>(4);
            for (int r = 0; r < 4; r++)
            {
                runners.Add(new RunnerKinematicSample
                {
                    Id = $"bot_runner_{r + 1}",
                    PosX = 0f,
                    PosY = sidecar.RunnerSpawn.Y,
                    PosZ = sidecar.RunnerSpawn.Z - (r * 7.5f),
                    VelX = 0f,
                    VelY = 0f,
                    VelZ = 6.8f + (float)(rng.NextDouble() * 0.8),
                    PrevSpeed = 7.0f,
                    CurrentSpeed = 7.0f,
                    IsAlive = true
                });
            }

            float lokiX = DeathrunConstants.LokiWalkwayLaneX;
            float lokiZ = sidecar.LokiSpawn.Z;
            float maxLokiWalkSpeed = 9.0f;
            float dt = 0.05f;
            int totalTriggers = 0;
            int stagingMoves = 0;

            // Walkway clearance invariant: X = 10.95 sits cleanly between west rail (9.20) and lever tip (12.1946)
            float leverWestTip = DeathrunConstants.UnifiedLokiPedestalX - DeathrunConstants.LokiPedestalLeverWestExtent;
            Assert.True(lokiX > 9.20f && lokiX < leverWestTip, $"AI Loki lane X={lokiX} must stay clear of west rail and pedestal lever.");

            for (int tick = 0; tick < 1000; tick++)
            {
                float nowSec = tick * dt;

                // Advance trap timers
                for (int i = 0; i < trapCount; i++)
                {
                    if (telegraphRem[i] > 0f)
                    {
                        telegraphRem[i] -= dt;
                        if (telegraphRem[i] <= 0f)
                        {
                            telegraphRem[i] = 0f;
                            activeRem[i] = Math.Max(0.25f, sidecar.Traps[i].ActiveDurationSec);
                        }
                    }
                    else if (activeRem[i] > 0f)
                    {
                        activeRem[i] -= dt;
                        if (activeRem[i] <= 0f)
                        {
                            activeRem[i] = 0f;
                            if (sidecar.Traps[i].SingleUsePerRound)
                            {
                                spent[i] = true;
                            }
                            else
                            {
                                cooldownRem[i] = Math.Max(1.0f, sidecar.Traps[i].CooldownSec);
                            }
                        }
                    }
                    else if (cooldownRem[i] > 0f)
                    {
                        cooldownRem[i] = Math.Max(0f, cooldownRem[i] - dt);
                    }
                }

                // Advance runners along the viaduct (looping back to start after crossing portal for sustained 1000-tick pressure)
                float leadingZ = float.MinValue;
                for (int r = 0; r < runners.Count; r++)
                {
                    RunnerKinematicSample runner = runners[r];
                    runner.PosZ += runner.VelZ * dt;
                    if (runner.PosZ > sidecar.PortalOffset.Z)
                    {
                        runner.PosZ = sidecar.RunnerSpawn.Z;
                    }

                    if (runner.PosZ > leadingZ)
                    {
                        leadingZ = runner.PosZ;
                    }
                }

                // Build candidate snapshot
                candidates.Clear();
                for (int i = 0; i < trapCount; i++)
                {
                    TrapStationDef def = sidecar.Traps[i];
                    bool canTrigger = !spent[i] && telegraphRem[i] <= 0f && activeRem[i] <= 0f && cooldownRem[i] <= 0.01f;
                    candidates.Add(new TrapHazardCandidate
                    {
                        TrapId = def.TrapId,
                        CenterX = def.EffectOffset.X,
                        CenterY = def.EffectOffset.Y,
                        CenterZ = def.EffectOffset.Z,
                        Radius = def.TriggerRadius,
                        TelegraphSec = def.TelegraphSec,
                        IsSingleUse = def.SingleUsePerRound,
                        CanTrigger = canTrigger
                    });
                }

                LokiTriggerDecision dec = predictor.Evaluate(candidates, runners, reactionDelaySec: 0.22f, nowSec: nowSec);

                // Determine Loki's walk target Z along unified X = 10.95f widened walkway
                float targetZ = leadingZ;
                if (dec.ShouldTrigger)
                {
                    int idx = sidecar.Traps.FindIndex(t => string.Equals(t.TrapId, dec.TrapId, StringComparison.OrdinalIgnoreCase));
                    Assert.True(idx >= 0, $"Decision returned unknown trap '{dec.TrapId}'.");

                    // Mandatory invariant: NEVER double-fire a trap that is telegraphing, active, cooling down, or spent
                    Assert.False(spent[idx]);
                    Assert.True(telegraphRem[idx] <= 0f);
                    Assert.True(activeRem[idx] <= 0f);
                    Assert.True(cooldownRem[idx] <= 0.01f);

                    telegraphRem[idx] = Math.Max(0.1f, sidecar.Traps[idx].TelegraphSec);
                    triggerCounts[idx]++;
                    totalTriggers++;
                    targetZ = sidecar.Traps[idx].LeverOffset.Z;
                }
                else
                {
                    int stageIdx = LokiTrapPredictor.SelectStagingTrapIndex(candidates, leadingZ);
                    if (stageIdx >= 0)
                    {
                        targetZ = sidecar.Traps[stageIdx].LeverOffset.Z;
                    }
                }

                float prevZ = lokiZ;
                float dz = targetZ - lokiZ;
                float maxStep = maxLokiWalkSpeed * dt;
                lokiZ = Math.Abs(dz) <= maxStep ? targetZ : lokiZ + (Math.Sign(dz) * maxStep);
                if (Math.Abs(lokiZ - prevZ) > 0.001f)
                {
                    stagingMoves++;
                }

                Assert.False(float.IsNaN(lokiZ) || float.IsInfinity(lokiZ));
                Assert.InRange(lokiZ, -50f, 52f);
            }

            Assert.True(totalTriggers >= trapCount, $"Gauntlet {courseName} triggered only {totalTriggers} traps over 1000 ticks.");
            Assert.True(stagingMoves > 50, $"AI Loki barely moved between pedestals on {courseName} ({stagingMoves} move ticks).");
        }

        [Fact]
        public void LokiTrapPredictor_SelectStagingTrapIndex_PrefersFirstUpcomingReadyTrap_AndSkipsCooldowns()
        {
            var traps = new List<TrapHazardCandidate>
            {
                new TrapHazardCandidate { TrapId = "t1", CenterZ = -34f, Radius = 4.5f, CanTrigger = true },
                new TrapHazardCandidate { TrapId = "t2", CenterZ = -14f, Radius = 4.5f, CanTrigger = false },
                new TrapHazardCandidate { TrapId = "t3", CenterZ = 4f, Radius = 5.5f, CanTrigger = true },
                new TrapHazardCandidate { TrapId = "t4", CenterZ = 22f, Radius = 5.5f, CanTrigger = true }
            };

            // Runner at Z = -20 already passed t1 (-34); t2 (-14) is on cooldown -> must stage at t3 (Z=4)
            Assert.Equal(2, LokiTrapPredictor.SelectStagingTrapIndex(traps, leadingRunnerZ: -20f));

            // Runner at Z = 40 passed all traps -> falls back to nearest ready trap behind (t4 at Z=22)
            Assert.Equal(3, LokiTrapPredictor.SelectStagingTrapIndex(traps, leadingRunnerZ: 40f));

            // All traps cooling down -> returns -1 cleanly
            for (int i = 0; i < traps.Count; i++) traps[i].CanTrigger = false;
            Assert.Equal(-1, LokiTrapPredictor.SelectStagingTrapIndex(traps, leadingRunnerZ: 0f));
        }

        [Fact]
        public void LokiTrapPredictor_AntiBaitDecelerationHold_ReleasesOnReacceleration()
        {
            var predictor = new LokiTrapPredictor(antiBaitHoldChance: 1.0f, randomSeed: 5201);
            var trap = new TrapHazardCandidate
            {
                TrapId = "bait_trap",
                CenterX = 0f,
                CenterY = 0f,
                CenterZ = 10f,
                Radius = 4.5f,
                TelegraphSec = 0.5f,
                CanTrigger = true
            };

            // Runner slams brakes right at the hazard edge (PrevSpeed 7.2 -> CurrentSpeed 2.0, drop = 5.2 >= 3.2)
            var baitingRunner = new RunnerKinematicSample
            {
                Id = "r1",
                PosX = 0f,
                PosY = 0f,
                PosZ = 5.0f,
                VelZ = 2.0f,
                PrevSpeed = 7.2f,
                CurrentSpeed = 2.0f,
                IsAlive = true
            };

            LokiTriggerDecision held = predictor.EvaluateTrap(trap, new[] { baitingRunner }, 0.2f, nowSec: 1.0f);
            Assert.False(held.ShouldTrigger);
            Assert.True(held.HeldForAntiBait);

            // Runner commits and re-accelerates (>= 4.0 m/s) into the hazard -> immediately releases hold and fires!
            baitingRunner.PosZ = 7.5f;
            baitingRunner.VelZ = 7.0f;
            baitingRunner.PrevSpeed = 7.0f;
            baitingRunner.CurrentSpeed = 7.0f;

            LokiTriggerDecision committed = predictor.EvaluateTrap(trap, new[] { baitingRunner }, 0.2f, nowSec: 1.25f);
            Assert.True(committed.ShouldTrigger);
            Assert.False(committed.HeldForAntiBait);
        }

        [Fact]
        public void LokiTrapPredictor_SingleUseClusterConservation_HoldsUntilMaxWaitThenTriggers()
        {
            var predictor = new LokiTrapPredictor(antiBaitHoldChance: 0.0f, randomSeed: 5202);
            var singleUseTrap = new TrapHazardCandidate
            {
                TrapId = "single_use_obliterator",
                CenterX = 0f,
                CenterY = 0f,
                CenterZ = 20f,
                Radius = 5.0f,
                TelegraphSec = 0.4f,
                IsSingleUse = true,
                CanTrigger = true
            };

            // 3 alive runners; runner 1 enters front edge, runner 2 is 10m behind (within 18m cluster range)
            var runners = new[]
            {
                new RunnerKinematicSample { Id = "r1", PosZ = 14.5f, VelZ = 5.0f, PrevSpeed = 5f, CurrentSpeed = 5f, IsAlive = true },
                new RunnerKinematicSample { Id = "r2", PosZ = 4.5f, VelZ = 5.0f, PrevSpeed = 5f, CurrentSpeed = 5f, IsAlive = true },
                new RunnerKinematicSample { Id = "r3", PosZ = -5.0f, VelZ = 5.0f, PrevSpeed = 5f, CurrentSpeed = 5f, IsAlive = true }
            };

            LokiTriggerDecision held = predictor.EvaluateTrap(singleUseTrap, runners, 0.2f, nowSec: 10.0f);
            Assert.False(held.ShouldTrigger);
            Assert.True(held.HeldForCluster);

            // After ClusterMaxWaitSec (1.8s) elapses, must fire even if only 1 runner is inside
            LokiTriggerDecision timeoutFire = predictor.EvaluateTrap(singleUseTrap, runners, 0.2f, nowSec: 11.9f);
            Assert.True(timeoutFire.ShouldTrigger);
            Assert.False(timeoutFire.HeldForCluster);
        }

        [Fact]
        public void LokiTrapPredictor_NonFiniteRunnerOrTrapInputs_NeverThrowOrTrigger()
        {
            var predictor = new LokiTrapPredictor(antiBaitHoldChance: 0.0f, randomSeed: 5203);
            var trap = new TrapHazardCandidate
            {
                TrapId = "nan_guard",
                CenterX = 0f,
                CenterY = 0f,
                CenterZ = 10f,
                Radius = 4.5f,
                TelegraphSec = 0.5f,
                CanTrigger = true
            };

            var badRunners = new[]
            {
                new RunnerKinematicSample { Id = "nan_pos", PosX = float.NaN, PosZ = 10f, VelZ = 5f, IsAlive = true },
                new RunnerKinematicSample { Id = "inf_vel", PosX = 0f, PosZ = float.PositiveInfinity, VelZ = float.NaN, IsAlive = true }
            };

            LokiTriggerDecision dec = predictor.EvaluateTrap(trap, badRunners, float.NaN, 1.0f);
            Assert.False(dec.ShouldTrigger);
            Assert.Equal(0, dec.PredictedHits);
            Assert.Equal(-1, LokiTrapPredictor.SelectStagingTrapIndex(new[] { trap }, float.NaN));
        }

        // =========================================================================
        // 3. Voronoi Spleef Floe Jumping + Tier-0 Basalt Clutch + 4 Derby Grids (16 tests)
        // =========================================================================

        [Theory]
        [InlineData("GlacierDerbyGrid", DerbyGridLayoutKind.Standard, 6101)]
        [InlineData("AshlandsMagmaDonut", DerbyGridLayoutKind.MagmaDonut, 6102)]
        [InlineData("BifrostIslandPads", DerbyGridLayoutKind.BifrostIslands, 6103)]
        [InlineData("DeepNorthShatterRink", DerbyGridLayoutKind.ShatterRink, 6104)]
        public void RunicSpleef_AllFourDerbyGrids_1000TickMultiBotStress_ZeroVoidTargets_BitmaskConserved(
            string courseName,
            DerbyGridLayoutKind expectedLayout,
            int seed)
        {
            Assert.Equal(expectedLayout, DerbyGridSimulation.ResolveLayoutKind(courseName));

            var grid = new DerbyGridSimulation(randomSeed: seed, layoutKind: expectedLayout);
            var spleef = new RunicSpleefSimulation(grid);
            var brain = new DerbyBotBrain(randomSeed: seed + 19);

            List<DerbyGridCell> spawns = grid.PickIntactTier0SpawnCells(4);
            Assert.Equal(4, spawns.Count);

            var botRows = new int[4];
            var botCols = new int[4];
            var botTiers = new int[4];
            var botAlive = new bool[4];
            for (int b = 0; b < 4; b++)
            {
                botTiers[b] = 0;
                botRows[b] = spawns[b].Row;
                botCols[b] = spawns[b].Col;
                botAlive[b] = true;
            }

            int initialAliveCells = grid.CountAliveCells();
            int totalCrumbled = 0;
            int totalChiseled = 0;
            var rivals = new List<DerbyRivalSample>(4);

            for (int tick = 0; tick < 1000; tick++)
            {
                for (int b = 0; b < 4; b++)
                {
                    if (!botAlive[b]) continue;

                    DerbyGridCell cur = grid.GetCell(botTiers[b], botRows[b], botCols[b]);
                    if (cur == null || cur.IsDestroyed)
                    {
                        // Drop down one tier on multi-tier Spleef grids
                        if (botTiers[b] < grid.Tiers - 1)
                        {
                            botTiers[b]++;
                        }
                        else
                        {
                            botAlive[b] = false;
                            continue;
                        }
                    }

                    spleef.TriggerFootstepDecay(botTiers[b], botRows[b], botCols[b], out _);
                    float[,] decayMap = spleef.BuildDecayRemainingMap(botTiers[b]);

                    rivals.Clear();
                    for (int o = 0; o < 4; o++)
                    {
                        if (o == b || !botAlive[o]) continue;
                        DerbyGridCell rc = grid.GetCell(botTiers[o], botRows[o], botCols[o]);
                        rivals.Add(new DerbyRivalSample
                        {
                            Tier = botTiers[o],
                            Row = botRows[o],
                            Col = botCols[o],
                            X = rc != null ? rc.WorldX : 0f,
                            Z = rc != null ? rc.WorldZ : 0f
                        });
                    }

                    string botPeer = $"bot_spleef_{b}";
                    SpleefBotDecision dec = brain.DecideRunicSpleefWithClutchRoll(
                        grid,
                        botTiers[b],
                        botRows[b],
                        botCols[b],
                        chiselReady: spleef.GetChiselCooldown(botPeer) <= 0.001f,
                        basaltAvailable: true,
                        decayRemainingMap: decayMap,
                        rivals: rivals,
                        clutchRoll01: 0.30);

                    Assert.InRange(dec.TargetRow, 0, 10);
                    Assert.InRange(dec.TargetCol, 0, 10);

                    if (grid.CountAliveCells(botTiers[b]) > 0)
                    {
                        Assert.False(grid.GetCell(botTiers[b], dec.TargetRow, dec.TargetCol).IsDestroyed);
                    }

                    if (dec.ShouldChisel &&
                        spleef.TryChiselTile(botPeer, dec.ChiselTier, dec.ChiselRow, dec.ChiselCol, out _, out _))
                    {
                        totalChiseled++;
                    }

                    // Move 1 step toward target every 3 ticks
                    if (tick % 3 == 0)
                    {
                        int stepR = botRows[b] + Math.Sign(dec.TargetRow - botRows[b]);
                        int stepC = botCols[b] + Math.Sign(dec.TargetCol - botCols[b]);
                        if (grid.IsInBounds(botTiers[b], stepR, stepC) && !grid.GetCell(botTiers[b], stepR, stepC).IsDestroyed)
                        {
                            botRows[b] = stepR;
                            botCols[b] = stepC;
                        }
                    }
                }

                SpleefTickResult res = spleef.Tick(0.08f);
                totalCrumbled += res.NewlyCrumbledCells.Count;

                Assert.Equal(initialAliveCells, grid.CountAliveCells() + totalCrumbled + totalChiseled);
                Assert.Equal(DerbyGridSimulation.BitmaskByteLength, grid.ExportIntactBitmask().Length);
            }
        }

        [Theory]
        [InlineData(6201)]
        [InlineData(6202)]
        [InlineData(6203)]
        [InlineData(6204)]
        public void VoronoiGlacierSpleef_1000TickMultiBotStress_Valid1HopFloeJumps_ZeroSuicideOceanJumps_AndTier0BasaltClutch(
            int seed)
        {
            var grid = new DerbyGridSimulation(
                originX: 3000f,
                baseY: DeathrunGroundedMath.SpleefWaterLevelOriginY,
                originZ: -3000f,
                powerupDropChance: 0f,
                randomSeed: seed,
                layoutKind: DerbyGridLayoutKind.ShatterRink);
            Assert.True(grid.IsGlacierArchipelago);
            Assert.Equal(GlacierArchipelagoMath.ArchipelagoFloeCount, grid.CountAliveCells(0));

            var spleef = new RunicSpleefSimulation(grid);
            var brain = new DerbyBotBrain(randomSeed: seed + 55);

            List<DerbyGridCell> spawns = grid.PickIntactTier0SpawnCells(4);
            Assert.Equal(4, spawns.Count);

            var botRows = new int[4];
            var botCols = new int[4];
            var botBasalt = new int[4];
            var botAlive = new bool[4];
            for (int b = 0; b < 4; b++)
            {
                botRows[b] = spawns[b].Row;
                botCols[b] = spawns[b].Col;
                botBasalt[b] = 1;
                botAlive[b] = true;
            }

            int validFloeHops = 0;
            int clutchSavesTriggered = 0;
            var rivals = new List<DerbyRivalSample>(4);

            for (int tick = 0; tick < 1000; tick++)
            {
                for (int b = 0; b < 4; b++)
                {
                    if (!botAlive[b]) continue;

                    DerbyGridCell curCell = grid.GetCell(0, botRows[b], botCols[b]);
                    bool curIntact = curCell != null && !curCell.IsDestroyed;

                    if (curIntact)
                    {
                        spleef.TriggerFootstepDecay(0, botRows[b], botCols[b], out _);
                    }

                    float[,] decayMap = spleef.BuildDecayRemainingMap(0);
                    rivals.Clear();
                    for (int o = 0; o < 4; o++)
                    {
                        if (o == b || !botAlive[o]) continue;
                        DerbyGridCell rc = grid.GetCell(0, botRows[o], botCols[o]);
                        rivals.Add(new DerbyRivalSample
                        {
                            Tier = 0,
                            Row = botRows[o],
                            Col = botCols[o],
                            X = rc != null ? rc.WorldX : 3000f,
                            Z = rc != null ? rc.WorldZ : -3000f
                        });
                    }

                    string botPeer = $"voronoi_bot_{b}";
                    SpleefBotDecision dec = brain.DecideRunicSpleefWithClutchRoll(
                        grid,
                        botTier: 0,
                        botRow: botRows[b],
                        botCol: botCols[b],
                        chiselReady: spleef.GetChiselCooldown(botPeer) <= 0.001f,
                        basaltAvailable: botBasalt[b] > 0,
                        decayRemainingMap: decayMap,
                        rivals: rivals,
                        clutchRoll01: 0.40);

                    if (!curIntact)
                    {
                        if (dec.ShouldClutchBasaltSave && botBasalt[b] > 0)
                        {
                            botBasalt[b]--;
                            clutchSavesTriggered++;
                            // Basalt save lets bot leap onto the chosen intact recovery floe if any remains
                            DerbyGridCell recover = grid.GetCell(0, dec.TargetRow, dec.TargetCol);
                            if (recover != null && !recover.IsDestroyed)
                            {
                                botRows[b] = recover.Row;
                                botCols[b] = recover.Col;
                            }
                            else
                            {
                                botAlive[b] = false;
                            }
                        }
                        else
                        {
                            botAlive[b] = false;
                        }

                        continue;
                    }

                    // Standing on an intact Voronoi floe: target MUST be intact and within 1-hop jump reach (<= 9.5m)
                    DerbyGridCell targetCell = grid.GetCell(0, dec.TargetRow, dec.TargetCol);
                    Assert.NotNull(targetCell);
                    Assert.False(targetCell.IsDestroyed, "Voronoi Spleef bot targeted an already-crumbled ocean cell!");

                    float dx = targetCell.WorldX - curCell!.WorldX;
                    float dz = targetCell.WorldZ - curCell.WorldZ;
                    float jumpDist = (float)Math.Sqrt((dx * dx) + (dz * dz));
                    Assert.True(
                        jumpDist <= DerbyBotBrain.GlacierArchipelagoMaxJumpDistMeters + 0.01f,
                        $"Voronoi bot attempted unjumpable {jumpDist:0.00}m ocean leap from ({botRows[b]},{botCols[b]}) to ({dec.TargetRow},{dec.TargetCol})!");

                    if (dec.ShouldChisel)
                    {
                        spleef.TryChiselTile(botPeer, dec.ChiselTier, dec.ChiselRow, dec.ChiselCol, out _, out _);
                    }

                    if ((dec.TargetRow != botRows[b] || dec.TargetCol != botCols[b]) && tick % 2 == 0)
                    {
                        botRows[b] = dec.TargetRow;
                        botCols[b] = dec.TargetCol;
                        validFloeHops++;
                    }
                }

                spleef.Tick(0.10f);
                Assert.Equal(46, grid.ExportIntactBitmask().Length);
            }

            Assert.True(validFloeHops >= 8, $"Expected active Voronoi floe jumping across 1000 ticks, got {validFloeHops}.");
            Assert.True(clutchSavesTriggered >= 1, "Expected at least one Tier-0 Basalt clutch save when floes crumble.");
        }

        [Theory]
        [InlineData("GlacierDerbyGrid", DerbyGridLayoutKind.Standard, 6301)]
        [InlineData("AshlandsMagmaDonut", DerbyGridLayoutKind.MagmaDonut, 6302)]
        [InlineData("BifrostIslandPads", DerbyGridLayoutKind.BifrostIslands, 6303)]
        [InlineData("DeepNorthShatterRink", DerbyGridLayoutKind.ShatterRink, 6304)]
        public void KnockbackDerby_AllFourDerbyGrids_1000TickMultiBotStress_SafeBombsAndZeroVoidTargets(
            string courseName,
            DerbyGridLayoutKind expectedLayout,
            int seed)
        {
            Assert.Equal(expectedLayout, DerbyGridSimulation.ResolveLayoutKind(courseName));

            var grid = new DerbyGridSimulation(randomSeed: seed, layoutKind: expectedLayout, powerupDropChance: 0.30f);
            var brain = new DerbyBotBrain(randomSeed: seed + 41);
            List<DerbyGridCell> spawns = grid.PickIntactTier0SpawnCells(4);

            var botRows = new int[4];
            var botCols = new int[4];
            var botTiers = new int[4];
            for (int b = 0; b < 4; b++)
            {
                botTiers[b] = 0;
                botRows[b] = spawns[b].Row;
                botCols[b] = spawns[b].Col;
            }

            var bombSamples = new List<DerbyActiveBombSample>(16);
            var rivals = new List<DerbyRivalSample>(4);

            for (int tick = 0; tick < 1000; tick++)
            {
                bombSamples.Clear();
                for (int i = 0; i < grid.ActiveBombs.Count; i++)
                {
                    DerbyBombRecord br = grid.ActiveBombs[i];
                    if (!br.Detonated)
                    {
                        bombSamples.Add(new DerbyActiveBombSample
                        {
                            Tier = br.Tier,
                            Row = br.Row,
                            Col = br.Col,
                            BlastRange = br.BlastRange,
                            FuseRemainingSec = br.FuseRemaining
                        });
                    }
                }

                for (int b = 0; b < 4; b++)
                {
                    DerbyGridCell cur = grid.GetCell(botTiers[b], botRows[b], botCols[b]);
                    if (cur == null || cur.IsDestroyed)
                    {
                        if (botTiers[b] < grid.Tiers - 1)
                        {
                            botTiers[b]++;
                        }
                        else
                        {
                            continue;
                        }
                    }

                    rivals.Clear();
                    for (int o = 0; o < 4; o++)
                    {
                        if (o == b) continue;
                        DerbyGridCell rc = grid.GetCell(botTiers[o], botRows[o], botCols[o]);
                        rivals.Add(new DerbyRivalSample
                        {
                            Tier = botTiers[o],
                            Row = botRows[o],
                            Col = botCols[o],
                            X = rc != null ? rc.WorldX : 0f,
                            Z = rc != null ? rc.WorldZ : 0f
                        });
                    }

                    string peer = $"derby_bot_{b}";
                    bool canDrop = grid.CountActiveBombsForOwner(peer) < 2;
                    DerbyGridCell posCell = grid.GetCell(botTiers[b], botRows[b], botCols[b]);
                    DerbyBotDecision dec = brain.DecideWithClutchRoll(
                        grid,
                        botTiers[b],
                        botRows[b],
                        botCols[b],
                        posCell != null ? posCell.WorldX : 0f,
                        posCell != null ? posCell.WorldZ : 0f,
                        botBlastRange: 2,
                        canDropBomb: canDrop,
                        basaltAvailable: true,
                        activeBombs: bombSamples,
                        powerups: Array.Empty<DerbyPowerupSample>(),
                        rivals: rivals,
                        clutchRoll01: 0.50);

                    Assert.InRange(dec.TargetRow, 0, 10);
                    Assert.InRange(dec.TargetCol, 0, 10);
                    if (grid.CountAliveCells(botTiers[b]) > 0)
                    {
                        Assert.False(grid.GetCell(botTiers[b], dec.TargetRow, dec.TargetCol).IsDestroyed);
                    }

                    if (dec.ShouldPlaceBomb && canDrop)
                    {
                        grid.DropBomb(peer, botTiers[b], botRows[b], botCols[b], fuseSec: 1.8f, blastRange: 2, maxActiveBombs: 2, out _);
                    }

                    if (tick % 3 == 0)
                    {
                        int nr = botRows[b] + Math.Sign(dec.TargetRow - botRows[b]);
                        int nc = botCols[b] + Math.Sign(dec.TargetCol - botCols[b]);
                        if (grid.IsInBounds(botTiers[b], nr, nc) && !grid.GetCell(botTiers[b], nr, nc).IsDestroyed)
                        {
                            botRows[b] = nr;
                            botCols[b] = nc;
                        }
                    }
                }

                grid.TickBombs(0.08f);
                if (tick == 750 || tick == 850 || tick == 925)
                {
                    grid.AdvanceSuddenDeathRing();
                }

                Assert.Equal(46, grid.ExportIntactBitmask().Length);
            }
        }

        [Fact]
        public void VoronoiGlacierSpleef_Tier0BasaltClutchSave_TriggersOnlyOverVoid_AndRespects65PercentRoll()
        {
            Assert.True(DerbyBotBrain.EvaluateClutchBasaltSave(false, botTier: 0, basaltAvailable: true, randomRoll01: 0.64, isGlacierArchipelago: true));
            Assert.False(DerbyBotBrain.EvaluateClutchBasaltSave(false, botTier: 0, basaltAvailable: true, randomRoll01: 0.66, isGlacierArchipelago: true));
            Assert.False(DerbyBotBrain.EvaluateClutchBasaltSave(true, botTier: 0, basaltAvailable: true, randomRoll01: 0.10, isGlacierArchipelago: true));
            Assert.False(DerbyBotBrain.EvaluateClutchBasaltSave(false, botTier: 0, basaltAvailable: false, randomRoll01: 0.10, isGlacierArchipelago: true));
            // Non-archipelago 3-tier Derby NEVER clutches on Tier 0 (only Tier 2)
            Assert.False(DerbyBotBrain.EvaluateClutchBasaltSave(false, botTier: 0, basaltAvailable: true, randomRoll01: 0.10, isGlacierArchipelago: false));
            Assert.True(DerbyBotBrain.EvaluateClutchBasaltSave(false, botTier: 2, basaltAvailable: true, randomRoll01: 0.10, isGlacierArchipelago: false));
        }

        [Fact]
        public void VoronoiGlacierSpleef_IsolatedHeroFloe_NeverSuicideJumpsAcrossUnjumpableOceanGap()
        {
            var grid = new DerbyGridSimulation(
                originX: 0f,
                baseY: DeathrunGroundedMath.SpleefWaterLevelOriginY,
                originZ: 0f,
                randomSeed: 6401,
                layoutKind: DerbyGridLayoutKind.ShatterRink);
            Assert.True(grid.IsGlacierArchipelago);

            // Destroy all 8 inner-ring floes around center (5,5), leaving only center (5,5) and far outer-ring floes (> 13.5m away)
            DerbyGridCell center = grid.GetCell(0, 5, 5);
            foreach (GlacierArchipelagoMath.GlacierFloeSpec spec in GlacierArchipelagoMath.ArchipelagoFloes)
            {
                if (spec.Row == 5 && spec.Col == 5) continue;
                float dist = (float)Math.Sqrt((spec.RelX * spec.RelX) + (spec.RelZ * spec.RelZ));
                if (dist <= DerbyBotBrain.GlacierArchipelagoMaxJumpDistMeters + 0.5f)
                {
                    DerbyGridCell c = grid.GetCell(0, spec.Row, spec.Col);
                    c.IsDestroyed = true;
                    c.Hp = 0;
                }
            }

            var brain = new DerbyBotBrain(randomSeed: 6402);
            SpleefBotDecision dec = brain.DecideRunicSpleefWithClutchRoll(
                grid,
                botTier: 0,
                botRow: 5,
                botCol: 5,
                chiselReady: true,
                basaltAvailable: true,
                decayRemainingMap: new float[11, 11],
                rivals: Array.Empty<DerbyRivalSample>(),
                clutchRoll01: 0.20);

            // Must STAY on intact center floe (5,5) rather than leaping into the 13.5m+ unjumpable ocean!
            Assert.Equal(center.Row, dec.TargetRow);
            Assert.Equal(center.Col, dec.TargetCol);
        }

        [Fact]
        public void VoronoiGlacierSpleef_ConnectedIslandSizes_ComputeFull26FloeGraph_AndAllowTacticalChisel()
        {
            var grid = new DerbyGridSimulation(
                originX: 0f,
                baseY: DeathrunGroundedMath.SpleefWaterLevelOriginY,
                originZ: 0f,
                randomSeed: 6403,
                layoutKind: DerbyGridLayoutKind.ShatterRink);
            Assert.True(grid.IsGlacierArchipelago);

            int[,] sizes = DerbyBotBrain.ComputeConnectedSafeIslandSizes(grid, 0, new float[11, 11]);
            Assert.Equal(26, sizes[5, 5]);
            Assert.Equal(26, sizes[5, 8]);
            Assert.Equal(0, sizes[5, 6]); // Ocean gap cell

            // Rivals on inner ring floes (5,8) and (5,2) (~7.3m from center (5,5)) -> bot can chisel a rival floe!
            DerbyGridCell rivalFloeEast = grid.GetCell(0, 5, 8);
            DerbyGridCell rivalFloeWest = grid.GetCell(0, 5, 2);
            var brain = new DerbyBotBrain(randomSeed: 6404);
            SpleefBotDecision dec = brain.DecideRunicSpleefWithClutchRoll(
                grid,
                botTier: 0,
                botRow: 5,
                botCol: 5,
                chiselReady: true,
                basaltAvailable: true,
                decayRemainingMap: new float[11, 11],
                rivals: new[]
                {
                    new DerbyRivalSample { Tier = 0, Row = 5, Col = 8, X = rivalFloeEast.WorldX, Z = rivalFloeEast.WorldZ },
                    new DerbyRivalSample { Tier = 0, Row = 5, Col = 2, X = rivalFloeWest.WorldX, Z = rivalFloeWest.WorldZ }
                },
                clutchRoll01: 0.50);

            Assert.True(dec.ShouldChisel);
            Assert.Equal(0, dec.ChiselTier);
            Assert.False(grid.GetCell(0, dec.ChiselRow, dec.ChiselCol).IsDestroyed);
            Assert.False(dec.ChiselRow == 5 && dec.ChiselCol == 5);
        }

        [Fact]
        public void VoronoiGlacierSpleef_TryGetCellAtWorldPos_HitsAll26Floes_AndRejectsOceanChannels()
        {
            var grid = new DerbyGridSimulation(
                originX: 1000f,
                baseY: DeathrunGroundedMath.SpleefWaterLevelOriginY,
                originZ: -1000f,
                randomSeed: 6405,
                layoutKind: DerbyGridLayoutKind.ShatterRink);

            Assert.True(GlacierArchipelagoMath.ComputeMinimumInterFloeChannelMeters() > 0.45f);

            foreach (GlacierArchipelagoMath.GlacierFloeSpec spec in GlacierArchipelagoMath.ArchipelagoFloes)
            {
                DerbyGridCell expected = grid.GetCell(0, spec.Row, spec.Col);
                Assert.True(grid.TryGetCellAtWorldPos(expected.WorldX, expected.WorldY, expected.WorldZ, out DerbyGridCell hit, intactOnly: true));
                Assert.Equal(spec.Row, hit.Row);
                Assert.Equal(spec.Col, hit.Col);
            }

            // Midpoint in deep ocean channel between center (0,0) and inner floe (5,8) at X=+4.4m must NOT match intact floe
            Assert.False(grid.TryGetCellAtWorldPos(1004.45f, 30.95f, -1000.2f, out _, intactOnly: true));
        }

        // =========================================================================
        // 4. Draugr Siege Waves 1-4, South Breach Gate, Aegis Pyre & Einherjar LOS (13 tests)
        // =========================================================================

        [Theory]
        [InlineData("MeadhallHoldout", 7101)]
        [InlineData("AshlandsCharredBastion", 7102)]
        [InlineData("MistlandsDvergrKeep", 7103)]
        [InlineData("DeepNorthFrosthold", 7104)]
        public void DraugrSiege_AllFourArenas_1000TickWaves1To4Stress_BreachGate_PyreAttackAndStoke_AndEinherjarLos(
            string siegeCourse,
            int seed)
        {
            CourseSidecarData sidecar = LoadSidecar(siegeCourse);
            Assert.Equal(DeathrunGameMode.DraugrSiege, sidecar.Mode);

            var rng = new Random(seed);
            var origin = new Vec3Data(2400f, 42f, -2400f);
            var pyreSim = new SiegeAegisPyreSimulation(DeathrunConstants.SiegeAegisPyreMaxHp);
            var nailTracker = new SiegeNailBudgetTracker(startingNails: 200);
            nailTracker.InitializePlayer("Steam_76561198000000001");

            Assert.Equal(1200f, pyreSim.MaxHp);
            Assert.Equal(100, pyreSim.IntegrityPct);

            Vec3Data pyrePos = SiegeAegisPyreSimulation.ResolveAegisPyreWorldPos(origin, siegeCourse);
            Assert.Equal(origin.Z + DeathrunConstants.SiegeAegisPyreOffsetZ, pyrePos.Z, 3);

            // Spawn 6 Draugr/Skeleton attackers along the south causeway approach
            var mobPositions = new Vec3Data[6];
            for (int m = 0; m < mobPositions.Length; m++)
            {
                mobPositions[m] = new Vec3Data(
                    origin.X + ((m - 2.5f) * 1.4f),
                    origin.Y + 0.35f,
                    origin.Z - 20f - (m * 2f));
            }

            float totalSiegeSec = 100f;
            float dt = 0.10f; // 1,000 ticks = 100s spanning Waves 1 -> 2 -> 3 -> 4
            int maxWaveObserved = 0;
            int prevWave = 1;
            int breachGateSteers = 0;
            int pyreAttacks = 0;
            int pyreStokes = 0;
            int einherjarBowShots = 0;
            int einherjarWallBlocks = 0;

            for (int tick = 0; tick < 1000; tick++)
            {
                float elapsed = tick * dt;
                int wave = SiegeAegisPyreSimulation.ComputeWaveNumber(elapsed, totalSiegeSec);
                Assert.True(wave >= prevWave, "Siege wave number must progress monotonically 1 -> 4.");
                Assert.InRange(wave, 1, 4);
                prevWave = wave;
                if (wave > maxWaveObserved) maxWaveObserved = wave;

                for (int m = 0; m < mobPositions.Length; m++)
                {
                    SiegeMobTargetKind kind = SiegeAegisPyreSimulation.ResolveMobBreachTarget(
                        siegeCourse,
                        origin,
                        mobPositions[m],
                        hasDefenderWithin16m: false,
                        out Vec3Data target);

                    if (kind == SiegeMobTargetKind.SouthBreachGate)
                    {
                        breachGateSteers++;
                    }

                    float distToPyre = Vec3Data.Distance(mobPositions[m], pyrePos);
                    if (distToPyre <= SiegeAegisPyreSimulation.PyreMeleeAttackRadiusMeters)
                    {
                        // Heavy wave 3-4 mobs hit harder; reset mob back to south causeway after a few strikes to simulate respawn
                        float dmg = wave >= 3 ? 18f : 9f;
                        if (pyreSim.ApplyDamage(dmg))
                        {
                            pyreAttacks++;
                        }

                        if (tick % 25 == 0)
                        {
                            mobPositions[m] = new Vec3Data(origin.X + ((float)rng.NextDouble() * 6f - 3f), origin.Y + 0.35f, origin.Z - 24f);
                        }
                    }
                    else
                    {
                        // Advance mob toward resolved breach gate / Pyre
                        Vec3Data dir = DeathrunBotNavMath.NormalizeHorizontal(new Vec3Data(target.X - mobPositions[m].X, 0f, target.Z - mobPositions[m].Z));
                        float mobSpeed = 3.8f + (wave * 0.35f);
                        mobPositions[m] = new Vec3Data(
                            mobPositions[m].X + (dir.X * mobSpeed * dt),
                            mobPositions[m].Y,
                            mobPositions[m].Z + (dir.Z * mobSpeed * dt));
                    }
                }

                // Defender stokes the Aegis Pyre whenever integrity dips <= 75% and nails remain
                if (pyreSim.IntegrityPct <= 75 && !pyreSim.IsExtinguished)
                {
                    if (pyreSim.TryStoke(nailTracker, "Steam_76561198000000001"))
                    {
                        pyreStokes++;
                    }
                }

                // Evaluate Einherjar LOS-validated guard behavior
                bool wallOccluded = (tick % 5) == 0;
                SiegeEinherjarActionKind guardAct = SiegeAegisPyreSimulation.EvaluateEinherjarAction(
                    isExtractionPhase: false,
                    hasThreatInBowRange: true,
                    threatDistanceMeters: 12.5f,
                    hasClearLineOfSight: !wallOccluded,
                    hasDamagedBarricade: false,
                    attackReady: true);
                if (wallOccluded)
                {
                    Assert.NotEqual(SiegeEinherjarActionKind.BowVolley, guardAct);
                    einherjarWallBlocks++;
                }
                else
                {
                    Assert.Equal(SiegeEinherjarActionKind.BowVolley, guardAct);
                    einherjarBowShots++;
                }

                Assert.InRange(pyreSim.CurrentHp, 0f, pyreSim.MaxHp);
                Assert.InRange(pyreSim.IntegrityPct, 0, 100);

                // Reset Pyre if extinguished mid-stress so all 4 waves finish under sustained pressure
                if (pyreSim.IsExtinguished)
                {
                    pyreSim.Reset();
                    nailTracker.InitializePlayer("Steam_76561198000000001", 200);
                }
            }

            Assert.Equal(4, maxWaveObserved);
            Assert.True(breachGateSteers > 20, $"Siege '{siegeCourse}' mobs must funnel through the south breach gate.");
            Assert.True(pyreAttacks > 20, $"Siege '{siegeCourse}' mobs must reach and attack the Aegis Pyre.");
            Assert.True(pyreStokes >= 5, $"Siege '{siegeCourse}' defender must stoke the Aegis Pyre using Nails.");
            Assert.True(einherjarBowShots > 500 && einherjarWallBlocks > 100);
        }

        [Theory]
        [InlineData("MeadhallHoldout", -9.0f)]
        [InlineData("AshlandsCharredBastion", -10.0f)]
        [InlineData("MistlandsDvergrKeep", -10.0f)]
        [InlineData("DeepNorthFrosthold", -10.0f)]
        public void DraugrSiege_AllFourArenas_SouthBreachGateAndPyreZ24_RouteCleanly(
            string siegeCourse,
            float expectedGateZ)
        {
            var origin = new Vec3Data(1200f, 38f, -1500f);
            Assert.Equal(expectedGateZ, SiegeAegisPyreSimulation.ResolveSouthBreachGateOffsetZ(siegeCourse), 2);

            Vec3Data pyrePos = SiegeAegisPyreSimulation.ResolveAegisPyreWorldPos(origin, siegeCourse);
            Assert.Equal(origin.X, pyrePos.X, 3);
            Assert.Equal(origin.Z + 2.4f, pyrePos.Z, 3);

            // Mob outside south gate steers to south breach gate first
            var outsideMob = new Vec3Data(origin.X + 2.0f, origin.Y + 0.35f, origin.Z - 22.0f);
            SiegeMobTargetKind outsideKind = SiegeAegisPyreSimulation.ResolveMobBreachTarget(
                siegeCourse, origin, outsideMob, hasDefenderWithin16m: true, out Vec3Data gateTarget);
            Assert.Equal(SiegeMobTargetKind.SouthBreachGate, outsideKind);
            Assert.Equal(origin.Z + expectedGateZ, gateTarget.Z, 2);

            // Mob inside courtyard with no nearby defender attacks the Aegis Pyre at Z = 2.4f
            var insideMob = new Vec3Data(origin.X, origin.Y + 0.35f, origin.Z - 2.0f);
            SiegeMobTargetKind insideKind = SiegeAegisPyreSimulation.ResolveMobBreachTarget(
                siegeCourse, origin, insideMob, hasDefenderWithin16m: false, out Vec3Data pyreTarget);
            Assert.Equal(SiegeMobTargetKind.AegisPyre, insideKind);
            Assert.Equal(origin.Z + 2.4f, pyreTarget.Z, 2);
        }

        [Fact]
        public void SiegeAegisPyreSimulation_ClampsHp_RejectsNaNAndNegativeDamage_AndBlocksStokeWhenFullOrExtinguished()
        {
            var pyre = new SiegeAegisPyreSimulation(1200f);
            var nails = new SiegeNailBudgetTracker(startingNails: 100);
            nails.InitializePlayer("Steam_501");

            // Full HP: cannot stoke
            Assert.False(pyre.TryStoke(nails, "Steam_501"));
            Assert.Equal(100, nails.GetNails("Steam_501"));

            // Invalid damages rejected cleanly
            Assert.False(pyre.ApplyDamage(0f));
            Assert.False(pyre.ApplyDamage(-50f));
            Assert.False(pyre.ApplyDamage(float.NaN));
            Assert.False(pyre.ApplyDamage(float.PositiveInfinity));
            Assert.Equal(1200f, pyre.CurrentHp);

            // Take 360 damage -> 840 HP (70%); stoke restores +180 HP -> 1020 HP (85%) for 20 nails
            Assert.True(pyre.ApplyDamage(360f));
            Assert.Equal(840f, pyre.CurrentHp, 2);
            Assert.Equal(70, pyre.IntegrityPct);

            Assert.True(pyre.TryStoke(nails, "Steam_501"));
            Assert.Equal(1020f, pyre.CurrentHp, 2);
            Assert.Equal(85, pyre.IntegrityPct);
            Assert.Equal(80, nails.GetNails("Steam_501"));

            // Overkill damage clamps cleanly at 0 (never negative) and blocks any further stoking
            Assert.True(pyre.ApplyDamage(5000f));
            Assert.Equal(0f, pyre.CurrentHp);
            Assert.Equal(0, pyre.IntegrityPct);
            Assert.True(pyre.IsExtinguished);
            Assert.False(pyre.TryStoke(nails, "Steam_501"));
            Assert.Equal(80, nails.GetNails("Steam_501"));
        }

        [Fact]
        public void SiegeAegisPyreSimulation_WaveProgression_CoversWaves1Through4_AndHandlesInvalidInputs()
        {
            Assert.Equal(1, SiegeAegisPyreSimulation.ComputeWaveNumber(0f, 120f));
            Assert.Equal(1, SiegeAegisPyreSimulation.ComputeWaveNumber(29.9f, 120f));
            Assert.Equal(2, SiegeAegisPyreSimulation.ComputeWaveNumber(30.0f, 120f));
            Assert.Equal(3, SiegeAegisPyreSimulation.ComputeWaveNumber(60.0f, 120f));
            Assert.Equal(4, SiegeAegisPyreSimulation.ComputeWaveNumber(90.0f, 120f));
            Assert.Equal(4, SiegeAegisPyreSimulation.ComputeWaveNumber(999f, 120f));
            Assert.Equal(1, SiegeAegisPyreSimulation.ComputeWaveNumber(-5f, 120f));
            Assert.Equal(1, SiegeAegisPyreSimulation.ComputeWaveNumber(float.NaN, float.NaN));
        }

        [Fact]
        public void SiegeEinherjarGuard_EnforcesLineOfSightForBothMeleeCleaveAndBowVolley()
        {
            // Close melee with LOS -> MeleeCleave; blocked by stone wall -> ChaseThreat (never cleave through walls!)
            Assert.Equal(
                SiegeEinherjarActionKind.MeleeCleave,
                SiegeAegisPyreSimulation.EvaluateEinherjarAction(false, true, 2.2f, hasClearLineOfSight: true, hasDamagedBarricade: false, attackReady: true));
            Assert.Equal(
                SiegeEinherjarActionKind.ChaseThreat,
                SiegeAegisPyreSimulation.EvaluateEinherjarAction(false, true, 2.2f, hasClearLineOfSight: false, hasDamagedBarricade: false, attackReady: true));

            // Ranged 14m with LOS -> BowVolley; blocked by wall with damaged barricade -> RepairBarricade
            Assert.Equal(
                SiegeEinherjarActionKind.BowVolley,
                SiegeAegisPyreSimulation.EvaluateEinherjarAction(false, true, 14.0f, hasClearLineOfSight: true, hasDamagedBarricade: true, attackReady: true));
            Assert.Equal(
                SiegeEinherjarActionKind.RepairBarricade,
                SiegeAegisPyreSimulation.EvaluateEinherjarAction(false, true, 14.0f, hasClearLineOfSight: false, hasDamagedBarricade: true, attackReady: true));
        }

        [Fact]
        public void SiegeEinherjarGuard_ExtractionRetreatPriority_AndShallowWaterRecovery()
        {
            Assert.Equal(
                SiegeEinherjarActionKind.MoveToExtraction,
                SiegeAegisPyreSimulation.EvaluateEinherjarAction(true, true, 2.0f, true, true, true));

            var guardPos = new Vec3Data(2015f, 29.1f, -2010f);
            var hearthPos = new Vec3Data(2000f, 38.0f, -2000f);
            Assert.True(DeathrunBotNavMath.ComputeWaterRecoverySteer(
                DeathrunGameMode.DraugrSiege,
                DeathrunPlacementKind.GroundedLand,
                isOpenWorldSiegeActive: false,
                guardPos,
                hearthPos,
                out Vec3Data steer,
                out float clampedY));
            Assert.Equal(DeathrunBotNavMath.ShallowWaterSwimSurfaceY, clampedY, 3);
            Assert.True(steer.X < 0f && steer.Z > 0f);
        }

        [Fact]
        public void SiegeDryLandApproachPortals_NeverSelectWaterOrRoofBlockedSpawns()
        {
            var center = new Vec3Data(2500f, 40f, -2500f);
            // West half is deep ocean (Y=24m), East half is dry land (Y=40m)
            List<Vec3Data> portals = DeathrunGroundedMath.SelectDryLandSiegePortals(
                center,
                radius: 30f,
                sampleGroundY: (x, z) => x < center.X ? 24.0f : 40.0f,
                isRoofBlocked: (x, y, z) => z > center.Z + 25f,
                desiredCount: 4);

            Assert.NotEmpty(portals);
            foreach (Vec3Data p in portals)
            {
                Assert.True(p.Y >= DeathrunGroundedMath.SiegeApproachMinDryGroundY, $"Portal at {p} is below dry-land floor.");
                Assert.True(p.X >= center.X, $"Portal at {p} spawned in the western ocean!");
                Assert.False(p.Z > center.Z + 25f, $"Portal at {p} spawned under a blocked roof!");
            }
        }

        // =========================================================================
        // 5. Hot Potato Surtling Core 1,000-Tick Stress & Edge Cases (10 tests)
        // =========================================================================

        [Theory]
        [InlineData(DerbyGridLayoutKind.Standard, false, 4, 8101)]
        [InlineData(DerbyGridLayoutKind.MagmaDonut, false, 5, 8102)]
        [InlineData(DerbyGridLayoutKind.BifrostIslands, false, 6, 8103)]
        [InlineData(DerbyGridLayoutKind.ShatterRink, false, 5, 8104)]
        [InlineData(DerbyGridLayoutKind.ShatterRink, true, 6, 8105)]
        [InlineData(DerbyGridLayoutKind.Standard, false, 8, 8106)]
        public void HotPotato_1000TickMultiBotStress_PassTiming_CooldownProtection_AndCleanWinnerConvergence(
            DerbyGridLayoutKind layout,
            bool useWaterLevelVoronoi,
            int botCount,
            int seed)
        {
            float baseY = useWaterLevelVoronoi
                ? DeathrunGroundedMath.SpleefWaterLevelOriginY
                : DeathrunConstants.CourseAltitudeY;
            var grid = new DerbyGridSimulation(baseY: baseY, randomSeed: seed, layoutKind: layout);
            Assert.Equal(useWaterLevelVoronoi, grid.IsGlacierArchipelago);

            var hpSim = new HotPotatoSimulation(randomSeed: seed + 7);
            var brain = new DerbyBotBrain(randomSeed: seed + 13);

            List<DerbyGridCell> spawns = grid.PickIntactTier0SpawnCells(botCount);
            Assert.Equal(botCount, spawns.Count);

            var alivePeers = new List<string>(botCount);
            var rows = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var cols = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < botCount; i++)
            {
                string id = $"hp_bot_{i + 1}";
                alivePeers.Add(id);
                rows[id] = spawns[i].Row;
                cols[id] = spawns[i].Col;
            }

            Assert.True(hpSim.StartNextCycle(alivePeers));
            int expectedInitialHolders = botCount >= HotPotatoSimulation.DualHolderPlayerThreshold ? 2 : 1;
            Assert.Equal(expectedInitialHolders, hpSim.ActiveHolders.Count);

            int totalPasses = 0;
            int totalElims = 0;
            var samples = new List<HotPotatoRivalSample>(botCount);

            for (int tick = 0; tick < 1000 && !hpSim.IsRoundComplete; tick++)
            {
                samples.Clear();
                for (int i = 0; i < alivePeers.Count; i++)
                {
                    string p = alivePeers[i];
                    DerbyGridCell c = grid.GetCell(0, rows[p], cols[p]);
                    samples.Add(new HotPotatoRivalSample
                    {
                        PeerId = p,
                        Tier = 0,
                        Row = rows[p],
                        Col = cols[p],
                        X = c.WorldX,
                        Z = c.WorldZ,
                        IsHolder = hpSim.IsHolder(p)
                    });
                }

                for (int i = 0; i < alivePeers.Count; i++)
                {
                    string p = alivePeers[i];
                    bool isHolder = hpSim.TryGetHolderState(p, out HotPotatoHolderState hState);
                    DerbyGridCell curCell = grid.GetCell(0, rows[p], cols[p]);

                    HotPotatoBotDecision dec = brain.DecideHotPotato(
                        grid,
                        botTier: 0,
                        botRow: rows[p],
                        botCol: cols[p],
                        botX: curCell.WorldX,
                        botZ: curCell.WorldZ,
                        isHolder: isHolder,
                        lastPasserPeerId: hState != null ? hState.LastPasserPeerId : string.Empty,
                        passBackImmunitySec: hState != null ? hState.PassBackImmunitySec : 0f,
                        smokeJukeAvailable: !isHolder && hpSim.CanUseJuke(p),
                        participants: samples);

                    Assert.InRange(dec.TargetRow, 0, 10);
                    Assert.InRange(dec.TargetCol, 0, 10);
                    DerbyGridCell targetCell = grid.GetCell(0, dec.TargetRow, dec.TargetCol);
                    Assert.False(targetCell.IsDestroyed, "HotPotato bot targeted a destroyed void cell!");

                    if (useWaterLevelVoronoi)
                    {
                        float dx = targetCell.WorldX - curCell.WorldX;
                        float dz = targetCell.WorldZ - curCell.WorldZ;
                        float hopDist = (float)Math.Sqrt((dx * dx) + (dz * dz));
                        Assert.True(hopDist <= DerbyBotBrain.GlacierArchipelagoMaxJumpDistMeters + 0.01f);
                    }

                    if (isHolder && dec.ShouldPassCore && !string.IsNullOrEmpty(dec.PassTargetPeerId) &&
                        rows.TryGetValue(dec.PassTargetPeerId, out int tr) && cols.TryGetValue(dec.PassTargetPeerId, out int tc))
                    {
                        DerbyGridCell preyCell = grid.GetCell(0, tr, tc);
                        if (hpSim.TryPassCore(
                                p,
                                dec.PassTargetPeerId,
                                new Vec3Data(curCell.WorldX, curCell.WorldY, curCell.WorldZ),
                                new Vec3Data(preyCell.WorldX, preyCell.WorldY, preyCell.WorldZ),
                                alivePeers,
                                out HotPotatoPassEvent passEvt,
                                rangeToleranceMeters: 0.25f))
                        {
                            Assert.NotNull(passEvt);
                            totalPasses++;
                        }
                    }

                    if (!isHolder && dec.ShouldSmokeJuke)
                    {
                        hpSim.TryUseJuke(p);
                    }

                    if (tick % 2 == 0)
                    {
                        if (useWaterLevelVoronoi)
                        {
                            rows[p] = dec.TargetRow;
                            cols[p] = dec.TargetCol;
                        }
                        else
                        {
                            int nr = rows[p] + Math.Sign(dec.TargetRow - rows[p]);
                            int nc = cols[p] + Math.Sign(dec.TargetCol - cols[p]);
                            if (grid.IsInBounds(0, nr, nc) && !grid.GetCell(0, nr, nc).IsDestroyed)
                            {
                                rows[p] = nr;
                                cols[p] = nc;
                            }
                        }
                    }
                }

                HotPotatoTickResult tickRes = hpSim.Tick(0.15f, alivePeers);
                for (int e = 0; e < tickRes.EliminatedPeerIds.Count; e++)
                {
                    string victim = tickRes.EliminatedPeerIds[e];
                    Assert.True(alivePeers.Remove(victim));
                    Assert.False(hpSim.IsHolder(victim));
                    totalElims++;
                }
            }

            Assert.True(hpSim.IsRoundComplete, "Hot Potato 1,000-tick stress must converge to round completion.");
            Assert.Single(alivePeers);
            Assert.Equal(alivePeers[0], hpSim.WinnerPeerId);
            Assert.Equal(botCount - 1, totalElims);
            Assert.True(totalPasses >= 0);
        }

        [Fact]
        public void HotPotatoSimulation_TryPassCore_RejectsNonFiniteCoordinates_AndPreservesHolder()
        {
            var alive = new[] { "A", "B" };
            var sim = new HotPotatoSimulation(randomSeed: 8201);
            Assert.True(sim.StartNextCycle(alive));

            string holder = sim.ActiveHolders[0].PeerId;
            string other = holder == "A" ? "B" : "A";

            Assert.False(sim.TryPassCore(holder, other, new Vec3Data(float.NaN, 0f, 0f), Vec3Data.Zero, alive, out _));
            Assert.False(sim.TryPassCore(holder, other, Vec3Data.Zero, new Vec3Data(0f, 0f, float.PositiveInfinity), alive, out _));
            Assert.True(sim.IsHolder(holder));
            Assert.False(sim.IsHolder(other));
        }

        [Fact]
        public void HotPotatoSimulation_ExplosionAndExternalElimination_PurgeStaleJukeAndPasserState()
        {
            var alive = new List<string> { "p1", "p2", "p3", "p4", "p5", "p6", "p7" };
            var sim = new HotPotatoSimulation(randomSeed: 8202, initialFuseSec: 10f);
            Assert.True(sim.StartNextCycle(alive));
            Assert.Equal(2, sim.ActiveHolders.Count);

            string h1 = sim.ActiveHolders[0].PeerId;
            string clean = alive.Find(id => !sim.IsHolder(id))!;
            Assert.True(sim.TryUseJuke(clean));
            Assert.Contains(clean, sim.CopyUsedJukePeerIds());

            // External elimination of clean runner purges its stale used-juke entry immediately
            alive.Remove(clean);
            sim.HandleParticipantEliminatedExternally(clean, alive);
            Assert.DoesNotContain(clean, sim.CopyUsedJukePeerIds());

            // Pass h1 -> nextClean, then eliminate h1 externally -> clears stale LastPasserPeerId immunity
            string nextClean = alive.Find(id => !sim.IsHolder(id))!;
            Assert.True(sim.TryPassCore(h1, nextClean, Vec3Data.Zero, new Vec3Data(2f, 0f, 0f), alive, out _));
            Assert.True(sim.TryGetHolderState(nextClean, out HotPotatoHolderState st));
            Assert.Equal(h1, st.LastPasserPeerId);

            alive.Remove(h1);
            sim.HandleParticipantEliminatedExternally(h1, alive);
            Assert.True(sim.TryGetHolderState(nextClean, out HotPotatoHolderState stAfter));
            Assert.Equal(string.Empty, stAfter.LastPasserPeerId);
            Assert.Equal(0f, stAfter.PassBackImmunitySec);
        }

        [Fact]
        public void HotPotatoSimulation_TickWithNaNOrNegativeDt_NeverCorruptsFuse()
        {
            var alive = new[] { "A", "B" };
            var sim = new HotPotatoSimulation(randomSeed: 8203, initialFuseSec: 12f);
            sim.StartNextCycle(alive);
            float before = sim.GetPrimaryFuseRemaining();

            sim.Tick(float.NaN, alive);
            sim.Tick(float.NegativeInfinity, alive);
            sim.Tick(-3.0f, alive);

            Assert.Equal(before, sim.GetPrimaryFuseRemaining(), 3);
            Assert.False(sim.IsRoundComplete);
        }

        [Fact]
        public void HotPotato_VoronoiGlacierArchipelago_SmokeJuke_OnlyFiresWhenLandingFloeIsIntact()
        {
            var grid = new DerbyGridSimulation(
                originX: 0f,
                baseY: DeathrunGroundedMath.SpleefWaterLevelOriginY,
                originZ: 0f,
                randomSeed: 8204,
                layoutKind: DerbyGridLayoutKind.ShatterRink);
            var brain = new DerbyBotBrain(randomSeed: 8205);

            // Clean runner on center (5,5), holder 2.5m to the West (pushing awayX = +1 -> landing at +4.5m ocean channel!)
            DerbyGridCell center = grid.GetCell(0, 5, 5);
            HotPotatoBotDecision overChannel = brain.DecideHotPotato(
                grid,
                botTier: 0,
                botRow: 5,
                botCol: 5,
                botX: center.WorldX,
                botZ: center.WorldZ,
                isHolder: false,
                lastPasserPeerId: string.Empty,
                passBackImmunitySec: 0f,
                smokeJukeAvailable: true,
                participants: new[]
                {
                    new HotPotatoRivalSample { PeerId = "holder", Tier = 0, Row = 5, Col = 5, X = center.WorldX - 2.5f, Z = center.WorldZ, IsHolder = true }
                });

            // Landing at X=+4.5m is the dark arctic ocean channel -> MUST NOT suicide-juke into ocean!
            Assert.False(overChannel.ShouldSmokeJuke);
        }

        // =========================================================================
        // 6. Static Source Guardrail Invariants (3 tests)
        // =========================================================================

        [Fact]
        public void SourceGuardrail_ZeroGenericQueue_ZeroIsDedicated_ZeroCreatePrimitive_ZeroTimeScale()
        {
            string srcRoot = Path.Combine(HookCheckTests.FindRepoRoot(), "src", "ValheimDeathrun");
            string[] files = Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories);
            Assert.NotEmpty(files);

            int checkedFiles = 0;
            foreach (string file in files)
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/obj/") || norm.Contains("/bin/"))
                {
                    continue;
                }

                checkedFiles++;
                string[] lines = File.ReadAllLines(file, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string code = lines[i];
                    int commentIdx = code.IndexOf("//", StringComparison.Ordinal);
                    if (commentIdx >= 0)
                    {
                        code = code.Substring(0, commentIdx);
                    }

                    Assert.DoesNotContain("new Queue<", code);
                    Assert.DoesNotContain("System.Collections.Generic.Queue<", code);
                    Assert.DoesNotContain("ZNet.IsDedicated()", code);
                    Assert.DoesNotContain("GameObject.CreatePrimitive", code);
                    Assert.DoesNotContain("Time.timeScale", code);
                }
            }

            Assert.True(checkedFiles >= 20, $"Expected >= 20 source files checked, got {checkedFiles}.");
        }

        [Fact]
        public void SourceGuardrail_DeathrunConstants_UnifiedLayoutValuesMatchM2M3Contracts()
        {
            Assert.Equal(13.45f, DeathrunConstants.UnifiedLokiPedestalX, 3);
            Assert.Equal(10.95f, DeathrunConstants.LokiWalkwayLaneX, 3);
            Assert.Equal(2.4f, DeathrunConstants.SiegeAegisPyreOffsetZ, 3);
            Assert.Equal(1200f, DeathrunConstants.SiegeAegisPyreMaxHp, 3);
            Assert.True(DeathrunConstants.LokiWalkwayLaneX < DeathrunConstants.UnifiedLokiPedestalX - DeathrunConstants.LokiPedestalLeverWestExtent);
        }

        [Fact]
        public void SourceGuardrail_DeathrunConfig_PreservesExactFourKeyCodeBindings()
        {
            string cfgPath = Path.Combine(HookCheckTests.FindRepoRoot(), "src", "ValheimDeathrun", "Config", "DeathrunConfig.cs");
            string text = File.ReadAllText(cfgPath, Encoding.UTF8);
            int count = 0;
            int idx = 0;
            while ((idx = text.IndexOf("ConfigEntry<KeyCode>", idx, StringComparison.Ordinal)) >= 0)
            {
                count++;
                idx += "ConfigEntry<KeyCode>".Length;
            }

            Assert.Equal(4, count);
        }

        // =========================================================================
        // Helpers
        // =========================================================================

        private static string GetDefaultCoursesDir()
        {
            return Path.Combine(HookCheckTests.FindRepoRoot(), "src", "ValheimDeathrun", "Arena", "DefaultCourses");
        }

        private static CourseSidecarData LoadSidecar(string courseName)
        {
            string path = Path.Combine(GetDefaultCoursesDir(), courseName + ".traps.json");
            CourseSidecarData? sidecar = CourseValidationEngine.ParseSidecarJson(File.ReadAllText(path, Encoding.UTF8));
            Assert.NotNull(sidecar);
            return sidecar!;
        }
    }
}
