#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using Xunit;

namespace ValheimDeathrun.Tests
{
    public class ExpansionsV11Tests
    {
        // ====================================================================
        // 1. DerbyGridSimulation 46-byte Bitmask Round-Trip (All 363 Cells)
        // ====================================================================

        [Fact]
        public void DerbyGridSimulation_46ByteBitmask_RoundTripsAll363Cells()
        {
            var source = new DerbyGridSimulation(randomSeed: 42);
            Assert.Equal(3, source.Tiers);
            Assert.Equal(11, source.Rows);
            Assert.Equal(11, source.Cols);
            Assert.Equal(363, source.AllCells.Count);

            // Destroy a deterministic pattern spanning index 0, byte boundaries, and final index 362 (2,10,10)
            for (int t = 0; t < source.Tiers; t++)
            {
                for (int r = 0; r < source.Rows; r++)
                {
                    for (int c = 0; c < source.Cols; c++)
                    {
                        int idx = ((t * source.Rows) + r) * source.Cols + c;
                        bool destroy = idx == 0 || idx == 362 || (idx % 3 == 0) || (idx % 7 == 0);
                        if (destroy)
                        {
                            DerbyGridCell cell = source.GetCell(t, r, c);
                            cell.IsDestroyed = true;
                            cell.Hp = 0;
                        }
                    }
                }
            }

            byte[] mask = source.ExportIntactBitmask();
            Assert.Equal(DerbyGridSimulation.BitmaskByteLength, mask.Length);
            Assert.Equal(46, mask.Length);

            var target = new DerbyGridSimulation(randomSeed: 99);
            // Pre-destroy a few cells on target that are intact on source to verify restoration too
            target.GetCell(0, 0, 1).IsDestroyed = true;
            target.GetCell(0, 0, 1).Hp = 0;
            target.GetCell(2, 10, 9).IsDestroyed = true;
            target.GetCell(2, 10, 9).Hp = 0;

            target.ApplyIntactBitmask(mask);

            for (int t = 0; t < source.Tiers; t++)
            {
                for (int r = 0; r < source.Rows; r++)
                {
                    for (int c = 0; c < source.Cols; c++)
                    {
                        DerbyGridCell expected = source.GetCell(t, r, c);
                        DerbyGridCell actual = target.GetCell(t, r, c);
                        Assert.Equal(expected.IsDestroyed, actual.IsDestroyed);
                        if (!actual.IsDestroyed)
                        {
                            Assert.True(actual.Hp >= 1);
                        }
                        else
                        {
                            Assert.Equal(0, actual.Hp);
                        }
                    }
                }
            }

            byte[] roundTripped = target.ExportIntactBitmask();
            Assert.Equal(mask, roundTripped);
        }

        // ====================================================================
        // 2. LokiTrapPredictor (Velocity-Leading, Anti-Bait, Cluster Conservation)
        // ====================================================================

        [Fact]
        public void LokiTrapPredictor_VelocityLeading_HitsMovingRunnerAndIgnoresStationaryOutside()
        {
            var predictor = new LokiTrapPredictor(antiBaitHoldChance: 0f, randomSeed: 101);
            var trap = new TrapHazardCandidate
            {
                TrapId = "drawbridge_1",
                CenterX = 0f,
                CenterY = 0f,
                CenterZ = 20f,
                Radius = 4.0f,
                TelegraphSec = 0.8f,
                IsSingleUse = false,
                CanTrigger = true
            };

            // leadSec = 0.30 + 0.80 * 0.85 = 0.98s.
            // Runner at z = 12.5 moving at +7.0 m/s predicts z = 12.5 + 6.86 = 19.36 (inside [16..24]).
            var movingRunner = new RunnerKinematicSample
            {
                Id = "r1",
                PosX = 0f,
                PosY = 0f,
                PosZ = 12.5f,
                VelX = 0f,
                VelY = 0f,
                VelZ = 7.0f,
                PrevSpeed = 7.0f,
                CurrentSpeed = 7.0f,
                IsAlive = true
            };

            var stationaryRunner = new RunnerKinematicSample
            {
                Id = "r2",
                PosX = 0f,
                PosY = 0f,
                PosZ = 12.5f,
                VelX = 0f,
                VelY = 0f,
                VelZ = 0f,
                PrevSpeed = 0f,
                CurrentSpeed = 0f,
                IsAlive = true
            };

            LokiTriggerDecision stationaryDecision = predictor.EvaluateTrap(
                trap,
                new[] { stationaryRunner },
                reactionDelaySec: 0.30f,
                nowSec: 10f);
            Assert.False(stationaryDecision.ShouldTrigger);
            Assert.Equal(0, stationaryDecision.PredictedHits);

            LokiTriggerDecision movingDecision = predictor.EvaluateTrap(
                trap,
                new[] { movingRunner },
                reactionDelaySec: 0.30f,
                nowSec: 10.5f);
            Assert.True(movingDecision.ShouldTrigger);
            Assert.Equal("drawbridge_1", movingDecision.TrapId);
            Assert.Equal(1, movingDecision.PredictedHits);
        }

        [Fact]
        public void LokiTrapPredictor_AntiBaitDecelerationHold_TriggersOnSuddenBrake()
        {
            // Force deterministic anti-bait hold (chance = 1.0)
            var predictor = new LokiTrapPredictor(antiBaitHoldChance: 1.0f, randomSeed: 202);
            var trap = new TrapHazardCandidate
            {
                TrapId = "spring_1",
                CenterX = 0f,
                CenterY = 0f,
                CenterZ = 10f,
                Radius = 4.0f,
                TelegraphSec = 0.5f,
                IsSingleUse = false,
                CanTrigger = true
            };

            // Runner slams brakes near hazard edge (dist = 4.5m in [3.0..8.5], speedDrop = 5.5 >= 3.2, currentSpeed = 1.5 < 4.0)
            var baitingRunner = new RunnerKinematicSample
            {
                Id = "baiter",
                PosX = 0f,
                PosY = 0f,
                PosZ = 5.5f,
                VelX = 0f,
                VelY = 0f,
                VelZ = 1.5f,
                PrevSpeed = 7.0f,
                CurrentSpeed = 1.5f,
                IsAlive = true
            };

            Assert.True(LokiTrapPredictor.IsBaitDecelerating(baitingRunner, trap));

            LokiTriggerDecision held = predictor.EvaluateTrap(trap, new[] { baitingRunner }, reactionDelaySec: 0.25f, nowSec: 20.0f);
            Assert.False(held.ShouldTrigger);
            Assert.True(held.HeldForAntiBait);

            // Still held 0.3s later if runner stays slow
            LokiTriggerDecision stillHeld = predictor.EvaluateTrap(trap, new[] { baitingRunner }, reactionDelaySec: 0.25f, nowSec: 20.3f);
            Assert.False(stillHeld.ShouldTrigger);
            Assert.True(stillHeld.HeldForAntiBait);

            // Re-accelerating (>= 4.0 m/s) straight into hazard breaks the hold and fires immediately
            var committedRunner = new RunnerKinematicSample
            {
                Id = "baiter",
                PosX = 0f,
                PosY = 0f,
                PosZ = 6.5f,
                VelX = 0f,
                VelY = 0f,
                VelZ = 6.5f,
                PrevSpeed = 4.5f,
                CurrentSpeed = 6.5f,
                IsAlive = true
            };
            LokiTriggerDecision fired = predictor.EvaluateTrap(trap, new[] { committedRunner }, reactionDelaySec: 0.25f, nowSec: 20.4f);
            Assert.True(fired.ShouldTrigger);
            Assert.False(fired.HeldForAntiBait);
        }

