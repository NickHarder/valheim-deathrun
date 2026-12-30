#nullable enable
using System;
using System.Collections.Generic;
using ValheimDeathrun.Core;
using Xunit;

namespace ValheimDeathrun.Tests
{
    public class RunicSpleefAndBotFuzzTests
    {
        [Fact]
        public void RunicSpleef_FootstepDecay_HoldsSolidUntil055Sec_ThenCrumblesInto46ByteBitmask()
        {
            var grid = new DerbyGridSimulation(randomSeed: 1201);
            var spleef = new RunicSpleefSimulation(grid, tileDecaySec: 0.55f, chiselCooldownSec: 1.8f);

            Assert.True(spleef.TriggerFootstepDecay(0, 5, 5, out SpleefDecayEntry entry));
            Assert.NotNull(entry);
            Assert.Equal(spleef.PackIndex(0, 5, 5), entry.CellIndex);
            Assert.Equal(0.55f, entry.RemainingSec, 3);
            Assert.True(spleef.IsCellDecaying(0, 5, 5));

            // 5 ticks of 0.10s (0.50s total) keeps tile solid while emitting warning on first tick
            for (int step = 0; step < 5; step++)
            {
                SpleefTickResult tick = spleef.Tick(0.10f);
                if (step == 0)
                {
                    Assert.Contains(entry.CellIndex, tick.WarningStartedCellIndices);
                }
                else
                {
                    Assert.Empty(tick.WarningStartedCellIndices);
                }

                Assert.Empty(tick.NewlyCrumbledCellIndices);
                Assert.False(grid.GetCell(0, 5, 5).IsDestroyed);
            }

            // Final 0.06s crosses 0.55s threshold -> crumbles cleanly and flips exact bit in 46-byte bitmask
            SpleefTickResult crumble = spleef.Tick(0.06f);
            Assert.Single(crumble.NewlyCrumbledCellIndices);
            Assert.Equal(entry.CellIndex, crumble.NewlyCrumbledCellIndices[0]);
            Assert.True(grid.GetCell(0, 5, 5).IsDestroyed);
            Assert.False(spleef.IsCellDecaying(0, 5, 5));

            byte[] mask = grid.ExportIntactBitmask();
            Assert.Equal(46, mask.Length);
            int idx = entry.CellIndex;
            Assert.Equal(0, mask[idx >> 3] & (1 << (idx & 7)));
        }

        [Fact]
        public void RunicSpleef_RepeatedFootstep_DoesNotResetDecayTimer_AntiStall()
        {
            var grid = new DerbyGridSimulation(randomSeed: 1202);
            var spleef = new RunicSpleefSimulation(grid, tileDecaySec: 0.55f);

            Assert.True(spleef.TriggerFootstepDecay(0, 3, 4, out _));
            spleef.Tick(0.30f);
            float remainingBefore = spleef.GetCellDecayRemaining(0, 3, 4);
            Assert.Equal(0.25f, remainingBefore, 2);

            // Second footstep on same decaying tile MUST be ignored and NEVER reset the timer
            Assert.False(spleef.TriggerFootstepDecay(0, 3, 4, out _));
            Assert.Equal(remainingBefore, spleef.GetCellDecayRemaining(0, 3, 4), 3);

            SpleefTickResult finalTick = spleef.Tick(0.26f);
            Assert.Single(finalTick.NewlyCrumbledCells);
            Assert.True(grid.GetCell(0, 3, 4).IsDestroyed);
        }

