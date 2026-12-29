using System;
using System.Collections.Generic;

namespace ValheimDeathrun.Core
{
    /// <summary>
    /// Active MelonBomb snapshot supplied to DerbyBotBrain for danger heatmap generation.
    /// </summary>
    public sealed class DerbyActiveBombSample
    {
        public int Tier { get; set; }
        public int Row { get; set; }
        public int Col { get; set; }
        public int BlastRange { get; set; } = 2;
        public float FuseRemainingSec { get; set; } = 2.0f;
    }

    /// <summary>
    /// Active powerup pickup snapshot supplied to DerbyBotBrain.
    /// </summary>
    public sealed class DerbyPowerupSample
    {
        public int Tier { get; set; }
        public int Row { get; set; }
        public int Col { get; set; }
        public DerbyPowerupType Type { get; set; }
    }

    /// <summary>
    /// Rival Derby Skater snapshot supplied to DerbyBotBrain.
    /// </summary>
    public sealed class DerbyRivalSample
    {
        public int Tier { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public int Row { get; set; }
        public int Col { get; set; }
    }

    /// <summary>
    /// Tactical output produced by DerbyBotBrain for a single Knockback Derby bot tick.
    /// </summary>
    public sealed class DerbyBotDecision
    {
        public int TargetRow { get; set; }
        public int TargetCol { get; set; }
        public bool ShouldPlaceBomb { get; set; }
        public bool ShouldSwingSledge { get; set; }
        public bool ShouldClutchBasaltSave { get; set; }
        public float BestTileScore { get; set; }
    }

    /// <summary>
    /// Pure-C# AI 2.0 tactical solver for Ice-Skate &amp; Basalt Knockback Derby bots.
    /// Builds an 11x11 blast-lane danger heatmap, explores reachable tiles within 3 BFS steps
    /// using List&lt;int&gt; (NEVER Queue&lt;T&gt;), scores tiles by safety/powerup/open-neighbors/center-bias,
    /// verifies safe escape before dropping bombs, evaluates sledge knockback swings, and performs
    /// 65% clutch Tier-2 Basalt pad saves when knocked over the void.
    /// </summary>
    public sealed class DerbyBotBrain
    {
        public const int GridSize = DerbyGridSimulation.DefaultRows;
        public const float VoidDangerPenalty = 1000.0f;
        public const float BombDangerNumerator = 100.0f;
        public const float MinFuseDenominatorSec = 0.25f;
        public const float PowerupTileBonus = 45.0f;
        public const float OpenSafeNeighborBonus = 8.0f;
        public const float CenterDistancePenalty = 2.5f;
        public const float SledgeSwingRangeMeters = 2.6f;
        public const float ClutchBasaltSaveChance = 0.65f;
        public const int MaxBfsSteps = 3;

        private static readonly int[] CardinalDRow = { -1, 1, 0, 0 };
        private static readonly int[] CardinalDCol = { 0, 0, -1, 1 };

        private readonly Random _rng;

        public DerbyBotBrain(int randomSeed = 9001)
        {
            _rng = new Random(randomSeed);
        }

        public static float[,] BuildDangerHeatmap(
            DerbyGridSimulation grid,
            int tier,
            IReadOnlyList<DerbyActiveBombSample> activeBombs)
        {
            int rows = grid != null ? grid.Rows : GridSize;
            int cols = grid != null ? grid.Cols : GridSize;
            var map = new float[rows, cols];

            if (grid != null)
            {
                for (int r = 0; r < rows; r++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        DerbyGridCell cell = grid.GetCell(tier, r, c);
                        if (cell == null || cell.IsDestroyed)
                        {
                            map[r, c] = VoidDangerPenalty;
                        }
                    }
                }
            }