        [Fact]
        public void LokiTrapPredictor_SingleUseClusterConservation_WaitsWhenThreeOrMoreAlive()
        {
            var predictor = new LokiTrapPredictor(antiBaitHoldChance: 0f, randomSeed: 303);
            var singleUseTrap = new TrapHazardCandidate
            {
                TrapId = "thor_once",
                CenterX = 0f,
                CenterY = 0f,
                CenterZ = 30f,
                Radius = 5.0f,
                TelegraphSec = 0.5f,
                IsSingleUse = true,
                CanTrigger = true
            };

            // 3 alive runners; runner 1 predicted inside hazard (moving slowly inward so not about to exit untouched);
            // runner 2 is 8m behind (within 18m cluster window); runner 3 is further back.
            var runners = new[]
            {
                new RunnerKinematicSample { Id = "r1", PosZ = 26.0f, VelZ = 2.0f, PrevSpeed = 2.0f, CurrentSpeed = 2.0f, IsAlive = true },
                new RunnerKinematicSample { Id = "r2", PosZ = 18.0f, VelZ = 5.0f, PrevSpeed = 5.0f, CurrentSpeed = 5.0f, IsAlive = true },
                new RunnerKinematicSample { Id = "r3", PosZ = 5.0f, VelZ = 5.0f, PrevSpeed = 5.0f, CurrentSpeed = 5.0f, IsAlive = true }
            };

            LokiTriggerDecision waitStart = predictor.EvaluateTrap(singleUseTrap, runners, reactionDelaySec: 0.20f, nowSec: 100.0f);
            Assert.False(waitStart.ShouldTrigger);
            Assert.True(waitStart.HeldForCluster);
            Assert.Equal(1, waitStart.PredictedHits);

            // Still waiting at +1.0s (< 1.8s max wait)
            LokiTriggerDecision waitMid = predictor.EvaluateTrap(singleUseTrap, runners, reactionDelaySec: 0.20f, nowSec: 101.0f);
            Assert.False(waitMid.ShouldTrigger);
            Assert.True(waitMid.HeldForCluster);

            // Fires once max cluster wait (1.8s) elapses
            LokiTriggerDecision waitTimeout = predictor.EvaluateTrap(singleUseTrap, runners, reactionDelaySec: 0.20f, nowSec: 101.85f);
            Assert.True(waitTimeout.ShouldTrigger);
            Assert.False(waitTimeout.HeldForCluster);
        }

        // ====================================================================
        // 3. DerbyBotBrain (Heatmap, Powerups, Safe Bomb Escape, 65% Basalt Clutch)
        // ====================================================================

        [Fact]
        public void DerbyBotBrain_DangerHeatmap_AvoidsBombCrossLanesAndShatteredTiles()
        {
            var grid = new DerbyGridSimulation(randomSeed: 11);
            grid.GetCell(0, 5, 6).IsDestroyed = true;
            grid.GetCell(0, 5, 6).Hp = 0;

            var bombs = new[]
            {
                new DerbyActiveBombSample { Tier = 0, Row = 5, Col = 5, BlastRange = 3, FuseRemainingSec = 1.0f }
            };

            float[,] map = DerbyBotBrain.BuildDangerHeatmap(grid, 0, bombs);
            Assert.True(map[5, 6] >= DerbyBotBrain.VoidDangerPenalty);
            Assert.True(map[5, 5] >= 99.9f);
            Assert.True(map[5, 3] >= 99.9f);
            Assert.True(map[3, 5] >= 99.9f);
            Assert.Equal(0f, map[4, 4]);

            var brain = new DerbyBotBrain(randomSeed: 12);
            DerbyBotDecision decision = brain.DecideWithClutchRoll(
                grid,
                botTier: 0,
                botRow: 5,
                botCol: 5,
                botX: 0f,
                botZ: 0f,
                botBlastRange: 2,
                canDropBomb: false,
                basaltAvailable: false,
                activeBombs: bombs,
                powerups: Array.Empty<DerbyPowerupSample>(),
                rivals: Array.Empty<DerbyRivalSample>(),
                clutchRoll01: 0.99);

            // Must move off bomb cross-lane and off shattered tile (5,6)
            Assert.True(map[decision.TargetRow, decision.TargetCol] < 1.0f);
            Assert.False(grid.GetCell(0, decision.TargetRow, decision.TargetCol).IsDestroyed);
        }

        [Fact]
        public void DerbyBotBrain_PrefersSafePowerupTile()
        {
            var grid = new DerbyGridSimulation(randomSeed: 22);
            var brain = new DerbyBotBrain(randomSeed: 23);

            var powerups = new[]
            {
                new DerbyPowerupSample { Tier = 0, Row = 5, Col = 7, Type = DerbyPowerupType.ExtraBomb }
            };

            DerbyBotDecision decision = brain.DecideWithClutchRoll(
                grid,
                botTier: 0,
                botRow: 5,
                botCol: 5,
                botX: 0f,
                botZ: 0f,
                botBlastRange: 2,
                canDropBomb: false,
                basaltAvailable: false,
                activeBombs: Array.Empty<DerbyActiveBombSample>(),
                powerups: powerups,
                rivals: Array.Empty<DerbyRivalSample>(),
                clutchRoll01: 0.99);

            Assert.Equal(5, decision.TargetRow);
            Assert.Equal(7, decision.TargetCol);
        }

        [Fact]
        public void DerbyBotBrain_RefusesBombWithZeroSafeEscape_AllowsWhenEscapeExists()
        {
            var trappedGrid = new DerbyGridSimulation(randomSeed: 33);
            // Leave only a narrow 1-wide corridor of 3 tiles: (5,4), (5,5), (5,6) — all inside a range-2 cross-blast!
            for (int r = 0; r < trappedGrid.Rows; r++)
            {
                for (int c = 0; c < trappedGrid.Cols; c++)
                {
                    bool keep = r == 5 && (c == 4 || c == 5 || c == 6);
                    if (!keep)
                    {
                        DerbyGridCell cell = trappedGrid.GetCell(0, r, c);
                        cell.IsDestroyed = true;
                        cell.Hp = 0;
                    }
                }
            }

            var brain = new DerbyBotBrain(randomSeed: 34);
            var rivalNearby = new[]
            {
                new DerbyRivalSample { Tier = 0, Row = 5, Col = 6, X = 3f, Z = 0f }
            };

            float[,] dangerTrapped = DerbyBotBrain.BuildDangerHeatmap(trappedGrid, 0, Array.Empty<DerbyActiveBombSample>());
            Assert.False(DerbyBotBrain.HasSafeEscapeAfterProspectiveBomb(trappedGrid, 0, 5, 5, 2, dangerTrapped));

            DerbyBotDecision trappedDecision = brain.DecideWithClutchRoll(
                trappedGrid,
                botTier: 0,
                botRow: 5,
                botCol: 5,
                botX: 0f,
                botZ: 0f,
                botBlastRange: 2,
                canDropBomb: true,
                basaltAvailable: false,
                activeBombs: Array.Empty<DerbyActiveBombSample>(),
                powerups: Array.Empty<DerbyPowerupSample>(),
                rivals: rivalNearby,
                clutchRoll01: 0.99);
            Assert.False(trappedDecision.ShouldPlaceBomb);

            // On a full intact grid, diagonal escape tiles exist within 2 steps -> bomb placement allowed
            var openGrid = new DerbyGridSimulation(randomSeed: 35);
            DerbyBotDecision openDecision = brain.DecideWithClutchRoll(
                openGrid,
                botTier: 0,
                botRow: 5,
                botCol: 5,
                botX: 0f,
                botZ: 0f,
                botBlastRange: 2,
                canDropBomb: true,
                basaltAvailable: false,
                activeBombs: Array.Empty<DerbyActiveBombSample>(),
                powerups: Array.Empty<DerbyPowerupSample>(),
                rivals: rivalNearby,
                clutchRoll01: 0.99);
            Assert.True(openDecision.ShouldPlaceBomb);
        }

