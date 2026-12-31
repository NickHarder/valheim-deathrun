using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Match
{
    /// <summary>
    /// Client-side Personal Best (PB) Racing Ghost recorder and zero-ZDO translucent cyan
    /// Wisp racer for Loki's Gauntlet. Records 10 Hz course-relative samples (capped at 3000)
    /// during non-Free-Run runs, computes per-checkpoint split deltas, and persists new PBs
    /// under <c>BepInEx/config/ValheimDeathrun/Ghosts/&lt;course&gt;.ghost.json</c>.
    /// </summary>
    public static class DeathrunGhostController
    {
        public const int SampleRateHz = 10;
        public const float SampleIntervalSec = 0.1f;
        public const int MaxRecordedSamples = 3000;
        public const float SplitBadgeDurationSec = 4.0f;

        private static readonly Color CyanWispColor = new Color(0.20f, 0.941f, 1.0f, 0.55f); // #33F0FF, alpha 0.55
        private static readonly Color CyanTrailEndColor = new Color(0.20f, 0.941f, 1.0f, 0.0f);
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private static bool _runActive;
        private static bool _isFreeRun;
        private static bool _wispEnabled;
        private static string _activeCourseName = string.Empty;
        private static Vector3 _courseOrigin;
        private static float _sampleAccumSec;

        private static DeathrunGhostRecording _loadedPbGhost;
        private static DeathrunGhostRecording _activeRecording;

        private static GameObject _inactiveHolder;
        private static GameObject _wispObject;
        private static readonly List<Material> OwnedRuntimeMaterials = new List<Material>(4);

        public static string ActiveSplitBadgeText { get; private set; } = string.Empty;

        public static bool ActiveSplitIsAhead { get; private set; }

        public static float ActiveSplitBadgeRemainingSec { get; private set; }

        public static bool HasLoadedPbGhost => _loadedPbGhost != null && _loadedPbGhost.Samples.Count > 0;

        public static void BeginRun(
            string courseName,
            string runnerName,
            Vector3 courseOrigin,
            bool isFreeRun,
            bool enabled)
        {
            StopAndCleanup();

            if (GUIManager.IsHeadless())
            {
                return;
            }

            _activeCourseName = string.IsNullOrWhiteSpace(courseName) ? "UnknownCourse" : courseName.Trim();
            _courseOrigin = courseOrigin;
            _isFreeRun = isFreeRun;
            _wispEnabled = enabled;
            _sampleAccumSec = 0f;
            _runActive = true;

            if (!isFreeRun)
            {
                _activeRecording = new DeathrunGhostRecording
                {
                    SchemaVersion = 1,
                    CourseName = _activeCourseName,
                    RunnerName = string.IsNullOrWhiteSpace(runnerName) ? "Runner" : runnerName.Trim(),
                    TotalTimeSec = 0f,
                    SampleRateHz = SampleRateHz
                };
            }

            _loadedPbGhost = TryLoadGhostFromDisk(_activeCourseName);

            if (_wispEnabled && HasLoadedPbGhost)
            {
                Vector3 initialPos = _courseOrigin;
                if (DeathrunGhostData.SampleAtTime(_loadedPbGhost, 0f, out GhostSample startSample))
                {
                    initialPos = new Vector3(
                        _courseOrigin.x + startSample.X,
                        _courseOrigin.y + startSample.Y,
                        _courseOrigin.z + startSample.Z);
                }

                SpawnCyanWispRacer(initialPos);
            }
        }

        public static void TickRun(
            float dt,
            float roundElapsedSec,
            Vector3 localPlayerPos,
            float localYawDeg,
            Vector3 courseOrigin)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            float safeDt = dt > 0f ? dt : 0f;
            if (ActiveSplitBadgeRemainingSec > 0f)
            {
                ActiveSplitBadgeRemainingSec = Mathf.Max(0f, ActiveSplitBadgeRemainingSec - safeDt);
                if (ActiveSplitBadgeRemainingSec <= 0f)
                {
                    ActiveSplitBadgeText = string.Empty;
                }
            }

            if (!_runActive)
            {
                return;
            }

            _courseOrigin = courseOrigin;

            // 1. Record 10 Hz course-relative samples (capped at 3000) during non-Free-Run runs.
            if (!_isFreeRun && _activeRecording != null && _activeRecording.Samples.Count < MaxRecordedSamples)
            {
                bool shouldSample = _activeRecording.Samples.Count == 0;
                if (!shouldSample)
                {
                    _sampleAccumSec += safeDt;
                    if (_sampleAccumSec >= SampleIntervalSec)
                    {
                        _sampleAccumSec %= SampleIntervalSec;
                        shouldSample = true;
                    }
                }

                if (shouldSample)
                {
                    Vector3 rel = localPlayerPos - _courseOrigin;
                    float safeElapsed = roundElapsedSec > 0f ? roundElapsedSec : 0f;
                    _activeRecording.TryAddSample(new GhostSample(safeElapsed, rel.x, rel.y, rel.z, localYawDeg));
                }
            }

            // 2. Drive zero-ZDO cyan PB Ghost Wisp along loaded PB trajectory.
            if (_wispEnabled && _wispObject != null && HasLoadedPbGhost)
            {
                float safeElapsed = roundElapsedSec > 0f ? roundElapsedSec : 0f;
                if (DeathrunGhostData.SampleAtTime(_loadedPbGhost, safeElapsed, out GhostSample sample))
                {
                    Vector3 worldPos = new Vector3(
                        _courseOrigin.x + sample.X,
                        _courseOrigin.y + sample.Y + 0.9f,
                        _courseOrigin.z + sample.Z);

                    _wispObject.transform.position = worldPos;
                    _wispObject.transform.rotation = Quaternion.Euler(0f, sample.YawDeg, 0f);
                }
            }
        }

        public static void RecordCheckpointSplit(int checkpointIndex, float roundElapsedSec)
        {
            if (GUIManager.IsHeadless() || !_runActive || checkpointIndex < 0)
            {
                return;
            }

            float safeElapsed = roundElapsedSec > 0f ? roundElapsedSec : 0f;

            if (!_isFreeRun && _activeRecording != null)
            {
                while (_activeRecording.CheckpointSplitSec.Count <= checkpointIndex)
                {
                    _activeRecording.CheckpointSplitSec.Add(0f);
                }

                if (_activeRecording.CheckpointSplitSec[checkpointIndex] <= 0f)
                {
                    _activeRecording.CheckpointSplitSec[checkpointIndex] = safeElapsed;
                }
            }

            if (_loadedPbGhost != null &&
                DeathrunGhostData.ComputeCheckpointDelta(_loadedPbGhost, checkpointIndex, safeElapsed, out float deltaSec))
            {
                ActiveSplitIsAhead = deltaSec <= 0f;
                ActiveSplitBadgeText = DeathrunGhostData.FormatCheckpointDeltaBadge(checkpointIndex, deltaSec);
                ActiveSplitBadgeRemainingSec = SplitBadgeDurationSec;
            }
        }

        public static void CompleteRun(float totalRunSec)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (_runActive &&
                _activeRecording != null &&
                _activeRecording.Samples.Count > 0 &&
                DeathrunGhostData.ShouldReplacePersonalBest(totalRunSec, _isFreeRun, _loadedPbGhost))
            {
                _activeRecording.TotalTimeSec = totalRunSec;
                TrySaveGhostToDisk(_activeCourseName, _activeRecording);
                _loadedPbGhost = _activeRecording;
            }

            DestroyWispObject();
            _runActive = false;
            _activeRecording = null;
            _sampleAccumSec = 0f;
        }

        public static void StopAndCleanup()
        {
            _runActive = false;
            _isFreeRun = false;
            _wispEnabled = false;
            _sampleAccumSec = 0f;
            _activeRecording = null;
            _loadedPbGhost = null;
            _activeCourseName = string.Empty;
            ActiveSplitBadgeText = string.Empty;
            ActiveSplitIsAhead = false;
            ActiveSplitBadgeRemainingSec = 0f;

            if (!GUIManager.IsHeadless())
            {
                DestroyWispObject();
            }
        }

        public static string GetGhostFilePath(string courseName)
        {
            string sanitized = SanitizeCourseName(courseName);
            return Path.Combine(Paths.ConfigPath, "ValheimDeathrun", "Ghosts", sanitized + ".ghost.json");
        }

        public static string SanitizeCourseName(string courseName)
        {
            if (string.IsNullOrWhiteSpace(courseName))
            {
                return "UnknownCourse";
            }

            string trimmed = courseName.Trim();
            var sb = new StringBuilder(trimmed.Length);
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('_');
                }
            }

            string result = sb.ToString().Trim('_');
            return string.IsNullOrEmpty(result) ? "UnknownCourse" : result;
        }

        private static DeathrunGhostRecording TryLoadGhostFromDisk(string courseName)
        {
            try
            {
                string path = GetGhostFilePath(courseName);
                if (!File.Exists(path))
                {
                    return null;
                }

                string json = File.ReadAllText(path, Encoding.UTF8);
                if (DeathrunGhostData.TryDeserializeJson(json, out DeathrunGhostRecording recording))
                {
                    return recording;
                }
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun] Failed to load PB ghost for '{courseName}': {ex.Message}");
            }

            return null;
        }

        private static void TrySaveGhostToDisk(string courseName, DeathrunGhostRecording recording)
        {
            try
            {
                string path = GetGhostFilePath(courseName);
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json = DeathrunGhostData.SerializeJson(recording);
                File.WriteAllText(path, json, Utf8NoBom);
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun] Failed to save PB ghost for '{courseName}': {ex.Message}");
            }
        }

        private static void SpawnCyanWispRacer(Vector3 startPos)
        {
            DestroyWispObject();

            if (GUIManager.IsHeadless())
            {
                return;
            }

            GameObject wisp = null;
            GameObject prefab = ResolveWispRacerPrefab();

            if (prefab != null)
            {
                EnsureInactiveHolder();
                bool prevForceDisable = ZNetView.m_forceDisableInit;
                ZNetView.m_forceDisableInit = true;
                try
                {
                    wisp = UnityEngine.Object.Instantiate(prefab, startPos, Quaternion.identity, _inactiveHolder.transform);
                    if (wisp != null)
                    {
                        wisp.name = "ValheimDeathrun_PbGhostWisp";
                        StripNetworkAndPhysicsComponents(wisp);
                        TintRenderersCyan(wisp);
                        wisp.transform.SetParent(null, true);
                        wisp.SetActive(true);
                    }
                }
                finally
                {
                    ZNetView.m_forceDisableInit = prevForceDisable;
                }
            }

            if (wisp == null)
            {
                wisp = CreateFallbackCyanWispNode(startPos);
            }

            EnsureCyanTrailAndLight(wisp);
            _wispObject = wisp;
        }

        private static GameObject ResolveWispRacerPrefab()
        {
            ObjectDB odb = ObjectDB.instance;
            if (odb != null && odb.m_StatusEffects != null)
            {
                for (int i = 0; i < odb.m_StatusEffects.Count; i++)
                {
                    if (odb.m_StatusEffects[i] is SE_Demister dem && dem.m_ballPrefab != null)
                    {
                        return dem.m_ballPrefab;
                    }
                }
            }

            if (ZNetScene.instance != null)
            {
                string[] candidates = { "demister_ball", "LuredWisp", "vfx_wisp_idle", "SurtlingCore", "vfx_LevelUp" };
                for (int i = 0; i < candidates.Length; i++)
                {
                    GameObject found = ZNetScene.instance.GetPrefab(candidates[i]);
                    if (found != null)
                    {
                        return found;
                    }
                }
            }

            return odb != null ? odb.GetItemPrefab("SurtlingCore") : null;
        }

        private static GameObject CreateFallbackCyanWispNode(Vector3 startPos)
        {
            var node = new GameObject("ValheimDeathrun_PbGhostWispFallback");
            node.hideFlags = HideFlags.HideAndDontSave;
            node.transform.position = startPos;

            ParticleSystem ps = node.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = ps.main;
            main.loop = true;
            main.startLifetime = 0.55f;
            main.startSpeed = 0.45f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.28f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.55f, 0.98f, 1.0f, 0.95f),
                CyanWispColor);
            main.maxParticles = 48;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(30f);

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.16f;

            ParticleSystemRenderer psr = node.GetComponent<ParticleSystemRenderer>();
            Material moteMat = CreateTranslucentCyanMaterial();
            if (psr != null && moteMat != null)
            {
                psr.sharedMaterial = moteMat;
                psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }

            return node;
        }

        private static void TintRenderersCyan(GameObject root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null)
                {
                    continue;
                }

                Material mat = CreateTranslucentCyanMaterial();
                if (mat != null)
                {
                    r.sharedMaterial = mat;
                }
            }
        }

        private static void EnsureCyanTrailAndLight(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            TrailRenderer trail = root.GetComponent<TrailRenderer>();
            if (trail == null)
            {
                trail = root.AddComponent<TrailRenderer>();
            }

            trail.time = 0.85f;
            trail.startWidth = 0.28f;
            trail.endWidth = 0.02f;
            trail.minVertexDistance = 0.15f;
            trail.startColor = CyanWispColor;
            trail.endColor = CyanTrailEndColor;

            Material trailMat = CreateTranslucentCyanMaterial();
            if (trailMat != null)
            {
                trail.sharedMaterial = trailMat;
            }

            Light light = root.GetComponent<Light>();
            if (light == null)
            {
                light = root.AddComponent<Light>();
            }

            light.type = LightType.Point;
            light.color = new Color(CyanWispColor.r, CyanWispColor.g, CyanWispColor.b, 1f);
            light.range = 5.5f;
            light.intensity = 1.6f;
        }

        private static Material CreateTranslucentCyanMaterial()
        {
            Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
            if (shader == null)
            {
                return null;
            }

            var mat = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave,
                color = CyanWispColor
            };
            OwnedRuntimeMaterials.Add(mat);
            return mat;
        }

        private static void DestroyWispObject()
        {
            if (_wispObject != null)
            {
                UnityEngine.Object.Destroy(_wispObject);
                _wispObject = null;
            }

            for (int i = 0; i < OwnedRuntimeMaterials.Count; i++)
            {
                if (OwnedRuntimeMaterials[i] != null)
                {
                    UnityEngine.Object.Destroy(OwnedRuntimeMaterials[i]);
                }
            }

            OwnedRuntimeMaterials.Clear();
        }

        private static void EnsureInactiveHolder()
        {
            if (_inactiveHolder != null)
            {
                if (_inactiveHolder.activeSelf)
                {
                    _inactiveHolder.SetActive(false);
                }

                return;
            }

            _inactiveHolder = new GameObject("ValheimDeathrun_GhostStaging");
            _inactiveHolder.hideFlags = HideFlags.HideAndDontSave;
            _inactiveHolder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(_inactiveHolder);
        }

        private static void StripNetworkAndPhysicsComponents(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            StripComponents<RandomMaterialValues>(root);
            StripComponents<MaterialVariation>(root);
            StripComponents<EffectArea>(root);
            StripComponents<CinderSpawner>(root);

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

            StripComponents<SmokeSpawner>(root);
            StripComponents<ParticleMist>(root);
            StripComponents<StationExtension>(root);
            StripComponents<RuneStone>(root);
            StripComponents<PrivateArea>(root);
            StripComponents<TeleportWorld>(root);
            StripComponents<Container>(root);
            StripComponents<ArmorStand>(root);
            StripComponents<ItemStand>(root);
            StripComponents<ItemDrop>(root);
            StripComponents<Switch>(root);
            StripComponents<Demister>(root);
            StripComponents<WispSpawner>(root);
            StripComponents<TimedDestruction>(root);
            StripComponents<StaticPhysics>(root);
            StripComponents<Floating>(root);
            StripComponents<ZSyncAnimation>(root);
            StripComponents<ZSFX>(root);
            StripComponents<WearNTear>(root);
            StripComponents<Piece>(root);
            StripComponents<ZSyncTransform>(root);
            StripComponents<ZNetView>(root);
            StripComponents<Joint>(root);
            StripComponents<Collider>(root);
            StripComponents<Rigidbody>(root);

            Animator[] animators = root.GetComponentsInChildren<Animator>(true);
            for (int i = 0; i < animators.Length; i++)
            {
                if (animators[i] != null)
                {
                    animators[i].fireEvents = false;
                    animators[i].applyRootMotion = false;
                }
            }
        }

        private static void StripComponents<T>(GameObject root) where T : Component
        {
            T[] found = root.GetComponentsInChildren<T>(true);
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(found[i]);
                }
            }
        }
    }
}
