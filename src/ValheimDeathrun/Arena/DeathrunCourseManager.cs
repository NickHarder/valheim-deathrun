using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Arena
{
    /// <summary>
    /// Server-authoritative embedded course loader, sky-arena spawner, Derby grid spawner,
    /// Finale duel arena spawner, environment controller, and ownership-claiming ZDO sweeper
    /// for ValheimDeathrun v1.0.0 in the SE sky quadrant (4096, 5600, -4096).
    /// </summary>
    public static class DeathrunCourseManager
    {
        private const string EmbeddedResourcePrefix = "ValheimDeathrun.Arena.DefaultCourses.";
        private static readonly int PlayerPrefabHash = "Player".GetStableHashCode();

        public static readonly string[] BuiltInCourseNames =
        {
            "BifrostRun",
            "AshlandsForgeRun",
            "DeepNorthGlacierRun",
            "MeadhallHoldout",
            "GlacierDerbyGrid"
        };

        public static readonly string[] GauntletCourseNames =
        {
            "BifrostRun",
            "AshlandsForgeRun",
            "DeepNorthGlacierRun"
        };

        public static Vector3 CourseOrigin => new Vector3(
            DeathrunConfig.CourseCenterX != null ? DeathrunConfig.CourseCenterX.Value : DeathrunConstants.CourseCenterX,
            DeathrunConfig.CourseAltitudeY != null ? DeathrunConfig.CourseAltitudeY.Value : DeathrunConstants.CourseAltitudeY,
            DeathrunConfig.CourseCenterZ != null ? DeathrunConfig.CourseCenterZ.Value : DeathrunConstants.CourseCenterZ);

        public static CourseSidecarData ActiveCourse { get; private set; }
        public static int ActiveCourseInstanceId { get; private set; }

        public static Action<Player> OnRunnerReachedValhallaPortal;
        public static Action<Player> OnSurvivorReachedExtractionPortal;
        public static Action<Player> OnSurvivorUsedArsenalCrate;
        public static Action<Player, DerbyPowerupType, int, int, int> OnDerbyPowerupCollected;

        private static readonly List<ZDOID> ActiveCourseZdoIds = new List<ZDOID>(256);
        private static readonly List<GameObject> ActiveLocalObjects = new List<GameObject>(128);
        private static readonly List<GrapplingPoint> ActiveGrapplePoints = new List<GrapplingPoint>(16);
        private static readonly Dictionary<int, ZDOID> DerbyTileZdos = new Dictionary<int, ZDOID>(384);
        private static readonly Dictionary<int, GameObject> DerbyTileObjects = new Dictionary<int, GameObject>(384);
        private static readonly Dictionary<int, GameObject> DerbyPowerupObjects = new Dictionary<int, GameObject>(64);

        private static int _nextCourseInstanceId = 1;
        private static bool _hasForcedEnvironment;

        public static IReadOnlyList<GrapplingPoint> ActiveGrapples => ActiveGrapplePoints;

        public static Vector3 ToWorld(Vec3Data localOffset)
        {
            Vector3 origin = CourseOrigin;
            return new Vector3(
                origin.x + localOffset.X,
                origin.y + localOffset.Y,
                origin.z + localOffset.Z);
        }

        public static bool LoadEmbeddedCourse(
            string courseName,
            out ParsedBlueprint blueprint,
            out CourseSidecarData sidecar)
        {
            blueprint = null;
            sidecar = null;

            string resolved = ResolveCourseName(courseName);
            string bpText = ReadEmbeddedResourceText(resolved + ".blueprint");
            string jsonText = ReadEmbeddedResourceText(resolved + ".traps.json");

            if (string.IsNullOrWhiteSpace(bpText) || string.IsNullOrWhiteSpace(jsonText))
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.Course] Embedded course resources not found for '{resolved}'.");
                return false;
            }

            blueprint = CourseValidationEngine.ParseBlueprint(bpText, resolved);
            sidecar = CourseValidationEngine.ParseSidecarJson(jsonText);

            if (!CourseValidationEngine.ValidateCourse(blueprint, sidecar, out List<string> errors))
            {
                Jotunn.Logger.LogError(
                    $"[ValheimDeathrun.Course] Course '{resolved}' failed validation: {string.Join("; ", errors)}");
                return false;
            }

            return true;
        }

        public static bool LoadAndSpawnCourseServer(string courseName, out CourseSidecarData loadedSidecar)
        {
            loadedSidecar = null;
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return false;
            }

            if (!LoadEmbeddedCourse(courseName, out ParsedBlueprint blueprint, out CourseSidecarData sidecar))
            {
                return false;
            }

            CleanupAllCourseZdosServer();

            ActiveCourseInstanceId = _nextCourseInstanceId++;
            ActiveCourse = sidecar;
            loadedSidecar = sidecar;

            Vector3 origin = CourseOrigin;
            int spawnedCount = 0;

            for (int i = 0; i < blueprint.Pieces.Count; i++)
            {
                BlueprintPieceRow row = blueprint.Pieces[i];
                Vector3 pos = new Vector3(origin.x + row.PosX, origin.y + row.PosY, origin.z + row.PosZ);
                Quaternion rot = NormalizeQuaternion(row.RotX, row.RotY, row.RotZ, row.RotW);

                GameObject pieceObj = SpawnCoursePieceServer(row.PrefabName, pos, rot, ActiveCourseInstanceId, out ZDOID zdoId);
                if (pieceObj != null)
                {
                    spawnedCount++;
                    if (!zdoId.IsNone())
                    {
                        ActiveCourseZdoIds.Add(zdoId);
                    }
                }
            }

            // Spawn mode-specific interactables, grapple anchors, checkpoints, and trap stations.
            SpawnGrappleAnchors(sidecar, origin);
            SpawnCheckpointMarkers(sidecar, origin);

            if (sidecar.Mode == DeathrunGameMode.LokisGauntlet)
            {
                SpawnValhallaFinalePortal(ToWorld(sidecar.PortalOffset));
                TrapController.InitializeTrapsServer(sidecar, origin);
                ApplyCourseBiomeEnvironment(sidecar.CourseName);
            }
            else if (sidecar.Mode == DeathrunGameMode.DraugrSiege)
            {
                SpawnValkyrieExtractionPortal(ToWorld(sidecar.ExtractionOffset));
                SpawnArsenalResupplyCrate(ToWorld(new Vec3Data(0f, 1.0f, 2.0f)));
                SetArenaEnvironment("Clear");
            }
            else if (sidecar.Mode == DeathrunGameMode.KnockbackDerby)
            {
                SetArenaEnvironment("Ashlands_ashrain");
            }

            Jotunn.Logger.LogInfo(
                $"[ValheimDeathrun.Course] Spawned course '{sidecar.CourseName}' (Mode={sidecar.Mode}, Instance={ActiveCourseInstanceId}, Pieces={spawnedCount}).");
            return true;
        }

        public static void SpawnFinaleArenaServer(
            DeathrunFinaleMode mode,
            out Vector3 runnerPos,
            out Vector3 lokiPos)
        {
            Vector3 origin = CourseOrigin;
            Vector3 finaleCenter = origin + new Vector3(0f, 22f, 0f);
            runnerPos = finaleCenter + new Vector3(0f, 1.5f, -10f);
            lokiPos = finaleCenter + new Vector3(0f, 1.5f, 10f);

            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            int instanceId = ActiveCourseInstanceId > 0 ? ActiveCourseInstanceId : _nextCourseInstanceId++;

            switch (mode)
            {
                case DeathrunFinaleMode.CrowbarShoveBridge:
                {
                    // Narrow 3m-wide sky shove bridge spanning 24m
                    for (int z = -12; z <= 12; z += 2)
                    {
                        SpawnCoursePieceServer(
                            "blackmarble_floor",
                            finaleCenter + new Vector3(0f, 0f, z),
                            Quaternion.identity,
                            instanceId,
                            out ZDOID zdoId);
                        if (!zdoId.IsNone())
                        {
                            ActiveCourseZdoIds.Add(zdoId);
                        }
                    }

                    runnerPos = finaleCenter + new Vector3(0f, 1.4f, -10f);
                    lokiPos = finaleCenter + new Vector3(0f, 1.4f, 10f);
                    break;
                }

                case DeathrunFinaleMode.CatapultBasketDuel:
                {
                    // Twin elevated catapult platforms + opposing Valheim 1.0 Catapult rigs tagged dr_catapult_duel
                    SpawnFinalePad(finaleCenter + new Vector3(0f, 0f, -14f), 2, "grausten_floor_2x2", instanceId);
                    SpawnFinalePad(finaleCenter + new Vector3(0f, 0f, 14f), 2, "grausten_floor_2x2", instanceId);

                    SpawnDuelCatapult(
                        finaleCenter + new Vector3(0f, 0.8f, -13f),
                        Quaternion.identity,
                        instanceId);
                    SpawnDuelCatapult(
                        finaleCenter + new Vector3(0f, 0.8f, 13f),
                        Quaternion.Euler(0f, 180f, 0f),
                        instanceId);

                    runnerPos = finaleCenter + new Vector3(0f, 1.6f, -16f);
                    lokiPos = finaleCenter + new Vector3(0f, 1.6f, 16f);
                    break;
                }

                case DeathrunFinaleMode.InstagibArbalest:
                {
                    // Arena floor with staggered low-cover stone pillars
                    SpawnFinalePad(finaleCenter, 6, "stone_floor", instanceId);

                    Vector3[] pillarOffsets =
                    {
                        new Vector3(-5f, 1.5f, -5f),
                        new Vector3(5f, 1.5f, -5f),
                        new Vector3(-5f, 1.5f, 5f),
                        new Vector3(5f, 1.5f, 5f),
                        new Vector3(0f, 1.5f, 0f)
                    };

                    for (int i = 0; i < pillarOffsets.Length; i++)
                    {
                        SpawnCoursePieceServer(
                            "stone_pillar",
                            finaleCenter + pillarOffsets[i],
                            Quaternion.identity,
                            instanceId,
                            out ZDOID zdoId);
                        if (!zdoId.IsNone())
                        {
                            ActiveCourseZdoIds.Add(zdoId);
                        }
                    }

                    runnerPos = finaleCenter + new Vector3(0f, 1.5f, -10f);
                    lokiPos = finaleCenter + new Vector3(0f, 1.5f, 10f);
                    break;
                }

                case DeathrunFinaleMode.VikingKnifePit:
                default:
                {
                    // Compact octagon timber & marble melee pit
                    SpawnFinalePad(finaleCenter, 4, "wood_floor", instanceId);

                    for (int i = 0; i < 8; i++)
                    {
                        float angleDeg = i * 45f;
                        float rad = angleDeg * Mathf.Deg2Rad;
                        Vector3 wallPos = finaleCenter + new Vector3(Mathf.Sin(rad) * 8.5f, 1.5f, Mathf.Cos(rad) * 8.5f);
                        Quaternion wallRot = Quaternion.Euler(0f, angleDeg, 0f);
                        SpawnCoursePieceServer(
                            "stone_wall_4x2",
                            wallPos,
                            wallRot,
                            instanceId,
                            out ZDOID zdoId);
                        if (!zdoId.IsNone())
                        {
                            ActiveCourseZdoIds.Add(zdoId);
                        }
                    }

                    runnerPos = finaleCenter + new Vector3(0f, 1.5f, -5.5f);
                    lokiPos = finaleCenter + new Vector3(0f, 1.5f, 5.5f);
                    break;
                }
            }
        }

        public static void SpawnDerbyGridServer(DerbyGridSimulation sim)
        {
            if (sim == null || ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            ClearDerbyTracking();
            int instanceId = ActiveCourseInstanceId > 0 ? ActiveCourseInstanceId : _nextCourseInstanceId++;

            IReadOnlyList<DerbyGridCell> cells = sim.AllCells;
            for (int i = 0; i < cells.Count; i++)
            {
                DerbyGridCell cell = cells[i];
                if (cell == null || cell.IsDestroyed)
                {
                    continue;
                }

                string prefabName = cell.IsAshstone ? "grausten_floor_2x2" : "stone_floor";
                Vector3 pos = new Vector3(cell.WorldX, cell.WorldY, cell.WorldZ);
                GameObject tileObj = SpawnCoursePieceServer(prefabName, pos, Quaternion.identity, instanceId, out ZDOID zdoId);
                if (tileObj == null)
                {
                    continue;
                }

                tileObj.transform.localScale = new Vector3(1.45f, 1.0f, 1.45f);

                WearNTear wnt = tileObj.GetComponent<WearNTear>();
                if (wnt != null)
                {
                    wnt.m_noSupportWear = true;
                    wnt.m_noRoofWear = true;
                    wnt.m_materialType = cell.IsAshstone
                        ? WearNTear.MaterialType.Ashstone
                        : WearNTear.MaterialType.Ice;
                    wnt.m_health = cell.IsAshstone ? 120f : 60f;
                }

                ZNetView nview = tileObj.GetComponent<ZNetView>();
                ZDO zdo = nview != null ? nview.GetZDO() : null;
                if (zdo != null && zdo.IsValid())
                {
                    zdo.Set(DeathrunZdoKeys.CoursePiece, true);
                    zdo.Set(DeathrunZdoKeys.CourseInstanceId, instanceId);
                    zdo.Set(DeathrunZdoKeys.DerbyTile, PackDerbyTileKey(cell.Tier, cell.Row, cell.Col));
                    zdo.Set(DeathrunZdoKeys.DerbyTileHp, cell.Hp);
                }

                int key = PackDerbyTileKey(cell.Tier, cell.Row, cell.Col);
                if (!zdoId.IsNone())
                {
                    ActiveCourseZdoIds.Add(zdoId);
                    DerbyTileZdos[key] = zdoId;
                }

                DerbyTileObjects[key] = tileObj;
            }
        }

        public static void DestroyDerbyTileVisualServer(int tier, int row, int col)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            int key = PackDerbyTileKey(tier, row, col);

            if (DerbyTileZdos.TryGetValue(key, out ZDOID zdoId))
            {
                DerbyTileZdos.Remove(key);
                DestroyZdoByIdServer(zdoId);
            }

            if (DerbyTileObjects.TryGetValue(key, out GameObject obj))
            {
                DerbyTileObjects.Remove(key);
                if (obj != null)
                {
                    UnityEngine.Object.Destroy(obj);
                }
            }
        }

        public static void SpawnDerbyPowerupPickupServer(DerbyGridCell cell)
        {
            if (cell == null || !cell.Powerup.HasValue)
            {
                return;
            }

            int key = PackDerbyTileKey(cell.Tier, cell.Row, cell.Col);
            if (DerbyPowerupObjects.TryGetValue(key, out GameObject existing) && existing != null)
            {
                UnityEngine.Object.Destroy(existing);
            }

            GameObject orb = CreateVisualPrimitive(
                PrimitiveType.Sphere,
                new Vector3(cell.WorldX, cell.WorldY + 1.15f, cell.WorldZ),
                new Vector3(0.65f, 0.65f, 0.65f),
                GetPowerupColor(cell.Powerup.Value),
                "Deathrun_DerbyPowerup_" + key);

            if (orb != null)
            {
                DerbyPowerupPickup pickup = orb.AddComponent<DerbyPowerupPickup>();
                pickup.Configure(cell.Powerup.Value, cell.Tier, cell.Row, cell.Col);
                DerbyPowerupObjects[key] = orb;
                ActiveLocalObjects.Add(orb);
            }
        }

        public static void RemoveDerbyPowerupVisual(int tier, int row, int col)
        {
            int key = PackDerbyTileKey(tier, row, col);
            if (DerbyPowerupObjects.TryGetValue(key, out GameObject obj))
            {
                DerbyPowerupObjects.Remove(key);
                if (obj != null)
                {
                    UnityEngine.Object.Destroy(obj);
                }
            }
        }

        public static int CleanupAllCourseZdosServer()
        {
            TrapController.ClearTraps();
            ClearLocalSceneObjects();
            ClearDerbyTracking();

            int destroyed = 0;
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null)
            {
                ActiveCourseZdoIds.Clear();
                ActiveCourse = null;
                ActiveCourseInstanceId = 0;
                return 0;
            }

            long myUid = ZDOMan.GetSessionID();
            var toDestroy = new List<ZDO>(ActiveCourseZdoIds.Count + 64);
            var seen = new HashSet<ZDOID>();

            for (int i = 0; i < ActiveCourseZdoIds.Count; i++)
            {
                ZDOID id = ActiveCourseZdoIds[i];
                if (id.IsNone() || !seen.Add(id))
                {
                    continue;
                }

                ZDO zdo = ZDOMan.instance.GetZDO(id);
                if (zdo != null && zdo.IsValid() && zdo.GetPrefab() != PlayerPrefabHash)
                {
                    toDestroy.Add(zdo);
                }
            }

            if (ZDOMan.instance.m_objectsByID != null)
            {
                foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
                {
                    if (zdo == null || !zdo.IsValid() || zdo.GetPrefab() == PlayerPrefabHash)
                    {
                        continue;
                    }

                    if (!seen.Add(zdo.m_uid))
                    {
                        continue;
                    }

                    bool isCoursePiece = zdo.GetBool(DeathrunZdoKeys.CoursePiece, false);
                    bool isBarricade = zdo.GetBool(DeathrunZdoKeys.BarricadePiece, false);
                    bool isBasalt = zdo.GetBool(DeathrunZdoKeys.BasaltPad, false);
                    bool isCatapult = zdo.GetBool(DeathrunZdoKeys.CatapultDuel, false);
                    int instId = zdo.GetInt(DeathrunZdoKeys.CourseInstanceId, 0);

                    if (isCoursePiece || isBarricade || isBasalt || isCatapult || instId != 0)
                    {
                        toDestroy.Add(zdo);
                    }
                }
            }

            for (int i = 0; i < toDestroy.Count; i++)
            {
                ZDO zdo = toDestroy[i];
                if (zdo == null || !zdo.IsValid())
                {
                    continue;
                }

                if (!zdo.IsOwner())
                {
                    zdo.SetOwner(myUid);
                }

                zdo.Set(DeathrunZdoKeys.CoursePiece, false);
                zdo.Set(DeathrunZdoKeys.BarricadePiece, false);
                zdo.Set(DeathrunZdoKeys.CourseInstanceId, 0);
                ZDOMan.instance.DestroyZDO(zdo);
                destroyed++;
            }

            ActiveCourseZdoIds.Clear();
            ActiveCourse = null;
            ActiveCourseInstanceId = 0;

            if (destroyed > 0)
            {
                Jotunn.Logger.LogInfo($"[ValheimDeathrun.Course] Destroyed {destroyed} course/barricade ZDO(s).");
            }

            return destroyed;
        }

        public static void SweepOrphanedCourseZdosOnStartup()
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null || ZDOMan.instance.m_objectsByID == null)
            {
                return;
            }

            long myUid = ZDOMan.GetSessionID();
            var toDestroy = new List<ZDO>();

            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (zdo == null || !zdo.IsValid() || zdo.GetPrefab() == PlayerPrefabHash)
                {
                    continue;
                }

                bool hasDeathrunTag =
                    zdo.GetBool(DeathrunZdoKeys.CoursePiece, false) ||
                    zdo.GetBool(DeathrunZdoKeys.BarricadePiece, false) ||
                    zdo.GetBool(DeathrunZdoKeys.BasaltPad, false) ||
                    zdo.GetBool(DeathrunZdoKeys.CatapultDuel, false) ||
                    zdo.GetInt(DeathrunZdoKeys.CourseInstanceId, 0) != 0;

                Vector3 pos = zdo.GetPosition();
                bool inSeSkySector =
                    pos.y >= DeathrunConstants.OrphanSweepMinY &&
                    pos.x >= DeathrunConstants.OrphanSweepMinX &&
                    pos.z <= DeathrunConstants.OrphanSweepMaxZ;

                if (hasDeathrunTag || (!zdo.Persistent && inSeSkySector))
                {
                    toDestroy.Add(zdo);
                }
            }

            int swept = 0;
            for (int i = 0; i < toDestroy.Count; i++)
            {
                ZDO zdo = toDestroy[i];
                if (zdo == null || !zdo.IsValid())
                {
                    continue;
                }

                if (!zdo.IsOwner())
                {
                    zdo.SetOwner(myUid);
                }

                zdo.Set(DeathrunZdoKeys.CoursePiece, false);
                zdo.Set(DeathrunZdoKeys.BarricadePiece, false);
                ZDOMan.instance.DestroyZDO(zdo);
                swept++;
            }

            if (swept > 0)
            {
                Jotunn.Logger.LogInfo($"[ValheimDeathrun.Course] Swept {swept} orphaned SE sky sector ZDO(s) on startup.");
            }
        }

        public static void SetArenaEnvironment(string envName)
        {
            if (EnvMan.instance == null)
            {
                return;
            }

            string target = envName ?? string.Empty;
            EnvMan.instance.SetForceEnvironment(target);
            _hasForcedEnvironment = !string.IsNullOrEmpty(target);
        }

        public static void ResetArenaEnvironment()
        {
            if (EnvMan.instance != null && _hasForcedEnvironment)
            {
                EnvMan.instance.SetForceEnvironment(string.Empty);
            }
            else if (EnvMan.instance != null)
            {
                EnvMan.instance.SetForceEnvironment(string.Empty);
            }

            _hasForcedEnvironment = false;
        }

        internal static void RegisterTrackedCourseZdo(ZDOID id)
        {
            if (!id.IsNone())
            {
                ActiveCourseZdoIds.Add(id);
            }
        }

        internal static GameObject SpawnVisualOnlyPrefab(string prefabName, Vector3 pos, Quaternion rot)
        {
            if (string.IsNullOrEmpty(prefabName) || ZNetScene.instance == null)
            {
                return null;
            }

            GameObject prefab = ZNetScene.instance.GetPrefab(prefabName);
            if (prefab == null)
            {
                return null;
            }

            GameObject clone = null;
            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = UnityEngine.Object.Instantiate(prefab, pos, rot);
            }
            finally
            {
                ZNetView.m_forceDisableInit = false;
            }

            return clone;
        }

        private static GameObject SpawnCoursePieceServer(
            string prefabName,
            Vector3 pos,
            Quaternion rot,
            int instanceId,
            out ZDOID zdoId)
        {
            zdoId = ZDOID.None;
            if (string.IsNullOrWhiteSpace(prefabName) || ZNetScene.instance == null)
            {
                return null;
            }

            GameObject prefab = ZNetScene.instance.GetPrefab(prefabName);
            if (prefab == null)
            {
                prefab = ZNetScene.instance.GetPrefab("wood_floor");
                if (prefab == null)
                {
                    return null;
                }
            }

            GameObject obj = UnityEngine.Object.Instantiate(prefab, pos, rot);
            if (obj == null)
            {
                return null;
            }

            WearNTear wnt = obj.GetComponent<WearNTear>();
            if (wnt != null)
            {
                wnt.m_noSupportWear = true;
                wnt.m_noRoofWear = true;
            }

            ZNetView nview = obj.GetComponent<ZNetView>();
            if (nview != null)
            {
                ZDO zdo = nview.GetZDO();
                if (zdo != null && zdo.IsValid())
                {
                    zdo.Persistent = false;
                    zdo.Set(DeathrunZdoKeys.CoursePiece, true);
                    zdo.Set(DeathrunZdoKeys.CourseInstanceId, instanceId);
                    zdoId = zdo.m_uid;
                }
            }

            return obj;
        }

        private static void SpawnFinalePad(Vector3 center, int halfExtentMeters, string prefabName, int instanceId)
        {
            for (int x = -halfExtentMeters; x <= halfExtentMeters; x += 2)
            {
                for (int z = -halfExtentMeters; z <= halfExtentMeters; z += 2)
                {
                    SpawnCoursePieceServer(
                        prefabName,
                        center + new Vector3(x, 0f, z),
                        Quaternion.identity,
                        instanceId,
                        out ZDOID zdoId);
                    if (!zdoId.IsNone())
                    {
                        ActiveCourseZdoIds.Add(zdoId);
                    }
                }
            }
        }

        private static void SpawnDuelCatapult(Vector3 pos, Quaternion rot, int instanceId)
        {
            if (ZNetScene.instance == null)
            {
                return;
            }

            GameObject prefab = ZNetScene.instance.GetPrefab("Catapult");
            if (prefab == null)
            {
                return;
            }

            GameObject obj = UnityEngine.Object.Instantiate(prefab, pos, rot);
            if (obj == null)
            {
                return;
            }

            Catapult catapult = obj.GetComponent<Catapult>();
            if (catapult != null)
            {
                catapult.m_launchForce = Mathf.Max(catapult.m_launchForce, 28f);
            }

            ZNetView nview = obj.GetComponent<ZNetView>();
            if (nview != null)
            {
                ZDO zdo = nview.GetZDO();
                if (zdo != null && zdo.IsValid())
                {
                    zdo.Persistent = false;
                    zdo.Set(DeathrunZdoKeys.CoursePiece, true);
                    zdo.Set(DeathrunZdoKeys.CourseInstanceId, instanceId);
                    zdo.Set(DeathrunZdoKeys.CatapultDuel, true);
                    ActiveCourseZdoIds.Add(zdo.m_uid);
                }
            }
        }

        private static void SpawnGrappleAnchors(CourseSidecarData sidecar, Vector3 origin)
        {
            ActiveGrapplePoints.Clear();
            if (sidecar == null || sidecar.GrappleAnchors == null)
            {
                return;
            }

            for (int i = 0; i < sidecar.GrappleAnchors.Count; i++)
            {
                GrappleAnchorDef def = sidecar.GrappleAnchors[i];
                if (def == null)
                {
                    continue;
                }

                Vector3 worldPos = origin + new Vector3(def.Offset.X, def.Offset.Y, def.Offset.Z);
                GameObject anchorObj = CreateVisualPrimitive(
                    PrimitiveType.Sphere,
                    worldPos,
                    new Vector3(0.75f, 0.75f, 0.75f),
                    new Color(1.0f, 0.82f, 0.2f),
                    "Deathrun_Grapple_" + (string.IsNullOrEmpty(def.AnchorId) ? i.ToString() : def.AnchorId));

                if (anchorObj == null)
                {
                    continue;
                }

                GrapplingPoint gp = anchorObj.AddComponent<GrapplingPoint>();
                gp.m_pullForce = def.PullForce > 0f ? def.PullForce : 20f;
                gp.m_maxLength = def.MaxLength > 0f ? def.MaxLength : 24f;
                gp.m_jumpOnDone = 8f;
                gp.m_repellingAirControl = 0.7f;
                gp.m_attachPoint = anchorObj.transform;

                ActiveGrapplePoints.Add(gp);
                ActiveLocalObjects.Add(anchorObj);
            }
        }

        private static void SpawnCheckpointMarkers(CourseSidecarData sidecar, Vector3 origin)
        {
            if (sidecar == null || sidecar.Checkpoints == null)
            {
                return;
            }

            for (int i = 0; i < sidecar.Checkpoints.Count; i++)
            {
                CheckpointDef cp = sidecar.Checkpoints[i];
                if (cp == null)
                {
                    continue;
                }

                Vector3 pos = origin + new Vector3(cp.Offset.X, cp.Offset.Y + 1.5f, cp.Offset.Z);
                GameObject beacon = CreateVisualPrimitive(
                    PrimitiveType.Cylinder,
                    pos,
                    new Vector3(0.25f, 1.5f, 0.25f),
                    new Color(0.25f, 0.88f, 1.0f),
                    "Deathrun_Checkpoint_" + cp.CheckpointIndex);

                if (beacon != null)
                {
                    ActiveLocalObjects.Add(beacon);
                }
            }
        }

        private static void SpawnValhallaFinalePortal(Vector3 worldPos)
        {
            GameObject portalObj = CreateVisualPrimitive(
                PrimitiveType.Cylinder,
                worldPos + new Vector3(0f, 1.4f, 0f),
                new Vector3(1.8f, 1.4f, 0.45f),
                new Color(1.0f, 0.78f, 0.22f),
                "Deathrun_ValhallaFinalePortal");

            if (portalObj != null)
            {
                portalObj.AddComponent<ValhallaFinalePortal>();
                ActiveLocalObjects.Add(portalObj);
            }
        }

        private static void SpawnValkyrieExtractionPortal(Vector3 worldPos)
        {
            GameObject portalObj = CreateVisualPrimitive(
                PrimitiveType.Cylinder,
                worldPos + new Vector3(0f, 1.5f, 0f),
                new Vector3(2.2f, 1.5f, 0.55f),
                new Color(0.35f, 0.95f, 0.55f),
                "Deathrun_ValkyrieExtractionPortal");

            if (portalObj != null)
            {
                portalObj.AddComponent<ValkyrieExtractionPortal>();
                ActiveLocalObjects.Add(portalObj);
            }
        }

        private static void SpawnArsenalResupplyCrate(Vector3 worldPos)
        {
            GameObject crateObj = CreateVisualPrimitive(
                PrimitiveType.Cube,
                worldPos + new Vector3(0f, 0.5f, 0f),
                new Vector3(1.2f, 0.85f, 0.85f),
                new Color(0.72f, 0.48f, 0.22f),
                "Deathrun_ArsenalResupplyCrate");

            if (crateObj != null)
            {
                crateObj.AddComponent<ArsenalResupplyCrate>();
                ActiveLocalObjects.Add(crateObj);
            }
        }

        private static void ApplyCourseBiomeEnvironment(string courseName)
        {
            if (string.Equals(courseName, "AshlandsForgeRun", StringComparison.OrdinalIgnoreCase))
            {
                SetArenaEnvironment("Ashlands_ashrain");
            }
            else if (string.Equals(courseName, "DeepNorthGlacierRun", StringComparison.OrdinalIgnoreCase))
            {
                SetArenaEnvironment("Snow");
            }
            else
            {
                SetArenaEnvironment("Clear");
            }
        }

        private static void DestroyZdoByIdServer(ZDOID zdoId)
        {
            if (zdoId.IsNone() || ZDOMan.instance == null)
            {
                return;
            }

            ZDO zdo = ZDOMan.instance.GetZDO(zdoId);
            if (zdo == null || !zdo.IsValid() || zdo.GetPrefab() == PlayerPrefabHash)
            {
                return;
            }

            long myUid = ZDOMan.GetSessionID();
            if (!zdo.IsOwner())
            {
                zdo.SetOwner(myUid);
            }

            zdo.Set(DeathrunZdoKeys.CoursePiece, false);
            ZDOMan.instance.DestroyZDO(zdo);
        }

        private static void ClearLocalSceneObjects()
        {
            ActiveGrapplePoints.Clear();
            for (int i = 0; i < ActiveLocalObjects.Count; i++)
            {
                if (ActiveLocalObjects[i] != null)
                {
                    UnityEngine.Object.Destroy(ActiveLocalObjects[i]);
                }
            }

            ActiveLocalObjects.Clear();
        }

        private static void ClearDerbyTracking()
        {
            DerbyTileZdos.Clear();
            DerbyTileObjects.Clear();
            foreach (KeyValuePair<int, GameObject> kv in DerbyPowerupObjects)
            {
                if (kv.Value != null)
                {
                    UnityEngine.Object.Destroy(kv.Value);
                }
            }

            DerbyPowerupObjects.Clear();
        }

        private static GameObject CreateVisualPrimitive(
            PrimitiveType type,
            Vector3 worldPos,
            Vector3 scale,
            Color tint,
            string name)
        {
            GameObject obj = GameObject.CreatePrimitive(type);
            if (obj == null)
            {
                return null;
            }

            obj.name = name;
            obj.transform.position = worldPos;
            obj.transform.localScale = scale;

            if (!GUIManager.IsHeadless())
            {
                Renderer rend = obj.GetComponent<Renderer>();
                if (rend != null && rend.material != null)
                {
                    rend.material.color = tint;
                }
            }

            return obj;
        }

        private static Color GetPowerupColor(DerbyPowerupType type)
        {
            switch (type)
            {
                case DerbyPowerupType.ExtraBomb:
                    return new Color(1.0f, 0.3f, 0.25f);
                case DerbyPowerupType.BlastRange:
                    return new Color(1.0f, 0.65f, 0.12f);
                case DerbyPowerupType.SkateSpeed:
                    return new Color(0.25f, 0.85f, 1.0f);
                default:
                    return Color.white;
            }
        }

        private static int PackDerbyTileKey(int tier, int row, int col)
        {
            return (tier * 10000) + (row * 100) + col;
        }

        private static string ResolveCourseName(string requested)
        {
            if (string.IsNullOrWhiteSpace(requested))
            {
                return BuiltInCourseNames[0];
            }

            string trimmed = requested.Trim();
            for (int i = 0; i < BuiltInCourseNames.Length; i++)
            {
                if (string.Equals(BuiltInCourseNames[i], trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return BuiltInCourseNames[i];
                }
            }

            return trimmed;
        }

        private static string ReadEmbeddedResourceText(string fileName)
        {
            Assembly asm = typeof(DeathrunCourseManager).Assembly;
            string expectedName = EmbeddedResourcePrefix + fileName;

            Stream stream = asm.GetManifestResourceStream(expectedName);
            if (stream == null)
            {
                string[] allNames = asm.GetManifestResourceNames();
                for (int i = 0; i < allNames.Length; i++)
                {
                    if (allNames[i].EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(allNames[i], fileName, StringComparison.OrdinalIgnoreCase))
                    {
                        stream = asm.GetManifestResourceStream(allNames[i]);
                        break;
                    }
                }
            }

            if (stream == null)
            {
                return null;
            }

            using (stream)
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        private static Quaternion NormalizeQuaternion(float x, float y, float z, float w)
        {
            float magSq = (x * x) + (y * y) + (z * z) + (w * w);
            if (magSq < 0.0001f || float.IsNaN(magSq) || float.IsInfinity(magSq))
            {
                return Quaternion.identity;
            }

            float invMag = 1f / Mathf.Sqrt(magSq);
            return new Quaternion(x * invMag, y * invMag, z * invMag, w * invMag);
        }
    }

    /// <summary>
    /// End-of-course Valhalla Finale Portal for Loki's Gauntlet.
    /// Implements Valheim 1.0 3-method Hoverable + Interactable.
    /// </summary>
    public sealed class ValhallaFinalePortal : MonoBehaviour, Hoverable, Interactable
    {
        public string GetHoverText()
        {
            return "Valhalla End-Portal\n[<color=yellow><b>E</b></color>] Enter 1v1 Finale Selector";
        }

        public string GetHoverName() => "Valhalla End-Portal";

        public float GetHoverOffset() => 1.2f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || !(user is Player player))
            {
                return false;
            }

            DeathrunCourseManager.OnRunnerReachedValhallaPortal?.Invoke(player);
            player.Message(MessageHud.MessageType.Center, "Reached Valhalla End-Portal!", 0, null, false);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
    }

    /// <summary>
    /// Courtyard Bifrost Extraction Portal for Draugr Barricade Siege.
    /// Implements Valheim 1.0 3-method Hoverable + Interactable.
    /// </summary>
    public sealed class ValkyrieExtractionPortal : MonoBehaviour, Hoverable, Interactable
    {
        public bool IsExtractionOpen { get; set; }

        public string GetHoverText()
        {
            return IsExtractionOpen
                ? "Valkyrie Bifrost Extraction\n[<color=yellow><b>E</b></color>] Extract to Victory"
                : "Valkyrie Bifrost Extraction (Sealed until Extraction Phase)";
        }

        public string GetHoverName() => "Valkyrie Extraction Portal";

        public float GetHoverOffset() => 1.25f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || !(user is Player player))
            {
                return false;
            }

            DeathrunCourseManager.OnSurvivorReachedExtractionPortal?.Invoke(player);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
    }

    /// <summary>
    /// Interactive Meadhall Arsenal Resupply Crate for Draugr Barricade Siege.
    /// Implements Valheim 1.0 3-method Hoverable + Interactable.
    /// </summary>
    public sealed class ArsenalResupplyCrate : MonoBehaviour, Hoverable, Interactable
    {
        public string GetHoverText()
        {
            return "Meadhall Arsenal Resupply Crate\n[<color=yellow><b>E</b></color>] Resupply Siege Kit & Arrows";
        }

        public string GetHoverName() => "Arsenal Resupply Crate";

        public float GetHoverOffset() => 0.75f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || !(user is Player player))
            {
                return false;
            }

            DeathrunCourseManager.OnSurvivorUsedArsenalCrate?.Invoke(player);
            player.Message(MessageHud.MessageType.Center, "Resupplied Siege Arsenal!", 0, null, false);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
    }

    /// <summary>
    /// Shattered-tile powerup orb in Ice-Skate &amp; Basalt Knockback Derby.
    /// Implements Valheim 1.0 3-method Hoverable + Interactable.
    /// </summary>
    public sealed class DerbyPowerupPickup : MonoBehaviour, Hoverable, Interactable
    {
        public DerbyPowerupType PowerupType { get; private set; }
        public int Tier { get; private set; }
        public int Row { get; private set; }
        public int Col { get; private set; }

        private bool _collected;

        public void Configure(DerbyPowerupType powerupType, int tier, int row, int col)
        {
            PowerupType = powerupType;
            Tier = tier;
            Row = row;
            Col = col;
            _collected = false;
        }

        public string GetHoverText()
        {
            return $"{GetHoverName()}\n[<color=yellow><b>E</b></color>] Collect Powerup";
        }

        public string GetHoverName()
        {
            switch (PowerupType)
            {
                case DerbyPowerupType.ExtraBomb:
                    return "+1 MelonBomb Capacity";
                case DerbyPowerupType.BlastRange:
                    return "+1 Cross-Blast Range";
                case DerbyPowerupType.SkateSpeed:
                    return "+12% Ice-Skate Speed";
                default:
                    return "Derby Powerup";
            }
        }

        public float GetHoverOffset() => 0.5f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || _collected || !(user is Player player))
            {
                return false;
            }

            _collected = true;
            DeathrunCourseManager.OnDerbyPowerupCollected?.Invoke(player, PowerupType, Tier, Row, Col);
            DeathrunCourseManager.RemoveDerbyPowerupVisual(Tier, Row, Col);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
    }
}
