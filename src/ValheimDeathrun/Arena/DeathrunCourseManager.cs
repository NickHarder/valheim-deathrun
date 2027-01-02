using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Combat;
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
            // Rope material is shared and owned by DeathrunCourseManager.DisposeSharedAssets().
            _ropeMaterial = null;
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

        private static ZNetScene _cachedPrefabNetScene;
        private static readonly Dictionary<string, GameObject> ResolvedCoursePrefabCache =
            new Dictionary<string, GameObject>(64, StringComparer.Ordinal);

        private sealed class CachedBuiltInCourseEntry
        {
            public ParsedBlueprint Blueprint;
            public CourseSidecarData SidecarTemplate;
        }

        private static readonly Dictionary<string, CachedBuiltInCourseEntry> BuiltInCourseCache =
            new Dictionary<string, CachedBuiltInCourseEntry>(16, StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, string> EmbeddedResourceTextCache =
            new Dictionary<string, string>(32, StringComparer.OrdinalIgnoreCase);

        internal static GameObject ResolveCoursePrefab(string prefabName)
        {
            if (string.IsNullOrWhiteSpace(prefabName) || ZNetScene.instance == null)
            {
                return null;
            }

            if (!ReferenceEquals(_cachedPrefabNetScene, ZNetScene.instance))
            {
                _cachedPrefabNetScene = ZNetScene.instance;
                ResolvedCoursePrefabCache.Clear();
            }

            string trimmed = prefabName.Trim();
            if (ResolvedCoursePrefabCache.TryGetValue(trimmed, out GameObject cachedPrefab))
            {
                if (cachedPrefab != null)
                {
                    return cachedPrefab;
                }

                ResolvedCoursePrefabCache.Remove(trimmed);
            }

            GameObject resolved = ResolveCoursePrefabUncached(trimmed);
            if (resolved != null)
            {
                ResolvedCoursePrefabCache[trimmed] = resolved;
            }

            return resolved;
        }

        private static GameObject ResolveCoursePrefabUncached(string trimmed)
        {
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

            if (string.Equals(canonical, "piece_stakewall", StringComparison.OrdinalIgnoreCase))
            {
                return ZNetScene.instance.GetPrefab("stake_wall")
                       ?? ZNetScene.instance.GetPrefab("piece_sharpstakes")
                       ?? ZNetScene.instance.GetPrefab("wood_wall_log");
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
        private static Texture2D _fallbackParticleTexture;
        private static Material _grappleRopeMaterial;
        private static MaterialPropertyBlock _glacierTileMpb;
        private static readonly int GlacierTileColorPropId = Shader.PropertyToID("_Color");
        private static readonly int GlacierTileTintColorPropId = Shader.PropertyToID("_TintColor");
        private static ValkyrieExtractionPortal _activeExtractionPortal;

        internal static void DisposeSharedAssets()
        {
            if (_fallbackParticleMaterial != null)
            {
                UnityEngine.Object.Destroy(_fallbackParticleMaterial);
                _fallbackParticleMaterial = null;
            }

            if (_fallbackParticleTexture != null)
            {
                UnityEngine.Object.Destroy(_fallbackParticleTexture);
                _fallbackParticleTexture = null;
            }

            if (_grappleRopeMaterial != null)
            {
                UnityEngine.Object.Destroy(_grappleRopeMaterial);
                _grappleRopeMaterial = null;
            }

            if (_stagingHolder != null)
            {
                UnityEngine.Object.Destroy(_stagingHolder);
                _stagingHolder = null;
            }
        }

        public static IReadOnlyList<GrapplingPoint> ActiveGrapples => ActiveGrapplePoints;
        public static IReadOnlyList<Vector3> SiegeApproachPortals => ActiveSiegeApproachPortals;
        public static Vector3 ActiveSiegeAegisPyreWorldPos { get; private set; }
        public static bool HasActiveSiegeAegisPyre { get; private set; }

        public static Vector3 GetSiegeAegisPyreWorldPos()
        {
            if (HasActiveSiegeAegisPyre)
            {
                return ActiveSiegeAegisPyreWorldPos;
            }

            bool isMeadhall = ActiveCourse != null &&
                              string.Equals(ActiveCourse.CourseName, "MeadhallHoldout", StringComparison.OrdinalIgnoreCase);
            return CourseOrigin + (isMeadhall
                ? new Vector3(0f, 0.34f, DeathrunConstants.SiegeAegisPyreOffsetZ)
                : new Vector3(0f, 0.05f, DeathrunConstants.SiegeAegisPyreOffsetZ));
        }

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
            bool allowBuiltInCache = IsBuiltInCourseName(resolved) && !HasCustomCourseOverride(resolved);
            if (allowBuiltInCache && BuiltInCourseCache.TryGetValue(resolved, out CachedBuiltInCourseEntry cached))
            {
                blueprint = cached.Blueprint;
                sidecar = CloneSidecarData(cached.SidecarTemplate);
                return true;
            }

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

            if (allowBuiltInCache)
            {
                BuiltInCourseCache[resolved] = new CachedBuiltInCourseEntry
                {
                    Blueprint = blueprint,
                    SidecarTemplate = CloneSidecarData(sidecar)
                };
            }

            return true;
        }

        private static bool IsBuiltInCourseName(string courseName)
        {
            if (string.IsNullOrWhiteSpace(courseName))
            {
                return false;
            }

            for (int i = 0; i < BuiltInCourseNames.Length; i++)
            {
                if (string.Equals(BuiltInCourseNames[i], courseName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasCustomCourseOverride(string courseName)
        {
            if (string.IsNullOrWhiteSpace(courseName))
            {
                return false;
            }

            string sanitized = SanitizeCourseFileKey(courseName);
            if (RemoteCustomCourses.ContainsKey(courseName) || RemoteCustomCourses.ContainsKey(sanitized))
            {
                return true;
            }

            try
            {
                string customDir = CustomCoursesDirectory;
                if (Directory.Exists(customDir))
                {
                    string directBp = Path.Combine(customDir, courseName + ".blueprint");
                    string directJson = Path.Combine(customDir, courseName + ".traps.json");
                    if (File.Exists(directBp) && File.Exists(directJson))
                    {
                        return true;
                    }
                }
            }
            catch
            {
                // Ignore IO probing failures and fall through to embedded cache
            }

            return false;
        }

        private static CourseSidecarData CloneSidecarData(CourseSidecarData src)
        {
            if (src == null)
            {
                return null;
            }

            var clone = new CourseSidecarData
            {
                CourseName = src.CourseName,
                Mode = src.Mode,
                RunnerSpawn = src.RunnerSpawn,
                LokiSpawn = src.LokiSpawn,
                PortalOffset = src.PortalOffset,
                ExtractionOffset = src.ExtractionOffset,
                SpectatorOffset = src.SpectatorOffset
            };

            if (src.Traps != null)
            {
                clone.Traps = new List<TrapStationDef>(src.Traps.Count);
                for (int i = 0; i < src.Traps.Count; i++)
                {
                    TrapStationDef t = src.Traps[i];
                    if (t == null)
                    {
                        continue;
                    }

                    clone.Traps.Add(new TrapStationDef
                    {
                        TrapId = t.TrapId,
                        DisplayName = t.DisplayName,
                        Archetype = t.Archetype,
                        LeverOffset = t.LeverOffset,
                        EffectOffset = t.EffectOffset,
                        TriggerRadius = t.TriggerRadius,
                        TelegraphSec = t.TelegraphSec,
                        ActiveDurationSec = t.ActiveDurationSec,
                        CooldownSec = t.CooldownSec,
                        SingleUsePerRound = t.SingleUsePerRound,
                        UseSnowRoller = t.UseSnowRoller
                    });
                }
            }

            if (src.GrappleAnchors != null)
            {
                clone.GrappleAnchors = new List<GrappleAnchorDef>(src.GrappleAnchors.Count);
                for (int i = 0; i < src.GrappleAnchors.Count; i++)
                {
                    GrappleAnchorDef g = src.GrappleAnchors[i];
                    if (g == null)
                    {
                        continue;
                    }

                    clone.GrappleAnchors.Add(new GrappleAnchorDef
                    {
                        AnchorId = g.AnchorId,
                        Offset = g.Offset,
                        PullForce = g.PullForce,
                        MaxLength = g.MaxLength
                    });
                }
            }

            if (src.IceZones != null)
            {
                clone.IceZones = new List<IceZoneDef>(src.IceZones.Count);
                for (int i = 0; i < src.IceZones.Count; i++)
                {
                    IceZoneDef z = src.IceZones[i];
                    if (z == null)
                    {
                        continue;
                    }

                    clone.IceZones.Add(new IceZoneDef
                    {
                        CenterOffset = z.CenterOffset,
                        HalfExtents = z.HalfExtents
                    });
                }
            }

            if (src.Checkpoints != null)
            {
                clone.Checkpoints = new List<CheckpointDef>(src.Checkpoints.Count);
                for (int i = 0; i < src.Checkpoints.Count; i++)
                {
                    CheckpointDef c = src.Checkpoints[i];
                    if (c == null)
                    {
                        continue;
                    }

                    clone.Checkpoints.Add(new CheckpointDef
                    {
                        CheckpointIndex = c.CheckpointIndex,
                        Offset = c.Offset,
                        Radius = c.Radius
                    });
                }
            }

            if (src.Waypoints != null)
            {
                clone.Waypoints = new List<Vec3Data>(src.Waypoints);
            }

            if (src.SiegeSpawnPoints != null)
            {
                clone.SiegeSpawnPoints = new List<Vec3Data>(src.SiegeSpawnPoints);
            }

            return clone;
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
                bool isMeadhallHoldout = string.Equals(sidecar.CourseName, "MeadhallHoldout", StringComparison.OrdinalIgnoreCase);

                var deferredYardProps = (snapOutdoorYardProps || sidecar.Mode == DeathrunGameMode.DraugrSiege)
                    ? new List<BlueprintPieceRow>(16)
                    : null;
                var floorRows = snapOutdoorYardProps ? new List<BlueprintPieceRow>(blueprint.Pieces.Count) : null;
                var siegeGroundPoles = sidecar.Mode == DeathrunGameMode.DraugrSiege
                    ? new List<BlueprintPieceRow>(16)
                    : null;

                if (snapOutdoorYardProps || siegeGroundPoles != null)
                {
                    for (int i = 0; i < blueprint.Pieces.Count; i++)
                    {
                        BlueprintPieceRow row = blueprint.Pieces[i];
                        if (floorRows != null && IsBlueprintFloorPrefab(row.PrefabName))
                        {
                            floorRows.Add(row);
                        }

                        if (siegeGroundPoles != null && IsGroundRoofSupportPole(row))
                        {
                            siegeGroundPoles.Add(row);
                        }
                    }
                }

                for (int i = 0; i < blueprint.Pieces.Count; i++)
                {
                    BlueprintPieceRow row = blueprint.Pieces[i];
                    if (sidecar.Mode == DeathrunGameMode.DraugrSiege)
                    {
                        if (!AdjustSiegeBlueprintPieceForCleanLayout(
                            sidecar.CourseName,
                            row,
                            siegeGroundPoles,
                            out BlueprintPieceRow adjustedRow,
                            out bool deferSiegeSnap))
                        {
                            continue;
                        }

                        row = adjustedRow;
                        if (deferSiegeSnap && deferredYardProps != null)
                        {
                            deferredYardProps.Add(row);
                            continue;
                        }
                    }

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

                if (isMeadhallHoldout)
                {
                    spawnedCount += SpawnMeadhallCourtyardCurbAndDaisServer(origin, ActiveCourseInstanceId);
                }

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
            _derbyGridRoot.hideFlags = HideFlags.HideAndDontSave;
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
                        ApplyTightGlacierMosaicPose(cell.Row, cell.Col, origin, ref worldPos, ref floeScale);
                        float prevScale = cell.FloeScale > 0.01f ? cell.FloeScale : 1f;
                        cell.WorldX = worldPos.x;
                        cell.WorldY = worldPos.y;
                        cell.WorldZ = worldPos.z;
                        cell.FloeScale = floeScale.x;
                        if (cell.FloeRadius > 0.01f)
                        {
                            cell.FloeRadius *= (floeScale.x / prevScale);
                        }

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
                                if (obj != null && !DeathrunMovementAndGadgets.HasActiveSpleefCrumbler(obj))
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
                if (obj != null && !DeathrunMovementAndGadgets.HasActiveSpleefCrumbler(obj))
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
                obj.hideFlags = HideFlags.HideAndDontSave;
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
                lightObj.hideFlags = HideFlags.HideAndDontSave;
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
            fxObj.hideFlags = HideFlags.HideAndDontSave;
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
                Material softMat = EnsureSoftRadialParticleMaterial();
                if (softMat != null)
                {
                    psr.sharedMaterial = softMat;
                }

                psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }
        }

        private static Material EnsureSoftRadialParticleMaterial()
        {
            if (_fallbackParticleMaterial != null && _fallbackParticleTexture != null)
            {
                return _fallbackParticleMaterial;
            }

            if (_fallbackParticleTexture == null)
            {
                const int size = 32;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false);
                tex.name = "Deathrun_SoftRadialParticleTex";
                tex.hideFlags = HideFlags.HideAndDontSave;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;

                float half = (size - 1) * 0.5f;
                for (int y = 0; y < size; y++)
                {
                    float dy = (y - half) / half;
                    for (int x = 0; x < size; x++)
                    {
                        float dx = (x - half) / half;
                        float dist = Mathf.Sqrt((dx * dx) + (dy * dy));
                        float falloff = Mathf.Clamp01(1f - dist);
                        float alpha = falloff * falloff;
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                    }
                }

                tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                _fallbackParticleTexture = tex;
            }

            if (_fallbackParticleMaterial == null)
            {
                Shader shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                                ?? Shader.Find("Particles/Standard Unlit")
                                ?? Shader.Find("Sprites/Default")
                                ?? Shader.Find("Unlit/Color");
                if (shader != null)
                {
                    _fallbackParticleMaterial = new Material(shader);
                    _fallbackParticleMaterial.hideFlags = HideFlags.HideAndDontSave;
                    _fallbackParticleMaterial.mainTexture = _fallbackParticleTexture;
                    if (_fallbackParticleMaterial.HasProperty("_TintColor"))
                    {
                        _fallbackParticleMaterial.SetColor("_TintColor", Color.white);
                    }

                    if (_fallbackParticleMaterial.HasProperty("_Color"))
                    {
                        _fallbackParticleMaterial.color = Color.white;
                    }
                }
            }

            return _fallbackParticleMaterial;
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
                _diegeticDecorRoot.hideFlags = HideFlags.HideAndDontSave;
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
                    range: 10.5f,
                    intensity: 1.45f,
                    root);
            }

            // 2. Monumental Custom 3D Valkyrie Hearth-Aegis War Pyre centerpiece
            //    Showcased in center courtyard at Z=+2.4m across ALL 4 Siege arenas — completely clear
            //    of the Z=+4.0m center roof pillars (1.60m separation) and (0,1,0) defender spawn.
            bool isMeadhallHoldout = string.Equals(sidecar.CourseName, "MeadhallHoldout", StringComparison.OrdinalIgnoreCase);
            bool isGroundedSiege = placementKind == DeathrunPlacementKind.OpenWorldHere ||
                                   placementKind == DeathrunPlacementKind.GroundedLand ||
                                   DeathrunGroundedMath.IsOpenWorldAnySiegeCourseName(sidecar.CourseName) ||
                                   origin.y < DeathrunGroundedMath.SkyAltitudeThresholdY;
            Vector3 hearthCenter = isGroundedSiege ? SnapPropToSurfaceOrGround(origin, 0f) : origin;

            float pyreZ = DeathrunConstants.SiegeAegisPyreOffsetZ;
            Vector3 pyrePos = isMeadhallHoldout
                ? origin + new Vector3(0f, 0.34f, pyreZ)
                : hearthCenter + new Vector3(0f, 0.05f, pyreZ);
            if (isMeadhallHoldout)
            {
                // Snap cleanly onto the raised stone hearth dais top surface at (0, 0.32, 2.4)
                pyrePos = SnapPropToSurfaceOrGround(origin + new Vector3(0f, 0.65f, pyreZ), 0.01f, rayUpMeters: 1.4f, rayDownMeters: 4.0f);
            }
            else if (isGroundedSiege)
            {
                pyrePos = ResolveWallClearYardPosition(SnapPropToSurfaceOrGround(pyrePos, 0.02f), hearthCenter, 0.65f);
            }

            GameObject pyreObj = DeathrunCustomModelBuilder.CreateSiegeAegisPyreInstance(
                root,
                pyrePos,
                Quaternion.Euler(0f, 180f, 0f),
                new Vector3(1.15f, 1.15f, 1.15f),
                "Deathrun_SiegeAegisPyre_Centerpiece");

            ActiveSiegeAegisPyreWorldPos = pyrePos;
            HasActiveSiegeAegisPyre = true;

            if (pyreObj != null)
            {
                int pieceLayer = LayerMask.NameToLayer("piece");
                if (pieceLayer >= 0)
                {
                    pyreObj.layer = pieceLayer;
                }

                BoxCollider pyreCol = pyreObj.GetComponent<BoxCollider>();
                if (pyreCol == null)
                {
                    pyreCol = pyreObj.AddComponent<BoxCollider>();
                }

                pyreCol.center = new Vector3(0f, 1.15f, 0f);
                pyreCol.size = new Vector3(1.85f, 2.35f, 1.85f);

                if (pyreObj.GetComponent<SiegeAegisPyreInteractable>() == null)
                {
                    pyreObj.AddComponent<SiegeAegisPyreInteractable>();
                }
            }

            // Balanced warm hearth-fire courtyard fill (~35% softer than R6 so stone tiles retain carved texture)
            Color hearthWarmGlow = new Color(1.0f, 0.54f, 0.18f);
            AttachDiegeticPointLight(
                "Deathrun_SiegeAegisPyre_CourtyardWarmGlow",
                pyrePos + new Vector3(0f, 2.85f, -1.15f),
                hearthWarmGlow,
                range: 14.5f,
                intensity: 1.40f,
                root);

            // 3. Flanking fire-safe wrought-iron braziers framing the War Pyre and south courtyard gateway,
            //    all positioned >= 2.2m clear of every wooden roof post/pillar and Arsenal Crate.
            string[] ironBrazierPrefabs = { "piece_brazierfloor01", "piece_groundtorch", "piece_dvergr_lantern" };

            Vector3[] brazierWorldTargets = isMeadhallHoldout
                ? new[]
                {
                    pyrePos + new Vector3(-2.85f, -0.30f, 0.65f),
                    pyrePos + new Vector3(2.85f, -0.30f, 0.65f),
                    hearthCenter + new Vector3(-2.85f, 0f, -7.80f),
                    hearthCenter + new Vector3(2.85f, 0f, -7.80f)
                }
                : new[]
                {
                    pyrePos + new Vector3(-3.25f, 0f, 0.15f),
                    pyrePos + new Vector3(3.25f, 0f, 0.15f)
                };

            for (int i = 0; i < brazierWorldTargets.Length; i++)
            {
                Vector3 brazierPos = brazierWorldTargets[i];
                if (isGroundedSiege)
                {
                    brazierPos = ResolveWallClearYardPosition(
                        SnapPropToSurfaceOrGround(brazierPos, 0f),
                        hearthCenter,
                        0.45f);
                }

                GameObject brazierObj = SpawnZeroZdoDiegeticVisualCore(
                    ironBrazierPrefabs,
                    brazierPos,
                    Quaternion.identity,
                    Vector3.one,
                    root);

                if (brazierObj != null)
                {
                    brazierObj.name = "Deathrun_SiegeCourtyardBrazier_" + i;
                }

                AttachDiegeticPointLight(
                    "Deathrun_SiegeCourtyardBrazierLight_" + i,
                    brazierPos + new Vector3(0f, 1.45f, 0f),
                    hearthWarmGlow,
                    range: 10.5f,
                    intensity: 1.25f,
                    root);
            }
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
        /// Y=24m up to Y=34.4m with a crisp 2.16m x 2.16m exposed ashlar shaft, stepped 2.80m waterline
        /// stone plinth (Y=30.2m top), and overhanging 2.84m x 2.84m cantilevered stone capital ledge
        /// (flat top at Y=34.40m).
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

                    // Solid central stone_pillar shaft from seabed Y=24m up to Y=33m inside the cornice
                    for (float y = GlacierArchipelagoMath.WatchtowerBaseY; y <= 32.01f; y += 2.0f)
                    {
                        if (SpawnTrackedCoursePiece("stone_pillar", new Vector3(wx, y, wz), rot0, instanceId))
                        {
                            spawned++;
                        }
                    }

                    if (SpawnTrackedCoursePiece("stone_pillar", new Vector3(wx, 33.0f, wz), rot0, instanceId))
                    {
                        spawned++;
                    }

                    // 4-sided square weathered stone_wall_2x1 masonry shaft (2.16m x 2.16m outer face at +-1.08m)
                    // stacked cleanly from below waterline (Y=28.0m) up to cornice underside (Y=33.0m -> top 33.5m)
                    // so the full masonry column from Y=30.2m..33.4m stands 100% exposed with crisp corners.
                    for (float y = 28.0f; y <= 33.01f; y += 1.0f)
                    {
                        if (SpawnTrackedCoursePiece("stone_wall_2x1", new Vector3(wx, y, wz - 0.58f), rot0, instanceId)) spawned++;
                        if (SpawnTrackedCoursePiece("stone_wall_2x1", new Vector3(wx, y, wz + 0.58f), rot0, instanceId)) spawned++;
                        if (SpawnTrackedCoursePiece("stone_wall_2x1", new Vector3(wx - 0.58f, y, wz), rot90, instanceId)) spawned++;
                        if (SpawnTrackedCoursePiece("stone_wall_2x1", new Vector3(wx + 0.58f, y, wz), rot90, instanceId)) spawned++;
                    }

                    // Stepped 2.80m x 2.80m waterline stone plinth base (Y=29.70m -> flat top at Y=30.20m)
                    // and cantilevered 2.84m x 2.84m weathered stone capital ledge (Y=33.90m -> flat top at Y=34.40m,
                    // overhanging the 2.16m masonry shaft cleanly by 34cm on every face).
                    float[] plinthOffsets = { -0.40f, 0.40f };
                    float[] capOffsets = { -0.42f, 0.42f };
                    for (int cx = 0; cx < capOffsets.Length; cx++)
                    {
                        for (int cz = 0; cz < capOffsets.Length; cz++)
                        {
                            if (SpawnTrackedCoursePiece(
                                "stone_floor_2x2",
                                new Vector3(wx + plinthOffsets[cx], 29.70f, wz + plinthOffsets[cz]),
                                rot0,
                                instanceId))
                            {
                                spawned++;
                            }

                            if (SpawnTrackedCoursePiece(
                                "stone_floor_2x2",
                                new Vector3(wx + capOffsets[cx], 33.90f, wz + capOffsets[cz]),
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
        /// Rings the far outer fjord water perimeter (R = 44m..56m) of DeepNorthShatterRink / RunicSpleef
        /// with dramatic snow-capped arctic glacier cliff walls (<c>rock3_silver</c> / <c>ice_rock1</c> /
        /// <c>ice_rock2</c> — ZERO green Meadows grass!) framing the far-left and back-left while keeping
        /// a wide open misty arctic ocean horizon on the upper-right (azimuth 350..115 deg for water-level
        /// Glacier Spleef, 0..95 deg fallback) so ZERO cliffs block the camera, clip any ice floe, or
        /// obscure the 4 Frost-Obelisk watchtowers.
        /// </summary>
        private static void SpawnGlacierIcebergPerimeterRing(CourseSidecarData sidecar, Vector3 origin)
        {
            if (GUIManager.IsHeadless() || sidecar == null)
            {
                return;
            }

            Transform root = EnsureDiegeticDecorRoot(origin);

            // 8 dramatic clustered snow-capped arctic glacier cliff walls framing the far-left & back-left
            // strictly outside the wide 350..115 deg open arctic sea horizon vista on the upper-right.
            float[] ringAnglesDeg =
            {
                130f, 156f, 184f, 212f,
                240f, 268f, 296f, 326f
            };

            // Pure snow-capped mountain slate & glacier ice prefabs only — ZERO rock4_coast / rock_3 green moss!
            string[] arcticCliffPrefabs = { "rock3_silver", "ice_rock1", "ice_rock2" };
            string[] glacierShardPrefabs = { "ice_rock1", "ice_rock2", "ice1" };
            string[] reefSpurPrefabs = { "ice_rock2", "ice_rock1", "rock3_silver" };
            string[] rimChunkPrefabs = { "ice_rock1", "ice_rock2", "ice1" };

            bool isCoastalWater = origin.y < DeathrunGroundedMath.SkyAltitudeThresholdY;
            bool isWaterLevelSpleef = DeathrunGroundedMath.IsWaterLevelGlacierSpleefOriginY(origin.y);
            float openHorizonMaxAzimuthDeg = isWaterLevelSpleef ? 115.0f : 95.0f;
            float openHorizonWrapMinDeg = isWaterLevelSpleef ? 350.0f : 360.0f;
            float baseWaterY = isCoastalWater ? 29.0f : (origin.y + 20.5f);
            float towerCoord = isWaterLevelSpleef ? GlacierArchipelagoMath.WatchtowerRingOffset : 26.0f;
            float minPierClearanceSq = isWaterLevelSpleef ? (18.0f * 18.0f) : (14.0f * 14.0f);

            for (int i = 0; i < ringAnglesDeg.Length; i++)
            {
                float azDeg = ringAnglesDeg[i];
                if (azDeg <= openHorizonMaxAzimuthDeg || azDeg >= openHorizonWrapMinDeg)
                {
                    continue;
                }

                float rad = azDeg * Mathf.Deg2Rad;
                // Distant cliff formation ring strictly at R = 44m..56m (44.0m..55.4m)
                float radius = 44.0f + ((i % 4) * 3.8f);
                float relX = Mathf.Cos(rad) * radius;
                float relZ = Mathf.Sin(rad) * radius;

                // Enforce generous clearance from all 4 watchtower pedestals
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

                Vector3 outward = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad));
                Vector3 tangent = new Vector3(-outward.z, 0f, outward.x);
                float worldX = origin.x + relX;
                float worldZ = origin.z + relZ;
                float worldY = baseWaterY - 0.55f + (((i % 3) - 1) * 0.35f);
                float dirSign = (i % 2 == 0) ? 1f : -1f;

                // 1. Towering craggy snow-capped arctic cliff wall (scale 1.60-2.40x)
                float primaryYaw = (azDeg + 110f + ((i * 37f) % 70f)) % 360f;
                float primaryPitch = dirSign * (12f + ((i % 3) * 3.0f));
                float primaryRoll = -dirSign * (10f + (((i + 1) % 3) * 2.8f));
                float sxPrimary = 1.62f + ((i % 3) * 0.24f);
                float syPrimary = 1.78f + ((i % 4) * 0.20f);
                float szPrimary = 1.48f + (((i + 1) % 3) * 0.20f);

                SpawnZeroZdoValheimProp(
                    arcticCliffPrefabs,
                    new Vector3(worldX, worldY, worldZ),
                    Quaternion.Euler(primaryPitch, primaryYaw, primaryRoll),
                    new Vector3(sxPrimary, syPrimary, szPrimary),
                    "Deathrun_GlacierCliffSpire_" + i,
                    parent: root,
                    stripColliders: true);

                // 2. Dramatic jagged glacier ice-shard buttress wedged beside the snow-capped cliff wall (scale 1.60-2.12x)
                Vector3 shardOffset = (tangent * (dirSign * 6.8f)) + (outward * 2.4f);
                float shardYaw = (primaryYaw + 58f) % 360f;
                float shardPitch = -dirSign * (16f + ((i % 3) * 2.8f));
                float shardRoll = dirSign * (13f + ((i % 2) * 3.5f));
                SpawnZeroZdoValheimProp(
                    glacierShardPrefabs,
                    new Vector3(worldX + shardOffset.x, worldY - 0.15f, worldZ + shardOffset.z),
                    Quaternion.Euler(shardPitch, shardYaw, shardRoll),
                    new Vector3(1.24f + ((i % 2) * 0.20f), 1.64f + ((i % 3) * 0.24f), 1.14f + ((i % 2) * 0.18f)),
                    "Deathrun_GlacierIceShard_" + i,
                    parent: root,
                    stripColliders: true);

                // 3. Secondary glacier reef spur breaking the waterline on the opposite flank
                Vector3 spurOffset = (-tangent * (dirSign * 6.0f)) + (outward * 1.5f);
                SpawnZeroZdoValheimProp(
                    reefSpurPrefabs,
                    new Vector3(worldX + spurOffset.x, baseWaterY - 0.25f, worldZ + spurOffset.z),
                    Quaternion.Euler(dirSign * 14f, (primaryYaw + 145f) % 360f, -dirSign * 11f),
                    new Vector3(1.08f, 1.18f + ((i % 2) * 0.22f), 0.96f),
                    "Deathrun_GlacierReefSpur_" + i,
                    parent: root,
                    stripColliders: true);
            }

            // Subtle broken outer ring of low jagged ice_rock1 perimeter floe rim-chunks (R = 24.5..27.5m)
            // framing the cliff-side Voronoi archipelago while leaving the 350..115 deg open sea horizon & watchtowers clear.
            if (isWaterLevelSpleef)
            {
                float[] rimAnglesDeg = { 128f, 162f, 188f, 206f, 256f, 286f, 336f };
                const float minTowerDistSq = 6.2f * 6.2f;

                for (int rIdx = 0; rIdx < rimAnglesDeg.Length; rIdx++)
                {
                    float azDeg = rimAnglesDeg[rIdx];
                    if (azDeg <= openHorizonMaxAzimuthDeg || azDeg >= openHorizonWrapMinDeg)
                    {
                        continue;
                    }
                    float rad = azDeg * Mathf.Deg2Rad;
                    float rimRadius = 24.5f + ((rIdx % 3) * 1.45f);
                    float relX = Mathf.Cos(rad) * rimRadius;
                    float relZ = Mathf.Sin(rad) * rimRadius;

                    bool nearWatchtower = false;
                    for (int sx = -1; sx <= 1; sx += 2)
                    {
                        for (int sz = -1; sz <= 1; sz += 2)
                        {
                            float dx = relX - (sx * towerCoord);
                            float dz = relZ - (sz * towerCoord);
                            if (((dx * dx) + (dz * dz)) < minTowerDistSq)
                            {
                                nearWatchtower = true;
                                break;
                            }
                        }

                        if (nearWatchtower)
                        {
                            break;
                        }
                    }

                    if (nearWatchtower)
                    {
                        continue;
                    }

                    float rimY = 29.88f + ((rIdx % 3) * 0.12f);
                    float yaw = (azDeg + 35f + (rIdx * 47f)) % 360f;
                    float pitch = ((rIdx % 2 == 0) ? 1f : -1f) * (7f + ((rIdx % 3) * 2.2f));
                    float roll = ((rIdx % 2 == 0) ? -1f : 1f) * (6f + ((rIdx % 2) * 2.5f));
                    float sxz = 0.44f + ((rIdx % 3) * 0.06f);
                    float sy = 0.22f + ((rIdx % 2) * 0.06f);

                    SpawnZeroZdoValheimProp(
                        rimChunkPrefabs,
                        new Vector3(origin.x + relX, rimY, origin.z + relZ),
                        Quaternion.Euler(pitch, yaw, roll),
                        new Vector3(sxz, sy, sxz * 0.88f),
                        "Deathrun_GlacierRimChunk_" + rIdx,
                        parent: root,
                        stripColliders: true);
                }
            }

            // Crown the 4 diagonal stone watchtower pedestals with our Blender-sculpted deathrun_frost_obelisk v3!
            SpawnFrostObeliskWatchtowerCrowns(sidecar, origin);
        }

        private static void SpawnWatchtowerSeaIsletCollar(
            Transform root,
            Vector3 towerCenter,
            Vector3 outward,
            Vector3 tangent,
            int cornerIdx)
        {
            // Use flat low-profile arctic floating sea-ice slabs (ice1) rather than giant cliff-scale
            // rock3_silver / ice_rock1 boulders so the waterline collar sits strictly at or below
            // Y = 29.55..30.15m and NEVER swallows or clips the exposed Y = 30.2..34.4m square
            // weathered stone-masonry watchtower shafts or Frost Obelisk crowns.
            string[] waterlineCollarPrefabs = { "ice1", "ice_rock2" };

            // 4 low flat snow-dusted waterline plinth ledges pushed outward cleanly around the outer
            // base edge of the 2.80m stepped stone waterline plinth (leaving the inward arena-facing
            // stone masonry shaft 100% crisp and unobstructed from waterline Y=30.0m to capital Y=34.4m).
            Vector3[] rockOffsets =
            {
                (outward * 1.98f) + (tangent * 1.24f),
                (outward * 1.98f) - (tangent * 1.24f),
                (outward * 0.68f) + (tangent * 2.04f),
                (outward * 0.68f) - (tangent * 2.04f)
            };

            float[] collarYs = { 29.62f, 29.78f, 29.56f, 29.88f };
            float[] scaleXs = { 0.84f, 0.76f, 0.88f, 0.72f };
            float[] scaleYs = { 0.24f, 0.28f, 0.22f, 0.30f };
            float[] scaleZs = { 0.78f, 0.86f, 0.74f, 0.82f };

            for (int k = 0; k < rockOffsets.Length; k++)
            {
                Vector3 isletPos = new Vector3(
                    towerCenter.x + rockOffsets[k].x,
                    collarYs[k],
                    towerCenter.z + rockOffsets[k].z);
                float yaw = (cornerIdx * 90f) + (k * 83f) + 21f;
                float pitch = ((k % 2 == 0) ? 1f : -1f) * (2.5f + (k * 0.5f));
                float roll = ((k % 2 == 0) ? -1f : 1f) * (2.2f + (k * 0.4f));

                SpawnZeroZdoValheimProp(
                    waterlineCollarPrefabs,
                    isletPos,
                    Quaternion.Euler(pitch, yaw, roll),
                    new Vector3(scaleXs[k], scaleYs[k], scaleZs[k]),
                    "Deathrun_WatchtowerRockIslet_" + cornerIdx + "_" + k,
                    parent: root,
                    stripColliders: true);
            }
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

            float[] signs = { -1f, 1f };
            int cornerIdx = 0;

            if (isWaterLevelSpleef)
            {
                // 4 Diagonal Stone Masonry Watchtower Pedestals at (+-13.8, +-13.8) (radius ~19.5m)
                // Flat stone cornice cap top sits at Y = 34.40m; obelisk base is at local Y = -0.20m ->
                // at scale 1.45x (-0.29m base offset), Y = 34.66m embeds bottom cleanly 3cm into the cap
                // while the glowing cyan-rune spire rises heroically to Y ~ 38.0m!
                const float obeliskScale = 1.45f;
                const float obeliskWorldY = 34.66f;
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

                        SpawnWatchtowerSeaIsletCollar(root, towerCenter, outward, tangent, cornerIdx);

                        DeathrunCustomModelBuilder.CreateFrostObeliskInstance(
                            root,
                            towerCenter,
                            faceCenter,
                            new Vector3(obeliskScale, obeliskScale, obeliskScale),
                            "Deathrun_FrostObelisk_Corner_" + cornerIdx);

                        AttachDiegeticPointLight(
                            "Deathrun_FrostObeliskCornerLight_" + cornerIdx,
                            towerCenter + new Vector3(0f, 2.55f, 0f),
                            frostGlow,
                            range: 15.0f,
                            intensity: 2.05f,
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
            bool isBuiltInGauntlet = DeathrunConstants.IsBuiltInGauntletCourse(sidecar.CourseName);

            // Unified monumental pedestal alignment across ALL 5 widened 6.0m built-in Gauntlets at X=13.45m:
            // +X plinth edge at 14.17m gives >= 0.63m clean clearance from BifrostRun's X=14.9m rail
            // and 0.83m clearance from the pushed-out East walls on the other 4 Gauntlets, while the
            // slim west edge at 12.73m leaves >= 3.53m unobstructed sprint highway (lever tip at 12.195m).
            float commandX = isBuiltInGauntlet ? DeathrunConstants.UnifiedLokiPedestalX : 11.30f;
            float commandZ = sidecar.LokiSpawn.Z + 2.20f;
            float commandYaw = DeathrunGroundedMath.ComputePedestalYawForCourse(
                isBuiltInGauntlet,
                commandX,
                commandZ,
                sidecar.LokiSpawn);
            Quaternion commandRot = Quaternion.Euler(0f, commandYaw, 0f);
            Vector3 commandPos = origin + new Vector3(commandX, 6.33f, commandZ);
            GameObject commandPedestal = DeathrunCustomModelBuilder.CreateLokiPedestalInstance(
                root,
                commandPos,
                commandRot,
                Vector3.one,
                "Deathrun_LokiPedestal_Command");

            if (commandPedestal != null)
            {
                int pieceLayer = LayerMask.NameToLayer("piece");
                if (pieceLayer >= 0)
                {
                    commandPedestal.layer = pieceLayer;
                }

                BoxCollider cmdCol = commandPedestal.AddComponent<BoxCollider>();
                cmdCol.center = new Vector3(+0.18f, 1.05f, 0f);
                cmdCol.size = new Vector3(1.08f, 2.10f, 0.96f);

                commandPedestal.AddComponent<LokiCommandPedestalInteractable>();

                LokiPedestalVisualAnimator cmdAnim = commandPedestal.GetComponent<LokiPedestalVisualAnimator>();
                if (cmdAnim != null)
                {
                    cmdAnim.IsCommandPedestal = true;
                }
            }

            // Monumental Loki articulated lever-arm pedestals seated flush at each trap control station along Loki's deck
            if (sidecar.Traps != null)
            {
                for (int i = 0; i < sidecar.Traps.Count; i++)
                {
                    TrapStationDef trap = sidecar.Traps[i];
                    if (trap == null)
                    {
                        continue;
                    }

                    float trapPedestalX = isBuiltInGauntlet ? DeathrunConstants.UnifiedLokiPedestalX : trap.LeverOffset.X;
                    float trapPedestalZ = trap.LeverOffset.Z;
                    float trapYaw = DeathrunGroundedMath.ComputePedestalYawForCourse(
                        isBuiltInGauntlet,
                        trapPedestalX,
                        trapPedestalZ,
                        sidecar.LokiSpawn);
                    Quaternion trapRot = Quaternion.Euler(0f, trapYaw, 0f);
                    Vector3 pedestalPos = origin + new Vector3(
                        trapPedestalX,
                        trap.LeverOffset.Y - 0.50f,
                        trapPedestalZ);

                    GameObject trapPedestal = DeathrunCustomModelBuilder.CreateLokiPedestalInstance(
                        root,
                        pedestalPos,
                        trapRot,
                        Vector3.one,
                        "Deathrun_LokiPedestal_Trap_" + i);

                    if (trapPedestal != null)
                    {
                        LokiPedestalVisualAnimator trapAnim = trapPedestal.GetComponent<LokiPedestalVisualAnimator>();
                        if (trapAnim != null)
                        {
                            trapAnim.BoundTrapId = i;
                        }
                    }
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
            lightObj.hideFlags = HideFlags.HideAndDontSave;
            lightObj.transform.SetParent(parent, false);
            lightObj.transform.position = worldPos;
            Light light = lightObj.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.range = range;
            light.intensity = intensity;
            light.shadows = LightShadows.None;
        }

        /// <summary>
        /// Tightens the 26-floe Voronoi glacier archipelago into a dense interlocking fractured sea-ice
        /// mosaic (+10% to +11.1% larger floes over R3, verified 0 OBJ convex-hull overlaps, ~0.38-0.52m
        /// median dark arctic ocean cracks, and strict 1:1 convex MeshCollider alignment with >2.0m
        /// simulation spawn margin inside solid ice).
        /// </summary>
        private static void ApplyTightGlacierMosaicPose(
            int row,
            int col,
            Vector3 origin,
            ref Vector3 worldPos,
            ref Vector3 floeScale)
        {
            if (row == 5 && col == 5)
            {
                // Hero centerpiece floe scaled 1.50x (+11.1% vs R3) in XZ while preserving exact flush Y=30.95m top deck
                floeScale = new Vector3(floeScale.x * 1.50f, floeScale.y, floeScale.z * 1.50f);
                return;
            }

            float relX = worldPos.x - origin.x;
            float relZ = worldPos.z - origin.z;
            float radialDistSq = (relX * relX) + (relZ * relZ);

            if (radialDistSq < (10.0f * 10.0f))
            {
                // Inner 8-floe ring (+10.5% scale vs R3, radial 1.08x -> 0 overlaps, tight dark fracture channels)
                worldPos = new Vector3(origin.x + (relX * 1.08f), worldPos.y, origin.z + (relZ * 1.08f));
                floeScale = new Vector3(floeScale.x * 1.26f, floeScale.y, floeScale.z * 1.26f);
            }
            else
            {
                // Outer 17-floe ring (+10.0% scale vs R3, radial 1.05x -> 0 overlaps & 2.31m watchtower clearance)
                worldPos = new Vector3(origin.x + (relX * 1.05f), worldPos.y, origin.z + (relZ * 1.05f));
                floeScale = new Vector3(floeScale.x * 1.21f, floeScale.y, floeScale.z * 1.21f);
            }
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

                // If falling back to a stone/wood floor prefab, tint pale milky glacier snow/ice
                // using a reusable MaterialPropertyBlock (ZERO Renderer.material clones across 363 tiles!)
                if (!isIceCube && !GUIManager.IsHeadless())
                {
                    if (_glacierTileMpb == null)
                    {
                        _glacierTileMpb = new MaterialPropertyBlock();
                    }

                    Renderer[] renderers = tileObj.GetComponentsInChildren<Renderer>(true);
                    Color glacierTint = new Color(0.93f, 0.98f, 1.0f, 1f);
                    for (int i = 0; i < renderers.Length; i++)
                    {
                        Renderer rend = renderers[i];
                        if (rend == null)
                        {
                            continue;
                        }

                        Material shared = rend.sharedMaterial;
                        _glacierTileMpb.Clear();
                        _glacierTileMpb.SetColor(GlacierTileColorPropId, glacierTint);
                        if (shared != null && shared.HasProperty(GlacierTileTintColorPropId))
                        {
                            _glacierTileMpb.SetColor(GlacierTileTintColorPropId, glacierTint);
                        }

                        rend.SetPropertyBlock(_glacierTileMpb);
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
                ApplyTightGlacierMosaicPose(row, col, origin, ref worldPos, ref floeScale);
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

        private static Material EnsureGrappleRopeMaterial()
        {
            if (_grappleRopeMaterial != null)
            {
                return _grappleRopeMaterial;
            }

            Shader ropeShader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
            if (ropeShader == null)
            {
                return null;
            }

            _grappleRopeMaterial = new Material(ropeShader);
            _grappleRopeMaterial.name = "Deathrun_GrappleRopeMat";
            _grappleRopeMaterial.hideFlags = HideFlags.HideAndDontSave;
            _grappleRopeMaterial.color = new Color(1.0f, 0.84f, 0.25f, 0.95f);
            return _grappleRopeMaterial;
        }

        private static void SpawnGrappleAnchors(CourseSidecarData sidecar, Vector3 origin)
        {
            ActiveGrapplePoints.Clear();
            if (sidecar == null || sidecar.GrappleAnchors == null)
            {
                return;
            }

            bool isBifrostRun = string.Equals(sidecar.CourseName, "BifrostRun", StringComparison.OrdinalIgnoreCase);

            // Use canonical Valheim hanging ceiling brazier (piece_brazierceiling01) / hanging Dvergr lantern;
            // NEVER fall back to standing piece_groundtorch_blue which would float in mid-air over fjord water!
            string[] grapplePrefabs = { "piece_brazierceiling01", "piece_dvergr_lantern", "piece_brazierfloor01" };

            for (int i = 0; i < sidecar.GrappleAnchors.Count; i++)
            {
                GrappleAnchorDef def = sidecar.GrappleAnchors[i];
                if (def == null)
                {
                    continue;
                }

                Vector3 worldPos = origin + new Vector3(def.Offset.X, def.Offset.Y, def.Offset.Z);
                string anchorName = "Deathrun_Grapple_" + (string.IsNullOrEmpty(def.AnchorId) ? i.ToString() : def.AnchorId);
                GameObject anchorObj;
                if (isBifrostRun)
                {
                    // Visible overhead glowing lantern/brazier grapple hook so Runners immediately read
                    // sky grapple swing anchors along the BifrostRun viaduct.
                    string[] bifrostGrapplePrefabs = { "piece_brazierceiling01", "piece_dvergr_lantern" };
                    anchorObj = SpawnZeroZdoValheimProp(
                        bifrostGrapplePrefabs,
                        worldPos,
                        Quaternion.identity,
                        new Vector3(1.05f, 1.05f, 1.05f),
                        anchorName,
                        parent: null,
                        stripColliders: true,
                        checkObjectDbItems: false,
                        pointLightColor: new Color(1.0f, 0.82f, 0.25f),
                        lightRange: 7.5f,
                        lightIntensity: 1.25f,
                        lightLocalOffset: Vector3.zero,
                        addFallbackBeaconParticles: true);
                }
                else
                {
                    anchorObj = SpawnZeroZdoValheimProp(
                        grapplePrefabs,
                        worldPos,
                        Quaternion.identity,
                        new Vector3(0.85f, 0.85f, 0.85f),
                        anchorName,
                        parent: null,
                        stripColliders: true,
                        checkObjectDbItems: false,
                        pointLightColor: new Color(1.0f, 0.82f, 0.25f),
                        lightRange: 8.5f,
                        lightIntensity: 1.85f,
                        lightLocalOffset: Vector3.zero,
                        addFallbackBeaconParticles: true);
                }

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

                    Material ropeMat = EnsureGrappleRopeMaterial();
                    if (ropeMat != null)
                    {
                        line.sharedMaterial = ropeMat;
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

            // BifrostRun checkpoints at Z=-6 and Z=30 are already framed by grounded darkwood_gate arches
            // and stone-parapet piece_dvergr_lanterns in BifrostRun.blueprint — skip extra standing blue torches.
            if (string.Equals(sidecar.CourseName, "BifrostRun", StringComparison.OrdinalIgnoreCase))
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
                Vector3 pos = SnapPropToSurfaceOrGround(rawPos, 0f, allowTerrainFallback: false);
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
            HasActiveSiegeAegisPyre = false;
            ActiveSiegeAegisPyreWorldPos = Vector3.zero;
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
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return null;
            }

            if (EmbeddedResourceTextCache.TryGetValue(fileName, out string cachedText))
            {
                return cachedText;
            }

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

            string text;
            using (stream)
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                text = reader.ReadToEnd();
            }

            if (!string.IsNullOrEmpty(text))
            {
                EmbeddedResourceTextCache[fileName] = text;
            }

            return text;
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

        private static bool IsGroundRoofSupportPole(BlueprintPieceRow row)
        {
            if (row == null || string.IsNullOrWhiteSpace(row.PrefabName) || row.PosY > 3.5f)
            {
                return false;
            }

            string trimmed = row.PrefabName.Trim();
            return trimmed.StartsWith("wood_pole", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "wood_pillar", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// <summary>
        /// Cleans up and upgrades legacy blueprint layout pieces for Draugr Siege courtyards:
        /// 1. Filters out malformed numeric / "0" prefab rows cleanly.
        /// 2. Removes floating sideways wood_stair planks, orphan corner landings, and obstructive
        ///    south-facing low wooden porch posts (X &gt; +4, Z &lt;= +4.25) crowding the courtyard.
        /// 3. Upgrades plain flat MeadhallHoldout woodwall perimeter panels into solid stone_wall_4x2
        ///    bastion curtain walls, retires thin corner wood_pole2 stacks (replaced by stone_pillar quoins),
        ///    and widens the south gatehouse opening to a clean 4.5m defended breach choke.
        /// 4. Offsets any ground-level burning floor brazier that falls within 2.2m XZ of a wooden roof
        ///    support pillar so zero wooden pillars sit inside burning braziers.
        /// </summary>
        internal static bool AdjustSiegeBlueprintPieceForCleanLayout(
            string courseName,
            BlueprintPieceRow row,
            List<BlueprintPieceRow> groundPoles,
            out BlueprintPieceRow adjustedRow,
            out bool deferGroundSnap)
        {
            adjustedRow = row;
            deferGroundSnap = false;
            if (row == null || string.IsNullOrWhiteSpace(row.PrefabName))
            {
                return false;
            }

            string prefab = row.PrefabName.Trim();

            // 1. Filter out malformed "0" / numeric-only prefab rows cleanly
            if (string.Equals(prefab, "0", StringComparison.Ordinal) ||
                (prefab.Length > 0 && char.IsDigit(prefab[0])))
            {
                return false;
            }

            bool isMeadhallHoldout = string.Equals(courseName, "MeadhallHoldout", StringComparison.OrdinalIgnoreCase);

            if (isMeadhallHoldout)
            {
                // Remove sideways floating wood_stair planks jutting near the X=+-11 bastions
                if (string.Equals(prefab, "wood_stair", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                // Remove orphan corner stair-top landings at X=+-8, Y=4, Z=8 that would float without stairs
                if (string.Equals(prefab, "wood_floor", StringComparison.OrdinalIgnoreCase) &&
                    Mathf.Abs(row.PosY - 4.0f) < 0.25f &&
                    Mathf.Abs(row.PosX) >= 7.5f)
                {
                    return false;
                }

                // Trim obstructive south-facing low wooden porch posts / floor / roof crowding right courtyard (X > +4, Z < +4 / Z = +4 overhang)
                bool isPorchTimber =
                    string.Equals(prefab, "wood_pole2", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(prefab, "wood_floor", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(prefab, "wood_roof", StringComparison.OrdinalIgnoreCase);
                if (isPorchTimber && row.PosX > 4.0f && row.PosZ <= 4.25f)
                {
                    return false;
                }

                // Replace thin corner wood_pole2 stacks at (+-11, *, +-9) with solid stone_pillar bastion quoins
                if (string.Equals(prefab, "wood_pole2", StringComparison.OrdinalIgnoreCase) &&
                    Mathf.Abs(row.PosX) >= 10.5f &&
                    Mathf.Abs(row.PosZ) >= 8.5f)
                {
                    return false;
                }

                // Upgrade plain flat woodwall perimeter panels into solid 4m stone_wall_4x2 bastion curtain walls
                if (string.Equals(prefab, "woodwall", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(prefab, "wood_wall", StringComparison.OrdinalIgnoreCase))
                {
                    if (Mathf.Abs(row.PosZ) >= 6.5f)
                    {
                        float centerZ = row.PosZ < 0f ? -6.0f : 6.0f;
                        adjustedRow = new BlueprintPieceRow
                        {
                            PrefabName = "stone_wall_4x2",
                            Category = row.Category,
                            PosX = row.PosX,
                            PosY = row.PosY,
                            PosZ = centerZ,
                            RotX = row.RotX,
                            RotY = row.RotY,
                            RotZ = row.RotZ,
                            RotW = row.RotW
                        };
                        return true;
                    }

                    // Skip the adjacent Z=+-5 woodwall panel since the upgraded 4m stone_wall_4x2 spans Z=+-4..+-8
                    return false;
                }

                // Slightly widen south gatehouse inner stone_wall_4x2 panels (+-4.0 -> +-4.25) for a clean 4.5m breach choke
                if (string.Equals(prefab, "stone_wall_4x2", StringComparison.OrdinalIgnoreCase) &&
                    Mathf.Abs(row.PosZ + 9.0f) < 0.25f &&
                    Mathf.Abs(Mathf.Abs(row.PosX) - 4.0f) < 0.25f)
                {
                    adjustedRow = new BlueprintPieceRow
                    {
                        PrefabName = row.PrefabName,
                        Category = row.Category,
                        PosX = row.PosX < 0f ? -4.25f : 4.25f,
                        PosY = row.PosY,
                        PosZ = row.PosZ,
                        RotX = row.RotX,
                        RotY = row.RotY,
                        RotZ = row.RotZ,
                        RotW = row.RotW
                    };
                    return true;
                }
            }

            if (prefab.StartsWith("piece_brazier", StringComparison.OrdinalIgnoreCase) && row.PosY <= 2.5f)
            {
                const float minPoleClearance = 2.2f;
                float minPoleClearanceSq = minPoleClearance * minPoleClearance;
                float x = row.PosX;
                float z = row.PosZ;
                bool collidedWithPole = false;

                if (groundPoles != null)
                {
                    for (int i = 0; i < groundPoles.Count; i++)
                    {
                        BlueprintPieceRow pole = groundPoles[i];
                        if (pole == null)
                        {
                            continue;
                        }

                        float dx = x - pole.PosX;
                        float dz = z - pole.PosZ;
                        if (((dx * dx) + (dz * dz)) < minPoleClearanceSq)
                        {
                            collidedWithPole = true;
                            break;
                        }
                    }
                }

                if (collidedWithPole)
                {
                    float sideSign = x < 0f ? -1f : 1f;
                    // Relocate cleanly onto open courtyard flank: >= 3.2m clear of (+-6, 4) roof posts,
                    // >= 3.0m clear of +-11 walls, and >= 8.0m clear of (0, 1, 0) defender spawn.
                    float safeX = isMeadhallHoldout ? (sideSign * 8.0f) : (x + (sideSign * 2.4f));
                    float safeZ = isMeadhallHoldout ? 1.4f : (z - 2.4f);
                    adjustedRow = new BlueprintPieceRow
                    {
                        PrefabName = row.PrefabName,
                        Category = row.Category,
                        PosX = safeX,
                        PosY = 0.25f,
                        PosZ = safeZ,
                        RotX = row.RotX,
                        RotY = row.RotY,
                        RotZ = row.RotZ,
                        RotW = row.RotW
                    };
                }
                else
                {
                    adjustedRow = new BlueprintPieceRow
                    {
                        PrefabName = row.PrefabName,
                        Category = row.Category,
                        PosX = row.PosX,
                        PosY = 0.25f,
                        PosZ = row.PosZ,
                        RotX = row.RotX,
                        RotY = row.RotY,
                        RotZ = row.RotZ,
                        RotW = row.RotW
                    };
                }

                deferGroundSnap = true;
            }

            return true;
        }

        /// <summary>
        /// Spawns MeadhallHoldout's raised center-courtyard stone hearth dais (showcasing the hero
        /// deathrun_siege_aegis_pyre) plus a continuous solid stone courtyard curb &amp; retaining skirt
        /// around the courtyard edges and south approach road so zero stretched green terrain seams show.
        /// </summary>
        private static int SpawnMeadhallCourtyardCurbAndDaisServer(Vector3 origin, int instanceId)
        {
            int spawned = 0;

            // 1. Raised center-courtyard stone hearth dais beneath deathrun_siege_aegis_pyre (Z = +2.4m)
            SpawnCoursePieceServer(
                "stone_floor_2x2",
                origin + new Vector3(0f, 0.32f, DeathrunConstants.SiegeAegisPyreOffsetZ),
                Quaternion.identity,
                instanceId,
                out ZDOID daisId);
            if (!daisId.IsNone())
            {
                ActiveCourseZdoIds.Add(daisId);
                spawned++;
            }

            // 2. Continuous deep stone retaining skirt along all four courtyard perimeters (Y = -0.85m and -2.45m)
            //    eliminating any green terrain seam peeking beneath the stone floor slab edges.
            float[] skirtYs = { -0.85f, -2.45f };
            float[] nsXs = { -8f, -4f, 0f, 4f, 8f };
            float[] ewZs = { -6f, -2f, 2f, 6f };
            Quaternion rot90 = Quaternion.Euler(0f, 90f, 0f);

            for (int yi = 0; yi < skirtYs.Length; yi++)
            {
                float sy = skirtYs[yi];
                for (int xi = 0; xi < nsXs.Length; xi++)
                {
                    float x = nsXs[xi];
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        SpawnCoursePieceServer(
                            "stone_wall_4x2",
                            origin + new Vector3(x, sy, sz * 9.0f),
                            Quaternion.identity,
                            instanceId,
                            out ZDOID id);
                        if (!id.IsNone())
                        {
                            ActiveCourseZdoIds.Add(id);
                            spawned++;
                        }
                    }
                }

                for (int zi = 0; zi < ewZs.Length; zi++)
                {
                    float z = ewZs[zi];
                    for (int sx = -1; sx <= 1; sx += 2)
                    {
                        SpawnCoursePieceServer(
                            "stone_wall_4x2",
                            origin + new Vector3(sx * 11.0f, sy, z),
                            rot90,
                            instanceId,
                            out ZDOID id);
                        if (!id.IsNone())
                        {
                            ActiveCourseZdoIds.Add(id);
                            spawned++;
                        }
                    }
                }
            }

            // 3. Low solid stone curb / parapet edging the courtyard perimeter and south approach road shoulders
            //    so bottom-left/bottom-right camera edges frame solid masonry instead of stretched grass seams.
            float[] sideCurbZs = { -7f, -5f, -3.5f, 3.5f, 5f, 7f };
            for (int i = 0; i < sideCurbZs.Length; i++)
            {
                float z = sideCurbZs[i];
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    SpawnCoursePieceServer(
                        "stone_wall_1x1",
                        origin + new Vector3(sx * 10.65f, 0.35f, z),
                        rot90,
                        instanceId,
                        out ZDOID curbId);
                    if (!curbId.IsNone())
                    {
                        ActiveCourseZdoIds.Add(curbId);
                        spawned++;
                    }
                }
            }

            float[] southRoadCurbZs = { -10f, -12f, -14f, -16f, -18f };
            for (int i = 0; i < southRoadCurbZs.Length; i++)
            {
                float z = southRoadCurbZs[i];
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    SpawnCoursePieceServer(
                        "stone_wall_2x1",
                        origin + new Vector3(sx * 3.35f, -0.55f, z),
                        rot90,
                        instanceId,
                        out ZDOID skirtId);
                    if (!skirtId.IsNone())
                    {
                        ActiveCourseZdoIds.Add(skirtId);
                        spawned++;
                    }

                    SpawnCoursePieceServer(
                        "stone_wall_1x1",
                        origin + new Vector3(sx * 3.25f, 0.35f, z),
                        rot90,
                        instanceId,
                        out ZDOID capId);
                    if (!capId.IsNone())
                    {
                        ActiveCourseZdoIds.Add(capId);
                        spawned++;
                    }
                }
            }

            // 4. Solid stone_pillar corner bastion quoins & gatehouse towers sealing all corner sky/void gaps
            float[] cornerTowerYs = { 0f, 2f, 4f, 6f };
            float[] sealQuoinYs = { 0f, 2f, 4f };
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    for (int yi = 0; yi < cornerTowerYs.Length; yi++)
                    {
                        SpawnCoursePieceServer(
                            "stone_pillar",
                            origin + new Vector3(sx * 11.0f, cornerTowerYs[yi], sz * 9.0f),
                            Quaternion.identity,
                            instanceId,
                            out ZDOID cornerId);
                        if (!cornerId.IsNone())
                        {
                            ActiveCourseZdoIds.Add(cornerId);
                            spawned++;
                        }
                    }

                    // Diagonal inner corner seal block closing the 1m seam between N/S walls (|X|<=10) and E/W walls (|Z|<=8)
                    for (int yi = 0; yi < sealQuoinYs.Length; yi++)
                    {
                        SpawnCoursePieceServer(
                            "stone_pillar",
                            origin + new Vector3(sx * 10.35f, sealQuoinYs[yi], sz * 8.55f),
                            Quaternion.identity,
                            instanceId,
                            out ZDOID sealId);
                        if (!sealId.IsNone())
                        {
                            ActiveCourseZdoIds.Add(sealId);
                            spawned++;
                        }
                    }

                    // East/west flank wall-end bastion jamb pillars
                    for (int yi = 0; yi < sealQuoinYs.Length; yi++)
                    {
                        SpawnCoursePieceServer(
                            "stone_pillar",
                            origin + new Vector3(sx * 11.0f, sealQuoinYs[yi], sz * 3.85f),
                            Quaternion.identity,
                            instanceId,
                            out ZDOID jambId);
                        if (!jambId.IsNone())
                        {
                            ActiveCourseZdoIds.Add(jambId);
                            spawned++;
                        }
                    }
                }

                // South gatehouse bastion quoin pillars (X = +-2.75 -> clean 4.5m inner breach choke)
                for (int yi = 0; yi < sealQuoinYs.Length; yi++)
                {
                    SpawnCoursePieceServer(
                        "stone_pillar",
                        origin + new Vector3(sx * 2.75f, sealQuoinYs[yi], -9.0f),
                        Quaternion.identity,
                        instanceId,
                        out ZDOID gateQuoinId);
                    if (!gateQuoinId.IsNone())
                    {
                        ActiveCourseZdoIds.Add(gateQuoinId);
                        spawned++;
                    }
                }
            }

            // 5. Crenellated stone_wall_1x1 merlons crowning all four stone bastion curtain walls (Y = 4.45m)
            float[] nsMerlonXs = { -9.5f, -7.5f, -5.5f, -3.5f, 3.5f, 5.5f, 7.5f, 9.5f };
            for (int xi = 0; xi < nsMerlonXs.Length; xi++)
            {
                float mx = nsMerlonXs[xi];
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    SpawnCoursePieceServer(
                        "stone_wall_1x1",
                        origin + new Vector3(mx, 4.45f, sz * 9.0f),
                        Quaternion.identity,
                        instanceId,
                        out ZDOID merlonId);
                    if (!merlonId.IsNone())
                    {
                        ActiveCourseZdoIds.Add(merlonId);
                        spawned++;
                    }
                }
            }

            float[] ewMerlonZs = { -7.5f, -5.5f, -4.0f, 4.0f, 5.5f, 7.5f };
            for (int zi = 0; zi < ewMerlonZs.Length; zi++)
            {
                float mz = ewMerlonZs[zi];
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    SpawnCoursePieceServer(
                        "stone_wall_1x1",
                        origin + new Vector3(sx * 11.0f, 4.45f, mz),
                        rot90,
                        instanceId,
                        out ZDOID merlonId);
                    if (!merlonId.IsNone())
                    {
                        ActiveCourseZdoIds.Add(merlonId);
                        spawned++;
                    }
                }
            }

            // 6. Angled spiked Viking piece_stakewall siege breastworks fronting the south gatehouse (Z = -8..-10)
            //    leaving the 4.5m defended breach choke (X = -2.25..+2.25) wide open for combat
            for (int sx = -1; sx <= 1; sx += 2)
            {
                SpawnCoursePieceServer(
                    "piece_stakewall",
                    origin + new Vector3(sx * 3.85f, 0.02f, -9.85f),
                    Quaternion.Euler(0f, sx * 20f, 0f),
                    instanceId,
                    out ZDOID innerStakeId);
                if (!innerStakeId.IsNone())
                {
                    ActiveCourseZdoIds.Add(innerStakeId);
                    spawned++;
                }

                SpawnCoursePieceServer(
                    "piece_stakewall",
                    origin + new Vector3(sx * 6.35f, 0.02f, -10.15f),
                    Quaternion.Euler(0f, sx * 12f, 0f),
                    instanceId,
                    out ZDOID outerStakeId);
                if (!outerStakeId.IsNone())
                {
                    ActiveCourseZdoIds.Add(outerStakeId);
                    spawned++;
                }
            }

            // 7. Norse war banners (piece_banner01, piece_banner03) draped on the south bastion gatehouse pillars
            Quaternion faceSouth = Quaternion.Euler(0f, 180f, 0f);
            SpawnCoursePieceServer("piece_banner01", origin + new Vector3(-2.75f, 4.25f, -8.42f), Quaternion.identity, instanceId, out ZDOID b1Id);
            if (!b1Id.IsNone()) { ActiveCourseZdoIds.Add(b1Id); spawned++; }

            SpawnCoursePieceServer("piece_banner03", origin + new Vector3(2.75f, 4.25f, -8.42f), Quaternion.identity, instanceId, out ZDOID b2Id);
            if (!b2Id.IsNone()) { ActiveCourseZdoIds.Add(b2Id); spawned++; }

            SpawnCoursePieceServer("piece_banner03", origin + new Vector3(-2.75f, 4.25f, -9.58f), faceSouth, instanceId, out ZDOID b3Id);
            if (!b3Id.IsNone()) { ActiveCourseZdoIds.Add(b3Id); spawned++; }

            SpawnCoursePieceServer("piece_banner01", origin + new Vector3(2.75f, 4.25f, -9.58f), faceSouth, instanceId, out ZDOID b4Id);
            if (!b4Id.IsNone()) { ActiveCourseZdoIds.Add(b4Id); spawned++; }

            SpawnCoursePieceServer("piece_banner03", origin + new Vector3(-6.2f, 3.95f, -8.45f), Quaternion.identity, instanceId, out ZDOID b5Id);
            if (!b5Id.IsNone()) { ActiveCourseZdoIds.Add(b5Id); spawned++; }

            SpawnCoursePieceServer("piece_banner01", origin + new Vector3(6.2f, 3.95f, -8.45f), Quaternion.identity, instanceId, out ZDOID b6Id);
            if (!b6Id.IsNone()) { ActiveCourseZdoIds.Add(b6Id); spawned++; }

            // 8. Eliminate bright horizontal white seam across south causeway (Z = -10..-18):
            //    continuous staggered under-slab stone_floor_2x2 tiles + sunken dark stone_wall_2x1 threshold curbing
            float[] seamBackingZs = { -9f, -11f, -13f, -15f, -17f };
            float[] causewayXs = { -2f, 0f, 2f };
            for (int zi = 0; zi < seamBackingZs.Length; zi++)
            {
                float bz = seamBackingZs[zi];
                for (int xi = 0; xi < causewayXs.Length; xi++)
                {
                    SpawnCoursePieceServer(
                        "stone_floor_2x2",
                        origin + new Vector3(causewayXs[xi], -0.14f, bz),
                        Quaternion.identity,
                        instanceId,
                        out ZDOID backingId);
                    if (!backingId.IsNone())
                    {
                        ActiveCourseZdoIds.Add(backingId);
                        spawned++;
                    }
                }
            }

            float[] thresholdJointZs = { -9.0f, -13.0f, -17.0f };
            for (int zi = 0; zi < thresholdJointZs.Length; zi++)
            {
                float tz = thresholdJointZs[zi];
                for (int xi = 0; xi < causewayXs.Length; xi++)
                {
                    SpawnCoursePieceServer(
                        "stone_wall_2x1",
                        origin + new Vector3(causewayXs[xi], -0.46f, tz),
                        Quaternion.identity,
                        instanceId,
                        out ZDOID threshId);
                    if (!threshId.IsNone())
                    {
                        ActiveCourseZdoIds.Add(threshId);
                        spawned++;
                    }
                }
            }

            // 9. Four blazing wrought-iron piece_brazierfloor01 torches lining both shoulders of the south
            //    approach causeway (X = +-3.1, Z = -12, -17) illuminating the incoming Draugr breach lane
            float[] causewayTorchZs = { -12.0f, -17.0f };
            for (int zi = 0; zi < causewayTorchZs.Length; zi++)
            {
                float torchZ = causewayTorchZs[zi];
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    GameObject brazierObj = SpawnCoursePieceServer(
                        "piece_brazierfloor01",
                        origin + new Vector3(sx * 3.1f, 0.85f, torchZ),
                        Quaternion.identity,
                        instanceId,
                        out ZDOID torchId);
                    if (brazierObj != null)
                    {
                        Fireplace fp = brazierObj.GetComponent<Fireplace>();
                        if (fp != null)
                        {
                            fp.m_infiniteFuel = true;
                            fp.m_startFuel = 10f;
                        }
                    }

                    if (!torchId.IsNone())
                    {
                        ActiveCourseZdoIds.Add(torchId);
                        spawned++;
                    }
                }
            }

            return spawned;
        }

        /// <summary>
        /// Computes the open-sky off-axis terrace anchor for Draugr Siege's Ashlands ShieldGenerator
        /// (&gt;= 4.5m lateral separation from center axis, zero roof overhang above, clear of the hero Aegis Pyre).
        /// </summary>
        internal static Vector3 ComputeSiegeShieldTerraceOffset()
        {
            return new Vector3(7.2f, 0.05f, -6.2f);
        }

        private static void RelocateSiegeShieldGeneratorOffAxis(ShieldGenerator gen)
        {
            if (gen == null ||
                !DeathrunStateMachine.IsMatchActive ||
                DeathrunStateMachine.CurrentMode != DeathrunGameMode.DraugrSiege)
            {
                return;
            }

            ZNetView nview = gen.m_nview != null ? gen.m_nview : gen.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
            {
                return;
            }

            ZDO zdo = nview.GetZDO();
            if (zdo == null || !zdo.IsValid() || !zdo.GetBool(DeathrunZdoKeys.SiegeWard, false))
            {
                return;
            }

            Vector3 origin = CourseOrigin;
            Vector3 currentPos = gen.transform.position;
            float lateralFromCenter = Mathf.Abs(currentPos.x - origin.x);
            float distFromOriginSq =
                ((currentPos.x - origin.x) * (currentPos.x - origin.x)) +
                ((currentPos.z - origin.z) * (currentPos.z - origin.z));

            // Keep protective shield dome broad enough to blanket the entire Meadhall from the open SE terrace
            gen.m_maxShieldRadius = Mathf.Max(gen.m_maxShieldRadius, 22f);
            gen.m_radius = Mathf.Max(gen.m_radius, 22f);

            // Relocate whenever spawned near center axis (< 4.5m lateral separation) so red tendrils
            // never clip the Meadhall thatched roof or tangle the hero Aegis Pyre centerpiece.
            if (lateralFromCenter < 4.5f && distFromOriginSq <= (10f * 10f))
            {
                Vector3 terracePos = origin + ComputeSiegeShieldTerraceOffset();
                if (origin.y < DeathrunGroundedMath.SkyAltitudeThresholdY)
                {
                    terracePos = SnapPropToSurfaceOrGround(terracePos, 0.02f);
                    terracePos = ResolveWallClearYardPosition(terracePos, origin, 0.70f);
                }

                gen.transform.position = terracePos;
                if ((ZNet.instance != null && ZNet.instance.IsServer()) || nview.IsOwner())
                {
                    zdo.SetPosition(terracePos);
                }
            }
        }

        [HarmonyPatch(typeof(ShieldGenerator), nameof(ShieldGenerator.Start), new Type[0])]
        private static class SiegeShieldGeneratorPlacementPatch
        {
            [HarmonyPrefix]
            private static void Prefix(ShieldGenerator __instance)
            {
                RelocateSiegeShieldGeneratorOffAxis(__instance);
            }

            [HarmonyPostfix]
            private static void Postfix(ShieldGenerator __instance)
            {
                if (__instance != null &&
                    DeathrunStateMachine.IsMatchActive &&
                    DeathrunStateMachine.CurrentMode == DeathrunGameMode.DraugrSiege)
                {
                    ZNetView nview = __instance.m_nview != null ? __instance.m_nview : __instance.GetComponent<ZNetView>();
                    ZDO zdo = nview != null && nview.IsValid() ? nview.GetZDO() : null;
                    if (zdo != null && zdo.IsValid() && zdo.GetBool(DeathrunZdoKeys.SiegeWard, false))
                    {
                        __instance.m_maxShieldRadius = Mathf.Max(__instance.m_maxShieldRadius, 22f);
                        __instance.m_radius = Mathf.Max(__instance.m_radius, 22f);
                        DeathrunMythicTwistsController.AttachNailRefuelOverlay(__instance);
                    }
                }
            }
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
            return DeathrunConfig.LocalizeHoverText(
                "Valhalla End-Portal\n[<color=yellow><b>$KEY_Use</b></color>] Enter 1v1 Finale Selector");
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
            string raw = IsExtractionOpen
                ? "Valkyrie Bifrost Extraction\n[<color=yellow><b>$KEY_Use</b></color>] Extract to Valhalla!"
                : "Valkyrie Bifrost Extraction (Sealed until Extraction Phase)";
            return DeathrunConfig.LocalizeHoverText(raw);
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
            return DeathrunConfig.LocalizeHoverText(
                "Meadhall Arsenal Resupply Crate\n[<color=yellow><b>$KEY_Use</b></color>] Resupply Siege Kit & Arrows");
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
            return DeathrunConfig.LocalizeHoverText(
                $"{GetHoverName()}\n[<color=yellow><b>$KEY_Use</b></color>] Collect Powerup");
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
