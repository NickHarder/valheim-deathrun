using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using ValheimDeathrun.Match;

namespace ValheimDeathrun.Arena
{
    /// <summary>
    /// Lightweight client-side rope visual keeping a GrapplingPoint's LineRenderer endpoints
    /// smoothly synced between the sky anchor and the actively swinging player.
    /// </summary>
    public sealed class GrappleRopeVisual : MonoBehaviour
    {
        private GrapplingPoint _point;
        private LineRenderer _line;
        private Material _ropeMaterial;
        private Vector3 _smoothedEnd;
        private bool _hasSmoothedEnd;

        public void Initialize(GrapplingPoint point, LineRenderer line, Material ropeMaterial)
        {
            _point = point;
            _line = line;
            _ropeMaterial = ropeMaterial;
            _hasSmoothedEnd = false;
        }

        private void LateUpdate()
        {
            if (GUIManager.IsHeadless() || _point == null || _line == null)
            {
                return;
            }

            Vector3 anchorPos = _point.m_attachPoint != null ? _point.m_attachPoint.position : transform.position;
            float maxRange = (_point.m_maxLength > 0.5f ? _point.m_maxLength : 24f) + 3.0f;

            Player attachedPlayer = FindActiveGrapplingPlayer(anchorPos, maxRange);
            bool active = _line.enabled || attachedPlayer != null;

            if (!active)
            {
                _hasSmoothedEnd = false;
                return;
            }

            if (attachedPlayer != null)
            {
                Vector3 targetEnd = attachedPlayer.transform.position + (Vector3.up * 1.15f);
                if (!_hasSmoothedEnd)
                {
                    _smoothedEnd = targetEnd;
                    _hasSmoothedEnd = true;
                }
                else
                {
                    float blend = Mathf.Clamp01(Time.deltaTime * 28f);
                    _smoothedEnd = Vector3.Lerp(_smoothedEnd, targetEnd, blend);
                }

                if (!_line.enabled)
                {
                    _line.enabled = true;
                }

                if (_line.positionCount != 2)
                {
                    _line.positionCount = 2;
                }

                _line.SetPosition(0, anchorPos);
                _line.SetPosition(1, _smoothedEnd);
            }
            else if (_line.enabled && _line.positionCount >= 2)
            {
                _line.SetPosition(0, anchorPos);
            }
        }

        private static Player FindActiveGrapplingPlayer(Vector3 anchorPos, float maxRange)
        {
            Player local = Player.m_localPlayer;
            if (local != null && !local.IsDead() && local.IsAttached())
            {
                if ((local.transform.position - anchorPos).sqrMagnitude <= maxRange * maxRange)
                {
                    return local;
                }
            }

            return null;
        }

        private void OnDestroy()
        {
            if (_ropeMaterial != null)
            {
                UnityEngine.Object.Destroy(_ropeMaterial);
                _ropeMaterial = null;
            }
        }
    }

    /// <summary>
    /// Server-authoritative embedded &amp; custom course loader, sky-arena spawner,
    /// deterministic zero-ZDO 363-tile Derby grid spawner, Finale duel arena spawner,
    /// environment controller, and ownership-claiming ZDO sweeper for ValheimDeathrun v1.1.0
    /// in the SE sky quadrant (4096, 5600, -4096).
    /// </summary>
    public static class DeathrunCourseManager
    {
        private const string EmbeddedResourcePrefix = "ValheimDeathrun.Arena.DefaultCourses.";
        private static readonly int PlayerPrefabHash = "Player".GetStableHashCode();

        public static readonly string[] BuiltInCourseNames =
        {
            // Loki's Gauntlet (5)
            "BifrostRun",
            "AshlandsForgeRun",
            "DeepNorthGlacierRun",
            "MistlandsSpireRun",
            "SunkenCryptRun",
            // Draugr Barricade Siege (4)
            "MeadhallHoldout",
            "AshlandsCharredBastion",
            "MistlandsDvergrKeep",
            "DeepNorthFrosthold",
            // Knockback Derby / Runic Spleef / Hot Potato (4)
            "GlacierDerbyGrid",
            "AshlandsMagmaDonut",
            "BifrostIslandPads",
            "DeepNorthShatterRink"
        };

        public static readonly string[] GauntletCourseNames =
        {
            "BifrostRun",
            "AshlandsForgeRun",
            "DeepNorthGlacierRun",
            "MistlandsSpireRun",
            "SunkenCryptRun"
        };

        public static readonly string[] SiegeCourseNames =
        {
            "MeadhallHoldout",
            "AshlandsCharredBastion",
            "MistlandsDvergrKeep",
            "DeepNorthFrosthold",
            DeathrunGroundedMath.OpenWorldSiegeCourseName,
            DeathrunGroundedMath.OpenWorldRealVillageCourseName
        };

        public static readonly string[] DerbyArenaNames =
        {
            "GlacierDerbyGrid",
            "AshlandsMagmaDonut",
            "BifrostIslandPads",
            "DeepNorthShatterRink"
        };

        /// <summary>
        /// Normalizes legacy lowercase/underscored blueprint prefab tokens into exact
        /// case-sensitive Valheim 1.0 ZNetScene prefab IDs.
        /// </summary>
        public static string ResolveCoursePrefabName(string prefabName)
        {
            if (string.IsNullOrWhiteSpace(prefabName))
            {
                return string.Empty;
            }

            string trimmed = prefabName.Trim();
            if (string.Equals(trimmed, "grausten_floor_2x2", StringComparison.Ordinal))
            {
                return "Piece_grausten_floor_2x2";
            }

            if (string.Equals(trimmed, "grausten_wall_2x2", StringComparison.Ordinal))
            {
                return "Piece_grausten_wall_2x2";
            }

            if (string.Equals(trimmed, "grausten_pillar_medium", StringComparison.Ordinal))
            {
                return "Piece_grausten_pillarbase_medium";
            }

            if (string.Equals(trimmed, "wood_wall", StringComparison.OrdinalIgnoreCase))
            {
                return "woodwall";
            }

            return trimmed;
        }

        internal static string ResolvePrefabAlias(string prefabName) => ResolveCoursePrefabName(prefabName);

        internal static GameObject ResolveCoursePrefab(string prefabName)
        {
            if (string.IsNullOrWhiteSpace(prefabName) || ZNetScene.instance == null)
            {
                return null;
            }

            string trimmed = prefabName.Trim();
            string canonical = ResolveCoursePrefabName(trimmed);

            GameObject prefab = ZNetScene.instance.GetPrefab(canonical);
            if (prefab != null)
            {
                return prefab;
            }

            if (!string.Equals(canonical, trimmed, StringComparison.Ordinal))
            {
                prefab = ZNetScene.instance.GetPrefab(trimmed);
                if (prefab != null)
                {
                    return prefab;
                }
            }

            if (string.Equals(canonical, "Piece_grausten_floor_2x2", StringComparison.Ordinal))
            {
                return ZNetScene.instance.GetPrefab("stone_floor_2x2")
                       ?? ZNetScene.instance.GetPrefab("stone_floor")
                       ?? ZNetScene.instance.GetPrefab("wood_floor");
            }

            if (string.Equals(canonical, "Piece_grausten_wall_2x2", StringComparison.Ordinal))
            {
                return ZNetScene.instance.GetPrefab("stone_wall_4x2")
                       ?? ZNetScene.instance.GetPrefab("stone_wall_2x1");
            }

            if (string.Equals(canonical, "Piece_grausten_pillarbase_medium", StringComparison.Ordinal))
            {
                return ZNetScene.instance.GetPrefab("Piece_grausten_pillar_medium")
                       ?? ZNetScene.instance.GetPrefab("stone_pillar");
            }

            if (string.Equals(canonical, "woodwall", StringComparison.Ordinal))
            {
                return ZNetScene.instance.GetPrefab("wood_wall_half")
                       ?? ZNetScene.instance.GetPrefab("stone_wall_2x1");
            }

            if (string.Equals(canonical, "stone_floor_2x2", StringComparison.Ordinal))
            {
                return ZNetScene.instance.GetPrefab("stone_floor")
                       ?? ZNetScene.instance.GetPrefab("wood_floor");
            }

            if (string.Equals(canonical, "stone_floor", StringComparison.Ordinal))
            {
                return ZNetScene.instance.GetPrefab("stone_floor_2x2")
                       ?? ZNetScene.instance.GetPrefab("wood_floor");
            }

            if (string.Equals(canonical, "piece_icecube", StringComparison.Ordinal))
            {
                return ZNetScene.instance.GetPrefab("stone_floor_2x2")
                       ?? ZNetScene.instance.GetPrefab("stone_floor")
                       ?? ZNetScene.instance.GetPrefab("wood_floor");
            }

            if (string.Equals(canonical, "wood_pillar", StringComparison.Ordinal))
            {
                return ZNetScene.instance.GetPrefab("wood_pole2")
                       ?? ZNetScene.instance.GetPrefab("wood_pole")
                       ?? ZNetScene.instance.GetPrefab("stone_pillar");
            }

            return null;
        }

        private sealed class RemoteCustomCourseEntry
        {
            public string BlueprintText = string.Empty;
            public string SidecarJson = string.Empty;
        }

        public static string CustomCoursesDirectory =>
            Path.Combine(BepInEx.Paths.ConfigPath, "ValheimDeathrun", "CustomCourses");

        private static Vector3 ConfiguredSkyOrigin => new Vector3(
            DeathrunConfig.CourseCenterX != null ? DeathrunConfig.CourseCenterX.Value : DeathrunConstants.CourseCenterX,
            DeathrunConfig.CourseAltitudeY != null ? DeathrunConfig.CourseAltitudeY.Value : DeathrunConstants.CourseAltitudeY,
            DeathrunConfig.CourseCenterZ != null ? DeathrunConfig.CourseCenterZ.Value : DeathrunConstants.CourseCenterZ);

        private static bool _hasDynamicCourseOrigin;
        private static Vector3 _activeCourseOrigin;
        private static float _activeKillFloorY = DeathrunConstants.KillFloorY;
        private static float _activeDerbyKillFloorY = DeathrunConstants.DerbyKillFloorY;
        private static DeathrunPlacementKind _activePlacementKind = DeathrunPlacementKind.SkyCourseFallback;
        private static bool _isOpenWorldSiegeActive;

        public static Vector3 ActiveCourseOrigin => _hasDynamicCourseOrigin ? _activeCourseOrigin : ConfiguredSkyOrigin;

        public static Vector3 CourseOrigin => ActiveCourseOrigin;

        public static float ActiveKillFloorY => _hasDynamicCourseOrigin ? _activeKillFloorY : DeathrunConstants.KillFloorY;

        public static float ActiveDerbyKillFloorY => _hasDynamicCourseOrigin ? _activeDerbyKillFloorY : DeathrunConstants.DerbyKillFloorY;

        public static DeathrunPlacementKind ActivePlacementKind => _activePlacementKind;

        public static bool IsOpenWorldSiegeActive => _isOpenWorldSiegeActive;

        public static void SetDynamicCourseOrigin(
            Vector3 origin,
            DeathrunPlacementKind placementKind,
            float killFloorY,
            float derbyKillFloorY,
            bool isOpenWorldSiege)
        {
            _hasDynamicCourseOrigin = true;
            _activeCourseOrigin = origin;
            _activePlacementKind = placementKind;
            _activeKillFloorY = killFloorY;
            _activeDerbyKillFloorY = derbyKillFloorY;
            _isOpenWorldSiegeActive = isOpenWorldSiege;
        }

        public static void ApplySyncedCourseOriginClient(Vector3 origin, DeathrunGameMode mode, string courseName)
        {
            if (float.IsNaN(origin.x) || float.IsInfinity(origin.x) ||
                float.IsNaN(origin.y) || float.IsInfinity(origin.y) ||
                float.IsNaN(origin.z) || float.IsInfinity(origin.z))
            {
                return;
            }

            DeathrunPlacementKind kind = DeathrunGroundedMath.InferPlacementKindFromOrigin(mode, courseName, origin.y);
            DeathrunGroundedMath.ResolveDynamicKillFloors(mode, origin.y, kind, out float killY, out float derbyKillY);
            SetDynamicCourseOrigin(
                origin,
                kind,
                killY,
                derbyKillY,
                DeathrunGroundedMath.IsOpenWorldAnySiegeCourseName(courseName));
        }

        public static void ResetDynamicCourseOrigin()
        {
            _hasDynamicCourseOrigin = false;
            _activeCourseOrigin = ConfiguredSkyOrigin;
            _activePlacementKind = DeathrunPlacementKind.SkyCourseFallback;
            _activeKillFloorY = DeathrunConstants.KillFloorY;
            _activeDerbyKillFloorY = DeathrunConstants.DerbyKillFloorY;
            _isOpenWorldSiegeActive = false;
        }

        public static CourseSidecarData ActiveCourse { get; private set; }
        public static int ActiveCourseInstanceId { get; private set; }

        public static Action<Player> OnRunnerReachedValhallaPortal;
        public static Action<Player> OnSurvivorReachedExtractionPortal;
        public static Action<Player> OnSurvivorUsedArsenalCrate;
        public static Action<Player, DerbyPowerupType, int, int, int> OnDerbyPowerupCollected;

        public const float GlacierFloeTileSpacing = 3.15f;

        private static readonly List<ZDOID> ActiveCourseZdoIds = new List<ZDOID>(256);
        private static readonly List<GameObject> ActiveLocalObjects = new List<GameObject>(128);
        private static readonly List<Vector3> ActiveSiegeApproachPortals = new List<Vector3>(8);
        private static readonly List<GrapplingPoint> ActiveGrapplePoints = new List<GrapplingPoint>(16);
        private static readonly Dictionary<int, ZDOID> DerbyTileZdos = new Dictionary<int, ZDOID>(384);
        private static readonly Dictionary<int, GameObject> DerbyTileObjects = new Dictionary<int, GameObject>(384);
        private static readonly Dictionary<int, GameObject> DerbyPowerupObjects = new Dictionary<int, GameObject>(64);
        private static readonly Dictionary<string, RemoteCustomCourseEntry> RemoteCustomCourses =
            new Dictionary<string, RemoteCustomCourseEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly RaycastHit[] PropSnapHitScratch = new RaycastHit[16];
        private static readonly Collider[] PropWallOverlapScratch = new Collider[12];
        private static readonly HashSet<string> BlueprintFloorPrefabs =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "stone_floor",
                "stone_floor_2x2",
                "Piece_grausten_floor_2x2",
                "grausten_floor_2x2",
                "Piece_grausten_floor_4x4",
                "blackmarble_floor",
                "blackmarble_floor_large",
                "wood_floor",
                "wood_floor_1x1",
                "ashwood_floor",
                "piece_icecube",
                "iron_grate"
            };

        private static int _nextCourseInstanceId = 1;
        private static bool _hasForcedEnvironment;
        private static string _spawnedInteractablesCourseKey = string.Empty;
        private static Vector3 _lastDerbyOrigin;
        private static GameObject _stagingHolder;
        private static GameObject _derbyGridRoot;
        private static GameObject _diegeticDecorRoot;
        private static Material _fallbackParticleMaterial;
        private static ValkyrieExtractionPortal _activeExtractionPortal;

        public static IReadOnlyList<GrapplingPoint> ActiveGrapples => ActiveGrapplePoints;
        public static IReadOnlyList<Vector3> SiegeApproachPortals => ActiveSiegeApproachPortals;

        public static float GetActiveDerbyTileSpacing()
        {
            return IsGlacierFloeSpleefActive()
                ? GlacierFloeTileSpacing
                : DerbyGridSimulation.DefaultTileSpacing;
        }

        private static bool IsGlacierFloeSpleefActive(
            CourseSidecarData sidecarOverride = null,
            DeathrunGameMode? modeOverride = null)
        {
            CourseSidecarData sidecar = sidecarOverride ?? ActiveCourse;
            bool isShatterRink = sidecar != null &&
                                 DeathrunGroundedMath.IsGlacierSpleefCourseName(sidecar.CourseName);
            bool isSpleefMode = (modeOverride ?? DeathrunStateMachine.CurrentMode) == DeathrunGameMode.RunicSpleef;
            return isShatterRink || isSpleefMode;
        }

        public static Vector3 ToWorld(Vec3Data localOffset)
        {
            Vector3 origin = CourseOrigin;
            return new Vector3(
                origin.x + localOffset.X,
                origin.y + localOffset.Y,
                origin.z + localOffset.Z);
        }

        // --------------------------------------------------------------------
        // Custom & Remote Course Discovery
        // --------------------------------------------------------------------

        public static void RegisterRemoteCustomCourse(string name, string blueprintText, string sidecarJson)
        {
            if (string.IsNullOrWhiteSpace(name) ||
                string.IsNullOrWhiteSpace(blueprintText) ||
                string.IsNullOrWhiteSpace(sidecarJson))
            {
                return;
            }

            string key = SanitizeCourseFileKey(name);
            var entry = new RemoteCustomCourseEntry
            {
                BlueprintText = blueprintText,
                SidecarJson = sidecarJson
            };

            RemoteCustomCourses[key] = entry;
            string trimmed = name.Trim();
            if (!string.Equals(trimmed, key, StringComparison.OrdinalIgnoreCase))
            {
                RemoteCustomCourses[trimmed] = entry;
            }
        }

        public static void ClearRemoteCustomCourses()
        {
            RemoteCustomCourses.Clear();
        }

        public static string[] ListAvailableCourses()
        {
            var result = new List<string>(BuiltInCourseNames.Length + RemoteCustomCourses.Count + 8);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < BuiltInCourseNames.Length; i++)
            {
                if (seen.Add(BuiltInCourseNames[i]))
                {
                    result.Add(BuiltInCourseNames[i]);
                }
            }