        [Fact]
        public void DerbyBotBrain_Evaluates65PercentClutchTier2BasaltSaveOverVoid()
        {
            Assert.True(DerbyBotBrain.EvaluateClutchBasaltSave(isCurrentTileIntact: false, botTier: 2, basaltAvailable: true, randomRoll01: 0.64));
            Assert.False(DerbyBotBrain.EvaluateClutchBasaltSave(isCurrentTileIntact: false, botTier: 2, basaltAvailable: true, randomRoll01: 0.66));
            Assert.False(DerbyBotBrain.EvaluateClutchBasaltSave(isCurrentTileIntact: false, botTier: 1, basaltAvailable: true, randomRoll01: 0.10));
            Assert.False(DerbyBotBrain.EvaluateClutchBasaltSave(isCurrentTileIntact: true, botTier: 2, basaltAvailable: true, randomRoll01: 0.10));
            Assert.False(DerbyBotBrain.EvaluateClutchBasaltSave(isCurrentTileIntact: false, botTier: 2, basaltAvailable: false, randomRoll01: 0.10));

            var grid = new DerbyGridSimulation(randomSeed: 44);
            grid.GetCell(2, 5, 5).IsDestroyed = true;
            grid.GetCell(2, 5, 5).Hp = 0;

            var brain = new DerbyBotBrain(randomSeed: 45);
            DerbyBotDecision saveDecision = brain.DecideWithClutchRoll(
                grid,
                botTier: 2,
                botRow: 5,
                botCol: 5,
                botX: 0f,
                botZ: 0f,
                botBlastRange: 2,
                canDropBomb: false,
                basaltAvailable: true,
                activeBombs: Array.Empty<DerbyActiveBombSample>(),
                powerups: Array.Empty<DerbyPowerupSample>(),
                rivals: Array.Empty<DerbyRivalSample>(),
                clutchRoll01: 0.50);
            Assert.True(saveDecision.ShouldClutchBasaltSave);

            DerbyBotDecision missDecision = brain.DecideWithClutchRoll(
                grid,
                botTier: 2,
                botRow: 5,
                botCol: 5,
                botX: 0f,
                botZ: 0f,
                botBlastRange: 2,
                canDropBomb: false,
                basaltAvailable: true,
                activeBombs: Array.Empty<DerbyActiveBombSample>(),
                powerups: Array.Empty<DerbyPowerupSample>(),
                rivals: Array.Empty<DerbyRivalSample>(),
                clutchRoll01: 0.80);
            Assert.False(missDecision.ShouldClutchBasaltSave);
        }

        // ====================================================================
        // 4. CourseSignTagParser (Grammar, Pairing, Errors, Recognition)
        // ====================================================================

        [Fact]
        public void CourseSignTagParser_RecognizesMarkerSignsAndRejectsDecorativeText()
        {
            Assert.True(CourseSignTagParser.IsRecognizedMarkerSignText("#runner"));
            Assert.True(CourseSignTagParser.IsRecognizedMarkerSignText("#loki"));
            Assert.True(CourseSignTagParser.IsRecognizedMarkerSignText("#portal"));
            Assert.True(CourseSignTagParser.IsRecognizedMarkerSignText("#extract"));
            Assert.True(CourseSignTagParser.IsRecognizedMarkerSignText("#spectator"));
            Assert.True(CourseSignTagParser.IsRecognizedMarkerSignText("#siegespawn"));
            Assert.True(CourseSignTagParser.IsRecognizedMarkerSignText("#lever:t1:DrawbridgeDrop"));
            Assert.True(CourseSignTagParser.IsRecognizedMarkerSignText("#trap:t1:5.5"));
            Assert.True(CourseSignTagParser.IsRecognizedMarkerSignText("#grapple"));
            Assert.True(CourseSignTagParser.IsRecognizedMarkerSignText("#grapple:chasm_1"));
            Assert.True(CourseSignTagParser.IsRecognizedMarkerSignText("#cp:1"));
            Assert.True(CourseSignTagParser.IsRecognizedMarkerSignText("#wp:0"));
            Assert.True(CourseSignTagParser.IsRecognizedMarkerSignText("#ice:4.5:12.0"));

            Assert.False(CourseSignTagParser.IsRecognizedMarkerSignText("Welcome to Valhalla!"));
            Assert.False(CourseSignTagParser.IsRecognizedMarkerSignText(""));
            Assert.False(CourseSignTagParser.IsRecognizedMarkerSignText("#unknown"));
            Assert.False(CourseSignTagParser.IsRecognizedMarkerSignText("#lever"));
            Assert.False(CourseSignTagParser.IsRecognizedMarkerSignText("#runner:extra"));
        }

        [Fact]
        public void CourseSignTagParser_ParsesAllGauntletAndSiegeTagsCleanly()
        {
            var gauntletSigns = new[]
            {
                new CapturedSignTagInput { Text = "#runner", RelX = 0f, RelY = 1f, RelZ = 0f },
                new CapturedSignTagInput { Text = "#loki", RelX = 8f, RelY = 6f, RelZ = 2f },
                new CapturedSignTagInput { Text = "#portal", RelX = 0f, RelY = 1f, RelZ = 80f },
                new CapturedSignTagInput { Text = "#extract", RelX = 0f, RelY = 2f, RelZ = 75f },
                new CapturedSignTagInput { Text = "#spectator", RelX = 0f, RelY = 18f, RelZ = 40f },
                new CapturedSignTagInput { Text = "#lever:t1:RollingCrushers:snow:once", RelX = 8f, RelY = 6f, RelZ = 20f },
                new CapturedSignTagInput { Text = "#trap:t1:6.0", RelX = 0f, RelY = 1f, RelZ = 20f },
                new CapturedSignTagInput { Text = "#grapple:gap1", RelX = 0f, RelY = 10f, RelZ = 45f },
                new CapturedSignTagInput { Text = "#cp:1", RelX = 0f, RelY = 1f, RelZ = 50f },
                new CapturedSignTagInput { Text = "#cp:0", RelX = 0f, RelY = 1f, RelZ = 25f },
                new CapturedSignTagInput { Text = "#wp:1", RelX = 0f, RelY = 1f, RelZ = 40f },
                new CapturedSignTagInput { Text = "#wp:0", RelX = 0f, RelY = 1f, RelZ = 15f },
                new CapturedSignTagInput { Text = "#siegespawn", RelX = 12f, RelY = 1f, RelZ = 12f },
                new CapturedSignTagInput { Text = "#ice:5.0:10.0", RelX = 0f, RelY = 1f, RelZ = 60f },
                new CapturedSignTagInput { Text = "Decorative Meadhall Sign", RelX = 2f, RelY = 2f, RelZ = 2f }
            };

            bool ok = CourseSignTagParser.ParseSignTags(
                "CustomBifrost",
                DeathrunGameMode.LokisGauntlet,
                gauntletSigns,
                out CourseSidecarData sidecar,
                out List<string> errors);

            Assert.True(ok, string.Join("; ", errors));
            Assert.Empty(errors);
            Assert.Equal("CustomBifrost", sidecar.CourseName);
            Assert.Equal(DeathrunGameMode.LokisGauntlet, sidecar.Mode);
            Assert.Equal(new Vec3Data(0f, 1f, 0f), sidecar.RunnerSpawn);
            Assert.Equal(new Vec3Data(8f, 6f, 2f), sidecar.LokiSpawn);
            Assert.Equal(new Vec3Data(0f, 1f, 80f), sidecar.PortalOffset);
            Assert.Equal(new Vec3Data(0f, 2f, 75f), sidecar.ExtractionOffset);
            Assert.Equal(new Vec3Data(0f, 18f, 40f), sidecar.SpectatorOffset);
            Assert.Single(sidecar.Traps);
            Assert.Equal("t1", sidecar.Traps[0].TrapId);
            Assert.Equal(TrapArchetype.RollingCrushers, sidecar.Traps[0].Archetype);
            Assert.True(sidecar.Traps[0].UseSnowRoller);
            Assert.True(sidecar.Traps[0].SingleUsePerRound);
            Assert.Equal(6.0f, sidecar.Traps[0].TriggerRadius);
            Assert.Single(sidecar.GrappleAnchors);
            Assert.Equal("gap1", sidecar.GrappleAnchors[0].AnchorId);
            Assert.Equal(2, sidecar.Checkpoints.Count);
            Assert.Equal(0, sidecar.Checkpoints[0].CheckpointIndex);
            Assert.Equal(1, sidecar.Checkpoints[1].CheckpointIndex);
            Assert.Equal(2, sidecar.Waypoints.Count);
            Assert.Equal(15f, sidecar.Waypoints[0].Z);
            Assert.Equal(40f, sidecar.Waypoints[1].Z);
            Assert.Single(sidecar.SiegeSpawnPoints);
            Assert.Single(sidecar.IceZones);
            Assert.Equal(5.0f, sidecar.IceZones[0].HalfExtents.X);
            Assert.Equal(10.0f, sidecar.IceZones[0].HalfExtents.Z);

            // Round-trip through JSON serializer + CourseValidationEngine parser
            string json = CourseSignTagParser.SerializeSidecarJson(sidecar);
            CourseSidecarData reparsed = CourseValidationEngine.ParseSidecarJson(json);
            Assert.Equal("CustomBifrost", reparsed.CourseName);
            Assert.Single(reparsed.Traps);
            Assert.Equal(2, reparsed.Checkpoints.Count);
        }

