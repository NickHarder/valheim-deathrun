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
        public float FloeRadius { get; set; } = DerbyGridSimulation.DefaultTileSpacing * 0.5f;
        public float FloeYawDeg { get; set; }
        public float FloeScale { get; set; } = 1.0f;
        public int FloeVariantIndex { get; set; }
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
    /// Deterministic pure-C# Organic Voronoi Sea-Ice Floe Archipelago layout math for water-level
    /// Glacier Spleef (<c>DeepNorthShatterRink</c> / <c>RunicSpleef</c>).
    /// Maps 26 well-spaced organic Voronoi ice floes (1 hero centerpiece + 8 inner ring + 17 outer ring)
    /// onto unique Tier-0 cells of the 3x11x11 (363-cell / 46-byte bitmask) Derby grid while guaranteeing
    /// real 0.80m+ dark arctic ocean channels between every neighboring floe and >3.3m clearance from the
    /// 4 diagonal stone watchtower pedestals at (+-13.8, +-13.8) (radius ~19.5m). Never uses Queue&lt;T&gt;.
    /// </summary>
    public static class GlacierArchipelagoMath
    {
        public const int FloeVariantCount = 5;
        public const int ArchipelagoFloeCount = 26;
        public const float WatchtowerRingOffset = 13.8f;
        public const float WatchtowerCapTopY = 33.40f;
        public const float WatchtowerBaseY = 24.0f;
        public const float CameraCorridorMinAzimuthDeg = 20.0f;
        public const float CameraCorridorMaxAzimuthDeg = 65.0f;

        public readonly struct GlacierFloeSpec
        {
            public readonly int Row;
            public readonly int Col;
            public readonly float RelX;
            public readonly float RelZ;
            public readonly float RelYOffset;
            public readonly float YawDeg;
            public readonly float Scale;
            public readonly int VariantIndex;
            public readonly float EffectiveRadius;

            public GlacierFloeSpec(
                int row,
                int col,
                float relX,
                float relZ,
                float relYOffset,
                float yawDeg,
                float scale,
                int variantIndex,
                float effectiveRadius)
            {
                Row = row;
                Col = col;
                RelX = relX;
                RelZ = relZ;
                RelYOffset = relYOffset;
                YawDeg = yawDeg;
                Scale = scale;
                VariantIndex = variantIndex;
                EffectiveRadius = effectiveRadius;
            }
        }

        // Exact convex-hull verified 26-floe Voronoi archipelago:
        //   - Center hero floe (5,5): scale 1.48x (~6.45m wide), Y offset 0.000m (exact 30.95m)
        //   - Inner organic ring (8 floes): radius ~7.2..8.1m, skipping adjacent cartesian neighbors
        //   - Outer organic ring (17 floes): radius ~13.5..15.8m, max archipelago radius 17.95m
        //   - Min pairwise 2D polygon edge-to-edge water channel: 0.800m; min radial clearance: 0.488m
        private static readonly GlacierFloeSpec[] FloeSpecs =
        {
            new GlacierFloeSpec( 5,  5,  +0.000f,  +0.000f, +0.000f,  18.0f, 1.480f, 2, 3.183f),
            new GlacierFloeSpec( 5,  8,  +7.290f,  -0.382f, -0.022f,  62.0f, 1.000f, 0, 2.105f),
            new GlacierFloeSpec( 7,  7,  +5.515f,  +5.515f, -0.011f, 126.0f, 1.035f, 4, 2.258f),
            new GlacierFloeSpec( 8,  5,  -0.159f,  +7.359f, +0.000f, 190.0f, 1.070f, 3, 2.316f),
            new GlacierFloeSpec( 7,  3,  -5.443f,  +5.728f, +0.011f, 254.0f, 1.105f, 2, 2.376f),
            new GlacierFloeSpec( 5,  2,  -7.300f,  +0.000f, +0.022f, 318.0f, 1.000f, 0, 2.105f),
            new GlacierFloeSpec( 3,  3,  -5.219f,  -5.797f, -0.022f,  22.0f, 1.035f, 4, 2.258f),
            new GlacierFloeSpec( 2,  5,  -0.382f,  -7.290f, -0.011f,  86.0f, 1.070f, 3, 2.316f),
            new GlacierFloeSpec( 3,  7,  +5.515f,  -5.515f, +0.000f, 150.0f, 0.960f, 1, 2.061f),
            new GlacierFloeSpec( 5, 10, +13.471f,  +2.634f, -0.026f,  47.5f, 0.960f, 2, 2.064f),
            new GlacierFloeSpec( 7, 10, +11.823f,  +7.379f, -0.013f,  97.7f, 1.056f, 3, 2.285f),
            new GlacierFloeSpec( 8,  9,  +8.248f, +11.165f, +0.000f, 147.9f, 1.024f, 4, 2.234f),
            new GlacierFloeSpec(10,  8,  +4.369f, +14.398f, +0.013f, 198.0f, 0.992f, 0, 2.088f),
            new GlacierFloeSpec(10,  6,  -1.517f, +13.817f, +0.026f, 185.2f, 0.950f, 1, 2.040f),
            new GlacierFloeSpec(10,  4,  -6.865f, +13.841f, -0.026f, 298.4f, 1.056f, 2, 2.271f),
            new GlacierFloeSpec( 9,  2, -10.073f,  +9.211f, -0.013f, 348.6f, 1.024f, 4, 2.234f),
            new GlacierFloeSpec( 8,  1, -14.165f,  +5.513f, +0.000f,  38.7f, 0.992f, 3, 2.147f),
            new GlacierFloeSpec( 6,  0, -14.154f,  +0.120f, +0.013f,  88.9f, 0.960f, 0, 2.021f),
            new GlacierFloeSpec( 4,  0, -13.951f,  -5.471f, +0.026f, 139.1f, 1.056f, 2, 2.271f),
            new GlacierFloeSpec( 2,  1, -10.244f,  -9.321f, -0.026f, 189.3f, 1.024f, 4, 2.234f),
            new GlacierFloeSpec( 1,  2,  -6.908f, -13.820f, -0.013f, 333.4f, 0.950f, 1, 2.040f),
            new GlacierFloeSpec( 0,  4,  -1.280f, -13.590f, +0.000f, 289.6f, 0.960f, 3, 2.078f),
            new GlacierFloeSpec( 0,  6,  +3.947f, -14.785f, +0.013f, 339.8f, 1.056f, 0, 2.223f),
            new GlacierFloeSpec( 0,  8,  +8.165f, -11.278f, +0.026f,  30.0f, 1.024f, 2, 2.202f),
            new GlacierFloeSpec( 2,  9, +11.886f,  -7.529f, -0.026f,  80.1f, 0.992f, 4, 2.164f),
            new GlacierFloeSpec( 3, 10, +13.920f,  -2.361f, -0.013f, 130.3f, 0.960f, 3, 2.078f)
        };

        public static IReadOnlyList<GlacierFloeSpec> ArchipelagoFloes => FloeSpecs;

        public static bool TryGetFloeSpec(int row, int col, out GlacierFloeSpec spec)
        {
            for (int i = 0; i < FloeSpecs.Length; i++)
            {
                if (FloeSpecs[i].Row == row && FloeSpecs[i].Col == col)
                {
                    spec = FloeSpecs[i];
                    return true;
                }
            }

            spec = default;
            return false;
        }

        public static bool IsActiveArchipelagoCell(int tier, int row, int col)
        {
            return tier == 0 && TryGetFloeSpec(row, col, out _);
        }

        public static bool TryComputeGlacierFloePose(
            int tier,
            int row,
            int col,
            Vec3Data origin,
            out Vec3Data worldPos,
            out float yawDeg,
            out Vec3Data scale,
            out int variantIndex,
            out float effectiveRadius)
        {
            if (tier == 0 && TryGetFloeSpec(row, col, out GlacierFloeSpec spec))
            {
                float topTierY = origin.Y + ((DerbyGridSimulation.DefaultTiers - 1) * DerbyGridSimulation.DefaultTierSpacingY);
                worldPos = new Vec3Data(
                    origin.X + spec.RelX,
                    topTierY + spec.RelYOffset,
                    origin.Z + spec.RelZ);
                yawDeg = spec.YawDeg;
                scale = new Vec3Data(spec.Scale, 1.0f, spec.Scale);
                variantIndex = spec.VariantIndex;
                effectiveRadius = spec.EffectiveRadius;
                return true;
            }

            worldPos = Vec3Data.Zero;
            yawDeg = 0f;
            scale = new Vec3Data(1f, 1f, 1f);
            variantIndex = 0;
            effectiveRadius = DerbyGridSimulation.DefaultTileSpacing * 0.5f;
            return false;
        }

        public static void ComputeGlacierFloePose(
            int tier,
            int row,
            int col,
            Vec3Data origin,
            out Vec3Data worldPos,
            out float yawDeg,
            out Vec3Data scale,
            out int variantIndex)
        {
            if (TryComputeGlacierFloePose(tier, row, col, origin, out worldPos, out yawDeg, out scale, out variantIndex, out _))
            {
                return;
            }

            // Deterministic organic fallback for non-archipelago cells (e.g., sky-level ShatterRink)
            float halfRow = (DerbyGridSimulation.DefaultRows - 1) * 0.5f;
            float halfCol = (DerbyGridSimulation.DefaultCols - 1) * 0.5f;
            float baseY = origin.Y + ((DerbyGridSimulation.DefaultTiers - 1 - tier) * DerbyGridSimulation.DefaultTierSpacingY);

            int hash = unchecked((tier * 73856093) ^ (row * 19349663) ^ (col * 83492791));
            uint uhash = unchecked((uint)hash);
            variantIndex = (int)(uhash % FloeVariantCount);
            yawDeg = ((uhash >> 4) % 360u);
            float jitterNormY = ((((uhash >> 13) & 0xFFu) / 255f) * 2f) - 1f;
            float yOffset = (row == 5 && col == 5) ? 0f : (jitterNormY * 0.025f);
            float scaleNorm = ((uhash >> 21) & 0x3Fu) / 63f;
            float uniformScale = 0.95f + (scaleNorm * 0.18f);

            worldPos = new Vec3Data(
                origin.X + ((col - halfCol) * DerbyGridSimulation.DefaultTileSpacing),
                baseY + yOffset,
                origin.Z + ((row - halfRow) * DerbyGridSimulation.DefaultTileSpacing));
            scale = new Vec3Data(uniformScale, 1.0f, uniformScale);
        }

#if !UNIT_TESTS
        public static void ComputeGlacierFloePose(
            int tier,
            int row,
            int col,
            UnityEngine.Vector3 origin,
            out UnityEngine.Vector3 worldPos,
            out float yawDeg,
            out UnityEngine.Vector3 scale,
            out int variantIndex)
        {
            ComputeGlacierFloePose(
                tier,
                row,
                col,
                new Vec3Data(origin.x, origin.y, origin.z),
                out Vec3Data purePos,
                out yawDeg,
                out Vec3Data pureScale,
                out variantIndex);
            worldPos = new UnityEngine.Vector3(purePos.X, purePos.Y, purePos.Z);
            scale = new UnityEngine.Vector3(pureScale.X, pureScale.Y, pureScale.Z);
        }
#endif

        public static float ComputeMinimumInterFloeChannelMeters()
        {
            float minGap = float.MaxValue;
            for (int i = 0; i < FloeSpecs.Length; i++)
            {
                GlacierFloeSpec a = FloeSpecs[i];
                for (int j = i + 1; j < FloeSpecs.Length; j++)
                {
                    GlacierFloeSpec b = FloeSpecs[j];
                    float dx = a.RelX - b.RelX;
                    float dz = a.RelZ - b.RelZ;
                    float centerDist = (float)Math.Sqrt((dx * dx) + (dz * dz));
                    float gap = centerDist - (a.EffectiveRadius + b.EffectiveRadius);
                    if (gap < minGap)
                    {
                        minGap = gap;
                    }
                }
            }

            return minGap;
        }
    }

    /// <summary>
    /// Pure-C# 3-tier x 11x11 multi-tier grid simulation for Ice-Skate &amp; Basalt Knockback Derby,
    /// Runic Spleef, and Hot Potato.
    /// Supports carved layout masks (preserving the exact 3x11x11 363-cell / 46-byte bitmask contract),
    /// organic Voronoi sea-ice archipelago floes for water-level Glacier Spleef,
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
        private readonly float _originX;
        private readonly float _baseY;
        private readonly float _originZ;
        private int _nextBombId = 1;

        public int Tiers { get; }
        public int Rows { get; }
        public int Cols { get; }
        public DerbyGridLayoutKind LayoutKind { get; private set; } = DerbyGridLayoutKind.Standard;
        public bool IsGlacierArchipelago { get; private set; }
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
            _originX = originX;
            _baseY = baseY;
            _originZ = originZ;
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
                            WorldZ = originZ + ((r - halfRow) * DefaultTileSpacing),
                            FloeRadius = DefaultTileSpacing * 0.5f,
                            FloeYawDeg = 0f,
                            FloeScale = 1.0f,
                            FloeVariantIndex = 0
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
            else if (DeathrunGroundedMath.IsWaterLevelGlacierSpleefOriginY(baseY))
            {
                ApplyGlacierArchipelagoLayout();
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
        /// For water-level Glacier Spleef (<see cref="DeathrunGroundedMath.IsWaterLevelGlacierSpleefOriginY"/>),
        /// <see cref="DerbyGridLayoutKind.ShatterRink"/> automatically activates the 26-floe Organic Voronoi
        /// Sea-Ice Archipelago layout on Tier 0 with exact organic world coordinates and floe radii.
        /// </summary>
        public void ApplyLayoutKind(DerbyGridLayoutKind layoutKind)
        {
            LayoutKind = layoutKind;
            IsGlacierArchipelago = false;

            if (layoutKind == DerbyGridLayoutKind.ShatterRink &&
                DeathrunGroundedMath.IsWaterLevelGlacierSpleefOriginY(_baseY))
            {
                ApplyGlacierArchipelagoLayout();
                return;
            }

            int midRow = Rows / 2;
            int midCol = Cols / 2;
            float halfRow = (Rows - 1) * 0.5f;
            float halfCol = (Cols - 1) * 0.5f;

            for (int t = 0; t < Tiers; t++)
            {
                float worldY = _baseY + ((Tiers - 1 - t) * DefaultTierSpacingY);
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
                        cell.WorldX = _originX + ((c - halfCol) * DefaultTileSpacing);
                        cell.WorldY = worldY;
                        cell.WorldZ = _originZ + ((r - halfRow) * DefaultTileSpacing);
                        cell.FloeRadius = DefaultTileSpacing * 0.5f;
                        cell.FloeYawDeg = 0f;
                        cell.FloeScale = 1.0f;
                        cell.FloeVariantIndex = 0;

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
        /// Activates the 26-floe Organic Voronoi Sea-Ice Archipelago on Tier 0 while preserving the exact
        /// 3x11x11 (363-cell / 46-byte bitmask) wire contract. Each active floe cell stores its exact organic
        /// <see cref="DerbyGridCell.WorldX"/>, <see cref="DerbyGridCell.WorldY"/>, <see cref="DerbyGridCell.WorldZ"/>,
        /// and <see cref="DerbyGridCell.FloeRadius"/> for 1:1 Frost-Pick Chisel &amp; bot navigation hit-testing.
        /// </summary>
        public void ApplyGlacierArchipelagoLayout()
        {
            LayoutKind = DerbyGridLayoutKind.ShatterRink;
            IsGlacierArchipelago = true;

            var origin = new Vec3Data(_originX, _baseY, _originZ);
            float halfRow = (Rows - 1) * 0.5f;
            float halfCol = (Cols - 1) * 0.5f;

            for (int t = 0; t < Tiers; t++)
            {
                float tierY = _baseY + ((Tiers - 1 - t) * DefaultTierSpacingY);
                for (int r = 0; r < Rows; r++)
                {
                    for (int c = 0; c < Cols; c++)
                    {
                        DerbyGridCell cell = _grid[t, r, c];
                        cell.Powerup = null;
                        cell.IsAshstone = false;

                        if (t == 0 && GlacierArchipelagoMath.TryComputeGlacierFloePose(
                                0,
                                r,
                                c,
                                origin,
                                out Vec3Data floePos,
                                out float yawDeg,
                                out Vec3Data floeScale,
                                out int variantIdx,
                                out float effectiveRadius))
                        {
                            cell.IsDestroyed = false;
                            cell.Hp = 1;
                            cell.WorldX = floePos.X;
                            cell.WorldY = floePos.Y;
                            cell.WorldZ = floePos.Z;
                            cell.FloeRadius = effectiveRadius;
                            cell.FloeYawDeg = yawDeg;
                            cell.FloeScale = floeScale.X;
                            cell.FloeVariantIndex = variantIdx;
                        }
                        else
                        {
                            cell.IsDestroyed = true;
                            cell.Hp = 0;
                            cell.WorldX = _originX + ((c - halfCol) * DefaultTileSpacing);
                            cell.WorldY = tierY;
                            cell.WorldZ = _originZ + ((r - halfRow) * DefaultTileSpacing);
                            cell.FloeRadius = DefaultTileSpacing * 0.5f;
                            cell.FloeYawDeg = 0f;
                            cell.FloeScale = 1.0f;
                            cell.FloeVariantIndex = 0;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Resolves the Derby grid cell at a world position. In Glacier Archipelago mode, hit-tests against
        /// each Tier-0 floe's exact organic <c>(WorldX, WorldZ)</c> center and <see cref="DerbyGridCell.FloeRadius"/>
        /// so Frost-Pick Chisel hits, footstep decay, and bot steering match the visual Voronoi floes 1:1.
        /// </summary>
        public bool TryGetCellAtWorldPos(
            float worldX,
            float worldY,
            float worldZ,
            out DerbyGridCell cell,
            bool intactOnly = false)
        {
            cell = null;
            if (float.IsNaN(worldX) || float.IsNaN(worldY) || float.IsNaN(worldZ))
            {
                return false;
            }

            if (IsGlacierArchipelago)
            {
                DerbyGridCell best = null;
                float bestDistSq = float.MaxValue;

                for (int r = 0; r < Rows; r++)
                {
                    for (int c = 0; c < Cols; c++)
                    {
                        DerbyGridCell candidate = _grid[0, r, c];
                        if (candidate == null || !GlacierArchipelagoMath.IsActiveArchipelagoCell(0, r, c))
                        {
                            continue;
                        }

                        if (intactOnly && candidate.IsDestroyed)
                        {
                            continue;
                        }

                        float dx = worldX - candidate.WorldX;
                        float dz = worldZ - candidate.WorldZ;
                        float distSq = (dx * dx) + (dz * dz);
                        float hitRadius = candidate.FloeRadius * 1.15f;
                        if (distSq <= (hitRadius * hitRadius) && distSq < bestDistSq)
                        {
                            bestDistSq = distSq;
                            best = candidate;
                        }
                    }
                }

                cell = best;
                return cell != null;
            }

            float relY = worldY - _baseY;
            int fromBottom = (int)Math.Round(relY / DefaultTierSpacingY);
            if (fromBottom < 0) fromBottom = 0;
            if (fromBottom >= Tiers) fromBottom = Tiers - 1;
            int tier = (Tiers - 1) - fromBottom;

            float halfRow = (Rows - 1) * 0.5f;
            float halfCol = (Cols - 1) * 0.5f;
            int row = (int)Math.Round(((worldZ - _originZ) / DefaultTileSpacing) + halfRow);
            int col = (int)Math.Round(((worldX - _originX) / DefaultTileSpacing) + halfCol);
            if (!IsInBounds(tier, row, col))
            {
                return false;
            }

            DerbyGridCell found = _grid[tier, row, col];
            if (found == null || (intactOnly && found.IsDestroyed))
            {
                return false;
            }

            cell = found;
            return true;
        }

#if !UNIT_TESTS
        public bool TryGetCellAtWorldPos(UnityEngine.Vector3 worldPos, out DerbyGridCell cell, bool intactOnly = false)
        {
            return TryGetCellAtWorldPos(worldPos.x, worldPos.y, worldPos.z, out cell, intactOnly);
        }
#endif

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

            if (IsGlacierArchipelago &&
                GlacierArchipelagoMath.TryComputeGlacierFloePose(0, chosen.Row, chosen.Col, origin, out Vec3Data floePos, out _, out _, out _, out _))
            {
                worldPos = new Vec3Data(floePos.X, floePos.Y + 0.8f, floePos.Z);
                return true;
            }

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
                    if (IsGlacierArchipelago)
                    {
                        // Prefer the organic inner/outer floe rings for spread spawns; include center hero floe in fallback
                        if (!(r == 5 && c == 5))
                        {
                            ringCells.Add(cell);
                        }
                    }
                    else
                    {
                        float dr = r - halfRow;
                        float dc = c - halfCol;
                        float dist = (float)Math.Sqrt((dr * dr) + (dc * dc));
                        if (dist >= 2.5f && dist <= 4.25f)
                        {
                            ringCells.Add(cell);
                        }
                    }
                }
            }

            List<DerbyGridCell> pool = ringCells.Count > 0 ? ringCells : fallbackCells;
            pool.Sort((a, b) =>
            {
                double angA = IsGlacierArchipelago
                    ? Math.Atan2(a.WorldZ - _originZ, a.WorldX - _originX)
                    : Math.Atan2(a.Row - halfRow, a.Col - halfCol);
                double angB = IsGlacierArchipelago
                    ? Math.Atan2(b.WorldZ - _originZ, b.WorldX - _originX)
                    : Math.Atan2(b.Row - halfRow, b.Col - halfCol);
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
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f)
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
            float step = (!float.IsNaN(dt) && !float.IsInfinity(dt) && dt > 0f) ? dt : 0f;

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

            if (!fromPos.IsFinite() || !toPos.IsFinite())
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
            float step = (!float.IsNaN(dt) && !float.IsInfinity(dt) && dt > 0f) ? dt : 0f;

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
                for (int i = 0; i < result.EliminatedPeerIds.Count; i++)
                {
                    PurgeEliminatedPeerTransientState(result.EliminatedPeerIds[i]);
                }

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
            PurgeEliminatedPeerTransientState(norm);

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

        private void PurgeEliminatedPeerTransientState(string normPeerId)
        {
            if (string.IsNullOrEmpty(normPeerId))
            {
                return;
            }

            _usedJukePeers.Remove(normPeerId);
            _jukeCooldowns.Remove(normPeerId);
            for (int i = 0; i < _holders.Count; i++)
            {
                if (DeathrunPeerIdHelper.AreSamePeer(_holders[i].LastPasserPeerId, normPeerId))
                {
                    _holders[i].LastPasserPeerId = string.Empty;
                    _holders[i].PassBackImmunitySec = 0f;
                }
            }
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

    // ------------------------------------------------------------------------
    // Grounded Biome & Coastal Fjord Placement Math (Pure-C#, Zero Queue<T>)
    // ------------------------------------------------------------------------

    public enum DeathrunPlacementKind
    {
        GroundedLand = 0,
        CoastalFjordViaduct = 1,
        CoastalBayColiseum = 2,
        OpenWorldHere = 3,
        SkyCourseFallback = 4
    }

    public sealed class GroundedPlacementSpec
    {
        public Vec3Data Origin { get; set; }
        public DeathrunPlacementKind PlacementKind { get; set; } = DeathrunPlacementKind.SkyCourseFallback;
        public float KillFloorY { get; set; } = DeathrunConstants.KillFloorY;
        public float DerbyKillFloorY { get; set; } = DeathrunConstants.DerbyKillFloorY;
        public float SeabedY { get; set; } = DeathrunGroundedMath.ViaductSeabedAnchorY;
        public float MinFootprintGroundY { get; set; }
        public float MaxFootprintGroundY { get; set; }
        public bool IsOpenWorldSiege { get; set; }
        public string SiteSummary { get; set; } = string.Empty;
    }

    /// <summary>
    /// Pure-C# placement, pier-anchoring, foundation-skirt, and dynamic kill-floor math
    /// shared by DeathrunGroundedLocator, DeathrunCourseManager, and xUnit tests.
    /// Never uses System.Collections.Generic.Queue&lt;T&gt;.
    /// </summary>
    public static class DeathrunGroundedMath
    {
        public const string PlacementModeGrounded = "Grounded";
        public const string PlacementModeOpenWorld = "OpenWorld";
        public const string PlacementModeSkyFallback = "SkyCourseFallback";
        public const string OpenWorldSiegeCourseName = "OpenWorldSiege";
        public const string OpenWorldRealVillageCourseName = "OpenWorldRealVillage";

        public static readonly string[] RealVillageLocationNames =
        {
            "WoodVillage1",
            "WoodFarm1",
            "DraugrVillage",
            "GoblinCamp2",
            "StoneTowerRuins03",
            "StoneTowerRuins07",
            "StoneTowerRuins08",
            "DvergrTown",
            "Mistlands_Harbor1"
        };

        public const float RealVillagePrivateAreaBufferMeters = 150f;
        public const float ContinuousFoliageSweepIntervalSec = 1.0f;

        public const float SkyAltitudeThresholdY = 5400f;
        public const float OceanWaterLevelY = 30.0f;
        public const float ViaductDeckAltitudeY = 45.0f;
        public const float ViaductKillFloorY = 31.2f;
        public const float ViaductSeabedAnchorY = 20.0f;

        public const float DerbyColiseumOriginY = 36.0f;
        public const float DerbyCoastalKillFloorY = 30.8f;

        // Water-level Glacier Ice-Floe Spleef: seats Tier 0 at Y = 30.95m (~0.95m above Valheim's 30.0m ocean)
        // so polygonal glacier floes genuinely float on the arctic sea without triggering swimming on intact floes.
        public const float SpleefTopTierWaterLevelY = 30.95f;
        public const float SpleefWaterLevelOriginY =
            SpleefTopTierWaterLevelY - ((DerbyGridSimulation.DefaultTiers - 1) * DerbyGridSimulation.DefaultTierSpacingY);
        public const float SpleefWaterLevelKillFloorY = 29.85f;

        public const float GroundedSiegeKillFloorY = -1000f;
        public const float SiegeOriginClearanceY = 0.22f;
        public const float SiegeSkirtEmbedDepth = 2.5f;
        public const float MaxGroundedSiegeReliefMeters = 8.0f;

        public const float SeScanMinX = 1500f;
        public const float SeScanMaxX = 6200f;
        public const float SeScanMinZ = -6200f;
        public const float SeScanMaxZ = -1500f;
        public const float PrivateAreaBufferMeters = 200f;

        public const float CoastalWaterMaxHeightY = 26.0f;
        public const float CoastalShoreMinHeightY = 34.0f;

        public const int SiegeApproachAzimuthCount = 16;
        public const float SiegeApproachMinRadiusMeters = 24.0f;
        public const float SiegeApproachMaxRadiusMeters = 36.0f;
        public const float SiegeApproachDefaultRadiusMeters = 30.0f;
        public const float SiegeApproachMinDryGroundY = 30.8f;
        public const float SiegeApproachMaxSlopeMeters = 6.0f;
        public const int SiegeApproachTargetPortalCount = 4;

        public static string NormalizePlacementMode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return PlacementModeGrounded;
            }

            string t = raw.Trim();
            if (string.Equals(t, PlacementModeSkyFallback, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "Sky", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "SkyArena", StringComparison.OrdinalIgnoreCase))
            {
                return PlacementModeSkyFallback;
            }

            if (string.Equals(t, PlacementModeOpenWorld, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "Here", StringComparison.OrdinalIgnoreCase))
            {
                return PlacementModeOpenWorld;
            }

            return PlacementModeGrounded;
        }

        public static bool IsOpenWorldSiegeCourseName(string courseName)
        {
            return !string.IsNullOrWhiteSpace(courseName) &&
                   string.Equals(courseName.Trim(), OpenWorldSiegeCourseName, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsRealVillageSiegeCourseName(string courseName)
        {
            return !string.IsNullOrWhiteSpace(courseName) &&
                   string.Equals(courseName.Trim(), OpenWorldRealVillageCourseName, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsOpenWorldAnySiegeCourseName(string courseName)
        {
            return IsOpenWorldSiegeCourseName(courseName) || IsRealVillageSiegeCourseName(courseName);
        }

        public static bool IsGlacierSpleefCourseName(string courseName)
        {
            if (string.IsNullOrWhiteSpace(courseName))
            {
                return false;
            }

            string trimmed = courseName.Trim();
            return string.Equals(trimmed, "DeepNorthShatterRink", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.IndexOf("ShatterRink", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsWaterLevelGlacierSpleefOriginY(float originY)
        {
            return !float.IsNaN(originY) && !float.IsInfinity(originY) && originY < 20.0f;
        }

        /// <summary>
        /// Computes the Y-axis yaw (degrees in [0, 360)) so that a <c>deathrun_loki_pedestal</c>
        /// (whose wrought-iron pull lever extends along local <c>+X</c>) rotates its local <c>+X</c>
        /// vector directly toward the player interaction walkway at (<paramref name="walkwayX"/>, <paramref name="walkwayZ"/>).
        /// Pure C# (no UnityEngine dependency) using <see cref="Math.Atan2"/>.
        /// </summary>
        public static float ComputePedestalYawFacingWalkway(
            float pedestalX,
            float pedestalZ,
            float walkwayX,
            float walkwayZ)
        {
            float dx = walkwayX - pedestalX;
            float dz = walkwayZ - pedestalZ;
            if (((dx * dx) + (dz * dz)) < 0.0001f)
            {
                dx = -1f;
                dz = 0f;
            }

            double deg = Math.Atan2(-dz, dx) * (180.0 / Math.PI);
            double wrapped = deg % 360.0;
            if (wrapped < 0.0)
            {
                wrapped += 360.0;
            }

            if (wrapped == 0.0 || wrapped >= 360.0)
            {
                wrapped = 0.0;
            }

            return (float)wrapped;
        }

        /// <summary>
        /// Resolves the canonical walkway target point for a Loki pedestal or lever and returns
        /// the exact inward-facing Y-axis yaw in degrees [0, 360).
        /// </summary>
        public static float ComputePedestalYawForCourse(
            bool isBuiltInGauntlet,
            float pedestalLocalX,
            float pedestalLocalZ,
            Vec3Data lokiSpawn)
        {
            float walkwayLocalX;
            float walkwayLocalZ;

            if (isBuiltInGauntlet)
            {
                walkwayLocalX = DeathrunConstants.LokiWalkwayLaneX;
                walkwayLocalZ = pedestalLocalZ;
            }
            else if (Math.Abs(pedestalLocalX) > 2.5f)
            {
                float signX = pedestalLocalX >= 0f ? 1f : -1f;
                walkwayLocalX = pedestalLocalX - (signX * 2.5f);
                walkwayLocalZ = pedestalLocalZ;
            }
            else
            {
                float spawnDx = lokiSpawn.X - pedestalLocalX;
                float spawnDz = lokiSpawn.Z - pedestalLocalZ;
                if (((spawnDx * spawnDx) + (spawnDz * spawnDz)) > 0.25f)
                {
                    walkwayLocalX = lokiSpawn.X;
                    walkwayLocalZ = lokiSpawn.Z;
                }
                else
                {
                    walkwayLocalX = 0f;
                    walkwayLocalZ = 0f;
                }
            }

            return ComputePedestalYawFacingWalkway(pedestalLocalX, pedestalLocalZ, walkwayLocalX, walkwayLocalZ);
        }

        public static bool IsForbiddenCoastalBiomeName(string biomeName)
        {
            if (string.IsNullOrWhiteSpace(biomeName))
            {
                return false;
            }

            string trimmed = biomeName.Trim();
            return string.Equals(trimmed, "Swamp", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "Mistlands", StringComparison.OrdinalIgnoreCase);
        }

        public static float ScoreCoastalBiomePreference(string biomeName, bool isGlacierSpleef)
        {
            if (IsForbiddenCoastalBiomeName(biomeName))
            {
                return -10000f;
            }

            if (string.IsNullOrWhiteSpace(biomeName))
            {
                return 0f;
            }

            string trimmed = biomeName.Trim();
            if (isGlacierSpleef)
            {
                if (string.Equals(trimmed, "DeepNorth", StringComparison.OrdinalIgnoreCase)) return 480f;
                if (string.Equals(trimmed, "Mountain", StringComparison.OrdinalIgnoreCase)) return 360f;
                if (string.Equals(trimmed, "Ocean", StringComparison.OrdinalIgnoreCase)) return 260f;
                if (string.Equals(trimmed, "BlackForest", StringComparison.OrdinalIgnoreCase)) return 180f;
                if (string.Equals(trimmed, "Meadows", StringComparison.OrdinalIgnoreCase)) return 160f;
                if (string.Equals(trimmed, "Plains", StringComparison.OrdinalIgnoreCase)) return 40f;
                if (string.Equals(trimmed, "AshLands", StringComparison.OrdinalIgnoreCase)) return -250f;
                return 0f;
            }

            if (string.Equals(trimmed, "Meadows", StringComparison.OrdinalIgnoreCase)) return 220f;
            if (string.Equals(trimmed, "BlackForest", StringComparison.OrdinalIgnoreCase)) return 210f;
            if (string.Equals(trimmed, "Mountain", StringComparison.OrdinalIgnoreCase)) return 200f;
            if (string.Equals(trimmed, "DeepNorth", StringComparison.OrdinalIgnoreCase)) return 190f;
            if (string.Equals(trimmed, "Ocean", StringComparison.OrdinalIgnoreCase)) return 150f;
            if (string.Equals(trimmed, "Plains", StringComparison.OrdinalIgnoreCase)) return 110f;
            return 0f;
        }

        public static int GetRealVillageLocationPriority(string locationName)
        {
            if (string.IsNullOrWhiteSpace(locationName))
            {
                return 0;
            }

            string trimmed = locationName.Trim();
            if (trimmed.IndexOf("WoodVillage1", StringComparison.OrdinalIgnoreCase) >= 0) return 1000;
            if (trimmed.IndexOf("DraugrVillage", StringComparison.OrdinalIgnoreCase) >= 0) return 960;
            if (trimmed.IndexOf("WoodFarm1", StringComparison.OrdinalIgnoreCase) >= 0) return 920;
            if (trimmed.IndexOf("GoblinCamp2", StringComparison.OrdinalIgnoreCase) >= 0) return 880;
            if (trimmed.IndexOf("DvergrTown", StringComparison.OrdinalIgnoreCase) >= 0) return 860;
            if (trimmed.IndexOf("Mistlands_Harbor1", StringComparison.OrdinalIgnoreCase) >= 0) return 840;
            if (trimmed.IndexOf("StoneTowerRuins03", StringComparison.OrdinalIgnoreCase) >= 0 ||
                trimmed.IndexOf("StoneTowerRuins07", StringComparison.OrdinalIgnoreCase) >= 0 ||
                trimmed.IndexOf("StoneTowerRuins08", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 780;
            }

            return 0;
        }

        public static float ScoreRealVillageCandidate(
            string locationName,
            bool isPlaced,
            float groundY,
            float distanceFromReferenceMeters,
            bool hasWardWithin150m)
        {
            if (hasWardWithin150m)
            {
                return -10000f;
            }

            int basePriority = GetRealVillageLocationPriority(locationName);
            if (basePriority <= 0)
            {
                return -10000f;
            }

            if (groundY < 31.0f)
            {
                return -5000f;
            }

            float placedBonus = isPlaced ? 250f : 0f;
            float distBonus = Math.Max(0f, 300f - (Math.Max(0f, distanceFromReferenceMeters) * 0.04f));
            return basePriority + placedBonus + distBonus;
        }

        public static bool Is3x3ZoneGridFreeOfLocations(
            Func<int, int, bool> zoneHasLocationFn,
            int centerZoneX,
            int centerZoneZ)
        {
            if (zoneHasLocationFn == null)
            {
                return true;
            }

            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (zoneHasLocationFn(centerZoneX + dx, centerZoneZ + dz))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        public static float ComputeGroundedSiegeOriginY(float maxFootprintGroundY)
        {
            return maxFootprintGroundY + SiegeOriginClearanceY;
        }

        public static float ComputeSiegeSkirtBottomY(float minFootprintGroundY)
        {
            return minFootprintGroundY - SiegeSkirtEmbedDepth;
        }

        public static void ResolveDynamicKillFloors(
            DeathrunGameMode mode,
            float originY,
            DeathrunPlacementKind placementKind,
            out float killFloorY,
            out float derbyKillFloorY)
        {
            if (originY >= SkyAltitudeThresholdY || placementKind == DeathrunPlacementKind.SkyCourseFallback)
            {
                killFloorY = DeathrunConstants.KillFloorY;
                derbyKillFloorY = DeathrunConstants.DerbyKillFloorY;
                return;
            }

            if (mode == DeathrunGameMode.DraugrSiege ||
                placementKind == DeathrunPlacementKind.GroundedLand ||
                placementKind == DeathrunPlacementKind.OpenWorldHere)
            {
                killFloorY = GroundedSiegeKillFloorY;
                derbyKillFloorY = GroundedSiegeKillFloorY;
                return;
            }

            if (mode == DeathrunGameMode.LokisGauntlet || placementKind == DeathrunPlacementKind.CoastalFjordViaduct)
            {
                killFloorY = ViaductKillFloorY;
                derbyKillFloorY = DerbyCoastalKillFloorY;
                return;
            }

            // KnockbackDerby / RunicSpleef / HotPotato coastal sea-coliseum
            if (IsWaterLevelGlacierSpleefOriginY(originY))
            {
                killFloorY = SpleefWaterLevelKillFloorY;
                derbyKillFloorY = SpleefWaterLevelKillFloorY;
                return;
            }

            killFloorY = DerbyCoastalKillFloorY;
            derbyKillFloorY = DerbyCoastalKillFloorY;
        }

        public static DeathrunPlacementKind InferPlacementKindFromOrigin(
            DeathrunGameMode mode,
            string courseName,
            float originY)
        {
            if (originY >= SkyAltitudeThresholdY)
            {
                return DeathrunPlacementKind.SkyCourseFallback;
            }

            if (IsOpenWorldAnySiegeCourseName(courseName))
            {
                return DeathrunPlacementKind.OpenWorldHere;
            }

            if (mode == DeathrunGameMode.DraugrSiege)
            {
                return DeathrunPlacementKind.GroundedLand;
            }

            if (mode == DeathrunGameMode.LokisGauntlet)
            {
                return DeathrunPlacementKind.CoastalFjordViaduct;
            }

            return DeathrunPlacementKind.CoastalBayColiseum;
        }

        public static Vec3Data ComputeFinaleArenaCenter(Vec3Data courseOrigin)
        {
            if (courseOrigin.Y < SkyAltitudeThresholdY)
            {
                // Coastal Fjord sea-bastion beside the viaduct at Y = origin.Y + 1 (46m over ocean)
                return new Vec3Data(courseOrigin.X + 42f, courseOrigin.Y + 1f, courseOrigin.Z);
            }

            return new Vec3Data(courseOrigin.X, courseOrigin.Y + 22f, courseOrigin.Z);
        }

        public static float ScoreGroundedSiegeCandidate(
            bool biomeMatches,
            float minGroundY,
            float maxGroundY,
            float centerGroundY)
        {
            if (minGroundY < 32.0f || centerGroundY < 32.5f)
            {
                return -10000f;
            }

            float relief = Math.Max(0f, maxGroundY - minGroundY);
            if (relief > MaxGroundedSiegeReliefMeters)
            {
                return -5000f - (relief * 100f);
            }

            // Strongly prefer gentle clearings (relief <= 4m) over steeper hillsides (4m..8m).
            float flatnessScore = (MaxGroundedSiegeReliefMeters - relief) * 160f;
            if (relief <= 3.5f)
            {
                flatnessScore += (3.5f - relief) * 90f;
            }
            else
            {
                float excess = relief - 3.5f;
                flatnessScore -= excess * excess * 12f;
            }

            float biomeScore = biomeMatches ? 360f : 120f;
            // Mild preference for scenic lowland/midland elevation (35m..70m) without steep peaks
            float elevBonus = Math.Max(0f, 30f - Math.Abs(centerGroundY - 46f));
            float peakPenalty = Math.Max(0f, centerGroundY - 85f) * 3f;
            return Math.Max(1f, biomeScore + flatnessScore + elevBonus - peakPenalty);
        }

        public static float ScoreCoastalFjordCandidate(
            float maxFootprintWaterY,
            int scenicShoreSamples,
            int totalRingSamples,
            float avgShoreHeightY)
        {
            if (maxFootprintWaterY >= CoastalWaterMaxHeightY)
            {
                return -10000f;
            }

            if (totalRingSamples <= 0 || scenicShoreSamples <= 0)
            {
                return -2000f;
            }

            float shoreRatio = scenicShoreSamples / (float)totalRingSamples;
            // Ideal fjord / bay has 30%..75% wooded cliffs/hills around open water
            float idealRatioPenalty = Math.Abs(shoreRatio - 0.52f) * 400f;
            float depthBonus = Math.Min(12f, CoastalWaterMaxHeightY - maxFootprintWaterY) * 15f;
            float cliffBonus = Math.Min(25f, Math.Max(0f, avgShoreHeightY - CoastalShoreMinHeightY)) * 8f;
            return 1000f - idealRatioPenalty + depthBonus + cliffBonus;
        }

        /// <summary>
        /// Generates deterministic 4x4m bridge pier stack coordinates every 16m along Z = -48..+48
        /// beneath both the main viaduct deck (X = +-2) and Loki's parapet gallery (X = 10, 12),
        /// anchored down into the seabed (Y = 20m).
        /// </summary>
        public static List<Vec3Data> BuildViaductPierPositions(Vec3Data origin, float seabedY = ViaductSeabedAnchorY)
        {
            var result = new List<Vec3Data>(256);
            float topY = origin.Y - 2.0f;
            float bottomY = Math.Min(seabedY, topY);

            int[] pierZs = { -48, -32, -16, 0, 16, 32, 48 };
            float[] mainXs = { -2f, 2f };
            float[] lokiXs = { 10f, 12f };

            for (int i = 0; i < pierZs.Length; i++)
            {
                float z = origin.Z + pierZs[i];
                for (float y = topY; y >= bottomY - 0.01f; y -= 2.0f)
                {
                    for (int m = 0; m < mainXs.Length; m++)
                    {
                        result.Add(new Vec3Data(origin.X + mainXs[m], y, z));
                    }

                    // Loki parapet runs Z = -46..+42 so support Z = -48..+32 piers under Loki gallery
                    if (pierZs[i] <= 32)
                    {
                        for (int l = 0; l < lokiXs.Length; l++)
                        {
                            result.Add(new Vec3Data(origin.X + lokiXs[l], y, z));
                        }
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// Generates deterministic foundation piers beneath the outer +-26m Sea-Coliseum perimeter
        /// walls, corner watchtowers, and spectator piers down to seabedY (Y = 20m).
        /// </summary>
        public static List<Vec3Data> BuildDerbyColiseumPierPositions(Vec3Data origin, float seabedY = ViaductSeabedAnchorY)
        {
            var result = new List<Vec3Data>(256);
            float topY = origin.Y - 2.0f;
            float bottomY = Math.Min(seabedY, topY);

            var pierFootprints = new List<(float X, float Z)>(32)
            {
                // 4 Corner watchtower sea-piers
                (-26f, -26f), (26f, -26f), (-26f, 26f), (26f, 26f),
                // Cardinal & intermediate perimeter wall sea-piers
                (-16f, -26f), (-8f, -26f), (0f, -26f), (8f, -26f), (16f, -26f),
                (-16f, 26f), (-8f, 26f), (0f, 26f), (8f, 26f), (16f, 26f),
                (-26f, -16f), (-26f, -8f), (-26f, 0f), (-26f, 8f), (-26f, 16f),
                (26f, -16f), (26f, -8f), (26f, 0f), (26f, 8f), (26f, 16f),
                // South spectator balcony sea-piers
                (-6f, -28f), (6f, -28f)
            };

            for (int i = 0; i < pierFootprints.Count; i++)
            {
                float wx = origin.X + pierFootprints[i].X;
                float wz = origin.Z + pierFootprints[i].Z;
                for (float y = topY; y >= bottomY - 0.01f; y -= 2.0f)
                {
                    result.Add(new Vec3Data(wx, y, wz));
                }
            }

            return result;
        }

        /// <summary>
        /// Generates stone sea-tower foundation piers straight down into the seabed (Y = 20m)
        /// beneath coastal Finale duel arenas (CatapultBasketDuel twin pads, CrowbarShoveBridge, etc.).
        /// </summary>
        public static List<Vec3Data> BuildFinaleSeaTowerPierPositions(
            Vec3Data finaleCenter,
            DeathrunFinaleMode mode,
            float seabedY = ViaductSeabedAnchorY)
        {
            var result = new List<Vec3Data>(192);
            float topY = finaleCenter.Y - 2.0f;
            float bottomY = Math.Min(seabedY, topY);
            var footprints = new List<(float X, float Z)>(12);

            switch (mode)
            {
                case DeathrunFinaleMode.CatapultBasketDuel:
                    // Twin 10x10m sea-bastions at Z = -14 and Z = +14
                    footprints.Add((-3f, -17f));
                    footprints.Add((3f, -17f));
                    footprints.Add((-3f, -11f));
                    footprints.Add((3f, -11f));
                    footprints.Add((-3f, 11f));
                    footprints.Add((3f, 11f));
                    footprints.Add((-3f, 17f));
                    footprints.Add((3f, 17f));
                    break;

                case DeathrunFinaleMode.CrowbarShoveBridge:
                    footprints.Add((0f, -12f));
                    footprints.Add((0f, 0f));
                    footprints.Add((0f, 12f));
                    break;

                case DeathrunFinaleMode.AsksvinSkyJoust:
                    footprints.Add((-2f, -16f));
                    footprints.Add((2f, -16f));
                    footprints.Add((-2f, 0f));
                    footprints.Add((2f, 0f));
                    footprints.Add((-2f, 16f));
                    footprints.Add((2f, 16f));
                    break;

                default:
                    // InstagibArbalest / VikingKnifePit central sea-bastion
                    footprints.Add((-4f, -4f));
                    footprints.Add((4f, -4f));
                    footprints.Add((-4f, 4f));
                    footprints.Add((4f, 4f));
                    break;
            }

            for (int i = 0; i < footprints.Count; i++)
            {
                float wx = finaleCenter.X + footprints[i].X;
                float wz = finaleCenter.Z + footprints[i].Z;
                for (float y = topY; y >= bottomY - 0.01f; y -= 2.0f)
                {
                    result.Add(new Vec3Data(wx, y, wz));
                }
            }

            return result;
        }

        /// <summary>
        /// Generates perimeter stone foundation skirt block positions beneath a grounded DraugrSiege
        /// fortress extending down to minFootprintGroundY - 2.5m so sloped terrain never leaves gaps.
        /// </summary>
        public static List<Vec3Data> BuildSiegeFoundationSkirtPositions(
            Vec3Data origin,
            float minFootprintGroundY,
            float halfWidthX = 10f,
            float halfDepthZ = 8f)
        {
            var result = new List<Vec3Data>(128);
            float bottomY = ComputeSiegeSkirtBottomY(minFootprintGroundY);
            float topY = origin.Y - 1.5f;
            if (topY < bottomY)
            {
                return result;
            }

            for (float y = topY; y >= bottomY - 0.01f; y -= 2.0f)
            {
                for (float x = -halfWidthX; x <= halfWidthX + 0.01f; x += 4.0f)
                {
                    result.Add(new Vec3Data(origin.X + x, y, origin.Z - halfDepthZ));
                    result.Add(new Vec3Data(origin.X + x, y, origin.Z + halfDepthZ));
                }

                for (float z = -halfDepthZ + 4.0f; z <= halfDepthZ - 4.0f + 0.01f; z += 4.0f)
                {
                    result.Add(new Vec3Data(origin.X - halfWidthX, y, origin.Z + z));
                    result.Add(new Vec3Data(origin.X + halfWidthX, y, origin.Z + z));
                }
            }

            return result;
        }

        /// <summary>
        /// Generates exterior stone_stair flight placements descending from grounded Siege fortress
        /// causeway entrances down to local terrain height so players and horde mobs can climb seamlessly.
        /// </summary>
        public static List<(Vec3Data Pos, float YawDeg)> BuildSiegeEntranceStairPlacements(
            Vec3Data origin,
            Func<float, float, float> sampleGroundY)
        {
            var result = new List<(Vec3Data Pos, float YawDeg)>(24);
            if (sampleGroundY == null)
            {
                return result;
            }

            // 4 cardinal causeway/gate exits matching all built Siege blueprints:
            // South extraction gate (-Z, ascends inward +Z -> yaw 0),
            // North causeway (+Z, ascends inward -Z -> yaw 180),
            // West causeway (-X, ascends inward +X -> yaw 90),
            // East causeway (+X, ascends inward -X -> yaw 270).
            var entrances = new (float StartX, float StartZ, float StepX, float StepZ, float YawDeg)[]
            {
                (0f, -35.0f, 0f, -1.5f, 0f),
                (0f, 27.0f, 0f, 1.5f, 180f),
                (-27.0f, 0f, -1.5f, 0f, 90f),
                (27.0f, 0f, 1.5f, 0f, 270f)
            };

            const int maxStepsPerEntrance = 6;
            for (int e = 0; e < entrances.Length; e++)
            {
                var ent = entrances[e];
                for (int step = 0; step < maxStepsPerEntrance; step++)
                {
                    float wx = origin.X + ent.StartX + (ent.StepX * step);
                    float wz = origin.Z + ent.StartZ + (ent.StepZ * step);
                    float stepY = origin.Y - (step * 1.0f);
                    float groundY = sampleGroundY(wx, wz);

                    // Always place the first threshold step if the deck is above terrain, then continue down to groundY
                    if (step > 0 && stepY <= groundY + 0.15f)
                    {
                        break;
                    }

                    if (step == 0 && (origin.Y - groundY) <= 0.35f)
                    {
                        break;
                    }

                    result.Add((new Vec3Data(wx, Math.Max(groundY - 0.15f, stepY - 0.5f), wz), ent.YawDeg));

                    if ((stepY - 1.0f) <= groundY + 0.15f)
                    {
                        break;
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// Evaluates 16 candidate perimeter azimuths around a Siege center at 24m-36m radius,
        /// scoring walkable dry land (groundY >= 30.8m), slope &lt;= 6.0m, and open outdoor clearance
        /// without roof blockage, returning up to 4 well-spaced cardinal approach portals.
        /// Never uses System.Collections.Generic.Queue&lt;T&gt;.
        /// </summary>
        public static List<Vec3Data> SelectDryLandSiegePortals(
            Vec3Data center,
            float radius,
            Func<float, float, float> sampleGroundY,
            Func<float, float, float, bool> isRoofBlocked = null,
            int desiredCount = SiegeApproachTargetPortalCount)
        {
            var result = new List<Vec3Data>(Math.Max(0, desiredCount));
            if (desiredCount <= 0)
            {
                return result;
            }

            int targetCount = Math.Min(desiredCount, SiegeApproachAzimuthCount);
            float baseRadius = ClampFloat(radius, SiegeApproachMinRadiusMeters, SiegeApproachMaxRadiusMeters);

            // Probe requested radius first, then fallback steps inside [24m, 36m]
            var probeRadii = new List<float>(4) { baseRadius };
            float[] standardRadii = { 24f, 30f, 36f };
            for (int r = 0; r < standardRadii.Length; r++)
            {
                bool duplicate = false;
                for (int e = 0; e < probeRadii.Count; e++)
                {
                    if (Math.Abs(probeRadii[e] - standardRadii[r]) < 0.75f)
                    {
                        duplicate = true;
                        break;
                    }
                }

                if (!duplicate)
                {
                    probeRadii.Add(standardRadii[r]);
                }
            }

            var validCandidates = new List<DryLandPortalCandidate>(SiegeApproachAzimuthCount);
            var fallbackDryCandidates = new List<DryLandPortalCandidate>(SiegeApproachAzimuthCount);

            const float azimuthStepDeg = 360f / SiegeApproachAzimuthCount; // 22.5 deg
            const float slopeProbeStep = 3.0f;

            for (int i = 0; i < SiegeApproachAzimuthCount; i++)
            {
                float angleDeg = i * azimuthStepDeg;
                double rad = angleDeg * (Math.PI / 180.0);
                float cosA = (float)Math.Cos(rad);
                float sinA = (float)Math.Sin(rad);

                bool hasBestValid = false;
                DryLandPortalCandidate bestValid = default;
                bool hasBestFallback = false;
                DryLandPortalCandidate bestFallback = default;

                for (int rIdx = 0; rIdx < probeRadii.Count; rIdx++)
                {
                    float probeRadius = probeRadii[rIdx];
                    float wx = center.X + (cosA * probeRadius);
                    float wz = center.Z + (sinA * probeRadius);
                    float groundY = sampleGroundY != null ? sampleGroundY(wx, wz) : center.Y;
                    if (float.IsNaN(groundY) || float.IsInfinity(groundY))
                    {
                        continue;
                    }

                    float localSlope = 0f;
                    if (sampleGroundY != null)
                    {
                        float dPosX = Math.Abs(sampleGroundY(wx + slopeProbeStep, wz) - groundY);
                        float dNegX = Math.Abs(sampleGroundY(wx - slopeProbeStep, wz) - groundY);
                        float dPosZ = Math.Abs(sampleGroundY(wx, wz + slopeProbeStep) - groundY);
                        float dNegZ = Math.Abs(sampleGroundY(wx, wz - slopeProbeStep) - groundY);
                        localSlope = Math.Max(Math.Max(dPosX, dNegX), Math.Max(dPosZ, dNegZ));
                    }

                    float centerDelta = Math.Abs(groundY - center.Y);
                    float effectiveSlope = Math.Max(localSlope, centerDelta);
                    bool roofBlocked = isRoofBlocked != null && isRoofBlocked(wx, groundY, wz);

                    // Slight cardinal tie-breaker (0, 90, 180, 270 deg) for clean approach lanes on flat ground
                    float cardinalBonus = (float)Math.Abs(Math.Cos(2.0 * rad)) * 25f;
                    float radiusPenalty = Math.Abs(probeRadius - baseRadius) * 4f;

                    if (groundY >= SiegeApproachMinDryGroundY &&
                        effectiveSlope <= SiegeApproachMaxSlopeMeters &&
                        !roofBlocked)
                    {
                        float dryMarginBonus = Math.Min(12f, groundY - SiegeApproachMinDryGroundY) * 10f;
                        float slopeBonus = (SiegeApproachMaxSlopeMeters - effectiveSlope) * 80f;
                        float score = 1000f + slopeBonus + dryMarginBonus + cardinalBonus - radiusPenalty;

                        if (!hasBestValid || score > bestValid.Score)
                        {
                            hasBestValid = true;
                            bestValid = new DryLandPortalCandidate
                            {
                                Position = new Vec3Data(wx, groundY, wz),
                                AngleDeg = angleDeg,
                                Score = score
                            };
                        }
                    }
                    else if (groundY >= SiegeApproachMinDryGroundY && !roofBlocked)
                    {
                        float fallbackScore = 200f - (effectiveSlope * 20f) + cardinalBonus - radiusPenalty;
                        if (!hasBestFallback || fallbackScore > bestFallback.Score)
                        {
                            hasBestFallback = true;
                            bestFallback = new DryLandPortalCandidate
                            {
                                Position = new Vec3Data(wx, groundY, wz),
                                AngleDeg = angleDeg,
                                Score = fallbackScore
                            };
                        }
                    }
                }

                if (hasBestValid)
                {
                    validCandidates.Add(bestValid);
                }
                else if (hasBestFallback)
                {
                    fallbackDryCandidates.Add(bestFallback);
                }
            }

            List<DryLandPortalCandidate> pool = validCandidates.Count > 0 ? validCandidates : fallbackDryCandidates;
            if (pool.Count == 0)
            {
                // Extreme fallback: 4 cardinal points on dry ground altitude so waves never stall
                float safeY = Math.Max(center.Y, SiegeApproachMinDryGroundY);
                float[] cardinals = { 0f, 90f, 180f, 270f };
                int fallbackCount = Math.Min(targetCount, cardinals.Length);
                for (int c = 0; c < fallbackCount; c++)
                {
                    double rad = cardinals[c] * (Math.PI / 180.0);
                    float wx = center.X + ((float)Math.Cos(rad) * baseRadius);
                    float wz = center.Z + ((float)Math.Sin(rad) * baseRadius);
                    float gy = sampleGroundY != null ? Math.Max(sampleGroundY(wx, wz), SiegeApproachMinDryGroundY) : safeY;
                    result.Add(new Vec3Data(wx, gy, wz));
                }

                return result;
            }

            var selected = new List<DryLandPortalCandidate>(targetCount);
            var used = new bool[pool.Count];

            // Pick highest-scoring seed candidate first
            int firstIdx = 0;
            for (int i = 1; i < pool.Count; i++)
            {
                if (pool[i].Score > pool[firstIdx].Score)
                {
                    firstIdx = i;
                }
            }

            used[firstIdx] = true;
            selected.Add(pool[firstIdx]);

            // Pass 1: greedy angular separation preferring well-spaced cardinal portals (>= 55 deg)
            SelectSpacedPortalCandidates(pool, used, selected, targetCount, minSeparationDeg: 55f);

            // Pass 2: if narrow dry peninsula had fewer than targetCount candidates at >= 55 deg, relax to >= 20 deg
            if (selected.Count < targetCount && selected.Count < pool.Count)
            {
                SelectSpacedPortalCandidates(pool, used, selected, targetCount, minSeparationDeg: 20f);
            }

            for (int i = 0; i < selected.Count; i++)
            {
                result.Add(selected[i].Position);
            }

            return result;
        }

        private struct DryLandPortalCandidate
        {
            public Vec3Data Position;
            public float AngleDeg;
            public float Score;
        }

        private static void SelectSpacedPortalCandidates(
            List<DryLandPortalCandidate> pool,
            bool[] used,
            List<DryLandPortalCandidate> selected,
            int targetCount,
            float minSeparationDeg)
        {
            while (selected.Count < targetCount)
            {
                int bestIdx = -1;
                float bestCombinedScore = float.MinValue;

                for (int i = 0; i < pool.Count; i++)
                {
                    if (used[i])
                    {
                        continue;
                    }

                    float minAngDist = 180f;
                    for (int s = 0; s < selected.Count; s++)
                    {
                        float d = ComputeShortestAngleDeltaDeg(pool[i].AngleDeg, selected[s].AngleDeg);
                        if (d < minAngDist)
                        {
                            minAngDist = d;
                        }
                    }

                    if (minAngDist < minSeparationDeg)
                    {
                        continue;
                    }

                    // Favor well-separated cardinal spread while preserving dry-land/flatness quality
                    float combined = pool[i].Score + (minAngDist * 14f);
                    if (combined > bestCombinedScore)
                    {
                        bestCombinedScore = combined;
                        bestIdx = i;
                    }
                }

                if (bestIdx < 0)
                {
                    break;
                }

                used[bestIdx] = true;
                selected.Add(pool[bestIdx]);
            }
        }

        private static float ComputeShortestAngleDeltaDeg(float aDeg, float bDeg)
        {
            float diff = Math.Abs(aDeg - bDeg) % 360f;
            return diff > 180f ? (360f - diff) : diff;
        }

        private static float ClampFloat(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return min;
            }

            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        /// <summary>
        /// Formats a concise 1-line live venue readiness badge for the [F8] Host Menu modal showing
        /// current player biome, elevation, 150m PrivateArea ward clearance, nearest real Valheim
        /// village distance, and active placement mode. Pure C# with invariant formatting.
        /// </summary>
        public static string FormatLiveVenueReadinessLine(
            string biomeName,
            float elevationY,
            bool wardClear,
            string nearestVillageName,
            float nearestVillageDistMeters,
            string placementMode)
        {
            string biome = string.IsNullOrWhiteSpace(biomeName) ? "Unknown" : biomeName.Trim();
            float safeY = (float.IsNaN(elevationY) || float.IsInfinity(elevationY)) ? 0f : elevationY;
            string wardText = wardClear ? "Ward Clear" : "Ward Protected (<150m)";

            string villageText;
            if (!string.IsNullOrWhiteSpace(nearestVillageName) &&
                !float.IsNaN(nearestVillageDistMeters) &&
                !float.IsInfinity(nearestVillageDistMeters) &&
                nearestVillageDistMeters >= 0f)
            {
                villageText = string.Format(
                    CultureInfo.InvariantCulture,
                    "Nearest Village: {0} ({1:0}m)",
                    nearestVillageName.Trim(),
                    nearestVillageDistMeters);
            }
            else
            {
                villageText = "Nearest Village: None";
            }

            string normalizedPlacement = NormalizePlacementMode(placementMode);
            return string.Format(
                CultureInfo.InvariantCulture,
                "Live Venue: {0} (Y={1:0.0}m) | {2} | {3} | Mode: {4}",
                biome,
                safeY,
                wardText,
                villageText,
                normalizedPlacement);
        }

        /// <summary>
        /// Builds the dynamic runtime sidecar for OpenWorldSiege (/dr here), anchoring a 4-wave
        /// DraugrSiege holdout right at the host player's live open-world position/base.
        /// </summary>
        public static CourseSidecarData BuildOpenWorldSiegeSidecar()
        {
            return BuildOpenWorldSiegeSidecar(OpenWorldSiegeCourseName);
        }

        /// <summary>
        /// Builds the dynamic runtime sidecar for OpenWorldRealVillage, anchoring a 4-wave
        /// DraugrSiege holdout inside a real generated Valheim village or ruin.
        /// </summary>
        public static CourseSidecarData BuildOpenWorldRealVillageSidecar()
        {
            return BuildOpenWorldSiegeSidecar(OpenWorldRealVillageCourseName);
        }

        private static CourseSidecarData BuildOpenWorldSiegeSidecar(string courseName)
        {
            return new CourseSidecarData
            {
                CourseName = string.IsNullOrWhiteSpace(courseName) ? OpenWorldSiegeCourseName : courseName.Trim(),
                Mode = DeathrunGameMode.DraugrSiege,
                RunnerSpawn = new Vec3Data(0f, 0.5f, 0f),
                LokiSpawn = new Vec3Data(0f, 0.5f, 28f),
                PortalOffset = new Vec3Data(0f, 0.5f, -24f),
                ExtractionOffset = new Vec3Data(0f, 0.5f, -24f),
                SpectatorOffset = new Vec3Data(0f, 14.0f, -28f),
                Waypoints = new List<Vec3Data>
                {
                    new Vec3Data(0f, 0.5f, 12f),
                    new Vec3Data(0f, 0.5f, 0f),
                    new Vec3Data(-12f, 0.5f, 0f),
                    new Vec3Data(12f, 0.5f, 0f),
                    new Vec3Data(0f, 0.5f, -12f),
                    new Vec3Data(0f, 0.5f, -24f)
                },
                SiegeSpawnPoints = new List<Vec3Data>
                {
                    new Vec3Data(-28f, 0.5f, 0f),
                    new Vec3Data(28f, 0.5f, 0f),
                    new Vec3Data(0f, 0.5f, 28f),
                    new Vec3Data(-24f, 0.5f, -22f),
                    new Vec3Data(24f, 0.5f, -22f),
                    new Vec3Data(0f, 0.5f, -34f)
                }
            };
        }
    }

    /// <summary>
    /// Pure-C# survival-world protection and zero-footprint character sandbox decision rules
    /// shared by DeathrunCombatFirewall, CharacterSnapshotService, and headless unit tests.
    /// </summary>
    public static class DeathrunSurvivalShieldPolicy
    {
        public static readonly string[] WeatherDebuffNames =
        {
            "Wet",
            "Cold",
            "Freezing"
        };

        public static bool ShouldBlockThermalStatusEffect(
            bool isMatchActive,
            bool isPlayer,
            int statusEffectHash,
            int coldHash,
            int freezingHash)
        {
            if (!isMatchActive || !isPlayer)
            {
                return false;
            }

            return statusEffectHash == freezingHash || statusEffectHash == coldHash;
        }

        public static bool ShouldSuppressVanillaRaids(bool isMatchActive, bool isServer)
        {
            return isMatchActive && isServer;
        }

        public static bool ShouldSuppressUnlockPopups(bool isMatchActive)
        {
            return isMatchActive;
        }

        public static bool ShouldActivateDeathShield(
            bool isMatchActive,
            bool hasActiveSnapshot,
            bool suppressProfileSave)
        {
            return isMatchActive || hasActiveSnapshot || suppressProfileSave;
        }

        public static bool ShouldBlockMinimapDeathPin(bool isDeathShieldActive, bool isDeathPinType)
        {
            return isDeathShieldActive && isDeathPinType;
        }

        public static bool ShouldProtectTamedSurvivalPet(
            bool isMatchActive,
            bool isPlayer,
            bool isTamed,
            bool isAsksvinMount,
            bool isCourseOrSiegeMob)
        {
            if (!isMatchActive || isPlayer || !isTamed)
            {
                return false;
            }

            if (isAsksvinMount || isCourseOrSiegeMob)
            {
                return false;
            }

            return true;
        }

        public static bool ShouldBlockSiegeMobTarget(
            bool isMatchActive,
            bool isSiegeMob,
            bool targetIsProtectedPet)
        {
            return isMatchActive && isSiegeMob && targetIsProtectedPet;
        }

        public static bool ShouldProtectSurvivalVehicleOrTombstone(
            bool isMatchActive,
            bool isCourseTagged,
            bool isVagon,
            bool isShip,
            bool isTombstone)
        {
            if (!isMatchActive || isCourseTagged)
            {
                return false;
            }

            return isVagon || isShip || isTombstone;
        }

        public static bool ShouldProtectOpenWorldOrGroundedStructure(
            bool isMatchActive,
            DeathrunGameMode activeMode,
            bool isOpenWorldSiegeActive,
            DeathrunPlacementKind placementKind,
            bool isCourseTagged)
        {
            if (!isMatchActive || isCourseTagged)
            {
                return false;
            }

            if (activeMode != DeathrunGameMode.DraugrSiege)
            {
                return false;
            }

            return isOpenWorldSiegeActive ||
                   placementKind == DeathrunPlacementKind.OpenWorldHere ||
                   placementKind == DeathrunPlacementKind.GroundedLand;
        }
    }

    /// <summary>
    /// Pure-C# Grounded Bot Navigation 3.0 math helpers shared by DeathrunBotController and headless xUnit tests:
    /// - Dual-layer ground, viaduct, and stair vertical snapping (step-up &lt;= 1.4m, ignores ceilings &gt; 1.8m)
    /// - 3-ray whisker obstacle avoidance (forward 1.5m + +/-35 deg)
    /// - Stuck-unwedge heading rotation (&lt; 0.35m over 1.1s -> 80-115 deg steer)
    /// - Shallow water recovery for grounded DraugrSiege Hearth-Guards (Y &lt; 29.8f -> 29.6f swim surface toward Hearth)
    /// Never uses Queue&lt;T&gt;.
    /// </summary>
    public static class DeathrunBotNavMath
    {
        public const float MaxStepUpHeightMeters = 1.4f;
        public const float OverheadCeilingIgnoreHeightMeters = 1.8f;
        public const float MaxSnapDownDistanceMeters = 2.6f;
        public const float GroundedStepDownToleranceMeters = 1.2f;
        public const float AirborneLandingToleranceMeters = 0.35f;
        public const float DefaultVerticalSnapRate = 18.0f;

        public const float WhiskerForwardRangeMeters = 1.5f;
        public const float WhiskerSideAngleDeg = 35.0f;
        public const float WhiskerSideRangeMeters = 1.5f;

        public const float StuckCheckWindowSec = 1.1f;
        public const float StuckProgressThresholdMeters = 0.35f;
        public const float UnwedgeMinAngleDeg = 80.0f;
        public const float UnwedgeMaxAngleDeg = 115.0f;

        public const float ShallowWaterTriggerY = 29.8f;
        public const float ShallowWaterSwimSurfaceY = 29.6f;

        private static readonly float[] ViaductLanePattern = { -1.10f, +1.10f, 0.0f, -0.62f, +0.62f, -1.22f };

        /// <summary>
        /// Distributes bots cleanly across distinct lateral viaduct lanes clamped safely inside deck guardrails.
        /// Narrow 4m spans (deckHalfWidth = 2.0m) stay within +/-1.22m (clear of +/-1.95m guardrails),
        /// while wider 6m decks (deckHalfWidth = 3.0m) expand proportionally up to +/-1.70m.
        /// </summary>
        public static float ComputeViaductLaneOffsetX(int botIndex, int totalBots, float deckHalfWidthMeters)
        {
            if (totalBots <= 1)
            {
                return 0f;
            }

            float halfWidth = (float.IsNaN(deckHalfWidthMeters) || float.IsInfinity(deckHalfWidthMeters) || deckHalfWidthMeters <= 0f)
                ? 2.0f
                : deckHalfWidthMeters;

            float safeHalf = Math.Max(0.4f, halfWidth - 0.68f);
            float maxLaneLimit = halfWidth <= 2.15f
                ? Math.Min(safeHalf, 1.22f)
                : Math.Min(safeHalf, 1.70f);

            int safeIndex = botIndex < 0 ? Math.Abs(botIndex) : botIndex;
            int slot = safeIndex % ViaductLanePattern.Length;
            int cycle = safeIndex / ViaductLanePattern.Length;

            float baseLane = ViaductLanePattern[slot];
            if (cycle > 0)
            {
                float subShift = ((cycle % 2 == 1) ? 1f : -1f) * Math.Min(0.18f, 0.09f * cycle);
                baseLane += subShift;
            }

            float scale = maxLaneLimit / 1.22f;
            float scaled = baseLane * scale;

            if (scaled < -maxLaneLimit) return -maxLaneLimit;
            if (scaled > maxLaneLimit) return maxLaneLimit;
            return scaled;
        }

        /// <summary>
        /// Computes combined personal-space repulsion (&gt;= minSeparationMeters) and predictive overtaking steer
        /// when a slower or halted neighbor lies ahead within overtakeConeMeters. Zero UnityEngine, zero Queue&lt;T&gt;.
        /// </summary>
        public static void ComputePersonalSeparationAndOvertakeSteer(
            float selfX,
            float selfZ,
            float selfVx,
            float selfVz,
            float desiredDirX,
            float desiredDirZ,
            int selfBotId,
            IReadOnlyList<(float X, float Z, float Vx, float Vz)> neighbors,
            out float outDirX,
            out float outDirZ,
            float minSeparationMeters = 1.25f,
            float overtakeConeMeters = 3.8f)
        {
            Vec3Data baseDir = NormalizeHorizontal(new Vec3Data(desiredDirX, 0f, desiredDirZ));
            float baseX = baseDir.X;
            float baseZ = baseDir.Z;

            if (neighbors == null || neighbors.Count == 0 ||
                float.IsNaN(selfX) || float.IsInfinity(selfX) ||
                float.IsNaN(selfZ) || float.IsInfinity(selfZ))
            {
                outDirX = baseX;
                outDirZ = baseZ;
                return;
            }

            float minSep = (float.IsNaN(minSeparationMeters) || float.IsInfinity(minSeparationMeters) || minSeparationMeters < 0.2f)
                ? 1.25f
                : minSeparationMeters;
            float cone = (float.IsNaN(overtakeConeMeters) || float.IsInfinity(overtakeConeMeters) || overtakeConeMeters < 0.5f)
                ? 3.8f
                : overtakeConeMeters;
            float repulseRadius = minSep + 0.20f;
            float repulseRadiusSq = repulseRadius * repulseRadius;

            bool hasBase = (baseX * baseX + baseZ * baseZ) > 1e-6f;
            // Right perpendicular in Unity XZ plane: forward (0,1) -> right (+1,0)
            float rightX = hasBase ? baseZ : 1f;
            float rightZ = hasBase ? -baseX : 0f;

            float tieSign = ((selfBotId & 1) == 0) ? 1f : -1f;
            float validSelfVx = (float.IsNaN(selfVx) || float.IsInfinity(selfVx)) ? 0f : selfVx;
            float validSelfVz = (float.IsNaN(selfVz) || float.IsInfinity(selfVz)) ? 0f : selfVz;
            float selfFwdSpeed = hasBase ? ((validSelfVx * baseX) + (validSelfVz * baseZ)) : 0f;

            float repX = 0f;
            float repZ = 0f;
            float overX = 0f;
            float overZ = 0f;

            for (int i = 0; i < neighbors.Count; i++)
            {
                (float nx, float nz, float nvx, float nvz) = neighbors[i];
                if (float.IsNaN(nx) || float.IsInfinity(nx) || float.IsNaN(nz) || float.IsInfinity(nz))
                {
                    continue;
                }

                float dx = selfX - nx;
                float dz = selfZ - nz;
                float distSq = (dx * dx) + (dz * dz);

                // 1. Strong inverse-linear personal separation inside (minSeparationMeters + 0.20m)
                if (distSq < repulseRadiusSq)
                {
                    if (distSq < 1e-4f)
                    {
                        // Exact overlap: deterministic opposing lateral/tangential tie-break from selfBotId
                        float angleRad = ((selfBotId & 7) * 0.78539816f) + (tieSign > 0f ? 0f : (float)Math.PI);
                        float pushX = hasBase ? (rightX * tieSign) : (float)Math.Cos(angleRad);
                        float pushZ = hasBase ? (rightZ * tieSign) : (float)Math.Sin(angleRad);
                        repX += pushX * 2.8f;
                        repZ += pushZ * 2.8f;
                    }
                    else
                    {
                        float dist = (float)Math.Sqrt(distSq);
                        float awayX = dx / dist;
                        float awayZ = dz / dist;
                        float invLinear = (repulseRadius - dist) / repulseRadius;
                        float strength = dist < minSep
                            ? (1.45f + (2.55f * ((minSep - dist) / minSep)))
                            : (0.95f * invLinear);

                        // Subtle deterministic tangential tie-break prevents head-on deadlocks
                        float tangX = -awayZ * tieSign;
                        float tangZ = awayX * tieSign;
                        repX += (awayX + (tangX * 0.22f)) * strength;
                        repZ += (awayZ + (tangZ * 0.22f)) * strength;
                    }
                }

                // 2. Predictive overtaking steer for slower or halted neighbors ahead
                if (hasBase && distSq >= (0.4f * 0.4f) && distSq <= (cone * cone))
                {
                    float dist = (float)Math.Sqrt(distSq);
                    float toNx = nx - selfX;
                    float toNz = nz - selfZ;
                    float fwdDot = ((toNx * baseX) + (toNz * baseZ)) / dist;

                    if (fwdDot > 0.55f)
                    {
                        float lateral = (toNx * rightX) + (toNz * rightZ);
                        float absLat = Math.Abs(lateral);
                        if (absLat < 1.15f)
                        {
                            float validNvx = (float.IsNaN(nvx) || float.IsInfinity(nvx)) ? 0f : nvx;
                            float validNvz = (float.IsNaN(nvz) || float.IsInfinity(nvz)) ? 0f : nvz;
                            float nFwdSpeed = (validNvx * baseX) + (validNvz * baseZ);
                            bool slowerOrHalted = (nFwdSpeed <= selfFwdSpeed - 0.15f) || (nFwdSpeed < 1.0f);

                            if (slowerOrHalted)
                            {
                                float side = absLat > 0.15f ? (lateral > 0f ? -1f : 1f) : tieSign;
                                float proximity = 1f - ((dist - 0.4f) / Math.Max(0.1f, cone - 0.4f));
                                float latFactor = 1f - (absLat / 1.15f);
                                float overtakeMag = (0.95f + (0.30f * proximity)) * (0.55f + (0.45f * latFactor));
                                overX += rightX * side * overtakeMag;
                                overZ += rightZ * side * overtakeMag;
                            }
                        }
                    }
                }
            }

            Vec3Data combined = NormalizeHorizontal(new Vec3Data(baseX + repX + overX, 0f, baseZ + repZ + overZ));
            if (combined.Equals(Vec3Data.Zero))
            {
                outDirX = baseX;
                outDirZ = baseZ;
                return;
            }

            outDirX = combined.X;
            outDirZ = combined.Z;
        }

        /// <summary>
        /// Deterministic golden-ratio animation desynchronization profile per botId so crowds never march,
        /// swing, or repair in robotic lockstep.
        /// </summary>
        public static void ComputeBotAnimDesyncProfile(
            int botId,
            out float cycleOffset01,
            out float strideCadence,
            out float actionJitterSec,
            out float repairCadenceSec)
        {
            double idx = unchecked((uint)botId) + 1.0;
            double fracCycle = (idx * 0.6180339887498949) % 1.0;   // golden ratio conjugate
            double fracStride = (idx * 0.7548776662466927) % 1.0;  // plastic ratio conjugate
            double fracAction = (idx * 0.5698402909980532) % 1.0;
            double fracRepair = (idx * 0.4142135623730950) % 1.0;  // sqrt(2) - 1

            cycleOffset01 = (float)fracCycle;
            if (cycleOffset01 < 0f) cycleOffset01 = 0f;
            if (cycleOffset01 >= 0.9999f) cycleOffset01 = 0.9998f;

            strideCadence = 0.94f + ((float)fracStride * 0.12f);    // [0.94, 1.06]
            actionJitterSec = 0.48f + ((float)fracAction * 0.18f);  // [0.48, 0.66]
            repairCadenceSec = 0.56f + ((float)fracRepair * 0.20f); // [0.56, 0.76]
        }

        /// <summary>
        /// Normalizes a horizontal XZ direction vector, discarding Y. Returns Zero for degenerate or non-finite inputs.
        /// </summary>
        public static Vec3Data NormalizeHorizontal(Vec3Data v)
        {
            if (float.IsNaN(v.X) || float.IsInfinity(v.X) || float.IsNaN(v.Z) || float.IsInfinity(v.Z))
            {
                return Vec3Data.Zero;
            }

            float lenSq = (v.X * v.X) + (v.Z * v.Z);
            if (lenSq <= 1e-8f)
            {
                return Vec3Data.Zero;
            }

            float invLen = 1f / (float)Math.Sqrt(lenSq);
            return new Vec3Data(v.X * invLen, 0f, v.Z * invLen);
        }

        /// <summary>
        /// Rotates a horizontal XZ vector clockwise (right = +angleDeg, left = -angleDeg) around +Y,
        /// matching Unity's Quaternion.Euler(0, angleDeg, 0).
        /// </summary>
        public static Vec3Data RotateHorizontalXZ(Vec3Data dir, float angleDeg)
        {
            Vec3Data norm = NormalizeHorizontal(dir);
            if (norm.Equals(Vec3Data.Zero) || float.IsNaN(angleDeg) || float.IsInfinity(angleDeg))
            {
                return norm;
            }

            double rad = angleDeg * (Math.PI / 180.0);
            float cos = (float)Math.Cos(rad);
            float sin = (float)Math.Sin(rad);
            return NormalizeHorizontal(new Vec3Data(
                (norm.X * cos) + (norm.Z * sin),
                0f,
                (-norm.X * sin) + (norm.Z * cos)));
        }

        /// <summary>
        /// Dual-layer ground, viaduct, and stair vertical snapping.
        /// Evaluates both piece/deck/stair/porch raycast hits and terrain ground height:
        /// - Ignores overhead ceilings (&gt; 1.8m above currentY)
        /// - Allows smooth step-up onto stairs/porches (&lt;= 1.4m above currentY)
        /// - Ignores drops beyond 2.6m so chasms/dropped drawbridges still let gravity drop the bot
        /// - Smoothly tracks stairs and keeps viaduct runners glued to deck planks without clipping.
        /// </summary>
        public static float ComputeSmoothedVerticalSnap(
            float currentY,
            float verticalVelocity,
            bool wasGrounded,
            bool hasPieceHit,
            float pieceHitY,
            bool hasTerrainGround,
            float terrainGroundY,
            float dt,
            out bool isGrounded,
            out float resolvedSurfaceY,
            float snapRate = DefaultVerticalSnapRate)
        {
            isGrounded = false;
            resolvedSurfaceY = currentY;

            if (float.IsNaN(currentY) || float.IsInfinity(currentY))
            {
                return currentY;
            }

            bool pieceValid = IsWalkableSurfaceCandidate(currentY, hasPieceHit, pieceHitY);
            bool terrainValid = IsWalkableSurfaceCandidate(currentY, hasTerrainGround, terrainGroundY);

            if (!pieceValid && !terrainValid)
            {
                return currentY;
            }

            float targetY;
            if (pieceValid && terrainValid)
            {
                targetY = Math.Max(pieceHitY, terrainGroundY);
            }
            else
            {
                targetY = pieceValid ? pieceHitY : terrainGroundY;
            }

            resolvedSurfaceY = targetY;

            // Preserve intentional upward jumps / knockback launches away from a surface at or below feet
            if (verticalVelocity > 0.5f && targetY <= currentY + 0.15f)
            {
                isGrounded = false;
                return currentY;
            }

            float deltaY = targetY - currentY;

            // Falling through air: only land once within landing tolerance or below surface
            if (!wasGrounded && deltaY < -AirborneLandingToleranceMeters)
            {
                isGrounded = false;
                return currentY;
            }

            // Walking off a steep ledge (> GroundedStepDownToleranceMeters): let gravity pull down
            if (wasGrounded && deltaY < -GroundedStepDownToleranceMeters)
            {
                isGrounded = false;
                return currentY;
            }

            isGrounded = true;

            // Never clip beneath a solid viaduct/floor while descending
            if (deltaY >= 0f && verticalVelocity < -0.5f)
            {
                return targetY;
            }

            if (Math.Abs(deltaY) <= 0.02f)
            {
                return targetY;
            }

            float safeDt = (dt > 0f && !float.IsNaN(dt) && !float.IsInfinity(dt)) ? Math.Min(dt, 0.25f) : 0.016f;
            float rate = (snapRate > 0f && !float.IsNaN(snapRate) && !float.IsInfinity(snapRate)) ? snapRate : DefaultVerticalSnapRate;
            float alpha = Clamp01(safeDt * rate);
            return currentY + (deltaY * alpha);
        }

        private static bool IsWalkableSurfaceCandidate(float currentY, bool hasHit, float hitY)
        {
            if (!hasHit || float.IsNaN(hitY) || float.IsInfinity(hitY))
            {
                return false;
            }

            float delta = hitY - currentY;
            if (delta > OverheadCeilingIgnoreHeightMeters)
            {
                return false;
            }

            if (delta > MaxStepUpHeightMeters)
            {
                return false;
            }

            if (delta < -MaxSnapDownDistanceMeters)
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Evaluates 3 horizontal whisker rays (forward 1.5m and +/-35 deg left/right) and returns a
        /// normalized horizontal steering direction around village cabins, barricades, and course pillars.
        /// </summary>
        public static Vec3Data ComputeWhiskerSteerDirection(
            Vec3Data desiredDir,
            bool forwardBlocked,
            bool leftBlocked,
            bool rightBlocked,
            int tieBreakSign = 1)
        {
            return ComputeWhiskerSteerDirection(
                desiredDir,
                forwardBlocked,
                leftBlocked,
                rightBlocked,
                forwardBlocked ? 0.4f : WhiskerForwardRangeMeters,
                leftBlocked ? 0.4f : WhiskerSideRangeMeters,
                rightBlocked ? 0.4f : WhiskerSideRangeMeters,
                tieBreakSign);
        }

        /// <summary>
        /// Evaluates 3 horizontal whisker rays with hit clearance distances (in meters) and returns a
        /// normalized horizontal steering vector avoiding obstacles smoothly.
        /// </summary>
        public static Vec3Data ComputeWhiskerSteerDirection(
            Vec3Data desiredDir,
            bool forwardBlocked,
            bool leftBlocked,
            bool rightBlocked,
            float forwardClearDist,
            float leftClearDist,
            float rightClearDist,
            int tieBreakSign = 1)
        {
            Vec3Data forward = NormalizeHorizontal(desiredDir);
            if (forward.Equals(Vec3Data.Zero))
            {
                return Vec3Data.Zero;
            }

            float leftClear = Clamp01(leftClearDist / WhiskerSideRangeMeters);
            float rightClear = Clamp01(rightClearDist / WhiskerSideRangeMeters);
            int preferredSign = tieBreakSign >= 0 ? 1 : -1;

            if (!forwardBlocked)
            {
                if (!leftBlocked && !rightBlocked)
                {
                    return forward;
                }

                if (leftBlocked && !rightBlocked)
                {
                    float angle = 18f + ((1f - leftClear) * 14f);
                    return RotateHorizontalXZ(forward, angle);
                }

                if (!leftBlocked && rightBlocked)
                {
                    float angle = -(18f + ((1f - rightClear) * 14f));
                    return RotateHorizontalXZ(forward, angle);
                }

                // Both side whiskers grazed while center is open (doorway/narrow corridor): stay centered
                float corridorBias = (rightClear - leftClear) * 16f;
                return Math.Abs(corridorBias) < 1f ? forward : RotateHorizontalXZ(forward, corridorBias);
            }

            // Forward ray blocked (within 1.5m)
            if (!leftBlocked && rightBlocked)
            {
                return RotateHorizontalXZ(forward, -55f);
            }

            if (leftBlocked && !rightBlocked)
            {
                return RotateHorizontalXZ(forward, 55f);
            }

            if (!leftBlocked && !rightBlocked)
            {
                float diff = rightClear - leftClear;
                int sign = Math.Abs(diff) > 0.05f ? (diff > 0f ? 1 : -1) : preferredSign;
                return RotateHorizontalXZ(forward, sign * 48f);
            }

            // Forward + both +/-35 deg whiskers blocked (flat wall / corner): sharp slide toward greater clearance
            float cornerDiff = rightClear - leftClear;
            int escapeSign = Math.Abs(cornerDiff) > 0.05f ? (cornerDiff > 0f ? 1 : -1) : preferredSign;
            return RotateHorizontalXZ(forward, escapeSign * 85f);
        }

        /// <summary>
        /// Returns true when horizontal movement over the stuck check window (&gt;= 1.1s) is below 0.35m.
        /// </summary>
        public static bool IsHorizontallyStuck(
            Vec3Data anchorPos,
            Vec3Data currentPos,
            float elapsedSec,
            float windowSec = StuckCheckWindowSec,
            float minProgressMeters = StuckProgressThresholdMeters)
        {
            if (float.IsNaN(elapsedSec) || float.IsInfinity(elapsedSec) || elapsedSec < windowSec)
            {
                return false;
            }

            float dx = currentPos.X - anchorPos.X;
            float dz = currentPos.Z - anchorPos.Z;
            if (float.IsNaN(dx) || float.IsInfinity(dx) || float.IsNaN(dz) || float.IsInfinity(dz))
            {
                return false;
            }

            float dist = (float)Math.Sqrt((dx * dx) + (dz * dz));
            return dist < minProgressMeters;
        }

        /// <summary>
        /// Computes an unwedge steering direction rotated 80-115 degrees away from a blocked heading,
        /// preferring an open whisker side when available and alternating across consecutive attempts.
        /// </summary>
        public static Vec3Data ComputeUnwedgeHeading(
            Vec3Data blockedHeading,
            int unwedgeAttempt,
            int botSeed = 0,
            bool leftClear = false,
            bool rightClear = false)
        {
            Vec3Data baseDir = NormalizeHorizontal(blockedHeading);
            if (baseDir.Equals(Vec3Data.Zero))
            {
                baseDir = new Vec3Data(0f, 0f, 1f);
            }

            int safeAttempt = unwedgeAttempt < 0 ? -unwedgeAttempt : unwedgeAttempt;
            int safeSeed = botSeed == int.MinValue ? 0 : Math.Abs(botSeed);
            float span = UnwedgeMaxAngleDeg - UnwedgeMinAngleDeg; // 35 deg
            int bucket = ((safeSeed * 13) + (safeAttempt * 17)) % 36;
            float angleMag = UnwedgeMinAngleDeg + ((bucket / 35f) * span);
            if (angleMag < UnwedgeMinAngleDeg) angleMag = UnwedgeMinAngleDeg;
            if (angleMag > UnwedgeMaxAngleDeg) angleMag = UnwedgeMaxAngleDeg;

            int sign;
            if (rightClear && !leftClear)
            {
                sign = 1;
            }
            else if (leftClear && !rightClear)
            {
                sign = -1;
            }
            else
            {
                sign = ((safeSeed + safeAttempt) % 2 == 0) ? 1 : -1;
            }

            return RotateHorizontalXZ(baseDir, sign * angleMag);
        }

        /// <summary>
        /// Returns true only for grounded DraugrSiege modes (OpenWorldSiege, OpenWorldRealVillage, GroundedLand).
        /// Keeps Gauntlet, Derby, Spleef, and HotPotato ocean splash elimination strictly intact.
        /// </summary>
        public static bool ShouldUseShallowWaterRecovery(
            DeathrunGameMode mode,
            DeathrunPlacementKind placementKind,
            bool isOpenWorldSiegeActive)
        {
            if (mode != DeathrunGameMode.DraugrSiege)
            {
                return false;
            }

            return isOpenWorldSiegeActive ||
                   placementKind == DeathrunPlacementKind.OpenWorldHere ||
                   placementKind == DeathrunPlacementKind.GroundedLand;
        }

        /// <summary>
        /// In grounded DraugrSiege modes, if a Hearth-Guard bot steps into coastal/pond water (Y &lt; 29.8f),
        /// clamps vertical elevation to at least the 29.6f swim surface and computes a horizontal steering
        /// vector uphill back toward the Siege Hearth.
        /// </summary>
        public static bool ComputeWaterRecoverySteer(
            DeathrunGameMode mode,
            DeathrunPlacementKind placementKind,
            bool isOpenWorldSiegeActive,
            Vec3Data botPos,
            Vec3Data hearthPos,
            out Vec3Data steerDir,
            out float clampedY)
        {
            steerDir = Vec3Data.Zero;
            clampedY = botPos.Y;

            if (!ShouldUseShallowWaterRecovery(mode, placementKind, isOpenWorldSiegeActive))
            {
                return false;
            }

            if (float.IsNaN(botPos.Y) || float.IsInfinity(botPos.Y) || botPos.Y >= ShallowWaterTriggerY)
            {
                return false;
            }

            clampedY = Math.Max(botPos.Y, ShallowWaterSwimSurfaceY);
            Vec3Data toHearth = new Vec3Data(hearthPos.X - botPos.X, 0f, hearthPos.Z - botPos.Z);
            steerDir = NormalizeHorizontal(toHearth);
            if (steerDir.Equals(Vec3Data.Zero))
            {
                steerDir = new Vec3Data(0f, 0f, 1f);
            }

            return true;
        }

        private static float Clamp01(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
            {
                return 0f;
            }

            return value >= 1f ? 1f : value;
        }
    }

    /// <summary>
    /// Pure-C# key label formatter shared by <c>DeathrunConfig.FormatKeyCode</c> and headless xUnit tests.
    /// Converts Unity KeyCode integer values into concise, player-facing keycaps (e.g. 59 / Semicolon -> ";").
    /// </summary>
    public static class DeathrunKeyLabelHelper
    {
        public static string FormatUnityKeyCodeInt(int keyCode, string fallbackName)
        {
            switch (keyCode)
            {
                case 59: return ";";   // KeyCode.Semicolon
                case 44: return ",";   // KeyCode.Comma
                case 46: return ".";   // KeyCode.Period
                case 47: return "/";   // KeyCode.Slash
                case 92: return "\\";  // KeyCode.Backslash
                case 91: return "[";   // KeyCode.LeftBracket
                case 93: return "]";   // KeyCode.RightBracket
                case 45: return "-";   // KeyCode.Minus
                case 61: return "=";   // KeyCode.Equals
                case 39: return "'";   // KeyCode.Quote
                case 96: return "`";   // KeyCode.BackQuote
                case 13: return "Enter"; // KeyCode.Return
                case 27: return "Esc";   // KeyCode.Escape
                case 32: return "Space"; // KeyCode.Space
                case 9: return "Tab";    // KeyCode.Tab
                case 323: return "LMB";  // KeyCode.Mouse0
                case 324: return "RMB";  // KeyCode.Mouse1
                case 325: return "MMB";  // KeyCode.Mouse2
                case 303:
                case 304: return "Shift"; // RightShift / LeftShift
                case 305:
                case 306: return "Ctrl";  // RightControl / LeftControl
                case 307:
                case 308: return "Alt";   // RightAlt / LeftAlt
                case 48: return "0";   // Alpha0
                case 49: return "1";   // Alpha1
                case 50: return "2";   // Alpha2
                case 51: return "3";   // Alpha3
                case 52: return "4";   // Alpha4
                case 53: return "5";   // Alpha5
                case 54: return "6";   // Alpha6
                case 55: return "7";   // Alpha7
                case 56: return "8";   // Alpha8
                case 57: return "9";   // Alpha9
                case 256: return "Num0";
                case 257: return "Num1";
                case 258: return "Num2";
                case 259: return "Num3";
                case 260: return "Num4";
                case 261: return "Num5";
                case 262: return "Num6";
                case 263: return "Num7";
                case 264: return "Num8";
                case 265: return "Num9";
                default:
                    return string.IsNullOrWhiteSpace(fallbackName) ? "?" : fallbackName;
            }
        }
    }

    /// <summary>
    /// Pure-C# 3-second newcomer mode/role objective cue formatter shared by DeathrunHudOverlay
    /// and headless xUnit tests. Returns a crisp 1-line role + objective + primary hotkey cue
    /// across all 5 Deathrun submodes and roles.
    /// </summary>
    public static class DeathrunHudObjectiveHelper
    {
        public static string FormatRoleObjectiveCue(
            DeathrunGameMode mode,
            DeathrunRole role,
            string actionKey = "L",
            string secondaryKey = ";",
            string useKey = "E")
        {
            string act = string.IsNullOrWhiteSpace(actionKey) ? "L" : actionKey;
            string sec = string.IsNullOrWhiteSpace(secondaryKey) ? ";" : secondaryKey;
            string use = string.IsNullOrWhiteSpace(useKey) ? "E" : useKey;

            if (role == DeathrunRole.Spectator)
            {
                return $"SPECTATOR — Orbit rivals [LMB]/[{sec}] or toggle Freecam [RMB] while the round plays out!";
            }

            switch (mode)
            {
                case DeathrunGameMode.LokisGauntlet:
                    if (role == DeathrunRole.Loki)
                    {
                        return $"LOKI — Trigger deadly viaduct traps [{use}] / [{act}] as Runners cross to claim all souls!";
                    }

                    return $"RUNNER — Dash [{act}] & Grapple across the coastal viaduct to reach the Finale Arena! Dodge Loki's traps!";

                case DeathrunGameMode.DraugrSiege:
                    if (role == DeathrunRole.Undead)
                    {
                        return $"UNDEAD — Breach Defender barricades & cycle Undead class [{sec}] before respawning to overrun the Hearth!";
                    }

                    return $"DEFENDER — Fortify barricades with Nails [{act}], refuel the Hearth Dome Ward [{use}], & survive all Draugr waves!";

                case DeathrunGameMode.KnockbackDerby:
                    return $"KNOCKBACK DERBY — Drop MelonBombs [{act}] & clutch Basalt Pads [{sec}] to blast rivals off the Sea-Coliseum!";

                case DeathrunGameMode.RunicSpleef:
                    return $"RUNIC SPLEEF — Smash frozen tiles [{act}] beneath rivals & clutch Basalt [{sec}]! Last Viking above the sea wins!";

                case DeathrunGameMode.HotPotato:
                    return $"SURTLING HOT POTATO — Tag another Viking [{act}] or Smoke-Juke [{sec}] before the Surtling Core detonates!";

                default:
                    return $"RUNNER — Dash [{act}] & Grapple across the coastal viaduct to reach the Finale Arena! Dodge Loki's traps!";
            }
        }

        public static string FormatFinaleDuelCue(DeathrunFinaleMode finale, int aliveCount, string useKey = "E")
        {
            string use = string.IsNullOrWhiteSpace(useKey) ? "E" : useKey;
            switch (finale)
            {
                case DeathrunFinaleMode.CatapultBasketDuel:
                    return $"CATAPULT DUEL — Load BombSiege/Stone with [{use}] & launch over the bastion! • {aliveCount} Duelists Alive";
                case DeathrunFinaleMode.CrowbarShoveBridge:
                    return $"CROWBAR BRIDGE — Smash your rival off the narrow sea-bridge! • {aliveCount} Duelists Alive";
                case DeathrunFinaleMode.InstagibArbalest:
                    return $"INSTAGIB ARBALEST — One-shot crossbow duel across the bastion! • {aliveCount} Duelists Alive";
                case DeathrunFinaleMode.AsksvinSkyJoust:
                    return $"ASKSVIN SKY JOUST — Mount up [{use}] & lance your rival off the ledge! • {aliveCount} Duelists Alive";
                case DeathrunFinaleMode.VikingKnifePit:
                default:
                    return $"VIKING KNIFE PIT — Close-quarters steel duel to the finish! • {aliveCount} Duelists Alive";
            }
        }
    }

    public enum SiegeMobTargetKind
    {
        SouthBreachGate = 0,
        Defender = 1,
        AegisPyre = 2
    }

    public enum SiegeEinherjarActionKind
    {
        Patrol = 0,
        RepairBarricade = 1,
        MeleeCleave = 2,
        BowVolley = 3,
        ChaseThreat = 4,
        MoveToExtraction = 5
    }

    /// <summary>
    /// Pure-C# deterministic Draugr Siege Waves 1-4, South-Causeway Gate-Breach, Valkyrie Aegis Pyre
    /// (Z = 2.4f, MaxHp = 1200f), and LOS-validated Einherjar Hearth-Guard simulation. Never uses Queue&lt;T&gt;.
    /// </summary>
    public sealed class SiegeAegisPyreSimulation
    {
        public const float DefaultMaxHp = DeathrunConstants.SiegeAegisPyreMaxHp;
        public const float DefaultPyreOffsetZ = DeathrunConstants.SiegeAegisPyreOffsetZ;
        public const int DefaultStokeNailCost = 20;
        public const float DefaultStokeHealFraction = 0.15f;
        public const float PyreMeleeAttackRadiusMeters = 2.8f;
        public const float DefenderAggroRadiusMeters = 16.0f;
        public const float EinherjarMeleeEngageMeters = 6.0f;
        public const float EinherjarMeleeHitMeters = 2.8f;
        public const float EinherjarBowRangeMeters = 22.0f;

        public float MaxHp { get; }
        public float CurrentHp { get; private set; }
        public int IntegrityPct => ClampPct((int)Math.Round((CurrentHp / MaxHp) * 100f));
        public bool IsExtinguished => CurrentHp <= 0f;

        public SiegeAegisPyreSimulation(float maxHp = DefaultMaxHp)
        {
            MaxHp = (!float.IsNaN(maxHp) && !float.IsInfinity(maxHp) && maxHp > 1f) ? maxHp : DefaultMaxHp;
            CurrentHp = MaxHp;
        }

        public void Reset()
        {
            CurrentHp = MaxHp;
        }

        public static int ComputeWaveNumber(float phaseElapsedSec, float totalSiegeSec)
        {
            if (float.IsNaN(phaseElapsedSec) || float.IsInfinity(phaseElapsedSec) || phaseElapsedSec < 0f)
            {
                return 1;
            }

            float duration = (!float.IsNaN(totalSiegeSec) && !float.IsInfinity(totalSiegeSec) && totalSiegeSec >= 40f)
                ? totalSiegeSec
                : 40f;
            float quarter = duration * 0.25f;
            if (phaseElapsedSec < quarter) return 1;
            if (phaseElapsedSec < quarter * 2f) return 2;
            if (phaseElapsedSec < quarter * 3f) return 3;
            return 4;
        }

        public static float ResolveSouthBreachGateOffsetZ(string courseName)
        {
            return string.Equals(courseName, "MeadhallHoldout", StringComparison.OrdinalIgnoreCase)
                ? -9.0f
                : -10.0f;
        }

        public static Vec3Data ResolveAegisPyreWorldPos(Vec3Data origin, string courseName)
        {
            float yOff = string.Equals(courseName, "MeadhallHoldout", StringComparison.OrdinalIgnoreCase)
                ? 0.34f
                : 0.05f;
            return new Vec3Data(origin.X, origin.Y + yOff, origin.Z + DefaultPyreOffsetZ);
        }

        public static SiegeMobTargetKind ResolveMobBreachTarget(
            string courseName,
            Vec3Data origin,
            Vec3Data mobPos,
            bool hasDefenderWithin16m,
            out Vec3Data targetPos)
        {
            Vec3Data pyrePos = ResolveAegisPyreWorldPos(origin, courseName);
            if (!mobPos.IsFinite())
            {
                targetPos = pyrePos;
                return SiegeMobTargetKind.AegisPyre;
            }

            if (Vec3Data.Distance(mobPos, pyrePos) <= PyreMeleeAttackRadiusMeters)
            {
                targetPos = pyrePos;
                return SiegeMobTargetKind.AegisPyre;
            }

            if (DeathrunConstants.IsBuiltInSiegeCourse(courseName))
            {
                float gateZ = ResolveSouthBreachGateOffsetZ(courseName);
                if ((mobPos.Z - origin.Z) < (gateZ - 0.5f))
                {
                    targetPos = new Vec3Data(origin.X, origin.Y + 0.4f, origin.Z + gateZ);
                    return SiegeMobTargetKind.SouthBreachGate;
                }
            }

            if (hasDefenderWithin16m)
            {
                targetPos = mobPos;
                return SiegeMobTargetKind.Defender;
            }

            targetPos = pyrePos;
            return SiegeMobTargetKind.AegisPyre;
        }

        public bool ApplyDamage(float damage)
        {
            if (float.IsNaN(damage) || float.IsInfinity(damage) || damage <= 0f || CurrentHp <= 0f)
            {
                return false;
            }

            CurrentHp = Math.Max(0f, CurrentHp - damage);
            return true;
        }

        public bool TryStoke(SiegeNailBudgetTracker nailTracker, string peerId, int nailCost = DefaultStokeNailCost)
        {
            if (nailTracker == null || string.IsNullOrWhiteSpace(peerId) || CurrentHp <= 0f || CurrentHp >= (MaxHp - 1f))
            {
                return false;
            }

            int cost = Math.Max(1, nailCost);
            int available = nailTracker.GetNails(peerId);
            if (available < cost)
            {
                return false;
            }

            nailTracker.InitializePlayer(peerId, available - cost);
            CurrentHp = Math.Min(MaxHp, CurrentHp + (MaxHp * DefaultStokeHealFraction));
            return true;
        }

        public static SiegeEinherjarActionKind EvaluateEinherjarAction(
            bool isExtractionPhase,
            bool hasThreatInBowRange,
            float threatDistanceMeters,
            bool hasClearLineOfSight,
            bool hasDamagedBarricade,
            bool attackReady)
        {
            if (isExtractionPhase)
            {
                return SiegeEinherjarActionKind.MoveToExtraction;
            }

            if (hasThreatInBowRange &&
                !float.IsNaN(threatDistanceMeters) &&
                threatDistanceMeters >= 0f &&
                threatDistanceMeters <= EinherjarBowRangeMeters)
            {
                if (threatDistanceMeters <= EinherjarMeleeEngageMeters)
                {
                    if (threatDistanceMeters <= EinherjarMeleeHitMeters && hasClearLineOfSight && attackReady)
                    {
                        return SiegeEinherjarActionKind.MeleeCleave;
                    }

                    return SiegeEinherjarActionKind.ChaseThreat;
                }

                if (hasClearLineOfSight && attackReady)
                {
                    return SiegeEinherjarActionKind.BowVolley;
                }
            }

            if (hasDamagedBarricade)
            {
                return SiegeEinherjarActionKind.RepairBarricade;
            }

            return SiegeEinherjarActionKind.Patrol;
        }

        private static int ClampPct(int pct)
        {
            if (pct < 0) return 0;
            if (pct > 100) return 100;
            return pct;
        }
    }
}