            if (seen.Add(DeathrunGroundedMath.OpenWorldSiegeCourseName))
            {
                result.Add(DeathrunGroundedMath.OpenWorldSiegeCourseName);
            }

            if (seen.Add(DeathrunGroundedMath.OpenWorldRealVillageCourseName))
            {
                result.Add(DeathrunGroundedMath.OpenWorldRealVillageCourseName);
            }

            try
            {
                string customDir = CustomCoursesDirectory;
                if (Directory.Exists(customDir))
                {
                    string[] bpFiles = Directory.GetFiles(customDir, "*.blueprint", SearchOption.TopDirectoryOnly);
                    Array.Sort(bpFiles, StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < bpFiles.Length; i++)
                    {
                        string baseName = Path.GetFileNameWithoutExtension(bpFiles[i]);
                        if (string.IsNullOrWhiteSpace(baseName))
                        {
                            continue;
                        }

                        string sidecarPath = Path.Combine(customDir, baseName + ".traps.json");
                        if (File.Exists(sidecarPath) && seen.Add(baseName))
                        {
                            result.Add(baseName);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.Course] Error scanning custom courses directory: {ex.Message}");
            }

            if (RemoteCustomCourses.Count > 0)
            {
                var remoteNames = new List<string>(RemoteCustomCourses.Keys);
                remoteNames.Sort(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < remoteNames.Count; i++)
                {
                    if (seen.Add(remoteNames[i]))
                    {
                        result.Add(remoteNames[i]);
                    }
                }
            }

            return result.ToArray();
        }

        public static bool TryGetRawCourseFiles(string courseName, out string blueprintText, out string sidecarJson)
        {
            blueprintText = string.Empty;
            sidecarJson = string.Empty;

            if (string.IsNullOrWhiteSpace(courseName))
            {
                return false;
            }

            string trimmed = courseName.Trim();
            string sanitized = SanitizeCourseFileKey(trimmed);

            // 1. Remote synced custom course cache (DR_CustomCourseSync)
            if (RemoteCustomCourses.TryGetValue(trimmed, out RemoteCustomCourseEntry remoteDirect) &&
                !string.IsNullOrWhiteSpace(remoteDirect.BlueprintText) &&
                !string.IsNullOrWhiteSpace(remoteDirect.SidecarJson))
            {
                blueprintText = remoteDirect.BlueprintText;
                sidecarJson = remoteDirect.SidecarJson;
                return true;
            }

            if (!string.Equals(sanitized, trimmed, StringComparison.OrdinalIgnoreCase) &&
                RemoteCustomCourses.TryGetValue(sanitized, out RemoteCustomCourseEntry remoteSanitized) &&
                !string.IsNullOrWhiteSpace(remoteSanitized.BlueprintText) &&
                !string.IsNullOrWhiteSpace(remoteSanitized.SidecarJson))
            {
                blueprintText = remoteSanitized.BlueprintText;
                sidecarJson = remoteSanitized.SidecarJson;
                return true;
            }

            // 2. External BepInEx/config/ValheimDeathrun/CustomCourses/*.blueprint + *.traps.json
            try
            {
                string customDir = CustomCoursesDirectory;
                if (Directory.Exists(customDir))
                {
                    string directBp = Path.Combine(customDir, trimmed + ".blueprint");
                    string directJson = Path.Combine(customDir, trimmed + ".traps.json");
                    if (File.Exists(directBp) && File.Exists(directJson))
                    {
                        blueprintText = File.ReadAllText(directBp, Encoding.UTF8);
                        sidecarJson = File.ReadAllText(directJson, Encoding.UTF8);
                        if (!string.IsNullOrWhiteSpace(blueprintText) && !string.IsNullOrWhiteSpace(sidecarJson))
                        {
                            return true;
                        }
                    }

                    string[] bpFiles = Directory.GetFiles(customDir, "*.blueprint", SearchOption.TopDirectoryOnly);
                    for (int i = 0; i < bpFiles.Length; i++)
                    {
                        string fileBase = Path.GetFileNameWithoutExtension(bpFiles[i]);
                        if (string.Equals(fileBase, trimmed, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(fileBase, sanitized, StringComparison.OrdinalIgnoreCase))
                        {
                            string matchedJson = Path.Combine(customDir, fileBase + ".traps.json");
                            if (File.Exists(matchedJson))
                            {
                                blueprintText = File.ReadAllText(bpFiles[i], Encoding.UTF8);
                                sidecarJson = File.ReadAllText(matchedJson, Encoding.UTF8);
                                if (!string.IsNullOrWhiteSpace(blueprintText) && !string.IsNullOrWhiteSpace(sidecarJson))
                                {
                                    return true;
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.Course] Failed reading custom course '{trimmed}': {ex.Message}");
            }

            // 3. Embedded built-in course resources
            string resolved = ResolveCourseName(trimmed);
            string embeddedBp = ReadEmbeddedResourceText(resolved + ".blueprint");
            string embeddedJson = ReadEmbeddedResourceText(resolved + ".traps.json");
            if (!string.IsNullOrWhiteSpace(embeddedBp) && !string.IsNullOrWhiteSpace(embeddedJson))
            {
                blueprintText = embeddedBp;
                sidecarJson = embeddedJson;
                return true;
            }

            return false;
        }

        public static bool LoadCourse(
            string courseName,
            out ParsedBlueprint blueprint,
            out CourseSidecarData sidecar)
        {
            return LoadEmbeddedCourse(courseName, out blueprint, out sidecar);
        }

        public static bool IsCourseCompatibleWithMode(string courseName, DeathrunGameMode mode)
        {
            if (string.IsNullOrWhiteSpace(courseName))
            {
                return false;
            }

            if (DeathrunGroundedMath.IsOpenWorldAnySiegeCourseName(courseName))
            {
                return mode == DeathrunGameMode.DraugrSiege;
            }

            if (!LoadCourse(courseName.Trim(), out _, out CourseSidecarData sidecar) || sidecar == null)
            {
                return false;
            }

            if (sidecar.Mode == mode)
            {
                return true;
            }

            // RunicSpleef (3) and HotPotato (4) share KnockbackDerby sky grid arenas.
            int modeValue = (int)mode;
            if ((modeValue == 3 || modeValue == 4) && sidecar.Mode == DeathrunGameMode.KnockbackDerby)
            {
                return true;
            }

            return false;
        }

        public static bool LoadEmbeddedCourse(
            string courseName,
            out ParsedBlueprint blueprint,
            out CourseSidecarData sidecar)
        {
            blueprint = null;
            sidecar = null;

            if (DeathrunGroundedMath.IsOpenWorldSiegeCourseName(courseName))
            {
                blueprint = new ParsedBlueprint
                {
                    Name = DeathrunGroundedMath.OpenWorldSiegeCourseName,
                    Creator = "ValheimDeathrun",
                    Description = "Open-world 4-wave Siege Holdout anchored at the host player's live world position."
                };
                sidecar = DeathrunGroundedMath.BuildOpenWorldSiegeSidecar();
                return true;
            }

            if (DeathrunGroundedMath.IsRealVillageSiegeCourseName(courseName))
            {
                blueprint = new ParsedBlueprint
                {
                    Name = DeathrunGroundedMath.OpenWorldRealVillageCourseName,
                    Creator = "ValheimDeathrun",
                    Description = "Open-world 4-wave Siege Holdout anchored inside a real generated Valheim village or ruin."
                };
                sidecar = DeathrunGroundedMath.BuildOpenWorldRealVillageSidecar();
                return true;
            }

            string resolved = ResolveCourseName(courseName);
            if (!TryGetRawCourseFiles(resolved, out string bpText, out string jsonText))
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.Course] Course resources not found for '{resolved}'.");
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

        // --------------------------------------------------------------------
        // Server Course Spawning & Deterministic Client Interactables (DR-1)
        // --------------------------------------------------------------------

        public static bool LoadAndSpawnCourseServer(string courseName, out CourseSidecarData loadedSidecar)
        {
            return LoadAndSpawnCourseServer(courseName, out loadedSidecar, hostAnchorPos: null);
        }

        public static bool LoadAndSpawnCourseServer(
            string courseName,
            out CourseSidecarData loadedSidecar,
            Vector3? hostAnchorPos)
        {
            return LoadAndSpawnCourseServer(courseName, out loadedSidecar, hostAnchorPos, modeOverride: null);
        }

        public static bool LoadAndSpawnCourseServer(
            string courseName,
            out CourseSidecarData loadedSidecar,
            Vector3? hostAnchorPos,
            DeathrunGameMode? modeOverride)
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

            string placementMode = DeathrunConfig.CoursePlacementMode != null
                ? DeathrunConfig.CoursePlacementMode.Value
                : DeathrunGroundedMath.PlacementModeGrounded;

            GroundedPlacementSpec placement = DeathrunGroundedLocator.ResolveCoursePlacement(
                sidecar,
                placementMode,
                hostAnchorPos,
                modeOverride);

            Vector3 origin = new Vector3(placement.Origin.X, placement.Origin.Y, placement.Origin.Z);
            SetDynamicCourseOrigin(
                origin,
                placement.PlacementKind,
                placement.KillFloorY,
                placement.DerbyKillFloorY,
                placement.IsOpenWorldSiege);

            if ((GUIManager.IsHeadless() || Player.m_localPlayer == null) && ZNet.instance != null && ZNet.instance.IsServer())
            {
                ZNet.instance.SetReferencePosition(origin);
            }

            int spawnedCount = 0;
            int foundationCount = 0;
            bool isWaterLevelGlacierSpleef =
                IsGlacierFloeSpleefActive(sidecar, modeOverride) &&
                DeathrunGroundedMath.IsWaterLevelGlacierSpleefOriginY(origin.y);

            if (isWaterLevelGlacierSpleef)
            {
                // Water-level Glacier Spleef replaces the legacy sky-coliseum stilts & far-perimeter walls
                // with 4 sturdy weathered stone-masonry watchtower pedestals on the ocean edge (R = 19.52m).
                spawnedCount = SpawnGlacierWatchtowerPlinthsServer(origin, ActiveCourseInstanceId);
                Physics.SyncTransforms();
            }
            else if (!placement.IsOpenWorldSiege)
            {
                bool snapOutdoorYardProps =
                    placement.PlacementKind == DeathrunPlacementKind.GroundedLand ||
                    placement.PlacementKind == DeathrunPlacementKind.CoastalFjordViaduct;

                var deferredYardProps = snapOutdoorYardProps ? new List<BlueprintPieceRow>(16) : null;
                var floorRows = snapOutdoorYardProps ? new List<BlueprintPieceRow>(blueprint.Pieces.Count) : null;

                if (snapOutdoorYardProps)
                {
                    for (int i = 0; i < blueprint.Pieces.Count; i++)
                    {
                        BlueprintPieceRow row = blueprint.Pieces[i];
                        if (IsBlueprintFloorPrefab(row.PrefabName))
                        {
                            floorRows.Add(row);
                        }
                    }
                }

                for (int i = 0; i < blueprint.Pieces.Count; i++)
                {
                    BlueprintPieceRow row = blueprint.Pieces[i];
                    if (snapOutdoorYardProps &&
                        row.PosY <= 2.0f &&
                        IsOutdoorNonStructuralYardProp(row.PrefabName) &&
                        !HasBlueprintFloorBeneath(floorRows, row))
                    {
                        deferredYardProps.Add(row);
                        continue;
                    }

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

                foundationCount = DeathrunGroundedLocator.SpawnGroundedFoundationsServer(
                    placement,
                    sidecar,
                    ActiveCourseInstanceId,
                    (prefab, pos, rot, instId) =>
                    {
                        SpawnCoursePieceServer(prefab, pos, rot, instId, out ZDOID id);
                        if (!id.IsNone())
                        {
                            ActiveCourseZdoIds.Add(id);
                        }

                        return id;
                    });

                Physics.SyncTransforms();

                if (deferredYardProps != null && deferredYardProps.Count > 0)
                {
                    for (int i = 0; i < deferredYardProps.Count; i++)
                    {
                        BlueprintPieceRow row = deferredYardProps[i];
                        Vector3 rawPos = new Vector3(origin.x + row.PosX, origin.y + row.PosY, origin.z + row.PosZ);
                        Vector3 snappedPos = SnapPropToSurfaceOrGround(rawPos, 0f);
                        snappedPos = ResolveWallClearYardPosition(snappedPos, origin, 0.55f);
                        Quaternion rot = NormalizeQuaternion(row.RotX, row.RotY, row.RotZ, row.RotW);

                        GameObject pieceObj = SpawnCoursePieceServer(row.PrefabName, snappedPos, rot, ActiveCourseInstanceId, out ZDOID zdoId);
                        if (pieceObj != null)
                        {
                            spawnedCount++;
                            if (!zdoId.IsNone())
                            {
                                ActiveCourseZdoIds.Add(zdoId);
                            }
                        }
                    }
                }

                if (placement.PlacementKind == DeathrunPlacementKind.GroundedLand)
                {
                    DeathrunGroundedLocator.HideOverlappingWorldFoliage(origin);
                }
            }
            else
            {
                Physics.SyncTransforms();
            }

            // Spawn mode-specific interactables, grapple anchors, checkpoints, and trap stations.
            SpawnGrappleAnchors(sidecar, origin);
            SpawnCheckpointMarkers(sidecar, origin);

            if (sidecar.Mode == DeathrunGameMode.LokisGauntlet)
            {
                SpawnValhallaFinalePortal(origin + new Vector3(sidecar.PortalOffset.X, sidecar.PortalOffset.Y, sidecar.PortalOffset.Z));
                TrapController.InitializeTrapsServer(sidecar, origin);
                ApplyCourseBiomeEnvironment(sidecar.CourseName);
                if (!GUIManager.IsHeadless())
                {
                    SpawnLokiTricksterPedestals(sidecar, origin);
                    if (placement.PlacementKind == DeathrunPlacementKind.CoastalFjordViaduct)
                    {
                        SpawnCoastalViaductNorseArchBanners(sidecar, origin);
                        SpawnCoastalViaductCliffCrags(sidecar, origin);
                    }
                }
            }
            else if (sidecar.Mode == DeathrunGameMode.DraugrSiege)
            {
                Vector3 extractPos = origin + new Vector3(sidecar.ExtractionOffset.X, sidecar.ExtractionOffset.Y, sidecar.ExtractionOffset.Z);
                // Place Arsenal Resupply Crate off-axis left of defender spawn so the War Pyre centerpiece at (0,0,3.4) stays unobstructed
                Vector3 cratePos = origin + new Vector3(-2.8f, 1.0f, 1.8f);
                if (placement.IsOpenWorldSiege)
                {
                    extractPos = SnapPropToSurfaceOrGround(extractPos, 0f);
                    cratePos = SnapPropToSurfaceOrGround(cratePos, 0f);
                }

                RefreshSiegeApproachPortals(sidecar, origin, placement.PlacementKind, updateSidecarOffsets: true);
                SpawnValkyrieExtractionPortal(extractPos);
                SpawnArsenalResupplyCrate(cratePos);
                ApplyCourseBiomeEnvironment(sidecar.CourseName);
                if (!GUIManager.IsHeadless())
                {
                    SpawnClientSiegeDiegeticVisuals(sidecar, origin, placement.PlacementKind);
                }
            }
            else if (sidecar.Mode == DeathrunGameMode.KnockbackDerby ||
                     (int)sidecar.Mode == 3 ||
                     (int)sidecar.Mode == 4)
            {
                ApplyCourseBiomeEnvironment(sidecar.CourseName);
                if (!GUIManager.IsHeadless())
                {
                    if (placement.PlacementKind == DeathrunPlacementKind.CoastalBayColiseum)
                    {
                        SpawnCoastalColiseumNorseArchBanners(sidecar, origin);
                    }

                    if (IsGlacierFloeSpleefActive(sidecar, modeOverride))
                    {
                        SpawnGlacierIcebergPerimeterRing(sidecar, origin);
                    }
                }
            }

            _spawnedInteractablesCourseKey = BuildCourseKey(sidecar.CourseName, ActiveCourseInstanceId);
            SkyArenaPathfindingPatches.PokeArenaNavMesh(origin);

            Jotunn.Logger.LogInfo(
                $"[ValheimDeathrun.Course] Spawned course '{sidecar.CourseName}' (Mode={sidecar.Mode}, Placement={placement.PlacementKind}, Site='{placement.SiteSummary}', Instance={ActiveCourseInstanceId}, Pieces={spawnedCount}, Foundations={foundationCount}).");
            return true;
        }

        private static Vector3 SnapToGroundIfAvailable(Vector3 pos, float yOffset)
        {
            if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(pos, out float groundY))
            {
                return new Vector3(pos.x, groundY + yOffset, pos.z);
            }

            if (WorldGenerator.instance != null)
            {
                return new Vector3(pos.x, WorldGenerator.instance.GetHeight(pos.x, pos.z) + yOffset, pos.z);
            }

            return pos;
        }

        public static void SpawnClientCourseInteractables(CourseSidecarData sidecar, Vector3 origin)
        {
            string fallbackKey = sidecar != null ? (sidecar.CourseName ?? string.Empty) : string.Empty;
            SpawnClientCourseInteractables(sidecar, origin, fallbackKey);
        }

        public static void SpawnClientCourseInteractables(CourseSidecarData sidecar, Vector3 origin, string courseKey)
        {
            if (sidecar == null)
            {
                return;
            }

            string normalizedKey = string.IsNullOrWhiteSpace(courseKey)
                ? (sidecar.CourseName ?? string.Empty).Trim()
                : courseKey.Trim();

            // Idempotent per courseKey and never duplicates on listen-host if already spawned by server.
            if (!string.IsNullOrEmpty(_spawnedInteractablesCourseKey) &&
                string.Equals(_spawnedInteractablesCourseKey, normalizedKey, StringComparison.OrdinalIgnoreCase) &&
                ActiveLocalObjects.Count > 0)
            {
                return;
            }

            bool isListenHost = ZNet.instance != null && ZNet.instance.IsServer();
            if (isListenHost &&
                ActiveCourse != null &&
                string.Equals(ActiveCourse.CourseName, sidecar.CourseName, StringComparison.OrdinalIgnoreCase) &&
                ActiveLocalObjects.Count > 0)
            {
                _spawnedInteractablesCourseKey = normalizedKey;
                return;
            }

            ClearLocalSceneObjects();
            ActiveCourse = sidecar;
            _spawnedInteractablesCourseKey = normalizedKey;
            Physics.SyncTransforms();

            SpawnGrappleAnchors(sidecar, origin);
            SpawnCheckpointMarkers(sidecar, origin);

            DeathrunPlacementKind effectivePlacement = _hasDynamicCourseOrigin
                ? _activePlacementKind
                : DeathrunGroundedMath.InferPlacementKindFromOrigin(sidecar.Mode, sidecar.CourseName, origin.y);

            if (sidecar.Mode == DeathrunGameMode.LokisGauntlet)
            {
                SpawnValhallaFinalePortal(origin + new Vector3(sidecar.PortalOffset.X, sidecar.PortalOffset.Y, sidecar.PortalOffset.Z));
                TrapController.InitializeClientStationsFromSidecar(sidecar, origin);
                ApplyCourseBiomeEnvironment(sidecar.CourseName);
                if (!GUIManager.IsHeadless())
                {
                    SpawnLokiTricksterPedestals(sidecar, origin);
                    if (effectivePlacement == DeathrunPlacementKind.CoastalFjordViaduct)
                    {
                        SpawnCoastalViaductNorseArchBanners(sidecar, origin);
                        SpawnCoastalViaductCliffCrags(sidecar, origin);
                    }
                }
            }
            else if (sidecar.Mode == DeathrunGameMode.DraugrSiege)
            {
                Vector3 extractPos = origin + new Vector3(sidecar.ExtractionOffset.X, sidecar.ExtractionOffset.Y, sidecar.ExtractionOffset.Z);
                Vector3 cratePos = origin + new Vector3(-2.8f, 1.0f, 1.8f);
                if (DeathrunGroundedMath.IsOpenWorldAnySiegeCourseName(sidecar.CourseName))
                {
                    extractPos = SnapPropToSurfaceOrGround(extractPos, 0f);
                    cratePos = SnapPropToSurfaceOrGround(cratePos, 0f);
                }
                else if (origin.y < DeathrunGroundedMath.SkyAltitudeThresholdY)
                {
                    DeathrunGroundedLocator.HideOverlappingWorldFoliage(origin);
                }

                RefreshSiegeApproachPortals(sidecar, origin, effectivePlacement, updateSidecarOffsets: false);
                SpawnValkyrieExtractionPortal(extractPos);
                SpawnArsenalResupplyCrate(cratePos);
                ApplyCourseBiomeEnvironment(sidecar.CourseName);
                if (!GUIManager.IsHeadless())
                {
                    SpawnClientSiegeDiegeticVisuals(sidecar, origin, effectivePlacement);
                }
            }
            else if (sidecar.Mode == DeathrunGameMode.KnockbackDerby ||
                     (int)sidecar.Mode == 3 ||
                     (int)sidecar.Mode == 4)
            {
                ApplyCourseBiomeEnvironment(sidecar.CourseName);
                if (!GUIManager.IsHeadless())
                {
                    if (effectivePlacement == DeathrunPlacementKind.CoastalBayColiseum)
                    {
                        SpawnCoastalColiseumNorseArchBanners(sidecar, origin);
                    }

                    if (IsGlacierFloeSpleefActive(sidecar))
                    {
                        SpawnGlacierIcebergPerimeterRing(sidecar, origin);
                    }
                }
            }
        }

        public static void ClearClientCourseInteractables()
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                TrapController.ClearTraps();
                ResetDynamicCourseOrigin();
            }

            DeathrunGroundedLocator.RestoreHiddenWorldFoliage();
            ClearLocalSceneObjects();
            ClearDerbyTracking();
        }

        // --------------------------------------------------------------------
        // Finale Duel Arenas & CatapultBasketDuel (DR-5)
        // --------------------------------------------------------------------

        public static void SpawnFinaleArenaServer(
            DeathrunFinaleMode mode,
            out Vector3 runnerPos,
            out Vector3 lokiPos)
        {
            SpawnFinaleArenaServer(mode, out runnerPos, out lokiPos, 0L, 0L);
        }

        public static void SpawnFinaleArenaServer(
            DeathrunFinaleMode mode,
            out Vector3 runnerPos,
            out Vector3 lokiPos,
            long runnerPeerUid,
            long lokiPeerUid)
        {
            Vector3 origin = CourseOrigin;
            Vec3Data finaleCenterData = DeathrunGroundedMath.ComputeFinaleArenaCenter(
                new Vec3Data(origin.x, origin.y, origin.z));
            Vector3 finaleCenter = new Vector3(finaleCenterData.X, finaleCenterData.Y, finaleCenterData.Z);
            runnerPos = finaleCenter + new Vector3(0f, 1.5f, -10f);
            lokiPos = finaleCenter + new Vector3(0f, 1.5f, 10f);

            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            int instanceId = ActiveCourseInstanceId > 0 ? ActiveCourseInstanceId : _nextCourseInstanceId++;

            // Anchor coastal Finale arenas with stone/blackmarble sea-tower piers straight down into Y=20m seabed
            if (origin.y < DeathrunGroundedMath.SkyAltitudeThresholdY)
            {
                DeathrunGroundedLocator.SpawnFinaleSeaTowerPiersServer(
                    finaleCenter,
                    mode,
                    ActiveCourse != null ? ActiveCourse.CourseName : string.Empty,
                    instanceId,
                    (prefab, pos, rot, instId) =>
                    {
                        SpawnCoursePieceServer(prefab, pos, rot, instId, out ZDOID id);
                        if (!id.IsNone())
                        {
                            ActiveCourseZdoIds.Add(id);
                        }

                        return id;
                    });
            }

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
                    // Twin widened 10m x 10m (5x5 2m tiles) elevated platforms tagged dr_catapult_duel = true
                    SpawnFinalePad(finaleCenter + new Vector3(0f, 0f, -14f), 4, "grausten_floor_2x2", instanceId, tagCatapultDuel: true);
                    SpawnFinalePad(finaleCenter + new Vector3(0f, 0f, 14f), 4, "grausten_floor_2x2", instanceId, tagCatapultDuel: true);

                    SpawnDuelCatapult(
                        finaleCenter + new Vector3(0f, 0.8f, -12.5f),
                        Quaternion.identity,
                        runnerPeerUid);
                    SpawnDuelCatapult(
                        finaleCenter + new Vector3(0f, 0.8f, 12.5f),
                        Quaternion.Euler(0f, 180f, 0f),
                        lokiPeerUid);

                    runnerPos = finaleCenter + new Vector3(0f, 1.6f, -16.5f);
                    lokiPos = finaleCenter + new Vector3(0f, 1.6f, 16.5f);
                    break;
                }

                case DeathrunFinaleMode.InstagibArbalest:
                {
                    // Arena floor with staggered low-cover stone pillars
                    SpawnFinalePad(finaleCenter, 6, "stone_floor", instanceId, tagCatapultDuel: false);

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

                case DeathrunFinaleMode.AsksvinSkyJoust:
                {
                    // Open, un-walled 6m x 36m floating sky jousting causeway — zero perimeter walls
                    for (int x = -2; x <= 2; x += 2)
                    {
                        for (int z = -16; z <= 16; z += 2)
                        {
                            SpawnCoursePieceServer(
                                "grausten_floor_2x2",
                                finaleCenter + new Vector3(x, 0f, z),
                                Quaternion.identity,
                                instanceId,
                                out ZDOID zdoId);
                            if (!zdoId.IsNone())
                            {
                                ActiveCourseZdoIds.Add(zdoId);
                            }
                        }
                    }

                    runnerPos = finaleCenter + new Vector3(0f, 1.5f, -14f);
                    lokiPos = finaleCenter + new Vector3(0f, 1.5f, 14f);
                    break;
                }

                case DeathrunFinaleMode.VikingKnifePit:
                default:
                {
                    // Compact octagon timber & marble melee pit
                    SpawnFinalePad(finaleCenter, 4, "wood_floor", instanceId, tagCatapultDuel: false);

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

            SkyArenaPathfindingPatches.PokeArenaNavMesh(finaleCenter);
        }

        public static void SpawnDuelCatapult(Vector3 pos, Quaternion rot, long duelistPeerUid = 0L)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZNetScene.instance == null)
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

            int instanceId = ActiveCourseInstanceId > 0 ? ActiveCourseInstanceId : _nextCourseInstanceId;

            Catapult catapult = obj.GetComponent<Catapult>();
            if (catapult != null)
            {
                catapult.m_launchForce = Mathf.Max(catapult.m_launchForce, 28f);
                catapult.m_defaultIncludeAndListExclude = true;
            }

            ZNetView nview = obj.GetComponent<ZNetView>();
            if (nview != null)
            {
                ZDO zdo = nview.GetZDO();
                if (zdo != null && zdo.IsValid())
                {
                    zdo.Persistent = false;
                    // Anchor catapult legs down (ZDOVars.s_state = 1) so duelists can load & fire smoothly.
                    zdo.Set(ZDOVars.s_state, 1);
                    zdo.Set(DeathrunZdoKeys.CoursePiece, true);
                    zdo.Set(DeathrunZdoKeys.CourseInstanceId, instanceId);
                    zdo.Set(DeathrunZdoKeys.CatapultDuel, true);
                    if (duelistPeerUid != 0L)
                    {
                        zdo.SetOwner(duelistPeerUid);
                    }

                    ActiveCourseZdoIds.Add(zdo.m_uid);
                }
            }
        }

        // --------------------------------------------------------------------
        // DR-4 Zero-ZDO Deterministic 363-Tile Derby Grid (1.5x Flush Scale)
        // --------------------------------------------------------------------

        public static void SpawnDerbyGridServer(DerbyGridSimulation sim)
        {
            SpawnDerbyGridLocalDeterministic(sim, CourseOrigin);
        }

        public static void SpawnDerbyGridLocalDeterministic(DerbyGridSimulation sim, Vector3 origin)
        {
            if (sim == null || ZNetScene.instance == null)
            {
                return;
            }

            ClearDerbyTracking();
            _lastDerbyOrigin = origin;

            _derbyGridRoot = new GameObject("Deathrun_DerbyGridRoot");
            _derbyGridRoot.transform.position = origin;

            bool isGlacierSpleef = IsGlacierFloeSpleefActive();
            bool isWaterLevelGlacierSpleef = (isGlacierSpleef || sim.IsGlacierArchipelago) &&
                                             DeathrunGroundedMath.IsWaterLevelGlacierSpleefOriginY(origin.y);
            bool useArchipelagoPoses = sim.IsGlacierArchipelago || isWaterLevelGlacierSpleef;
            bool useCustomGlacierFloes = (isGlacierSpleef || sim.IsGlacierArchipelago) && !GUIManager.IsHeadless();
            float tileSpacing = isGlacierSpleef
                ? GlacierFloeTileSpacing
                : DerbyGridSimulation.DefaultTileSpacing;

            GameObject ashstonePrefab = (isGlacierSpleef || sim.IsGlacierArchipelago)
                ? null
                : (ResolveCoursePrefab("Piece_grausten_floor_2x2")
                   ?? ResolveCoursePrefab("stone_floor_2x2")
                   ?? ResolveCoursePrefab("wood_floor"));
            GameObject icePrefab = ResolveCoursePrefab("stone_floor_2x2")
                ?? ResolveCoursePrefab("stone_floor")
                ?? ResolveCoursePrefab("wood_floor");

            if (!useCustomGlacierFloes && ashstonePrefab == null && icePrefab == null)
            {
                return;
            }

            Transform staging = EnsureStagingHolder();
            float halfRow = (sim.Rows - 1) * 0.5f;
            float halfCol = (sim.Cols - 1) * 0.5f;

            bool prevForceDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                IReadOnlyList<DerbyGridCell> cells = sim.AllCells;
                for (int i = 0; i < cells.Count; i++)
                {
                    DerbyGridCell cell = cells[i];
                    if (cell == null || cell.IsDestroyed)
                    {
                        continue;
                    }

                    // In coastal water-level Glacier Spleef (topTierY = 30.95m), lower tiers sit deep underwater
                    // beneath the arctic plunge kill floor — only spawn the playable Tier 0 archipelago ice floes!
                    if (isWaterLevelGlacierSpleef && cell.Tier > 0)
                    {
                        continue;
                    }

                    Vector3 worldPos;
                    Quaternion worldRot;
                    Vector3 floeScale = Vector3.one;
                    int variantIndex = 0;

                    if (useArchipelagoPoses)
                    {
                        GlacierArchipelagoMath.ComputeGlacierFloePose(
                            cell.Tier,
                            cell.Row,
                            cell.Col,
                            origin,
                            out worldPos,
                            out float yawDeg,
                            out floeScale,
                            out variantIndex);
                        worldRot = Quaternion.Euler(0f, yawDeg, 0f);
                    }
                    else
                    {
                        ComputeDerbyTileTransform(
                            cell.Tier,
                            cell.Row,
                            cell.Col,
                            sim.Tiers,
                            halfRow,
                            halfCol,
                            origin,
                            tileSpacing,
                            isGlacierSpleef,
                            out worldPos,
                            out worldRot);
                        variantIndex = Math.Abs((cell.Tier * 7) + (cell.Row * 13) + (cell.Col * 19)) %
                                       GlacierArchipelagoMath.FloeVariantCount;
                    }

                    GameObject tileObj = null;
                    if (useCustomGlacierFloes)
                    {
                        tileObj = DeathrunCustomModelBuilder.CreateGlacierFloeTileInstance(
                            _derbyGridRoot.transform,
                            worldPos,
                            worldRot,
                            variantIndex,
                            floeScale,
                            addCollider: true);
                    }

                    if (tileObj == null)
                    {
                        GameObject chosenPrefab = (isGlacierSpleef || sim.IsGlacierArchipelago)
                            ? icePrefab
                            : (cell.IsAshstone ? (ashstonePrefab ?? icePrefab) : (icePrefab ?? ashstonePrefab));
                        if (chosenPrefab == null)
                        {
                            continue;
                        }

                        tileObj = InstantiateZeroZdoTileCore(
                            chosenPrefab,
                            worldPos,
                            worldRot,
                            isGlacierSpleef || sim.IsGlacierArchipelago,
                            staging,
                            _derbyGridRoot.transform);
                    }

                    if (tileObj != null)
                    {
                        int key = PackDerbyTileKey(cell.Tier, cell.Row, cell.Col);
                        DerbyTileObjects[key] = tileObj;
                    }
                }
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevForceDisable;
            }

            SkyArenaPathfindingPatches.PokeArenaNavMesh(origin);
        }

        public static void ApplyDerbyIntactBitmaskClient(byte[] mask)
        {
            if (mask == null || mask.Length < 46)
            {
                return;
            }

            const int tiers = DerbyGridSimulation.DefaultTiers;
            const int rows = DerbyGridSimulation.DefaultRows;
            const int cols = DerbyGridSimulation.DefaultCols;

            for (int t = 0; t < tiers; t++)
            {
                for (int r = 0; r < rows; r++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        int idx = ((t * rows) + r) * cols + c;
                        int byteIdx = idx >> 3;
                        int bitMask = 1 << (idx & 7);
                        bool intact = (mask[byteIdx] & bitMask) != 0;

                        int key = PackDerbyTileKey(t, r, c);
                        if (!intact)
                        {
                            if (DerbyTileObjects.TryGetValue(key, out GameObject obj))
                            {
                                DerbyTileObjects.Remove(key);
                                if (obj != null)
                                {
                                    UnityEngine.Object.Destroy(obj);
                                }
                            }
                        }
                        else if ((!DerbyTileObjects.TryGetValue(key, out GameObject existing) || existing == null) &&
                                 _derbyGridRoot != null &&
                                 ZNetScene.instance != null)
                        {
                            SpawnSingleDerbyTileLocal(t, r, c, _lastDerbyOrigin);
                        }
                    }
                }
            }
        }