        [Fact]
        public void CourseSignTagParser_FlagsUnpairedLeversTrapsAndDuplicateCheckpoints()
        {
            var brokenSigns = new[]
            {
                new CapturedSignTagInput { Text = "#runner", RelX = 0f, RelY = 1f, RelZ = 0f },
                new CapturedSignTagInput { Text = "#loki", RelX = 8f, RelY = 6f, RelZ = 2f },
                new CapturedSignTagInput { Text = "#portal", RelX = 0f, RelY = 1f, RelZ = 50f },
                new CapturedSignTagInput { Text = "#lever:missing_trap:DrawbridgeDrop", RelX = 8f, RelY = 6f, RelZ = 15f },
                new CapturedSignTagInput { Text = "#trap:orphan_trap", RelX = 0f, RelY = 1f, RelZ = 25f },
                new CapturedSignTagInput { Text = "#cp:0", RelX = 0f, RelY = 1f, RelZ = 10f },
                new CapturedSignTagInput { Text = "#cp:0", RelX = 0f, RelY = 1f, RelZ = 20f }
            };

            bool ok = CourseSignTagParser.ParseSignTags(
                "BrokenCourse",
                DeathrunGameMode.LokisGauntlet,
                brokenSigns,
                out _,
                out List<string> errors);

            Assert.False(ok);
            Assert.Contains(errors, e => e.Contains("Unpaired #lever:missing_trap", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(errors, e => e.Contains("Unpaired #trap:orphan_trap", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(errors, e => e.Contains("Duplicate checkpoint index '#cp:0'", StringComparison.OrdinalIgnoreCase));
        }

        // ====================================================================
        // 5. DeathrunGhostData (JSON Round-Trip, Interpolation, Splits, 3000-Cap)
        // ====================================================================

        [Fact]
        public void DeathrunGhostData_JsonRoundTrip_Interpolation_Splits_And3000SampleCap()
        {
            var rec = new DeathrunGhostRecording
            {
                SchemaVersion = 1,
                CourseName = "BifrostRun",
                RunnerName = "Bjorn",
                TotalTimeSec = 42.35f,
                SampleRateHz = 10,
                CheckpointSplitSec = new List<float> { 12.50f, 27.10f }
            };
            Assert.True(rec.TryAddSample(new GhostSample(0.0f, 0f, 0f, 0f, 350f)));
            Assert.True(rec.TryAddSample(new GhostSample(1.0f, 10f, 2f, 20f, 10f)));

            string json = DeathrunGhostData.SerializeJson(rec);
            Assert.True(DeathrunGhostData.TryDeserializeJson(json, out DeathrunGhostRecording parsed));
            Assert.Equal("BifrostRun", parsed.CourseName);
            Assert.Equal("Bjorn", parsed.RunnerName);
            Assert.Equal(42.35f, parsed.TotalTimeSec, 2);
            Assert.Equal(2, parsed.CheckpointSplitSec.Count);
            Assert.Equal(2, parsed.Samples.Count);

            // Linear midpoint interpolation (including shortest-angle wraparound 350 -> 10 => 0/360)
            Assert.True(DeathrunGhostData.SampleAtTime(parsed, 0.5f, out GhostSample mid));
            Assert.Equal(5f, mid.X, 3);
            Assert.Equal(1f, mid.Y, 3);
            Assert.Equal(10f, mid.Z, 3);
            float normalizedYaw = ((mid.YawDeg % 360f) + 360f) % 360f;
            Assert.True(normalizedYaw < 0.01f || Math.Abs(normalizedYaw - 360f) < 0.01f);

            // Checkpoint delta ahead & behind formatting
            Assert.True(DeathrunGhostData.ComputeCheckpointDelta(parsed, 0, 11.75f, out float aheadDelta));
            Assert.Equal(-0.75f, aheadDelta, 2);
            Assert.Equal("CP1 -0.75s [AHEAD]", DeathrunGhostData.FormatCheckpointDeltaBadge(0, aheadDelta));

            Assert.True(DeathrunGhostData.ComputeCheckpointDelta(parsed, 1, 28.50f, out float behindDelta));
            Assert.Equal(1.40f, behindDelta, 2);
            Assert.Equal("CP2 +1.40s [BEHIND]", DeathrunGhostData.FormatCheckpointDeltaBadge(1, behindDelta));

            // 3000-sample cap enforcement
            var capped = new DeathrunGhostRecording
            {
                CourseName = "LongCourse",
                RunnerName = "CapTester",
                TotalTimeSec = 310f
            };
            for (int i = 0; i < DeathrunGhostRecording.MaxSampleCount; i++)
            {
                Assert.True(capped.TryAddSample(new GhostSample(i * 0.1f, i, 0f, 0f, 0f)));
            }

            Assert.Equal(3000, capped.Samples.Count);
            Assert.False(capped.TryAddSample(new GhostSample(300.1f, 3001f, 0f, 0f, 0f)));
            Assert.Equal(3000, capped.Samples.Count);
        }

        // ====================================================================
        // 6. DeathrunBalanceConfig v2 (SchemaVersion == 2, 16 New Fields, v1 Migration)
        // ====================================================================

        [Fact]
        public void DeathrunBalanceConfig_V2Schema_RoundTripsAll16NewFieldsAndMigratesV1()
        {
            var defaults = new DeathrunBalanceData();
            Assert.Equal(2, defaults.SchemaVersion);

            var custom = new DeathrunBalanceData
            {
                SchemaVersion = 2,
                EnableDynamicMusicAndIndoorAudio = false,
                EnableTacticalMinimapRadar = false,
                EnableSlowMoKillcam = false,
                EnablePbGhostWisp = false,
                EnableAsksvinLavaRodeoMutator = true,
                EnableAsksvinSkyJoustFinale = false,
                AsksvinChargeKnockbackMultiplier = 4.2f,
                EnableSiegeShieldGeneratorDome = false,
                SiegeShieldRefuelNailCost = 40,
                SiegeShieldRefuelAmount = 5.5f,
                EnableSiegeWave4ForsakenHerald = false,
                SiegeWave4HeraldPrefab = "Abomination",
                EnableValkyrieExtractionAndRavenCast = false,
                EnableMistlandsDemisterGauntlet = true,
                DemisterLeaderRadiusMeters = 18.5f,
                SiegeEinherjarCount = 2
            };

            string json = DeathrunBalanceConfig.SerializeToJson(custom);
            Assert.True(DeathrunBalanceConfig.TryDeserializeFromJson(json, out DeathrunBalanceData roundTripped, out string err), err);

            Assert.Equal(2, roundTripped.SchemaVersion);
            Assert.False(roundTripped.EnableDynamicMusicAndIndoorAudio);
            Assert.False(roundTripped.EnableTacticalMinimapRadar);
            Assert.False(roundTripped.EnableSlowMoKillcam);
            Assert.False(roundTripped.EnablePbGhostWisp);
            Assert.True(roundTripped.EnableAsksvinLavaRodeoMutator);
            Assert.False(roundTripped.EnableAsksvinSkyJoustFinale);
            Assert.Equal(4.2f, roundTripped.AsksvinChargeKnockbackMultiplier, 3);
            Assert.False(roundTripped.EnableSiegeShieldGeneratorDome);
            Assert.Equal(40, roundTripped.SiegeShieldRefuelNailCost);
            Assert.Equal(5.5f, roundTripped.SiegeShieldRefuelAmount, 3);
            Assert.False(roundTripped.EnableSiegeWave4ForsakenHerald);
            Assert.Equal("Abomination", roundTripped.SiegeWave4HeraldPrefab);
            Assert.False(roundTripped.EnableValkyrieExtractionAndRavenCast);
            Assert.True(roundTripped.EnableMistlandsDemisterGauntlet);
            Assert.Equal(18.5f, roundTripped.DemisterLeaderRadiusMeters, 3);
            Assert.Equal(2, roundTripped.SiegeEinherjarCount);

            // Legacy v1 JSON migrates cleanly with v1 settings preserved and v2 defaults populated
            const string legacyV1Json = "{\n  \"SchemaVersion\": 1,\n  \"CheckpointLives\": 2,\n  \"GauntletDurationSec\": 180\n}";
            Assert.True(DeathrunBalanceConfig.TryDeserializeFromJson(legacyV1Json, out DeathrunBalanceData migrated, out string migErr), migErr);
            Assert.Equal(2, migrated.CheckpointLives);
            Assert.Equal(180f, migrated.GauntletDurationSec, 3);
            Assert.True(migrated.EnableDynamicMusicAndIndoorAudio);
            Assert.True(migrated.EnableTacticalMinimapRadar);
            Assert.True(migrated.EnableSlowMoKillcam);
            Assert.True(migrated.EnablePbGhostWisp);
            Assert.False(migrated.EnableAsksvinLavaRodeoMutator);
            Assert.True(migrated.EnableAsksvinSkyJoustFinale);
            Assert.Equal(2.8f, migrated.AsksvinChargeKnockbackMultiplier, 3);
            Assert.True(migrated.EnableSiegeShieldGeneratorDome);
            Assert.Equal(25, migrated.SiegeShieldRefuelNailCost);
            Assert.Equal(3.0f, migrated.SiegeShieldRefuelAmount, 3);
            Assert.True(migrated.EnableSiegeWave4ForsakenHerald);
            Assert.Equal("Eikthyr", migrated.SiegeWave4HeraldPrefab);
            Assert.True(migrated.EnableValkyrieExtractionAndRavenCast);
            Assert.False(migrated.EnableMistlandsDemisterGauntlet);
            Assert.Equal(12f, migrated.DemisterLeaderRadiusMeters, 3);
            Assert.Equal(1, migrated.SiegeEinherjarCount);
        }

        // ====================================================================
        // 7. PartyHubBridge (Register, Publish OnRoundCompleted, Steam_<id64>, Unregister)
        // ====================================================================

        [Fact]
        public void PartyHubBridge_RegistersPublishesNormalizesAndUnregistersCleanly()
        {
            object? prevProviders = AppDomain.CurrentDomain.GetData(PartyHubBridge.ProvidersKey);
            object? prevListeners = AppDomain.CurrentDomain.GetData(PartyHubBridge.RoundCompletedKey);

            try
            {
                AppDomain.CurrentDomain.SetData(PartyHubBridge.ProvidersKey, null);
                var received = new List<IDictionary<string, object>>();
                var listeners = new List<Action<IDictionary<string, object>>>
                {
                    _ => throw new InvalidOperationException("Simulated faulty listener"),
                    payload => received.Add(payload)
                };
                AppDomain.CurrentDomain.SetData(PartyHubBridge.RoundCompletedKey, listeners);

                PartyHubBridge.Register(
                    displayName: "Valheim Deathrun",
                    version: DeathrunConstants.PluginVersion,
                    menuKey: "F8",
                    subModes: new[] { "LokisGauntlet", "DraugrSiege", "KnockbackDerby" },
                    getArenas: () => new[] { "BifrostRun", "MeadhallHoldout" },
                    startLegServer: _ => true,
                    stopLegServer: _ => { },
                    isActive: () => false);

                var providers = AppDomain.CurrentDomain.GetData(PartyHubBridge.ProvidersKey)
                    as ConcurrentDictionary<string, IDictionary<string, object>>;
                Assert.NotNull(providers);
                Assert.True(providers!.TryGetValue("Deathrun", out IDictionary<string, object>? reg));
                Assert.Equal("Deathrun", reg!["ModId"]);
                Assert.Equal("1.2.0", reg["Version"]);
                Assert.Equal("F8", reg["MenuKey"]);

                // Normalize Steam_<id64>
                Assert.Equal("Steam_76561198012345678", PartyHubBridge.NormalizeSteamId("76561198012345678"));
                Assert.Equal("Steam_76561198012345678", PartyHubBridge.NormalizeSteamId("steam_76561198012345678"));
                Assert.Equal("Steam_76561198012345678", PartyHubBridge.FormatSteamId(76561198012345678UL));

                IDictionary<string, object> playerEntry = PartyHubBridge.BuildPlayerEntry(
                    "76561198012345678",
                    "Eirik",
                    wonRound: true,
                    placement: 1,
                    rawScore: 34.12f,
                    isMvp: true,
                    mvpTitle: "Speed Demon");
                Assert.Equal("Steam_76561198012345678", playerEntry["SteamId"]);

                IDictionary<string, object> summary = PartyHubBridge.BuildRoundCompletedPayload(
                    "LokisGauntlet",
                    "BifrostRun",
                    roundIndex: 1,
                    targetRounds: 3,
                    isLegComplete: false,
                    players: new[] { playerEntry });

                PartyHubBridge.PublishRoundCompleted(summary);
                Assert.Single(received);
                Assert.Equal("Deathrun", received[0]["ModId"]);
                Assert.Equal("BifrostRun", received[0]["Arena"]);

                PartyHubBridge.Unregister();
                Assert.False(providers.ContainsKey("Deathrun"));
            }
            finally
            {
                AppDomain.CurrentDomain.SetData(PartyHubBridge.ProvidersKey, prevProviders);
                AppDomain.CurrentDomain.SetData(PartyHubBridge.RoundCompletedKey, prevListeners);
            }
        }

        // ====================================================================
        // 8. Mono.Cecil 0.11.6 Static Invariants on Compiled ValheimDeathrun.dll
        // ====================================================================

        [Fact]
        public void CompiledModAssembly_EnforcesV110StaticInvariantsViaMonoCecil()
        {
            Assert.Equal("1.2.0", DeathrunConstants.PluginVersion);

            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            var queueViolations = new List<string>();
            var isDedicatedViolations = new List<string>();
            var timeScaleViolations = new List<string>();
            var hoverableErrors = new List<string>();
            int hoverableTypeCount = 0;

            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                // 8a. Queue<T> field/property check
                foreach (FieldDefinition field in type.Fields)
                {
                    if (IsGenericQueueRef(field.FieldType))
                    {
                        queueViolations.Add($"{type.FullName}.{field.Name} (Field): {field.FieldType.FullName}");
                    }
                }

                foreach (PropertyDefinition prop in type.Properties)
                {
                    if (IsGenericQueueRef(prop.PropertyType))
                    {
                        queueViolations.Add($"{type.FullName}.{prop.Name} (Property): {prop.PropertyType.FullName}");
                    }
                }

                // 8b. Hoverable 3-method check with safe BaseType walking (module-scoped)
                if (ImplementsHoverableInSameModule(type))
                {
                    hoverableTypeCount++;
                    MethodDefinition? hoverText = FindMethodInSameModuleHierarchy(type, "GetHoverText", 0);
                    MethodDefinition? hoverName = FindMethodInSameModuleHierarchy(type, "GetHoverName", 0);
                    MethodDefinition? hoverOffset = FindMethodInSameModuleHierarchy(type, "GetHoverOffset", 0);

                    if (hoverText == null || hoverText.ReturnType.FullName != "System.String")
                    {
                        hoverableErrors.Add($"{type.FullName}: missing GetHoverText() -> System.String");
                    }

                    if (hoverName == null || hoverName.ReturnType.FullName != "System.String")
                    {
                        hoverableErrors.Add($"{type.FullName}: missing GetHoverName() -> System.String");
                    }

                    if (hoverOffset == null || hoverOffset.ReturnType.FullName != "System.Single")
                    {
                        hoverableErrors.Add($"{type.FullName}: missing GetHoverOffset() -> System.Single");
                    }
                }

                // 8c. Method signatures & CIL scan
                foreach (MethodDefinition method in type.Methods)
                {
                    string ctx = $"{type.FullName}.{method.Name}";
                    if (IsGenericQueueRef(method.ReturnType))
                    {
                        queueViolations.Add($"{ctx} (ReturnType): {method.ReturnType.FullName}");
                    }

                    foreach (ParameterDefinition p in method.Parameters)
                    {
                        if (IsGenericQueueRef(p.ParameterType))
                        {
                            queueViolations.Add($"{ctx} (Param {p.Name}): {p.ParameterType.FullName}");
                        }
                    }

                    if (!method.HasBody)
                    {
                        continue;
                    }

                    foreach (VariableDefinition v in method.Body.Variables)
                    {
                        if (IsGenericQueueRef(v.VariableType))
                        {
                            queueViolations.Add($"{ctx} (Local {v.Index}): {v.VariableType.FullName}");
                        }
                    }

                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        if (instr.Operand is TypeReference tr && IsGenericQueueRef(tr))
                        {
                            queueViolations.Add($"{ctx} IL_{instr.Offset:X4} (TypeRef): {tr.FullName}");
                        }
                        else if (instr.Operand is FieldReference fr &&
                                 (IsGenericQueueRef(fr.DeclaringType) || IsGenericQueueRef(fr.FieldType)))
                        {
                            queueViolations.Add($"{ctx} IL_{instr.Offset:X4} (FieldRef): {fr.FullName}");
                        }
                        else if (instr.Operand is MethodReference mr)
                        {
                            if (IsGenericQueueRef(mr.DeclaringType) ||
                                IsGenericQueueRef(mr.ReturnType) ||
                                mr.Parameters.Any(p => IsGenericQueueRef(p.ParameterType)))
                            {
                                queueViolations.Add($"{ctx} IL_{instr.Offset:X4} (MethodRef): {mr.FullName}");
                            }

                            if (string.Equals(mr.DeclaringType?.Name, "ZNet", StringComparison.Ordinal) &&
                                string.Equals(mr.Name, "IsDedicated", StringComparison.Ordinal))
                            {
                                isDedicatedViolations.Add($"{ctx} IL_{instr.Offset:X4} -> {mr.FullName}");
                            }

                            if (string.Equals(mr.DeclaringType?.FullName, "UnityEngine.Time", StringComparison.Ordinal) &&
                                string.Equals(mr.Name, "set_timeScale", StringComparison.Ordinal))
                            {
                                timeScaleViolations.Add($"{ctx} IL_{instr.Offset:X4} -> {mr.FullName}");
                            }
                        }
                    }
                }
            }

            Assert.True(queueViolations.Count == 0, "Zero System.Collections.Generic.Queue`1 references allowed:\n" + string.Join("\n", queueViolations));
            Assert.True(isDedicatedViolations.Count == 0, "Zero ZNet::IsDedicated calls allowed:\n" + string.Join("\n", isDedicatedViolations));
            Assert.True(timeScaleViolations.Count == 0, "Multiplayer-safe Killcam invariant violated — ZERO UnityEngine.Time::set_timeScale calls allowed:\n" + string.Join("\n", timeScaleViolations));
            Assert.True(hoverableTypeCount > 0, "Expected at least one custom Hoverable implementation in ValheimDeathrun.dll.");
            Assert.True(hoverableErrors.Count == 0, "Custom Hoverable 3-method check failed:\n" + string.Join("\n", hoverableErrors));
        }

        // ====================================================================
        // 9. v1.1.2 Hardening — DR_ObjectiveReq RPC Registration & CIL Audit
        // ====================================================================

        [Fact]
        public void ObjectiveReqRpc_IsRegisteredInRpcBus_AndHardeningWiringVerifiedViaMonoCecil()
        {
            Assert.Equal("DR_ObjectiveReq", DeathrunRpcNames.ObjectiveReq);
            Assert.Contains(DeathrunRpcNames.ObjectiveReq, DeathrunRpcNames.AllRpcNames);

            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            TypeDefinition? rpcBusType = modAssembly.MainModule.GetType("ValheimDeathrun.Match.DeathrunRpcBus");
            Assert.NotNull(rpcBusType);

            MethodDefinition? registerRpcs = rpcBusType!.Methods.FirstOrDefault(m => m.Name == "RegisterRpcs");
            Assert.NotNull(registerRpcs);
            Assert.True(registerRpcs!.HasBody);

            bool loadsObjectiveReqLiteral = registerRpcs.Body.Instructions.Any(
                i => i.OpCode == OpCodes.Ldstr && string.Equals(i.Operand as string, "DR_ObjectiveReq", StringComparison.Ordinal));
            Assert.True(loadsObjectiveReqLiteral, "DeathrunRpcBus.RegisterRpcs must register DR_ObjectiveReq.");

            bool hasSendObjectiveReq = rpcBusType.Methods.Any(m => m.Name == "SendObjectiveReq" && m.Parameters.Count == 3);
            Assert.True(hasSendObjectiveReq, "DeathrunRpcBus must define SendObjectiveReq(byte, int, Vector3).");

            bool hasSendForceDismount = rpcBusType.Methods.Any(m => m.Name == "SendForceDismount" && m.Parameters.Count == 1);
            Assert.True(hasSendForceDismount, "DeathrunRpcBus must define unicast SendForceDismount(long).");

            // Verify StopMatchServer calls RestorePrePartyHubBalanceIfNeeded and SetReferencePosition
            TypeDefinition? stateMachineType = modAssembly.MainModule.GetType("ValheimDeathrun.Match.DeathrunStateMachine");
            Assert.NotNull(stateMachineType);

            MethodDefinition? stopMatch = stateMachineType!.Methods.FirstOrDefault(m => m.Name == "StopMatchServer");
            Assert.NotNull(stopMatch);
            Assert.True(stopMatch!.HasBody);
            bool stopRestoresBalance = stopMatch.Body.Instructions.Any(
                i => i.Operand is MethodReference mr && mr.Name == "RestorePrePartyHubBalanceIfNeeded");
            bool stopResetsRefPos = stopMatch.Body.Instructions.Any(
                i => i.Operand is MethodReference mr && mr.Name == "SetReferencePosition");
            Assert.True(stopRestoresBalance, "DeathrunStateMachine.StopMatchServer must call RestorePrePartyHubBalanceIfNeeded().");
            Assert.True(stopResetsRefPos, "DeathrunStateMachine.StopMatchServer must reset ZNet.SetReferencePosition on headless servers.");

            // Verify TickServer calls PruneDisconnectedPeersServer and TickServerPruneFallenMounts
            MethodDefinition? tickServer = stateMachineType.Methods.FirstOrDefault(m => m.Name == "TickServer");
            Assert.NotNull(tickServer);
            Assert.True(tickServer!.HasBody);
            bool tickPrunesPeers = tickServer.Body.Instructions.Any(
                i => i.Operand is MethodReference mr && mr.Name == "PruneDisconnectedPeersServer");
            bool tickPrunesMounts = tickServer.Body.Instructions.Any(
                i => i.Operand is MethodReference mr && mr.Name == "TickServerPruneFallenMounts");
            Assert.True(tickPrunesPeers, "DeathrunStateMachine.TickServer must call PruneDisconnectedPeersServer().");
            Assert.True(tickPrunesMounts, "DeathrunStateMachine.TickServer must call DeathrunMythicTwistsController.TickServerPruneFallenMounts().");

            // Verify BeginFinaleSelectionServer uses SelectFinaleLokiPeerId
            MethodDefinition? beginFinale = stateMachineType.Methods.FirstOrDefault(m => m.Name == "BeginFinaleSelectionServer");
            Assert.NotNull(beginFinale);
            Assert.True(beginFinale!.HasBody);
            bool usesAiLokiFallback = beginFinale.Body.Instructions.Any(
                i => i.Operand is MethodReference mr && mr.Name == "SelectFinaleLokiPeerId");
            Assert.True(usesAiLokiFallback, "DeathrunStateMachine.BeginFinaleSelectionServer must call DeathrunRoundPolicy.SelectFinaleLokiPeerId().");
        }

        // ====================================================================
        // 10. v1.1.2 Hardening — Mid-Round Disconnect Pruning & Finale Awards
        // ====================================================================

        [Fact]
        public void DisconnectPruning_MarksDroppedHumansDead_PreservesHostAndBots_AndResolvesFinaleDisconnects()
        {
            var players = new Dictionary<string, PlayerRecord>(StringComparer.OrdinalIgnoreCase)
            {
                ["1001"] = new PlayerRecord { PeerId = "1001", DisplayName = "HostRunner", Role = DeathrunRole.Runner, IsAlive = true, IsBot = false },
                ["2002"] = new PlayerRecord { PeerId = "2002", DisplayName = "RemoteLoki", Role = DeathrunRole.Loki, IsAlive = true, IsBot = false },
                ["3003"] = new PlayerRecord { PeerId = "3003", DisplayName = "DroppedRunner", Role = DeathrunRole.Runner, IsAlive = true, IsBot = false },
                ["bot_loki_ai"] = new PlayerRecord { PeerId = "bot_loki_ai", DisplayName = "Loki (AI)", Role = DeathrunRole.Loki, IsAlive = true, IsBot = true }
            };

            // During Running: 3003 disconnects, 2002 stays connected, 1001 is local listen-host
            var connected = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "2002" };
            DisconnectPruneOutcome runningOutcome = DeathrunRoundPolicy.PruneDisconnectedPeers(
                players,
                connected,
                localHostPeerId: "Steam_1001",
                currentPhase: DeathrunPhase.Running,
                finaleRunnerPeerId: string.Empty,
                finaleLokiPeerId: string.Empty);

            Assert.True(runningOutcome.AnyPruned);
            Assert.Single(runningOutcome.PrunedPeerIds);
            Assert.Equal("3003", runningOutcome.PrunedPeerIds[0]);
            Assert.False(players["3003"].IsAlive);
            Assert.True(players["3003"].IsDisconnected);
            Assert.True(players["1001"].IsAlive);
            Assert.False(players["1001"].IsDisconnected);
            Assert.True(players["2002"].IsAlive);
            Assert.True(players["bot_loki_ai"].IsAlive);
            Assert.Equal(DeathrunRole.None, runningOutcome.FinaleWinnerOverride);

            // During FinaleDuel: RemoteLoki (2002) disconnects -> immediately awards Runner victory
            var connectedAfterLokiDrop = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DisconnectPruneOutcome lokiDropOutcome = DeathrunRoundPolicy.PruneDisconnectedPeers(
                players,
                connectedAfterLokiDrop,
                localHostPeerId: "Steam_1001",
                currentPhase: DeathrunPhase.FinaleDuel,
                finaleRunnerPeerId: "1001",
                finaleLokiPeerId: "2002");

            Assert.True(lokiDropOutcome.AnyPruned);
            Assert.True(players["2002"].IsDisconnected);
            Assert.False(players["2002"].IsAlive);
            Assert.Equal(DeathrunRole.Runner, lokiDropOutcome.FinaleWinnerOverride);
            Assert.Contains("Runner", lokiDropOutcome.FinaleReason, StringComparison.OrdinalIgnoreCase);

            // During FinaleSelect on dedicated server (no localHostPeerId): Runner drops -> awards Loki victory
            var dedicatedPlayers = new Dictionary<string, PlayerRecord>(StringComparer.OrdinalIgnoreCase)
            {
                ["4004"] = new PlayerRecord { PeerId = "4004", DisplayName = "Runner", Role = DeathrunRole.Runner, IsAlive = true, IsBot = false },
                ["5005"] = new PlayerRecord { PeerId = "5005", DisplayName = "Loki", Role = DeathrunRole.Loki, IsAlive = true, IsBot = false }
            };
            var onlyLokiConnected = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "5005" };
            DisconnectPruneOutcome runnerDropOutcome = DeathrunRoundPolicy.PruneDisconnectedPeers(
                dedicatedPlayers,
                onlyLokiConnected,
                localHostPeerId: string.Empty,
                currentPhase: DeathrunPhase.FinaleSelect,
                finaleRunnerPeerId: "4004",
                finaleLokiPeerId: "5005");

            Assert.True(runnerDropOutcome.AnyPruned);
            Assert.True(dedicatedPlayers["4004"].IsDisconnected);
            Assert.Equal(DeathrunRole.Loki, runnerDropOutcome.FinaleWinnerOverride);
        }