        [Fact]
        public void RunicSpleef_TryChiselTile_ShattersImmediately_Enforces18SecCooldown_AndClearsDecay()
        {
            var grid = new DerbyGridSimulation(randomSeed: 1203);
            var spleef = new RunicSpleefSimulation(grid, tileDecaySec: 0.55f, chiselCooldownSec: 1.8f);

            // Start decay on (0,4,4), then chisel it immediately
            Assert.True(spleef.TriggerFootstepDecay(0, 4, 4, out _));
            Assert.True(spleef.TryChiselTile("Steam_101", 0, 4, 4, out DerbyGridCell cell, out int cellIdx));
            Assert.NotNull(cell);
            Assert.Equal(spleef.PackIndex(0, 4, 4), cellIdx);
            Assert.True(cell.IsDestroyed);
            Assert.False(spleef.IsCellDecaying(0, 4, 4));
            Assert.Equal(1.8f, spleef.GetChiselCooldown("101"), 2);

            // Immediate second chisel blocked by 1.8s cooldown
            Assert.False(spleef.TryChiselTile("101", 0, 4, 5, out _, out _));
            Assert.False(grid.GetCell(0, 4, 5).IsDestroyed);

            // Tick 1.0s: still on cooldown
            spleef.Tick(1.0f);
            Assert.False(spleef.TryChiselTile("Steam_101", 0, 4, 5, out _, out _));

            // Tick 0.85s: cooldown cleared, chisel succeeds
            spleef.Tick(0.85f);
            Assert.Equal(0f, spleef.GetChiselCooldown("Steam_101"), 3);
            Assert.True(spleef.TryChiselTile("Steam_101", 0, 4, 5, out DerbyGridCell cell2, out _));
            Assert.True(cell2.IsDestroyed);
        }

        [Fact]
        public void RunicSpleef_BuildDecayRemainingMap_TracksActiveDecaysAndClearsOnCrumble()
        {
            var grid = new DerbyGridSimulation(randomSeed: 1204);
            var spleef = new RunicSpleefSimulation(grid, tileDecaySec: 0.55f);

            spleef.TriggerFootstepDecay(1, 2, 7, out _);
            spleef.Tick(0.20f);
            float[,] map = spleef.BuildDecayRemainingMap(1);
            Assert.Equal(0.35f, map[2, 7], 2);
            Assert.Equal(0f, map[2, 6], 3);

            spleef.Tick(0.40f);
            float[,] after = spleef.BuildDecayRemainingMap(1);
            Assert.Equal(0f, after[2, 7], 3);
            Assert.True(grid.GetCell(1, 2, 7).IsDestroyed);
        }

        [Theory]
        [InlineData(2001, DerbyGridLayoutKind.Standard)]
        [InlineData(2002, DerbyGridLayoutKind.MagmaDonut)]
        [InlineData(2003, DerbyGridLayoutKind.BifrostIslands)]
        [InlineData(2004, DerbyGridLayoutKind.ShatterRink)]
        [InlineData(2005, DerbyGridLayoutKind.Standard)]
        [InlineData(2006, DerbyGridLayoutKind.MagmaDonut)]
        [InlineData(2007, DerbyGridLayoutKind.BifrostIslands)]
        [InlineData(2008, DerbyGridLayoutKind.ShatterRink)]
        public void RunicSpleefSimulation_SeededFuzz_ConservesCellsAndNeverThrows(int seed, DerbyGridLayoutKind layout)
        {
            var rng = new Random(seed);
            var grid = new DerbyGridSimulation(randomSeed: seed, layoutKind: layout);
            var spleef = new RunicSpleefSimulation(grid);

            int initialAlive = grid.CountAliveCells();
            int cumulativeCrumbled = 0;
            int cumulativeChiseled = 0;

            for (int tick = 0; tick < 120; tick++)
            {
                // Random footsteps
                for (int s = 0; s < 3; s++)
                {
                    int t = rng.Next(0, 3);
                    int r = rng.Next(0, 11);
                    int c = rng.Next(0, 11);
                    spleef.TriggerFootstepDecay(t, r, c, out _);
                }

                // Random chisel attempt
                if (tick % 4 == 0)
                {
                    string peer = "Steam_" + (3000 + rng.Next(0, 4));
                    if (spleef.TryChiselTile(peer, rng.Next(0, 3), rng.Next(0, 11), rng.Next(0, 11), out _, out _))
                    {
                        cumulativeChiseled++;
                    }
                }

                SpleefTickResult res = spleef.Tick(0.12f);
                cumulativeCrumbled += res.NewlyCrumbledCells.Count;

                // Conservation invariant: alive + crumbled + chiseled == initialAlive
                Assert.Equal(initialAlive, grid.CountAliveCells() + cumulativeCrumbled + cumulativeChiseled);
                Assert.Equal(46, grid.ExportIntactBitmask().Length);
            }
        }