        public static bool TryGetDerbyTileObjectByCellIndex(int cellIndex, out GameObject tileObj)
        {
            tileObj = null;
            const int tiers = 3;
            const int rows = 11;
            const int cols = 11;
            const int totalCells = tiers * rows * cols;
            if (cellIndex < 0 || cellIndex >= totalCells)
            {
                return false;
            }

            int perTier = rows * cols;
            int tier = cellIndex / perTier;
            int rem = cellIndex % perTier;
            int row = rem / cols;
            int col = rem % cols;
            return DerbyTileObjects.TryGetValue(PackDerbyTileKey(tier, row, col), out tileObj) && tileObj != null;
        }

        public static void DestroyDerbyTileVisualLocal(int tier, int row, int col)
        {
            int key = PackDerbyTileKey(tier, row, col);
            if (DerbyTileObjects.TryGetValue(key, out GameObject obj))
            {
                DerbyTileObjects.Remove(key);
                if (obj != null)
                {
                    UnityEngine.Object.Destroy(obj);
                }
            }
        }

        public static void DestroyDerbyTileVisualServer(int tier, int row, int col)
        {
            int key = PackDerbyTileKey(tier, row, col);

            if (ZNet.instance != null && ZNet.instance.IsServer() && DerbyTileZdos.TryGetValue(key, out ZDOID zdoId))
            {
                DerbyTileZdos.Remove(key);
                DestroyZdoByIdServer(zdoId);
            }

            DestroyDerbyTileVisualLocal(tier, row, col);
        }

