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

    public enum DerbyGridLayoutKind
    {
        Standard = 0,
        MagmaDonut = 1,
        BifrostIslands = 2,
        ShatterRink = 3
    }

    public sealed class DerbyDetonationResult
    {
        public List<DerbyBombRecord> DetonatedBombs { get; } = new List<DerbyBombRecord>();
        public List<DerbyGridCell> DamagedCells { get; } = new List<DerbyGridCell>();
        public List<DerbyGridCell> DestroyedCells { get; } = new List<DerbyGridCell>();
        public List<DerbyGridCell> SpawnedPowerupCells { get; } = new List<DerbyGridCell>();
    }

    /// <summary>
    /// Pure-C# 3-tier x 11x11 multi-tier grid simulation for Ice-Skate &amp; Basalt Knockback Derby,
    /// Runic Spleef, and Hot Potato.
    /// Supports carved layout masks (preserving the exact 3x11x11 363-cell / 46-byte bitmask contract),
    /// cardinal cross-blast MelonBombs, instant chain detonation, Ice (1-hit) vs Ashstone (2-hit) tiles,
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
        public DerbyGridLayoutKind LayoutKind { get; private set; } = DerbyGridLayoutKind.Standard;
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
            int randomSeed = 1337,
            DerbyGridLayoutKind layoutKind = DerbyGridLayoutKind.Standard)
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

            if (layoutKind != DerbyGridLayoutKind.Standard)
            {
                ApplyLayoutKind(layoutKind);
            }
        }

        public static DerbyGridLayoutKind ResolveLayoutKind(string courseName)
        {
            if (string.IsNullOrWhiteSpace(courseName))
            {
                return DerbyGridLayoutKind.Standard;
            }

            string t = courseName.Trim();
            if (string.Equals(t, "AshlandsMagmaDonut", StringComparison.OrdinalIgnoreCase) ||
                t.IndexOf("MagmaDonut", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return DerbyGridLayoutKind.MagmaDonut;
            }

            if (string.Equals(t, "BifrostIslandPads", StringComparison.OrdinalIgnoreCase) ||
                t.IndexOf("IslandPads", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("BifrostIsland", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return DerbyGridLayoutKind.BifrostIslands;
            }

            if (string.Equals(t, "DeepNorthShatterRink", StringComparison.OrdinalIgnoreCase) ||
                t.IndexOf("ShatterRink", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return DerbyGridLayoutKind.ShatterRink;
            }

            return DerbyGridLayoutKind.Standard;
        }

        /// <summary>
        /// Pre-carves the 3x11x11 grid to match a themed arena layout while strictly
        /// preserving the exact 363-cell / 46-byte bitmask contract.
        /// </summary>
        public void ApplyLayoutKind(DerbyGridLayoutKind layoutKind)
        {
            LayoutKind = layoutKind;
            int midRow = Rows / 2;
            int midCol = Cols / 2;

            for (int t = 0; t < Tiers; t++)
            {
                for (int r = 0; r < Rows; r++)
                {
                    for (int c = 0; c < Cols; c++)
                    {
                        DerbyGridCell cell = _grid[t, r, c];
                        bool defaultAshstone = ((r + c + t) % 2) == 1;
                        cell.IsAshstone = defaultAshstone;
                        cell.Hp = defaultAshstone ? 2 : 1;
                        cell.IsDestroyed = false;
                        cell.Powerup = null;

                        switch (layoutKind)
                        {
                            case DerbyGridLayoutKind.MagmaDonut:
                            {
                                bool inCenterPit = r >= (midRow - 1) && r <= (midRow + 1) &&
                                                   c >= (midCol - 1) && c <= (midCol + 1);
                                bool inCornerChamfer =
                                    (r + c <= 1) ||
                                    (r + (Cols - 1 - c) <= 1) ||
                                    ((Rows - 1 - r) + c <= 1) ||
                                    ((Rows - 1 - r) + (Cols - 1 - c) <= 1);
                                if (inCenterPit || inCornerChamfer)
                                {
                                    cell.IsDestroyed = true;
                                    cell.Hp = 0;
                                }
                                break;
                            }

                            case DerbyGridLayoutKind.BifrostIslands:
                            {
                                bool onCrossTrench = (r == midRow) || (c == midCol);
                                if (onCrossTrench)
                                {
                                    bool isBridge =
                                        (r == midRow && (c == 2 || c == Cols - 3)) ||
                                        (c == midCol && (r == 2 || r == Rows - 3));
                                    if (isBridge)
                                    {
                                        cell.IsDestroyed = false;
                                        cell.IsAshstone = true;
                                        cell.Hp = 2;
                                    }
                                    else
                                    {
                                        cell.IsDestroyed = true;
                                        cell.Hp = 0;
                                    }
                                }
                                break;
                            }

                            case DerbyGridLayoutKind.ShatterRink:
                            {
                                bool isCorner =
                                    (r == 0 && c == 0) ||
                                    (r == 0 && c == Cols - 1) ||
                                    (r == Rows - 1 && c == 0) ||
                                    (r == Rows - 1 && c == Cols - 1);
                                if (isCorner)
                                {
                                    cell.IsDestroyed = true;
                                    cell.Hp = 0;
                                }
                                else
                                {
                                    bool isAnchor =
                                        ((r == 2 || r == Rows - 3) && (c == 2 || c == Cols - 3)) ||
                                        ((r == 0 || r == Rows - 1) && c == midCol) ||
                                        (r == midRow && (c == 0 || c == Cols - 1));
                                    cell.IsAshstone = isAnchor;
                                    cell.Hp = isAnchor ? 2 : 1;
                                }
                                break;
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Deterministically collects intact Tier-0 spawn cells sorted angularly around grid center,
        /// preferring mid-ring cells (radius 2.5..4.2 tiles) so skaters never spawn over carved center pits
        /// or extreme perimeter cliff edges. Never uses Queue&lt;T&gt;.
        /// </summary>
        public List<DerbyGridCell> PickIntactTier0SpawnCells(int count)
        {
            var result = new List<DerbyGridCell>(Math.Max(0, count));
            if (count <= 0)
            {
                return result;
            }

            List<DerbyGridCell> pool = BuildSortedIntactTier0Pool();
            if (pool.Count == 0)
            {
                return result;
            }

            var used = new bool[pool.Count];
            for (int slot = 0; slot < count; slot++)
            {
                int idx = SelectSpreadPoolIndex(slot, pool.Count);
                if (slot < pool.Count)
                {
                    int probe = 0;
                    while (used[idx] && probe < pool.Count)
                    {
                        idx = (idx + 1) % pool.Count;
                        probe++;
                    }

                    used[idx] = true;
                }

                result.Add(pool[idx]);
            }

            return result;
        }

        /// <summary>
        /// Picks a safe intact Tier-0 world spawn position for the given skater slot index relative
        /// to <paramref name="origin"/>, ensuring carved layouts with void centers spawn skaters safely.
        /// </summary>
        public bool TryPickIntactTier0SpawnPosition(int slotIndex, Vec3Data origin, out Vec3Data worldPos)
        {
            float tier0Y = origin.Y + ((Tiers - 1) * DefaultTierSpacingY) + 0.8f;
            List<DerbyGridCell> pool = BuildSortedIntactTier0Pool();
            if (pool.Count == 0)
            {
                worldPos = new Vec3Data(origin.X, tier0Y, origin.Z);
                return false;
            }

            int idx = SelectSpreadPoolIndex(slotIndex, pool.Count);
            DerbyGridCell chosen = pool[idx];
            float halfRow = (Rows - 1) * 0.5f;
            float halfCol = (Cols - 1) * 0.5f;
            worldPos = new Vec3Data(
                origin.X + ((chosen.Col - halfCol) * DefaultTileSpacing),
                tier0Y,
                origin.Z + ((chosen.Row - halfRow) * DefaultTileSpacing));
            return true;
        }

#if !UNIT_TESTS
        public bool TryPickIntactTier0SpawnPosition(int slotIndex, UnityEngine.Vector3 origin, out UnityEngine.Vector3 worldPos)
        {
            bool ok = TryPickIntactTier0SpawnPosition(
                slotIndex,
                new Vec3Data(origin.x, origin.y, origin.z),
                out Vec3Data purePos);
            worldPos = new UnityEngine.Vector3(purePos.X, purePos.Y, purePos.Z);
            return ok;
        }
#endif

        private List<DerbyGridCell> BuildSortedIntactTier0Pool()
        {
            float halfRow = (Rows - 1) * 0.5f;
            float halfCol = (Cols - 1) * 0.5f;
            var ringCells = new List<DerbyGridCell>(48);
            var fallbackCells = new List<DerbyGridCell>(Rows * Cols);

            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Cols; c++)
                {
                    DerbyGridCell cell = _grid[0, r, c];
                    if (cell == null || cell.IsDestroyed)
                    {
                        continue;
                    }

                    fallbackCells.Add(cell);
                    float dr = r - halfRow;
                    float dc = c - halfCol;
                    float dist = (float)Math.Sqrt((dr * dr) + (dc * dc));
                    if (dist >= 2.5f && dist <= 4.25f)
                    {
                        ringCells.Add(cell);
                    }
                }
            }

            List<DerbyGridCell> pool = ringCells.Count > 0 ? ringCells : fallbackCells;
            pool.Sort((a, b) =>
            {
                double angA = Math.Atan2(a.Row - halfRow, a.Col - halfCol);
                double angB = Math.Atan2(b.Row - halfRow, b.Col - halfCol);
                int cmp = angA.CompareTo(angB);
                if (cmp != 0) return cmp;
                cmp = a.Row.CompareTo(b.Row);
                return cmp != 0 ? cmp : a.Col.CompareTo(b.Col);
            });

            return pool;
        }

        private static int SelectSpreadPoolIndex(int slotIndex, int poolCount)
        {
            if (poolCount <= 1)
            {
                return 0;
            }

            int safeSlot = slotIndex < 0 ? (-slotIndex) : slotIndex;
            // Base-2 van der Corput radical inverse spreads sequential slots evenly around the ring
            // (0°, 180°, 90°, 270°, 45°, 225°, ...).
            double frac = 0.0;
            double denom = 1.0;
            int n = safeSlot;
            while (n > 0)
            {
                denom *= 2.0;
                if ((n & 1) != 0)
                {
                    frac += 1.0 / denom;
                }

                n >>= 1;
            }

            int idx = (int)Math.Floor(frac * poolCount);
            if (idx < 0) idx = 0;
            if (idx >= poolCount) idx = poolCount - 1;
            return idx;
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

    // ------------------------------------------------------------------------
    // v1.2.0 Pure-C# RunicSpleef & HotPotato Submode Simulations (ZERO Queue<T>)
    // ------------------------------------------------------------------------

    public sealed class SpleefDecayEntry
    {
        public int CellIndex { get; set; }
        public int Tier { get; set; }
        public int Row { get; set; }
        public int Col { get; set; }
        public float RemainingSec { get; set; }
        public float TotalSec { get; set; }
    }

    public sealed class SpleefTickResult
    {
        public List<int> WarningStartedCellIndices { get; } = new List<int>();
        public List<SpleefDecayEntry> NewlyTriggered { get; } = new List<SpleefDecayEntry>();
        public List<int> NewlyCrumbledCellIndices { get; } = new List<int>();
        public List<DerbyGridCell> NewlyCrumbledCells { get; } = new List<DerbyGridCell>();
    }

    /// <summary>
    /// Pure-C# Runic Spleef simulation backed by <see cref="DerbyGridSimulation"/>.
    /// Uses flat arrays + <see cref="List{T}"/> active indices (ZERO Queue&lt;T&gt;) to drive
    /// 0.55s step-on tile decay, warning emissions, crumbles into the 46-byte bitmask, and
    /// 1.8s Frost-Pick Chisel cooldowns.
    /// </summary>
    public sealed class RunicSpleefSimulation
    {
        public const float DefaultTileDecaySec = 0.55f;
        public const float DefaultChiselCooldownSec = 1.8f;
        public const float DefaultChiselRangeMeters = 4.2f;
        public const float DefaultChiselKnockbackForce = 9.5f;

        private readonly DerbyGridSimulation _grid;
        private readonly int _totalCells;
        private readonly bool[] _isDecaying;
        private readonly float[] _remainingSec;
        private readonly float[] _totalSec;
        private readonly List<int> _activeDecayIndices = new List<int>(64);
        private readonly List<int> _pendingWarnIndices = new List<int>(32);
        private readonly Dictionary<string, float> _chiselCooldowns =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _cooldownKeysScratch = new List<string>(16);

        public DerbyGridSimulation Grid => _grid;
        public float TileDecaySec { get; set; }
        public float ChiselCooldownSec { get; set; }
        public int ActiveDecayCount => _activeDecayIndices.Count;

        public RunicSpleefSimulation(
            DerbyGridSimulation grid,
            float tileDecaySec = DefaultTileDecaySec,
            float chiselCooldownSec = DefaultChiselCooldownSec)
        {
            _grid = grid ?? throw new ArgumentNullException(nameof(grid));
            TileDecaySec = tileDecaySec > 0.05f ? tileDecaySec : DefaultTileDecaySec;
            ChiselCooldownSec = chiselCooldownSec >= 0.1f ? chiselCooldownSec : DefaultChiselCooldownSec;

            _totalCells = _grid.Tiers * _grid.Rows * _grid.Cols;
            _isDecaying = new bool[_totalCells];
            _remainingSec = new float[_totalCells];
            _totalSec = new float[_totalCells];

            NormalizeAllIntactTilesToOneHp();
        }

        public void NormalizeAllIntactTilesToOneHp()
        {
            IReadOnlyList<DerbyGridCell> cells = _grid.AllCells;
            for (int i = 0; i < cells.Count; i++)
            {
                DerbyGridCell c = cells[i];
                if (c != null && !c.IsDestroyed)
                {
                    c.Hp = 1;
                    c.Powerup = null;
                }
            }
        }

        public int PackIndex(int tier, int row, int col)
        {
            return ((tier * _grid.Rows) + row) * _grid.Cols + col;
        }

        public void UnpackIndex(int cellIndex, out int tier, out int row, out int col)
        {
            int perTier = _grid.Rows * _grid.Cols;
            tier = cellIndex / perTier;
            int rem = cellIndex % perTier;
            row = rem / _grid.Cols;
            col = rem % _grid.Cols;
        }

        public bool IsCellDecaying(int tier, int row, int col)
        {
            if (!_grid.IsInBounds(tier, row, col))
            {
                return false;
            }

            int idx = PackIndex(tier, row, col);
            return idx >= 0 && idx < _totalCells && _isDecaying[idx];
        }

        public float GetCellDecayRemaining(int tier, int row, int col)
        {
            if (!_grid.IsInBounds(tier, row, col))
            {
                return 0f;
            }

            int idx = PackIndex(tier, row, col);
            return (idx >= 0 && idx < _totalCells && _isDecaying[idx]) ? _remainingSec[idx] : 0f;
        }

        public float GetChiselCooldown(string peerId)
        {
            string norm = DeathrunPeerIdHelper.NormalizePeerId(peerId);
            if (string.IsNullOrEmpty(norm))
            {
                return 0f;
            }

            return _chiselCooldowns.TryGetValue(norm, out float cd) ? Math.Max(0f, cd) : 0f;
        }

        public bool TriggerFootstepDecay(int tier, int row, int col, out SpleefDecayEntry entry)
        {
            entry = null;
            if (!_grid.IsInBounds(tier, row, col))
            {
                return false;
            }

            DerbyGridCell cell = _grid.GetCell(tier, row, col);
            if (cell == null || cell.IsDestroyed)
            {
                return false;
            }

            int idx = PackIndex(tier, row, col);
            if (idx < 0 || idx >= _totalCells || _isDecaying[idx])
            {
                return false;
            }

            _isDecaying[idx] = true;
            _remainingSec[idx] = TileDecaySec;
            _totalSec[idx] = TileDecaySec;
            _activeDecayIndices.Add(idx);
            _pendingWarnIndices.Add(idx);

            entry = new SpleefDecayEntry
            {
                CellIndex = idx,
                Tier = tier,
                Row = row,
                Col = col,
                RemainingSec = TileDecaySec,
                TotalSec = TileDecaySec
            };
            return true;
        }

        public SpleefTickResult Tick(float dt)
        {
            var result = new SpleefTickResult();
            float step = dt > 0f ? dt : 0f;

            // Emit warning-started cell indices queued since previous tick
            for (int i = 0; i < _pendingWarnIndices.Count; i++)
            {
                int idx = _pendingWarnIndices[i];
                if (idx >= 0 && idx < _totalCells && _isDecaying[idx])
                {
                    UnpackIndex(idx, out int t, out int r, out int c);
                    result.WarningStartedCellIndices.Add(idx);
                    result.NewlyTriggered.Add(new SpleefDecayEntry
                    {
                        CellIndex = idx,
                        Tier = t,
                        Row = r,
                        Col = c,
                        RemainingSec = _remainingSec[idx],
                        TotalSec = _totalSec[idx]
                    });
                }
            }

            _pendingWarnIndices.Clear();

            // Tick chisel cooldowns
            if (step > 0f && _chiselCooldowns.Count > 0)
            {
                _cooldownKeysScratch.Clear();
                foreach (string key in _chiselCooldowns.Keys)
                {
                    _cooldownKeysScratch.Add(key);
                }

                for (int i = 0; i < _cooldownKeysScratch.Count; i++)
                {
                    string key = _cooldownKeysScratch[i];
                    float next = _chiselCooldowns[key] - step;
                    if (next <= 0f)
                    {
                        _chiselCooldowns.Remove(key);
                    }
                    else
                    {
                        _chiselCooldowns[key] = next;
                    }
                }
            }

            // Advance active decay countdowns and crumble expired cells
            for (int i = _activeDecayIndices.Count - 1; i >= 0; i--)
            {
                int idx = _activeDecayIndices[i];
                if (!_isDecaying[idx])
                {
                    _activeDecayIndices.RemoveAt(i);
                    continue;
                }

                _remainingSec[idx] -= step;
                if (_remainingSec[idx] <= 0f)
                {
                    _isDecaying[idx] = false;
                    _remainingSec[idx] = 0f;
                    _activeDecayIndices.RemoveAt(i);

                    UnpackIndex(idx, out int t, out int r, out int c);
                    DerbyGridCell cell = _grid.GetCell(t, r, c);
                    if (cell != null && !cell.IsDestroyed)
                    {
                        cell.IsDestroyed = true;
                        cell.Hp = 0;
                        cell.Powerup = null;
                        result.NewlyCrumbledCellIndices.Add(idx);
                        result.NewlyCrumbledCells.Add(cell);
                    }
                }
            }

            return result;
        }

        public bool TryChiselTile(
            string peerId,
            int tier,
            int row,
            int col,
            out DerbyGridCell chiseledCell,
            out int chiseledCellIndex)
        {
            chiseledCell = null;
            chiseledCellIndex = -1;

            string normPeer = DeathrunPeerIdHelper.NormalizePeerId(peerId);
            if (string.IsNullOrEmpty(normPeer) || GetChiselCooldown(normPeer) > 0.001f)
            {
                return false;
            }

            if (!_grid.IsInBounds(tier, row, col))
            {
                return false;
            }

            DerbyGridCell cell = _grid.GetCell(tier, row, col);
            if (cell == null || cell.IsDestroyed)
            {
                return false;
            }

            int idx = PackIndex(tier, row, col);
            if (idx >= 0 && idx < _totalCells && _isDecaying[idx])
            {
                _isDecaying[idx] = false;
                _remainingSec[idx] = 0f;
            }

            cell.IsDestroyed = true;
            cell.Hp = 0;
            cell.Powerup = null;
            _chiselCooldowns[normPeer] = ChiselCooldownSec;

            chiseledCell = cell;
            chiseledCellIndex = idx;
            return true;
        }

        public float[,] BuildDecayRemainingMap(int tier)
        {
            var map = new float[_grid.Rows, _grid.Cols];
            if (tier < 0 || tier >= _grid.Tiers)
            {
                return map;
            }

            for (int r = 0; r < _grid.Rows; r++)
            {
                for (int c = 0; c < _grid.Cols; c++)
                {
                    int idx = PackIndex(tier, r, c);
                    if (_isDecaying[idx])
                    {
                        map[r, c] = Math.Max(0.01f, _remainingSec[idx]);
                    }
                }
            }

            return map;
        }
    }

    public sealed class HotPotatoHolderState
    {
        public string PeerId { get; set; } = string.Empty;
        public float FuseRemainingSec { get; set; }
        public float FuseMaxSec { get; set; }
        public string LastPasserPeerId { get; set; } = string.Empty;
        public float PassBackImmunitySec { get; set; }
    }

    public sealed class HotPotatoPassEvent
    {
        public int ArcId { get; set; }
        public string FromPeerId { get; set; } = string.Empty;
        public string ToPeerId { get; set; } = string.Empty;
        public Vec3Data FromPos { get; set; }
        public Vec3Data ToPos { get; set; }
    }

    public sealed class HotPotatoTickResult
    {
        public List<string> EliminatedPeerIds { get; } = new List<string>();
        public bool StartedNewCycle { get; set; }
        public bool RoundComplete { get; set; }
        public string WinnerPeerId { get; set; } = string.Empty;
    }

    /// <summary>
    /// Pure-C# Hot Potato (Cursed Surtling Core) simulation:
    /// 1 or 2 holders (>= 7 alive -> 2 holders), shrinking fuse (15s -> 7s floor),
    /// +18% holder sprint multiplier, 0.75s pass-back immunity, 4.2m pass radius,
    /// 1-per-fuse clean-runner Smoke Juke, and holder elimination -> next fuse -> last-standing win.
    /// Never uses Queue&lt;T&gt;.
    /// </summary>
    public sealed class HotPotatoSimulation
    {
        public const float DefaultInitialFuseSec = 15.0f;
        public const float DefaultFuseShrinkPerCycleSec = 1.5f;
        public const float DefaultFuseFloorSec = 7.0f;
        public const float DefaultHolderSprintMultiplier = 1.18f;
        public const float DefaultPassBackImmunitySec = 0.75f;
        public const float DefaultPassRadiusMeters = 4.2f;
        public const float DefaultJukeCooldownSec = 6.0f;
        public const float MinClutchPassFuseFloorSec = 0.35f;
        public const int DualHolderPlayerThreshold = 7;

        private readonly Random _rng;
        private readonly List<HotPotatoHolderState> _holders = new List<HotPotatoHolderState>(4);
        private readonly List<string> _previousInitialHolders = new List<string>(4);
        private readonly HashSet<string> _usedJukePeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _jukeCooldowns =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _jukeKeyScratch = new List<string>(16);
        private int _nextArcId = 1;

        public float InitialFuseSec { get; set; }
        public float FuseShrinkPerCycleSec { get; set; }
        public float FuseFloorSec { get; set; }
        public float HolderSprintMultiplier { get; set; }
        public float PassBackImmunitySec { get; set; }
        public float PassRadiusMeters { get; set; }
        public float JukeCooldownSec { get; set; }

        public int CycleIndex { get; private set; }
        public bool IsRoundComplete { get; private set; }
        public string WinnerPeerId { get; private set; } = string.Empty;
        public HotPotatoPassEvent LastPassEvent { get; private set; }
        public IReadOnlyList<HotPotatoHolderState> ActiveHolders => _holders;

        public HotPotatoSimulation(
            int randomSeed = 4242,
            float initialFuseSec = DefaultInitialFuseSec,
            float fuseShrinkPerCycleSec = DefaultFuseShrinkPerCycleSec,
            float fuseFloorSec = DefaultFuseFloorSec,
            float passRadiusMeters = DefaultPassRadiusMeters,
            float passBackImmunitySec = DefaultPassBackImmunitySec,
            float holderSprintMultiplier = DefaultHolderSprintMultiplier)
        {
            _rng = new Random(randomSeed);
            InitialFuseSec = initialFuseSec >= 3f ? initialFuseSec : DefaultInitialFuseSec;
            FuseShrinkPerCycleSec = fuseShrinkPerCycleSec >= 0f ? fuseShrinkPerCycleSec : DefaultFuseShrinkPerCycleSec;
            FuseFloorSec = fuseFloorSec >= 2f ? fuseFloorSec : DefaultFuseFloorSec;
            PassRadiusMeters = passRadiusMeters >= 1f ? passRadiusMeters : DefaultPassRadiusMeters;
            PassBackImmunitySec = passBackImmunitySec >= 0f ? passBackImmunitySec : DefaultPassBackImmunitySec;
            HolderSprintMultiplier = holderSprintMultiplier >= 1f ? holderSprintMultiplier : DefaultHolderSprintMultiplier;
            JukeCooldownSec = DefaultJukeCooldownSec;
        }

        public float ComputeFuseForCycle(int cycleIndex)
        {
            int safeCycle = Math.Max(0, cycleIndex);
            float shrunk = InitialFuseSec - (FuseShrinkPerCycleSec * safeCycle);
            return Math.Max(FuseFloorSec, shrunk);
        }

        public bool StartNextCycle(IReadOnlyList<string> alivePeerIds, int? forcedHolderCount = null)
        {
            _holders.Clear();
            _usedJukePeers.Clear();
            _jukeCooldowns.Clear();

            List<string> alive = CollectNormalizedUniquePeers(alivePeerIds);
            if (alive.Count <= 1)
            {
                IsRoundComplete = true;
                WinnerPeerId = alive.Count == 1 ? alive[0] : string.Empty;
                return false;
            }

            IsRoundComplete = false;
            WinnerPeerId = string.Empty;

            int maxAllowedHolders = Math.Min(2, alive.Count - 1);
            int targetHolders = forcedHolderCount.HasValue
                ? Math.Max(1, Math.Min(maxAllowedHolders, forcedHolderCount.Value))
                : (alive.Count >= DualHolderPlayerThreshold ? 2 : 1);
            targetHolders = Math.Min(targetHolders, maxAllowedHolders);

            float fuseSec = ComputeFuseForCycle(CycleIndex);
            var candidates = new List<string>(alive.Count);

            // Prefer players who did not start the immediately preceding cycle as holders
            for (int i = 0; i < alive.Count; i++)
            {
                if (!ContainsPeer(_previousInitialHolders, alive[i]))
                {
                    candidates.Add(alive[i]);
                }
            }

            if (candidates.Count < targetHolders)
            {
                candidates.Clear();
                candidates.AddRange(alive);
            }

            _previousInitialHolders.Clear();
            for (int h = 0; h < targetHolders && candidates.Count > 0; h++)
            {
                int pickIdx = _rng.Next(0, candidates.Count);
                string chosen = candidates[pickIdx];
                candidates.RemoveAt(pickIdx);
                _previousInitialHolders.Add(chosen);
                _holders.Add(new HotPotatoHolderState
                {
                    PeerId = chosen,
                    FuseRemainingSec = fuseSec,
                    FuseMaxSec = fuseSec,
                    LastPasserPeerId = string.Empty,
                    PassBackImmunitySec = 0f
                });
            }

            return _holders.Count > 0;
        }

        public bool IsHolder(string peerId)
        {
            return TryGetHolderState(peerId, out _);
        }

        public bool TryGetHolderState(string peerId, out HotPotatoHolderState state)
        {
            state = null;
            string norm = DeathrunPeerIdHelper.NormalizePeerId(peerId);
            if (string.IsNullOrEmpty(norm))
            {
                return false;
            }

            for (int i = 0; i < _holders.Count; i++)
            {
                if (DeathrunPeerIdHelper.AreSamePeer(_holders[i].PeerId, norm))
                {
                    state = _holders[i];
                    return true;
                }
            }

            return false;
        }

        public float GetPrimaryFuseRemaining()
        {
            if (_holders.Count == 0)
            {
                return 0f;
            }

            float minFuse = _holders[0].FuseRemainingSec;
            for (int i = 1; i < _holders.Count; i++)
            {
                if (_holders[i].FuseRemainingSec < minFuse)
                {
                    minFuse = _holders[i].FuseRemainingSec;
                }
            }

            return Math.Max(0f, minFuse);
        }

        public float GetPrimaryFuseMax()
        {
            if (_holders.Count == 0)
            {
                return ComputeFuseForCycle(CycleIndex);
            }

            float minFuse = _holders[0].FuseRemainingSec;
            float maxForMin = _holders[0].FuseMaxSec;
            for (int i = 1; i < _holders.Count; i++)
            {
                if (_holders[i].FuseRemainingSec < minFuse)
                {
                    minFuse = _holders[i].FuseRemainingSec;
                    maxForMin = _holders[i].FuseMaxSec;
                }
            }

            return Math.Max(1f, maxForMin);
        }

        public bool TryPassCore(
            string fromPeerId,
            string toPeerId,
            Vec3Data fromPos,
            Vec3Data toPos,
            IReadOnlyList<string> alivePeerIds,
            out HotPotatoPassEvent passEvent,
            float rangeToleranceMeters = 0f)
        {
            passEvent = null;
            string normFrom = DeathrunPeerIdHelper.NormalizePeerId(fromPeerId);
            string normTo = DeathrunPeerIdHelper.NormalizePeerId(toPeerId);
            if (string.IsNullOrEmpty(normFrom) ||
                string.IsNullOrEmpty(normTo) ||
                DeathrunPeerIdHelper.AreSamePeer(normFrom, normTo))
            {
                return false;
            }

            if (!TryGetHolderState(normFrom, out HotPotatoHolderState holder))
            {
                return false;
            }

            if (IsHolder(normTo))
            {
                return false;
            }

            if (alivePeerIds != null && !ContainsPeer(alivePeerIds, normTo))
            {
                return false;
            }

            float maxDist = PassRadiusMeters + Math.Max(0f, rangeToleranceMeters);
            if (Vec3Data.Distance(fromPos, toPos) > maxDist)
            {
                return false;
            }

            // 0.75s pass-back immunity prevents instant ping-pong back to the previous passer
            if (holder.PassBackImmunitySec > 0.001f &&
                !string.IsNullOrEmpty(holder.LastPasserPeerId) &&
                DeathrunPeerIdHelper.AreSamePeer(holder.LastPasserPeerId, normTo))
            {
                return false;
            }

            holder.PeerId = normTo;
            holder.LastPasserPeerId = normFrom;
            holder.PassBackImmunitySec = PassBackImmunitySec;
            if (holder.FuseRemainingSec < MinClutchPassFuseFloorSec)
            {
                holder.FuseRemainingSec = MinClutchPassFuseFloorSec;
            }

            passEvent = new HotPotatoPassEvent
            {
                ArcId = _nextArcId++,
                FromPeerId = normFrom,
                ToPeerId = normTo,
                FromPos = fromPos,
                ToPos = toPos
            };
            LastPassEvent = passEvent;
            return true;
        }

        public bool CanUseJuke(string peerId)
        {
            string norm = DeathrunPeerIdHelper.NormalizePeerId(peerId);
            if (string.IsNullOrEmpty(norm) || IsHolder(norm))
            {
                return false;
            }

            if (_usedJukePeers.Contains(norm))
            {
                return false;
            }

            return !_jukeCooldowns.TryGetValue(norm, out float cd) || cd <= 0.001f;
        }

        public bool TryUseJuke(string peerId)
        {
            if (!CanUseJuke(peerId))
            {
                return false;
            }

            string norm = DeathrunPeerIdHelper.NormalizePeerId(peerId);
            _usedJukePeers.Add(norm);
            _jukeCooldowns[norm] = JukeCooldownSec;
            return true;
        }

        public float GetJukeCooldown(string peerId)
        {
            string norm = DeathrunPeerIdHelper.NormalizePeerId(peerId);
            if (string.IsNullOrEmpty(norm))
            {
                return 0f;
            }

            return _jukeCooldowns.TryGetValue(norm, out float cd) ? Math.Max(0f, cd) : 0f;
        }

        public List<string> CopyUsedJukePeerIds()
        {
            var list = new List<string>(_usedJukePeers.Count);
            foreach (string id in _usedJukePeers)
            {
                list.Add(id);
            }

            return list;
        }

        public HotPotatoTickResult Tick(float dt, IReadOnlyList<string> alivePeerIds)
        {
            var result = new HotPotatoTickResult();
            float step = dt > 0f ? dt : 0f;

            if (step > 0f && _jukeCooldowns.Count > 0)
            {
                _jukeKeyScratch.Clear();
                foreach (string k in _jukeCooldowns.Keys)
                {
                    _jukeKeyScratch.Add(k);
                }

                for (int i = 0; i < _jukeKeyScratch.Count; i++)
                {
                    string k = _jukeKeyScratch[i];
                    float next = _jukeCooldowns[k] - step;
                    if (next <= 0f)
                    {
                        _jukeCooldowns.Remove(k);
                    }
                    else
                    {
                        _jukeCooldowns[k] = next;
                    }
                }
            }

            for (int i = _holders.Count - 1; i >= 0; i--)
            {
                HotPotatoHolderState h = _holders[i];
                if (h.PassBackImmunitySec > 0f)
                {
                    h.PassBackImmunitySec = Math.Max(0f, h.PassBackImmunitySec - step);
                }

                h.FuseRemainingSec -= step;
                if (h.FuseRemainingSec <= 0f)
                {
                    h.FuseRemainingSec = 0f;
                    result.EliminatedPeerIds.Add(h.PeerId);
                    _holders.RemoveAt(i);
                }
            }

            if (result.EliminatedPeerIds.Count > 0)
            {
                List<string> remaining = CollectNormalizedUniquePeers(alivePeerIds);
                for (int i = remaining.Count - 1; i >= 0; i--)
                {
                    if (ContainsPeer(result.EliminatedPeerIds, remaining[i]))
                    {
                        remaining.RemoveAt(i);
                    }
                }

                if (remaining.Count <= 1)
                {
                    _holders.Clear();
                    IsRoundComplete = true;
                    WinnerPeerId = remaining.Count == 1 ? remaining[0] : string.Empty;
                    result.RoundComplete = true;
                    result.WinnerPeerId = WinnerPeerId;
                }
                else if (_holders.Count == 0)
                {
                    CycleIndex++;
                    StartNextCycle(remaining);
                    result.StartedNewCycle = true;
                }
            }

            return result;
        }

        /// <summary>
        /// Handles external eliminations (e.g. void fall below DerbyKillFloorY) so the round
        /// never stalls if a Cursed Core holder falls off the arena.
        /// </summary>
        public bool HandleParticipantEliminatedExternally(string peerId, IReadOnlyList<string> remainingAlivePeerIds)
        {
            string norm = DeathrunPeerIdHelper.NormalizePeerId(peerId);
            bool removedHolder = false;
            float preservedFuse = 0f;

            for (int i = _holders.Count - 1; i >= 0; i--)
            {
                if (DeathrunPeerIdHelper.AreSamePeer(_holders[i].PeerId, norm))
                {
                    preservedFuse = _holders[i].FuseRemainingSec;
                    _holders.RemoveAt(i);
                    removedHolder = true;
                }
            }

            List<string> remaining = CollectNormalizedUniquePeers(remainingAlivePeerIds);
            for (int i = remaining.Count - 1; i >= 0; i--)
            {
                if (DeathrunPeerIdHelper.AreSamePeer(remaining[i], norm))
                {
                    remaining.RemoveAt(i);
                }
            }

            if (remaining.Count <= 1)
            {
                _holders.Clear();
                IsRoundComplete = true;
                WinnerPeerId = remaining.Count == 1 ? remaining[0] : string.Empty;
                return true;
            }

            if (!removedHolder)
            {
                return false;
            }

            if (_holders.Count == 0)
            {
                CycleIndex++;
                StartNextCycle(remaining);
                return true;
            }

            // Dual-core case where one holder fell: assign the dropped core to a random non-holder
            var nonHolders = new List<string>(remaining.Count);
            for (int i = 0; i < remaining.Count; i++)
            {
                if (!IsHolder(remaining[i]))
                {
                    nonHolders.Add(remaining[i]);
                }
            }

            if (nonHolders.Count > 0)
            {
                string nextHolder = nonHolders[_rng.Next(0, nonHolders.Count)];
                float safeFuse = Math.Max(5.0f, preservedFuse);
                _holders.Add(new HotPotatoHolderState
                {
                    PeerId = nextHolder,
                    FuseRemainingSec = safeFuse,
                    FuseMaxSec = Math.Max(safeFuse, ComputeFuseForCycle(CycleIndex)),
                    LastPasserPeerId = string.Empty,
                    PassBackImmunitySec = 0f
                });
            }

            return true;
        }

        private static List<string> CollectNormalizedUniquePeers(IReadOnlyList<string> peerIds)
        {
            var list = new List<string>(peerIds != null ? peerIds.Count : 0);
            if (peerIds == null)
            {
                return list;
            }

            for (int i = 0; i < peerIds.Count; i++)
            {
                string norm = DeathrunPeerIdHelper.NormalizePeerId(peerIds[i]);
                if (!string.IsNullOrEmpty(norm) && !ContainsPeer(list, norm))
                {
                    list.Add(norm);
                }
            }

            return list;
        }

        private static bool ContainsPeer(IReadOnlyList<string> list, string peerId)
        {
            if (list == null || string.IsNullOrEmpty(peerId))
            {
                return false;
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (DeathrunPeerIdHelper.AreSamePeer(list[i], peerId))
                {
                    return true;
                }
            }

            return false;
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