        [Theory]
        [InlineData(3001, DerbyGridLayoutKind.Standard)]
        [InlineData(3002, DerbyGridLayoutKind.MagmaDonut)]
        [InlineData(3003, DerbyGridLayoutKind.BifrostIslands)]
        [InlineData(3004, DerbyGridLayoutKind.ShatterRink)]
        [InlineData(3005, DerbyGridLayoutKind.Standard)]
        [InlineData(3006, DerbyGridLayoutKind.MagmaDonut)]
        [InlineData(3007, DerbyGridLayoutKind.BifrostIslands)]
        [InlineData(3008, DerbyGridLayoutKind.ShatterRink)]
        public void DerbyBotBrain_KnockbackDerby_SeededFuzz_AlwaysTargetsInBoundsIntactSafeTiles(
            int seed,
            DerbyGridLayoutKind layout)
        {
            var rng = new Random(seed);
            var grid = new DerbyGridSimulation(randomSeed: seed, layoutKind: layout);
            var brain = new DerbyBotBrain(randomSeed: seed + 17);

            // Randomly destroy up to 25% of remaining tiles
            foreach (DerbyGridCell cell in grid.AllCells)
            {
                if (!cell.IsDestroyed && rng.NextDouble() < 0.20)
                {
                    cell.IsDestroyed = true;
                    cell.Hp = 0;
                }
            }

            List<DerbyGridCell> intactTier0 = grid.PickIntactTier0SpawnCells(4);
            Assert.NotEmpty(intactTier0);

            for (int iter = 0; iter < 25; iter++)
            {
                int tier = rng.Next(0, 3);
                DerbyGridCell botCell = intactTier0[iter % intactTier0.Count];
                int botRow = botCell.Row;
                int botCol = botCell.Col;

                int bombCount = rng.Next(0, 7);
                var bombs = new List<DerbyActiveBombSample>(bombCount);
                for (int b = 0; b < bombCount; b++)
                {
                    bombs.Add(new DerbyActiveBombSample
                    {
                        Tier = tier,
                        Row = rng.Next(0, 11),
                        Col = rng.Next(0, 11),
                        BlastRange = rng.Next(1, 4),
                        FuseRemainingSec = (float)(0.3 + rng.NextDouble() * 1.8)
                    });
                }

                int rivalCount = rng.Next(0, 5);
                var rivals = new List<DerbyRivalSample>(rivalCount);
                for (int k = 0; k < rivalCount; k++)
                {
                    int rr = rng.Next(0, 11);
                    int rc = rng.Next(0, 11);
                    rivals.Add(new DerbyRivalSample
                    {
                        Tier = tier,
                        Row = rr,
                        Col = rc,
                        X = (rc - 5) * 3f,
                        Z = (rr - 5) * 3f
                    });
                }

                DerbyBotDecision dec = brain.DecideWithClutchRoll(
                    grid,
                    tier,
                    botRow,
                    botCol,
                    (botCol - 5) * 3f,
                    (botRow - 5) * 3f,
                    botBlastRange: 2,
                    canDropBomb: true,
                    basaltAvailable: true,
                    activeBombs: bombs,
                    powerups: Array.Empty<DerbyPowerupSample>(),
                    rivals: rivals,
                    clutchRoll01: 0.40);

                // Always in bounds
                Assert.InRange(dec.TargetRow, 0, 10);
                Assert.InRange(dec.TargetCol, 0, 10);

                // If any intact tile exists on this tier, bot never selects a void tile
                if (grid.CountAliveCells(tier) > 0)
                {
                    Assert.False(grid.GetCell(tier, dec.TargetRow, dec.TargetCol).IsDestroyed);
                }

                // Anti-suicide invariant: if bot decides to place bomb, safe escape MUST exist
                if (dec.ShouldPlaceBomb)
                {
                    float[,] danger = DerbyBotBrain.BuildDangerHeatmap(grid, tier, bombs);
                    Assert.True(DerbyBotBrain.HasSafeEscapeAfterProspectiveBomb(grid, tier, botRow, botCol, 2, danger));
                }

                // Clutch basalt save only activates on Tier 2 over void
                if (dec.ShouldClutchBasaltSave)
                {
                    Assert.Equal(2, tier);
                    Assert.True(grid.GetCell(tier, botRow, botCol).IsDestroyed);
                }
            }
        }