        public static void SpawnDerbyPowerupPickupServer(DerbyGridCell cell)
        {
            if (cell == null || !cell.Powerup.HasValue)
            {
                return;
            }

            SpawnDerbyPowerupVisualLocal(
                cell.Powerup.Value,
                cell.Tier,
                cell.Row,
                cell.Col,
                new Vector3(cell.WorldX, cell.WorldY, cell.WorldZ));
        }

        public static void SpawnDerbyPowerupVisualLocal(
            DerbyPowerupType powerupType,
            int tier,
            int row,
            int col,
            Vector3 tileWorldPos)
        {
            int key = PackDerbyTileKey(tier, row, col);
            if (DerbyPowerupObjects.TryGetValue(key, out GameObject existing) && existing != null)
            {
                UnityEngine.Object.Destroy(existing);
            }

            Color powerupColor = GetPowerupColor(powerupType);
            string[] powerupPrefabs;
            switch (powerupType)
            {
                case DerbyPowerupType.ExtraBomb:
                    powerupPrefabs = new[] { "SurtlingCore", "Ruby", "Crystal" };
                    break;
                case DerbyPowerupType.BlastRange:
                    powerupPrefabs = new[] { "Ruby", "SurtlingCore", "Crystal" };
                    break;
                case DerbyPowerupType.SkateSpeed:
                    powerupPrefabs = new[] { "Crystal", "Ruby", "SurtlingCore" };
                    break;
                default:
                    powerupPrefabs = new[] { "SurtlingCore", "Ruby", "Crystal" };
                    break;
            }

            GameObject orb = SpawnZeroZdoValheimProp(
                powerupPrefabs,
                new Vector3(tileWorldPos.x, tileWorldPos.y + 1.15f, tileWorldPos.z),
                Quaternion.identity,
                new Vector3(1.65f, 1.65f, 1.65f),
                "Deathrun_DerbyPowerup_" + key,
                parent: null,
                stripColliders: false,
                checkObjectDbItems: true,
                pointLightColor: powerupColor,
                lightRange: 5.5f,
                lightIntensity: 2.15f,
                lightLocalOffset: Vector3.zero,
                addFallbackBeaconParticles: true,
                addFallbackCollider: true,
                fallbackColliderRadius: 0.48f);

            if (orb != null)
            {
                DerbyPowerupPickup pickup = orb.AddComponent<DerbyPowerupPickup>();
                pickup.Configure(powerupType, tier, row, col);
                DerbyPowerupObjects[key] = orb;
                ActiveLocalObjects.Add(orb);
            }
        }

        public static void SetExtractionPortalOpen(bool isOpen)
        {
            if (_activeExtractionPortal != null)
            {
                _activeExtractionPortal.IsExtractionOpen = isOpen;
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

        // --------------------------------------------------------------------
        // Cleanup & Orphan Sweeper
        // --------------------------------------------------------------------

        public static int CleanupAllCourseZdosServer()
        {
            TrapController.ClearTraps();
            DeathrunGroundedLocator.RestoreHiddenWorldFoliage();
            ClearLocalSceneObjects();
            ClearDerbyTracking();
            ResetDynamicCourseOrigin();

            int destroyed = 0;
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null)
            {
                ActiveCourseZdoIds.Clear();
                ActiveCourse = null;
                ActiveCourseInstanceId = 0;
                return 0;
            }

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
                if (DestroyNetworkedZdoSafe(toDestroy[i]))
                {
                    destroyed++;
                }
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
                if (DestroyNetworkedZdoSafe(toDestroy[i]))
                {
                    swept++;
                }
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
            if (EnvMan.instance != null)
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

            GameObject prefab = ResolveCoursePrefab(prefabName);
            if (prefab == null)
            {
                return null;
            }

            Transform staging = EnsureStagingHolder();
            GameObject clone = null;
            bool prevForceDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = UnityEngine.Object.Instantiate(prefab, pos, rot, staging);
                if (clone != null)
                {
                    StripNetworkAndStructureComponents(clone);
                    clone.transform.SetParent(null, true);
                    clone.SetActive(true);
                }
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevForceDisable;
            }

            return clone;
        }

        // --------------------------------------------------------------------
        // Private Helpers
        // --------------------------------------------------------------------

        private static Transform EnsureStagingHolder()
        {
            if (_stagingHolder == null)
            {
                _stagingHolder = new GameObject("ValheimDeathrun_InactiveStagingHolder");
                _stagingHolder.hideFlags = HideFlags.HideAndDontSave;
                _stagingHolder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_stagingHolder);
            }
            else if (_stagingHolder.activeSelf)
            {
                _stagingHolder.SetActive(false);
            }

