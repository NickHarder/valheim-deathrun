using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Combat;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using ValheimDeathrun.UI;

namespace ValheimDeathrun.Arena
{
    /// <summary>
    /// Zero-allocation value snapshot describing a runtime trap station for AI 2.0
    /// predictors (LokiTrapPredictor, AI Runner caution) and tactical radar rendering.
    /// </summary>
    public struct TrapStationInfo
    {
        public int TrapIndex;
        public string TrapId;
        public TrapArchetype Archetype;
        public Vector3 Center;
        public Vector3 LeverPos;
        public float Radius;
        public float TelegraphSec;
        public float ActiveDurationSec;
        public float CooldownRemaining;
        public bool IsSingleUse;
        public bool CanTrigger;
        public bool IsTelegraphing;
        public bool IsActive;
        public bool IsSpent;
    }

    /// <summary>
    /// Physical glowing rune lever along Loki's elevated catwalk with a damped-spring
    /// pivoting handle arm (-38 deg Ready -> +42 deg Pulled).
    /// Implements Valheim 1.0 3-method Hoverable + Interactable.
    /// </summary>
    public sealed class LokiTrapLever : MonoBehaviour, Hoverable, Interactable
    {
        public const float ReadyHandleAngleDeg = -38f;
        public const float PulledHandleAngleDeg = 42f;

        public int TrapId { get; set; }
        public string TrapKey { get; set; } = string.Empty;
        public string DisplayName { get; set; } = "Rune Lever";
        public TrapArchetype Archetype { get; set; }
        public bool IsTelegraphing { get; set; }
        public bool IsActive { get; set; }
        public float CooldownRemaining { get; set; }
        public bool IsSpent { get; set; }

        /// <summary>
        /// When true (default), Loki's trap station is visually represented by the custom Blender
        /// <c>deathrun_loki_pedestal</c> v3 model so redundant vanilla plinths, shafts, neon-green
        /// crystal orbs, and untextured particle squares are suppressed while preserving full
        /// collider, Hoverable/Interactable, HandlePivot, and subtle state-light glow behavior.
        /// </summary>
        public bool UseCustomPedestalVisual { get; set; } = true;

        public Transform HandlePivot => _armPivot;
        public float CurrentHandleAngleDeg => _currentAngleDeg;

        private Transform _armPivot;
        private Light _stateLight;
        private ParticleSystem _stateMotes;
        private LineRenderer _fallbackHandleLine;
        private LokiPedestalVisualAnimator _pairedPedestal;
        private readonly List<Material> _tintedMaterials = new List<Material>(8);
        private readonly List<Material> _ownedMaterials = new List<Material>(8);

        private float _currentAngleDeg = ReadyHandleAngleDeg;
        private float _targetAngleDeg = ReadyHandleAngleDeg;
        private float _angleVelocity;
        private bool _isPulledState;
        private bool _geometryBuilt;

        private void Awake()
        {
            EnsureLeverGeometry();
            RefreshVisualColor();
        }

        private void Update()
        {
            if (GUIManager.IsHeadless() || _armPivot == null)
            {
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0f)
            {
                return;
            }

            float diff = _targetAngleDeg - _currentAngleDeg;
            if (Mathf.Abs(diff) < 0.05f && Mathf.Abs(_angleVelocity) < 0.05f)
            {
                _currentAngleDeg = _targetAngleDeg;
                _angleVelocity = 0f;
                _armPivot.localRotation = Quaternion.Euler(_currentAngleDeg, 0f, 0f);
                return;
            }

            // Critically underdamped spring: crisp snap with physical bounce when pulled
            float stiffness = _isPulledState ? 280f : 150f;
            float damping = _isPulledState ? 19f : 18f;
            float accel = diff * stiffness;
            _angleVelocity = (_angleVelocity + (accel * dt)) * Mathf.Exp(-damping * dt);
            _currentAngleDeg = Mathf.Clamp(_currentAngleDeg + (_angleVelocity * dt), -58f, 62f);
            _armPivot.localRotation = Quaternion.Euler(_currentAngleDeg, 0f, 0f);
        }

        private void OnDestroy()
        {
            _tintedMaterials.Clear();
            for (int i = 0; i < _ownedMaterials.Count; i++)
            {
                if (_ownedMaterials[i] != null)
                {
                    UnityEngine.Object.Destroy(_ownedMaterials[i]);
                }
            }

            _ownedMaterials.Clear();
        }

        public void ApplyState(bool isTelegraphing, bool isActive, float cooldownRemaining, bool isSpent)
        {
            bool prevPulled = _isPulledState;

            IsTelegraphing = isTelegraphing;
            IsActive = isActive;
            CooldownRemaining = Mathf.Max(0f, cooldownRemaining);
            IsSpent = isSpent;

            _isPulledState = IsTelegraphing || IsActive || IsSpent || CooldownRemaining > 0.05f;
            _targetAngleDeg = _isPulledState ? PulledHandleAngleDeg : ReadyHandleAngleDeg;

            if (_isPulledState && !prevPulled)
            {
                // Initial snap kick for unmistakable mechanical spring bounce at +42 deg
                _angleVelocity = Mathf.Max(_angleVelocity, 180f);
            }

            EnsureLeverGeometry();
            RefreshVisualColor();
            SyncPairedPedestalAnimator(justTriggered: _isPulledState && !prevPulled && (IsTelegraphing || IsActive));
        }

        internal void TriggerPairedPedestalThrow()
        {
            LokiPedestalVisualAnimator pedestal = ResolvePairedPedestal();
            pedestal?.TriggerThrow();
        }

        private LokiPedestalVisualAnimator ResolvePairedPedestal()
        {
            if (_pairedPedestal == null && !GUIManager.IsHeadless())
            {
                _pairedPedestal = LokiPedestalVisualAnimator.FindForTrap(TrapId, transform.position);
            }

            return _pairedPedestal;
        }

        private void SyncPairedPedestalAnimator(bool justTriggered)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            LokiPedestalVisualAnimator pedestal = ResolvePairedPedestal();
            if (pedestal == null)
            {
                return;
            }

            pedestal.ApplyTrapState(IsTelegraphing, IsActive, CooldownRemaining, IsSpent);
            if (justTriggered)
            {
                pedestal.TriggerThrow();
            }
        }

        public string GetHoverText()
        {
            string status;
            if (IsSpent)
            {
                status = "<color=#999999>SPENT</color>";
            }
            else if (IsTelegraphing)
            {
                status = "<color=#FFD147>CHARGING...</color>";
            }
            else if (IsActive)
            {
                status = "<color=#FF5533>ACTIVE</color>";
            }
            else if (CooldownRemaining > 0.05f)
            {
                status = $"<color=#FF9933>COOLDOWN {CooldownRemaining:0.0}s</color>";
            }
            else
            {
                status = "<color=#55FF77>READY</color>";
            }

            string cleanName = DeathrunHudOverlay.FormatTrapDisplayName(string.IsNullOrEmpty(DisplayName) ? TrapKey : DisplayName);
            string cleanArchetype = DeathrunHudOverlay.FormatTrapDisplayName(Archetype.ToString());
            string actionKey = DeathrunConfig.GetActionKeyLabel();
            string raw = $"{cleanName} [{cleanArchetype}]\nStatus: {status}\n[<color=yellow><b>$KEY_Use</b></color>] or [<color=yellow><b>{actionKey}</b></color>] Activate Trap";
            return DeathrunConfig.LocalizeHoverText(raw);
        }

        public string GetHoverName() => string.IsNullOrEmpty(DisplayName) ? "Loki Rune Lever" : DisplayName;

