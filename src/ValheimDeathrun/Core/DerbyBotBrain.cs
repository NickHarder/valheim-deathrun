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
    /// Tactical output produced by DerbyBotBrain for a single Runic Spleef bot tick.
    /// </summary>
    public sealed class SpleefBotDecision
    {
        public int TargetRow { get; set; }
        public int TargetCol { get; set; }
        public bool ShouldChisel { get; set; }
        public int ChiselTier { get; set; }
        public int ChiselRow { get; set; }
        public int ChiselCol { get; set; }
        public bool ShouldClutchBasaltSave { get; set; }
        public float BestTileScore { get; set; }
    }

    /// <summary>
    /// Rival or holder snapshot supplied to DerbyBotBrain for Hot Potato chase/flee steering.
    /// </summary>
    public sealed class HotPotatoRivalSample
    {
        public string PeerId { get; set; } = string.Empty;
        public int Tier { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public int Row { get; set; }
        public int Col { get; set; }
        public bool IsHolder { get; set; }
    }

    /// <summary>
    /// Tactical output produced by DerbyBotBrain for a single Hot Potato bot tick.
    /// </summary>
    public sealed class HotPotatoBotDecision
    {
        public int TargetRow { get; set; }
        public int TargetCol { get; set; }
        public bool ShouldPassCore { get; set; }
        public string PassTargetPeerId { get; set; } = string.Empty;
        public bool ShouldSmokeJuke { get; set; }
        public float JukeDirX { get; set; }
        public float JukeDirZ { get; set; }
        public bool ShouldJumpGap { get; set; }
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
        public const int SpleefBfsSteps = 4;
        public const float SpleefDecayDangerNumerator = 400.0f;
        public const float SpleefIslandSizeBonus = 12.0f;
        public const float HotPotatoPassEngageMeters = 3.9f;
        public const float HotPotatoJukeTriggerMeters = 5.5f;
        public const float GlacierArchipelagoMaxJumpDistMeters = 9.5f;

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
            bool isVoronoi = IsVoronoiArchipelagoTier(grid, tier);
            if (isVoronoi && (startCell == null || startCell.IsDestroyed))
            {
                // Bot over ocean gap / crumbled floe: seed BFS with intact Voronoi floes within 1-hop jump reach
                float refX = startCell != null ? startCell.WorldX : 0f;
                float refZ = startCell != null ? startCell.WorldZ : 0f;
                float maxJumpSq = GlacierArchipelagoMaxJumpDistMeters * GlacierArchipelagoMaxJumpDistMeters;
                IReadOnlyList<GlacierArchipelagoMath.GlacierFloeSpec> floes = GlacierArchipelagoMath.ArchipelagoFloes;
                for (int i = 0; i < floes.Count; i++)
                {
                    int nr = floes[i].Row;
                    int nc = floes[i].Col;
                    if (!grid.IsInBounds(tier, nr, nc) || visited[nr, nc])
                    {
                        continue;
                    }

                    DerbyGridCell neighbor = grid.GetCell(tier, nr, nc);
                    if (neighbor == null || neighbor.IsDestroyed)
                    {
                        continue;
                    }

                    float dx = neighbor.WorldX - refX;
                    float dz = neighbor.WorldZ - refZ;
                    if (((dx * dx) + (dz * dz)) <= maxJumpSq)
                    {
                        visited[nr, nc] = true;
                        int nextEncoded = (nr * cols) + nc;
                        frontierCoords.Add(nextEncoded);
                        frontierSteps.Add(1);
                        reachable.Add(nextEncoded);
                    }
                }
            }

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

                if (isVoronoi)
                {
                    DerbyGridCell curCell = grid.GetCell(tier, r, c);
                    if (curCell == null)
                    {
                        continue;
                    }

                    IReadOnlyList<GlacierArchipelagoMath.GlacierFloeSpec> floes = GlacierArchipelagoMath.ArchipelagoFloes;
                    for (int i = 0; i < floes.Count; i++)
                    {
                        int nr = floes[i].Row;
                        int nc = floes[i].Col;
                        if (!grid.IsInBounds(tier, nr, nc) || visited[nr, nc])
                        {
                            continue;
                        }

                        DerbyGridCell neighbor = grid.GetCell(tier, nr, nc);
                        if (neighbor == null || neighbor.IsDestroyed || !AreVoronoiFloesJumpConnected(curCell, neighbor))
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
                else
                {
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
            return EvaluateClutchBasaltSave(
                isCurrentTileIntact,
                botTier,
                basaltAvailable,
                randomRoll01,
                isGlacierArchipelago: false);
        }

        public static bool EvaluateClutchBasaltSave(
            bool isCurrentTileIntact,
            int botTier,
            bool basaltAvailable,
            double randomRoll01,
            bool isGlacierArchipelago)
        {
            bool eligibleTier = botTier >= 2 || (isGlacierArchipelago && botTier == 0);
            if (isCurrentTileIntact || !basaltAvailable || !eligibleTier)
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
            IReadOnlyList<DerbyRivalSample> rivals,
            int botPersonalitySeed = 0)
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
                _rng.NextDouble(),
                botPersonalitySeed);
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
            double clutchRoll01,
            int botPersonalitySeed = 0)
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
            decision.ShouldClutchBasaltSave = EvaluateClutchBasaltSave(
                currentIntact,
                botTier,
                basaltAvailable,
                clutchRoll01,
                grid.IsGlacierArchipelago);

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
                    - (CenterDistancePenalty * distFromCenter)
                    + ComputePersonalityTileBias(botPersonalitySeed, r, c);

                // Anti-stacking rival occupancy & crowding penalty so Derby skaters spread across safe tiles
                if (rivals != null)
                {
                    for (int rv = 0; rv < rivals.Count; rv++)
                    {
                        DerbyRivalSample rival = rivals[rv];
                        if (rival == null || rival.Tier != botTier)
                        {
                            continue;
                        }

                        if (rival.Row == r && rival.Col == c)
                        {
                            score -= 22.0f;
                        }
                        else if (Math.Abs(rival.Row - r) + Math.Abs(rival.Col - c) == 1)
                        {
                            score -= 9.0f;
                        }
                    }
                }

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
            else if (IsVoronoiArchipelagoTier(grid, botTier) && currentIntact)
            {
                ResolveVoronoiFirstHopTarget(grid, safeRow, safeCol, decision.TargetRow, decision.TargetCol, out int hopR, out int hopC);
                decision.TargetRow = hopR;
                decision.TargetCol = hopC;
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

        /// <summary>
        /// Computes connected-component safe island sizes across intact non-decaying tiles
        /// using List&lt;int&gt; + integer read cursor BFS (ZERO Queue&lt;T&gt;).
        /// </summary>
        public static int[,] ComputeConnectedSafeIslandSizes(
            DerbyGridSimulation grid,
            int tier,
            float[,] decayRemainingMap)
        {
            int rows = grid != null ? grid.Rows : GridSize;
            int cols = grid != null ? grid.Cols : GridSize;
            var sizes = new int[rows, cols];
            if (grid == null || tier < 0 || tier >= grid.Tiers)
            {
                return sizes;
            }

            var visited = new bool[rows, cols];
            var frontier = new List<int>(rows * cols);
            var component = new List<int>(rows * cols);
            bool isVoronoi = IsVoronoiArchipelagoTier(grid, tier);

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    if (visited[r, c] || !IsSafeSpleefTile(grid, tier, r, c, decayRemainingMap))
                    {
                        continue;
                    }

                    frontier.Clear();
                    component.Clear();
                    visited[r, c] = true;
                    int startEncoded = (r * cols) + c;
                    frontier.Add(startEncoded);
                    component.Add(startEncoded);

                    int cursor = 0;
                    while (cursor < frontier.Count)
                    {
                        int cur = frontier[cursor++];
                        int cr = cur / cols;
                        int cc = cur % cols;

                        if (isVoronoi)
                        {
                            DerbyGridCell curCell = grid.GetCell(tier, cr, cc);
                            if (curCell == null)
                            {
                                continue;
                            }

                            IReadOnlyList<GlacierArchipelagoMath.GlacierFloeSpec> floes = GlacierArchipelagoMath.ArchipelagoFloes;
                            for (int i = 0; i < floes.Count; i++)
                            {
                                int nr = floes[i].Row;
                                int nc = floes[i].Col;
                                if (!grid.IsInBounds(tier, nr, nc) || visited[nr, nc])
                                {
                                    continue;
                                }

                                if (!IsSafeSpleefTile(grid, tier, nr, nc, decayRemainingMap))
                                {
                                    continue;
                                }

                                DerbyGridCell nextCell = grid.GetCell(tier, nr, nc);
                                if (!AreVoronoiFloesJumpConnected(curCell, nextCell))
                                {
                                    continue;
                                }

                                visited[nr, nc] = true;
                                int nextEncoded = (nr * cols) + nc;
                                frontier.Add(nextEncoded);
                                component.Add(nextEncoded);
                            }
                        }
                        else
                        {
                            for (int dir = 0; dir < 4; dir++)
                            {
                                int nr = cr + CardinalDRow[dir];
                                int nc = cc + CardinalDCol[dir];
                                if (nr < 0 || nr >= rows || nc < 0 || nc >= cols || visited[nr, nc])
                                {
                                    continue;
                                }

                                if (!IsSafeSpleefTile(grid, tier, nr, nc, decayRemainingMap))
                                {
                                    continue;
                                }

                                visited[nr, nc] = true;
                                int nextEncoded = (nr * cols) + nc;
                                frontier.Add(nextEncoded);
                                component.Add(nextEncoded);
                            }
                        }
                    }

                    int compSize = component.Count;
                    for (int i = 0; i < component.Count; i++)
                    {
                        int enc = component[i];
                        sizes[enc / cols, enc % cols] = compSize;
                    }
                }
            }

            return sizes;
        }

        public SpleefBotDecision DecideRunicSpleef(
            DerbyGridSimulation grid,
            int botTier,
            int botRow,
            int botCol,
            bool chiselReady,
            bool basaltAvailable,
            float[,] decayRemainingMap,
            IReadOnlyList<DerbyRivalSample> rivals,
            int botPersonalitySeed = 0)
        {
            return DecideRunicSpleefWithClutchRoll(
                grid,
                botTier,
                botRow,
                botCol,
                chiselReady,
                basaltAvailable,
                decayRemainingMap,
                rivals,
                _rng.NextDouble(),
                botPersonalitySeed);
        }

        public SpleefBotDecision DecideRunicSpleefWithClutchRoll(
            DerbyGridSimulation grid,
            int botTier,
            int botRow,
            int botCol,
            bool chiselReady,
            bool basaltAvailable,
            float[,] decayRemainingMap,
            IReadOnlyList<DerbyRivalSample> rivals,
            double clutchRoll01,
            int botPersonalitySeed = 0)
        {
            int rows = grid != null ? grid.Rows : GridSize;
            int cols = grid != null ? grid.Cols : GridSize;
            int safeRow = ClampInt(botRow, 0, rows - 1);
            int safeCol = ClampInt(botCol, 0, cols - 1);

            var decision = new SpleefBotDecision
            {
                TargetRow = safeRow,
                TargetCol = safeCol,
                ChiselTier = botTier,
                BestTileScore = float.NegativeInfinity
            };

            if (grid == null || botTier < 0 || botTier >= grid.Tiers)
            {
                decision.BestTileScore = 0f;
                return decision;
            }

            var dangerMap = new float[rows, cols];
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    DerbyGridCell cell = grid.GetCell(botTier, r, c);
                    if (cell == null || cell.IsDestroyed)
                    {
                        dangerMap[r, c] = VoidDangerPenalty;
                    }
                    else if (decayRemainingMap != null &&
                             r < decayRemainingMap.GetLength(0) &&
                             c < decayRemainingMap.GetLength(1) &&
                             decayRemainingMap[r, c] > 0.001f)
                    {
                        float denom = Math.Max(0.1f, decayRemainingMap[r, c]);
                        dangerMap[r, c] = SpleefDecayDangerNumerator / denom;
                    }
                }
            }

            int[,] islandSizes = ComputeConnectedSafeIslandSizes(grid, botTier, decayRemainingMap);

            DerbyGridCell currentCell = grid.GetCell(botTier, safeRow, safeCol);
            bool currentIntact = currentCell != null && !currentCell.IsDestroyed;
            decision.ShouldClutchBasaltSave = EvaluateClutchBasaltSave(
                currentIntact,
                botTier,
                basaltAvailable,
                clutchRoll01,
                grid.IsGlacierArchipelago);

            List<int> candidates = FindReachableIntactTiles(grid, botTier, safeRow, safeCol, SpleefBfsSteps);
            if (candidates.Count == 0)
            {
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
            bool isVoronoi = IsVoronoiArchipelagoTier(grid, botTier);

            for (int i = 0; i < candidates.Count; i++)
            {
                int r = candidates[i] / cols;
                int c = candidates[i] % cols;

                int openSafeNeighbors = CountOpenSafeNeighbors(grid, botTier, r, c, dangerMap);
                int islandCap = Math.Min(islandSizes[r, c], 25);
                float dr = r - centerRow;
                float dc = c - centerCol;
                float distFromCenter = (float)Math.Sqrt((dr * dr) + (dc * dc));

                float score = -dangerMap[r, c]
                    + (SpleefIslandSizeBonus * islandCap)
                    + (OpenSafeNeighborBonus * openSafeNeighbors)
                    - (2.0f * distFromCenter)
                    + ComputePersonalityTileBias(botPersonalitySeed, r, c);

                // Strong rival anti-stacking penalty so Spleef bots never co-land and decay each other's floes
                if (rivals != null)
                {
                    DerbyGridCell candCell = isVoronoi ? grid.GetCell(botTier, r, c) : null;
                    for (int rv = 0; rv < rivals.Count; rv++)
                    {
                        DerbyRivalSample rival = rivals[rv];
                        if (rival == null || rival.Tier != botTier)
                        {
                            continue;
                        }

                        if (rival.Row == r && rival.Col == c)
                        {
                            score -= 48.0f;
                        }
                        else if (Math.Abs(rival.Row - r) + Math.Abs(rival.Col - c) == 1)
                        {
                            score -= 16.0f;
                        }
                        else if (isVoronoi && candCell != null && grid.IsInBounds(botTier, rival.Row, rival.Col))
                        {
                            DerbyGridCell rivalCell = grid.GetCell(botTier, rival.Row, rival.Col);
                            if (AreVoronoiFloesJumpConnected(candCell, rivalCell))
                            {
                                score -= 16.0f;
                            }
                        }
                    }
                }

                // Prefer moving off current tile when another safe tile is equally good (prevents camping decay)
                if (r == safeRow && c == safeCol)
                {
                    score -= 18.0f;
                }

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
            else if (isVoronoi && currentIntact)
            {
                // Step strictly 1 Voronoi hop at a time (<= 9.5m) so the bot never walks off its intact floe
                // attempting a multi-hop ocean crossing.
                ResolveVoronoiFirstHopTarget(grid, safeRow, safeCol, decision.TargetRow, decision.TargetCol, out int hopR, out int hopC);
                decision.TargetRow = hopR;
                decision.TargetCol = hopC;
            }

            // Tactical bridge chisel near rivals (without isolating self onto <= 2 cells)
            int minSelfIslandForChisel = isVoronoi ? 2 : 3;
            if (chiselReady && currentIntact && rivals != null && islandSizes[safeRow, safeCol] > minSelfIslandForChisel)
            {
                int bestChiselRow = -1;
                int bestChiselCol = -1;
                int bestNeighborTightness = int.MaxValue;

                if (isVoronoi && currentCell != null)
                {
                    float maxChiselDistSq = GlacierArchipelagoMaxJumpDistMeters * GlacierArchipelagoMaxJumpDistMeters;
                    for (int i = 0; i < rivals.Count; i++)
                    {
                        DerbyRivalSample rival = rivals[i];
                        if (rival == null || rival.Tier != botTier || !grid.IsInBounds(botTier, rival.Row, rival.Col))
                        {
                            continue;
                        }

                        DerbyGridCell rivalCell = grid.GetCell(botTier, rival.Row, rival.Col);
                        if (rivalCell == null || rivalCell.IsDestroyed)
                        {
                            continue;
                        }

                        if ((rival.Row == safeRow && rival.Col == safeCol) ||
                            (rival.Row == decision.TargetRow && rival.Col == decision.TargetCol))
                        {
                            continue;
                        }

                        float dx = rivalCell.WorldX - currentCell.WorldX;
                        float dz = rivalCell.WorldZ - currentCell.WorldZ;
                        if (((dx * dx) + (dz * dz)) > maxChiselDistSq)
                        {
                            continue;
                        }

                        int intactNeighbors = CountIntactNeighbors(grid, botTier, rival.Row, rival.Col);
                        if (intactNeighbors < bestNeighborTightness)
                        {
                            bestNeighborTightness = intactNeighbors;
                            bestChiselRow = rival.Row;
                            bestChiselCol = rival.Col;
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < rivals.Count; i++)
                    {
                        DerbyRivalSample rival = rivals[i];
                        if (rival == null || rival.Tier != botTier)
                        {
                            continue;
                        }

                        int rivalDist = Math.Abs(rival.Row - safeRow) + Math.Abs(rival.Col - safeCol);
                        if (rivalDist > 3)
                        {
                            continue;
                        }

                        // Candidate tiles: rival's own tile or adjacent tiles within 2 steps of bot
                        for (int dir = -1; dir < 4; dir++)
                        {
                            int tr = dir < 0 ? rival.Row : rival.Row + CardinalDRow[dir];
                            int tc = dir < 0 ? rival.Col : rival.Col + CardinalDCol[dir];
                            if (!grid.IsInBounds(botTier, tr, tc))
                            {
                                continue;
                            }

                            if ((tr == safeRow && tc == safeCol) || (tr == decision.TargetRow && tc == decision.TargetCol))
                            {
                                continue;
                            }

                            int botToTarget = Math.Abs(tr - safeRow) + Math.Abs(tc - safeCol);
                            if (botToTarget > 2)
                            {
                                continue;
                            }

                            DerbyGridCell targetCell = grid.GetCell(botTier, tr, tc);
                            if (targetCell == null || targetCell.IsDestroyed)
                            {
                                continue;
                            }

                            int intactNeighbors = CountIntactNeighbors(grid, botTier, tr, tc);
                            if (intactNeighbors < bestNeighborTightness)
                            {
                                bestNeighborTightness = intactNeighbors;
                                bestChiselRow = tr;
                                bestChiselCol = tc;
                            }
                        }
                    }
                }

                if (bestChiselRow >= 0 && bestChiselCol >= 0)
                {
                    decision.ShouldChisel = true;
                    decision.ChiselTier = botTier;
                    decision.ChiselRow = bestChiselRow;
                    decision.ChiselCol = bestChiselCol;
                }
            }

            return decision;
        }

        /// <summary>
        /// Pure-C# Hot Potato steering solver (holder chases nearest valid non-holder &amp; jumps gaps;
        /// clean runner maximizes separation from holders and triggers Smoke Juke when safe).
        /// Strictly uses List&lt;int&gt; cursor BFS (ZERO Queue&lt;T&gt;).
        /// </summary>
        public HotPotatoBotDecision DecideHotPotato(
            DerbyGridSimulation grid,
            int botTier,
            int botRow,
            int botCol,
            float botX,
            float botZ,
            bool isHolder,
            string lastPasserPeerId,
            float passBackImmunitySec,
            bool smokeJukeAvailable,
            IReadOnlyList<HotPotatoRivalSample> participants,
            int botPersonalitySeed = 0)
        {
            int rows = grid != null ? grid.Rows : GridSize;
            int cols = grid != null ? grid.Cols : GridSize;
            int safeRow = ClampInt(botRow, 0, rows - 1);
            int safeCol = ClampInt(botCol, 0, cols - 1);

            var decision = new HotPotatoBotDecision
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

            List<int> candidates = FindReachableIntactTiles(grid, botTier, safeRow, safeCol, SpleefBfsSteps);
            if (candidates.Count == 0)
            {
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

            if (isHolder)
            {
                HotPotatoRivalSample bestTarget = null;
                HotPotatoRivalSample immuneFallback = null;
                float bestTargetDistSq = float.MaxValue;
                float fallbackDistSq = float.MaxValue;

                if (participants != null)
                {
                    for (int i = 0; i < participants.Count; i++)
                    {
                        HotPotatoRivalSample p = participants[i];
                        if (p == null || p.IsHolder || p.Tier != botTier)
                        {
                            continue;
                        }

                        float dx = p.X - botX;
                        float dz = p.Z - botZ;
                        float dSq = (dx * dx) + (dz * dz);

                        bool isImmune = passBackImmunitySec > 0.05f &&
                                        !string.IsNullOrEmpty(lastPasserPeerId) &&
                                        DeathrunPeerIdHelper.AreSamePeer(p.PeerId, lastPasserPeerId);

                        if (isImmune)
                        {
                            if (dSq < fallbackDistSq)
                            {
                                fallbackDistSq = dSq;
                                immuneFallback = p;
                            }
                        }
                        else if (dSq < bestTargetDistSq)
                        {
                            bestTargetDistSq = dSq;
                            bestTarget = p;
                        }
                    }
                }

                HotPotatoRivalSample chaseTarget = bestTarget ?? immuneFallback;
                if (bestTarget != null && bestTargetDistSq <= (HotPotatoPassEngageMeters * HotPotatoPassEngageMeters))
                {
                    decision.ShouldPassCore = true;
                    decision.PassTargetPeerId = bestTarget.PeerId;
                }

                if (chaseTarget != null)
                {
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        int r = candidates[i] / cols;
                        int c = candidates[i] % cols;
                        float dr = r - chaseTarget.Row;
                        float dc = c - chaseTarget.Col;
                        float distToPrey = (float)Math.Sqrt((dr * dr) + (dc * dc));
                        int intactNeighbors = CountIntactNeighbors(grid, botTier, r, c);
                        float score = (-distToPrey * 14.0f) + (intactNeighbors * 2.0f)
                            + ComputePersonalityTileBias(botPersonalitySeed, r, c);

                        // Multi-holder pincer/flanking penalty: avoid chasing along another holder's exact vector
                        if (participants != null)
                        {
                            for (int h = 0; h < participants.Count; h++)
                            {
                                HotPotatoRivalSample otherHolder = participants[h];
                                if (otherHolder == null || !otherHolder.IsHolder || otherHolder.Tier != botTier)
                                {
                                    continue;
                                }

                                float ohR = otherHolder.Row - chaseTarget.Row;
                                float ohC = otherHolder.Col - chaseTarget.Col;
                                float ohLen = (float)Math.Sqrt((ohR * ohR) + (ohC * ohC));
                                if (ohLen > 0.1f && distToPrey > 0.1f)
                                {
                                    float alignDot = ((ohR * dr) + (ohC * dc)) / (ohLen * distToPrey);
                                    if (alignDot > 0.35f)
                                    {
                                        score -= alignDot * 16.0f;
                                    }
                                }

                                float drH = r - otherHolder.Row;
                                float dcH = c - otherHolder.Col;
                                float distToOtherHolder = (float)Math.Sqrt((drH * drH) + (dcH * dcH));
                                if (distToOtherHolder < 2.0f)
                                {
                                    score -= (2.0f - distToOtherHolder) * 7.0f;
                                }
                            }
                        }

                        if (score > decision.BestTileScore)
                        {
                            decision.BestTileScore = score;
                            decision.TargetRow = r;
                            decision.TargetCol = c;
                        }
                    }

                    // Check if jumping a single carved void tile bridges directly toward prey (non-Voronoi grids)
                    if (IsVoronoiArchipelagoTier(grid, botTier))
                    {
                        DerbyGridCell startCell = grid.GetCell(botTier, safeRow, safeCol);
                        if (startCell != null && !startCell.IsDestroyed)
                        {
                            ResolveVoronoiFirstHopTarget(grid, safeRow, safeCol, decision.TargetRow, decision.TargetCol, out int hopR, out int hopC);
                            decision.TargetRow = hopR;
                            decision.TargetCol = hopC;
                        }
                    }
                    else
                    {
                        int stepR = Math.Sign(chaseTarget.Row - safeRow);
                        int stepC = Math.Sign(chaseTarget.Col - safeCol);
                        if (stepR != 0 || stepC != 0)
                        {
                            int midR = safeRow + stepR;
                            int midC = safeCol + stepC;
                            int landR = safeRow + (stepR * 2);
                            int landC = safeCol + (stepC * 2);
                            if (grid.IsInBounds(botTier, midR, midC) && grid.IsInBounds(botTier, landR, landC))
                            {
                                DerbyGridCell midCell = grid.GetCell(botTier, midR, midC);
                                DerbyGridCell landCell = grid.GetCell(botTier, landR, landC);
                                if (midCell != null && midCell.IsDestroyed && landCell != null && !landCell.IsDestroyed)
                                {
                                    decision.ShouldJumpGap = true;
                                    decision.TargetRow = landR;
                                    decision.TargetCol = landC;
                                }
                            }
                        }
                    }
                }
                else
                {
                    PickSafestFallbackTile(grid, botTier, candidates, cols, centerRow, centerCol, decision);
                }

                return decision;
            }

            // Clean runner: maximize distance from all active holders while staying on intact tiles
            float nearestHolderDistSq = float.MaxValue;
            HotPotatoRivalSample nearestHolder = null;
            if (participants != null)
            {
                for (int i = 0; i < participants.Count; i++)
                {
                    HotPotatoRivalSample p = participants[i];
                    if (p == null || !p.IsHolder || p.Tier != botTier)
                    {
                        continue;
                    }

                    float dx = p.X - botX;
                    float dz = p.Z - botZ;
                    float dSq = (dx * dx) + (dz * dz);
                    if (dSq < nearestHolderDistSq)
                    {
                        nearestHolderDistSq = dSq;
                        nearestHolder = p;
                    }
                }
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                int r = candidates[i] / cols;
                int c = candidates[i] % cols;
                DerbyGridCell cell = grid.GetCell(botTier, r, c);
                if (cell == null || cell.IsDestroyed)
                {
                    continue;
                }

                float minHolderTileDist = 12.0f;
                if (participants != null)
                {
                    for (int h = 0; h < participants.Count; h++)
                    {
                        HotPotatoRivalSample holder = participants[h];
                        if (holder == null || !holder.IsHolder || holder.Tier != botTier)
                        {
                            continue;
                        }

                        float dr = r - holder.Row;
                        float dc = c - holder.Col;
                        float d = (float)Math.Sqrt((dr * dr) + (dc * dc));
                        if (d < minHolderTileDist)
                        {
                            minHolderTileDist = d;
                        }
                    }
                }

                int openNeighbors = CountIntactNeighbors(grid, botTier, r, c);
                float cr = r - centerRow;
                float cc = c - centerCol;
                float centerDist = (float)Math.Sqrt((cr * cr) + (cc * cc));
                float score = (minHolderTileDist * 14.0f) + (openNeighbors * 6.0f) - (centerDist * 1.5f)
                    + ComputePersonalityTileBias(botPersonalitySeed, r, c);

                // Clean-runner anti-stacking: scatter across distinct corners/islands instead of clumping
                if (participants != null)
                {
                    for (int rv = 0; rv < participants.Count; rv++)
                    {
                        HotPotatoRivalSample other = participants[rv];
                        if (other == null || other.IsHolder || other.Tier != botTier)
                        {
                            continue;
                        }

                        float ndr = r - other.Row;
                        float ndc = c - other.Col;
                        float nonHolderDist = (float)Math.Sqrt((ndr * ndr) + (ndc * ndc));
                        score -= 24.0f / (1.0f + nonHolderDist);
                    }
                }

                if (score > decision.BestTileScore)
                {
                    decision.BestTileScore = score;
                    decision.TargetRow = r;
                    decision.TargetCol = c;
                }
            }

            if (float.IsNegativeInfinity(decision.BestTileScore))
            {
                PickSafestFallbackTile(grid, botTier, candidates, cols, centerRow, centerCol, decision);
            }
            else if (IsVoronoiArchipelagoTier(grid, botTier))
            {
                DerbyGridCell startCell = grid.GetCell(botTier, safeRow, safeCol);
                if (startCell != null && !startCell.IsDestroyed)
                {
                    ResolveVoronoiFirstHopTarget(grid, safeRow, safeCol, decision.TargetRow, decision.TargetCol, out int hopR, out int hopC);
                    decision.TargetRow = hopR;
                    decision.TargetCol = hopC;
                }
            }

            // Trigger Smoke Juke when a holder closes within 5.5m AND landing cell ahead is intact
            if (smokeJukeAvailable &&
                nearestHolder != null &&
                nearestHolderDistSq <= (HotPotatoJukeTriggerMeters * HotPotatoJukeTriggerMeters))
            {
                float awayX = botX - nearestHolder.X;
                float awayZ = botZ - nearestHolder.Z;
                float mag = (float)Math.Sqrt((awayX * awayX) + (awayZ * awayZ));
                if (mag > 0.05f)
                {
                    awayX /= mag;
                    awayZ /= mag;
                    bool safeLanding;
                    if (IsVoronoiArchipelagoTier(grid, botTier))
                    {
                        DerbyGridCell refCell = grid.GetCell(botTier, safeRow, safeCol);
                        float refY = refCell != null ? refCell.WorldY : DeathrunGroundedMath.SpleefTopTierWaterLevelY;
                        safeLanding = grid.TryGetCellAtWorldPos(
                            botX + (awayX * 4.5f),
                            refY,
                            botZ + (awayZ * 4.5f),
                            out DerbyGridCell landCell,
                            intactOnly: true) && landCell != null;
                    }
                    else
                    {
                        int landCol = ClampInt(safeCol + (int)Math.Round(awayX * 1.5f), 0, cols - 1);
                        int landRow = ClampInt(safeRow + (int)Math.Round(awayZ * 1.5f), 0, rows - 1);
                        DerbyGridCell landCell = grid.GetCell(botTier, landRow, landCol);
                        safeLanding = landCell != null && !landCell.IsDestroyed;
                    }

                    if (safeLanding)
                    {
                        decision.ShouldSmokeJuke = true;
                        decision.JukeDirX = awayX;
                        decision.JukeDirZ = awayZ;
                    }
                }
            }

            return decision;
        }

        private static void PickSafestFallbackTile(
            DerbyGridSimulation grid,
            int tier,
            List<int> candidates,
            int cols,
            float centerRow,
            float centerCol,
            HotPotatoBotDecision decision)
        {
            for (int i = 0; i < candidates.Count; i++)
            {
                int r = candidates[i] / cols;
                int c = candidates[i] % cols;
                int openNeighbors = CountIntactNeighbors(grid, tier, r, c);
                float dr = r - centerRow;
                float dc = c - centerCol;
                float centerDist = (float)Math.Sqrt((dr * dr) + (dc * dc));
                float score = (openNeighbors * 6.0f) - (centerDist * 2.0f);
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
        }

        private static bool IsSafeSpleefTile(
            DerbyGridSimulation grid,
            int tier,
            int row,
            int col,
            float[,] decayRemainingMap)
        {
            DerbyGridCell cell = grid.GetCell(tier, row, col);
            if (cell == null || cell.IsDestroyed)
            {
                return false;
            }

            if (decayRemainingMap != null &&
                row < decayRemainingMap.GetLength(0) &&
                col < decayRemainingMap.GetLength(1) &&
                decayRemainingMap[row, col] > 0.001f)
            {
                return false;
            }

            return true;
        }

        private static bool IsVoronoiArchipelagoTier(DerbyGridSimulation grid, int tier)
        {
            return grid != null && grid.IsGlacierArchipelago && tier == 0;
        }

        private static bool AreVoronoiFloesJumpConnected(DerbyGridCell a, DerbyGridCell b)
        {
            if (a == null || b == null || (a.Row == b.Row && a.Col == b.Col))
            {
                return false;
            }

            float dx = a.WorldX - b.WorldX;
            float dz = a.WorldZ - b.WorldZ;
            return ((dx * dx) + (dz * dz)) <= (GlacierArchipelagoMaxJumpDistMeters * GlacierArchipelagoMaxJumpDistMeters);
        }

        /// <summary>
        /// Traces the shortest intact Voronoi jump path from (startRow, startCol) to (destRow, destCol)
        /// using List&lt;int&gt; cursor BFS (ZERO Queue&lt;T&gt;) and returns the immediate 1-hop intact neighbor floe
        /// within &lt;= 9.5m. Falls back to staying on (startRow, startCol) if dest is unreachable by safe hops.
        /// </summary>
        private static void ResolveVoronoiFirstHopTarget(
            DerbyGridSimulation grid,
            int startRow,
            int startCol,
            int destRow,
            int destCol,
            out int hopRow,
            out int hopCol)
        {
            hopRow = startRow;
            hopCol = startCol;
            if (grid == null || (startRow == destRow && startCol == destCol))
            {
                return;
            }

            DerbyGridCell startCell = grid.GetCell(0, startRow, startCol);
            DerbyGridCell destCell = grid.GetCell(0, destRow, destCol);
            if (startCell == null || destCell == null || destCell.IsDestroyed)
            {
                return;
            }

            if (AreVoronoiFloesJumpConnected(startCell, destCell))
            {
                hopRow = destRow;
                hopCol = destCol;
                return;
            }

            int rows = grid.Rows;
            int cols = grid.Cols;
            int startEnc = (startRow * cols) + startCol;
            int destEnc = (destRow * cols) + destCol;

            var visited = new bool[rows, cols];
            var parent = new int[rows * cols];
            for (int i = 0; i < parent.Length; i++)
            {
                parent[i] = -1;
            }

            var frontier = new List<int>(32);
            visited[startRow, startCol] = true;
            frontier.Add(startEnc);

            int cursor = 0;
            bool found = false;
            IReadOnlyList<GlacierArchipelagoMath.GlacierFloeSpec> floes = GlacierArchipelagoMath.ArchipelagoFloes;

            while (cursor < frontier.Count)
            {
                int curEnc = frontier[cursor++];
                if (curEnc == destEnc)
                {
                    found = true;
                    break;
                }

                DerbyGridCell curCell = grid.GetCell(0, curEnc / cols, curEnc % cols);
                if (curCell == null)
                {
                    continue;
                }

                for (int i = 0; i < floes.Count; i++)
                {
                    int nr = floes[i].Row;
                    int nc = floes[i].Col;
                    if (!grid.IsInBounds(0, nr, nc) || visited[nr, nc])
                    {
                        continue;
                    }

                    DerbyGridCell nextCell = grid.GetCell(0, nr, nc);
                    if (nextCell == null || nextCell.IsDestroyed || !AreVoronoiFloesJumpConnected(curCell, nextCell))
                    {
                        continue;
                    }

                    visited[nr, nc] = true;
                    int nextEnc = (nr * cols) + nc;
                    parent[nextEnc] = curEnc;
                    frontier.Add(nextEnc);
                }
            }

            if (!found)
            {
                return;
            }

            int walk = destEnc;
            int safety = 0;
            while (parent[walk] >= 0 && parent[walk] != startEnc && safety++ < 32)
            {
                walk = parent[walk];
            }

            if (parent[walk] == startEnc)
            {
                hopRow = walk / cols;
                hopCol = walk % cols;
            }
        }

        private static int CountIntactNeighbors(
            DerbyGridSimulation grid,
            int tier,
            int row,
            int col)
        {
            if (IsVoronoiArchipelagoTier(grid, tier))
            {
                DerbyGridCell originCell = grid.GetCell(tier, row, col);
                if (originCell == null)
                {
                    return 0;
                }

                int voronoiCount = 0;
                IReadOnlyList<GlacierArchipelagoMath.GlacierFloeSpec> floes = GlacierArchipelagoMath.ArchipelagoFloes;
                for (int i = 0; i < floes.Count; i++)
                {
                    DerbyGridCell candidate = grid.GetCell(tier, floes[i].Row, floes[i].Col);
                    if (candidate != null && !candidate.IsDestroyed && AreVoronoiFloesJumpConnected(originCell, candidate))
                    {
                        voronoiCount++;
                    }
                }

                return voronoiCount;
            }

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
                if (cell != null && !cell.IsDestroyed)
                {
                    count++;
                }
            }

            return count;
        }

        private static int CountOpenSafeNeighbors(
            DerbyGridSimulation grid,
            int tier,
            int row,
            int col,
            float[,] dangerMap)
        {
            if (IsVoronoiArchipelagoTier(grid, tier))
            {
                DerbyGridCell originCell = grid.GetCell(tier, row, col);
                if (originCell == null)
                {
                    return 0;
                }

                int voronoiCount = 0;
                IReadOnlyList<GlacierArchipelagoMath.GlacierFloeSpec> floes = GlacierArchipelagoMath.ArchipelagoFloes;
                for (int i = 0; i < floes.Count; i++)
                {
                    int nr = floes[i].Row;
                    int nc = floes[i].Col;
                    DerbyGridCell candidate = grid.GetCell(tier, nr, nc);
                    if (candidate != null &&
                        !candidate.IsDestroyed &&
                        dangerMap[nr, nc] <= 0.001f &&
                        AreVoronoiFloesJumpConnected(originCell, candidate))
                    {
                        voronoiCount++;
                    }
                }

                return voronoiCount;
            }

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

        private static float ComputePersonalityTileBias(int botPersonalitySeed, int row, int col)
        {
            if (botPersonalitySeed == 0)
            {
                return 0f;
            }

            unchecked
            {
                uint h = (uint)((botPersonalitySeed * 374761393) ^ (row * 668265263) ^ (col * 2147483647));
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= (h >> 16);
                return (((h & 0xFFFFu) / 65535f) * 3.6f) - 1.8f;
            }
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
