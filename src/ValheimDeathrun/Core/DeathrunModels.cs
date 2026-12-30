using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ValheimDeathrun.Core
{
    /// <summary>
    /// Pure-C# 3D coordinate vector decoupled from UnityEngine.Vector3 for headless unit tests.
    /// </summary>
    public struct Vec3Data : IEquatable<Vec3Data>
    {
        public float X;
        public float Y;
        public float Z;

        public Vec3Data(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static Vec3Data Zero => new Vec3Data(0f, 0f, 0f);

        public static float Distance(Vec3Data a, Vec3Data b)
        {
            float dx = a.X - b.X;
            float dy = a.Y - b.Y;
            float dz = a.Z - b.Z;
            return (float)Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
        }

        public bool IsFinite()
        {
            return !float.IsNaN(X) && !float.IsInfinity(X) &&
                   !float.IsNaN(Y) && !float.IsInfinity(Y) &&
                   !float.IsNaN(Z) && !float.IsInfinity(Z);
        }

        public bool Equals(Vec3Data other)
        {
            return X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);
        }

        public override bool Equals(object obj)
        {
            return obj is Vec3Data other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = X.GetHashCode();
                hash = (hash * 397) ^ Y.GetHashCode();
                hash = (hash * 397) ^ Z.GetHashCode();
                return hash;
            }
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "({0:0.##}, {1:0.##}, {2:0.##})", X, Y, Z);
        }
    }

    public sealed class TrapStationDef
    {
        public string TrapId { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public TrapArchetype Archetype { get; set; } = TrapArchetype.DrawbridgeDrop;
        public Vec3Data LeverOffset { get; set; }
        public Vec3Data EffectOffset { get; set; }
        public float TriggerRadius { get; set; } = 4.5f;
        public float TelegraphSec { get; set; } = 0.5f;
        public float ActiveDurationSec { get; set; } = 4.0f;
        public float CooldownSec { get; set; } = 12.0f;
        public bool SingleUsePerRound { get; set; }
        public bool UseSnowRoller { get; set; }
    }

    public sealed class GrappleAnchorDef
    {
        public string AnchorId { get; set; } = string.Empty;
        public Vec3Data Offset { get; set; }
        public float PullForce { get; set; } = 18f;
        public float MaxLength { get; set; } = 24f;
    }

    public sealed class IceZoneDef
    {
        public Vec3Data CenterOffset { get; set; }
        public Vec3Data HalfExtents { get; set; }

        public bool Contains(Vec3Data localPos)
        {
            return Math.Abs(localPos.X - CenterOffset.X) <= HalfExtents.X &&
                   Math.Abs(localPos.Y - CenterOffset.Y) <= HalfExtents.Y &&
                   Math.Abs(localPos.Z - CenterOffset.Z) <= HalfExtents.Z;
        }
    }

    public sealed class CheckpointDef
    {
        public int CheckpointIndex { get; set; }
        public Vec3Data Offset { get; set; }
        public float Radius { get; set; } = 4.0f;
    }

    public sealed class CourseSidecarData
    {
        public string CourseName { get; set; } = string.Empty;
        public DeathrunGameMode Mode { get; set; } = DeathrunGameMode.LokisGauntlet;
        public Vec3Data RunnerSpawn { get; set; }
        public Vec3Data LokiSpawn { get; set; }
        public Vec3Data PortalOffset { get; set; }
        public Vec3Data ExtractionOffset { get; set; }
        public Vec3Data SpectatorOffset { get; set; }
        public List<TrapStationDef> Traps { get; set; } = new List<TrapStationDef>();
        public List<GrappleAnchorDef> GrappleAnchors { get; set; } = new List<GrappleAnchorDef>();
        public List<IceZoneDef> IceZones { get; set; } = new List<IceZoneDef>();
        public List<CheckpointDef> Checkpoints { get; set; } = new List<CheckpointDef>();
        public List<Vec3Data> Waypoints { get; set; } = new List<Vec3Data>();
        public List<Vec3Data> SiegeSpawnPoints { get; set; } = new List<Vec3Data>();
    }

    public sealed class PlayerRecord
    {
        public string PeerId { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public DeathrunRole Role { get; set; } = DeathrunRole.None;
        public bool IsAlive { get; set; }
        public bool IsBot { get; set; }
        public bool IsDisconnected { get; set; }
        public int CheckpointIndex { get; set; }
        public int LivesRemaining { get; set; }
        public int NailsRemaining { get; set; }
        public UndeadClass SelectedUndeadClass { get; set; } = UndeadClass.FastDraugr;
        public int MaxBombs { get; set; } = 1;
        public int ActiveBombs { get; set; }
        public int BlastRange { get; set; } = 2;
        public int SkateSpeedStacks { get; set; }
        public int BasaltCharges { get; set; } = 1;
        public int RoundsWon { get; set; }
        public float BestRunTimeSec { get; set; }
        public bool Extracted { get; set; }
    }

    public sealed class DerbyGridCell
    {
        public int Tier { get; set; }
        public int Row { get; set; }
        public int Col { get; set; }
        public bool IsAshstone { get; set; }
        public int Hp { get; set; }
        public bool IsDestroyed { get; set; }
        public DerbyPowerupType? Powerup { get; set; }
        public float WorldX { get; set; }
        public float WorldY { get; set; }
        public float WorldZ { get; set; }
    }

    public sealed class DerbyBombRecord
    {
        public int BombId { get; set; }
        public string OwnerPeerId { get; set; } = string.Empty;
        public int Tier { get; set; }
        public int Row { get; set; }
        public int Col { get; set; }
        public float FuseRemaining { get; set; }
        public int BlastRange { get; set; } = 2;
        public bool Detonated { get; set; }
    }

    public sealed class BarricadePrefabSpec
    {
        public string PrefabName { get; }
        public string DisplayName { get; }
        public int NailCost { get; }
        public int MaxHp { get; }

        public BarricadePrefabSpec(string prefabName, string displayName, int nailCost, int maxHp)
        {
            PrefabName = prefabName;
            DisplayName = displayName;
            NailCost = nailCost;
            MaxHp = maxHp;
        }
    }

    /// <summary>
    /// Pure-C# server-side nail budget ledger for Draugr Barricade Siege.
    /// </summary>
    public sealed class SiegeNailBudgetTracker
    {
        private static readonly Dictionary<string, BarricadePrefabSpec> CatalogMap =
            new Dictionary<string, BarricadePrefabSpec>(StringComparer.OrdinalIgnoreCase)
            {
                { "wood_wall", new BarricadePrefabSpec("wood_wall", "Plank Wall", 15, 320) },
                { "wood_floor_1x1", new BarricadePrefabSpec("wood_floor_1x1", "Plank Barricade", 15, 320) },
                { "wood_beam_26", new BarricadePrefabSpec("wood_beam_26", "Cross-Brace Beam", 10, 240) },
                { "piece_table_oak", new BarricadePrefabSpec("piece_table_oak", "Heavy Shield Table", 25, 520) },
                { "piece_trap_troll", new BarricadePrefabSpec("piece_trap_troll", "Doorway Spike Trap", 35, 180) },
                { "piece_sharpstakes", new BarricadePrefabSpec("piece_sharpstakes", "Outer Sharp Stakes", 20, 260) }
            };

        private readonly Dictionary<string, int> _nailsByPeer =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public int StartingNails { get; set; }
        public int RepairCostNails { get; set; }
        public int RepairHpAmount { get; set; }

        public SiegeNailBudgetTracker(int startingNails = 200, int repairCostNails = 8, int repairHpAmount = 80)
        {
            StartingNails = Math.Max(0, startingNails);
            RepairCostNails = Math.Max(1, repairCostNails);
            RepairHpAmount = Math.Max(1, repairHpAmount);
        }

        public static IReadOnlyList<BarricadePrefabSpec> GetCatalog()
        {
            var list = new List<BarricadePrefabSpec>(CatalogMap.Count);
            foreach (BarricadePrefabSpec spec in CatalogMap.Values)
            {
                list.Add(spec);
            }

            return list;
        }

        public static bool TryGetBarricadeSpec(string prefabName, out BarricadePrefabSpec spec)
        {
            if (string.IsNullOrWhiteSpace(prefabName))
            {
                spec = null;
                return false;
            }

            return CatalogMap.TryGetValue(prefabName.Trim(), out spec);
        }

        public void InitializePlayer(string peerId, int? overrideStartingNails = null)
        {
            string key = DeathrunPeerIdHelper.NormalizePeerId(peerId);
            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            int amount = overrideStartingNails.HasValue ? Math.Max(0, overrideStartingNails.Value) : StartingNails;
            _nailsByPeer[key] = amount;
        }

        public void Clear()
        {
            _nailsByPeer.Clear();
        }

        public int GetNails(string peerId)
        {
            string key = DeathrunPeerIdHelper.NormalizePeerId(peerId);
            if (string.IsNullOrEmpty(key))
            {
                return 0;
            }

            return _nailsByPeer.TryGetValue(key, out int current) ? current : 0;
        }

        public bool TrySpendNails(string peerId, string prefabName, out int cost)
        {
            cost = 0;
            string key = DeathrunPeerIdHelper.NormalizePeerId(peerId);
            if (string.IsNullOrEmpty(key) || !TryGetBarricadeSpec(prefabName, out BarricadePrefabSpec spec))
            {
                return false;
            }

            if (!_nailsByPeer.TryGetValue(key, out int available) || available < spec.NailCost)
            {
                return false;
            }

            _nailsByPeer[key] = available - spec.NailCost;
            cost = spec.NailCost;
            return true;
        }

        public bool TryRepairBarricade(string peerId, out int hpRestored, out int cost)
        {
            hpRestored = 0;
            cost = 0;
            string key = DeathrunPeerIdHelper.NormalizePeerId(peerId);
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            if (!_nailsByPeer.TryGetValue(key, out int available) || available < RepairCostNails)
            {
                return false;
            }

            _nailsByPeer[key] = available - RepairCostNails;
            hpRestored = RepairHpAmount;
            cost = RepairCostNails;
            return true;
        }

        public void RefundNails(string peerId, int amount)
        {
            if (amount <= 0)
            {
                return;
            }

            string key = DeathrunPeerIdHelper.NormalizePeerId(peerId);
            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            int current = _nailsByPeer.TryGetValue(key, out int existing) ? existing : 0;
            _nailsByPeer[key] = current + amount;
        }
    }

    public sealed class DerbyDetonationResult
    {
        public List<DerbyBombRecord> DetonatedBombs { get; } = new List<DerbyBombRecord>();
        public List<DerbyGridCell> DamagedCells { get; } = new List<DerbyGridCell>();
        public List<DerbyGridCell> DestroyedCells { get; } = new List<DerbyGridCell>();
        public List<DerbyGridCell> SpawnedPowerupCells { get; } = new List<DerbyGridCell>();
    }

    /// <summary>
    /// Pure-C# 3-tier x 11x11 multi-tier grid simulation for Ice-Skate &amp; Basalt Knockback Derby.
    /// Supports cardinal cross-blast MelonBombs, instant chain detonation, Ice (1-hit) vs Ashstone (2-hit) tiles,
    /// powerup drops, and Sudden Death outer-ring crumbling. Never uses Queue&lt;T&gt;.
    /// </summary>
    public sealed class DerbyGridSimulation
    {
        public const int DefaultTiers = 3;
        public const int DefaultRows = 11;
        public const int DefaultCols = 11;
        public const int BitmaskByteLength = 46;
        public const float DefaultTileSpacing = 3.0f;
        public const float DefaultTierSpacingY = 12.0f;

        private readonly DerbyGridCell[,,] _grid;
        private readonly List<DerbyGridCell> _allCells = new List<DerbyGridCell>();
        private readonly List<DerbyBombRecord> _activeBombs = new List<DerbyBombRecord>();
        private readonly Random _rng;
        private int _nextBombId = 1;

        public int Tiers { get; }
        public int Rows { get; }
        public int Cols { get; }
        public float PowerupDropChance { get; set; }
        public int CurrentSuddenDeathRing { get; private set; }

        public IReadOnlyList<DerbyGridCell> AllCells => _allCells;
        public IReadOnlyList<DerbyBombRecord> ActiveBombs => _activeBombs;

        public DerbyGridSimulation(
            int tiers = DefaultTiers,
            int rows = DefaultRows,
            int cols = DefaultCols,
            float originX = DeathrunConstants.CourseCenterX,
            float baseY = DeathrunConstants.CourseAltitudeY,
            float originZ = DeathrunConstants.CourseCenterZ,
            float powerupDropChance = 0.28f,
            int randomSeed = 1337)
        {
            Tiers = Math.Max(1, tiers);
            Rows = Math.Max(3, rows);
            Cols = Math.Max(3, cols);
            PowerupDropChance = Clamp01(powerupDropChance);
            _rng = new Random(randomSeed);

            _grid = new DerbyGridCell[Tiers, Rows, Cols];
            float halfRow = (Rows - 1) * 0.5f;
            float halfCol = (Cols - 1) * 0.5f;

            for (int t = 0; t < Tiers; t++)
            {
                // Tier 0 is top (5624), Tier 1 is mid (5612), Tier 2 is bottom (5600) for 3 tiers.
                float worldY = baseY + ((Tiers - 1 - t) * DefaultTierSpacingY);
                for (int r = 0; r < Rows; r++)
                {
                    for (int c = 0; c < Cols; c++)
                    {
                        bool isAshstone = ((r + c + t) % 2) == 1;
                        var cell = new DerbyGridCell
                        {
                            Tier = t,
                            Row = r,
                            Col = c,
                            IsAshstone = isAshstone,
                            Hp = isAshstone ? 2 : 1,
                            IsDestroyed = false,
                            Powerup = null,
                            WorldX = originX + ((c - halfCol) * DefaultTileSpacing),
                            WorldY = worldY,
                            WorldZ = originZ + ((r - halfRow) * DefaultTileSpacing)
                        };
                        _grid[t, r, c] = cell;
                        _allCells.Add(cell);
                    }
                }
            }
        }

        public bool IsInBounds(int tier, int row, int col)
        {
            return tier >= 0 && tier < Tiers &&
                   row >= 0 && row < Rows &&
                   col >= 0 && col < Cols;
        }

        public DerbyGridCell GetCell(int tier, int row, int col)
        {
            if (!IsInBounds(tier, row, col))
            {
                return null;
            }

            return _grid[tier, row, col];
        }

        public int CountActiveBombsForOwner(string ownerPeerId)
        {
            string norm = DeathrunPeerIdHelper.NormalizePeerId(ownerPeerId);
            int count = 0;
            for (int i = 0; i < _activeBombs.Count; i++)
            {
                DerbyBombRecord b = _activeBombs[i];
                if (!b.Detonated && string.Equals(b.OwnerPeerId, norm, StringComparison.OrdinalIgnoreCase))
                {
                    count++;
                }
            }

            return count;
        }

        public bool DropBomb(
            string ownerPeerId,
            int tier,
            int row,
            int col,
            float fuseSec,
            int blastRange,
            int maxActiveBombs,
            out DerbyBombRecord bomb)
        {
            bomb = null;
            if (!IsInBounds(tier, row, col))
            {
                return false;
            }

            DerbyGridCell cell = _grid[tier, row, col];
            if (cell.IsDestroyed)
            {
                return false;
            }

            string normOwner = DeathrunPeerIdHelper.NormalizePeerId(ownerPeerId);
            if (string.IsNullOrEmpty(normOwner))
            {
                return false;
            }

            int allowedMax = Math.Max(1, maxActiveBombs);
            if (CountActiveBombsForOwner(normOwner) >= allowedMax)
            {
                return false;
            }

            for (int i = 0; i < _activeBombs.Count; i++)
            {
                DerbyBombRecord existing = _activeBombs[i];
                if (!existing.Detonated && existing.Tier == tier && existing.Row == row && existing.Col == col)
                {
                    return false;
                }
            }

            bomb = new DerbyBombRecord
            {
                BombId = _nextBombId++,
                OwnerPeerId = normOwner,
                Tier = tier,
                Row = row,
                Col = col,
                FuseRemaining = Math.Max(0.05f, fuseSec),
                BlastRange = Math.Max(1, blastRange),
                Detonated = false
            };

            _activeBombs.Add(bomb);
            return true;
        }

        public DerbyDetonationResult TickBombs(float dt)
        {
            var result = new DerbyDetonationResult();
            if (dt < 0f)
            {
                dt = 0f;
            }

            // Use a List<DerbyBombRecord> worklist with cursor index instead of Queue<T>.
            var pendingDetonations = new List<DerbyBombRecord>();

            for (int i = 0; i < _activeBombs.Count; i++)
            {
                DerbyBombRecord bomb = _activeBombs[i];
                if (bomb.Detonated)
                {
                    continue;
                }

                bomb.FuseRemaining -= dt;
                if (bomb.FuseRemaining <= 0f)
                {
                    bomb.FuseRemaining = 0f;
                    bomb.Detonated = true;
                    pendingDetonations.Add(bomb);
                }
            }

            int cursor = 0;
            while (cursor < pendingDetonations.Count)
            {
                DerbyBombRecord bomb = pendingDetonations[cursor++];
                result.DetonatedBombs.Add(bomb);
                ResolveCrossBlast(bomb, pendingDetonations, result);
            }

            // Prune detonated bombs from active list
            for (int i = _activeBombs.Count - 1; i >= 0; i--)
            {
                if (_activeBombs[i].Detonated)
                {
                    _activeBombs.RemoveAt(i);
                }
            }

            return result;
        }

        private void ResolveCrossBlast(
            DerbyBombRecord bomb,
            List<DerbyBombRecord> pendingDetonations,
            DerbyDetonationResult result)
        {
            ApplyBlastToCoordinate(bomb.Tier, bomb.Row, bomb.Col, pendingDetonations, result);

            int[] dRow = { -1, 1, 0, 0 };
            int[] dCol = { 0, 0, -1, 1 };

            for (int dir = 0; dir < 4; dir++)
            {
                for (int step = 1; step <= bomb.BlastRange; step++)
                {
                    int nr = bomb.Row + (dRow[dir] * step);
                    int nc = bomb.Col + (dCol[dir] * step);
                    if (!IsInBounds(bomb.Tier, nr, nc))
                    {
                        break;
                    }

                    ApplyBlastToCoordinate(bomb.Tier, nr, nc, pendingDetonations, result);
                }
            }
        }

        private void ApplyBlastToCoordinate(
            int tier,
            int row,
            int col,
            List<DerbyBombRecord> pendingDetonations,
            DerbyDetonationResult result)
        {
            // Chain-detonate any undetonated bomb on this tile
            for (int i = 0; i < _activeBombs.Count; i++)
            {
                DerbyBombRecord other = _activeBombs[i];
                if (!other.Detonated && other.Tier == tier && other.Row == row && other.Col == col)
                {
                    other.FuseRemaining = 0f;
                    other.Detonated = true;
                    pendingDetonations.Add(other);
                }
            }

            DerbyGridCell cell = _grid[tier, row, col];
            if (cell.IsDestroyed)
            {
                return;
            }

            cell.Hp = Math.Max(0, cell.Hp - 1);
            if (!result.DamagedCells.Contains(cell))
            {
                result.DamagedCells.Add(cell);
            }

            if (cell.Hp <= 0)
            {
                cell.IsDestroyed = true;
                if (!result.DestroyedCells.Contains(cell))
                {
                    result.DestroyedCells.Add(cell);
                }

                if (PowerupDropChance > 0f && _rng.NextDouble() <= PowerupDropChance)
                {
                    int roll = _rng.Next(0, 3);
                    cell.Powerup = (DerbyPowerupType)roll;
                    result.SpawnedPowerupCells.Add(cell);
                }
            }
        }

        public bool TryPickupPowerup(int tier, int row, int col, out DerbyPowerupType powerup)
        {
            powerup = DerbyPowerupType.ExtraBomb;
            if (!IsInBounds(tier, row, col))
            {
                return false;
            }

            DerbyGridCell cell = _grid[tier, row, col];
            if (!cell.Powerup.HasValue)
            {
                return false;
            }

            powerup = cell.Powerup.Value;
            cell.Powerup = null;
            return true;
        }

        /// <summary>
        /// Crumbles the outermost remaining perimeter ring across all tiers during Sudden Death.
        /// </summary>
        public List<DerbyGridCell> AdvanceSuddenDeathRing()
        {
            var crumbled = new List<DerbyGridCell>();
            int maxRing = Math.Min(Rows, Cols) / 2;
            if (CurrentSuddenDeathRing > maxRing)
            {
                return crumbled;
            }

            int ring = CurrentSuddenDeathRing;
            int minRow = ring;
            int maxRow = Rows - 1 - ring;
            int minCol = ring;
            int maxCol = Cols - 1 - ring;

            for (int t = 0; t < Tiers; t++)
            {
                for (int r = minRow; r <= maxRow; r++)
                {
                    for (int c = minCol; c <= maxCol; c++)
                    {
                        bool onPerimeter = r == minRow || r == maxRow || c == minCol || c == maxCol;
                        if (!onPerimeter)
                        {
                            continue;
                        }

                        DerbyGridCell cell = _grid[t, r, c];
                        if (!cell.IsDestroyed)
                        {
                            cell.Hp = 0;
                            cell.IsDestroyed = true;
                            cell.Powerup = null;
                            crumbled.Add(cell);
                        }
                    }
                }
            }

            CurrentSuddenDeathRing++;
            return crumbled;
        }

        public int CountAliveCells(int? tier = null)
        {
            int alive = 0;
            for (int i = 0; i < _allCells.Count; i++)
            {
                DerbyGridCell cell = _allCells[i];
                if (tier.HasValue && cell.Tier != tier.Value)
                {
                    continue;
                }

                if (!cell.IsDestroyed)
                {
                    alive++;
                }
            }

            return alive;
        }

        /// <summary>
        /// Exports a compact bitmask of intact tiles across all tiers (1 = intact, 0 = destroyed).
        /// Deterministic index: idx = (tier * Rows + row) * Cols + col.
        /// For the default 3x11x11 grid (363 tiles), emits exactly BitmaskByteLength (46) bytes.
        /// </summary>
        public byte[] ExportIntactBitmask()
        {
            int totalCells = Tiers * Rows * Cols;
            int byteLength = totalCells == (DefaultTiers * DefaultRows * DefaultCols)
                ? BitmaskByteLength
                : (totalCells + 7) / 8;

            var mask = new byte[byteLength];
            for (int t = 0; t < Tiers; t++)
            {
                for (int r = 0; r < Rows; r++)
                {
                    for (int c = 0; c < Cols; c++)
                    {
                        if (!_grid[t, r, c].IsDestroyed)
                        {
                            int idx = ((t * Rows) + r) * Cols + c;
                            mask[idx >> 3] |= (byte)(1 << (idx & 7));
                        }
                    }
                }
            }

            return mask;
        }

        /// <summary>
        /// Reconciles local grid tile intact/destroyed states against a server-replicated bitmask.
        /// Deterministic index: idx = (tier * Rows + row) * Cols + col (1 = intact, 0 = destroyed).
        /// </summary>
        public void ApplyIntactBitmask(byte[] mask)
        {
            if (mask == null || mask.Length == 0)
            {
                return;
            }

            for (int t = 0; t < Tiers; t++)
            {
                for (int r = 0; r < Rows; r++)
                {
                    for (int c = 0; c < Cols; c++)
                    {
                        int idx = ((t * Rows) + r) * Cols + c;
                        int byteIdx = idx >> 3;
                        if (byteIdx >= mask.Length)
                        {
                            return;
                        }

                        bool isIntact = (mask[byteIdx] & (1 << (idx & 7))) != 0;
                        DerbyGridCell cell = _grid[t, r, c];
                        if (isIntact)
                        {
                            if (cell.IsDestroyed)
                            {
                                cell.IsDestroyed = false;
                                cell.Hp = cell.IsAshstone ? 2 : 1;
                            }
                            else if (cell.Hp <= 0)
                            {
                                cell.Hp = 1;
                            }
                        }
                        else
                        {
                            cell.IsDestroyed = true;
                            cell.Hp = 0;
                            cell.Powerup = null;
                        }
                    }
                }
            }
        }

        private static float Clamp01(float v)
        {
            if (float.IsNaN(v) || v < 0f)
            {
                return 0f;
            }

            return v > 1f ? 1f : v;
        }
    }

    public sealed class PersonalBestEntry
    {
        public string CourseName { get; set; } = string.Empty;
        public string PeerId { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public float BestTimeSec { get; set; }
        public string RecordedUtc { get; set; } = string.Empty;
    }

    /// <summary>
    /// Pure-C# Personal Best speedrun leaderboard store with zero-dependency JSON persistence.
    /// </summary>
    public sealed class PersonalBestStore
    {
        private readonly Dictionary<string, Dictionary<string, PersonalBestEntry>> _byCourse =
            new Dictionary<string, Dictionary<string, PersonalBestEntry>>(StringComparer.OrdinalIgnoreCase);

        public bool RecordRun(
            string courseName,
            string peerId,
            string displayName,
            float runTimeSec,
            out float previousBestSec,
            out bool isNewBest)
        {
            previousBestSec = 0f;
            isNewBest = false;

            if (string.IsNullOrWhiteSpace(courseName) ||
                string.IsNullOrWhiteSpace(peerId) ||
                float.IsNaN(runTimeSec) ||
                float.IsInfinity(runTimeSec) ||
                runTimeSec <= 0f)
            {
                return false;
            }

            string courseKey = courseName.Trim();
            string normPeer = DeathrunPeerIdHelper.NormalizePeerId(peerId);
            if (string.IsNullOrEmpty(normPeer))
            {
                return false;
            }

            if (!_byCourse.TryGetValue(courseKey, out Dictionary<string, PersonalBestEntry> courseMap))
            {
                courseMap = new Dictionary<string, PersonalBestEntry>(StringComparer.OrdinalIgnoreCase);
                _byCourse[courseKey] = courseMap;
            }

            if (courseMap.TryGetValue(normPeer, out PersonalBestEntry existing))
            {
                previousBestSec = existing.BestTimeSec;
                if (runTimeSec < existing.BestTimeSec)
                {
                    existing.BestTimeSec = runTimeSec;
                    existing.DisplayName = string.IsNullOrWhiteSpace(displayName) ? existing.DisplayName : displayName.Trim();
                    existing.RecordedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                    isNewBest = true;
                }

                return true;
            }

            courseMap[normPeer] = new PersonalBestEntry
            {
                CourseName = courseKey,
                PeerId = normPeer,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? normPeer : displayName.Trim(),
                BestTimeSec = runTimeSec,
                RecordedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)
            };

            isNewBest = true;
            return true;
        }

        public bool TryGetBest(string courseName, string peerId, out PersonalBestEntry entry)
        {
            entry = null;
            if (string.IsNullOrWhiteSpace(courseName) || string.IsNullOrWhiteSpace(peerId))
            {
                return false;
            }

            string normPeer = DeathrunPeerIdHelper.NormalizePeerId(peerId);
            if (_byCourse.TryGetValue(courseName.Trim(), out Dictionary<string, PersonalBestEntry> courseMap) &&
                courseMap.TryGetValue(normPeer, out entry))
            {
                return true;
            }

            return false;
        }

        public List<PersonalBestEntry> GetCourseLeaderboard(string courseName)
        {
            var list = new List<PersonalBestEntry>();
            if (string.IsNullOrWhiteSpace(courseName))
            {
                return list;
            }

            if (_byCourse.TryGetValue(courseName.Trim(), out Dictionary<string, PersonalBestEntry> courseMap))
            {
                foreach (PersonalBestEntry entry in courseMap.Values)
                {
                    list.Add(entry);
                }

                list.Sort((a, b) => a.BestTimeSec.CompareTo(b.BestTimeSec));
            }

            return list;
        }

        public List<string> GetCourses()
        {
            var keys = new List<string>(_byCourse.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            return keys;
        }

        public void Clear()
        {
            _byCourse.Clear();
        }

        public string ToJson()
        {
            var sb = new StringBuilder(1024);
            sb.Append("{\n");
            sb.Append("  \"SchemaVersion\": 1,\n");
            sb.Append("  \"Courses\": {");

            List<string> courses = GetCourses();
            if (courses.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < courses.Count; i++)
                {
                    string course = courses[i];
                    List<PersonalBestEntry> entries = GetCourseLeaderboard(course);
                    sb.Append("    ");
                    DeathrunMiniJson.WriteEscapedString(sb, course);
                    sb.Append(": [");
                    if (entries.Count > 0)
                    {
                        sb.Append('\n');
                        for (int j = 0; j < entries.Count; j++)
                        {
                            PersonalBestEntry e = entries[j];
                            sb.Append("      { \"PeerId\": ");
                            DeathrunMiniJson.WriteEscapedString(sb, e.PeerId);
                            sb.Append(", \"DisplayName\": ");
                            DeathrunMiniJson.WriteEscapedString(sb, e.DisplayName);
                            sb.Append(", \"BestTimeSec\": ");
                            sb.Append(e.BestTimeSec.ToString("0.####", CultureInfo.InvariantCulture));
                            sb.Append(", \"RecordedUtc\": ");
                            DeathrunMiniJson.WriteEscapedString(sb, e.RecordedUtc);
                            sb.Append(" }");
                            if (j < entries.Count - 1)
                            {
                                sb.Append(',');
                            }

                            sb.Append('\n');
                        }

                        sb.Append("    ");
                    }

                    sb.Append(']');
                    if (i < courses.Count - 1)
                    {
                        sb.Append(',');
                    }

                    sb.Append('\n');
                }

                sb.Append("  ");
            }

            sb.Append("}\n}\n");
            return sb.ToString();
        }

        public bool LoadFromJson(string json)
        {
            _byCourse.Clear();
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            if (!DeathrunMiniJson.TryParse(json, out object parsed, out string _) ||
                !(parsed is Dictionary<string, object> root))
            {
                return false;
            }

            Dictionary<string, object> coursesObj = DeathrunMiniJson.GetObject(root, "Courses") ?? root;
            foreach (KeyValuePair<string, object> kv in coursesObj)
            {
                if (string.Equals(kv.Key, "SchemaVersion", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!(kv.Value is List<object> arr))
                {
                    continue;
                }

                string courseName = kv.Key.Trim();
                var courseMap = new Dictionary<string, PersonalBestEntry>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < arr.Count; i++)
                {
                    if (!(arr[i] is Dictionary<string, object> item))
                    {
                        continue;
                    }

                    string peerId = DeathrunPeerIdHelper.NormalizePeerId(DeathrunMiniJson.GetString(item, "PeerId"));
                    float bestSec = DeathrunMiniJson.GetFloat(item, "BestTimeSec", 0f);
                    if (string.IsNullOrEmpty(peerId) || bestSec <= 0f)
                    {
                        continue;
                    }

                    string displayName = DeathrunMiniJson.GetString(item, "DisplayName", peerId);
                    string recordedUtc = DeathrunMiniJson.GetString(item, "RecordedUtc", string.Empty);

                    courseMap[peerId] = new PersonalBestEntry
                    {
                        CourseName = courseName,
                        PeerId = peerId,
                        DisplayName = displayName,
                        BestTimeSec = bestSec,
                        RecordedUtc = recordedUtc
                    };
                }

                if (courseMap.Count > 0)
                {
                    _byCourse[courseName] = courseMap;
                }
            }

            return true;
        }

        public bool SaveToFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return false;
            }

            try
            {
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.WriteAllText(filePath, ToJson(), new UTF8Encoding(false));
                return true;
            }
            catch
            {
                return false;
            }
        }

        public bool LoadFromFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                return false;
            }

            try
            {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(fs, Encoding.UTF8))
                {
                    return LoadFromJson(reader.ReadToEnd());
                }
            }
            catch
            {
                return false;
            }
        }
    }

    // ------------------------------------------------------------------------
    // v1.1.0 Pure-C# Multiplayer Sync, Killcam, Awards & Telemetry DTOs
    // ------------------------------------------------------------------------

    /// <summary>
    /// Compact bot avatar snapshot replicated over DR_BotSync for VisEquipment Viking clones.
    /// Role: 1=Runner, 2=Loki, 4=EinherjarGuard, 6=DerbySkater.
    /// ActionFlags: bit0=jumping, bit1=attacking, bit2=grappling, bit3=repairing,
    /// bit4=emoteLaugh, bit5=emoteChallenge, bit6=bombThrow.
    /// </summary>
    public sealed class DeathrunBotSyncEntry
    {
        public int BotId { get; set; }
        public byte Role { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public float PosX { get; set; }
        public float PosY { get; set; }
        public float PosZ { get; set; }
        public float YawDeg { get; set; }
        public float Speed { get; set; }
        public byte ActionFlags { get; set; }
        public int WeaponHash { get; set; }
        public int ChestHash { get; set; }
        public int LegHash { get; set; }
        public int HelmetHash { get; set; }
        public int CapeHash { get; set; }
        public int ShieldHash { get; set; }
        public int HairHash { get; set; }
        public int BeardHash { get; set; }
        public float Hp { get; set; }
        public float MaxHp { get; set; }
        public bool IsAlive { get; set; }
    }

    /// <summary>
    /// Server-attributed elimination focus payload delivered over DR_KillcamEvent.
    /// </summary>
    public sealed class DeathrunKillcamData
    {
        public float FocusX { get; set; }
        public float FocusY { get; set; }
        public float FocusZ { get; set; }
        public string KillerLabel { get; set; } = string.Empty;
        public string CauseLabel { get; set; } = string.Empty;
        public bool IsTrap { get; set; }
        public float DurationSec { get; set; } = 2.5f;
    }

    /// <summary>
    /// Single superlative award row shown during RoundEnd.
    /// </summary>
    public sealed class DeathrunMatchAwardEntry
    {
        public string AwardTitle { get; set; } = string.Empty;
        public string WinnerName { get; set; } = string.Empty;
        public string MetricText { get; set; } = string.Empty;
    }

    /// <summary>
    /// RoundEnd superlative awards payload broadcast over DR_MatchAwardsSync.
    /// </summary>
    public sealed class DeathrunMatchAwardsData
    {
        public string WinnerSummary { get; set; } = string.Empty;
        public List<DeathrunMatchAwardEntry> Awards { get; set; } = new List<DeathrunMatchAwardEntry>();
    }

    /// <summary>
    /// Per-player server telemetry counters used to compute RoundEnd superlatives and PartyHub summaries.
    /// </summary>
    public sealed class DeathrunPlayerTelemetry
    {
        public string PeerId { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public int TrapsSurvived { get; set; }
        public int TrapKills { get; set; }
        public int BarricadesRepaired { get; set; }
        public int DerbyKnockouts { get; set; }
        public float BestFinishSec { get; set; }
        public int RoundWins { get; set; }
        public bool IsBot { get; set; }
    }

    // ------------------------------------------------------------------------
    // v1.1.2 Pure-C# Match Policy Helpers (Disconnect Pruning, Finale Fallback,
    // Derby Cell Indexing, Snapshot Restoration)
    // ------------------------------------------------------------------------

    public sealed class DisconnectPruneOutcome
    {
        public bool AnyPruned { get; set; }
        public List<string> PrunedPeerIds { get; } = new List<string>();
        public DeathrunRole FinaleWinnerOverride { get; set; } = DeathrunRole.None;
        public string FinaleReason { get; set; } = string.Empty;
    }

    public static class DeathrunRoundPolicy
    {
        public static int PackDerbyCellIndex(int tier, int row, int col)
        {
            return ((tier * DerbyGridSimulation.DefaultRows) + row) * DerbyGridSimulation.DefaultCols + col;
        }

        public static bool UnpackDerbyCellIndex(int cellIndex, out int tier, out int row, out int col)
        {
            int rows = DerbyGridSimulation.DefaultRows;
            int cols = DerbyGridSimulation.DefaultCols;
            int total = DerbyGridSimulation.DefaultTiers * rows * cols;
            if (cellIndex < 0 || cellIndex >= total)
            {
                tier = 0;
                row = 0;
                col = 0;
                return false;
            }

            int cellsPerTier = rows * cols;
            tier = cellIndex / cellsPerTier;
            int rem = cellIndex % cellsPerTier;
            row = rem / cols;
            col = rem % cols;
            return true;
        }

        /// <summary>
        /// Selects the Finale Loki opponent, preferring an alive human Loki and falling back
        /// to an alive AI Loki bot so solo/co-op Runners still fight a 1v1 Finale Duel.
        /// </summary>
        public static string SelectFinaleLokiPeerId(IEnumerable<PlayerRecord> players)
        {
            if (players == null)
            {
                return string.Empty;
            }

            string botFallback = string.Empty;
            foreach (PlayerRecord rec in players)
            {
                if (rec == null || rec.Role != DeathrunRole.Loki || !rec.IsAlive || rec.IsDisconnected)
                {
                    continue;
                }

                if (!rec.IsBot)
                {
                    return rec.PeerId ?? string.Empty;
                }

                if (string.IsNullOrEmpty(botFallback))
                {
                    botFallback = rec.PeerId ?? string.Empty;
                }
            }

            return botFallback;
        }

        /// <summary>
        /// Returns true only when the duelist is a human player so foot-simulated bots
        /// never leave an unmounted 800-HP Asksvin obstacle on the 6m sky causeway.
        /// </summary>
        public static bool ShouldSpawnJoustMount(IDictionary<string, PlayerRecord> players, string peerId)
        {
            if (players == null || string.IsNullOrWhiteSpace(peerId))
            {
                return false;
            }

            return players.TryGetValue(peerId, out PlayerRecord rec) && rec != null && !rec.IsBot;
        }

        /// <summary>
        /// Marks disconnected human PlayerRecords as dead/disconnected while preserving bots and
        /// the local listen-host peer. During FinaleSelect/FinaleDuel, immediately awards the
        /// Finale if either duelist disconnects.
        /// </summary>
        public static DisconnectPruneOutcome PruneDisconnectedPeers(
            IDictionary<string, PlayerRecord> players,
            ISet<string> connectedNormalizedPeerIds,
            string localHostPeerId,
            DeathrunPhase currentPhase,
            string finaleRunnerPeerId,
            string finaleLokiPeerId)
        {
            var outcome = new DisconnectPruneOutcome();
            if (players == null || players.Count == 0)
            {
                return outcome;
            }

            string normLocal = DeathrunPeerIdHelper.NormalizePeerId(localHostPeerId);

            foreach (PlayerRecord rec in players.Values)
            {
                if (rec == null || rec.IsBot || rec.IsDisconnected)
                {
                    continue;
                }

                string normPeer = DeathrunPeerIdHelper.NormalizePeerId(rec.PeerId);
                bool isLocalHost = !string.IsNullOrEmpty(normLocal) &&
                                   DeathrunPeerIdHelper.AreSamePeer(normPeer, normLocal);
                bool isConnected = isLocalHost ||
                                   (connectedNormalizedPeerIds != null &&
                                    !string.IsNullOrEmpty(normPeer) &&
                                    connectedNormalizedPeerIds.Contains(normPeer));

                if (!isConnected)
                {
                    rec.IsAlive = false;
                    rec.IsDisconnected = true;
                    outcome.AnyPruned = true;
                    outcome.PrunedPeerIds.Add(rec.PeerId);
                }
            }

            if (currentPhase == DeathrunPhase.FinaleSelect || currentPhase == DeathrunPhase.FinaleDuel)
            {
                bool lokiDisconnected = !string.IsNullOrEmpty(finaleLokiPeerId) &&
                                        players.TryGetValue(finaleLokiPeerId, out PlayerRecord lokiRec) &&
                                        lokiRec != null &&
                                        lokiRec.IsDisconnected;

                bool runnerDisconnected = !string.IsNullOrEmpty(finaleRunnerPeerId) &&
                                          players.TryGetValue(finaleRunnerPeerId, out PlayerRecord runnerRec) &&
                                          runnerRec != null &&
                                          runnerRec.IsDisconnected;

                if (lokiDisconnected)
                {
                    outcome.FinaleWinnerOverride = DeathrunRole.Runner;
                    outcome.FinaleReason = "Loki Disconnected — Runner Wins Finale";
                }
                else if (runnerDisconnected)
                {
                    outcome.FinaleWinnerOverride = DeathrunRole.Loki;
                    outcome.FinaleReason = "Runner Disconnected — Loki Wins Finale";
                }
            }

            return outcome;
        }

        public static bool RestoreSnapshotIfPresent<T>(ref T snapshot, Func<T, T> cloneFn, Action<T> applyFn)
            where T : class
        {
            if (snapshot == null)
            {
                return false;
            }

            T restored = cloneFn != null ? cloneFn(snapshot) : snapshot;
            snapshot = null;
            applyFn?.Invoke(restored);
            return true;
        }
    }
}