        [Theory]
        [InlineData(4001, DerbyGridLayoutKind.Standard)]
        [InlineData(4002, DerbyGridLayoutKind.MagmaDonut)]
        [InlineData(4003, DerbyGridLayoutKind.BifrostIslands)]
        [InlineData(4004, DerbyGridLayoutKind.ShatterRink)]
        [InlineData(4005, DerbyGridLayoutKind.Standard)]
        [InlineData(4006, DerbyGridLayoutKind.MagmaDonut)]
        [InlineData(4007, DerbyGridLayoutKind.BifrostIslands)]
        [InlineData(4008, DerbyGridLayoutKind.ShatterRink)]
        public void DerbyBotBrain_RunicSpleef_SeededFuzz_AvoidsVoidAndDecayingTiles(int seed, DerbyGridLayoutKind layout)
        {
            var rng = new Random(seed);
            var grid = new DerbyGridSimulation(randomSeed: seed, layoutKind: layout);
            var spleef = new RunicSpleefSimulation(grid);
            var brain = new DerbyBotBrain(randomSeed: seed + 31);

            List<DerbyGridCell> spawns = grid.PickIntactTier0SpawnCells(3);
            Assert.NotEmpty(spawns);

            for (int step = 0; step < 20; step++)
            {
                // Mark a handful of tiles as actively decaying
                for (int d = 0; d < 4; d++)
                {
                    spleef.TriggerFootstepDecay(0, rng.Next(0, 11), rng.Next(0, 11), out _);
                }

                float[,] decayMap = spleef.BuildDecayRemainingMap(0);
                DerbyGridCell botCell = spawns[step % spawns.Count];

                SpleefBotDecision dec = brain.DecideRunicSpleefWithClutchRoll(
                    grid,
                    botTier: 0,
                    botRow: botCell.Row,
                    botCol: botCell.Col,
                    chiselReady: step % 2 == 0,
                    basaltAvailable: true,
                    decayRemainingMap: decayMap,
                    rivals: Array.Empty<DerbyRivalSample>(),
                    clutchRoll01: 0.25);

                Assert.InRange(dec.TargetRow, 0, 10);
                Assert.InRange(dec.TargetCol, 0, 10);
                Assert.False(dec.ShouldClutchBasaltSave); // Never clutch on Tier 0
                if (grid.CountAliveCells(0) > 0)
                {
                    Assert.False(grid.GetCell(0, dec.TargetRow, dec.TargetCol).IsDestroyed);
                }

                spleef.Tick(0.15f);
            }
        }

        [Fact]
        public void DerbyBotBrain_ComputeConnectedSafeIslandSizes_MatchesExactComponentCounts_OnBifrostIslands()
        {
            var grid = new DerbyGridSimulation(layoutKind: DerbyGridLayoutKind.BifrostIslands);

            // Destroy all 4 rune bridges so the 4 quadrants become 4 disconnected 5x5 (25-tile) islands
            foreach (var (r, c) in new[] { (5, 2), (5, 8), (2, 5), (8, 5) })
            {
                grid.GetCell(0, r, c).IsDestroyed = true;
                grid.GetCell(0, r, c).Hp = 0;
            }

            int[,] sizes = DerbyBotBrain.ComputeConnectedSafeIslandSizes(grid, 0, new float[11, 11]);
            Assert.Equal(25, sizes[2, 2]);
            Assert.Equal(25, sizes[2, 8]);
            Assert.Equal(25, sizes[8, 2]);
            Assert.Equal(25, sizes[8, 8]);
            Assert.Equal(0, sizes[5, 5]);
        }