            if (activeBombs != null)
            {
                for (int i = 0; i < activeBombs.Count; i++)
                {
                    DerbyActiveBombSample bomb = activeBombs[i];
                    if (bomb == null || bomb.Tier != tier)
                    {
                        continue;
                    }

                    PaintBombCrossDanger(map, rows, cols, bomb.Row, bomb.Col, bomb.BlastRange, bomb.FuseRemainingSec);
                }
            }

            return map;
        }

        public static void PaintBombCrossDanger(
            float[,] dangerMap,
            int rows,
            int cols,
            int bombRow,
            int bombCol,
            int blastRange,
            float fuseRemainingSec)
        {
            if (dangerMap == null)
            {
                return;
            }

            float denom = Math.Max(MinFuseDenominatorSec, float.IsNaN(fuseRemainingSec) ? MinFuseDenominatorSec : fuseRemainingSec);
            float weight = BombDangerNumerator / denom;
            int range = Math.Max(1, blastRange);

            if (bombRow >= 0 && bombRow < rows && bombCol >= 0 && bombCol < cols)
            {
                dangerMap[bombRow, bombCol] += weight;
            }

            for (int dir = 0; dir < 4; dir++)
            {
                for (int step = 1; step <= range; step++)
                {
                    int nr = bombRow + (CardinalDRow[dir] * step);
                    int nc = bombCol + (CardinalDCol[dir] * step);
                    if (nr < 0 || nr >= rows || nc < 0 || nc >= cols)
                    {
                        break;
                    }

                    dangerMap[nr, nc] += weight;
                }
            }
        }

        /// <summary>
        /// BFS over intact tiles within maxSteps using List&lt;int&gt; with an integer read cursor (ZERO Queue&lt;T&gt;).
        /// Returns encoded coordinates (row * cols + col).
        /// </summary>
        public static List<int> FindReachableIntactTiles(
            DerbyGridSimulation grid,
            int tier,
            int startRow,
            int startCol,
            int maxSteps = MaxBfsSteps)
        {
            var reachable = new List<int>(32);
            if (grid == null || tier < 0 || tier >= grid.Tiers)
            {
                return reachable;
            }

            int rows = grid.Rows;
            int cols = grid.Cols;
            int clampedRow = ClampInt(startRow, 0, rows - 1);
            int clampedCol = ClampInt(startCol, 0, cols - 1);

            var visited = new bool[rows, cols];
            var frontierCoords = new List<int>(64);
            var frontierSteps = new List<int>(64);

            visited[clampedRow, clampedCol] = true;
            frontierCoords.Add((clampedRow * cols) + clampedCol);
            frontierSteps.Add(0);

            DerbyGridCell startCell = grid.GetCell(tier, clampedRow, clampedCol);
            if (startCell != null && !startCell.IsDestroyed)
            {
                reachable.Add((clampedRow * cols) + clampedCol);
            }

            int cursor = 0;
            while (cursor < frontierCoords.Count)
            {
                int encoded = frontierCoords[cursor];
                int step = frontierSteps[cursor];
                cursor++;

                if (step >= maxSteps)
                {
                    continue;
                }

                int r = encoded / cols;
                int c = encoded % cols;

                for (int dir = 0; dir < 4; dir++)
                {
                    int nr = r + CardinalDRow[dir];
                    int nc = c + CardinalDCol[dir];
                    if (nr < 0 || nr >= rows || nc < 0 || nc >= cols || visited[nr, nc])
                    {
                        continue;
                    }

                    DerbyGridCell neighbor = grid.GetCell(tier, nr, nc);
                    if (neighbor == null || neighbor.IsDestroyed)
                    {
                        continue;
                    }

                    visited[nr, nc] = true;
                    int nextEncoded = (nr * cols) + nc;
                    frontierCoords.Add(nextEncoded);
                    frontierSteps.Add(step + 1);
                    reachable.Add(nextEncoded);
                }
            }

            return reachable;
        }