        public float GetHoverOffset() => 0.85f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || user != Player.m_localPlayer)
            {
                return false;
            }

            user.m_zanim?.SetTrigger("interact");
            TrapController.NotifyLocalLeverInteractAnimationFired();
            TrapController.OnLocalLeverActivated?.Invoke(TrapId);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;

        private void EnsureLeverGeometry()
        {
            if (_geometryBuilt || GUIManager.IsHeadless())
            {
                return;
            }

            _geometryBuilt = true;

            // Ensure a clean collider stays on the unscaled root for Hoverable / Interactable raycasts
            if (GetComponent<Collider>() == null)
            {
                BoxCollider rootCol = gameObject.AddComponent<BoxCollider>();
                rootCol.center = new Vector3(0f, 0.65f, 0f);
                rootCol.size = new Vector3(0.68f, 1.40f, 0.68f);
            }

            // Unscaled pivot at top of plinth so HandlePivot / spring angle API remains intact
            var pivotObj = new GameObject("LeverHandlePivot");
            pivotObj.hideFlags = HideFlags.HideAndDontSave;
            pivotObj.transform.SetParent(transform, false);
            pivotObj.transform.localPosition = new Vector3(0f, 0.64f, 0f);
            pivotObj.transform.localRotation = Quaternion.Euler(_currentAngleDeg, 0f, 0f);
            _armPivot = pivotObj.transform;

            if (UseCustomPedestalVisual)
            {
                // Custom Blender deathrun_loki_pedestal v3 owns the visible pedestal, carved runes,
                // and wrought-iron pull lever; attach ONLY a tight rune-band state Light
                // (range=1.8f, intensity=0.85f so it illuminates carved runes without painting the right handrail).
                var glowObj = new GameObject("LeverRuneStateLight");
                glowObj.hideFlags = HideFlags.HideAndDontSave;
                glowObj.transform.SetParent(transform, false);
                glowObj.transform.localPosition = new Vector3(0f, 0.85f, 0f);
                Light cleanLight = glowObj.AddComponent<Light>();
                cleanLight.type = LightType.Point;
                cleanLight.color = new Color(0.22f, 0.95f, 0.45f);
                cleanLight.range = 1.8f;
                cleanLight.intensity = 0.85f;
                cleanLight.shadows = LightShadows.None;
                _stateLight = cleanLight;
                return;
            }

            // Fallback non-custom vanilla plinth (zero-ZDO stripped)
            string plinthPrefabName;
            GameObject plinth = TrapController.TryInstantiateStrippedVisual(
                new[] { "stone_pillar", "wood_beam", "piece_groundtorch_wood" },
                transform,
                Vector3.zero,
                Quaternion.identity,
                Vector3.one,
                out plinthPrefabName);
            if (plinth != null)
            {
                plinth.name = "LeverPlinth";
                if (string.Equals(plinthPrefabName, "stone_pillar", StringComparison.OrdinalIgnoreCase))
                {
                    plinth.transform.localScale = new Vector3(0.42f, 0.34f, 0.42f);
                }
                else if (string.Equals(plinthPrefabName, "wood_beam", StringComparison.OrdinalIgnoreCase))
                {
                    plinth.transform.localPosition = new Vector3(0f, 0.32f, 0f);
                    plinth.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                    plinth.transform.localScale = new Vector3(0.36f, 0.36f, 0.36f);
                }
                else
                {
                    plinth.transform.localScale = new Vector3(0.55f, 0.42f, 0.55f);
                }
            }

            // Real stripped Valheim lever / torch arm mounted to the pivoting handle transform
            string handlePrefabName;
            GameObject handle = TrapController.TryInstantiateStrippedVisual(
                new[] { "dvergrprops_lever", "piece_walltorch", "piece_groundtorch_wood", "wood_beam" },
                _armPivot,
                Vector3.zero,
                Quaternion.identity,
                Vector3.one,
                out handlePrefabName);
            if (handle != null)
            {
                handle.name = "LeverHandleShaft";
                if (string.Equals(handlePrefabName, "dvergrprops_lever", StringComparison.OrdinalIgnoreCase))
                {
                    handle.transform.localScale = Vector3.one * 0.78f;
                }
                else if (string.Equals(handlePrefabName, "piece_walltorch", StringComparison.OrdinalIgnoreCase))
                {
                    handle.transform.localPosition = new Vector3(0f, 0.12f, 0f);
                    handle.transform.localScale = Vector3.one * 0.82f;
                }
                else if (string.Equals(handlePrefabName, "piece_groundtorch_wood", StringComparison.OrdinalIgnoreCase))
                {
                    handle.transform.localScale = Vector3.one * 0.52f;
                }
                else
                {
                    handle.transform.localPosition = new Vector3(0f, 0.38f, 0f);
                    handle.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                    handle.transform.localScale = new Vector3(0.40f, 0.32f, 0.32f);
                }
            }
            else
            {
                // Non-primitive LineRenderer fallback handle so the pivot swing remains readable
                var lineObj = new GameObject("LeverHandleShaftFallback");
                lineObj.hideFlags = HideFlags.HideAndDontSave;
                lineObj.transform.SetParent(_armPivot, false);
                LineRenderer lr = lineObj.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.positionCount = 2;
                lr.SetPosition(0, Vector3.zero);
                lr.SetPosition(1, new Vector3(0f, 0.78f, 0f));
                lr.startWidth = 0.09f;
                lr.endWidth = 0.13f;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                Material lineMat = CreateOwnedMaterial(new Color(0.22f, 0.95f, 0.45f, 1f));
                if (lineMat != null)
                {
                    lr.sharedMaterial = lineMat;
                }

                _fallbackHandleLine = lr;
            }

            // Glowing rune crown at tip of pivoting arm (stripped Valheim core + Light + ParticleSystem)
            var pommelRoot = new GameObject("LeverRunePommel");
            pommelRoot.hideFlags = HideFlags.HideAndDontSave;
            pommelRoot.transform.SetParent(_armPivot, false);
            pommelRoot.transform.localPosition = new Vector3(0f, 0.80f, 0f);

            string pommelPrefabName;
            GameObject pommelVisual = TrapController.TryInstantiateStrippedVisual(
                new[] { "SurtlingCore", "piece_groundtorch_blue", "piece_groundtorch_green" },
                pommelRoot.transform,
                Vector3.zero,
                Quaternion.identity,
                Vector3.one,
                out pommelPrefabName);
            if (pommelVisual != null)
            {
                pommelVisual.transform.localScale = string.Equals(pommelPrefabName, "SurtlingCore", StringComparison.OrdinalIgnoreCase)
                    ? (Vector3.one * 0.95f)
                    : (Vector3.one * 0.28f);
                CollectOwnedTintMaterials(pommelVisual);
            }

            Light stateLight = pommelRoot.AddComponent<Light>();
            stateLight.type = LightType.Point;
            stateLight.color = new Color(0.22f, 0.95f, 0.45f);
            stateLight.range = 3.8f;
            stateLight.intensity = 2.0f;
            _stateLight = stateLight;

            ParticleSystem motes = pommelRoot.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = motes.main;
            main.loop = true;
            main.startLifetime = 0.75f;
            main.startSpeed = 0.55f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.11f);
            main.startColor = new Color(0.22f, 0.95f, 0.45f, 0.95f);
            main.maxParticles = 32;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;

            ParticleSystem.EmissionModule emission = motes.emission;
            emission.enabled = true;
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(12f);

            ParticleSystem.ShapeModule shape = motes.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.14f;

            ParticleSystemRenderer psr = pommelRoot.GetComponent<ParticleSystemRenderer>();
            Material moteMat = CreateOwnedMaterial(new Color(0.22f, 0.95f, 0.45f, 0.95f));
            if (psr != null && moteMat != null)
            {
                psr.sharedMaterial = moteMat;
                psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psr.receiveShadows = false;
                _tintedMaterials.Add(moteMat);
            }

            _stateMotes = motes;
        }

        private void CollectOwnedTintMaterials(GameObject visualRoot)
        {
            if (visualRoot == null)
            {
                return;
            }

            Renderer[] renderers = visualRoot.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer rend = renderers[i];
                if (rend == null || rend.sharedMaterial == null)
                {
                    continue;
                }

                var copy = new Material(rend.sharedMaterial);
                copy.hideFlags = HideFlags.HideAndDontSave;
                rend.sharedMaterial = copy;
                _ownedMaterials.Add(copy);
                _tintedMaterials.Add(copy);
            }
        }

        private Material CreateOwnedMaterial(Color color)
        {
            Shader shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                            ?? Shader.Find("Particles/Standard Unlit")
                            ?? Shader.Find("Sprites/Default")
                            ?? Shader.Find("Unlit/Color")
                            ?? Shader.Find("Standard")
                            ?? Shader.Find("Hidden/Internal-Colored");
            if (shader == null)
            {
                return null;
            }

            var mat = new Material(shader);
            mat.hideFlags = HideFlags.HideAndDontSave;
            Texture2D softTex = TrapController.EnsureSoftRadialParticleTexture();
            if (softTex != null)
            {
                mat.mainTexture = softTex;
            }

            if (mat.HasProperty("_TintColor"))
            {
                mat.SetColor("_TintColor", color);
            }

            if (mat.HasProperty("_Color"))
            {
                mat.color = color;
            }

            _ownedMaterials.Add(mat);
            return mat;
        }

        private void RefreshVisualColor()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            Color stateColor;
            float lightIntensity;
            if (IsSpent)
            {
                stateColor = new Color(0.35f, 0.35f, 0.35f);
                lightIntensity = 0.45f;
            }
            else if (IsTelegraphing)
            {
                stateColor = new Color(1.0f, 0.85f, 0.15f);
                lightIntensity = 2.8f;
            }
            else if (IsActive)
            {
                stateColor = new Color(1.0f, 0.25f, 0.18f);
                lightIntensity = 3.2f;
            }
            else if (CooldownRemaining > 0.05f)
            {
                stateColor = new Color(0.95f, 0.52f, 0.15f);
                lightIntensity = 1.4f;
            }
            else
            {
                stateColor = new Color(0.22f, 0.95f, 0.45f);
                lightIntensity = 2.1f;
            }

            if (_stateLight != null)
            {
                _stateLight.color = stateColor;
                if (UseCustomPedestalVisual)
                {
                    _stateLight.range = 1.8f;
                    _stateLight.intensity = Mathf.Min(0.85f, lightIntensity * 0.405f);
                }
                else
                {
                    _stateLight.intensity = lightIntensity;
                }
            }

            if (_stateMotes != null)
            {
                ParticleSystem.MainModule main = _stateMotes.main;
                main.startColor = new Color(stateColor.r, stateColor.g, stateColor.b, IsSpent ? 0.35f : 0.95f);
            }

            if (_fallbackHandleLine != null)
            {
                _fallbackHandleLine.startColor = Color.Lerp(new Color(0.36f, 0.24f, 0.14f, 1f), stateColor, 0.25f);
                _fallbackHandleLine.endColor = stateColor;
            }

            for (int i = 0; i < _tintedMaterials.Count; i++)
            {
                Material mat = _tintedMaterials[i];
                if (mat == null)
                {
                    continue;
                }

                if (mat.HasProperty("_Color"))
                {
                    mat.color = stateColor;
                }

                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", stateColor * (IsSpent ? 0.2f : 1.3f));
                }
            }

            LokiPedestalVisualAnimator pedestal = ResolvePairedPedestal();
            if (pedestal != null)
            {
                pedestal.ApplyTrapState(IsTelegraphing, IsActive, CooldownRemaining, IsSpent);
            }
        }
    }

    /// <summary>
    /// Server-authoritative &amp; client-synced controller for all 6 authentic Valheim 1.0 Deathrun
    /// trap archetypes: DrawbridgeDrop, TrollSpringTrap, DvergrBallistaVolley, RollingCrushers
    /// (TreeLog &amp; SnowRoller), ThorObliteratorStrike (Incinerator + lightning Aoe), and
    /// AshlandsFlameJet (Cinder + fire Aoe).
    /// Supports deterministic remote client stations/levers, client drawbridge collider toggling,
    /// zero-ZDO lightning VFX, authoritative DR_TrapImpulse knockback, IDestructible bot avatar hits,
    /// and AI 2.0 zero-allocation trap state queries. Never uses Queue&lt;T&gt; or ZNet.IsDedicated().
    /// </summary>
    public static class TrapController
    {
        private const float BallistaVolleyIntervalSec = 0.45f;
        private const float BallistaBoltSpeed = 34f;
        private const float DrawbridgeDroppedPitchDeg = 82f;

        public static Action<int> OnLocalLeverActivated;
        public static Action<int, string, bool, bool, float, bool> OnTrapStateBroadcast;

        /// <summary>
        /// Raised on server when a trap deals authoritative knockback to a peer (peerUid, impulse, stunSec)
        /// so DeathrunStateMachine can unicast DR_TrapImpulse via DeathrunRpcBus.
        /// </summary>
        public static event Action<long, Vector3, float> OnTrapImpulsePeerRequested;

        /// <summary>
        /// Raised on server when a trap delivers a lethal hit to a player (victimPeerId, trapPos, killerLabel, causeLabel)
        /// so DeathrunStateMachine can drive the 2.5s killcam &amp; Hand of Loki award telemetry.
        /// </summary>
        public static event Action<string, Vector3, string, string> OnTrapKillAttributed;

        private sealed class TrapRuntimeStation
        {
            public int TrapId;
            public TrapStationDef Def;
            public Vector3 LeverWorldPos;
            public float LeverYawDeg;
            public Vector3 EffectWorldPos;
            public LokiTrapLever Lever;
            public GameObject TelegraphBeacon;
            public readonly List<GameObject> RigObjects = new List<GameObject>(4);
            public readonly List<GameObject> ActiveProjectiles = new List<GameObject>(8);
            public readonly List<ZDOID> SpawnedZdos = new List<ZDOID>(12);

            public bool IsTelegraphing;
            public bool IsActive;
            public bool IsSpent;
            public float TelegraphRemaining;
            public float ActiveRemaining;
            public float CooldownRemaining;
            public float SubTickTimer;
            public float LastLightningVfxTime = -10f;
            public float NextClientRigSearchTime;
        }

        private static readonly List<TrapRuntimeStation> Stations = new List<TrapRuntimeStation>(16);
        private static readonly Dictionary<int, TrapRuntimeStation> StationById = new Dictionary<int, TrapRuntimeStation>();
        private static readonly Dictionary<string, int> TrapIdByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        private static readonly Collider[] OverlapHitBuffer = new Collider[64];
        private static readonly List<IDestructible> HitDestructibleScratch = new List<IDestructible>(16);

        private static readonly string[] BallistaBoltPrefabs =
        {
            "TurretBolt",
            "TurretBoltWood",
            "BoltBlackmetal",
            "bow_projectile_needle",
            "bow_projectile"
        };

        private static bool _freeRunActive;
        private static float _lastLocalLeverInteractTime = -10f;
        private static float _lastLokiKillLaughTime = -10f;

        public static bool IsFreeRunActive => _freeRunActive;
        public static int TrapCount => Stations.Count;

        internal static void NotifyLocalLeverInteractAnimationFired()
        {
            _lastLocalLeverInteractTime = Time.unscaledTime;
        }

        /// <summary>
        /// Triggers Valheim 1.0's <c>"laugh"</c> emote on a stationary human Loki
        /// (<c>m_moveDir == Vector3.zero</c>) so Runners watching the 2.5s killcam see Loki laughing.
        /// </summary>
        public static void TriggerStationaryLokiKillLaugh(Player specificLoki = null)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            float now = Time.unscaledTime;
            if ((now - _lastLokiKillLaughTime) < 1.5f)
            {
                return;
            }

            if (specificLoki != null)
            {
                if (TryFireStationaryLaughOnPlayer(specificLoki))
                {
                    _lastLokiKillLaughTime = now;
                }

                return;
            }

            List<Player> players = Player.GetAllPlayers();
            if (players == null)
            {
                return;
            }

            Func<string, DeathrunRole> roleResolver = DeathrunCombatFirewall.ResolvePlayerRole;
            for (int i = 0; i < players.Count; i++)
            {
                Player candidate = players[i];
                if (candidate == null || candidate.IsDead())
                {
                    continue;
                }

                if (roleResolver != null)
                {
                    string peerId = DeathrunCombatFirewall.ResolveNormalizedPeerId(candidate);
                    if (roleResolver(peerId) != DeathrunRole.Loki)
                    {
                        continue;
                    }
                }
                else if (candidate != Player.m_localPlayer)
                {
                    continue;
                }

                if (TryFireStationaryLaughOnPlayer(candidate))
                {
                    _lastLokiKillLaughTime = now;
                    break;
                }
            }
        }

        private static bool TryFireStationaryLaughOnPlayer(Player lokiPlayer)
        {
            if (lokiPlayer == null || lokiPlayer.IsDead())
            {
                return false;
            }

            if (lokiPlayer.m_moveDir != Vector3.zero)
            {
                return false;
            }

            bool isLocalOrOwner = lokiPlayer == Player.m_localPlayer ||
                                  (lokiPlayer.m_nview != null && lokiPlayer.m_nview.IsValid() && lokiPlayer.m_nview.IsOwner());
            if (!isLocalOrOwner)
            {
                return false;
            }

            lokiPlayer.StartEmote("laugh", true);
            return true;
        }

        private static void TryFireLocalLokiInteractForStation(TrapRuntimeStation station)
        {
            if (GUIManager.IsHeadless() || station == null)
            {
                return;
            }

            float now = Time.unscaledTime;
            if ((now - _lastLocalLeverInteractTime) < 0.35f)
            {
                return;
            }

            Player local = Player.m_localPlayer;
            if (local == null || local.IsDead())
            {
                return;
            }

            Func<string, DeathrunRole> roleResolver = DeathrunCombatFirewall.ResolvePlayerRole;
            if (roleResolver != null)
            {
                string peerId = DeathrunCombatFirewall.ResolveNormalizedPeerId(local);
                if (roleResolver(peerId) != DeathrunRole.Loki)
                {
                    return;
                }
            }

            if ((local.transform.position - station.LeverWorldPos).sqrMagnitude <= (16f * 16f))
            {
                _lastLocalLeverInteractTime = now;
                local.m_zanim?.SetTrigger("interact");
            }
        }

        public static bool TryResolveTrapIndex(string trapKey, out int trapId)
        {
            trapId = -1;
            if (string.IsNullOrWhiteSpace(trapKey))
            {
                return false;
            }

            if (TrapIdByKey.TryGetValue(trapKey.Trim(), out trapId))
            {
                return true;
            }

            if (int.TryParse(trapKey.Trim(), out int parsed) && StationById.ContainsKey(parsed))
            {
                trapId = parsed;
                return true;
            }

            return false;
        }

        public static string GetTrapKey(int trapId)
        {
            if (StationById.TryGetValue(trapId, out TrapRuntimeStation station) && station.Def != null)
            {
                return station.Def.TrapId ?? trapId.ToString();
            }

            return trapId.ToString();
        }

        public static string GetTrapDisplayName(int trapId)
        {
            if (StationById.TryGetValue(trapId, out TrapRuntimeStation station) && station.Def != null)
            {
                string raw = !string.IsNullOrEmpty(station.Def.DisplayName)
                    ? station.Def.DisplayName
                    : (station.Def.TrapId ?? station.Def.Archetype.ToString());
                return DeathrunHudOverlay.FormatTrapDisplayName(raw);
            }

            return "Trap " + trapId;
        }

        public static void TriggerPedestalThrowForTrap(int trapId)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (StationById.TryGetValue(trapId, out TrapRuntimeStation station) && station != null)
            {
                if (station.Lever != null)
                {
                    station.Lever.TriggerPairedPedestalThrow();
                    return;
                }

                LokiPedestalVisualAnimator pedestal = LokiPedestalVisualAnimator.FindForTrap(trapId, station.LeverWorldPos);
                pedestal?.TriggerThrow();
            }
        }

        public static bool TryFindNearestReadyTrap(Vector3 worldPos, out int trapId, out string displayName)
        {
            trapId = -1;
            displayName = string.Empty;
            if (_freeRunActive || Stations.Count == 0)
            {
                return false;
            }

            float bestDistSq = float.MaxValue;
            TrapRuntimeStation best = null;
            for (int i = 0; i < Stations.Count; i++)
            {
                TrapRuntimeStation st = Stations[i];
                if (st == null || st.Def == null || st.IsSpent || st.IsTelegraphing || st.IsActive || st.CooldownRemaining > 0.05f)
                {
                    continue;
                }

                float distSq = (st.LeverWorldPos - worldPos).sqrMagnitude;
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    best = st;
                }
            }

            if (best == null)
            {
                return false;
            }

            trapId = best.TrapId;
            displayName = GetTrapDisplayName(best.TrapId);
            return true;
        }

        public static bool TryFindNearestPedestalTrap(
            Vector3 worldPos,
            float maxRange,
            out int trapId,
            out string displayName,
            out bool isReady,
            out bool isActiveOrTelegraph,
            out bool isSpent,
            out float cooldownSec)
        {
            trapId = -1;
            displayName = string.Empty;
            isReady = false;
            isActiveOrTelegraph = false;
            isSpent = false;
            cooldownSec = 0f;

            if (Stations.Count == 0)
            {
                return false;
            }

            float bestDistSq = maxRange * maxRange;
            TrapRuntimeStation best = null;
            for (int i = 0; i < Stations.Count; i++)
            {
                TrapRuntimeStation st = Stations[i];
                if (st == null || st.Def == null)
                {
                    continue;
                }

                float distSq = (st.LeverWorldPos - worldPos).sqrMagnitude;
                if (distSq <= bestDistSq)
                {
                    bestDistSq = distSq;
                    best = st;
                }
            }

            if (best == null)
            {
                return false;
            }

            trapId = best.TrapId;
            displayName = GetTrapDisplayName(best.TrapId);
            isSpent = best.IsSpent;
            isActiveOrTelegraph = best.IsTelegraphing || best.IsActive;
            cooldownSec = Mathf.Max(0f, best.CooldownRemaining);
            isReady = !_freeRunActive && !isSpent && !isActiveOrTelegraph && cooldownSec <= 0.05f;
            return true;
        }

        // --------------------------------------------------------------------
        // AI 2.0 Query API (Zero-Allocation)
        // --------------------------------------------------------------------

        public static bool CanTriggerTrap(string trapId, out float telegraphSec, out bool isSingleUse)
        {
            telegraphSec = 0f;
            isSingleUse = false;

            if (_freeRunActive || !TryResolveTrapIndex(trapId, out int index))
            {
                return false;
            }

            if (!StationById.TryGetValue(index, out TrapRuntimeStation station) || station.Def == null)
            {
                return false;
            }

            telegraphSec = ResolveEffectiveTelegraphSec(station, DeathrunBalanceConfig.Current);
            isSingleUse = station.Def.SingleUsePerRound;

            return !station.IsSpent &&
                   !station.IsTelegraphing &&
                   !station.IsActive &&
                   station.CooldownRemaining <= 0.01f;
        }

        public static void CopyStationInfos(List<TrapStationInfo> dest)
        {
            if (dest == null)
            {
                return;
            }

            dest.Clear();
            DeathrunBalanceData balance = DeathrunBalanceConfig.Current;

            for (int i = 0; i < Stations.Count; i++)
            {
                TrapRuntimeStation st = Stations[i];
                if (st == null || st.Def == null)
                {
                    continue;
                }

                bool canTrigger = !_freeRunActive &&
                                  !st.IsSpent &&
                                  !st.IsTelegraphing &&
                                  !st.IsActive &&
                                  st.CooldownRemaining <= 0.01f;

                dest.Add(new TrapStationInfo
                {
                    TrapIndex = st.TrapId,
                    TrapId = st.Def.TrapId ?? st.TrapId.ToString(),
                    Archetype = st.Def.Archetype,
                    Center = st.EffectWorldPos,
                    LeverPos = st.LeverWorldPos,
                    Radius = st.Def.TriggerRadius,
                    TelegraphSec = ResolveEffectiveTelegraphSec(st, balance),
                    ActiveDurationSec = st.Def.ActiveDurationSec,
                    CooldownRemaining = st.CooldownRemaining,
                    IsSingleUse = st.Def.SingleUsePerRound,
                    CanTrigger = canTrigger,
                    IsTelegraphing = st.IsTelegraphing,
                    IsActive = st.IsActive,
                    IsSpent = st.IsSpent
                });
            }
        }

        public static void SetFreeRunActive(bool freeRun)
        {
            _freeRunActive = freeRun;
            if (freeRun)
            {
                for (int i = 0; i < Stations.Count; i++)
                {
                    TrapRuntimeStation st = Stations[i];
                    if (st.IsTelegraphing || st.IsActive)
                    {
                        DeactivateTrapStationServer(st);
                    }
                }
            }
        }

        // --------------------------------------------------------------------
        // Server & Deterministic Client Station Initialization (DR-1)
        // --------------------------------------------------------------------

        public static void InitializeTrapsServer(CourseSidecarData course, Vector3 origin)
        {
            ClearTraps();
            if (course == null || course.Traps == null)
            {
                return;
            }

            bool isServer = ZNet.instance != null && ZNet.instance.IsServer();

            for (int i = 0; i < course.Traps.Count; i++)
            {
                TrapStationDef def = course.Traps[i];
                if (def == null)
                {
                    continue;
                }

                var station = new TrapRuntimeStation
                {
                    TrapId = i,
                    Def = def,
                    LeverWorldPos = ResolveLeverWorldPos(course, def, origin),
                    LeverYawDeg = ResolveLeverYawDeg(course, def),
                    EffectWorldPos = origin + new Vector3(def.EffectOffset.X, def.EffectOffset.Y, def.EffectOffset.Z)
                };

                station.Lever = SpawnLeverObject(station);
                if (isServer)
                {
                    SpawnTrapRigServer(station);
                }

                Stations.Add(station);
                StationById[station.TrapId] = station;
                if (!string.IsNullOrWhiteSpace(def.TrapId))
                {
                    TrapIdByKey[def.TrapId.Trim()] = station.TrapId;
                }
            }
        }

        public static void InitializeClientStationsFromSidecar(CourseSidecarData sidecar, Vector3 origin)
        {
            if (sidecar == null || sidecar.Traps == null)
            {
                return;
            }

            // Never duplicate stations/levers on listen-server host when InitializeTrapsServer already built them.
            if (ZNet.instance != null && ZNet.instance.IsServer() && Stations.Count > 0)
            {
                return;
            }

            ClearTraps();

            for (int i = 0; i < sidecar.Traps.Count; i++)
            {
                TrapStationDef def = sidecar.Traps[i];
                if (def == null)
                {
                    continue;
                }

                var station = new TrapRuntimeStation
                {
                    TrapId = i,
                    Def = def,
                    LeverWorldPos = ResolveLeverWorldPos(sidecar, def, origin),
                    LeverYawDeg = ResolveLeverYawDeg(sidecar, def),
                    EffectWorldPos = origin + new Vector3(def.EffectOffset.X, def.EffectOffset.Y, def.EffectOffset.Z)
                };

                station.Lever = SpawnLeverObject(station);
                Stations.Add(station);
                StationById[station.TrapId] = station;
                if (!string.IsNullOrWhiteSpace(def.TrapId))
                {
                    TrapIdByKey[def.TrapId.Trim()] = station.TrapId;
                }
            }
        }

        // --------------------------------------------------------------------
        // Server Trigger & Tick Loop
        // --------------------------------------------------------------------

        public static bool TryTriggerTrapServer(string trapKey, DeathrunBalanceData balance, out string reason)
        {
            if (!TryResolveTrapIndex(trapKey, out int trapId))
            {
                reason = "Unknown trap ID.";
                return false;
            }

            return TryTriggerTrapServer(trapId, balance, out reason);
        }

        public static bool TryTriggerTrapServer(int trapId, DeathrunBalanceData balance, out string reason)
        {
            reason = string.Empty;

            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                reason = "Only the server can trigger traps.";
                return false;
            }

            if (_freeRunActive)
            {
                reason = "Traps are disabled during Free-Run.";
                return false;
            }

            if (!StationById.TryGetValue(trapId, out TrapRuntimeStation station))
            {
                reason = $"Trap #{trapId} does not exist.";
                return false;
            }

            if (station.IsSpent)
            {
                reason = "Trap is single-use and already spent.";
                return false;
            }

            if (station.IsTelegraphing || station.IsActive)
            {
                reason = "Trap is already active.";
                return false;
            }

            if (station.CooldownRemaining > 0.01f)
            {
                reason = $"Trap cooling down ({station.CooldownRemaining:0.0}s).";
                return false;
            }

            float telegraph = ResolveEffectiveTelegraphSec(station, balance);

            station.IsTelegraphing = true;
            station.IsActive = false;
            station.TelegraphRemaining = Mathf.Max(0.1f, telegraph);
            station.SubTickTimer = 0f;

            SpawnTelegraphVisual(station);
            SyncStationZdoState(station, active: true);
            TryFireLocalLokiInteractForStation(station);
            TriggerPedestalThrowForTrap(station.TrapId);
            NotifyStationState(station);
            return true;
        }

        public static void TickServer(float dt, DeathrunBalanceData balance)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f)
            {
                return;
            }

            float cooldownScale = balance != null ? Mathf.Clamp(balance.TrapCooldownScale, 0.25f, 4.0f) : 1.0f;

            for (int i = 0; i < Stations.Count; i++)
            {
                TrapRuntimeStation station = Stations[i];

                if (station.IsTelegraphing)
                {
                    station.TelegraphRemaining -= dt;
                    if (station.TelegraphRemaining <= 0f)
                    {
                        station.IsTelegraphing = false;
                        ClearTelegraphVisual(station);
                        ExecuteTrapArchetypeServer(station);
                        station.IsActive = true;
                        station.ActiveRemaining = Mathf.Max(0.25f, station.Def.ActiveDurationSec);
                        station.SubTickTimer = 0f;
                        NotifyStationState(station);
                    }
                    continue;
                }

                if (station.IsActive)
                {
                    station.ActiveRemaining -= dt;
                    TickActiveTrapServer(station, dt);

                    if (station.ActiveRemaining <= 0f)
                    {
                        DeactivateTrapStationServer(station);
                        if (station.Def.SingleUsePerRound)
                        {
                            station.IsSpent = true;
                            station.CooldownRemaining = 0f;
                        }
                        else
                        {
                            station.CooldownRemaining = Mathf.Max(1.0f, station.Def.CooldownSec * cooldownScale);
                        }

                        NotifyStationState(station);
                    }
                    continue;
                }

                if (station.CooldownRemaining > 0f)
                {
                    station.CooldownRemaining = Mathf.Max(0f, station.CooldownRemaining - dt);
                    if (station.Lever != null)
                    {
                        station.Lever.ApplyState(false, false, station.CooldownRemaining, station.IsSpent);
                    }

                    if (station.CooldownRemaining <= 0f)
                    {
                        if (station.Def.Archetype == TrapArchetype.TrollSpringTrap)
                        {
                            SetTrollTrapRigStateServer(station, Trap.TrapState.Unarmed, 0);
                        }

                        NotifyStationState(station);
                    }
                }
            }
        }

        // --------------------------------------------------------------------
        // Client State Sync, Drawbridge Collider/Hinge & Zero-ZDO VFX (DR-5)
        // --------------------------------------------------------------------

        public static void ApplySyncedTrapStateClient(
            int trapId,
            bool isTelegraphing,
            bool isActive,
            float cooldownRemaining,
            bool isSpent)
        {
            if (!StationById.TryGetValue(trapId, out TrapRuntimeStation station))
            {
                return;
            }

            bool wasTelegraphing = station.IsTelegraphing;
            bool wasActive = station.IsActive;

            station.IsTelegraphing = isTelegraphing;
            station.IsActive = isActive;
            station.CooldownRemaining = Mathf.Max(0f, cooldownRemaining);
            station.IsSpent = isSpent;

            if (station.Lever != null)
            {
                station.Lever.ApplyState(isTelegraphing, isActive, cooldownRemaining, isSpent);
            }

            if (!wasTelegraphing && isTelegraphing)
            {
                TryFireLocalLokiInteractForStation(station);
                TriggerPedestalThrowForTrap(station.TrapId);
            }
            else if (!wasActive && isActive && !wasTelegraphing)
            {
                TriggerPedestalThrowForTrap(station.TrapId);
            }

            if (isTelegraphing && station.TelegraphBeacon == null)
            {
                SpawnTelegraphVisual(station);
            }
            else if (!isTelegraphing && station.TelegraphBeacon != null)
            {
                ClearTelegraphVisual(station);
            }

            if (station.Def != null)
            {
                if (station.Def.Archetype == TrapArchetype.DrawbridgeDrop)
                {
                    ApplyDrawbridgeClientVisualAndColliders(station, isActive);
                }
                else if (station.Def.Archetype == TrapArchetype.ThorObliteratorStrike &&
                         !wasActive &&
                         isActive)
                {
                    SpawnThorLightningVfxLocal(station);
                }
            }
        }

        public static void ApplySyncedTrapStateClient(string trapKey, int stateCode, float remainingSec)
        {
            if (!TryResolveTrapIndex(trapKey, out int trapId))
            {
                return;
            }

            bool isTelegraphing = stateCode == 1;
            bool isActive = stateCode == 2;
            bool isSpent = stateCode == 4;
            float cooldown = stateCode == 3 ? remainingSec : 0f;
            ApplySyncedTrapStateClient(trapId, isTelegraphing, isActive, cooldown, isSpent);
        }

        public static bool TryFindAimedLever(Player localPlayer, float maxRange, out int trapId)
        {
            trapId = -1;
            if (localPlayer == null || Stations.Count == 0)
            {
                return false;
            }

            float limit = maxRange > 0f ? maxRange : 14f;
            UnityEngine.Camera cam = Utils.GetMainCamera();
            Vector3 eyePos = cam != null ? cam.transform.position : localPlayer.transform.position + Vector3.up * 1.6f;
            Vector3 lookDir = cam != null ? cam.transform.forward : localPlayer.GetLookDir();

            float bestScore = -1f;
            int bestId = -1;

            for (int i = 0; i < Stations.Count; i++)
            {
                TrapRuntimeStation station = Stations[i];
                if (station.Lever == null)
                {
                    continue;
                }

                Vector3 leverPos = station.Lever.transform.position;
                Vector3 toLever = leverPos - eyePos;
                float dist = toLever.magnitude;
                if (dist > limit || dist < 0.01f)
                {
                    continue;
                }

                float dot = Vector3.Dot(lookDir.normalized, toLever / dist);
                if (dot < 0.78f)
                {
                    continue;
                }

                float score = dot - (dist / (limit * 4f));
                if (score > bestScore)
                {
                    bestScore = score;
                    bestId = station.TrapId;
                }
            }

            if (bestId >= 0)
            {
                trapId = bestId;
                return true;
            }

            return false;
        }

        public static void ClearTraps()
        {
            bool isServer = ZNet.instance != null && ZNet.instance.IsServer();

            for (int i = 0; i < Stations.Count; i++)
            {
                TrapRuntimeStation st = Stations[i];
                ClearTelegraphVisual(st);

                if (st.Lever != null && st.Lever.gameObject != null)
                {
                    UnityEngine.Object.Destroy(st.Lever.gameObject);
                }

                if (isServer)
                {
                    if (ZDOMan.instance != null)
                    {
                        for (int j = 0; j < st.SpawnedZdos.Count; j++)
                        {
                            DeathrunCourseManager.DestroyNetworkedZdoSafe(st.SpawnedZdos[j]);
                        }
                    }

                    for (int j = 0; j < st.RigObjects.Count; j++)
                    {
                        if (st.RigObjects[j] != null)
                        {
                            DeathrunCourseManager.DestroyGameObjectSafe(st.RigObjects[j]);
                        }
                    }

                    for (int j = 0; j < st.ActiveProjectiles.Count; j++)
                    {
                        if (st.ActiveProjectiles[j] != null)
                        {
                            DeathrunCourseManager.DestroyGameObjectSafe(st.ActiveProjectiles[j]);
                        }
                    }
                }

                st.RigObjects.Clear();
                st.ActiveProjectiles.Clear();
                st.SpawnedZdos.Clear();
            }

            Stations.Clear();
            StationById.Clear();
            TrapIdByKey.Clear();
            _freeRunActive = false;
        }

        // --------------------------------------------------------------------
        // Rig Spawning (Server)
        // --------------------------------------------------------------------

        private static Vector3 ResolveLeverWorldPos(CourseSidecarData course, TrapStationDef def, Vector3 origin)
        {
            float localX = def.LeverOffset.X;
            if (course != null && DeathrunConstants.IsBuiltInGauntletCourse(course.CourseName))
            {
                // Seat all 5 widened 6.0m built-in Gauntlets' Loki trap levers at unified X=13.45m so monumental
                // r=0.72m plinths clear East rails/walls by >= 0.63m while leaving >= 3.53m sprint highway.
                localX = DeathrunConstants.UnifiedLokiPedestalX;
            }

            return origin + new Vector3(localX, def.LeverOffset.Y, def.LeverOffset.Z);
        }

        private static float ResolveLeverYawDeg(CourseSidecarData course, TrapStationDef def)
        {
            bool isBuiltInGauntlet = course != null && DeathrunConstants.IsBuiltInGauntletCourse(course.CourseName);
            float localX = isBuiltInGauntlet ? DeathrunConstants.UnifiedLokiPedestalX : def.LeverOffset.X;
            Vec3Data lokiSpawn = course != null ? course.LokiSpawn : Vec3Data.Zero;
            return DeathrunGroundedMath.ComputePedestalYawForCourse(
                isBuiltInGauntlet,
                localX,
                def.LeverOffset.Z,
                lokiSpawn);
        }

        private static LokiTrapLever SpawnLeverObject(TrapRuntimeStation station)
        {
            var leverObj = new GameObject("Deathrun_LokiLever_" + station.TrapId);
            leverObj.hideFlags = HideFlags.HideAndDontSave;
            int pieceLayer = LayerMask.NameToLayer("piece");
            if (pieceLayer >= 0)
            {
                leverObj.layer = pieceLayer;
            }

            leverObj.transform.position = station.LeverWorldPos - new Vector3(0f, 0.55f, 0f);
            leverObj.transform.rotation = Quaternion.Euler(0f, station.LeverYawDeg, 0f);
            leverObj.transform.localScale = Vector3.one;

            BoxCollider col = leverObj.AddComponent<BoxCollider>();
            col.center = new Vector3(+0.18f, 1.05f, 0f);
            col.size = new Vector3(1.08f, 2.10f, 0.96f);

            LokiTrapLever lever = leverObj.AddComponent<LokiTrapLever>();
            lever.TrapId = station.TrapId;
            lever.TrapKey = station.Def.TrapId ?? station.TrapId.ToString();
            lever.DisplayName = DeathrunHudOverlay.FormatTrapDisplayName(
                string.IsNullOrEmpty(station.Def.DisplayName)
                    ? (station.Def.TrapId ?? station.Def.Archetype.ToString())
                    : station.Def.DisplayName);
            lever.Archetype = station.Def.Archetype;
            lever.ApplyState(false, false, 0f, false);
            return lever;
        }

        private static void SpawnTrapRigServer(TrapRuntimeStation station)
        {
            if (ZNetScene.instance == null)
            {
                return;
            }

            switch (station.Def.Archetype)
            {
                case TrapArchetype.DrawbridgeDrop:
                {
                    // Spawn flush horizontal wood_floor trapdoor planks seated directly in the runner
                    // viaduct deck (NOT vertical piece_drawbridge castle doors which tower upward
                    // into Loki's overlook silhouette when closed!).
                    Vector3[] deckPlankOffsets =
                    {
                        new Vector3(-1.0f, 0f, 0f),
                        new Vector3(1.0f, 0f, 0f)
                    };

                    for (int i = 0; i < deckPlankOffsets.Length; i++)
                    {
                        SpawnTaggedTrapPrefab(
                            "wood_floor",
                            "stone_floor",
                            station.EffectWorldPos + deckPlankOffsets[i],
                            Quaternion.identity,
                            station);
                    }
                    break;
                }

                case TrapArchetype.TrollSpringTrap:
                {
                    Vector3[] offsets =
                    {
                        new Vector3(-1.5f, 0f, 0f),
                        new Vector3(0f, 0f, 0f),
                        new Vector3(1.5f, 0f, 0f)
                    };

                    for (int i = 0; i < offsets.Length; i++)
                    {
                        GameObject trapObj = SpawnTaggedTrapPrefab(
                            "piece_trap_troll",
                            null,
                            station.EffectWorldPos + offsets[i],
                            Quaternion.identity,
                            station);
                        if (trapObj != null)
                        {
                            Trap trap = trapObj.GetComponent<Trap>();
                            if (trap != null)
                            {
                                trap.m_triggeredByPlayers = true;
                                trap.m_triggeredByEnemies = false;
                                trap.m_forceStagger = true;
                                trap.m_startsArmed = false;
                                trap.m_rearmCooldown = 1;
                                trap.UpdateState(Trap.TrapState.Unarmed);
                            }
                        }
                    }
                    break;
                }

                case TrapArchetype.DvergrBallistaVolley:
                {
                    Vector3[] sides =
                    {
                        new Vector3(-4.0f, 0.5f, 0f),
                        new Vector3(4.0f, 0.5f, 0f)
                    };

                    for (int i = 0; i < sides.Length; i++)
                    {
                        Quaternion rot = i == 0 ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.Euler(0f, -90f, 0f);
                        GameObject turretObj = SpawnTaggedTrapPrefab(
                            "piece_turret",
                            null,
                            station.EffectWorldPos + sides[i],
                            rot,
                            station);
                        if (turretObj != null)
                        {
                            Turret turret = turretObj.GetComponent<Turret>();
                            if (turret != null)
                            {
                                turret.m_targetPlayers = false;
                                turret.m_targetEnemies = false;
                                turret.m_targetTamed = false;
                                turret.m_attackCooldown = 0.9f;
                                turret.m_attackWarmup = 0.35f;
                                turret.m_viewDistance = 24f;
                            }
                        }
                    }
                    break;
                }

                case TrapArchetype.ThorObliteratorStrike:
                {
                    SpawnTaggedTrapPrefab(
                        "incinerator",
                        null,
                        station.EffectWorldPos + new Vector3(0f, 0.2f, 0f),
                        Quaternion.identity,
                        station);
                    break;
                }

                case TrapArchetype.RollingCrushers:
                case TrapArchetype.AshlandsFlameJet:
                default:
                    // Dynamic projectiles / flame jets are spawned on activation.
                    break;
            }
        }

        // --------------------------------------------------------------------
        // Execution of all 6 Valheim 1.0 Trap Archetypes (Server)
        // --------------------------------------------------------------------

        private static void ExecuteTrapArchetypeServer(TrapRuntimeStation station)
        {
            switch (station.Def.Archetype)
            {
                case TrapArchetype.DrawbridgeDrop:
                    ExecuteDrawbridgeDrop(station, dropped: true);
                    break;

                case TrapArchetype.TrollSpringTrap:
                    ExecuteTrollSpringTrap(station);
                    break;

                case TrapArchetype.DvergrBallistaVolley:
                    ExecuteBallistaVolley(station, armed: true);
                    break;

                case TrapArchetype.RollingCrushers:
                    ExecuteRollingCrushers(station);
                    break;

                case TrapArchetype.ThorObliteratorStrike:
                    ExecuteThorObliteratorStrike(station);
                    break;

                case TrapArchetype.AshlandsFlameJet:
                    ExecuteAshlandsFlameJet(station);
                    break;
            }
        }

        private static void ExecuteDrawbridgeDrop(TrapRuntimeStation station, bool dropped)
        {
            for (int i = 0; i < station.RigObjects.Count; i++)
            {
                GameObject obj = station.RigObjects[i];
                if (obj == null)
                {
                    continue;
                }

                Door door = obj.GetComponentInChildren<Door>();
                if (door != null)
                {
                    door.SetState(dropped ? 1 : 0);
                }

                ApplyDrawbridgeTransformAndColliders(obj, dropped);
            }
        }

        private static void ExecuteTrollSpringTrap(TrapRuntimeStation station)
        {
            SetTrollTrapRigStateServer(station, Trap.TrapState.Armed, 1);

            for (int i = 0; i < station.RigObjects.Count; i++)
            {
                GameObject obj = station.RigObjects[i];
                if (obj == null)
                {
                    continue;
                }

                Trap trap = obj.GetComponent<Trap>();
                if (trap != null)
                {
                    trap.m_triggeredByPlayers = true;
                    trap.m_forceStagger = true;
                    trap.TriggerTrap();
                }
            }

            ApplyTrapRadiusImpact(
                station,
                station.EffectWorldPos,
                station.Def.TriggerRadius,
                45f,
                16f,
                applyStagger: true,
                isFire: false,
                isLightning: false,
                isPierce: false,
                upwardBoost: 0.65f);
        }

        private static void ExecuteBallistaVolley(TrapRuntimeStation station, bool armed)
        {
            if (armed)
            {
                FireServerBallistaVolley(station);
            }
            else
            {
                CleanupStationDynamicProjectiles(station);
            }
        }

        private static void FireServerBallistaVolley(TrapRuntimeStation station)
        {
            if (ZNetScene.instance == null)
            {
                return;
            }

            GameObject boltPrefab = ResolveBallistaBoltProjectilePrefab();
            Vector3[] origins =
            {
                station.EffectWorldPos + new Vector3(-4.0f, 1.05f, 0f),
                station.EffectWorldPos + new Vector3(4.0f, 1.05f, 0f)
            };

            Vector3[] baseDirs =
            {
                Vector3.right,
                Vector3.left
            };

            for (int i = 0; i < origins.Length; i++)
            {
                Vector3 spawnPos = origins[i];
                Vector3 aimDir = ResolveBallistaAimDirection(station, spawnPos, baseDirs[i]);
                Quaternion rot = Quaternion.LookRotation(aimDir);

                if (boltPrefab != null)
                {
                    GameObject boltObj = UnityEngine.Object.Instantiate(boltPrefab, spawnPos, rot);
                    if (boltObj != null)
                    {
                        TagDynamicProjectile(boltObj, station);

                        Projectile proj = boltObj.GetComponent<Projectile>();
                        if (proj != null)
                        {
                            var hitData = new HitData();
                            hitData.m_damage.m_pierce = 42f;
                            hitData.m_pushForce = 12f;
                            hitData.m_dir = aimDir;
                            hitData.m_point = spawnPos;
                            proj.m_ttl = Mathf.Min(proj.m_ttl > 0f ? proj.m_ttl : 2.2f, 2.2f);
                            proj.Setup(null, aimDir * BallistaBoltSpeed, 0f, hitData, null, null);
                        }
                        else
                        {
                            Rigidbody rb = boltObj.GetComponent<Rigidbody>();
                            if (rb != null)
                            {
                                rb.linearVelocity = aimDir * BallistaBoltSpeed;
                            }
                        }

                        if (boltObj.GetComponent<ZNetView>() == null)
                        {
                            UnityEngine.Object.Destroy(boltObj, 2.2f);
                        }
                    }
                }
            }

            // Authoritative corridor crossfire impact so players & bots inside the volley corridor
            // take reliable pierce damage and knockback independent of Turret ZDO ownership.
            ApplyTrapRadiusImpact(
                station,
                station.EffectWorldPos,
                Mathf.Max(2.5f, station.Def.TriggerRadius * 0.72f),
                32f,
                10f,
                applyStagger: false,
                isFire: false,
                isLightning: false,
                isPierce: true,
                upwardBoost: 0.2f);
        }

        private static void ExecuteRollingCrushers(TrapRuntimeStation station)
        {
            if (ZNetScene.instance == null)
            {
                return;
            }

            if (station.Def.UseSnowRoller)
            {
                GameObject prefab = ZNetScene.instance.GetPrefab("SnowRoller")
                                    ?? ZNetScene.instance.GetPrefab("Beech_log_half");
                if (prefab != null)
                {
                    GameObject rollerObj = UnityEngine.Object.Instantiate(
                        prefab,
                        station.EffectWorldPos + new Vector3(0f, 1.2f, 0f),
                        Quaternion.identity);
                    if (rollerObj != null)
                    {
                        TagDynamicProjectile(rollerObj, station);
                        SnowRoller roller = rollerObj.GetComponent<SnowRoller>();
                        if (roller != null)
                        {
                            roller.Grow(0.35f);
                            if (roller.m_rigidbody != null)
                            {
                                roller.m_rigidbody.AddForce(new Vector3(0f, -2f, -18f), ForceMode.VelocityChange);
                            }
                        }
                        else
                        {
                            Rigidbody rb = rollerObj.GetComponent<Rigidbody>();
                            if (rb != null)
                            {
                                rb.AddForce(new Vector3(0f, -2f, -18f), ForceMode.VelocityChange);
                            }
                        }
                    }
                }
            }
            else
            {
                GameObject prefab = ZNetScene.instance.GetPrefab("Beech_log_half")
                                    ?? ZNetScene.instance.GetPrefab("PineTree_log_half");
                if (prefab != null)
                {
                    GameObject logObj = UnityEngine.Object.Instantiate(
                        prefab,
                        station.EffectWorldPos + new Vector3(0f, 1.0f, 0f),
                        Quaternion.Euler(0f, 90f, 0f));
                    if (logObj != null)
                    {
                        TagDynamicProjectile(logObj, station);
                        TreeLog log = logObj.GetComponent<TreeLog>();
                        if (log != null && log.m_body != null)
                        {
                            log.m_body.AddForce(new Vector3(0f, -1.5f, -16f), ForceMode.VelocityChange);
                        }
                        else
                        {
                            Rigidbody rb = logObj.GetComponent<Rigidbody>();
                            if (rb != null)
                            {
                                rb.AddForce(new Vector3(0f, -1.5f, -16f), ForceMode.VelocityChange);
                            }
                        }
                    }
                }
            }
        }

        private static void ExecuteThorObliteratorStrike(TrapRuntimeStation station)
        {
            for (int i = 0; i < station.RigObjects.Count; i++)
            {
                GameObject obj = station.RigObjects[i];
                if (obj == null)
                {
                    continue;
                }

                Incinerator inc = obj.GetComponent<Incinerator>();
                if (inc != null && inc.m_lightingAOEs != null)
                {
                    inc.m_lightingAOEs.SetActive(true);
                }
            }

            SpawnThorLightningVfxLocal(station);

            ApplyTrapRadiusImpact(
                station,
                station.EffectWorldPos,
                station.Def.TriggerRadius,
                140f,
                18f,
                applyStagger: true,
                isFire: false,
                isLightning: true,
                isPierce: false,
                upwardBoost: 0.45f);
        }

        private static void ExecuteAshlandsFlameJet(TrapRuntimeStation station)
        {
            if (ZNetScene.instance != null)
            {
                GameObject cinderPrefab = ZNetScene.instance.GetPrefab("Cinder");
                if (cinderPrefab != null)
                {
                    Vector3[] ventOffsets =
                    {
                        new Vector3(-3.5f, 0.6f, 0f),
                        new Vector3(3.5f, 0.6f, 0f)
                    };

                    for (int i = 0; i < ventOffsets.Length; i++)
                    {
                        GameObject cinderObj = UnityEngine.Object.Instantiate(
                            cinderPrefab,
                            station.EffectWorldPos + ventOffsets[i],
                            Quaternion.identity);
                        if (cinderObj != null)
                        {
                            TagDynamicProjectile(cinderObj, station);
                            Cinder cinder = cinderObj.GetComponent<Cinder>();
                            if (cinder != null)
                            {
                                Vector3 dir = i == 0 ? new Vector3(9f, 1.2f, 0f) : new Vector3(-9f, 1.2f, 0f);
                                cinder.Setup(dir, 2);
                            }
                        }
                    }
                }
            }

            ApplyTrapRadiusImpact(
                station,
                station.EffectWorldPos,
                station.Def.TriggerRadius,
                32f,
                8f,
                applyStagger: false,
                isFire: true,
                isLightning: false,
                isPierce: false,
                upwardBoost: 0.25f);
        }

        private static void TickActiveTrapServer(TrapRuntimeStation station, float dt)
        {
            station.SubTickTimer += dt;

            if (station.Def.Archetype == TrapArchetype.DvergrBallistaVolley)
            {
                if (station.SubTickTimer >= BallistaVolleyIntervalSec)
                {
                    station.SubTickTimer = 0f;
                    FireServerBallistaVolley(station);
                }
            }
            else if (station.Def.Archetype == TrapArchetype.RollingCrushers)
            {
                if (station.SubTickTimer >= 0.35f)
                {
                    station.SubTickTimer = 0f;
                    for (int i = 0; i < station.ActiveProjectiles.Count; i++)
                    {
                        GameObject proj = station.ActiveProjectiles[i];
                        if (proj == null)
                        {
                            continue;
                        }

                        if (station.Def.UseSnowRoller)
                        {
                            SnowRoller roller = proj.GetComponent<SnowRoller>();
                            if (roller != null)
                            {
                                roller.Grow(0.35f);
                            }
                        }

                        ApplyTrapRadiusImpact(
                            station,
                            proj.transform.position,
                            2.8f,
                            65f,
                            22f,
                            applyStagger: true,
                            isFire: false,
                            isLightning: false,
                            isPierce: false,
                            upwardBoost: 0.4f);
                    }
                }
            }
            else if (station.Def.Archetype == TrapArchetype.AshlandsFlameJet)
            {
                if (station.SubTickTimer >= 0.55f)
                {
                    station.SubTickTimer = 0f;
                    ApplyTrapRadiusImpact(
                        station,
                        station.EffectWorldPos,
                        station.Def.TriggerRadius,
                        22f,
                        6f,
                        applyStagger: false,
                        isFire: true,
                        isLightning: false,
                        isPierce: false,
                        upwardBoost: 0.25f);
                }
            }
        }

        private static void DeactivateTrapStationServer(TrapRuntimeStation station)
        {
            station.IsTelegraphing = false;
            station.IsActive = false;
            ClearTelegraphVisual(station);

            switch (station.Def.Archetype)
            {
                case TrapArchetype.DrawbridgeDrop:
                    ExecuteDrawbridgeDrop(station, dropped: false);
                    break;

                case TrapArchetype.DvergrBallistaVolley:
                    ExecuteBallistaVolley(station, armed: false);
                    break;

                case TrapArchetype.ThorObliteratorStrike:
                {
                    for (int i = 0; i < station.RigObjects.Count; i++)
                    {
                        GameObject obj = station.RigObjects[i];
                        if (obj == null)
                        {
                            continue;
                        }

                        Incinerator inc = obj.GetComponent<Incinerator>();
                        if (inc != null)
                        {
                            inc.StopAOE();
                            if (inc.m_lightingAOEs != null)
                            {
                                inc.m_lightingAOEs.SetActive(false);
                            }
                        }
                    }
                    break;
                }

                case TrapArchetype.TrollSpringTrap:
                {
                    SetTrollTrapRigStateServer(station, Trap.TrapState.Unarmed, 0);
                    break;
                }

                case TrapArchetype.RollingCrushers:
                case TrapArchetype.AshlandsFlameJet:
                {
                    CleanupStationDynamicProjectiles(station);
                    break;
                }
            }

            SyncStationZdoState(station, active: false);
        }

        // --------------------------------------------------------------------
        // Helpers
        // --------------------------------------------------------------------

        private static float ResolveEffectiveTelegraphSec(TrapRuntimeStation station, DeathrunBalanceData balance)
        {
            if (station == null || station.Def == null)
            {
                return 0.5f;
            }

            float telegraph = station.Def.TelegraphSec;
            if (station.Def.Archetype == TrapArchetype.ThorObliteratorStrike &&
                balance != null &&
                balance.ThorTelegraphSec > 0f)
            {
                telegraph = balance.ThorTelegraphSec;
            }

            return Mathf.Max(0.1f, telegraph);
        }

        private static void SetTrollTrapRigStateServer(TrapRuntimeStation station, Trap.TrapState trapState, int zdoState)
        {
            for (int i = 0; i < station.RigObjects.Count; i++)
            {
                GameObject obj = station.RigObjects[i];
                if (obj == null)
                {
                    continue;
                }

                ZNetView nview = obj.GetComponent<ZNetView>();
                if (nview != null && nview.IsValid())
                {
                    ZDO zdo = nview.GetZDO();
                    if (zdo != null)
                    {
                        zdo.Persistent = false;
                        zdo.Set(ZDOVars.s_state, zdoState);
                    }
                }

                Trap trap = obj.GetComponent<Trap>();
                if (trap != null)
                {
                    trap.UpdateState(trapState);
                }
            }
        }

        private static void CleanupStationDynamicProjectiles(TrapRuntimeStation station)
        {
            for (int i = 0; i < station.ActiveProjectiles.Count; i++)
            {
                GameObject proj = station.ActiveProjectiles[i];
                if (proj == null)
                {
                    continue;
                }

                if (proj.GetComponent<ZNetView>() != null)
                {
                    DeathrunCourseManager.DestroyGameObjectSafe(proj);
                    continue;
                }

                Cinder cinder = proj.GetComponent<Cinder>();
                if (cinder != null)
                {
                    cinder.DestroyNow();
                }
                else
                {
                    UnityEngine.Object.Destroy(proj);
                }
            }

            station.ActiveProjectiles.Clear();
        }

        private static void ApplyDrawbridgeClientVisualAndColliders(TrapRuntimeStation station, bool dropped)
        {
            // Prune destroyed entries
            for (int i = station.RigObjects.Count - 1; i >= 0; i--)
            {
                if (station.RigObjects[i] == null)
                {
                    station.RigObjects.RemoveAt(i);
                }
            }

            // On remote clients, lazily locate replicated dr_trap_id == trapId pieces with a 2.0s retry
            // until RigObjects.Count > 0 so drawbridges streaming into zone range after the first RPC still bind.
            const float clientRigRetryIntervalSec = 2.0f;
            float now = Time.unscaledTime;
            if (station.RigObjects.Count == 0 && now >= station.NextClientRigSearchTime)
            {
                station.NextClientRigSearchTime = now + clientRigRetryIntervalSec;
                ZNetView[] allViews = UnityEngine.Object.FindObjectsByType<ZNetView>(FindObjectsSortMode.None);
                float maxDistSq = 18f * 18f;
                for (int i = 0; i < allViews.Length; i++)
                {
                    ZNetView nv = allViews[i];
                    if (nv == null || !nv.IsValid())
                    {
                        continue;
                    }

                    ZDO zdo = nv.GetZDO();
                    if (zdo == null)
                    {
                        continue;
                    }

                    if (zdo.GetInt(DeathrunZdoKeys.TrapId, -1) == station.TrapId &&
                        (nv.transform.position - station.EffectWorldPos).sqrMagnitude <= maxDistSq)
                    {
                        station.RigObjects.Add(nv.gameObject);
                    }
                }
            }

            for (int i = 0; i < station.RigObjects.Count; i++)
            {
                GameObject obj = station.RigObjects[i];
                if (obj != null)
                {
                    ApplyDrawbridgeTransformAndColliders(obj, dropped);
                }
            }
        }

        private static void ApplyDrawbridgeTransformAndColliders(GameObject obj, bool dropped)
        {
            Collider[] cols = obj.GetComponentsInChildren<Collider>(true);
            for (int c = 0; c < cols.Length; c++)
            {
                if (cols[c] != null)
                {
                    cols[c].enabled = !dropped;
                }
            }

            obj.transform.rotation = dropped
                ? Quaternion.Euler(DrawbridgeDroppedPitchDeg, 0f, 0f)
                : Quaternion.identity;
        }

        private static void SpawnThorLightningVfxLocal(TrapRuntimeStation station)
        {
            if (GUIManager.IsHeadless() || ZNetScene.instance == null || station == null)
            {
                return;
            }

            float now = Time.unscaledTime;
            if ((now - station.LastLightningVfxTime) < 0.35f)
            {
                return;
            }

            station.LastLightningVfxTime = now;
            GameObject vfx = DeathrunCourseManager.SpawnVisualOnlyPrefab(
                "fx_Lightning",
                station.EffectWorldPos,
                Quaternion.identity);
            if (vfx != null)
            {
                UnityEngine.Object.Destroy(vfx, 2.5f);
            }
        }

        private static GameObject ResolveBallistaBoltProjectilePrefab()
        {
            if (ZNetScene.instance == null)
            {
                return null;
            }

            for (int i = 0; i < BallistaBoltPrefabs.Length; i++)
            {
                GameObject candidate = ZNetScene.instance.GetPrefab(BallistaBoltPrefabs[i]);
                if (candidate == null)
                {
                    continue;
                }

                if (candidate.GetComponent<Projectile>() != null)
                {
                    return candidate;
                }

                ItemDrop itemDrop = candidate.GetComponent<ItemDrop>();
                if (itemDrop != null &&
                    itemDrop.m_itemData != null &&
                    itemDrop.m_itemData.m_shared != null &&
                    itemDrop.m_itemData.m_shared.m_attack != null &&
                    itemDrop.m_itemData.m_shared.m_attack.m_attackProjectile != null)
                {
                    return itemDrop.m_itemData.m_shared.m_attack.m_attackProjectile;
                }
            }

            return null;
        }

        private static Vector3 ResolveBallistaAimDirection(TrapRuntimeStation station, Vector3 spawnPos, Vector3 fallbackDir)
        {
            Vector3 bestDir = fallbackDir;
            List<Player> players = Player.GetAllPlayers();
            if (players != null)
            {
                float maxDistSq = (station.Def.TriggerRadius + 4f) * (station.Def.TriggerRadius + 4f);
                float bestDistSq = maxDistSq;
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p == null || p.IsDead())
                    {
                        continue;
                    }

                    Vector3 targetPos = p.transform.position + (Vector3.up * 1.0f);
                    float distFromCenterSq = (targetPos - station.EffectWorldPos).sqrMagnitude;
                    if (distFromCenterSq < bestDistSq)
                    {
                        Vector3 toTarget = targetPos - spawnPos;
                        if (toTarget.sqrMagnitude > 0.25f)
                        {
                            bestDistSq = distFromCenterSq;
                            bestDir = toTarget.normalized;
                        }
                    }
                }
            }

            return bestDir.sqrMagnitude > 0.001f ? bestDir.normalized : Vector3.right;
        }

        private static GameObject SpawnTaggedTrapPrefab(
            string primaryPrefab,
            string fallbackPrefab,
            Vector3 pos,
            Quaternion rot,
            TrapRuntimeStation station)
        {
            if (ZNetScene.instance == null)
            {
                return null;
            }

            GameObject prefab = ZNetScene.instance.GetPrefab(primaryPrefab);
            if (prefab == null && !string.IsNullOrEmpty(fallbackPrefab))
            {
                prefab = ZNetScene.instance.GetPrefab(fallbackPrefab);
            }

            if (prefab == null)
            {
                return null;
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
                    zdo.Set(DeathrunZdoKeys.CourseInstanceId, DeathrunCourseManager.ActiveCourseInstanceId);
                    zdo.Set(DeathrunZdoKeys.TrapId, station.TrapId);
                    zdo.Set(DeathrunZdoKeys.TrapActive, false);
                    station.SpawnedZdos.Add(zdo.m_uid);
                    DeathrunCourseManager.RegisterTrackedCourseZdo(zdo.m_uid);
                }
            }

            station.RigObjects.Add(obj);
            return obj;
        }

        private static void TagDynamicProjectile(GameObject obj, TrapRuntimeStation station)
        {
            if (obj == null)
            {
                return;
            }

            ZNetView nview = obj.GetComponent<ZNetView>();
            if (nview != null)
            {
                ZDO zdo = nview.GetZDO();
                if (zdo != null && zdo.IsValid())
                {
                    zdo.Persistent = false;
                    zdo.Set(DeathrunZdoKeys.CoursePiece, true);
                    zdo.Set(DeathrunZdoKeys.CourseInstanceId, DeathrunCourseManager.ActiveCourseInstanceId);
                    zdo.Set(DeathrunZdoKeys.TrapId, station.TrapId);
                    station.SpawnedZdos.Add(zdo.m_uid);
                    DeathrunCourseManager.RegisterTrackedCourseZdo(zdo.m_uid);
                }
            }

            station.ActiveProjectiles.Add(obj);
        }

        private static void SyncStationZdoState(TrapRuntimeStation station, bool active)
        {
            if (ZDOMan.instance == null)
            {
                return;
            }

            for (int i = 0; i < station.SpawnedZdos.Count; i++)
            {
                ZDO zdo = ZDOMan.instance.GetZDO(station.SpawnedZdos[i]);
                if (zdo != null && zdo.IsValid())
                {
                    zdo.Set(DeathrunZdoKeys.TrapActive, active);
                }
            }
        }

        private static void NotifyStationState(TrapRuntimeStation station)
        {
            if (station.Lever != null)
            {
                station.Lever.ApplyState(
                    station.IsTelegraphing,
                    station.IsActive,
                    station.CooldownRemaining,
                    station.IsSpent);
            }

            OnTrapStateBroadcast?.Invoke(
                station.TrapId,
                station.Def != null ? station.Def.TrapId : station.TrapId.ToString(),
                station.IsTelegraphing,
                station.IsActive,
                station.CooldownRemaining,
                station.IsSpent);
        }

        private static void ApplyTrapRadiusImpact(
            TrapRuntimeStation station,
            Vector3 center,
            float radius,
            float damage,
            float pushForce,
            bool applyStagger,
            bool isFire,
            bool isLightning,
            bool isPierce,
            float upwardBoost)
        {
            string causeLabel = station != null && station.Def != null
                ? DeathrunHudOverlay.FormatTrapDisplayName(
                    string.IsNullOrEmpty(station.Def.DisplayName)
                        ? (station.Def.TrapId ?? station.Def.Archetype.ToString())
                        : station.Def.DisplayName)
                : "Loki Trap";

            List<Player> players = Player.GetAllPlayers();
            float radSq = radius * radius;

            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p == null || p.IsDead())
                    {
                        continue;
                    }

                    Vector3 delta = p.transform.position - center;
                    if (delta.sqrMagnitude > radSq)
                    {
                        continue;
                    }

                    Vector3 pushDir = delta.sqrMagnitude > 0.001f ? delta.normalized : Vector3.back;
                    pushDir.y = upwardBoost;
                    pushDir.Normalize();

                    bool likelyLethal = damage > 0f && p.GetHealth() <= damage;

                    if (damage > 0f)
                    {
                        HitData hit = BuildTrapHitData(p.transform.position, pushDir, damage, pushForce, isFire, isLightning, isPierce);
                        p.Damage(hit);
                    }

                    if (likelyLethal || p.IsDead())
                    {
                        string victimPeerId = ResolvePeerIdForPlayer(p);
                        OnTrapKillAttributed?.Invoke(victimPeerId, center, "Loki", causeLabel);
                        TriggerStationaryLokiKillLaugh();
                    }

                    if (pushForce > 0f)
                    {
                        p.ApplyPushback(pushDir, pushForce);
                        long peerUid = ResolvePeerUidForPlayer(p);
                        OnTrapImpulsePeerRequested?.Invoke(peerUid, pushDir * pushForce, applyStagger ? 0.6f : 0f);
                    }

                    if (applyStagger)
                    {
                        p.Stagger(pushDir);
                    }
                }
            }

            // Also damage physical AI bot avatars (IDestructible non-Player, non-WearNTear targets)
            HitDestructibleScratch.Clear();
            int hitCount = Physics.OverlapSphereNonAlloc(center, radius, OverlapHitBuffer);
            for (int i = 0; i < hitCount; i++)
            {
                Collider col = OverlapHitBuffer[i];
                if (col == null)
                {
                    continue;
                }

                if (col.GetComponentInParent<Player>() != null ||
                    col.GetComponentInParent<WearNTear>() != null ||
                    col.GetComponentInParent<Vagon>() != null ||
                    col.GetComponentInParent<Ship>() != null ||
                    col.GetComponentInParent<TombStone>() != null)
                {
                    continue;
                }

                IDestructible destructible = col.GetComponentInParent<IDestructible>();
                if (destructible == null || HitDestructibleScratch.Contains(destructible))
                {
                    continue;
                }

                if (destructible is Character targetChar &&
                    ValheimDeathrun.Combat.DeathrunCombatFirewall.IsProtectedTamedSurvivalPet(targetChar))
                {
                    continue;
                }

                if (destructible.GetDestructibleType() != DestructibleType.Character &&
                    !destructible.GetType().Name.Contains("BotAvatar"))
                {
                    continue;
                }

                HitDestructibleScratch.Add(destructible);
                Component comp = destructible as Component;
                Vector3 targetPos = comp != null ? comp.transform.position : center;
                Vector3 delta = targetPos - center;
                Vector3 pushDir = delta.sqrMagnitude > 0.001f ? delta.normalized : Vector3.back;
                pushDir.y = upwardBoost;
                pushDir.Normalize();

                HitData botHit = BuildTrapHitData(targetPos, pushDir, Mathf.Max(1f, damage), pushForce, isFire, isLightning, isPierce);
                destructible.Damage(botHit);
            }

            HitDestructibleScratch.Clear();
        }

        private static HitData BuildTrapHitData(
            Vector3 point,
            Vector3 pushDir,
            float damage,
            float pushForce,
            bool isFire,
            bool isLightning,
            bool isPierce)
        {
            var hit = new HitData();
            if (isLightning)
            {
                hit.m_damage.m_lightning = damage;
            }
            else if (isFire)
            {
                hit.m_damage.m_fire = damage;
            }
            else if (isPierce)
            {
                hit.m_damage.m_pierce = damage;
            }
            else
            {
                hit.m_damage.m_blunt = damage;
            }

            hit.m_point = point;
            hit.m_dir = pushDir;
            hit.m_pushForce = pushForce;
            return hit;
        }

        private static long ResolvePeerUidForPlayer(Player player)
        {
            if (player == null)
            {
                return 0L;
            }

            ZDOID charZdoId = player.GetZDOID();
            if (ZNet.instance != null)
            {
                List<ZNetPeer> peers = ZNet.instance.GetPeers();
                if (peers != null)
                {
                    for (int i = 0; i < peers.Count; i++)
                    {
                        ZNetPeer peer = peers[i];
                        if (peer != null && !charZdoId.IsNone() && peer.m_characterID == charZdoId)
                        {
                            return peer.m_uid;
                        }
                    }
                }
            }

            ZNetView nv = player.GetComponent<ZNetView>();
            if (nv != null && nv.IsValid())
            {
                ZDO zdo = nv.GetZDO();
                if (zdo != null)
                {
                    return zdo.GetOwner();
                }
            }

            return ZDOMan.instance != null ? ZDOMan.GetSessionID() : 0L;
        }

        private static string ResolvePeerIdForPlayer(Player player)
        {
            if (player == null)
            {
                return string.Empty;
            }

            ZDOID charZdoId = player.GetZDOID();
            if (ZNet.instance != null)
            {
                List<ZNetPeer> peers = ZNet.instance.GetPeers();
                if (peers != null)
                {
                    for (int i = 0; i < peers.Count; i++)
                    {
                        ZNetPeer peer = peers[i];
                        if (peer != null && !charZdoId.IsNone() && peer.m_characterID == charZdoId && peer.m_socket != null)
                        {
                            string norm = DeathrunPeerIdHelper.NormalizePeerId(peer.m_socket.GetHostName());
                            if (!string.IsNullOrEmpty(norm))
                            {
                                return norm;
                            }
                        }
                    }
                }
            }

            long playerId = player.GetPlayerID();
            return playerId != 0L ? "local_" + playerId : "local_host";
        }

        private static GameObject _visualStagingHolder;
        private static Texture2D _softRadialParticleTex;

        internal static void DisposeSharedAssets()
        {
            if (_softRadialParticleTex != null)
            {
                UnityEngine.Object.Destroy(_softRadialParticleTex);
                _softRadialParticleTex = null;
            }

            if (_visualStagingHolder != null)
            {
                UnityEngine.Object.Destroy(_visualStagingHolder);
                _visualStagingHolder = null;
            }
        }

        internal static Texture2D EnsureSoftRadialParticleTexture()
        {
            if (_softRadialParticleTex != null)
            {
                return _softRadialParticleTex;
            }

            if (GUIManager.IsHeadless())
            {
                return null;
            }

            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false);
            tex.name = "Deathrun_TrapSoftRadialTex";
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
            _softRadialParticleTex = tex;
            return _softRadialParticleTex;
        }

        private sealed class TelegraphMaterialCleanup : MonoBehaviour
        {
            private readonly List<Material> _materials = new List<Material>(4);

            public void Track(Material mat)
            {
                if (mat != null)
                {
                    _materials.Add(mat);
                }
            }

            private void OnDestroy()
            {
                for (int i = 0; i < _materials.Count; i++)
                {
                    if (_materials[i] != null)
                    {
                        UnityEngine.Object.Destroy(_materials[i]);
                    }
                }

                _materials.Clear();
            }
        }

        private static Transform EnsureVisualStagingHolder()
        {
            if (_visualStagingHolder == null)
            {
                _visualStagingHolder = new GameObject("Deathrun_TrapVisualStaging");
                _visualStagingHolder.hideFlags = HideFlags.HideAndDontSave;
                _visualStagingHolder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_visualStagingHolder);
            }
            else if (_visualStagingHolder.activeSelf)
            {
                _visualStagingHolder.SetActive(false);
            }

            return _visualStagingHolder.transform;
        }

        internal static GameObject TryInstantiateStrippedVisual(
            string[] candidateNames,
            Transform parent,
            Vector3 localPos,
            Quaternion localRot,
            Vector3 localScale,
            out string resolvedName)
        {
            resolvedName = null;
            if (GUIManager.IsHeadless() || candidateNames == null || candidateNames.Length == 0)
            {
                return null;
            }

            GameObject prefab = null;
            for (int i = 0; i < candidateNames.Length; i++)
            {
                string candidate = candidateNames[i];
                if (string.IsNullOrEmpty(candidate))
                {
                    continue;
                }

                if (ZNetScene.instance != null)
                {
                    prefab = ZNetScene.instance.GetPrefab(candidate);
                }

                if (prefab == null && ObjectDB.instance != null)
                {
                    prefab = ObjectDB.instance.GetItemPrefab(candidate);
                }

                if (prefab != null)
                {
                    resolvedName = candidate;
                    break;
                }
            }

            if (prefab == null)
            {
                return null;
            }

            Transform staging = EnsureVisualStagingHolder();
            GameObject clone = null;
            bool prevForceDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity, staging);
                if (clone != null)
                {
                    StripZeroZdoVisualPrefabImmediate(clone);
                    clone.transform.SetParent(parent, false);
                    clone.transform.localPosition = localPos;
                    clone.transform.localRotation = localRot;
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

        private static void StripZeroZdoVisualPrefabImmediate(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            StripComponentsImmediate<RandomMaterialValues>(root);
            StripComponentsImmediate<MaterialVariation>(root);
            StripComponentsImmediate<EffectArea>(root);
            StripComponentsImmediate<CinderSpawner>(root);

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

            StripComponentsImmediate<SmokeSpawner>(root);
            StripComponentsImmediate<ParticleMist>(root);
            StripComponentsImmediate<StationExtension>(root);
            StripComponentsImmediate<RuneStone>(root);
            StripComponentsImmediate<PrivateArea>(root);
            StripComponentsImmediate<TeleportWorld>(root);
            StripComponentsImmediate<Container>(root);
            StripComponentsImmediate<ArmorStand>(root);
            StripComponentsImmediate<ItemStand>(root);
            StripComponentsImmediate<ItemDrop>(root);
            StripComponentsImmediate<Switch>(root);
            StripComponentsImmediate<Demister>(root);
            StripComponentsImmediate<WispSpawner>(root);
            StripComponentsImmediate<TimedDestruction>(root);
            StripComponentsImmediate<StaticPhysics>(root);
            StripComponentsImmediate<Floating>(root);
            StripComponentsImmediate<ZSyncAnimation>(root);
            StripComponentsImmediate<ZSFX>(root);
            StripComponentsImmediate<WearNTear>(root);
            StripComponentsImmediate<Piece>(root);
            StripComponentsImmediate<ZSyncTransform>(root);
            StripComponentsImmediate<ZNetView>(root);
            StripComponentsImmediate<Joint>(root);
            StripComponentsImmediate<Collider>(root);
            StripComponentsImmediate<Rigidbody>(root);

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

        private static void StripComponentsImmediate<T>(GameObject root) where T : Component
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

        private static Material CreateTelegraphMaterial(Color color, TelegraphMaterialCleanup cleanup, bool useSoftParticleTexture = false)
        {
            Shader shader = useSoftParticleTexture
                ? (Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                   ?? Shader.Find("Particles/Standard Unlit")
                   ?? Shader.Find("Sprites/Default")
                   ?? Shader.Find("Unlit/Color")
                   ?? Shader.Find("Standard"))
                : (Shader.Find("Sprites/Default")
                   ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                   ?? Shader.Find("Unlit/Color")
                   ?? Shader.Find("Standard"));
            if (shader == null)
            {
                return null;
            }

            var mat = new Material(shader);
            mat.hideFlags = HideFlags.HideAndDontSave;
            if (useSoftParticleTexture)
            {
                Texture2D softTex = EnsureSoftRadialParticleTexture();
                if (softTex != null)
                {
                    mat.mainTexture = softTex;
                }
            }

            if (mat.HasProperty("_TintColor"))
            {
                mat.SetColor("_TintColor", color);
            }

            if (mat.HasProperty("_Color"))
            {
                mat.color = color;
            }

            cleanup?.Track(mat);
            return mat;
        }

        private static void SpawnTelegraphVisual(TrapRuntimeStation station)
        {
            ClearTelegraphVisual(station);
            if (GUIManager.IsHeadless())
            {
                return;
            }

            bool isThor = station.Def.Archetype == TrapArchetype.ThorObliteratorStrike;
            Color beaconColor = isThor
                ? new Color(0.35f, 0.85f, 1.0f, 0.90f)
                : new Color(1.0f, 0.72f, 0.12f, 0.90f);

            var beacon = new GameObject("Deathrun_TrapTelegraph_" + station.TrapId);
            beacon.hideFlags = HideFlags.HideAndDontSave;
            beacon.transform.position = station.EffectWorldPos;
            TelegraphMaterialCleanup cleanup = beacon.AddComponent<TelegraphMaterialCleanup>();

            // 1. Real zero-ZDO stripped Valheim beacon anchor + mythic activation VFX
            string anchorName;
            string[] anchorCandidates = isThor
                ? new[] { "piece_groundtorch_blue", "guard_stone", "piece_groundtorch_green" }
                : new[] { "piece_groundtorch_green", "guard_stone", "piece_groundtorch_blue" };
            TryInstantiateStrippedVisual(
                anchorCandidates,
                beacon.transform,
                Vector3.zero,
                Quaternion.identity,
                isThor ? new Vector3(1.15f, 1.15f, 1.15f) : new Vector3(0.90f, 0.90f, 0.90f),
                out anchorName);

            string fxName;
            TryInstantiateStrippedVisual(
                new[] { "fx_GP_Activation", "vfx_LevelUp" },
                beacon.transform,
                new Vector3(0f, 0.25f, 0f),
                Quaternion.identity,
                Vector3.one,
                out fxName);

            // 2. Vertical LineRenderer sky-beam fallback/enhancement
            var beamObj = new GameObject("TelegraphBeamLine");
            beamObj.hideFlags = HideFlags.HideAndDontSave;
            beamObj.transform.SetParent(beacon.transform, false);
            LineRenderer lr = beamObj.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.positionCount = 2;
            lr.SetPosition(0, new Vector3(0f, 0.15f, 0f));
            lr.SetPosition(1, new Vector3(0f, isThor ? 12.0f : 3.8f, 0f));
            lr.startWidth = isThor ? 1.25f : 0.72f;
            lr.endWidth = isThor ? 0.35f : 0.22f;
            lr.startColor = beaconColor;
            lr.endColor = new Color(beaconColor.r, beaconColor.g, beaconColor.b, 0.08f);
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            Material beamMat = CreateTelegraphMaterial(beaconColor, cleanup);
            if (beamMat != null)
            {
                lr.sharedMaterial = beamMat;
            }

            // 3. Rising telegraph sparks ParticleSystem
            var sparksObj = new GameObject("TelegraphSparks");
            sparksObj.hideFlags = HideFlags.HideAndDontSave;
            sparksObj.transform.SetParent(beacon.transform, false);
            sparksObj.transform.localPosition = new Vector3(0f, 0.25f, 0f);
            sparksObj.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            ParticleSystem ps = sparksObj.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = ps.main;
            main.loop = true;
            main.startLifetime = isThor ? 1.4f : 0.9f;
            main.startSpeed = isThor ? 5.5f : 2.6f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.20f);
            main.startColor = beaconColor;
            main.maxParticles = 64;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(isThor ? 32f : 20f);

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 8f;
            shape.radius = isThor ? 1.15f : 0.75f;

            ParticleSystemRenderer psr = sparksObj.GetComponent<ParticleSystemRenderer>();
            Material sparkMat = CreateTelegraphMaterial(beaconColor, cleanup, useSoftParticleTexture: true);
            if (psr != null && sparkMat != null)
            {
                psr.sharedMaterial = sparkMat;
                psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }

            // 4. High-visibility telegraph point Light
            var lightObj = new GameObject("TelegraphLight");
            lightObj.hideFlags = HideFlags.HideAndDontSave;
            lightObj.transform.SetParent(beacon.transform, false);
            lightObj.transform.localPosition = new Vector3(0f, isThor ? 2.4f : 1.4f, 0f);
            Light lightComp = lightObj.AddComponent<Light>();
            lightComp.type = LightType.Point;
            lightComp.color = new Color(beaconColor.r, beaconColor.g, beaconColor.b, 1f);
            lightComp.range = isThor ? 10.0f : 6.5f;
            lightComp.intensity = isThor ? 3.4f : 2.4f;

            station.TelegraphBeacon = beacon;
        }

        private static void ClearTelegraphVisual(TrapRuntimeStation station)
        {
            if (station.TelegraphBeacon != null)
            {
                UnityEngine.Object.Destroy(station.TelegraphBeacon);
                station.TelegraphBeacon = null;
            }
        }
    }
}