        // ====================================================================
        // 11. v1.1.2 Hardening — AI Loki Finale Fallback & Joust Mount Filtering
        // ====================================================================

        [Fact]
        public void FinaleLokiSelection_PrefersHumanLoki_FallsBackToAiLoki_AndSkipsBotJoustMounts()
        {
            var soloPlayers = new Dictionary<string, PlayerRecord>(StringComparer.OrdinalIgnoreCase)
            {
                ["1001"] = new PlayerRecord { PeerId = "1001", Role = DeathrunRole.Runner, IsAlive = true, IsBot = false },
                ["bot_loki_ai"] = new PlayerRecord { PeerId = "bot_loki_ai", Role = DeathrunRole.Loki, IsAlive = true, IsBot = true }
            };

            // Solo runner with AI Loki falls back to bot_loki_ai
            Assert.Equal("bot_loki_ai", DeathrunRoundPolicy.SelectFinaleLokiPeerId(soloPlayers.Values));
            Assert.True(DeathrunRoundPolicy.ShouldSpawnJoustMount(soloPlayers, "1001"));
            Assert.False(DeathrunRoundPolicy.ShouldSpawnJoustMount(soloPlayers, "bot_loki_ai"));

            // When a human Loki is also alive, human Loki takes precedence
            soloPlayers["2002"] = new PlayerRecord { PeerId = "2002", Role = DeathrunRole.Loki, IsAlive = true, IsBot = false };
            Assert.Equal("2002", DeathrunRoundPolicy.SelectFinaleLokiPeerId(soloPlayers.Values));
            Assert.True(DeathrunRoundPolicy.ShouldSpawnJoustMount(soloPlayers, "2002"));

            // If human Loki disconnects or dies, falls back to alive AI Loki
            soloPlayers["2002"].IsDisconnected = true;
            soloPlayers["2002"].IsAlive = false;
            Assert.Equal("bot_loki_ai", DeathrunRoundPolicy.SelectFinaleLokiPeerId(soloPlayers.Values));

            // If all Lokis are dead, returns empty string
            soloPlayers["bot_loki_ai"].IsAlive = false;
            Assert.Equal(string.Empty, DeathrunRoundPolicy.SelectFinaleLokiPeerId(soloPlayers.Values));
        }