        public static bool HasSafeEscapeAfterProspectiveBomb(
            DerbyGridSimulation grid,
            int tier,
            int botRow,
            int botCol,
            int bombBlastRange,
            float[,] currentDangerMap,
            float prospectiveFuseSec = 2.0f)
        {
            if (grid == null || currentDangerMap == null)
            {
                return false;
            }

            int rows = grid.Rows;
            int cols = grid.Cols;
            var simulatedDanger = new float[rows, cols];
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    simulatedDanger[r, c] = currentDangerMap[r, c];
                }
            }

            PaintBombCrossDanger(simulatedDanger, rows, cols, botRow, botCol, bombBlastRange, prospectiveFuseSec);

            List<int> reachable = FindReachableIntactTiles(grid, tier, botRow, botCol, MaxBfsSteps);
            for (int i = 0; i < reachable.Count; i++)
            {
                int r = reachable[i] / cols;
                int c = reachable[i] % cols;
                if (simulatedDanger[r, c] <= 0.001f)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool EvaluateClutchBasaltSave(
            bool isCurrentTileIntact,
            int botTier,
            bool basaltAvailable,
            double randomRoll01)
        {
            if (isCurrentTileIntact || !basaltAvailable || botTier < 2)
            {
                return false;
            }

            return randomRoll01 < ClutchBasaltSaveChance;
        }

        public DerbyBotDecision Decide(
            DerbyGridSimulation grid,
            int botTier,
            int botRow,
            int botCol,
            float botX,
            float botZ,
            int botBlastRange,
            bool canDropBomb,
            bool basaltAvailable,
            IReadOnlyList<DerbyActiveBombSample> activeBombs,
            IReadOnlyList<DerbyPowerupSample> powerups,
            IReadOnlyList<DerbyRivalSample> rivals)
        {
            return DecideWithClutchRoll(
                grid,
                botTier,
                botRow,
                botCol,
                botX,
                botZ,
                botBlastRange,
                canDropBomb,
                basaltAvailable,
                activeBombs,
                powerups,
                rivals,
                _rng.NextDouble());
        }

        public DerbyBotDecision DecideWithClutchRoll(
            DerbyGridSimulation grid,
            int botTier,
            int botRow,
            int botCol,
            float botX,
            float botZ,
            int botBlastRange,
            bool canDropBomb,
            bool basaltAvailable,
            IReadOnlyList<DerbyActiveBombSample> activeBombs,
            IReadOnlyList<DerbyPowerupSample> powerups,
            IReadOnlyList<DerbyRivalSample> rivals,
            double clutchRoll01)
        {
            int rows = grid != null ? grid.Rows : GridSize;
            int cols = grid != null ? grid.Cols : GridSize;
            int safeRow = ClampInt(botRow, 0, rows - 1);
            int safeCol = ClampInt(botCol, 0, cols - 1);

            var decision = new DerbyBotDecision
            {
                TargetRow = safeRow,
                TargetCol = safeCol,
                BestTileScore = float.NegativeInfinity
            };

            if (grid == null || botTier < 0 || botTier >= grid.Tiers)
            {
                decision.BestTileScore = 0f;
                return decision;
            }

            float[,] dangerMap = BuildDangerHeatmap(grid, botTier, activeBombs);

            DerbyGridCell currentCell = grid.GetCell(botTier, safeRow, safeCol);
            bool currentIntact = currentCell != null && !currentCell.IsDestroyed;
            decision.ShouldClutchBasaltSave = EvaluateClutchBasaltSave(currentIntact, botTier, basaltAvailable, clutchRoll01);

            var powerupGrid = new bool[rows, cols];
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    DerbyGridCell cell = grid.GetCell(botTier, r, c);
                    if (cell != null && cell.Powerup.HasValue)
                    {
                        powerupGrid[r, c] = true;
                    }
                }
            }

            if (powerups != null)
            {
                for (int i = 0; i < powerups.Count; i++)
                {
                    DerbyPowerupSample p = powerups[i];
                    if (p != null && p.Tier == botTier &&
                        p.Row >= 0 && p.Row < rows && p.Col >= 0 && p.Col < cols)
                    {
                        powerupGrid[p.Row, p.Col] = true;
                    }
                }
            }

