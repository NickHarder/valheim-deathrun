#nullable enable
using System;
using System.Collections.Generic;
using ValheimDeathrun.Core;
using Xunit;

namespace ValheimDeathrun.Tests
{
    public class DerbyGridAndCarvedLayoutTests
    {
        [Theory]
        [InlineData(1001, 0.00)]
        [InlineData(1002, 0.01)]
        [InlineData(1003, 0.15)]
        [InlineData(1004, 0.25)]
        [InlineData(1005, 0.40)]
        [InlineData(1006, 0.50)]
        [InlineData(1007, 0.65)]
        [InlineData(1008, 0.75)]
        [InlineData(1009, 0.99)]
        [InlineData(1010, 1.00)]
        public void Bitmask46Byte_SeededRoundTrip_PreservesAll363CellsAndZeroesPaddingBits(int seed, double destroyRate)
        {
            var rng = new Random(seed);
            var source = new DerbyGridSimulation(randomSeed: seed);
            for (int t = 0; t < source.Tiers; t++)
            {
                for (int r = 0; r < source.Rows; r++)
                {
                    for (int c = 0; c < source.Cols; c++)
                    {
                        if (rng.NextDouble() < destroyRate)
                        {
                            DerbyGridCell cell = source.GetCell(t, r, c);
                            cell.IsDestroyed = true;
                            cell.Hp = 0;
                        }
                    }
                }
            }

            byte[] mask = source.ExportIntactBitmask();
            Assert.Equal(46, mask.Length);
            Assert.Equal(DerbyGridSimulation.BitmaskByteLength, mask.Length);

            // Unused upper 5 padding bits (bits 363..367 -> byte 45 bits 3..7) must always be 0
            Assert.Equal(0, mask[45] & 0b1111_1000);

            var target = new DerbyGridSimulation(randomSeed: seed + 500);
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
                        if (actual.IsDestroyed)
                        {
                            Assert.Equal(0, actual.Hp);
                        }
                        else
                        {
                            Assert.True(actual.Hp >= 1);
                        }
                    }
                }
            }

            Assert.Equal(mask, target.ExportIntactBitmask());
        }

        [Theory]
        [InlineData(DerbyGridLayoutKind.Standard)]
        [InlineData(DerbyGridLayoutKind.MagmaDonut)]
        [InlineData(DerbyGridLayoutKind.BifrostIslands)]
        [InlineData(DerbyGridLayoutKind.ShatterRink)]
        public void CarvedLayout_Preserves46ByteBitmask_AndRoundTripsLosslessly(DerbyGridLayoutKind layout)
        {
            var source = new DerbyGridSimulation(randomSeed: 700, layoutKind: layout);
            Assert.Equal(layout, source.LayoutKind);
            Assert.Equal(363, source.AllCells.Count);

            byte[] mask = source.ExportIntactBitmask();
            Assert.Equal(46, mask.Length);

            var client = new DerbyGridSimulation(randomSeed: 701);
            client.ApplyIntactBitmask(mask);

            Assert.Equal(source.CountAliveCells(), client.CountAliveCells());
            for (int t = 0; t < 3; t++)
            {
                Assert.Equal(source.CountAliveCells(t), client.CountAliveCells(t));
            }
            Assert.Equal(mask, client.ExportIntactBitmask());
        }

        [Theory]
        [InlineData(DerbyGridLayoutKind.Standard)]
        [InlineData(DerbyGridLayoutKind.MagmaDonut)]
        [InlineData(DerbyGridLayoutKind.BifrostIslands)]
        [InlineData(DerbyGridLayoutKind.ShatterRink)]
        public void CarvedLayout_PickIntactTier0SpawnCells_NeverSpawnsOverVoid_AndHasSafeNeighbors(DerbyGridLayoutKind layout)
        {
            var sim = new DerbyGridSimulation(randomSeed: 800, layoutKind: layout);
            List<DerbyGridCell> spawns = sim.PickIntactTier0SpawnCells(16);

            Assert.Equal(16, spawns.Count);

            int[] dRow = { -1, 1, 0, 0 };
            int[] dCol = { 0, 0, -1, 1 };
            var uniqueCells = new HashSet<int>();

            foreach (DerbyGridCell cell in spawns)
            {
                Assert.NotNull(cell);
                Assert.Equal(0, cell.Tier);
                Assert.False(cell.IsDestroyed, $"Spawn cell ({cell.Row},{cell.Col}) on {layout} is destroyed!");
                Assert.True(cell.Hp >= 1);
                uniqueCells.Add((cell.Row * sim.Cols) + cell.Col);

                int intactNeighbors = 0;
                for (int d = 0; d < 4; d++)
                {
                    int nr = cell.Row + dRow[d];
                    int nc = cell.Col + dCol[d];
                    if (sim.IsInBounds(0, nr, nc) && !sim.GetCell(0, nr, nc).IsDestroyed)
                    {
                        intactNeighbors++;
                    }
                }

                Assert.True(
                    intactNeighbors >= 2,
                    $"Spawn cell ({cell.Row},{cell.Col}) on {layout} has only {intactNeighbors} intact cardinal neighbors.");
            }

            Assert.Equal(16, uniqueCells.Count);

            // Also verify TryPickIntactTier0SpawnPosition maps to intact Tier-0 world coordinates
            var origin = new Vec3Data(DeathrunConstants.CourseCenterX, DeathrunConstants.CourseAltitudeY, DeathrunConstants.CourseCenterZ);
            for (int slot = 0; slot < 16; slot++)
            {
                Assert.True(sim.TryPickIntactTier0SpawnPosition(slot, origin, out Vec3Data pos));
                Assert.True(pos.IsFinite());
                Assert.Equal(5624.8f, pos.Y, 2);

                int col = (int)Math.Round(((pos.X - origin.X) / DerbyGridSimulation.DefaultTileSpacing) + 5.0f);
                int row = (int)Math.Round(((pos.Z - origin.Z) / DerbyGridSimulation.DefaultTileSpacing) + 5.0f);
                Assert.True(sim.IsInBounds(0, row, col));
                Assert.False(sim.GetCell(0, row, col).IsDestroyed);
            }
        }

        [Theory]
        [InlineData("GlacierDerbyGrid", DerbyGridLayoutKind.Standard)]
        [InlineData("AshlandsMagmaDonut", DerbyGridLayoutKind.MagmaDonut)]
        [InlineData("BifrostIslandPads", DerbyGridLayoutKind.BifrostIslands)]
        [InlineData("DeepNorthShatterRink", DerbyGridLayoutKind.ShatterRink)]
        [InlineData("CustomUnknownCourse", DerbyGridLayoutKind.Standard)]
        public void ResolveLayoutKind_MapsAllFourBuiltInArenas_AndUnknownFallsBackToStandard(
            string courseName,
            DerbyGridLayoutKind expected)
        {
            Assert.Equal(expected, DerbyGridSimulation.ResolveLayoutKind(courseName));
        }

        [Fact]
        public void MagmaDonut_Carves3x3CenterPit_AndCornerChamfers_Keeping100CellsPerTier()
        {
            var sim = new DerbyGridSimulation(layoutKind: DerbyGridLayoutKind.MagmaDonut);
            Assert.Equal(300, sim.CountAliveCells());

            for (int t = 0; t < 3; t++)
            {
                Assert.Equal(100, sim.CountAliveCells(t));

                // Center 3x3 magma pit strictly carved
                for (int r = 4; r <= 6; r++)
                {
                    for (int c = 4; c <= 6; c++)
                    {
                        Assert.True(sim.GetCell(t, r, c).IsDestroyed);
                        Assert.Equal(0, sim.GetCell(t, r, c).Hp);
                    }
                }

                // Donut ring cells intact
                Assert.False(sim.GetCell(t, 2, 5).IsDestroyed);
                Assert.False(sim.GetCell(t, 8, 5).IsDestroyed);
                Assert.False(sim.GetCell(t, 5, 2).IsDestroyed);
                Assert.False(sim.GetCell(t, 5, 8).IsDestroyed);
            }
        }

        [Fact]
        public void BifrostIslands_CarvesCrossTrench_KeepingFourReinforcedAshstoneRuneBridges()
        {
            var sim = new DerbyGridSimulation(layoutKind: DerbyGridLayoutKind.BifrostIslands);
            Assert.Equal(312, sim.CountAliveCells());

            for (int t = 0; t < 3; t++)
            {
                Assert.Equal(104, sim.CountAliveCells(t));
                Assert.True(sim.GetCell(t, 5, 5).IsDestroyed);

                // 4 single-tile rune bridges intact and reinforced (2-HP Ashstone)
                foreach (var (br, bc) in new[] { (5, 2), (5, 8), (2, 5), (8, 5) })
                {
                    DerbyGridCell bridge = sim.GetCell(t, br, bc);
                    Assert.False(bridge.IsDestroyed);
                    Assert.True(bridge.IsAshstone);
                    Assert.Equal(2, bridge.Hp);
                }

                // Non-bridge trench cells carved
                Assert.True(sim.GetCell(t, 5, 0).IsDestroyed);
                Assert.True(sim.GetCell(t, 0, 5).IsDestroyed);
                Assert.True(sim.GetCell(t, 5, 4).IsDestroyed);
                Assert.True(sim.GetCell(t, 6, 5).IsDestroyed);
            }
        }

        [Fact]
        public void ShatterRink_CarvesFourCorners_AndSetsMajoritySingleHitIceTiles()
        {
            var sim = new DerbyGridSimulation(layoutKind: DerbyGridLayoutKind.ShatterRink);
            Assert.Equal(351, sim.CountAliveCells());

            for (int t = 0; t < 3; t++)
            {
                Assert.Equal(117, sim.CountAliveCells(t));
                Assert.True(sim.GetCell(t, 0, 0).IsDestroyed);
                Assert.True(sim.GetCell(t, 0, 10).IsDestroyed);
                Assert.True(sim.GetCell(t, 10, 0).IsDestroyed);
                Assert.True(sim.GetCell(t, 10, 10).IsDestroyed);

                int iceCount = 0;
                int anchorCount = 0;
                for (int r = 0; r < 11; r++)
                {
                    for (int c = 0; c < 11; c++)
                    {
                        DerbyGridCell cell = sim.GetCell(t, r, c);
                        if (cell.IsDestroyed) continue;
                        if (cell.IsAshstone)
                        {
                            Assert.Equal(2, cell.Hp);
                            anchorCount++;
                        }
                        else
                        {
                            Assert.Equal(1, cell.Hp);
                            iceCount++;
                        }
                    }
                }

                Assert.Equal(8, anchorCount);
                Assert.Equal(109, iceCount);
                Assert.True(iceCount > (117 * 0.85));
            }
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        [InlineData(45)]
        [InlineData(47)]
        public void ApplyIntactBitmask_HandlesNullShortAndOversizedByteArraysSafely(int length)
        {
            var sim = new DerbyGridSimulation(randomSeed: 999);
            byte[]? payload = length < 0 ? null : new byte[length];
            if (payload != null)
            {
                for (int i = 0; i < payload.Length; i++)
                {
                    payload[i] = 0xFF;
                }
            }

            Exception? ex = Record.Exception(() => sim.ApplyIntactBitmask(payload));
            Assert.Null(ex);
            Assert.True(sim.CountAliveCells() >= 0 && sim.CountAliveCells() <= 363);
        }
    }
}