        // ====================================================================
        // 12. v1.1.2 Hardening — External-Stop PartyHub Balance Restoration & Derby Cell Index
        // ====================================================================

        [Fact]
        public void ExternalStopPartyHubBalanceRestoration_RestoresStandaloneConfigAndClearsSnapshot()
        {
            DeathrunBalanceData? original = DeathrunBalanceConfig.Current?.Clone();
            try
            {
                var standalone = new DeathrunBalanceData
                {
                    CheckpointLives = 2,
                    LokiCatwalkSpeedMultiplier = 1.45f,
                    EnableAsksvinLavaRodeoMutator = false,
                    DerbyKnockbackMultiplier = 2.6f
                };
                DeathrunBalanceConfig.SetCurrent(standalone, raiseEvent: false);

                // Simulate PartyHub leg taking a pre-leg snapshot and applying Chaos/DoubleSpeed twists
                DeathrunBalanceData? snapshot = DeathrunBalanceConfig.Current!.Clone();
                var partyHubTwist = snapshot!.Clone();
                partyHubTwist.CheckpointLives = 3;
                partyHubTwist.LokiCatwalkSpeedMultiplier = 2.5f;
                partyHubTwist.EnableAsksvinLavaRodeoMutator = true;
                partyHubTwist.DerbyKnockbackMultiplier = 4.9f;
                DeathrunBalanceConfig.SetCurrent(partyHubTwist, raiseEvent: false);

                Assert.True(DeathrunBalanceConfig.Current.EnableAsksvinLavaRodeoMutator);
                Assert.Equal(2.5f, DeathrunBalanceConfig.Current.LokiCatwalkSpeedMultiplier, 3);

                // Simulate external /dr stop restoring snapshot via DeathrunRoundPolicy.RestoreSnapshotIfPresent
                bool restored = DeathrunRoundPolicy.RestoreSnapshotIfPresent(
                    ref snapshot,
                    s => s.Clone(),
                    bal => DeathrunBalanceConfig.SetCurrent(bal, raiseEvent: false));

                Assert.True(restored);
                Assert.Null(snapshot);
                Assert.Equal(2, DeathrunBalanceConfig.Current.CheckpointLives);
                Assert.Equal(1.45f, DeathrunBalanceConfig.Current.LokiCatwalkSpeedMultiplier, 3);
                Assert.False(DeathrunBalanceConfig.Current.EnableAsksvinLavaRodeoMutator);
                Assert.Equal(2.6f, DeathrunBalanceConfig.Current.DerbyKnockbackMultiplier, 3);

                // Second call is an idempotent no-op
                bool restoredAgain = DeathrunRoundPolicy.RestoreSnapshotIfPresent(
                    ref snapshot,
                    s => s!.Clone(),
                    bal => DeathrunBalanceConfig.SetCurrent(bal, raiseEvent: false));
                Assert.False(restoredAgain);
            }
            finally
            {
                if (original != null)
                {
                    DeathrunBalanceConfig.SetCurrent(original, raiseEvent: false);
                }
            }

            // Also verify Derby cell index pack/unpack round-trips all 363 cells and rejects out-of-range indices
            for (int t = 0; t < DerbyGridSimulation.DefaultTiers; t++)
            {
                for (int r = 0; r < DerbyGridSimulation.DefaultRows; r++)
                {
                    for (int c = 0; c < DerbyGridSimulation.DefaultCols; c++)
                    {
                        int idx = DeathrunRoundPolicy.PackDerbyCellIndex(t, r, c);
                        Assert.True(DeathrunRoundPolicy.UnpackDerbyCellIndex(idx, out int ut, out int ur, out int uc));
                        Assert.Equal(t, ut);
                        Assert.Equal(r, ur);
                        Assert.Equal(c, uc);
                    }
                }
            }

            Assert.False(DeathrunRoundPolicy.UnpackDerbyCellIndex(-1, out _, out _, out _));
            Assert.False(DeathrunRoundPolicy.UnpackDerbyCellIndex(363, out _, out _, out _));
        }