            List<int> candidates = FindReachableIntactTiles(grid, botTier, safeRow, safeCol, MaxBfsSteps);
            if (candidates.Count == 0)
            {
                // Fallback: locate any intact tile on this tier so bot steers back toward solid ground
                for (int r = 0; r < rows; r++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        DerbyGridCell cell = grid.GetCell(botTier, r, c);
                        if (cell != null && !cell.IsDestroyed)
                        {
                            candidates.Add((r * cols) + c);
                        }
                    }
                }
            }

            float centerRow = (rows - 1) * 0.5f;
            float centerCol = (cols - 1) * 0.5f;

            for (int i = 0; i < candidates.Count; i++)
            {
                int r = candidates[i] / cols;
                int c = candidates[i] % cols;

                int openSafeNeighbors = CountOpenSafeNeighbors(grid, botTier, r, c, dangerMap);
                float dr = r - centerRow;
                float dc = c - centerCol;
                float distFromCenter = (float)Math.Sqrt((dr * dr) + (dc * dc));

                float score = -dangerMap[r, c]
                    + (powerupGrid[r, c] ? PowerupTileBonus : 0f)
                    + (OpenSafeNeighborBonus * openSafeNeighbors)
                    - (CenterDistancePenalty * distFromCenter);

                if (score > decision.BestTileScore)
                {
                    decision.BestTileScore = score;
                    decision.TargetRow = r;
                    decision.TargetCol = c;
                }
            }

            if (float.IsNegativeInfinity(decision.BestTileScore))
            {
                decision.BestTileScore = -VoidDangerPenalty;
            }

            // Evaluate sledge knockback swing and tactical bomb placement
            bool rivalInSledgeRange = false;
            bool rivalInBombThreatRange = false;
            float sledgeRangeSq = SledgeSwingRangeMeters * SledgeSwingRangeMeters;
            int bombEngageSteps = Math.Max(2, botBlastRange);

            if (rivals != null)
            {
                for (int i = 0; i < rivals.Count; i++)
                {
                    DerbyRivalSample rival = rivals[i];
                    if (rival == null || rival.Tier != botTier)
                    {
                        continue;
                    }

                    float dx = rival.X - botX;
                    float dz = rival.Z - botZ;
                    if (((dx * dx) + (dz * dz)) <= sledgeRangeSq)
                    {
                        rivalInSledgeRange = true;
                    }

                    int manhattan = Math.Abs(rival.Row - safeRow) + Math.Abs(rival.Col - safeCol);
                    if (manhattan <= bombEngageSteps)
                    {
                        rivalInBombThreatRange = true;
                    }
                }
            }

            decision.ShouldSwingSledge = rivalInSledgeRange;

            if (canDropBomb && currentIntact && dangerMap[safeRow, safeCol] <= 0.001f && rivalInBombThreatRange)
            {
                decision.ShouldPlaceBomb = HasSafeEscapeAfterProspectiveBomb(
                    grid,
                    botTier,
                    safeRow,
                    safeCol,
                    botBlastRange,
                    dangerMap);
            }

            return decision;
        }

        private static int CountOpenSafeNeighbors(
            DerbyGridSimulation grid,
            int tier,
            int row,
            int col,
            float[,] dangerMap)
        {
            int count = 0;
            for (int dir = 0; dir < 4; dir++)
            {
                int nr = row + CardinalDRow[dir];
                int nc = col + CardinalDCol[dir];
                if (!grid.IsInBounds(tier, nr, nc))
                {
                    continue;
                }

                DerbyGridCell cell = grid.GetCell(tier, nr, nc);
                if (cell != null && !cell.IsDestroyed && dangerMap[nr, nc] <= 0.001f)
                {
                    count++;
                }
            }

            return count;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