        [Fact]
        public void DerbyBotBrain_DecideRunicSpleef_TriggersTacticalBridgeChiselNearRival()
        {
            var grid = new DerbyGridSimulation(layoutKind: DerbyGridLayoutKind.BifrostIslands);
            var brain = new DerbyBotBrain(randomSeed: 5001);

            var rivals = new[]
            {
                new DerbyRivalSample { Tier = 0, Row = 5, Col = 2, X = -9f, Z = 0f }
            };

            SpleefBotDecision dec = brain.DecideRunicSpleef(
                grid,
                botTier: 0,
                botRow: 4,
                botCol: 2,
                chiselReady: true,
                basaltAvailable: true,
                decayRemainingMap: new float[11, 11],
                rivals: rivals);

            Assert.True(dec.ShouldChisel);
            Assert.Equal(0, dec.ChiselTier);
            Assert.InRange(dec.ChiselRow, 0, 10);
            Assert.InRange(dec.ChiselCol, 0, 10);
            Assert.False(grid.GetCell(0, dec.ChiselRow, dec.ChiselCol).IsDestroyed);
        }

        [Fact]
        public void DerbyBotBrain_DecideHotPotato_HolderChasesPrey_RespectsPassBackImmunity_AndJumpsGaps()
        {
            var grid = new DerbyGridSimulation(layoutKind: DerbyGridLayoutKind.BifrostIslands);
            var brain = new DerbyBotBrain(randomSeed: 6001);

            // Prey directly across carved trench (5,3) at (6,3); bot at (4,3) should jump the 1-tile void gap!
            var participants = new[]
            {
                new HotPotatoRivalSample { PeerId = "immune_prev", Tier = 0, Row = 4, Col = 2, X = -9f, Z = -3f, IsHolder = false },
                new HotPotatoRivalSample { PeerId = "valid_prey", Tier = 0, Row = 6, Col = 3, X = -6f, Z = 3f, IsHolder = false }
            };

            HotPotatoBotDecision dec = brain.DecideHotPotato(
                grid,
                botTier: 0,
                botRow: 4,
                botCol: 3,
                botX: -6f,
                botZ: -3f,
                isHolder: true,
                lastPasserPeerId: "immune_prev",
                passBackImmunitySec: 0.60f,
                smokeJukeAvailable: false,
                participants: participants);

            // Must NOT try to pass to immune_prev even though closer; should jump across carved (5,3) toward (6,3)
            Assert.NotEqual("immune_prev", dec.PassTargetPeerId);
            Assert.True(dec.ShouldJumpGap);
            Assert.Equal(6, dec.TargetRow);
            Assert.Equal(3, dec.TargetCol);
        }

        [Fact]
        public void DerbyBotBrain_DecideHotPotato_CleanRunnerFleesHolders_AndTriggersSafeSmokeJuke()
        {
            var grid = new DerbyGridSimulation(layoutKind: DerbyGridLayoutKind.Standard);
            var brain = new DerbyBotBrain(randomSeed: 6002);

            // Holder is 3.0m to the west of clean runner at center (5,5)
            var participants = new[]
            {
                new HotPotatoRivalSample { PeerId = "holder_1", Tier = 0, Row = 5, Col = 4, X = -3f, Z = 0f, IsHolder = true }
            };

            HotPotatoBotDecision dec = brain.DecideHotPotato(
                grid,
                botTier: 0,
                botRow: 5,
                botCol: 5,
                botX: 0f,
                botZ: 0f,
                isHolder: false,
                lastPasserPeerId: string.Empty,
                passBackImmunitySec: 0f,
                smokeJukeAvailable: true,
                participants: participants);

            // Moves eastward away from holder (Col > 5) and triggers Smoke Juke because holder is within 5.5m
            Assert.True(dec.TargetCol > 5, $"Clean runner should flee away from holder at col 4, targeted col {dec.TargetCol}.");
            Assert.True(dec.ShouldSmokeJuke);
            Assert.True(dec.JukeDirX > 0.5f);
        }
    }
}