            return _stagingHolder.transform;
        }

        private static void StripNetworkAndStructureComponents(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            // Strip components that require ZNetView, Rigidbody, or world simulation BEFORE destroying
            // ZNetView / Rigidbody so zero-ZDO Valheim prefabs never log "Missing nview" or leak ZDOs.
            RandomMaterialValues[] randMatVals = root.GetComponentsInChildren<RandomMaterialValues>(true);
            for (int i = 0; i < randMatVals.Length; i++)
            {
                if (randMatVals[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(randMatVals[i]);
                }
            }

            EffectArea[] effectAreas = root.GetComponentsInChildren<EffectArea>(true);
            for (int i = 0; i < effectAreas.Length; i++)
            {
                if (effectAreas[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(effectAreas[i]);
                }
            }

            MaterialVariation[] matVars = root.GetComponentsInChildren<MaterialVariation>(true);
            for (int i = 0; i < matVars.Length; i++)
            {
                if (matVars[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(matVars[i]);
                }
            }

            StaticPhysics[] staticPhysics = root.GetComponentsInChildren<StaticPhysics>(true);
            for (int i = 0; i < staticPhysics.Length; i++)
            {
                if (staticPhysics[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(staticPhysics[i]);
                }
            }

            Floating[] floaters = root.GetComponentsInChildren<Floating>(true);
            for (int i = 0; i < floaters.Length; i++)
            {
                if (floaters[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(floaters[i]);
                }
            }

            CinderSpawner[] cinderSpawners = root.GetComponentsInChildren<CinderSpawner>(true);
            for (int i = 0; i < cinderSpawners.Length; i++)
            {
                if (cinderSpawners[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(cinderSpawners[i]);
                }
            }

            Fireplace[] fireplaces = root.GetComponentsInChildren<Fireplace>(true);
            for (int i = 0; i < fireplaces.Length; i++)
            {
                Fireplace fp = fireplaces[i];
                if (fp != null)
                {
                    if (fp.m_enabledObject != null)
                    {
                        fp.m_enabledObject.SetActive(true);
                    }

                    UnityEngine.Object.DestroyImmediate(fp);
                }
            }

            SmokeSpawner[] smokeSpawners = root.GetComponentsInChildren<SmokeSpawner>(true);
            for (int i = 0; i < smokeSpawners.Length; i++)
            {
                if (smokeSpawners[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(smokeSpawners[i]);
                }
            }

            ParticleMist[] particleMists = root.GetComponentsInChildren<ParticleMist>(true);
            for (int i = 0; i < particleMists.Length; i++)
            {
                if (particleMists[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(particleMists[i]);
                }
            }

            StationExtension[] stationExts = root.GetComponentsInChildren<StationExtension>(true);
            for (int i = 0; i < stationExts.Length; i++)
            {
                if (stationExts[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(stationExts[i]);
                }
            }

            RuneStone[] runeStones = root.GetComponentsInChildren<RuneStone>(true);
            for (int i = 0; i < runeStones.Length; i++)
            {
                if (runeStones[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(runeStones[i]);
                }
            }

            PrivateArea[] privateAreas = root.GetComponentsInChildren<PrivateArea>(true);
            for (int i = 0; i < privateAreas.Length; i++)
            {
                if (privateAreas[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(privateAreas[i]);
                }
            }

            TeleportWorld[] teleports = root.GetComponentsInChildren<TeleportWorld>(true);
            for (int i = 0; i < teleports.Length; i++)
            {
                if (teleports[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(teleports[i]);
                }
            }

            Container[] containers = root.GetComponentsInChildren<Container>(true);
            for (int i = 0; i < containers.Length; i++)
            {
                if (containers[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(containers[i]);
                }
            }

            ItemDrop[] itemDrops = root.GetComponentsInChildren<ItemDrop>(true);
            for (int i = 0; i < itemDrops.Length; i++)
            {
                if (itemDrops[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(itemDrops[i]);
                }
            }

            TimedDestruction[] timedDestructions = root.GetComponentsInChildren<TimedDestruction>(true);
            for (int i = 0; i < timedDestructions.Length; i++)
            {
                if (timedDestructions[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(timedDestructions[i]);
                }
            }

            Destructible[] destructibles = root.GetComponentsInChildren<Destructible>(true);
            for (int i = 0; i < destructibles.Length; i++)
            {
                if (destructibles[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(destructibles[i]);
                }
            }

            MineRock[] mineRocks = root.GetComponentsInChildren<MineRock>(true);
            for (int i = 0; i < mineRocks.Length; i++)
            {
                if (mineRocks[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(mineRocks[i]);
                }
            }

            MineRock5[] mineRocks5 = root.GetComponentsInChildren<MineRock5>(true);
            for (int i = 0; i < mineRocks5.Length; i++)
            {
                if (mineRocks5[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(mineRocks5[i]);
                }
            }

            // Reverse dependency order: WearNTear -> Piece -> ZSyncTransform -> ZNetView -> Rigidbody
            WearNTear[] wnts = root.GetComponentsInChildren<WearNTear>(true);
            for (int i = 0; i < wnts.Length; i++)
            {
                if (wnts[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(wnts[i]);
                }
            }

            Piece[] pieces = root.GetComponentsInChildren<Piece>(true);
            for (int i = 0; i < pieces.Length; i++)
            {
                if (pieces[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(pieces[i]);
                }
            }

            ZSyncTransform[] syncs = root.GetComponentsInChildren<ZSyncTransform>(true);
            for (int i = 0; i < syncs.Length; i++)
            {
                if (syncs[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(syncs[i]);
                }
            }

            ZNetView[] nviews = root.GetComponentsInChildren<ZNetView>(true);
            for (int i = 0; i < nviews.Length; i++)
            {
                if (nviews[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(nviews[i]);
                }
            }

            Rigidbody[] rigidbodies = root.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < rigidbodies.Length; i++)
            {
                if (rigidbodies[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(rigidbodies[i]);
                }
            }
        }

        /// <summary>
        /// Strips all network, structure, gameplay, fireplace, and physics/collision components
        /// from zero-ZDO client decorative visuals BEFORE reparenting/activating under the scene.
        /// Guarantees zero "Missing nview", zero EffectArea buffs, zero smoke/ZDO leaks, and zero player snagging.
        /// </summary>
        private static void StripDiegeticVisualComponents(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            RandomMaterialValues[] randMatVals = root.GetComponentsInChildren<RandomMaterialValues>(true);
            for (int i = 0; i < randMatVals.Length; i++)
            {
                if (randMatVals[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(randMatVals[i]);
                }
            }

            MaterialVariation[] matVars = root.GetComponentsInChildren<MaterialVariation>(true);
            for (int i = 0; i < matVars.Length; i++)
            {
                if (matVars[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(matVars[i]);
                }
            }

            EffectArea[] effectAreas = root.GetComponentsInChildren<EffectArea>(true);
            for (int i = 0; i < effectAreas.Length; i++)
            {
                if (effectAreas[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(effectAreas[i]);
                }
            }

            CinderSpawner[] cinderSpawners = root.GetComponentsInChildren<CinderSpawner>(true);
            for (int i = 0; i < cinderSpawners.Length; i++)
            {
                if (cinderSpawners[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(cinderSpawners[i]);
                }
            }

            Fireplace[] fireplaces = root.GetComponentsInChildren<Fireplace>(true);
            for (int i = 0; i < fireplaces.Length; i++)
            {
                Fireplace fp = fireplaces[i];
                if (fp != null)
                {
                    if (fp.m_enabledObject != null)
                    {
                        fp.m_enabledObject.SetActive(true);
                    }

                    UnityEngine.Object.DestroyImmediate(fp);
                }
            }

            SmokeSpawner[] smokeSpawners = root.GetComponentsInChildren<SmokeSpawner>(true);
            for (int i = 0; i < smokeSpawners.Length; i++)
            {
                if (smokeSpawners[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(smokeSpawners[i]);
                }
            }

            ParticleMist[] particleMists = root.GetComponentsInChildren<ParticleMist>(true);
            for (int i = 0; i < particleMists.Length; i++)
            {
                if (particleMists[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(particleMists[i]);
                }
            }

            StationExtension[] stationExts = root.GetComponentsInChildren<StationExtension>(true);
            for (int i = 0; i < stationExts.Length; i++)
            {
                if (stationExts[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(stationExts[i]);
                }
            }

            RuneStone[] runeStones = root.GetComponentsInChildren<RuneStone>(true);
            for (int i = 0; i < runeStones.Length; i++)
            {
                if (runeStones[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(runeStones[i]);
                }
            }

            PrivateArea[] privateAreas = root.GetComponentsInChildren<PrivateArea>(true);
            for (int i = 0; i < privateAreas.Length; i++)
            {
                if (privateAreas[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(privateAreas[i]);
                }
            }

            TeleportWorld[] teleports = root.GetComponentsInChildren<TeleportWorld>(true);
            for (int i = 0; i < teleports.Length; i++)
            {
                if (teleports[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(teleports[i]);
                }
            }

            Container[] containers = root.GetComponentsInChildren<Container>(true);
            for (int i = 0; i < containers.Length; i++)
            {
                if (containers[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(containers[i]);
                }
            }

            ItemDrop[] itemDrops = root.GetComponentsInChildren<ItemDrop>(true);
            for (int i = 0; i < itemDrops.Length; i++)
            {
                if (itemDrops[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(itemDrops[i]);
                }
            }

            TimedDestruction[] timedDestructions = root.GetComponentsInChildren<TimedDestruction>(true);
            for (int i = 0; i < timedDestructions.Length; i++)
            {
                if (timedDestructions[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(timedDestructions[i]);
                }
            }

            Floating[] floaters = root.GetComponentsInChildren<Floating>(true);
            for (int i = 0; i < floaters.Length; i++)
            {
                if (floaters[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(floaters[i]);
                }
            }

            StaticPhysics[] staticPhysics = root.GetComponentsInChildren<StaticPhysics>(true);
            for (int i = 0; i < staticPhysics.Length; i++)
            {
                if (staticPhysics[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(staticPhysics[i]);
                }
            }

            Destructible[] destructibles = root.GetComponentsInChildren<Destructible>(true);
            for (int i = 0; i < destructibles.Length; i++)
            {
                if (destructibles[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(destructibles[i]);
                }
            }

            MineRock[] mineRocks = root.GetComponentsInChildren<MineRock>(true);
            for (int i = 0; i < mineRocks.Length; i++)
            {
                if (mineRocks[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(mineRocks[i]);
                }
            }

            MineRock5[] mineRocks5 = root.GetComponentsInChildren<MineRock5>(true);
            for (int i = 0; i < mineRocks5.Length; i++)
            {
                if (mineRocks5[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(mineRocks5[i]);
                }
            }

            WearNTear[] wnts = root.GetComponentsInChildren<WearNTear>(true);
            for (int i = 0; i < wnts.Length; i++)
            {
                if (wnts[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(wnts[i]);
                }
            }

            Piece[] pieces = root.GetComponentsInChildren<Piece>(true);
            for (int i = 0; i < pieces.Length; i++)
            {
                if (pieces[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(pieces[i]);
                }
            }

            ZSyncTransform[] syncs = root.GetComponentsInChildren<ZSyncTransform>(true);
            for (int i = 0; i < syncs.Length; i++)
            {
                if (syncs[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(syncs[i]);
                }
            }

            ZNetView[] nviews = root.GetComponentsInChildren<ZNetView>(true);
            for (int i = 0; i < nviews.Length; i++)
            {
                if (nviews[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(nviews[i]);
                }
            }

            Rigidbody[] rigidbodies = root.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < rigidbodies.Length; i++)
            {
                if (rigidbodies[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(rigidbodies[i]);
                }
            }

            Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(colliders[i]);
                }
            }
        }

        private static GameObject ResolveValheimPropPrefab(string[] candidatePrefabs, bool checkObjectDbItems)
        {
            if (candidatePrefabs == null)
            {
                return null;
            }

            for (int i = 0; i < candidatePrefabs.Length; i++)
            {
                string name = candidatePrefabs[i];
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                string trimmed = name.Trim();
                if (checkObjectDbItems && ObjectDB.instance != null)
                {
                    GameObject itemPrefab = ObjectDB.instance.GetItemPrefab(trimmed);
                    if (itemPrefab != null)
                    {
                        return itemPrefab;
                    }
                }

                GameObject scenePrefab = ResolveCoursePrefab(trimmed);
                if (scenePrefab != null)
                {
                    return scenePrefab;
                }
            }

            return null;
        }

        private static GameObject SpawnZeroZdoValheimProp(
            string[] candidatePrefabs,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3 localScale,
            string objectName,
            Transform parent = null,
            bool stripColliders = false,
            bool checkObjectDbItems = false,
            Color? pointLightColor = null,
            float lightRange = 6.5f,
            float lightIntensity = 1.6f,
            Vector3? lightLocalOffset = null,
            bool addFallbackBeaconParticles = false,
            bool addFallbackCollider = false,
            float fallbackColliderRadius = 0.65f)
        {
            GameObject prefab = ResolveValheimPropPrefab(candidatePrefabs, checkObjectDbItems);
            GameObject obj = null;

            if (prefab != null)
            {
                Transform staging = EnsureStagingHolder();
                bool prevForceDisable = ZNetView.m_forceDisableInit;
                ZNetView.m_forceDisableInit = true;
                try
                {
                    obj = UnityEngine.Object.Instantiate(prefab, worldPos, worldRot, staging);
                    if (obj != null)
                    {
                        if (stripColliders)
                        {
                            StripDiegeticVisualComponents(obj);
                        }
                        else
                        {
                            StripNetworkAndStructureComponents(obj);
                        }

                        obj.name = string.IsNullOrWhiteSpace(objectName) ? prefab.name : objectName;
                        obj.transform.SetParent(parent, true);
                        obj.transform.position = worldPos;
                        obj.transform.rotation = worldRot;
                        obj.transform.localScale = localScale;
                        obj.SetActive(true);
                    }
                }
                finally
                {
                    ZNetView.m_forceDisableInit = prevForceDisable;
                }

                if (obj != null && !stripColliders && addFallbackCollider && obj.GetComponentInChildren<Collider>(true) == null)
                {
                    SphereCollider col = obj.AddComponent<SphereCollider>();
                    col.radius = Mathf.Max(0.25f, fallbackColliderRadius);
                    col.center = new Vector3(0f, col.radius, 0f);
                }
            }
            else
            {
                // Fallback when prefab isn't loaded: empty GameObject + Light + ParticleSystem (zero primitive meshes)
                obj = new GameObject(string.IsNullOrWhiteSpace(objectName) ? "Deathrun_ZeroZdoProp" : objectName);
                obj.transform.SetParent(parent, false);
                obj.transform.position = worldPos;
                obj.transform.rotation = worldRot;

                if (!stripColliders && addFallbackCollider)
                {
                    SphereCollider col = obj.AddComponent<SphereCollider>();
                    col.radius = Mathf.Max(0.25f, fallbackColliderRadius);
                    col.center = new Vector3(0f, col.radius * 0.65f, 0f);
                }

                if (!GUIManager.IsHeadless() && addFallbackBeaconParticles)
                {
                    AttachFallbackBeaconParticles(obj, pointLightColor ?? new Color(0.95f, 0.82f, 0.35f), 0.32f);
                }
            }

            if (obj != null && !GUIManager.IsHeadless() && pointLightColor.HasValue)
            {
                var lightObj = new GameObject(obj.name + "_Light");
                lightObj.transform.SetParent(obj.transform, false);
                lightObj.transform.localPosition = lightLocalOffset ?? new Vector3(0f, 1.25f, 0f);
                Light light = lightObj.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = pointLightColor.Value;
                light.range = lightRange;
                light.intensity = lightIntensity;
                light.shadows = LightShadows.None;
            }

            return obj;
        }

        private static void AttachFallbackBeaconParticles(GameObject host, Color color, float radius)
        {
            if (GUIManager.IsHeadless() || host == null)
            {
                return;
            }

            var fxObj = new GameObject(host.name + "_BeaconFx");
            fxObj.transform.SetParent(host.transform, false);
            fxObj.transform.localPosition = Vector3.zero;

            ParticleSystem ps = fxObj.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = ps.main;
            main.loop = true;
            main.startLifetime = 0.85f;
            main.startSpeed = 0.65f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(color.r, color.g, color.b, 0.95f),
                new Color(color.r * 0.7f, color.g * 0.7f, color.b * 0.7f, 0.75f));
            main.maxParticles = 48;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(14f);

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = Mathf.Max(0.12f, radius);

            ParticleSystemRenderer psr = fxObj.GetComponent<ParticleSystemRenderer>();
            if (psr != null)
            {
                if (_fallbackParticleMaterial == null)
                {
                    Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
                    if (shader != null)
                    {
                        _fallbackParticleMaterial = new Material(shader);
                        _fallbackParticleMaterial.hideFlags = HideFlags.HideAndDontSave;
                        _fallbackParticleMaterial.color = Color.white;
                    }
                }

                if (_fallbackParticleMaterial != null)
                {
                    psr.sharedMaterial = _fallbackParticleMaterial;
                }

                psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }
        }

        private static bool IsBlueprintFloorPrefab(string prefabName)
        {
            return !string.IsNullOrWhiteSpace(prefabName) && BlueprintFloorPrefabs.Contains(prefabName.Trim());
        }

        private static bool IsOutdoorNonStructuralYardProp(string prefabName)
        {
            if (string.IsNullOrWhiteSpace(prefabName))
            {
                return false;
            }

            string trimmed = prefabName.Trim();
            return trimmed.StartsWith("piece_brazier", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("piece_groundtorch", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("piece_dvergr_lantern", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("piece_banner", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("forge_ext", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("wood_dragon", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("piece_chest", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("RuneStone", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "CargoCrate", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "guard_stone", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasBlueprintFloorBeneath(List<BlueprintPieceRow> floorRows, BlueprintPieceRow prop)
        {
            if (floorRows == null || prop == null)
            {
                return false;
            }

            for (int i = 0; i < floorRows.Count; i++)
            {
                BlueprintPieceRow f = floorRows[i];
                float dx = f.PosX - prop.PosX;
                float dz = f.PosZ - prop.PosZ;
                if (((dx * dx) + (dz * dz)) <= (2.15f * 2.15f) &&
                    f.PosY <= prop.PosY + 0.5f &&
                    f.PosY >= prop.PosY - 2.2f)
                {
                    return true;
                }
            }

            return false;
        }

        private static Vector3 SnapPropToSurfaceOrGround(
            Vector3 pos,
            float yOffset = 0f,
            float rayUpMeters = 2.6f,
            float rayDownMeters = 10.0f,
            bool allowTerrainFallback = true)
        {
            Vector3 rayOrigin = new Vector3(pos.x, pos.y + rayUpMeters, pos.z);
            int hitCount = Physics.RaycastNonAlloc(rayOrigin, Vector3.down, PropSnapHitScratch, rayUpMeters + rayDownMeters);
            bool foundSurface = false;
            float bestSurfaceY = float.MinValue;
            float maxAllowedY = pos.y + 1.55f;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = PropSnapHitScratch[i];
                Collider col = hit.collider;
                if (col == null || col.isTrigger)
                {
                    continue;
                }

                if (col.GetComponentInParent<Character>() != null)
                {
                    continue;
                }

                if (hit.normal.y < 0.45f)
                {
                    continue;
                }

                if (hit.point.y > maxAllowedY)
                {
                    continue;
                }

                if (!foundSurface || hit.point.y > bestSurfaceY)
                {
                    foundSurface = true;
                    bestSurfaceY = hit.point.y;
                }
            }

            if (foundSurface)
            {
                return new Vector3(pos.x, bestSurfaceY + yOffset, pos.z);
            }

            if (allowTerrainFallback && pos.y < DeathrunGroundedMath.SkyAltitudeThresholdY)
            {
                return SnapToGroundIfAvailable(pos, yOffset);
            }

            return pos;
        }

        private static Vector3 ResolveWallClearYardPosition(Vector3 candidatePos, Vector3 centerPos, float clearRadius = 0.65f)
        {
            Vector3 current = candidatePos;
            Vector3 toCenter = centerPos - current;
            toCenter.y = 0f;
            Vector3 stepDir = toCenter.sqrMagnitude > 0.001f ? toCenter.normalized : Vector3.forward;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                Vector3 probe = current + new Vector3(0f, 0.95f, 0f);
                int hits = Physics.OverlapSphereNonAlloc(probe, clearRadius, PropWallOverlapScratch);
                bool blockedByWall = false;

                for (int i = 0; i < hits; i++)
                {
                    Collider col = PropWallOverlapScratch[i];
                    if (col == null || col.isTrigger)
                    {
                        continue;
                    }

                    if (col.GetComponentInParent<Heightmap>() != null ||
                        col.GetComponentInParent<Character>() != null)
                    {
                        continue;
                    }

                    // Ignore floor slabs beneath the prop's base
                    if (col.bounds.max.y <= current.y + 0.35f)
                    {
                        continue;
                    }

                    if (col.GetComponentInParent<Piece>() != null ||
                        col.GetComponentInParent<WearNTear>() != null)
                    {
                        blockedByWall = true;
                        break;
                    }
                }

                if (!blockedByWall)
                {
                    break;
                }

                current = SnapPropToSurfaceOrGround(current + (stepDir * 0.75f), 0f);
            }

            return current;
        }

        private static Transform EnsureDiegeticDecorRoot(Vector3 origin)
        {
            if (_diegeticDecorRoot == null)
            {
                _diegeticDecorRoot = new GameObject("Deathrun_DiegeticDecorRoot");
                _diegeticDecorRoot.transform.position = origin;
                ActiveLocalObjects.Add(_diegeticDecorRoot);
            }

            return _diegeticDecorRoot.transform;
        }

        private static GameObject ResolveDiegeticPrefab(params string[] candidateNames)
        {
            if (ZNetScene.instance == null || candidateNames == null)
            {
                return null;
            }

            for (int i = 0; i < candidateNames.Length; i++)
            {
                string name = candidateNames[i];
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                GameObject prefab = ResolveCoursePrefab(name);
                if (prefab != null)
                {
                    return prefab;
                }
            }

            return null;
        }

        private static GameObject SpawnZeroZdoDiegeticVisualCore(
            string[] candidatePrefabs,
            Vector3 pos,
            Quaternion rot,
            Vector3 localScale,
            Transform decorParent)
        {
            if (GUIManager.IsHeadless() || ZNetScene.instance == null)
            {
                return null;
            }

            GameObject prefab = ResolveDiegeticPrefab(candidatePrefabs);
            if (prefab == null)
            {
                return null;
            }

            Transform staging = EnsureStagingHolder();
            GameObject clone = null;
            bool prevForceDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = UnityEngine.Object.Instantiate(prefab, pos, rot, staging);
                if (clone != null)
                {
                    StripDiegeticVisualComponents(clone);
                    clone.transform.SetParent(decorParent, true);
                    clone.transform.localScale = localScale;
                    clone.SetActive(true);
                }
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevForceDisable;
            }

            return clone;
        }

        private static void RefreshSiegeApproachPortals(
            CourseSidecarData sidecar,
            Vector3 origin,
            DeathrunPlacementKind placementKind,
            bool updateSidecarOffsets)
        {
            ActiveSiegeApproachPortals.Clear();
            if (sidecar == null || sidecar.Mode != DeathrunGameMode.DraugrSiege)
            {
                return;
            }

            bool isGroundedOrOpenWorld =
                placementKind == DeathrunPlacementKind.OpenWorldHere ||
                placementKind == DeathrunPlacementKind.GroundedLand ||
                DeathrunGroundedMath.IsOpenWorldAnySiegeCourseName(sidecar.CourseName);

            if (!isGroundedOrOpenWorld || origin.y >= DeathrunGroundedMath.SkyAltitudeThresholdY)
            {
                return;
            }

            List<Vector3> resolved = DeathrunGroundedLocator.ResolveDryLandSiegeApproachPortals(
                origin,
                DeathrunGroundedMath.SiegeApproachDefaultRadiusMeters);

            for (int i = 0; i < resolved.Count; i++)
            {
                ActiveSiegeApproachPortals.Add(resolved[i]);
            }

            if (updateSidecarOffsets && ActiveSiegeApproachPortals.Count > 0)
            {
                sidecar.SiegeSpawnPoints.Clear();
                for (int i = 0; i < ActiveSiegeApproachPortals.Count; i++)
                {
                    Vector3 p = ActiveSiegeApproachPortals[i];
                    sidecar.SiegeSpawnPoints.Add(new Vec3Data(
                        p.x - origin.x,
                        (p.y + 0.35f) - origin.y,
                        p.z - origin.z));
                }
            }
        }

        private static void SpawnClientSiegeDiegeticVisuals(
            CourseSidecarData sidecar,
            Vector3 origin,
            DeathrunPlacementKind placementKind)
        {
            if (GUIManager.IsHeadless() || sidecar == null || sidecar.Mode != DeathrunGameMode.DraugrSiege)
            {
                return;
            }

            Transform root = EnsureDiegeticDecorRoot(origin);

            // 1. Eerie green Draugr Approach Runestones at each resolved dry-land approach portal
            string[] runestonePrefabs = { "RuneStone_Swamp", "RuneStone_Draugr", "guard_stone", "RuneStone", "stone_pillar" };
            string[] fallbackRunestonePrefabs = { "guard_stone", "RuneStone", "stone_pillar" };
            string[] draugrFlamePrefabs = { "piece_groundtorch_green", "piece_groundtorch_blue", "piece_dvergr_lantern" };

            for (int i = 0; i < ActiveSiegeApproachPortals.Count; i++)
            {
                Vector3 portalPos = SnapPropToSurfaceOrGround(ActiveSiegeApproachPortals[i], 0f);
                portalPos = ResolveWallClearYardPosition(portalPos, origin, 0.70f);
                Vector3 toCenter = origin - portalPos;
                toCenter.y = 0f;
                Quaternion facingCenter = toCenter.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(toCenter.normalized, Vector3.up)
                    : Quaternion.identity;

                GameObject stone = SpawnZeroZdoDiegeticVisualCore(
                    runestonePrefabs,
                    portalPos,
                    facingCenter,
                    new Vector3(1.1f, 1.15f, 1.1f),
                    root);

                if (stone == null)
                {
                    SpawnZeroZdoValheimProp(
                        fallbackRunestonePrefabs,
                        portalPos,
                        facingCenter,
                        new Vector3(1.1f, 1.15f, 1.1f),
                        "Deathrun_DraugrRunestone_" + i,
                        parent: root,
                        stripColliders: true,
                        checkObjectDbItems: false,
                        pointLightColor: new Color(0.22f, 0.96f, 0.42f),
                        lightRange: 10.0f,
                        lightIntensity: 1.65f,
                        lightLocalOffset: new Vector3(0f, 1.8f, 0f),
                        addFallbackBeaconParticles: true);
                }

                Vector3 flankRight = facingCenter * Vector3.right;
                Vector3 flamePos = SnapPropToSurfaceOrGround(portalPos + (flankRight * 0.95f), 0f);
                flamePos = ResolveWallClearYardPosition(flamePos, origin, 0.45f);
                SpawnZeroZdoDiegeticVisualCore(
                    draugrFlamePrefabs,
                    flamePos,
                    facingCenter,
                    Vector3.one,
                    root);

                AttachDiegeticPointLight(
                    "Deathrun_DraugrRunestoneLight_" + i,
                    portalPos + new Vector3(0f, 2.25f, 0f),
                    new Color(0.22f, 0.96f, 0.42f),
                    range: 11.5f,
                    intensity: 1.75f,
                    root);
            }

            // 2. Monumental Custom 3D Valkyrie Hearth-Aegis War Pyre centerpiece
            //    Placed 3.4m forward of defender spawn (0, 1, 0) for dramatic night-siege focal framing
            //    with safe clearance (zero spawn fire damage!) and roaring warm flame + azure shield shimmer.
            bool isGroundedSiege = placementKind == DeathrunPlacementKind.OpenWorldHere ||
                                   placementKind == DeathrunPlacementKind.GroundedLand ||
                                   DeathrunGroundedMath.IsOpenWorldAnySiegeCourseName(sidecar.CourseName) ||
                                   origin.y < DeathrunGroundedMath.SkyAltitudeThresholdY;
            Vector3 hearthCenter = isGroundedSiege ? SnapPropToSurfaceOrGround(origin, 0f) : origin;

            Vector3 pyrePos = hearthCenter + new Vector3(0f, 0.05f, 3.4f);
            if (isGroundedSiege)
            {
                pyrePos = ResolveWallClearYardPosition(SnapPropToSurfaceOrGround(pyrePos, 0.02f), hearthCenter, 0.65f);
            }

            DeathrunCustomModelBuilder.CreateSiegeAegisPyreInstance(
                root,
                pyrePos,
                Quaternion.Euler(0f, 180f, 0f),
                new Vector3(1.15f, 1.15f, 1.15f),
                "Deathrun_SiegeAegisPyre_Centerpiece");
        }

        private static void SpawnCoastalViaductNorseArchBanners(CourseSidecarData sidecar, Vector3 origin)
        {
            if (GUIManager.IsHeadless() || sidecar == null)
            {
                return;
            }

            Transform root = EnsureDiegeticDecorRoot(origin);
            string courseName = sidecar.CourseName ?? string.Empty;
            bool isBifrostViaduct = string.Equals(courseName, "BifrostRun", StringComparison.OrdinalIgnoreCase);

            // BifrostRun: mount 3 monumental custom 3D Viking Guillotine Pendulum Axe Arches spanning the
            // stone viaduct roadway cleanly (visual collider-free) and zero candy-cane banner / dragon clutter!
            if (isBifrostViaduct)
            {
                float[] guillotineZs = { -34f, -14f, 6f };
                for (int i = 0; i < guillotineZs.Length; i++)
                {
                    Vector3 archPos = origin + new Vector3(0f, 0.12f, guillotineZs[i]);
                    DeathrunCustomModelBuilder.CreatePendulumAxeArchInstance(
                        root,
                        archPos,
                        Quaternion.identity,
                        new Vector3(1.22f, 1.25f, 1.22f),
                        "Deathrun_PendulumAxeArch_" + i);
                }

                string[] bifrostTorches = { "piece_dvergr_lantern", "piece_groundtorch" };
                float[] courtyardZs = { -44f, 44f };
                for (int zIdx = 0; zIdx < courtyardZs.Length; zIdx++)
                {
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Vector3 sconcePos = SnapPropToSurfaceOrGround(
                            origin + new Vector3(side * 2.65f, 0.85f, courtyardZs[zIdx]),
                            0f,
                            allowTerrainFallback: false);
                        SpawnZeroZdoDiegeticVisualCore(
                            bifrostTorches,
                            sconcePos,
                            Quaternion.identity,
                            Vector3.one,
                            root);
                    }
                }

                return;
            }

            ResolveThemeArchPrefabs(courseName, out string[] bannerPrefabs, out string[] torchPrefabs);
            string[] dragonPrefabs = { "wood_dragon1", "piece_banner01" };

            // Frame the Start Arch (Z = -48) and Finish Arch (Z = +48) pillars at X = +-3
            float[] archZs = { -48f, 48f };
            for (int zIdx = 0; zIdx < archZs.Length; zIdx++)
            {
                float z = archZs[zIdx];
                bool isStart = z < 0f;
                float inwardZ = isStart ? (z + 0.62f) : (z - 0.62f);
                float bannerYaw = isStart ? 0f : 180f;
                float sconceZ = isStart ? (z + 4.0f) : (z - 4.0f);

                for (int side = -1; side <= 1; side += 2)
                {
                    float x = side * 3.0f;

                    // Hanging Norse banner on pillar face facing the viaduct deck
                    SpawnZeroZdoDiegeticVisualCore(
                        bannerPrefabs,
                        origin + new Vector3(x, 3.45f, inwardZ),
                        Quaternion.Euler(0f, bannerYaw, 0f),
                        Vector3.one,
                        root);

                    // Carved Norse dragon ornament crowning outer arch pillar edge
                    float dragonYaw = isStart
                        ? (side < 0 ? -35f : 35f)
                        : (side < 0 ? -145f : 145f);
                    SpawnZeroZdoDiegeticVisualCore(
                        dragonPrefabs,
                        origin + new Vector3(x + (side * 0.25f), 4.3f, z),
                        Quaternion.Euler(0f, dragonYaw, 0f),
                        new Vector3(0.9f, 0.9f, 0.9f),
                        root);

                    // Flanking Norse torch sconce snapped flush onto the start & finish courtyard deck
                    Vector3 sconcePos = SnapPropToSurfaceOrGround(
                        origin + new Vector3(side * 2.65f, 0.85f, sconceZ),
                        0f,
                        allowTerrainFallback: false);
                    SpawnZeroZdoDiegeticVisualCore(
                        torchPrefabs,
                        sconcePos,
                        Quaternion.identity,
                        Vector3.one,
                        root);
                }
            }
        }

        /// <summary>
        /// Dresses coastal fjord viaduct flanks and start/finish abutments with natural zero-ZDO
        /// Valheim stone cliff crags so the viaduct feels organically anchored into Nordic cliffs.
        /// </summary>
        private static void SpawnCoastalViaductCliffCrags(CourseSidecarData sidecar, Vector3 origin)
        {
            if (GUIManager.IsHeadless() || sidecar == null || origin.y >= DeathrunGroundedMath.SkyAltitudeThresholdY)
            {
                return;
            }

            Transform root = EnsureDiegeticDecorRoot(origin);
            string[] coastalCragPrefabs = { "rock4_coast", "rock_4_plains", "stone_pillar" };
            string[] altCragPrefabs = { "rock_4_plains", "rock4_coast", "stone_pillar" };

            // 14 natural cliff outcrops flanking start abutment, mid-fjord viaduct piers, and finish Valhalla headland
            // Carefully positioned outside the Runner track (X in [-4..+4]), Loki parapet sightlines (X in [4..14]),
            // and the West Spectator balcony (X in [-15..-11], Z in [-5..+5]).
            Vector3[] cragOffsets =
            {
                // Start Courtyard fjord cliff shoulders (Z = -53..-47)
                new Vector3(-9.5f, -10.5f, -50.5f),
                new Vector3(9.5f, -10.0f, -51.0f),
                new Vector3(-13.5f, -13.0f, -45.0f),
                new Vector3(17.5f, -12.5f, -46.0f),
                // Mid-Viaduct West sea-stacks & cliff spurs (avoiding spectator balcony at Z=-4..+4)
                new Vector3(-12.0f, -13.5f, -31.0f),
                new Vector3(-13.5f, -14.0f, -16.0f),
                new Vector3(-12.5f, -13.5f, 16.0f),
                new Vector3(-13.0f, -13.0f, 32.0f),
                // Mid-Viaduct East outer cliff wall behind Loki's parapet (X = +18..+22)
                new Vector3(19.0f, -12.0f, -26.0f),
                new Vector3(20.5f, -13.0f, 6.0f),
                new Vector3(19.5f, -12.5f, 30.0f),
                // Valhalla Finish Bastion Nordic headland crags (Z = +48..+56)
                new Vector3(-10.0f, -10.0f, 50.5f),
                new Vector3(10.5f, -10.5f, 51.0f),
                new Vector3(0.0f, -11.5f, 56.5f)
            };

            for (int i = 0; i < cragOffsets.Length; i++)
            {
                Vector3 rel = cragOffsets[i];
                Vector3 pos = origin + rel;
                float yaw = ((i * 53f) + 17f) % 360f;
                float pitch = ((i % 3) - 1) * 4.5f;
                float roll = (((i + 1) % 3) - 1) * 4.0f;
                float sx = 1.25f + ((i % 4) * 0.22f);
                float sy = 1.45f + ((i % 3) * 0.35f);
                float sz = 1.20f + (((i + 2) % 4) * 0.20f);

                SpawnZeroZdoValheimProp(
                    (i % 2 == 0) ? coastalCragPrefabs : altCragPrefabs,
                    pos,
                    Quaternion.Euler(pitch, yaw, roll),
                    new Vector3(sx, sy, sz),
                    "Deathrun_ViaductCliffCrag_" + i,
                    parent: root,
                    stripColliders: true);
            }
        }

        /// <summary>
        /// Builds 4 sturdy square weathered stone-masonry watchtower pedestals on the ocean edge
        /// (radius ~19.5m at +-13.8m X/Z) for water-level Glacier Spleef, stacked cleanly from seabed
        /// Y=24m up to Y=33.4m with a flush 2.4m x 2.4m stone cornice cap — replacing legacy thin stilts.
        /// </summary>
        private static int SpawnGlacierWatchtowerPlinthsServer(Vector3 origin, int instanceId)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZNetScene.instance == null)
            {
                return 0;
            }

            int spawned = 0;
            float offset = GlacierArchipelagoMath.WatchtowerRingOffset;
            float[] signs = { -1f, 1f };
            Quaternion rot0 = Quaternion.identity;
            Quaternion rot90 = Quaternion.Euler(0f, 90f, 0f);

            for (int ix = 0; ix < signs.Length; ix++)
            {
                for (int iz = 0; iz < signs.Length; iz++)
                {
                    float wx = origin.x + (signs[ix] * offset);
                    float wz = origin.z + (signs[iz] * offset);

                    // Solid central stone_pillar shaft from seabed Y=24m up to Y=32m
                    for (float y = GlacierArchipelagoMath.WatchtowerBaseY; y <= 32.01f; y += 2.0f)
                    {
                        if (SpawnTrackedCoursePiece("stone_pillar", new Vector3(wx, y, wz), rot0, instanceId))
                        {
                            spawned++;
                        }
                    }

                    // 4-sided sturdy weathered stone_wall_2x1 masonry jacket (~2.1m x 2.1m square tower)
                    // stacked cleanly from below waterline (Y=28.0m) up to cornice underside (Y=32.5m)
                    for (float y = 28.0f; y <= 32.51f; y += 1.0f)
                    {
                        if (SpawnTrackedCoursePiece("stone_wall_2x1", new Vector3(wx, y, wz - 0.85f), rot0, instanceId)) spawned++;
                        if (SpawnTrackedCoursePiece("stone_wall_2x1", new Vector3(wx, y, wz + 0.85f), rot0, instanceId)) spawned++;
                        if (SpawnTrackedCoursePiece("stone_wall_2x1", new Vector3(wx - 0.85f, y, wz), rot90, instanceId)) spawned++;
                        if (SpawnTrackedCoursePiece("stone_wall_2x1", new Vector3(wx + 0.85f, y, wz), rot90, instanceId)) spawned++;
                    }

                    // Stepped stone reef plinth base at waterline (Y=29.5m -> top ~30.0m)
                    // and overhanging 2.4m x 2.4m weathered stone cornice cap (Y=32.9m -> flat top at Y=33.4m)
                    float[] capOffsets = { -0.22f, 0.22f };
                    for (int cx = 0; cx < capOffsets.Length; cx++)
                    {
                        for (int cz = 0; cz < capOffsets.Length; cz++)
                        {
                            if (SpawnTrackedCoursePiece(
                                "stone_floor_2x2",
                                new Vector3(wx + capOffsets[cx], 29.5f, wz + capOffsets[cz]),
                                rot0,
                                instanceId))
                            {
                                spawned++;
                            }

                            if (SpawnTrackedCoursePiece(
                                "stone_floor_2x2",
                                new Vector3(wx + capOffsets[cx], 32.9f, wz + capOffsets[cz]),
                                rot0,
                                instanceId))
                            {
                                spawned++;
                            }
                        }
                    }
                }
            }

            return spawned;
        }

        private static bool SpawnTrackedCoursePiece(string prefabName, Vector3 pos, Quaternion rot, int instanceId)
        {
            GameObject pieceObj = SpawnCoursePieceServer(prefabName, pos, rot, instanceId, out ZDOID zdoId);
            if (pieceObj == null)
            {
                return false;
            }

            if (!zdoId.IsNone())
            {
                ActiveCourseZdoIds.Add(zdoId);
            }

            return true;
        }

        /// <summary>
        /// Rings the outer fjord water perimeter (R = 26m..36m) of DeepNorthShatterRink / RunicSpleef
        /// with zero-ZDO stripped natural Valheim Deep North glacier cliffs (<c>ice_rock1</c> / <c>ice1</c>)
        /// while leaving the camera corner corridor (azimuth 20..65 deg) completely unobstructed and
        /// maintaining clean horizontal clearance from all 4 watchtower pedestals.
        /// </summary>
        private static void SpawnGlacierIcebergPerimeterRing(CourseSidecarData sidecar, Vector3 origin)
        {
            if (GUIManager.IsHeadless() || sidecar == null)
            {
                return;
            }

            Transform root = EnsureDiegeticDecorRoot(origin);

            // 11 scenic perimeter azimuths strictly excluding the 20..65 deg camera corner corridor
            // so a massive iceberg never blocks the camera view into the Voronoi ice-floe bay.
            float[] ringAnglesDeg =
            {
                0f, 82f, 104f, 128f, 156f, 180f,
                204f, 232f, 260f, 294f, 332f
            };

            string[][] prefabSets =
            {
                new[] { "ice_rock1", "ice1", "rock_3" },
                new[] { "ice1", "ice_rock1", "rock_3" },
                new[] { "ice_rock1", "ice_rock2", "ice1" }
            };

            bool isCoastalWater = origin.y < DeathrunGroundedMath.SkyAltitudeThresholdY;
            bool isWaterLevelSpleef = DeathrunGroundedMath.IsWaterLevelGlacierSpleefOriginY(origin.y);
            float baseWaterY = isCoastalWater ? 29.25f : (origin.y + 20.5f);
            float towerCoord = isWaterLevelSpleef ? GlacierArchipelagoMath.WatchtowerRingOffset : 26.0f;
            float minPierClearanceSq = isWaterLevelSpleef ? (8.5f * 8.5f) : (11.0f * 11.0f);

            for (int i = 0; i < ringAnglesDeg.Length; i++)
            {
                float azDeg = ringAnglesDeg[i];
                if (azDeg >= GlacierArchipelagoMath.CameraCorridorMinAzimuthDeg &&
                    azDeg <= GlacierArchipelagoMath.CameraCorridorMaxAzimuthDeg)
                {
                    continue;
                }

                float rad = azDeg * Mathf.Deg2Rad;
                // Strictly within R = 26m..36m (27.2m..34.8m clean Deep North fjord glacier cliffs)
                float radius = 27.2f + ((i % 4) * 2.4f);
                float relX = Mathf.Cos(rad) * radius;
                float relZ = Mathf.Sin(rad) * radius;

                // Enforce clearance from all 4 watchtower pedestals
                bool tooCloseToPier = false;
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        float dx = relX - (sx * towerCoord);
                        float dz = relZ - (sz * towerCoord);
                        if (((dx * dx) + (dz * dz)) < minPierClearanceSq)
                        {
                            tooCloseToPier = true;
                            break;
                        }
                    }

                    if (tooCloseToPier)
                    {
                        break;
                    }
                }

                if (tooCloseToPier)
                {
                    continue;
                }

                float worldX = origin.x + relX;
                float worldZ = origin.z + relZ;
                float worldY = baseWaterY + (((i % 3) - 1) * 0.65f);

                float yaw = (azDeg + 90f + ((i * 29f) % 60f)) % 360f;
                float pitch = ((i % 3) - 1) * 3.5f;
                float roll = (((i + 1) % 3) - 1) * 3.0f;
                float sxScale = 1.22f + ((i % 3) * 0.24f);
                float syScale = 1.38f + ((i % 4) * 0.24f);
                float szScale = 1.18f + (((i + 1) % 3) * 0.22f);

                SpawnZeroZdoValheimProp(
                    prefabSets[i % prefabSets.Length],
                    new Vector3(worldX, worldY, worldZ),
                    Quaternion.Euler(pitch, yaw, roll),
                    new Vector3(sxScale, syScale, szScale),
                    "Deathrun_GlacierIceberg_" + i,
                    parent: root,
                    stripColliders: true);
            }

            // Crown the 4 diagonal stone watchtower pedestals with our Blender-sculpted deathrun_frost_obelisk v3!
            SpawnFrostObeliskWatchtowerCrowns(sidecar, origin);
        }

        private static void SpawnFrostObeliskWatchtowerCrowns(CourseSidecarData sidecar, Vector3 origin)
        {
            if (GUIManager.IsHeadless() || sidecar == null)
            {
                return;
            }

            Transform root = EnsureDiegeticDecorRoot(origin);
            Color frostGlow = new Color(0.28f, 0.88f, 1.0f);
            bool isWaterLevelSpleef = DeathrunGroundedMath.IsWaterLevelGlacierSpleefOriginY(origin.y);
            string[] isletPrefabs = { "ice_rock1", "ice1", "ice_rock2" };

            float[] signs = { -1f, 1f };
            int cornerIdx = 0;

            if (isWaterLevelSpleef)
            {
                // 4 Diagonal Stone Masonry Watchtower Pedestals at (+-13.8, +-13.8) (radius ~19.5m)
                // Flat stone cornice cap top sits at Y = 33.40m; obelisk base is at local Y = -0.20m ->
                // at scale 1.15x, Y = 33.60m embeds bottom cleanly 3cm into the cap with zero floating gap!
                const float obeliskScale = 1.15f;
                const float obeliskWorldY = 33.60f;
                float offset = GlacierArchipelagoMath.WatchtowerRingOffset;

                for (int ix = 0; ix < signs.Length; ix++)
                {
                    for (int iz = 0; iz < signs.Length; iz++)
                    {
                        float cx = signs[ix] * offset;
                        float cz = signs[iz] * offset;
                        Vector3 towerCenter = new Vector3(origin.x + cx, obeliskWorldY, origin.z + cz);
                        Vector3 toArena = new Vector3(-cx, 0f, -cz).normalized;
                        Vector3 outward = -toArena;
                        Vector3 tangent = new Vector3(-outward.z, 0f, outward.x);
                        Quaternion faceCenter = Quaternion.LookRotation(toArena, Vector3.up);

                        // Snowy Valheim ice_rock1 base islets hugging the masonry waterline
                        Vector3[] isletOffsets =
                        {
                            (outward * 1.85f) + (tangent * 0.95f),
                            (outward * 1.95f) - (tangent * 1.05f),
                            (tangent * 1.75f) + (outward * 0.45f)
                        };
                        for (int k = 0; k < isletOffsets.Length; k++)
                        {
                            Vector3 isletPos = new Vector3(
                                towerCenter.x + isletOffsets[k].x,
                                28.85f + (k * 0.18f),
                                towerCenter.z + isletOffsets[k].z);
                            float isletYaw = (cornerIdx * 90f) + (k * 115f);
                            float s = 0.72f + (k * 0.12f);
                            SpawnZeroZdoValheimProp(
                                isletPrefabs,
                                isletPos,
                                Quaternion.Euler(0f, isletYaw, 0f),
                                new Vector3(s * 1.15f, s * 0.85f, s * 1.10f),
                                "Deathrun_WatchtowerIceIslet_" + cornerIdx + "_" + k,
                                parent: root,
                                stripColliders: true);
                        }

                        DeathrunCustomModelBuilder.CreateFrostObeliskInstance(
                            root,
                            towerCenter,
                            faceCenter,
                            new Vector3(obeliskScale, obeliskScale, obeliskScale),
                            "Deathrun_FrostObelisk_Corner_" + cornerIdx);

                        AttachDiegeticPointLight(
                            "Deathrun_FrostObeliskCornerLight_" + cornerIdx,
                            towerCenter + new Vector3(0f, 2.15f, 0f),
                            frostGlow,
                            range: 13.5f,
                            intensity: 1.90f,
                            root);
                        cornerIdx++;
                    }
                }

                return;
            }

            // Sky-level / elevated coliseum fallback: 4 Corner Watchtower Crowns at (+-26, 26.8, +-26)
            const float skyCornerTopRelY = 26.8f;
            const float skyCornerScale = 1.65f;
            for (int ix = 0; ix < signs.Length; ix++)
            {
                for (int iz = 0; iz < signs.Length; iz++)
                {
                    float cx = signs[ix] * 26f;
                    float cz = signs[iz] * 26f;
                    Vector3 basePos = origin + new Vector3(cx, skyCornerTopRelY, cz);
                    Vector3 toArena = new Vector3(-cx, 0f, -cz).normalized;
                    Quaternion faceCenter = Quaternion.LookRotation(toArena, Vector3.up);

                    DeathrunCustomModelBuilder.CreateFrostObeliskInstance(
                        root,
                        basePos,
                        faceCenter,
                        new Vector3(skyCornerScale, skyCornerScale, skyCornerScale),
                        "Deathrun_FrostObelisk_Corner_" + cornerIdx);

                    AttachDiegeticPointLight(
                        "Deathrun_FrostObeliskCornerLight_" + cornerIdx,
                        basePos + new Vector3(0f, 2.6f, 0f),
                        frostGlow,
                        range: 13.0f,
                        intensity: 1.85f,
                        root);
                    cornerIdx++;
                }
            }

            // 4 Cardinal Buttress Crowns only when elevated above ocean water
            if (origin.y + 16.8f > DeathrunGroundedMath.OceanWaterLevelY + 0.5f)
            {
                Vector3[] cardinalTops =
                {
                    new Vector3(-26f, 16.8f, 0f),
                    new Vector3(26f, 16.8f, 0f),
                    new Vector3(0f, 16.8f, 26f),
                    new Vector3(0f, 16.8f, -26f)
                };

                for (int i = 0; i < cardinalTops.Length; i++)
                {
                    Vector3 rel = cardinalTops[i];
                    Vector3 basePos = origin + rel;
                    Vector3 toCenter = new Vector3(-rel.x, 0f, -rel.z).normalized;
                    Quaternion faceCenter = Quaternion.LookRotation(toCenter, Vector3.up);

                    DeathrunCustomModelBuilder.CreateFrostObeliskInstance(
                        root,
                        basePos,
                        faceCenter,
                        new Vector3(1.35f, 1.35f, 1.35f),
                        "Deathrun_FrostObelisk_Cardinal_" + i);

                    AttachDiegeticPointLight(
                        "Deathrun_FrostObeliskCardinalLight_" + i,
                        basePos + new Vector3(0f, 2.0f, 0f),
                        frostGlow,
                        range: 10.0f,
                        intensity: 1.45f,
                        root);
                }
            }
        }

        private static void SpawnLokiTricksterPedestals(CourseSidecarData sidecar, Vector3 origin)
        {
            if (GUIManager.IsHeadless() || sidecar == null)
            {
                return;
            }

            Transform root = EnsureDiegeticDecorRoot(origin);
            Color emeraldGlow = new Color(0.22f, 1.0f, 0.48f);
            // Local +X 3D wrought-iron pull lever rotated 180 deg around Y faces cleanly -X inward across
            // Loki's timber bridge deck toward the viaduct roadway!
            Quaternion faceViaduct = Quaternion.Euler(0f, 180f, 0f);

            // Command overlook pedestal seated flush on Loki's wood_floor deck (top ~6.08m; model base Y = -0.25m).
            // At scale 1.12x, local Y = 6.33m places the 3-step octagonal base flush at 6.05m with zero floating gap!
            Vector3 commandPos = origin + new Vector3(11.30f, 6.33f, sidecar.LokiSpawn.Z + 2.20f);
            DeathrunCustomModelBuilder.CreateLokiPedestalInstance(
                root,
                commandPos,
                faceViaduct,
                new Vector3(1.12f, 1.12f, 1.12f),
                "Deathrun_LokiPedestal_Command");

            AttachDiegeticPointLight(
                "Deathrun_LokiPedestalCommandLight",
                commandPos + new Vector3(0f, 1.35f, 0f),
                emeraldGlow,
                range: 7.5f,
                intensity: 1.35f,
                root);

            // Upgraded Loki v3 lever-arm pedestals seated flush at each trap control station along Loki's deck
            if (sidecar.Traps != null)
            {
                for (int i = 0; i < sidecar.Traps.Count; i++)
                {
                    TrapStationDef trap = sidecar.Traps[i];
                    if (trap == null)
                    {
                        continue;
                    }

                    Vector3 pedestalPos = origin + new Vector3(
                        trap.LeverOffset.X,
                        trap.LeverOffset.Y - 0.50f,
                        trap.LeverOffset.Z);

                    DeathrunCustomModelBuilder.CreateLokiPedestalInstance(
                        root,
                        pedestalPos,
                        faceViaduct,
                        Vector3.one,
                        "Deathrun_LokiPedestal_Trap_" + i);
                }
            }
        }

        private static void SpawnCoastalColiseumNorseArchBanners(CourseSidecarData sidecar, Vector3 origin)
        {
            if (GUIManager.IsHeadless() || sidecar == null)
            {
                return;
            }

            // Glacier Spleef watchtowers stand cleanly crowned with sleek custom 3D frost obelisks (zero banner clutter!)
            if (IsGlacierFloeSpleefActive(sidecar))
            {
                return;
            }

            Transform root = EnsureDiegeticDecorRoot(origin);
            string courseName = sidecar.CourseName ?? string.Empty;
            bool crownedWithFrostObelisk = false;
            ResolveThemeArchPrefabs(courseName, out string[] bannerPrefabs, out string[] torchPrefabs);
            string[] dragonPrefabs = { "wood_dragon1", "piece_banner01" };

            // 4 Corner Watchtower rim pillars at (+-26, 26, +-26)
            float[] signs = { -1f, 1f };
            for (int ix = 0; ix < signs.Length; ix++)
            {
                for (int iz = 0; iz < signs.Length; iz++)
                {
                    float cx = signs[ix] * 26f;
                    float cz = signs[iz] * 26f;
                    Vector3 towerTop = origin + new Vector3(cx, 26f, cz);
                    Vector3 toArena = new Vector3(-cx, 0f, -cz).normalized;
                    Quaternion faceCenter = Quaternion.LookRotation(toArena, Vector3.up);

                    // Inward-facing Norse war-banner draped along watchtower face
                    SpawnZeroZdoDiegeticVisualCore(
                        bannerPrefabs,
                        towerTop + (toArena * 1.05f) + new Vector3(0f, -1.1f, 0f),
                        faceCenter,
                        new Vector3(1.15f, 1.15f, 1.15f),
                        root);

                    // Carved Norse dragon head crowning the watchtower parapet (skip when custom frost obelisk crowns tower)
                    if (!crownedWithFrostObelisk)
                    {
                        SpawnZeroZdoDiegeticVisualCore(
                            dragonPrefabs,
                            towerTop + (toArena * 0.45f) + new Vector3(0f, 1.75f, 0f),
                            faceCenter,
                            new Vector3(1.05f, 1.05f, 1.05f),
                            root);
                    }
                }
            }

            // 4 Cardinal Rim Buttress Pillars at (+-26, 16, 0) and (0, 16, +-26)
            Vector3[] cardinalPillars =
            {
                new Vector3(-26f, 16f, 0f),
                new Vector3(26f, 16f, 0f),
                new Vector3(0f, 16f, 26f),
                new Vector3(0f, 16f, -26f)
            };

            for (int i = 0; i < cardinalPillars.Length; i++)
            {
                Vector3 rel = cardinalPillars[i];
                Vector3 toCenter = new Vector3(-rel.x, 0f, -rel.z).normalized;
                Quaternion faceCenter = Quaternion.LookRotation(toCenter, Vector3.up);
                Vector3 pillarPos = origin + rel;

                SpawnZeroZdoDiegeticVisualCore(
                    bannerPrefabs,
                    pillarPos + (toCenter * 1.05f) + new Vector3(0f, -0.5f, 0f),
                    faceCenter,
                    new Vector3(1.1f, 1.1f, 1.1f),
                    root);

                if (!crownedWithFrostObelisk)
                {
                    SpawnZeroZdoDiegeticVisualCore(
                        torchPrefabs,
                        pillarPos + (toCenter * 0.55f) + new Vector3(0f, 1.65f, 0f),
                        faceCenter,
                        Vector3.one,
                        root);
                }
            }
        }

        private static void ResolveThemeArchPrefabs(
            string courseName,
            out string[] bannerPrefabs,
            out string[] torchPrefabs)
        {
            if (courseName.IndexOf("Ashlands", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                bannerPrefabs = new[] { "piece_banner04", "piece_banner03", "piece_banner01" };
                torchPrefabs = new[] { "piece_brazierfloor01", "piece_groundtorch", "piece_dvergr_lantern" };
                return;
            }

            if (courseName.IndexOf("DeepNorth", StringComparison.OrdinalIgnoreCase) >= 0 ||
                courseName.IndexOf("Glacier", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                bannerPrefabs = new[] { "piece_banner06", "piece_banner02", "piece_banner03" };
                torchPrefabs = new[] { "piece_groundtorch_blue", "piece_dvergr_lantern", "piece_groundtorch" };
                return;
            }

            if (courseName.IndexOf("SunkenCrypt", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                bannerPrefabs = new[] { "piece_banner05", "piece_banner01", "piece_banner03" };
                torchPrefabs = new[] { "piece_groundtorch_green", "piece_groundtorch", "piece_dvergr_lantern" };
                return;
            }

            if (courseName.IndexOf("Mistlands", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                bannerPrefabs = new[] { "piece_banner02", "piece_banner06", "piece_banner01" };
                torchPrefabs = new[] { "piece_dvergr_lantern", "piece_groundtorch_blue", "piece_groundtorch" };
                return;
            }

            bannerPrefabs = new[] { "piece_banner03", "piece_banner04", "piece_banner02" };
            torchPrefabs = new[] { "piece_dvergr_lantern", "piece_brazierfloor01", "piece_groundtorch" };
        }

        private static void AttachDiegeticPointLight(
            string name,
            Vector3 worldPos,
            Color color,
            float range,
            float intensity,
            Transform parent)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            var lightObj = new GameObject(name);
            lightObj.transform.SetParent(parent, false);
            lightObj.transform.position = worldPos;
            Light light = lightObj.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.range = range;
            light.intensity = intensity;
            light.shadows = LightShadows.None;
        }

        private static void ComputeDerbyTileTransform(
            int tier,
            int row,
            int col,
            int totalTiers,
            float halfRow,
            float halfCol,
            Vector3 origin,
            float tileSpacing,
            bool isGlacierSpleef,
            out Vector3 worldPos,
            out Quaternion worldRot)
        {
            float baseY = origin.y + ((totalTiers - 1 - tier) * DerbyGridSimulation.DefaultTierSpacingY);
            float yJitter = 0f;
            float yawDeg = 0f;

            if (isGlacierSpleef)
            {
                int hash = unchecked((tier * 73856093) ^ (row * 19349663) ^ (col * 83492791));
                yawDeg = (hash & 3) * 90f;
                // Checkerboard micro-offset guarantees adjacent polygonal floe lips never Z-fight
                float checkerOffset = (((row + col) & 1) == 0) ? 0.015f : -0.015f;
                float norm = (((hash >> 2) & 0xFF) / 255f) * 2f - 1f;
                yJitter = checkerOffset + (norm * 0.025f);
            }

            worldPos = new Vector3(
                origin.x + ((col - halfCol) * tileSpacing),
                baseY + yJitter,
                origin.z + ((row - halfRow) * tileSpacing));
            worldRot = Quaternion.Euler(0f, yawDeg, 0f);
        }

        private static GameObject InstantiateZeroZdoTileCore(
            GameObject prefab,
            Vector3 worldPos,
            Quaternion worldRot,
            bool isGlacierSpleef,
            Transform stagingParent,
            Transform gridParent)
        {
            GameObject tileObj = UnityEngine.Object.Instantiate(prefab, worldPos, worldRot, stagingParent);
            if (tileObj == null)
            {
                return null;
            }

            StripNetworkAndStructureComponents(tileObj);
            tileObj.transform.SetParent(gridParent, true);

            bool isIceCube = prefab != null &&
                             string.Equals(prefab.name, "piece_icecube", StringComparison.OrdinalIgnoreCase);

            if (isGlacierSpleef)
            {
                // Tight 2.35m glacier floe assembly: flush edge-to-edge arctic ice sheet
                tileObj.transform.localScale = isIceCube
                    ? new Vector3(1.52f, 0.36f, 1.52f)
                    : new Vector3(1.20f, 0.45f, 1.20f);

                // If falling back to a stone/wood floor prefab, tint pale arctic glacier snow/ice
                if (!isIceCube && !GUIManager.IsHeadless())
                {
                    Renderer[] renderers = tileObj.GetComponentsInChildren<Renderer>(true);
                    Color glacierTint = new Color(0.84f, 0.94f, 1.0f, 1f);
                    for (int i = 0; i < renderers.Length; i++)
                    {
                        Renderer rend = renderers[i];
                        if (rend != null && rend.material != null)
                        {
                            rend.material.color = glacierTint;
                        }
                    }
                }
            }
            else
            {
                // Exact flush 3.0m x 3.0m coverage for 2.0m base floor tiles — zero snag seams!
                tileObj.transform.localScale = isIceCube
                    ? new Vector3(1.5f, 0.35f, 1.5f)
                    : new Vector3(1.5f, 1.0f, 1.5f);
            }

            tileObj.SetActive(true);
            return tileObj;
        }

        private static void SpawnSingleDerbyTileLocal(int tier, int row, int col, Vector3 origin)
        {
            if (ZNetScene.instance == null || _derbyGridRoot == null)
            {
                return;
            }

            bool isGlacierSpleef = IsGlacierFloeSpleefActive();
            bool isWaterLevelGlacierSpleef = isGlacierSpleef &&
                                             DeathrunGroundedMath.IsWaterLevelGlacierSpleefOriginY(origin.y);
            if (isWaterLevelGlacierSpleef)
            {
                if (tier > 0 || !GlacierArchipelagoMath.IsActiveArchipelagoCell(tier, row, col))
                {
                    return;
                }
            }

            float tileSpacing = isGlacierSpleef
                ? GlacierFloeTileSpacing
                : DerbyGridSimulation.DefaultTileSpacing;

            Vector3 worldPos;
            Quaternion worldRot;
            Vector3 floeScale = Vector3.one;
            int variantIndex = 0;

            if (isWaterLevelGlacierSpleef)
            {
                GlacierArchipelagoMath.ComputeGlacierFloePose(
                    tier,
                    row,
                    col,
                    origin,
                    out worldPos,
                    out float yawDeg,
                    out floeScale,
                    out variantIndex);
                worldRot = Quaternion.Euler(0f, yawDeg, 0f);
            }
            else
            {
                float halfRow = (DerbyGridSimulation.DefaultRows - 1) * 0.5f;
                float halfCol = (DerbyGridSimulation.DefaultCols - 1) * 0.5f;
                ComputeDerbyTileTransform(
                    tier,
                    row,
                    col,
                    DerbyGridSimulation.DefaultTiers,
                    halfRow,
                    halfCol,
                    origin,
                    tileSpacing,
                    isGlacierSpleef,
                    out worldPos,
                    out worldRot);
                variantIndex = Math.Abs((tier * 7) + (row * 13) + (col * 19)) %
                               GlacierArchipelagoMath.FloeVariantCount;
            }

            if (isGlacierSpleef && !GUIManager.IsHeadless())
            {
                GameObject floeObj = DeathrunCustomModelBuilder.CreateGlacierFloeTileInstance(
                    _derbyGridRoot.transform,
                    worldPos,
                    worldRot,
                    variantIndex,
                    floeScale,
                    addCollider: true);
                if (floeObj != null)
                {
                    DerbyTileObjects[PackDerbyTileKey(tier, row, col)] = floeObj;
                    return;
                }
            }

            string prefabName;
            if (isGlacierSpleef)
            {
                prefabName = "stone_floor_2x2";
            }
            else
            {
                bool isAshstone = ((row + col + tier) % 2) == 1;
                prefabName = isAshstone ? "Piece_grausten_floor_2x2" : "stone_floor_2x2";
            }

            GameObject prefab = ResolveCoursePrefab(prefabName)
                                ?? ResolveCoursePrefab("stone_floor_2x2")
                                ?? ResolveCoursePrefab("stone_floor")
                                ?? ResolveCoursePrefab("wood_floor");
            if (prefab == null)
            {
                return;
            }

            Transform staging = EnsureStagingHolder();
            bool prevForceDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                GameObject tileObj = InstantiateZeroZdoTileCore(
                    prefab,
                    worldPos,
                    worldRot,
                    isGlacierSpleef,
                    staging,
                    _derbyGridRoot.transform);
                if (tileObj != null)
                {
                    DerbyTileObjects[PackDerbyTileKey(tier, row, col)] = tileObj;
                }
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevForceDisable;
            }
        }

        private static GameObject SpawnCoursePieceServer(
            string prefabName,
            Vector3 pos,
            Quaternion rot,
            int instanceId,
            out ZDOID zdoId,
            bool tagCatapultDuel = false)
        {
            zdoId = ZDOID.None;
            if (string.IsNullOrWhiteSpace(prefabName) || ZNetScene.instance == null)
            {
                return null;
            }

            GameObject prefab = ResolveCoursePrefab(prefabName);
            if (prefab == null)
            {
                prefab = ResolveCoursePrefab("wood_floor");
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
                    if (tagCatapultDuel)
                    {
                        zdo.Set(DeathrunZdoKeys.CatapultDuel, true);
                    }

                    zdoId = zdo.m_uid;
                }
            }

            return obj;
        }

        private static void SpawnFinalePad(
            Vector3 center,
            int halfExtentMeters,
            string prefabName,
            int instanceId,
            bool tagCatapultDuel)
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
                        out ZDOID zdoId,
                        tagCatapultDuel);
                    if (!zdoId.IsNone())
                    {
                        ActiveCourseZdoIds.Add(zdoId);
                    }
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

            string[] grapplePrefabs = { "piece_brazier_ceiling01", "piece_groundtorch_blue", "iron_torch" };

            for (int i = 0; i < sidecar.GrappleAnchors.Count; i++)
            {
                GrappleAnchorDef def = sidecar.GrappleAnchors[i];
                if (def == null)
                {
                    continue;
                }

                Vector3 worldPos = origin + new Vector3(def.Offset.X, def.Offset.Y, def.Offset.Z);
                GameObject anchorObj = SpawnZeroZdoValheimProp(
                    grapplePrefabs,
                    worldPos,
                    Quaternion.identity,
                    new Vector3(0.85f, 0.85f, 0.85f),
                    "Deathrun_Grapple_" + (string.IsNullOrEmpty(def.AnchorId) ? i.ToString() : def.AnchorId),
                    parent: null,
                    stripColliders: true,
                    checkObjectDbItems: false,
                    pointLightColor: new Color(1.0f, 0.82f, 0.25f),
                    lightRange: 8.5f,
                    lightIntensity: 1.85f,
                    lightLocalOffset: Vector3.zero,
                    addFallbackBeaconParticles: true);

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

                if (!GUIManager.IsHeadless())
                {
                    LineRenderer line = anchorObj.AddComponent<LineRenderer>();
                    line.useWorldSpace = true;
                    line.positionCount = 2;
                    line.startWidth = 0.08f;
                    line.endWidth = 0.08f;
                    line.startColor = new Color(1.0f, 0.86f, 0.28f, 0.95f);
                    line.endColor = new Color(0.95f, 0.68f, 0.14f, 0.95f);
                    line.SetPosition(0, worldPos);
                    line.SetPosition(1, worldPos);

                    Shader ropeShader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
                    Material ropeMat = ropeShader != null ? new Material(ropeShader) : null;
                    if (ropeMat != null)
                    {
                        ropeMat.color = new Color(1.0f, 0.84f, 0.25f, 0.95f);
                        line.material = ropeMat;
                    }

                    line.enabled = false;
                    gp.m_lineRenderer = line;

                    GrappleRopeVisual ropeVisual = anchorObj.AddComponent<GrappleRopeVisual>();
                    ropeVisual.Initialize(gp, line, ropeMat);
                }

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

            string[] checkpointPrefabs = { "piece_groundtorch_blue", "guard_stone", "piece_groundtorch_green", "portal_wood" };

            for (int i = 0; i < sidecar.Checkpoints.Count; i++)
            {
                CheckpointDef cp = sidecar.Checkpoints[i];
                if (cp == null)
                {
                    continue;
                }

                Vector3 rawPos = origin + new Vector3(cp.Offset.X, cp.Offset.Y, cp.Offset.Z);
                Vector3 pos = SnapPropToSurfaceOrGround(rawPos, 0f);
                GameObject beacon = SpawnZeroZdoValheimProp(
                    checkpointPrefabs,
                    pos,
                    Quaternion.identity,
                    Vector3.one,
                    "Deathrun_Checkpoint_" + cp.CheckpointIndex,
                    parent: null,
                    stripColliders: true,
                    checkObjectDbItems: false,
                    pointLightColor: new Color(0.25f, 0.88f, 1.0f),
                    lightRange: 8.5f,
                    lightIntensity: 1.85f,
                    lightLocalOffset: new Vector3(0f, 1.8f, 0f),
                    addFallbackBeaconParticles: true);

                if (beacon != null)
                {
                    ActiveLocalObjects.Add(beacon);
                }
            }
        }

        private static void SpawnValhallaFinalePortal(Vector3 worldPos)
        {
            string[] portalPrefabs = { "portal_wood", "guard_stone", "piece_groundtorch_blue", "piece_groundtorch_green" };
            Vector3 snappedPos = SnapPropToSurfaceOrGround(worldPos, 0f);

            GameObject portalObj = SpawnZeroZdoValheimProp(
                portalPrefabs,
                snappedPos,
                Quaternion.identity,
                Vector3.one,
                "Deathrun_ValhallaFinalePortal",
                parent: null,
                stripColliders: false,
                checkObjectDbItems: false,
                pointLightColor: new Color(1.0f, 0.80f, 0.24f),
                lightRange: 10.5f,
                lightIntensity: 2.2f,
                lightLocalOffset: new Vector3(0f, 2.0f, 0f),
                addFallbackBeaconParticles: true,
                addFallbackCollider: true,
                fallbackColliderRadius: 1.35f);

            if (portalObj != null)
            {
                portalObj.AddComponent<ValhallaFinalePortal>();
                ActiveLocalObjects.Add(portalObj);
            }
        }

        private static void SpawnValkyrieExtractionPortal(Vector3 worldPos)
        {
            string[] portalPrefabs = { "portal_wood", "guard_stone", "piece_groundtorch_green", "piece_groundtorch_blue" };
            Vector3 snappedPos = SnapPropToSurfaceOrGround(worldPos, 0f);

            GameObject portalObj = SpawnZeroZdoValheimProp(
                portalPrefabs,
                snappedPos,
                Quaternion.identity,
                Vector3.one,
                "Deathrun_ValkyrieExtractionPortal",
                parent: null,
                stripColliders: false,
                checkObjectDbItems: false,
                pointLightColor: new Color(0.32f, 0.96f, 0.56f),
                lightRange: 11.0f,
                lightIntensity: 2.3f,
                lightLocalOffset: new Vector3(0f, 2.0f, 0f),
                addFallbackBeaconParticles: true,
                addFallbackCollider: true,
                fallbackColliderRadius: 1.45f);

            if (portalObj != null)
            {
                _activeExtractionPortal = portalObj.AddComponent<ValkyrieExtractionPortal>();
                _activeExtractionPortal.IsExtractionOpen = DeathrunStateMachine.CurrentPhase == DeathrunPhase.Extraction;
                ActiveLocalObjects.Add(portalObj);
            }
        }

        private static void SpawnArsenalResupplyCrate(Vector3 worldPos)
        {
            string[] cratePrefabs = { "piece_chest_wood", "piece_chest_barrel", "CargoCrate" };
            Vector3 snappedPos = SnapPropToSurfaceOrGround(worldPos, 0f);

            GameObject crateObj = SpawnZeroZdoValheimProp(
                cratePrefabs,
                snappedPos,
                Quaternion.identity,
                new Vector3(1.15f, 1.15f, 1.15f),
                "Deathrun_ArsenalResupplyCrate",
                parent: null,
                stripColliders: false,
                checkObjectDbItems: false,
                pointLightColor: new Color(1.0f, 0.74f, 0.32f),
                lightRange: 5.5f,
                lightIntensity: 1.3f,
                lightLocalOffset: new Vector3(0f, 1.15f, 0f),
                addFallbackBeaconParticles: true,
                addFallbackCollider: true,
                fallbackColliderRadius: 0.75f);

            if (crateObj != null)
            {
                crateObj.AddComponent<ArsenalResupplyCrate>();
                ActiveLocalObjects.Add(crateObj);
            }
        }

        private static void ApplyCourseBiomeEnvironment(string courseName)
        {
            if (DeathrunGroundedMath.IsOpenWorldAnySiegeCourseName(courseName) || _isOpenWorldSiegeActive)
            {
                ResetArenaEnvironment();
                return;
            }

            bool isGroundedOrCoastal = CourseOrigin.y < DeathrunGroundedMath.SkyAltitudeThresholdY;
            if (isGroundedOrCoastal)
            {
                // Preserve crisp coastal horizons and real biome vistas without dense opaque fog overrides
                if (string.Equals(courseName, "DeepNorthFrosthold", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(courseName, "DeepNorthShatterRink", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(courseName, "DeepNorthGlacierRun", StringComparison.OrdinalIgnoreCase))
                {
                    SetArenaEnvironment("Snow");
                }
                else if (string.Equals(courseName, "SunkenCryptRun", StringComparison.OrdinalIgnoreCase))
                {
                    SetArenaEnvironment("LightRain");
                }
                else
                {
                    SetArenaEnvironment("Clear");
                }

                return;
            }

            if (string.Equals(courseName, "AshlandsForgeRun", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(courseName, "AshlandsCharredBastion", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(courseName, "AshlandsMagmaDonut", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(courseName, "GlacierDerbyGrid", StringComparison.OrdinalIgnoreCase))
            {
                SetArenaEnvironment("Ashlands_ashrain");
            }
            else if (string.Equals(courseName, "DeepNorthFrosthold", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(courseName, "DeepNorthShatterRink", StringComparison.OrdinalIgnoreCase))
            {
                SetArenaEnvironment("DeepNorthSnow");
            }
            else if (string.Equals(courseName, "DeepNorthGlacierRun", StringComparison.OrdinalIgnoreCase))
            {
                SetArenaEnvironment("Snow");
            }
            else if (string.Equals(courseName, "SunkenCryptRun", StringComparison.OrdinalIgnoreCase))
            {
                SetArenaEnvironment("SwampRain");
            }
            else
            {
                SetArenaEnvironment("Clear");
            }
        }

        /// <summary>
        /// Safely destroys a networked ZDO and its live ZNetScene GameObject without ever leaving
        /// a stale null ZNetView reference in ZNetScene.instance.m_instances.
        /// </summary>
        public static bool DestroyNetworkedZdoSafe(ZDO zdo)
        {
            if (zdo == null || !zdo.IsValid() || zdo.GetPrefab() == PlayerPrefabHash)
            {
                return false;
            }

            if (ZNetScene.instance != null && ZNetScene.instance.m_instances != null)
            {
                if (ZNetScene.instance.m_instances.TryGetValue(zdo, out ZNetView nv))
                {
                    ZNetScene.instance.m_instances.Remove(zdo);
                    if (nv != null)
                    {
                        nv.ResetZDO();
                        if (nv.gameObject != null)
                        {
                            UnityEngine.Object.Destroy(nv.gameObject);
                        }
                    }
                }
            }

            if (ZDOMan.instance != null)
            {
                long myUid = ZDOMan.GetSessionID();
                if (!zdo.IsOwner())
                {
                    zdo.SetOwner(myUid);
                }

                zdo.Set(DeathrunZdoKeys.CoursePiece, false);
                zdo.Set(DeathrunZdoKeys.BarricadePiece, false);
                zdo.Set(DeathrunZdoKeys.BasaltPad, false);
                zdo.Set(DeathrunZdoKeys.CatapultDuel, false);
                zdo.Set(DeathrunZdoKeys.SiegeWard, false);
                zdo.Set(DeathrunZdoKeys.RodeoMount, false);
                zdo.Set(DeathrunZdoKeys.CourseInstanceId, 0);
                ZDOMan.instance.DestroyZDO(zdo);
                return true;
            }

            return false;
        }

        public static bool DestroyNetworkedZdoSafe(ZDOID zdoId)
        {
            if (zdoId.IsNone() || ZDOMan.instance == null)
            {
                return false;
            }

            ZDO zdo = ZDOMan.instance.GetZDO(zdoId);
            return DestroyNetworkedZdoSafe(zdo);
        }

        public static void DestroyGameObjectSafe(GameObject go)
        {
            if (go == null)
            {
                return;
            }

            ZNetView nv = go.GetComponent<ZNetView>();
            if (nv != null)
            {
                ZDO zdo = nv.GetZDO();
                if (zdo != null && zdo.IsValid())
                {
                    if (DestroyNetworkedZdoSafe(zdo))
                    {
                        return;
                    }
                }
                else if (zdo != null && ZNetScene.instance != null && ZNetScene.instance.m_instances != null)
                {
                    ZNetScene.instance.m_instances.Remove(zdo);
                    nv.ResetZDO();
                }
            }

            UnityEngine.Object.Destroy(go);
        }

        private static void DestroyZdoByIdServer(ZDOID zdoId)
        {
            DestroyNetworkedZdoSafe(zdoId);
        }

        private static void ClearLocalSceneObjects()
        {
            ActiveGrapplePoints.Clear();
            ActiveSiegeApproachPortals.Clear();
            _activeExtractionPortal = null;
            _spawnedInteractablesCourseKey = string.Empty;
            if (_diegeticDecorRoot != null)
            {
                UnityEngine.Object.Destroy(_diegeticDecorRoot);
                _diegeticDecorRoot = null;
            }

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
            foreach (KeyValuePair<int, GameObject> kv in DerbyTileObjects)
            {
                if (kv.Value != null)
                {
                    UnityEngine.Object.Destroy(kv.Value);
                }
            }

            DerbyTileObjects.Clear();

            if (_derbyGridRoot != null)
            {
                UnityEngine.Object.Destroy(_derbyGridRoot);
                _derbyGridRoot = null;
            }

            foreach (KeyValuePair<int, GameObject> kv in DerbyPowerupObjects)
            {
                if (kv.Value != null)
                {
                    UnityEngine.Object.Destroy(kv.Value);
                }
            }

            DerbyPowerupObjects.Clear();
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

        private static string BuildCourseKey(string courseName, int instanceId)
        {
            return (courseName ?? string.Empty).Trim() + "#" + instanceId;
        }

        internal static string SanitizeCourseFileKey(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return "CustomCourse";
            }

            string trimmed = raw.Trim();
            var sb = new StringBuilder(Math.Min(trimmed.Length, 48));
            for (int i = 0; i < trimmed.Length && sb.Length < 48; i++)
            {
                char c = trimmed[i];
                if ((c >= 'a' && c <= 'z') ||
                    (c >= 'A' && c <= 'Z') ||
                    (c >= '0' && c <= '9') ||
                    c == '_' ||
                    c == '-')
                {
                    sb.Append(c);
                }
                else if (c == ' ')
                {
                    sb.Append('_');
                }
            }

            string clean = sb.ToString().Trim('_', '-');
            return string.IsNullOrEmpty(clean) ? "CustomCourse" : clean;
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

        [HarmonyPatch(typeof(ZNetScene), nameof(ZNetScene.RemoveObjects), new[] { typeof(List<ZDO>), typeof(List<ZDO>) })]
        private static class DeathrunZNetScenePinPatch
        {
            private static readonly List<ZDO> StaleInstanceKeysScratch = new List<ZDO>(32);

            [HarmonyPrefix]
            private static void Prefix(ZNetScene __instance)
            {
                if (__instance == null || __instance.m_instances == null)
                {
                    return;
                }

                StaleInstanceKeysScratch.Clear();
                bool isMatchActive = DeathrunStateMachine.IsMatchActive;
                Vector3 origin = CourseOrigin;
                bool isSkyCourse = origin.y >= DeathrunGroundedMath.SkyAltitudeThresholdY;
                const float protectRadiusSq = 220f * 220f;
                byte earmark = (byte)(Time.frameCount & 255);

                foreach (KeyValuePair<ZDO, ZNetView> kv in __instance.m_instances)
                {
                    ZDO zdo = kv.Key;
                    if (zdo == null || kv.Value == null)
                    {
                        if (zdo != null)
                        {
                            StaleInstanceKeysScratch.Add(zdo);
                        }

                        continue;
                    }

                    if (!isMatchActive || !zdo.IsValid())
                    {
                        continue;
                    }

                    Vector3 pos = zdo.GetPosition();
                    float dx = pos.x - origin.x;
                    float dz = pos.z - origin.z;
                    if ((dx * dx) + (dz * dz) > protectRadiusSq)
                    {
                        continue;
                    }

                    if ((isSkyCourse && pos.y >= DeathrunConstants.OrphanSweepMinY) ||
                        zdo.GetBool(DeathrunZdoKeys.CoursePiece, false) ||
                        zdo.GetBool(DeathrunZdoKeys.BarricadePiece, false) ||
                        zdo.GetBool(DeathrunZdoKeys.BasaltPad, false) ||
                        zdo.GetBool(DeathrunZdoKeys.CatapultDuel, false) ||
                        zdo.GetBool(DeathrunZdoKeys.SiegeWard, false) ||
                        zdo.GetBool(DeathrunZdoKeys.RodeoMount, false) ||
                        zdo.GetBool(DeathrunZdoKeys.SiegeMob, false) ||
                        zdo.GetInt(DeathrunZdoKeys.CourseInstanceId, 0) != 0)
                    {
                        zdo.TempRemoveEarmark = earmark;
                    }
                }

                for (int i = 0; i < StaleInstanceKeysScratch.Count; i++)
                {
                    __instance.m_instances.Remove(StaleInstanceKeysScratch[i]);
                }

                StaleInstanceKeysScratch.Clear();
            }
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

            DeathrunStateMachine.RequestLocalValhallaPortalReached(player.transform.position);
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
            IsExtractionOpen = DeathrunStateMachine.CurrentPhase == DeathrunPhase.Extraction;
            return IsExtractionOpen
                ? "Valkyrie Bifrost Extraction\n[<color=yellow><b>E</b></color>] Extract to Valhalla!"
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

            DeathrunStateMachine.RequestLocalExtractionPortalReached(player.transform.position);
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

        private void Update()
        {
            if (_collected || GUIManager.IsHeadless())
            {
                return;
            }

            Player local = Player.m_localPlayer;
            if (local == null || local.IsDead() ||
                DeathrunStateMachine.CurrentMode != DeathrunGameMode.KnockbackDerby ||
                DeathrunStateMachine.CurrentPhase != DeathrunPhase.DerbyActive ||
                DeathrunStateMachine.LocalRole != DeathrunRole.DerbySkater)
            {
                return;
            }

            Vector3 delta = local.transform.position - transform.position;
            if ((delta.x * delta.x) + (delta.z * delta.z) <= 2.25f && Mathf.Abs(delta.y) <= 2.2f)
            {
                _collected = true;
                DeathrunStateMachine.RequestLocalDerbyPowerupClaim(Tier, Row, Col, local.transform.position);
                DeathrunCourseManager.RemoveDerbyPowerupVisual(Tier, Row, Col);
            }
        }

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || _collected || !(user is Player player))
            {
                return false;
            }

            _collected = true;
            DeathrunStateMachine.RequestLocalDerbyPowerupClaim(Tier, Row, Col, player.transform.position);
            DeathrunCourseManager.RemoveDerbyPowerupVisual(Tier, Row, Col);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
    }
}
