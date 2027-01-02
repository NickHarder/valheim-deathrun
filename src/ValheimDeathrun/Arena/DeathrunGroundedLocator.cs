using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Arena
{
    /// <summary>
    /// Deterministic SE-quadrant biome &amp; coastal fjord site locator, non-persistent pier/foundation
    /// skirt spawner, and reversible world foliage clearer for ValheimDeathrun grounded modes.
    /// Scans Deathrun's SE Quadrant (X in [1500, 6200], Z in [-6200, -1500]) using WorldGenerator.instance
    /// while avoiding any player PrivateArea ward ZDOs within 200m. Never uses Queue&lt;T&gt; or ZNet.IsDedicated().
    /// </summary>
    public static class DeathrunGroundedLocator
    {
        private static readonly int GuardStonePrefabHash = "guard_stone".GetStableHashCode();
        private static readonly List<GameObject> HiddenFoliageObjects = new List<GameObject>(128);
        private static readonly HashSet<int> HiddenFoliageInstanceIds = new HashSet<int>();
        private static readonly List<Vector2> WardPositionsScratch = new List<Vector2>(32);
        private static readonly RaycastHit[] ApproachRoofHitScratch = new RaycastHit[8];
        private static readonly Collider[] ApproachWallOverlapScratch = new Collider[8];
        private static float _foliageSweepAccumulatorSec;

        public static GroundedPlacementSpec ResolveCoursePlacement(
            CourseSidecarData sidecar,
            string configuredMode,
            Vector3? hostAnchorPos = null,
            DeathrunGameMode? modeOverride = null)
        {
            DeathrunGameMode mode = modeOverride ?? (sidecar != null ? sidecar.Mode : DeathrunGameMode.LokisGauntlet);
            string courseName = sidecar != null ? (sidecar.CourseName ?? string.Empty) : string.Empty;
            string normalizedMode = DeathrunGroundedMath.NormalizePlacementMode(configuredMode);

            // 1. OpenWorldRealVillage scans real generated Valheim villages & ruins (150m ward buffer)
            if (DeathrunGroundedMath.IsRealVillageSiegeCourseName(courseName))
            {
                CollectActiveWardPositions(WardPositionsScratch);
                if (TryFindRealVanillaVillageSite(hostAnchorPos, WardPositionsScratch, out GroundedPlacementSpec villageSpec))
                {
                    return villageSpec;
                }

                // Fallback 1: OpenWorldSiege at host position if available
                if (hostAnchorPos.HasValue)
                {
                    return BuildOpenWorldAnchorSpec(hostAnchorPos.Value, "RealVillageFallback -> OpenWorldSiege");
                }

                // Fallback 2: Flat Meadows clearing
                if (TryFindGroundedSiegeSite("MeadhallHoldout", WardPositionsScratch, out GroundedPlacementSpec clearingSpec))
                {
                    clearingSpec.PlacementKind = DeathrunPlacementKind.OpenWorldHere;
                    clearingSpec.IsOpenWorldSiege = true;
                    clearingSpec.SiteSummary = "RealVillageFallback -> " + clearingSpec.SiteSummary;
                    return clearingSpec;
                }

                return BuildOpenWorldAnchorSpec(Vector3.zero, "RealVillageFallback -> Meadows Origin");
            }

            // 2. OpenWorldSiege (/dr here) anchors directly at the host's live open-world position
            if (DeathrunGroundedMath.IsOpenWorldSiegeCourseName(courseName) ||
                (mode == DeathrunGameMode.DraugrSiege &&
                 string.Equals(normalizedMode, DeathrunGroundedMath.PlacementModeOpenWorld, StringComparison.OrdinalIgnoreCase) &&
                 hostAnchorPos.HasValue))
            {
                return BuildOpenWorldAnchorSpec(hostAnchorPos ?? Vector3.zero, "OpenWorldSiege");
            }

            // 2. Explicit SkyCourseFallback or unavailable WorldGenerator
            if (string.Equals(normalizedMode, DeathrunGroundedMath.PlacementModeSkyFallback, StringComparison.OrdinalIgnoreCase) ||
                WorldGenerator.instance == null)
            {
                return BuildSkyFallbackSpec();
            }

            CollectActiveWardPositions(WardPositionsScratch);

            if (mode == DeathrunGameMode.DraugrSiege)
            {
                if (TryFindGroundedSiegeSite(courseName, WardPositionsScratch, out GroundedPlacementSpec siegeSpec))
                {
                    return siegeSpec;
                }
            }
            else if (mode == DeathrunGameMode.LokisGauntlet)
            {
                if (TryFindCoastalFjordSite(
                        isDerbyColiseum: false,
                        isGlacierSpleef: false,
                        courseName,
                        WardPositionsScratch,
                        out GroundedPlacementSpec fjordSpec))
                {
                    return fjordSpec;
                }
            }
            else
            {
                // KnockbackDerby / RunicSpleef / HotPotato coastal sea-coliseum
                bool isGlacierSpleef = mode == DeathrunGameMode.RunicSpleef ||
                                       DeathrunGroundedMath.IsGlacierSpleefCourseName(courseName);
                if (TryFindCoastalFjordSite(
                        isDerbyColiseum: true,
                        isGlacierSpleef: isGlacierSpleef,
                        courseName,
                        WardPositionsScratch,
                        out GroundedPlacementSpec baySpec))
                {
                    return baySpec;
                }
            }

            Jotunn.Logger.LogWarning(
                $"[ValheimDeathrun.Grounded] No suitable SE grounded/coastal site found for '{courseName}' ({mode}); using SkyCourseFallback.");
            return BuildSkyFallbackSpec();
        }

        public static GroundedPlacementSpec BuildSkyFallbackSpec()
        {
            float sx = DeathrunConfig.CourseCenterX != null ? DeathrunConfig.CourseCenterX.Value : DeathrunConstants.CourseCenterX;
            float sy = DeathrunConfig.CourseAltitudeY != null ? DeathrunConfig.CourseAltitudeY.Value : DeathrunConstants.CourseAltitudeY;
            float sz = DeathrunConfig.CourseCenterZ != null ? DeathrunConfig.CourseCenterZ.Value : DeathrunConstants.CourseCenterZ;

            return new GroundedPlacementSpec
            {
                Origin = new Vec3Data(sx, sy, sz),
                PlacementKind = DeathrunPlacementKind.SkyCourseFallback,
                KillFloorY = DeathrunConstants.KillFloorY,
                DerbyKillFloorY = DeathrunConstants.DerbyKillFloorY,
                SeabedY = sy - 20f,
                MinFootprintGroundY = sy,
                MaxFootprintGroundY = sy,
                IsOpenWorldSiege = false,
                SiteSummary = $"SkyCourseFallback ({sx:0}, {sy:0}, {sz:0})"
            };
        }

        public static string ChoosePierPrefabForCourse(string courseName)
        {
            if (string.IsNullOrWhiteSpace(courseName))
            {
                return "stone_wall_4x2";
            }

            string t = courseName.Trim();
            if (t.IndexOf("Ashlands", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("GlacierDerby", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Piece_grausten_wall_2x2";
            }

            if (string.Equals(t, "BifrostRun", StringComparison.OrdinalIgnoreCase))
            {
                return "stone_wall_4x2";
            }

            if (t.IndexOf("Bifrost", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("Mistlands", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "blackmarble_2x2x2";
            }

            return "stone_wall_4x2";
        }

        /// <summary>
        /// Spawns non-persistent dr_course_piece foundation piers or stone skirts for grounded
        /// fortresses, coastal fjord viaducts, and coastal sea-coliseums.
        /// </summary>
        public static int SpawnGroundedFoundationsServer(
            GroundedPlacementSpec spec,
            CourseSidecarData sidecar,
            int instanceId,
            Func<string, Vector3, Quaternion, int, ZDOID> spawnCoursePieceFn)
        {
            if (spec == null || sidecar == null || spawnCoursePieceFn == null)
            {
                return 0;
            }

            if (spec.PlacementKind == DeathrunPlacementKind.SkyCourseFallback ||
                spec.PlacementKind == DeathrunPlacementKind.OpenWorldHere)
            {
                return 0;
            }

            string pierPrefab = ChoosePierPrefabForCourse(sidecar.CourseName);
            List<Vec3Data> positions;

            if (spec.PlacementKind == DeathrunPlacementKind.GroundedLand)
            {
                positions = DeathrunGroundedMath.BuildSiegeFoundationSkirtPositions(
                    spec.Origin,
                    spec.MinFootprintGroundY);
            }
            else if (spec.PlacementKind == DeathrunPlacementKind.CoastalFjordViaduct)
            {
                positions = DeathrunGroundedMath.BuildViaductPierPositions(
                    spec.Origin,
                    spec.SeabedY);
            }
            else if (spec.PlacementKind == DeathrunPlacementKind.CoastalBayColiseum)
            {
                positions = DeathrunGroundedMath.BuildDerbyColiseumPierPositions(
                    spec.Origin,
                    spec.SeabedY);
            }
            else
            {
                return 0;
            }

            int spawned = 0;
            for (int i = 0; i < positions.Count; i++)
            {
                Vec3Data p = positions[i];
                ZDOID id = spawnCoursePieceFn(
                    pierPrefab,
                    new Vector3(p.X, p.Y, p.Z),
                    Quaternion.identity,
                    instanceId);
                if (!id.IsNone())
                {
                    spawned++;
                }
            }

            if (spawned > 0)
            {
                Jotunn.Logger.LogInfo(
                    $"[ValheimDeathrun.Grounded] Spawned {spawned} foundation/pier pieces ({pierPrefab}) for {spec.PlacementKind}.");
            }

            if (spec.PlacementKind == DeathrunPlacementKind.GroundedLand)
            {
                int stairsSpawned = SpawnSiegeEntranceStepsServer(spec, instanceId, spawnCoursePieceFn);
                spawned += stairsSpawned;
            }

            return spawned;
        }

        private static int SpawnSiegeEntranceStepsServer(
            GroundedPlacementSpec spec,
            int instanceId,
            Func<string, Vector3, Quaternion, int, ZDOID> spawnCoursePieceFn)
        {
            if (spec == null || spawnCoursePieceFn == null)
            {
                return 0;
            }

            List<(Vec3Data Pos, float YawDeg)> stairs = DeathrunGroundedMath.BuildSiegeEntranceStairPlacements(
                spec.Origin,
                (wx, wz) =>
                {
                    Vector3 p = new Vector3(wx, spec.Origin.Y, wz);
                    if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(p, out float gy))
                    {
                        return gy;
                    }

                    if (WorldGenerator.instance != null)
                    {
                        return WorldGenerator.instance.GetHeight(wx, wz);
                    }

                    return spec.MinFootprintGroundY;
                });

            int spawned = 0;
            for (int i = 0; i < stairs.Count; i++)
            {
                var step = stairs[i];
                ZDOID id = spawnCoursePieceFn(
                    "stone_stair",
                    new Vector3(step.Pos.X, step.Pos.Y, step.Pos.Z),
                    Quaternion.Euler(0f, step.YawDeg, 0f),
                    instanceId);
                if (!id.IsNone())
                {
                    spawned++;
                }
            }

            if (spawned > 0)
            {
                Jotunn.Logger.LogInfo(
                    $"[ValheimDeathrun.Grounded] Spawned {spawned} exterior stone_stair entrance steps down to terrain.");
            }

            return spawned;
        }

        /// <summary>
        /// Spawns stone/blackmarble sea-tower piers straight down into the Y=20m seabed beneath
        /// coastal Finale duel pads (CatapultBasketDuel, CrowbarShoveBridge, etc.).
        /// </summary>
        public static int SpawnFinaleSeaTowerPiersServer(
            Vector3 finaleCenter,
            DeathrunFinaleMode mode,
            string courseName,
            int instanceId,
            Func<string, Vector3, Quaternion, int, ZDOID> spawnCoursePieceFn)
        {
            if (finaleCenter.y >= DeathrunGroundedMath.SkyAltitudeThresholdY || spawnCoursePieceFn == null)
            {
                return 0;
            }

            string pierPrefab = ChoosePierPrefabForCourse(courseName);
            List<Vec3Data> positions = DeathrunGroundedMath.BuildFinaleSeaTowerPierPositions(
                new Vec3Data(finaleCenter.x, finaleCenter.y, finaleCenter.z),
                mode,
                DeathrunGroundedMath.ViaductSeabedAnchorY);

            int spawned = 0;
            for (int i = 0; i < positions.Count; i++)
            {
                Vec3Data p = positions[i];
                ZDOID id = spawnCoursePieceFn(
                    pierPrefab,
                    new Vector3(p.X, p.Y, p.Z),
                    Quaternion.identity,
                    instanceId);
                if (!id.IsNone())
                {
                    spawned++;
                }
            }

            return spawned;
        }

        /// <summary>
        /// Temporarily hides non-Deathrun TreeBase, MineRock, and MineRock5 visuals overlapping
        /// a grounded DraugrSiege fortress footprint and restores them cleanly on cleanup.
        /// </summary>
        public static int HideOverlappingWorldFoliage(Vector3 origin, float halfExtentX = 28f, float halfExtentZ = 36f)
        {
            RestoreHiddenWorldFoliage();
            _foliageSweepAccumulatorSec = 0f;
            int hidden = SweepOverlappingWorldFoliageIncremental(origin, halfExtentX, halfExtentZ);
            if (hidden > 0)
            {
                Jotunn.Logger.LogInfo(
                    $"[ValheimDeathrun.Grounded] Temporarily hid {hidden} overlapping TreeBase/MineRock object(s) inside grounded fortress footprint.");
            }

            return hidden;
        }

        /// <summary>
        /// Throttled 1.0s continuous sweep that hides any newly streamed TreeBase, MineRock, or
        /// MineRock5 inside a built grounded Siege footprint without restoring previously hidden ones.
        /// </summary>
        public static void TickContinuousFoliageSweep(
            float dt,
            bool isActiveBuiltGroundedSiege,
            Vector3 origin,
            float halfExtentX = 28f,
            float halfExtentZ = 36f)
        {
            if (!isActiveBuiltGroundedSiege)
            {
                _foliageSweepAccumulatorSec = 0f;
                return;
            }

            _foliageSweepAccumulatorSec += Mathf.Max(0f, dt);
            if (_foliageSweepAccumulatorSec < DeathrunGroundedMath.ContinuousFoliageSweepIntervalSec)
            {
                return;
            }

            _foliageSweepAccumulatorSec = 0f;
            SweepOverlappingWorldFoliageIncremental(origin, halfExtentX, halfExtentZ);
        }

        public static int SweepOverlappingWorldFoliageIncremental(
            Vector3 origin,
            float halfExtentX = 28f,
            float halfExtentZ = 36f)
        {
            int hidden = 0;
            TreeBase[] trees = UnityEngine.Object.FindObjectsByType<TreeBase>(FindObjectsSortMode.None);
            if (trees != null)
            {
                for (int i = 0; i < trees.Length; i++)
                {
                    TreeBase tree = trees[i];
                    if (tree != null && TryHideIfInFootprint(tree.gameObject, origin, halfExtentX, halfExtentZ))
                    {
                        hidden++;
                    }
                }
            }

            MineRock[] rocks = UnityEngine.Object.FindObjectsByType<MineRock>(FindObjectsSortMode.None);
            if (rocks != null)
            {
                for (int i = 0; i < rocks.Length; i++)
                {
                    MineRock rock = rocks[i];
                    if (rock != null && TryHideIfInFootprint(rock.gameObject, origin, halfExtentX, halfExtentZ))
                    {
                        hidden++;
                    }
                }
            }

            MineRock5[] rocks5 = UnityEngine.Object.FindObjectsByType<MineRock5>(FindObjectsSortMode.None);
            if (rocks5 != null)
            {
                for (int i = 0; i < rocks5.Length; i++)
                {
                    MineRock5 rock = rocks5[i];
                    if (rock != null && TryHideIfInFootprint(rock.gameObject, origin, halfExtentX, halfExtentZ))
                    {
                        hidden++;
                    }
                }
            }

            return hidden;
        }

        public static void RestoreHiddenWorldFoliage()
        {
            _foliageSweepAccumulatorSec = 0f;
            for (int i = 0; i < HiddenFoliageObjects.Count; i++)
            {
                GameObject go = HiddenFoliageObjects[i];
                if (go != null)
                {
                    go.SetActive(true);
                }
            }

            HiddenFoliageObjects.Clear();
            HiddenFoliageInstanceIds.Clear();
        }

        /// <summary>
        /// Resolves up to 4 terrain-aware walkable dry-land outdoor Siege approach portals around
        /// <paramref name="center"/> at <paramref name="radius"/> (clamped to 24m-36m), avoiding
        /// submerged terrain (&lt; 30.8m), steep slopes (&gt; 6m), house walls, and roofed interiors.
        /// </summary>
        public static List<Vector3> ResolveDryLandSiegeApproachPortals(
            Vector3 center,
            float radius = DeathrunGroundedMath.SiegeApproachDefaultRadiusMeters)
        {
            var portals = new List<Vector3>(DeathrunGroundedMath.SiegeApproachTargetPortalCount);
            if (center.y >= DeathrunGroundedMath.SkyAltitudeThresholdY)
            {
                return portals;
            }

            List<Vec3Data> solved = DeathrunGroundedMath.SelectDryLandSiegePortals(
                new Vec3Data(center.x, center.y, center.z),
                radius,
                (wx, wz) => SampleLiveGroundHeight(wx, wz, center.y),
                IsLiveApproachPointRoofOrWallBlocked,
                DeathrunGroundedMath.SiegeApproachTargetPortalCount);

            for (int i = 0; i < solved.Count; i++)
            {
                Vec3Data p = solved[i];
                portals.Add(new Vector3(p.X, p.Y, p.Z));
            }

            return portals;
        }

        private static float SampleLiveGroundHeight(float wx, float wz, float fallbackY)
        {
            if (ZoneSystem.instance != null &&
                ZoneSystem.instance.GetGroundHeight(new Vector3(wx, fallbackY + 20f, wz), out float groundY))
            {
                return groundY;
            }

            if (WorldGenerator.instance != null)
            {
                return WorldGenerator.instance.GetHeight(wx, wz);
            }

            return fallbackY;
        }

        private static bool IsLiveApproachPointRoofOrWallBlocked(float wx, float groundY, float wz)
        {
            // 1. Check overhead roof / canopy / ceiling blockage with upward raycast
            Vector3 rayOrigin = new Vector3(wx, groundY + 0.65f, wz);
            int hitCount = Physics.RaycastNonAlloc(rayOrigin, Vector3.up, ApproachRoofHitScratch, 14.0f);
            for (int i = 0; i < hitCount; i++)
            {
                Collider col = ApproachRoofHitScratch[i].collider;
                if (col == null || col.isTrigger)
                {
                    continue;
                }

                if (col.GetComponentInParent<Heightmap>() != null ||
                    col.GetComponentInParent<Character>() != null)
                {
                    continue;
                }

                return true;
            }

            // 2. Check torso-height overlap against house walls / structural pieces
            Vector3 bodyProbe = new Vector3(wx, groundY + 1.25f, wz);
            int overlapCount = Physics.OverlapSphereNonAlloc(bodyProbe, 0.75f, ApproachWallOverlapScratch);
            for (int i = 0; i < overlapCount; i++)
            {
                Collider col = ApproachWallOverlapScratch[i];
                if (col == null || col.isTrigger)
                {
                    continue;
                }

                if (col.GetComponentInParent<Piece>() != null ||
                    col.GetComponentInParent<WearNTear>() != null)
                {
                    return true;
                }
            }

            return false;
        }

        // --------------------------------------------------------------------
        // SE Quadrant Deterministic Site Scanners
        // --------------------------------------------------------------------

        private static GroundedPlacementSpec BuildOpenWorldAnchorSpec(Vector3 anchor, string labelPrefix)
        {
            if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(anchor, out float groundY))
            {
                anchor.y = groundY;
            }
            else if (WorldGenerator.instance != null)
            {
                anchor.y = WorldGenerator.instance.GetHeight(anchor.x, anchor.z);
            }

            return new GroundedPlacementSpec
            {
                Origin = new Vec3Data(anchor.x, anchor.y, anchor.z),
                PlacementKind = DeathrunPlacementKind.OpenWorldHere,
                KillFloorY = DeathrunGroundedMath.GroundedSiegeKillFloorY,
                DerbyKillFloorY = DeathrunGroundedMath.GroundedSiegeKillFloorY,
                SeabedY = anchor.y - 4f,
                MinFootprintGroundY = anchor.y,
                MaxFootprintGroundY = anchor.y,
                IsOpenWorldSiege = true,
                SiteSummary = $"{labelPrefix} at ({anchor.x:0}, {anchor.y:0.0}, {anchor.z:0})"
            };
        }

        /// <summary>
        /// Returns true when no player-owned PrivateArea ward (guard_stone) exists within
        /// <paramref name="bufferMeters"/> horizontally of <paramref name="worldPos"/>.
        /// Ignores Deathrun's own CoursePiece / SiegeWard structures.
        /// </summary>
        public static bool IsPositionClearOfPrivateAreaWards(
            Vector3 worldPos,
            float bufferMeters = DeathrunGroundedMath.RealVillagePrivateAreaBufferMeters)
        {
            CollectActiveWardPositions(WardPositionsScratch);
            if (IsNearAnyWard(worldPos.x, worldPos.z, WardPositionsScratch, bufferMeters))
            {
                return false;
            }

            if (PrivateArea.m_allAreas != null)
            {
                float minDistSq = bufferMeters * bufferMeters;
                for (int i = 0; i < PrivateArea.m_allAreas.Count; i++)
                {
                    PrivateArea area = PrivateArea.m_allAreas[i];
                    if (area == null)
                    {
                        continue;
                    }

                    ZNetView nview = area.GetComponent<ZNetView>();
                    if (nview != null && nview.IsValid())
                    {
                        ZDO zdo = nview.GetZDO();
                        if (zdo != null &&
                            (zdo.GetBool(DeathrunZdoKeys.CoursePiece, false) ||
                             zdo.GetBool(DeathrunZdoKeys.SiegeWard, false)))
                        {
                            continue;
                        }
                    }

                    Vector3 areaPos = area.transform.position;
                    float dx = worldPos.x - areaPos.x;
                    float dz = worldPos.z - areaPos.z;
                    if (((dx * dx) + (dz * dz)) < minDistSq)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Locates the highest-scoring unwarded real Valheim village/ruin location relative to
        /// <paramref name="referencePos"/>, returning its location prefab name, horizontal distance
        /// in meters, and world position.
        /// </summary>
        public static bool TryFindRealValheimVillage(
            Vector3 referencePos,
            out string villageName,
            out float distanceMeters,
            out Vector3 villagePos)
        {
            villageName = string.Empty;
            distanceMeters = -1f;
            villagePos = Vector3.zero;

            CollectActiveWardPositions(WardPositionsScratch);
            if (!TryFindRealVanillaVillageSiteInternal(
                    referencePos,
                    WardPositionsScratch,
                    out GroundedPlacementSpec spec,
                    out string foundName))
            {
                return false;
            }

            villageName = foundName;
            villagePos = new Vector3(spec.Origin.X, spec.Origin.Y, spec.Origin.Z);
            float dx = villagePos.x - referencePos.x;
            float dz = villagePos.z - referencePos.z;
            distanceMeters = Mathf.Sqrt((dx * dx) + (dz * dz));
            return true;
        }

        private static bool TryFindRealVanillaVillageSite(
            Vector3? referenceAnchorPos,
            List<Vector2> wards,
            out GroundedPlacementSpec spec)
        {
            return TryFindRealVanillaVillageSiteInternal(referenceAnchorPos, wards, out spec, out _);
        }

        private static bool TryFindRealVanillaVillageSiteInternal(
            Vector3? referenceAnchorPos,
            List<Vector2> wards,
            out GroundedPlacementSpec spec,
            out string bestVillageName)
        {
            spec = null;
            bestVillageName = string.Empty;
            ZoneSystem zs = ZoneSystem.instance;
            if (zs == null)
            {
                return false;
            }

            Vector3 refPos = referenceAnchorPos ?? Vector3.zero;
            float bestScore = -1e9f;
            Vector3 bestPos = Vector3.zero;
            string bestName = string.Empty;
            bool bestPlaced = false;

            foreach (ZoneSystem.LocationInstance loc in zs.GetLocationList())
            {
                if (loc.m_location == null)
                {
                    continue;
                }

                string locName = !string.IsNullOrEmpty(loc.m_location.m_prefabName)
                    ? loc.m_location.m_prefabName
                    : (loc.m_location.m_name ?? string.Empty);

                if (DeathrunGroundedMath.GetRealVillageLocationPriority(locName) <= 0)
                {
                    continue;
                }

                Vector3 pos = loc.m_position;
                float groundY = pos.y;
                if (WorldGenerator.instance != null)
                {
                    groundY = WorldGenerator.instance.GetHeight(pos.x, pos.z);
                }

                bool nearWard = IsNearAnyWard(pos.x, pos.z, wards, DeathrunGroundedMath.RealVillagePrivateAreaBufferMeters);
                float dx = pos.x - refPos.x;
                float dz = pos.z - refPos.z;
                float dist = Mathf.Sqrt((dx * dx) + (dz * dz));

                float score = DeathrunGroundedMath.ScoreRealVillageCandidate(
                    locName,
                    loc.m_placed,
                    groundY,
                    dist,
                    nearWard);

                if (score > bestScore)
                {
                    bestScore = score;
                    bestPos = new Vector3(pos.x, groundY, pos.z);
                    bestName = locName;
                    bestPlaced = loc.m_placed;
                }
            }

            if (bestScore <= 0f)
            {
                return false;
            }

            bestVillageName = bestName;
            spec = new GroundedPlacementSpec
            {
                Origin = new Vec3Data(bestPos.x, bestPos.y, bestPos.z),
                PlacementKind = DeathrunPlacementKind.OpenWorldHere,
                KillFloorY = DeathrunGroundedMath.GroundedSiegeKillFloorY,
                DerbyKillFloorY = DeathrunGroundedMath.GroundedSiegeKillFloorY,
                SeabedY = bestPos.y - 4f,
                MinFootprintGroundY = bestPos.y,
                MaxFootprintGroundY = bestPos.y,
                IsOpenWorldSiege = true,
                SiteSummary = $"Real Valheim Village '{bestName}' ({(bestPlaced ? "placed" : "generated")}) at ({bestPos.x:0}, {bestPos.y:0.0}, {bestPos.z:0})"
            };
            return true;
        }

        private static bool Is3x3ZoneAreaFreeOfLocations(float worldX, float worldZ)
        {
            ZoneSystem zs = ZoneSystem.instance;
            if (zs == null)
            {
                return true;
            }

            Vector2s centerZone = ZoneSystem.GetZone(new Vector3(worldX, 0f, worldZ));
            return DeathrunGroundedMath.Is3x3ZoneGridFreeOfLocations(
                (zx, zz) => zs.ZoneHasLocation(new Vector2s((short)zx, (short)zz)),
                centerZone.x,
                centerZone.y);
        }

        private static bool IsCenterZoneFreeOfLocations(float worldX, float worldZ)
        {
            ZoneSystem zs = ZoneSystem.instance;
            if (zs == null)
            {
                return true;
            }

            Vector2s centerZone = ZoneSystem.GetZone(new Vector3(worldX, 0f, worldZ));
            return !zs.ZoneHasLocation(centerZone);
        }

        private static bool PassesSiegeLocationFilter(float worldX, float worldZ, int locationFilterTier)
        {
            if (locationFilterTier == 0)
            {
                return Is3x3ZoneAreaFreeOfLocations(worldX, worldZ);
            }

            if (locationFilterTier == 1)
            {
                return IsCenterZoneFreeOfLocations(worldX, worldZ);
            }

            return true;
        }

        private static bool TryFindGroundedSiegeSite(
            string courseName,
            List<Vector2> wards,
            out GroundedPlacementSpec spec)
        {
            // 3-tier ZoneHasLocation fallback:
            // Tier 0: 3x3 zone grid free of locations
            // Tier 1: 1x1 center zone free of locations
            // Tier 2: unfiltered fallback
            if (TryFindGroundedSiegeSiteWithTier(courseName, wards, 0, out spec))
            {
                return true;
            }

            if (TryFindGroundedSiegeSiteWithTier(courseName, wards, 1, out spec))
            {
                Jotunn.Logger.LogInfo(
                    $"[ValheimDeathrun.Grounded] Siege site scouting relaxed from 3x3 to 1x1 center-zone location filter for '{courseName}'.");
                return true;
            }

            if (TryFindGroundedSiegeSiteWithTier(courseName, wards, 2, out spec))
            {
                Jotunn.Logger.LogInfo(
                    $"[ValheimDeathrun.Grounded] Siege site scouting used unfiltered location fallback for '{courseName}'.");
                return true;
            }

            spec = null;
            return false;
        }

        private static bool TryFindGroundedSiegeSiteWithTier(
            string courseName,
            List<Vector2> wards,
            int locationFilterTier,
            out GroundedPlacementSpec spec)
        {
            spec = null;
            WorldGenerator wg = WorldGenerator.instance;
            if (wg == null)
            {
                return false;
            }

            Heightmap.Biome preferredPrimary;
            Heightmap.Biome preferredSecondary;
            ResolveTargetSiegeBiomes(courseName, out preferredPrimary, out preferredSecondary);

            float bestScore = -1e9f;
            float bestX = 0f;
            float bestZ = 0f;
            float bestMinY = 0f;
            float bestMaxY = 0f;
            Heightmap.Biome bestBiome = Heightmap.Biome.None;

            // Deterministic SE quadrant coarse-to-fine grid scan (step 120m across [1500..6200] x [-6200..-1500])
            const float step = 120f;
            const float siegeHalfX = 28f;
            const float siegeHalfZ = 36f;

            for (float wx = DeathrunGroundedMath.SeScanMinX; wx <= DeathrunGroundedMath.SeScanMaxX; wx += step)
            {
                for (float wz = DeathrunGroundedMath.SeScanMinZ; wz <= DeathrunGroundedMath.SeScanMaxZ; wz += step)
                {
                    if (IsNearAnyWard(wx, wz, wards) || !PassesSiegeLocationFilter(wx, wz, locationFilterTier))
                    {
                        continue;
                    }

                    Heightmap.Biome biome = wg.GetBiome(wx, wz);
                    if (biome == Heightmap.Biome.Ocean || biome == Heightmap.Biome.Swamp)
                    {
                        continue;
                    }

                    float centerY = wg.GetHeight(wx, wz);
                    if (centerY < 32.5f)
                    {
                        continue;
                    }

                    if (!PassesQuickSiegeFlatnessScreen(wg, wx, wz, centerY, siegeHalfX, siegeHalfZ))
                    {
                        continue;
                    }

                    bool biomeMatch = (biome == preferredPrimary || biome == preferredSecondary);
                    SampleFootprintGroundRange(wg, wx, wz, siegeHalfX, siegeHalfZ, 9f, out float minY, out float maxY);

                    float score = EvaluateGroundedSiegeCandidateScore(
                        wg,
                        wx,
                        wz,
                        biome,
                        preferredPrimary,
                        biomeMatch,
                        minY,
                        maxY,
                        centerY);

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestX = wx;
                        bestZ = wz;
                        bestMinY = minY;
                        bestMaxY = maxY;
                        bestBiome = biome;
                    }
                }
            }

            if (bestScore <= 0f)
            {
                return false;
            }

            // Local refinement around the winning candidate (+/- 72m step 12m)
            float refCenterX = bestX;
            float refCenterZ = bestZ;
            for (float dx = -72f; dx <= 72f; dx += 12f)
            {
                for (float dz = -72f; dz <= 72f; dz += 12f)
                {
                    float cx = refCenterX + dx;
                    float cz = refCenterZ + dz;
                    if (IsNearAnyWard(cx, cz, wards) || !PassesSiegeLocationFilter(cx, cz, locationFilterTier))
                    {
                        continue;
                    }

                    Heightmap.Biome biome = wg.GetBiome(cx, cz);
                    if (biome == Heightmap.Biome.Ocean || biome == Heightmap.Biome.Swamp)
                    {
                        continue;
                    }

                    float centerY = wg.GetHeight(cx, cz);
                    if (centerY < 32.5f)
                    {
                        continue;
                    }

                    if (!PassesQuickSiegeFlatnessScreen(wg, cx, cz, centerY, siegeHalfX, siegeHalfZ))
                    {
                        continue;
                    }

                    bool biomeMatch = (biome == preferredPrimary || biome == preferredSecondary);
                    SampleFootprintGroundRange(wg, cx, cz, siegeHalfX, siegeHalfZ, 7f, out float minY, out float maxY);
                    float score = EvaluateGroundedSiegeCandidateScore(
                        wg,
                        cx,
                        cz,
                        biome,
                        preferredPrimary,
                        biomeMatch,
                        minY,
                        maxY,
                        centerY);

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestX = cx;
                        bestZ = cz;
                        bestMinY = minY;
                        bestMaxY = maxY;
                        bestBiome = biome;
                    }
                }
            }

            if ((bestMaxY - bestMinY) > DeathrunGroundedMath.MaxGroundedSiegeReliefMeters)
            {
                return false;
            }

            float originY = DeathrunGroundedMath.ComputeGroundedSiegeOriginY(bestMaxY);
            string filterSuffix = locationFilterTier == 0
                ? string.Empty
                : (locationFilterTier == 1 ? " [1x1-clear]" : " [unfiltered-fallback]");
            spec = new GroundedPlacementSpec
            {
                Origin = new Vec3Data(bestX, originY, bestZ),
                PlacementKind = DeathrunPlacementKind.GroundedLand,
                KillFloorY = DeathrunGroundedMath.GroundedSiegeKillFloorY,
                DerbyKillFloorY = DeathrunGroundedMath.GroundedSiegeKillFloorY,
                SeabedY = DeathrunGroundedMath.ComputeSiegeSkirtBottomY(bestMinY),
                MinFootprintGroundY = bestMinY,
                MaxFootprintGroundY = bestMaxY,
                IsOpenWorldSiege = false,
                SiteSummary = $"Grounded {bestBiome} Siege clearing at ({bestX:0}, {originY:0.0}, {bestZ:0}), relief={bestMaxY - bestMinY:0.0}m{filterSuffix}"
            };
            return true;
        }

        internal static bool IsForbiddenCoastalBiome(Heightmap.Biome biome)
        {
            return biome == Heightmap.Biome.Swamp ||
                   biome == Heightmap.Biome.Mistlands ||
                   DeathrunGroundedMath.IsForbiddenCoastalBiomeName(biome.ToString());
        }

        private static bool HasForbiddenCoastalBiomeInNeighborhood(WorldGenerator wg, float cx, float cz)
        {
            if (wg == null)
            {
                return false;
            }

            if (IsForbiddenCoastalBiome(wg.GetBiome(cx, cz)))
            {
                return true;
            }

            // Strictly check +/-40m and +/-80m neighborhood sample points so Swamp dead trees
            // and Mistlands fog banks NEVER appear inside or behind the coastal arena horizon.
            return HasForbiddenCoastalBiomeOnRing(wg, cx, cz, 40f) ||
                   HasForbiddenCoastalBiomeOnRing(wg, cx, cz, 80f);
        }

        private static bool HasForbiddenCoastalBiomeOnRing(WorldGenerator wg, float cx, float cz, float radius)
        {
            for (int a = 0; a < 8; a++)
            {
                float rad = (a * 45f) * Mathf.Deg2Rad;
                float sx = cx + (Mathf.Cos(rad) * radius);
                float sz = cz + (Mathf.Sin(rad) * radius);
                if (IsForbiddenCoastalBiome(wg.GetBiome(sx, sz)))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasWarmLandWithinGlacierHorizon(
            WorldGenerator wg,
            float cx,
            float cz,
            out float maxWaterY115)
        {
            maxWaterY115 = wg != null ? wg.GetHeight(cx, cz) : 0f;
            if (wg == null)
            {
                return false;
            }

            // Strictly enforce >= 110m clearance (45m / 80m / 115m rings) from warm/green land
            // (Meadows, Plains, BlackForest, AshLands) with terrain >= 25m so ZERO green trees or
            // hills ever peek over the Glacier Spleef horizon.
            const float warmLandMinHeightY = 25.0f;
            return HasWarmLandOnGlacierRing(wg, cx, cz, 45f, warmLandMinHeightY, ref maxWaterY115) ||
                   HasWarmLandOnGlacierRing(wg, cx, cz, 80f, warmLandMinHeightY, ref maxWaterY115) ||
                   HasWarmLandOnGlacierRing(wg, cx, cz, 115f, warmLandMinHeightY, ref maxWaterY115);
        }

        private static bool HasWarmLandOnGlacierRing(
            WorldGenerator wg,
            float cx,
            float cz,
            float radius,
            float warmLandMinHeightY,
            ref float maxWaterY)
        {
            for (int a = 0; a < 8; a++)
            {
                float rad = (a * 45f) * Mathf.Deg2Rad;
                float sx = cx + (Mathf.Cos(rad) * radius);
                float sz = cz + (Mathf.Sin(rad) * radius);
                Heightmap.Biome b = wg.GetBiome(sx, sz);
                float h = wg.GetHeight(sx, sz);

                if (h > maxWaterY)
                {
                    maxWaterY = h;
                }

                if (IsForbiddenCoastalBiome(b))
                {
                    return true;
                }

                bool isArcticOrOcean = b == Heightmap.Biome.Ocean ||
                                       b == Heightmap.Biome.DeepNorth ||
                                       b == Heightmap.Biome.Mountain;
                if (!isArcticOrOcean && h >= warmLandMinHeightY)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryFindCoastalFjordSite(
            bool isDerbyColiseum,
            bool isGlacierSpleef,
            string courseName,
            List<Vector2> wards,
            out GroundedPlacementSpec spec)
        {
            spec = null;
            WorldGenerator wg = WorldGenerator.instance;
            if (wg == null)
            {
                return false;
            }

            float footHalfX = isDerbyColiseum ? 28f : 16f;
            float footHalfZ = isDerbyColiseum ? 28f : 50f;
            float footStep = isDerbyColiseum ? 14f : 16f;
            bool preferBlackForestCoast = !isDerbyColiseum &&
                                          (string.IsNullOrWhiteSpace(courseName) ||
                                           string.Equals(courseName.Trim(), "BifrostRun", StringComparison.OrdinalIgnoreCase));

            float bestScore = -1e9f;
            float bestX = 0f;
            float bestZ = 0f;
            float bestSeabedY = DeathrunGroundedMath.ViaductSeabedAnchorY;
            Heightmap.Biome bestBiome = Heightmap.Biome.Ocean;

            const float step = 200f;
            for (float wx = DeathrunGroundedMath.SeScanMinX; wx <= DeathrunGroundedMath.SeScanMaxX; wx += step)
            {
                for (float wz = DeathrunGroundedMath.SeScanMinZ; wz <= DeathrunGroundedMath.SeScanMaxZ; wz += step)
                {
                    if (IsNearAnyWard(wx, wz, wards) || !Is3x3ZoneAreaFreeOfLocations(wx, wz))
                    {
                        continue;
                    }

                    // Strictly reject Swamp & Mistlands at center and +/-40m / +/-80m neighborhood
                    if (HasForbiddenCoastalBiomeInNeighborhood(wg, wx, wz))
                    {
                        continue;
                    }

                    float centerH = wg.GetHeight(wx, wz);
                    if (centerH >= DeathrunGroundedMath.CoastalWaterMaxHeightY)
                    {
                        continue;
                    }

                    SampleFootprintGroundRange(wg, wx, wz, footHalfX, footHalfZ, footStep, out float minWaterY, out float maxWaterY);
                    if (maxWaterY >= DeathrunGroundedMath.CoastalWaterMaxHeightY)
                    {
                        continue;
                    }

                    // For Gauntlet viaducts, also check that the coastal Finale bastion site (+42m X) is over water
                    if (!isDerbyColiseum && wg.GetHeight(wx + 42f, wz) >= DeathrunGroundedMath.CoastalWaterMaxHeightY)
                    {
                        continue;
                    }

                    float maxHorizonWaterY115 = maxWaterY;
                    if (isGlacierSpleef && HasWarmLandWithinGlacierHorizon(wg, wx, wz, out maxHorizonWaterY115))
                    {
                        // Reject any site with Meadows/Plains/BlackForest/AshLands within 115m
                        continue;
                    }

                    EvaluateCoastalRing(
                        wg,
                        wx,
                        wz,
                        isGlacierSpleef,
                        out int scenicCount,
                        out int totalSamples,
                        out float avgShoreY,
                        out float ringBiomeBonus,
                        out bool hasForbiddenShore,
                        out int blackForestShoreCount,
                        out int plainsShoreCount,
                        out int warmLandShoreCount,
                        out int arcticShoreCount);
                    if (hasForbiddenShore)
                    {
                        continue;
                    }

                    float baseScore;
                    if (isGlacierSpleef)
                    {
                        // Strongly prefer pure open deep arctic Ocean / DeepNorth with WorldGenerator.GetHeight < 25m
                        // across +/-115m and ZERO warm green Meadows/Plains shores on the horizon.
                        if (maxHorizonWaterY115 < 25.0f && warmLandShoreCount == 0)
                        {
                            baseScore = 1750f +
                                        (Mathf.Min(14f, 25.0f - maxHorizonWaterY115) * 18f) +
                                        (arcticShoreCount * 45f);
                        }
                        else if (arcticShoreCount > 0 && warmLandShoreCount == 0)
                        {
                            baseScore = 1420f + (arcticShoreCount * 40f);
                        }
                        else if (scenicCount == 0)
                        {
                            baseScore = 1280f + (Mathf.Min(12f, DeathrunGroundedMath.CoastalWaterMaxHeightY - maxWaterY) * 15f);
                        }
                        else
                        {
                            baseScore = 520f - (warmLandShoreCount * 110f);
                        }
                    }
                    else
                    {
                        baseScore = DeathrunGroundedMath.ScoreCoastalFjordCandidate(
                            maxWaterY,
                            scenicCount,
                            totalSamples,
                            avgShoreY);

                        if (baseScore > 0f && preferBlackForestCoast)
                        {
                            // Strongly prefer dramatic Black Forest pine-and-cliff rocky coastlines for BifrostRun
                            // instead of smooth bald Plains sand or featureless Meadows beaches.
                            if (blackForestShoreCount > 0)
                            {
                                baseScore += (Mathf.Min(blackForestShoreCount, 12) * 85f);
                                if (blackForestShoreCount >= 3)
                                {
                                    baseScore += 520f;
                                }

                                if (avgShoreY >= 38.0f)
                                {
                                    baseScore += Mathf.Min(160f, (avgShoreY - 36.0f) * 12f);
                                }
                            }
                            else
                            {
                                baseScore -= 420f;
                            }

                            if (plainsShoreCount > 0)
                            {
                                baseScore -= (plainsShoreCount * 140f);
                            }
                        }
                    }

                    if (baseScore <= 0f)
                    {
                        continue;
                    }

                    Heightmap.Biome centerBiome = wg.GetBiome(wx, wz);
                    float centerBiomeBonus = DeathrunGroundedMath.ScoreCoastalBiomePreference(
                        centerBiome.ToString(),
                        isGlacierSpleef);
                    float score = baseScore + centerBiomeBonus + ringBiomeBonus;

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestX = wx;
                        bestZ = wz;
                        bestSeabedY = Mathf.Clamp(minWaterY - 1.0f, 16f, DeathrunGroundedMath.ViaductSeabedAnchorY);
                        bestBiome = centerBiome;
                    }
                }
            }

            if (bestScore <= 0f)
            {
                return false;
            }

            float originY;
            if (isDerbyColiseum)
            {
                originY = isGlacierSpleef
                    ? DeathrunGroundedMath.SpleefWaterLevelOriginY
                    : DeathrunGroundedMath.DerbyColiseumOriginY;
            }
            else
            {
                originY = DeathrunGroundedMath.ViaductDeckAltitudeY;
            }

            DeathrunPlacementKind kind = isDerbyColiseum
                ? DeathrunPlacementKind.CoastalBayColiseum
                : DeathrunPlacementKind.CoastalFjordViaduct;

            DeathrunGameMode resolvedMode = isDerbyColiseum
                ? (isGlacierSpleef ? DeathrunGameMode.RunicSpleef : DeathrunGameMode.KnockbackDerby)
                : DeathrunGameMode.LokisGauntlet;

            DeathrunGroundedMath.ResolveDynamicKillFloors(
                resolvedMode,
                originY,
                kind,
                out float killY,
                out float derbyKillY);

            string summary;
            if (isDerbyColiseum && isGlacierSpleef)
            {
                summary = $"Water-Level Glacier Spleef Fjord ({bestBiome}) at ({bestX:0}, topTierY={DeathrunGroundedMath.SpleefTopTierWaterLevelY:0.00}, {bestZ:0}) over Y=30m arctic sea";
            }
            else if (isDerbyColiseum)
            {
                summary = $"Coastal Sea-Coliseum Bay ({bestBiome}) at ({bestX:0}, {originY:0.0}, {bestZ:0}) over Y=30m ocean";
            }
            else
            {
                summary = $"Coastal Fjord Viaduct ({bestBiome}) at ({bestX:0}, {originY:0.0}, {bestZ:0}) over Y=30m ocean";
            }

            spec = new GroundedPlacementSpec
            {
                Origin = new Vec3Data(bestX, originY, bestZ),
                PlacementKind = kind,
                KillFloorY = killY,
                DerbyKillFloorY = derbyKillY,
                SeabedY = bestSeabedY,
                MinFootprintGroundY = bestSeabedY,
                MaxFootprintGroundY = DeathrunGroundedMath.OceanWaterLevelY,
                IsOpenWorldSiege = false,
                SiteSummary = summary
            };
            return true;
        }

        private static void EvaluateCoastalRing(
            WorldGenerator wg,
            float cx,
            float cz,
            bool isGlacierSpleef,
            out int scenicCount,
            out int totalSamples,
            out float avgShoreY,
            out float ringBiomeBonus,
            out bool hasForbiddenShore,
            out int blackForestShoreCount,
            out int plainsShoreCount,
            out int warmLandShoreCount,
            out int arcticShoreCount)
        {
            scenicCount = 0;
            totalSamples = 0;
            blackForestShoreCount = 0;
            plainsShoreCount = 0;
            warmLandShoreCount = 0;
            arcticShoreCount = 0;
            float shoreSum = 0f;
            float biomeScoreSum = 0f;
            int biomeSampleCount = 0;
            hasForbiddenShore = false;

            float[] radii = { 80f, 140f, 195f };
            for (int rIdx = 0; rIdx < radii.Length; rIdx++)
            {
                float radius = radii[rIdx];
                for (int a = 0; a < 8; a++)
                {
                    float rad = (a * 45f) * Mathf.Deg2Rad;
                    float sx = cx + (Mathf.Cos(rad) * radius);
                    float sz = cz + (Mathf.Sin(rad) * radius);
                    Heightmap.Biome b = wg.GetBiome(sx, sz);

                    // Strictly reject any Swamp or Mistlands along the scenic coastal backdrop
                    if (IsForbiddenCoastalBiome(b))
                    {
                        hasForbiddenShore = true;
                        ringBiomeBonus = -10000f;
                        avgShoreY = 0f;
                        return;
                    }

                    biomeScoreSum += DeathrunGroundedMath.ScoreCoastalBiomePreference(b.ToString(), isGlacierSpleef);
                    biomeSampleCount++;

                    float h = wg.GetHeight(sx, sz);
                    totalSamples++;
                    if (h >= 28.0f &&
                        (b == Heightmap.Biome.Meadows ||
                         b == Heightmap.Biome.Plains ||
                         b == Heightmap.Biome.BlackForest ||
                         b == Heightmap.Biome.AshLands))
                    {
                        warmLandShoreCount++;
                    }

                    if (h >= DeathrunGroundedMath.CoastalShoreMinHeightY)
                    {
                        scenicCount++;
                        shoreSum += h;

                        if (b == Heightmap.Biome.BlackForest)
                        {
                            blackForestShoreCount++;
                        }
                        else if (b == Heightmap.Biome.Plains)
                        {
                            plainsShoreCount++;
                        }
                        else if (b == Heightmap.Biome.DeepNorth || b == Heightmap.Biome.Mountain)
                        {
                            arcticShoreCount++;
                        }
                    }
                }
            }

            avgShoreY = scenicCount > 0 ? (shoreSum / scenicCount) : 0f;
            ringBiomeBonus = biomeSampleCount > 0 ? (biomeScoreSum / biomeSampleCount) : 0f;
        }

        private static bool PassesQuickSiegeFlatnessScreen(
            WorldGenerator wg,
            float cx,
            float cz,
            float centerY,
            float halfX,
            float halfZ)
        {
            float minY = centerY;
            float maxY = centerY;

            float hWest = wg.GetHeight(cx - halfX, cz);
            if (hWest < minY) minY = hWest;
            if (hWest > maxY) maxY = hWest;

            float hEast = wg.GetHeight(cx + halfX, cz);
            if (hEast < minY) minY = hEast;
            if (hEast > maxY) maxY = hEast;

            float hSouth = wg.GetHeight(cx, cz - halfZ);
            if (hSouth < minY) minY = hSouth;
            if (hSouth > maxY) maxY = hSouth;

            float hNorth = wg.GetHeight(cx, cz + halfZ);
            if (hNorth < minY) minY = hNorth;
            if (hNorth > maxY) maxY = hNorth;

            return minY >= 32.0f && (maxY - minY) <= DeathrunGroundedMath.MaxGroundedSiegeReliefMeters;
        }

        private static float EvaluateGroundedSiegeCandidateScore(
            WorldGenerator wg,
            float cx,
            float cz,
            Heightmap.Biome biome,
            Heightmap.Biome preferredPrimary,
            bool biomeMatch,
            float minY,
            float maxY,
            float centerY)
        {
            float score = DeathrunGroundedMath.ScoreGroundedSiegeCandidate(biomeMatch, minY, maxY, centerY);
            if (score <= 0f)
            {
                return score;
            }

            if (biome == preferredPrimary)
            {
                score += 90f;
            }

            // Reject or heavily penalize sites perched right on the edge of a steep cliffside.
            const float outerRadius = 44f;
            float maxOuterDelta = 0f;
            for (int i = 0; i < 8; i++)
            {
                float rad = (i * 45f) * Mathf.Deg2Rad;
                float h = wg.GetHeight(cx + (Mathf.Cos(rad) * outerRadius), cz + (Mathf.Sin(rad) * outerRadius));
                float delta = Mathf.Abs(h - centerY);
                if (delta > maxOuterDelta)
                {
                    maxOuterDelta = delta;
                }
            }

            if (maxOuterDelta > 22f)
            {
                return -4000f - (maxOuterDelta * 50f);
            }

            if (maxOuterDelta > 12f)
            {
                score = Mathf.Max(1f, score - ((maxOuterDelta - 12f) * 35f));
            }

            return score;
        }

        private static void SampleFootprintGroundRange(
            WorldGenerator wg,
            float cx,
            float cz,
            float halfX,
            float halfZ,
            float step,
            out float minY,
            out float maxY)
        {
            minY = float.MaxValue;
            maxY = float.MinValue;
            float safeStep = Mathf.Max(1f, step);
            int stepsX = Mathf.Max(2, Mathf.CeilToInt((halfX * 2f) / safeStep));
            int stepsZ = Mathf.Max(2, Mathf.CeilToInt((halfZ * 2f) / safeStep));

            for (int ix = 0; ix <= stepsX; ix++)
            {
                float dx = Mathf.Lerp(-halfX, halfX, ix / (float)stepsX);
                for (int iz = 0; iz <= stepsZ; iz++)
                {
                    float dz = Mathf.Lerp(-halfZ, halfZ, iz / (float)stepsZ);
                    float h = wg.GetHeight(cx + dx, cz + dz);
                    if (h < minY) minY = h;
                    if (h > maxY) maxY = h;
                }
            }

            if (minY > maxY)
            {
                float c = wg.GetHeight(cx, cz);
                minY = c;
                maxY = c;
            }
        }

        private static void ResolveTargetSiegeBiomes(
            string courseName,
            out Heightmap.Biome primary,
            out Heightmap.Biome secondary)
        {
            if (!string.IsNullOrWhiteSpace(courseName))
            {
                if (courseName.IndexOf("Ashlands", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    primary = Heightmap.Biome.Plains;
                    secondary = Heightmap.Biome.AshLands;
                    return;
                }

                if (courseName.IndexOf("Mistlands", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    primary = Heightmap.Biome.Mistlands;
                    secondary = Heightmap.Biome.BlackForest;
                    return;
                }

                if (courseName.IndexOf("DeepNorth", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    courseName.IndexOf("Frosthold", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    primary = Heightmap.Biome.Mountain;
                    secondary = Heightmap.Biome.BlackForest;
                    return;
                }
            }

            // MeadhallHoldout default: scenic Meadows clearing
            primary = Heightmap.Biome.Meadows;
            secondary = Heightmap.Biome.BlackForest;
        }

        private static void CollectActiveWardPositions(List<Vector2> outWards)
        {
            outWards.Clear();
            if (ZDOMan.instance == null || ZDOMan.instance.m_objectsByID == null)
            {
                return;
            }

            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (zdo == null || !zdo.IsValid())
                {
                    continue;
                }

                if (zdo.GetPrefab() == GuardStonePrefabHash &&
                    !zdo.GetBool(DeathrunZdoKeys.CoursePiece, false) &&
                    !zdo.GetBool(DeathrunZdoKeys.SiegeWard, false))
                {
                    Vector3 pos = zdo.GetPosition();
                    outWards.Add(new Vector2(pos.x, pos.z));
                }
            }
        }

        private static bool IsNearAnyWard(
            float x,
            float z,
            List<Vector2> wards,
            float bufferMeters = DeathrunGroundedMath.PrivateAreaBufferMeters)
        {
            if (wards == null || wards.Count == 0)
            {
                return false;
            }

            float minDistSq = bufferMeters * bufferMeters;
            for (int i = 0; i < wards.Count; i++)
            {
                float dx = x - wards[i].x;
                float dz = z - wards[i].y;
                if (((dx * dx) + (dz * dz)) < minDistSq)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryHideIfInFootprint(GameObject go, Vector3 origin, float halfX, float halfZ)
        {
            if (go == null)
            {
                return false;
            }

            // Fast-path raw XZ squared distance check BEFORE touching activeInHierarchy or GetComponentInParent
            Vector3 pos = go.transform.position;
            float dx = pos.x - origin.x;
            float dz = pos.z - origin.z;
            float clearingRadiusSq = (halfX * halfX) + (halfZ * halfZ);
            if (((dx * dx) + (dz * dz)) > clearingRadiusSq)
            {
                return false;
            }

            if (Mathf.Abs(dx) > halfX ||
                Mathf.Abs(dz) > halfZ ||
                Mathf.Abs(pos.y - origin.y) > 24f)
            {
                return false;
            }

            if (!go.activeInHierarchy || !go.activeSelf)
            {
                return false;
            }

            int instanceId = go.GetInstanceID();
            if (HiddenFoliageInstanceIds.Contains(instanceId))
            {
                return false;
            }

            ZNetView nview = go.GetComponentInParent<ZNetView>();
            if (nview != null && nview.IsValid())
            {
                ZDO zdo = nview.GetZDO();
                if (zdo != null && zdo.GetBool(DeathrunZdoKeys.CoursePiece, false))
                {
                    return false;
                }
            }

            go.SetActive(false);
            HiddenFoliageObjects.Add(go);
            HiddenFoliageInstanceIds.Add(instanceId);
            return true;
        }
    }
}