        private static bool ImplementsHoverableInSameModule(TypeDefinition type)
        {
            TypeDefinition? cur = type;
            while (cur != null)
            {
                foreach (InterfaceImplementation iface in cur.Interfaces)
                {
                    if (string.Equals(iface.InterfaceType.Name, "Hoverable", StringComparison.Ordinal))
                    {
                        return true;
                    }
                }

                if (cur.BaseType == null || cur.BaseType.Scope != cur.Module)
                {
                    return false;
                }

                cur = cur.BaseType.Resolve();
            }

            return false;
        }

        private static MethodDefinition? FindMethodInSameModuleHierarchy(TypeDefinition type, string methodName, int paramCount)
        {
            TypeDefinition? cur = type;
            while (cur != null)
            {
                MethodDefinition? found = cur.Methods.FirstOrDefault(m =>
                    string.Equals(m.Name, methodName, StringComparison.Ordinal) &&
                    m.Parameters.Count == paramCount);
                if (found != null)
                {
                    return found;
                }

                if (cur.BaseType == null || cur.BaseType.Scope != cur.Module)
                {
                    return null;
                }

                cur = cur.BaseType.Resolve();
            }

            return null;
        }

        private static IEnumerable<TypeDefinition> CollectAllTypes(ModuleDefinition module)
        {
            foreach (TypeDefinition type in module.Types)
            {
                yield return type;
                foreach (TypeDefinition nested in CollectNestedTypes(type))
                {
                    yield return nested;
                }
            }
        }

        private static IEnumerable<TypeDefinition> CollectNestedTypes(TypeDefinition parent)
        {
            foreach (TypeDefinition nested in parent.NestedTypes)
            {
                yield return nested;
                foreach (TypeDefinition deeper in CollectNestedTypes(nested))
                {
                    yield return deeper;
                }
            }
        }

        private static bool IsGenericQueueRef(TypeReference? tr)
        {
            if (tr == null)
            {
                return false;
            }

            if (tr is GenericInstanceType git)
            {
                if (IsGenericQueueRef(git.ElementType))
                {
                    return true;
                }

                if (git.GenericArguments.Any(IsGenericQueueRef))
                {
                    return true;
                }
            }

            TypeReference elem = tr;
            while (elem is TypeSpecification spec)
            {
                elem = spec.ElementType;
            }

            return elem.FullName.StartsWith("System.Collections.Generic.Queue", StringComparison.Ordinal);
        }
    }
}
