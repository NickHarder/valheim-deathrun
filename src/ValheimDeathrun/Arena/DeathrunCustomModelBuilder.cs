using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using ValheimDeathrun.Match;

namespace ValheimDeathrun.Arena
{
    /// <summary>
    /// Zero-alloc articulated 3D lever throw and proximity/state emission driver for monumental
    /// <c>deathrun_loki_pedestal</c> stations. Headless-gated and never uses Queue&lt;T&gt;.
    /// </summary>
    public sealed class LokiPedestalVisualAnimator : MonoBehaviour
    {
        private const float ProximityHighlightRangeMeters = 4.2f;
        private const float SlamDurationSec = 0.12f;
        private const float RecoilOutEndSec = 0.23f;
        private const float RecoilSettleEndSec = 0.34f;
        private const float PeakSlamAngleDeg = -68f;
        private const float RecoilBounceAngleDeg = -54f;
        private const float HeldAngleDeg = -58f;

        private static readonly int EmissionColorPropId = Shader.PropertyToID("_EmissionColor");
        private static readonly List<LokiPedestalVisualAnimator> ActiveAnimators = new List<LokiPedestalVisualAnimator>(16);

        public int BoundTrapId { get; set; } = -1;
        public bool IsCommandPedestal { get; set; }
        public float CurrentLeverAngleDeg => _currentAngleDeg;

        private Transform _leverPivot;
        private Light _rimLight;
        private Renderer[] _renderers;
        private MaterialPropertyBlock _mpb;
        private Color _baseEmissionColor = new Color(0.22f, 1.0f, 0.48f, 1f) * 1.9f;
        private float _phaseOffset;

        private bool _isTelegraphing;
        private bool _isActive;
        private bool _isSpent;
        private float _cooldownRemaining;
        private float _cooldownTotal;

        private bool _throwAnimActive;
        private float _throwElapsed;
        private float _commandHoldRemaining;
        private float _currentAngleDeg;
        private float _fromAngleDeg;

        public static LokiPedestalVisualAnimator FindForTrap(int trapId, Vector3 worldPos, float maxDist = 2.6f)
        {
            for (int i = 0; i < ActiveAnimators.Count; i++)
            {
                LokiPedestalVisualAnimator anim = ActiveAnimators[i];
                if (anim != null && !anim.IsCommandPedestal && anim.BoundTrapId == trapId)
                {
                    return anim;
                }
            }

            LokiPedestalVisualAnimator nearest = null;
            float bestDistSq = maxDist * maxDist;
            for (int i = 0; i < ActiveAnimators.Count; i++)
            {
                LokiPedestalVisualAnimator anim = ActiveAnimators[i];
                if (anim == null || anim.IsCommandPedestal)
                {
                    continue;
                }

                Vector3 delta = anim.transform.position - worldPos;
                delta.y = 0f;
                float distSq = delta.sqrMagnitude;
                if (distSq <= bestDistSq)
                {
                    bestDistSq = distSq;
                    nearest = anim;
                }
            }

            return nearest;
        }

        public static LokiPedestalVisualAnimator FindNearest(Vector3 worldPos, float maxDist = ProximityHighlightRangeMeters)
        {
            LokiPedestalVisualAnimator nearest = null;
            float bestDistSq = maxDist * maxDist;
            for (int i = 0; i < ActiveAnimators.Count; i++)
            {
                LokiPedestalVisualAnimator anim = ActiveAnimators[i];
                if (anim == null)
                {
                    continue;
                }

                float distSq = (anim.transform.position - worldPos).sqrMagnitude;
                if (distSq <= bestDistSq)
                {
                    bestDistSq = distSq;
                    nearest = anim;
                }
            }

            return nearest;
        }

        public void Initialize(
            Transform leverPivot,
            Light rimLight,
            Color baseEmissionColor,
            Renderer excludedSlotRecessRenderer = null,
            Renderer excludedHousingRenderer = null)
        {
            _leverPivot = leverPivot;
            _rimLight = rimLight;
            _baseEmissionColor = baseEmissionColor;

            Renderer[] allRenderers = GetComponentsInChildren<Renderer>(true);
            if ((excludedSlotRecessRenderer != null || excludedHousingRenderer != null) &&
                allRenderers != null &&
                allRenderers.Length > 0)
            {
                var filtered = new List<Renderer>(allRenderers.Length);
                for (int i = 0; i < allRenderers.Length; i++)
                {
                    Renderer r = allRenderers[i];
                    if (r != null && r != excludedSlotRecessRenderer && r != excludedHousingRenderer)
                    {
                        filtered.Add(r);
                    }
                }

                _renderers = filtered.ToArray();
            }
            else
            {
                _renderers = allRenderers;
            }

            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }

            _phaseOffset = (GetInstanceID() & 255) * 0.173f;
        }

        public void TriggerThrow(float commandHoldSec = 1.15f)
        {
            _throwAnimActive = true;
            _throwElapsed = 0f;
            _fromAngleDeg = _currentAngleDeg;
            if (IsCommandPedestal)
            {
                _commandHoldRemaining = Mathf.Max(0.45f, commandHoldSec);
            }
        }

        public void ApplyTrapState(bool isTelegraphing, bool isActive, float cooldownRemaining, bool isSpent)
        {
            bool wasTriggered = _isTelegraphing || _isActive;
            bool nowTriggered = isTelegraphing || isActive;
            bool wasCooling = _cooldownRemaining > 0.05f;
            bool nowCooling = !nowTriggered && !isSpent && cooldownRemaining > 0.05f;

            _isTelegraphing = isTelegraphing;
            _isActive = isActive;
            _isSpent = isSpent;
            _cooldownRemaining = Mathf.Max(0f, cooldownRemaining);

            if (nowTriggered && !wasTriggered)
            {
                TriggerThrow();
            }

            if (nowCooling)
            {
                if (!wasCooling || _cooldownRemaining > _cooldownTotal)
                {
                    _cooldownTotal = Mathf.Max(0.5f, _cooldownRemaining);
                }
            }
            else if (!nowTriggered)
            {
                _cooldownTotal = 0f;
            }
        }

        private void OnEnable()
        {
            if (!ActiveAnimators.Contains(this))
            {
                ActiveAnimators.Add(this);
            }
        }

        private void OnDisable()
        {
            ActiveAnimators.Remove(this);
        }

        private void OnDestroy()
        {
            ActiveAnimators.Remove(this);
        }

        private void Update()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            UpdateLeverAngle(dt);
            UpdateEmissionAndRimLight();
        }

        private void UpdateLeverAngle(float dt)
        {
            if (_leverPivot == null)
            {
                return;
            }

            if (_commandHoldRemaining > 0f)
            {
                _commandHoldRemaining = Mathf.Max(0f, _commandHoldRemaining - dt);
            }

            if (_throwAnimActive)
            {
                _throwElapsed += dt;
                if (_throwElapsed < SlamDurationSec)
                {
                    float u = Mathf.Clamp01(_throwElapsed / SlamDurationSec);
                    float eased = u * u;
                    _currentAngleDeg = Mathf.Lerp(_fromAngleDeg, PeakSlamAngleDeg, eased);
                }
                else if (_throwElapsed < RecoilOutEndSec)
                {
                    float u = Mathf.Clamp01((_throwElapsed - SlamDurationSec) / (RecoilOutEndSec - SlamDurationSec));
                    _currentAngleDeg = Mathf.Lerp(PeakSlamAngleDeg, RecoilBounceAngleDeg, u);
                }
                else if (_throwElapsed < RecoilSettleEndSec)
                {
                    float u = Mathf.Clamp01((_throwElapsed - RecoilOutEndSec) / (RecoilSettleEndSec - RecoilOutEndSec));
                    _currentAngleDeg = Mathf.Lerp(RecoilBounceAngleDeg, HeldAngleDeg, u);
                }
                else
                {
                    _currentAngleDeg = HeldAngleDeg;
                    _throwAnimActive = false;
                }
            }
            else if (_isTelegraphing || _isActive || _isSpent || _commandHoldRemaining > 0f)
            {
                _currentAngleDeg = Mathf.MoveTowards(_currentAngleDeg, HeldAngleDeg, 180f * dt);
            }
            else if (_cooldownRemaining > 0.05f && _cooldownTotal > 0.05f)
            {
                float progress = 1f - Mathf.Clamp01(_cooldownRemaining / _cooldownTotal);
                float targetAngle = Mathf.Lerp(HeldAngleDeg, 0f, progress);
                _currentAngleDeg = Mathf.MoveTowards(_currentAngleDeg, targetAngle, 95f * dt);
            }
            else
            {
                _currentAngleDeg = Mathf.MoveTowards(_currentAngleDeg, 0f, 110f * dt);
            }

            _leverPivot.localRotation = Quaternion.Euler(0f, 0f, _currentAngleDeg);
        }

        private void UpdateEmissionAndRimLight()
        {
            if (_renderers == null || _renderers.Length == 0)
            {
                return;
            }

            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }

            bool isNearPlayer = false;
            Player local = Player.m_localPlayer;
            if (local != null && !local.IsDead())
            {
                float distSq = (local.transform.position - transform.position).sqrMagnitude;
                isNearPlayer = distSq <= (ProximityHighlightRangeMeters * ProximityHighlightRangeMeters);
            }

            float t = Time.time + _phaseOffset;
            Color targetEmission;
            float rimIntensity = 0.48f;
            Color rimColor = new Color(0.28f, 0.95f, 0.62f);

            if (_isSpent)
            {
                targetEmission = new Color(0.22f, 0.28f, 0.26f, 1f) * 0.12f;
                rimIntensity = 0.10f;
                rimColor = new Color(0.32f, 0.36f, 0.34f);
            }
            else if (_isActive || _isTelegraphing || _commandHoldRemaining > 0f)
            {
                float flash = 2.2f + (0.22f * Mathf.Sin(t * 14f));
                targetEmission = _baseEmissionColor * flash;
                rimIntensity = 0.85f;
                rimColor = _isActive ? new Color(1.0f, 0.36f, 0.20f) : new Color(1.0f, 0.86f, 0.24f);
            }
            else if (_cooldownRemaining > 0.05f)
            {
                targetEmission = new Color(1.0f, 0.62f, 0.18f, 1f) * (1.9f * 0.45f);
                rimIntensity = 0.26f;
                rimColor = new Color(0.95f, 0.56f, 0.18f);
            }
            else if (isNearPlayer)
            {
                Color warmEmeraldGold = Color.Lerp(_baseEmissionColor, new Color(0.72f, 1.0f, 0.34f, 1f) * 1.9f, 0.42f);
                targetEmission = warmEmeraldGold * 1.55f;
                rimIntensity = 0.64f;
                rimColor = new Color(0.54f, 1.0f, 0.52f);
            }
            else
            {
                float breath = Mathf.Lerp(0.92f, 1.15f, 0.5f + (0.5f * Mathf.Sin(t * 2.1f)));
                targetEmission = _baseEmissionColor * breath;
                rimIntensity = 0.48f;
            }

            _mpb.SetColor(EmissionColorPropId, targetEmission);
            for (int i = 0; i < _renderers.Length; i++)
            {
                if (_renderers[i] != null)
                {
                    _renderers[i].SetPropertyBlock(_mpb);
                }
            }

            if (_rimLight != null)
            {
                _rimLight.color = rimColor;
                _rimLight.intensity = rimIntensity;
            }
        }
    }

    /// <summary>
    /// Interactive Master Trap Pedestal mounted on Loki's overlook command station.
    /// Implements all 3 Valheim 1.0 Hoverable methods + Interactable, pulling the nearest
    /// Ready viaduct trap and animating its articulated 3D lever arm.
    /// </summary>
    public sealed class LokiCommandPedestalInteractable : MonoBehaviour, Hoverable, Interactable
    {
        public string GetHoverText()
        {
            if (TrapController.TryFindNearestReadyTrap(transform.position, out _, out string readyName))
            {
                string raw = $"Loki Master Trap Pedestal\nNext Ready: <color=#55FF77>{readyName}</color>\n[<color=yellow><b>$KEY_Use</b></color>] Pull Master Lever";
                return DeathrunConfig.LocalizeHoverText(raw);
            }

            return "Loki Master Trap Pedestal\n<color=#FF9933>All Viaduct Traps Cooling Down</color>";
        }

        public string GetHoverName() => "Loki Master Trap Pedestal";

        public float GetHoverOffset() => 1.15f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || user != Player.m_localPlayer)
            {
                return false;
            }

            if (!TrapController.TryFindNearestReadyTrap(transform.position, out int trapId, out _))
            {
                if (user is Player p)
                {
                    p.Message(MessageHud.MessageType.Center, "No Ready viaduct traps right now!", 0, null, false);
                }

                return false;
            }

            user.m_zanim?.SetTrigger("interact");
            TrapController.NotifyLocalLeverInteractAnimationFired();
            GetComponent<LokiPedestalVisualAnimator>()?.TriggerThrow();
            TrapController.OnLocalLeverActivated?.Invoke(trapId);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
    }

    /// <summary>
    /// Swinging Z-axis guillotine axe blade driver for <c>deathrun_pendulum_axe_arch</c>.
    /// Applies deterministic local Runner slash knockback when a Runner steps directly
    /// into the sweeping blade arc during an active Gauntlet run.
    /// </summary>
    public sealed class PendulumAxeSwingAnimator : MonoBehaviour
    {
        public const float MaxSwingDegrees = 24f;

        public float PhaseOffset { get; set; }

        private Transform _swingPivot;
        private float _localSlashCooldownSec;

        public void Initialize(Transform swingPivot, float phaseOffset)
        {
            _swingPivot = swingPivot;
            PhaseOffset = phaseOffset;
        }

        private void Update()
        {
            if (GUIManager.IsHeadless() || _swingPivot == null)
            {
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (_localSlashCooldownSec > 0f)
            {
                _localSlashCooldownSec = Mathf.Max(0f, _localSlashCooldownSec - dt);
            }

            float phase = (Time.time * 2.15f) + PhaseOffset;
            float angleDeg = Mathf.Sin(phase) * MaxSwingDegrees;
            _swingPivot.localRotation = Quaternion.Euler(0f, 0f, angleDeg);

            if (_localSlashCooldownSec > 0f ||
                !DeathrunStateMachine.IsMatchActive ||
                DeathrunStateMachine.CurrentMode != DeathrunGameMode.LokisGauntlet ||
                DeathrunStateMachine.CurrentPhase != DeathrunPhase.Running ||
                DeathrunStateMachine.IsFreeRunActive ||
                DeathrunStateMachine.LocalRole != DeathrunRole.Runner)
            {
                return;
            }

            Player local = Player.m_localPlayer;
            if (local == null || local.IsDead())
            {
                return;
            }

            Vector3 runnerCenter = local.transform.position + (Vector3.up * 1.0f);
            Vector3 bladeHead = _swingPivot.TransformPoint(new Vector3(0f, -2.45f, 0f));
            Vector3 bladeMid = _swingPivot.TransformPoint(new Vector3(0f, -1.85f, 0f));
            if ((runnerCenter - bladeHead).sqrMagnitude <= (1.22f * 1.22f) ||
                (runnerCenter - bladeMid).sqrMagnitude <= (1.05f * 1.05f))
            {
                _localSlashCooldownSec = 0.85f;
                float swingSign = Mathf.Cos(phase) >= 0f ? 1f : -1f;
                Vector3 pushDir = ((transform.right * swingSign) + (Vector3.up * 0.35f)).normalized;

                var hit = new HitData();
                hit.m_damage.m_slash = 28f;
                hit.m_point = runnerCenter;
                hit.m_dir = pushDir;
                hit.m_pushForce = 12f;
                local.Damage(hit);
                local.ApplyPushback(pushDir, 12.5f);
            }
        }
    }

    /// <summary>
    /// Interactive Siege Valkyrie Aegis Pyre implementing all 3 Valheim 1.0 Hoverable methods
    /// + Interactable ([E] Stoke Aegis Pyre: -15 Nails -> +15% Integrity) and zero-alloc
    /// 3.8m proximity warm-ember MaterialPropertyBlock highlight.
    /// </summary>
    public sealed class SiegeAegisPyreInteractable : MonoBehaviour, Hoverable, Interactable
    {
        public const int StokeNailCost = 15;
        public const float ProximityHighlightRangeMeters = 3.8f;

        private static readonly int EmissionColorPropId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color BasePyreEmission = new Color(0.95f, 0.82f, 0.72f, 1f) * 1.85f;
        private static readonly Color WarmEmberHighlight = new Color(1.0f, 0.56f, 0.16f, 1f) * 2.65f;

        private Renderer[] _renderers;
        private MaterialPropertyBlock _mpb;

        private void Awake()
        {
            _renderers = GetComponentsInChildren<Renderer>(true);
            _mpb = new MaterialPropertyBlock();
        }

        private void Update()
        {
            if (GUIManager.IsHeadless() || _renderers == null || _renderers.Length == 0)
            {
                return;
            }

            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }

            float integrityFrac = Mathf.Clamp01(DeathrunStateMachine.SiegeAegisPyreIntegrityPct / 100f);
            bool nearPlayer = false;
            Player local = Player.m_localPlayer;
            if (local != null && !local.IsDead())
            {
                nearPlayer = (local.transform.position - transform.position).sqrMagnitude <=
                             (ProximityHighlightRangeMeters * ProximityHighlightRangeMeters);
            }

            Color emission;
            if (nearPlayer)
            {
                float pulse = 0.92f + (0.16f * Mathf.Sin(Time.time * 5.2f));
                emission = Color.Lerp(BasePyreEmission, WarmEmberHighlight, 0.65f) * (Mathf.Max(0.45f, integrityFrac) * pulse);
            }
            else
            {
                emission = BasePyreEmission * Mathf.Lerp(0.22f, 1.0f, integrityFrac);
            }

            _mpb.SetColor(EmissionColorPropId, emission);
            for (int i = 0; i < _renderers.Length; i++)
            {
                if (_renderers[i] != null)
                {
                    _renderers[i].SetPropertyBlock(_mpb);
                }
            }
        }

        public string GetHoverText()
        {
            int pct = Mathf.Clamp(DeathrunStateMachine.SiegeAegisPyreIntegrityPct, 0, 100);
            if (pct >= 100)
            {
                return $"Valkyrie Aegis Pyre ({pct}% Integrity)\n<color=#88FFAA>Aegis Flame Burning Strong</color>";
            }

            string raw = $"Valkyrie Aegis Pyre ({pct}% Integrity)\n[<color=yellow><b>$KEY_Use</b></color>] Stoke Aegis Pyre (-{StokeNailCost} Nails -> +15% Integrity)";
            return DeathrunConfig.LocalizeHoverText(raw);
        }

        public string GetHoverName() => "Valkyrie Aegis Pyre";

        public float GetHoverOffset() => 1.45f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || !(user is Player player) || player.IsDead())
            {
                return false;
            }

            if (!DeathrunStateMachine.IsMatchActive ||
                DeathrunStateMachine.CurrentMode != DeathrunGameMode.DraugrSiege)
            {
                return false;
            }

            return DeathrunStateMachine.RequestStokeAegisPyreLocal(player);
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
    }

    /// <summary>
    /// Lightweight zero-ZDO client flicker driver for the Valkyrie Hearth-Aegis War Pyre.
    /// Headless-gated and strictly allocation-free (no Queue&lt;T&gt;).
    /// </summary>
    public sealed class SiegePyreFlickerLight : MonoBehaviour
    {
        private Light _fireLight;
        private Light _aegisLight;
        private float _baseFireIntensity = 2.10f;
        private float _baseAegisIntensity = 0.85f;
        private float _phaseOffset;

        public void Initialize(Light fireLight, Light aegisLight, float baseFireIntensity, float baseAegisIntensity)
        {
            _fireLight = fireLight;
            _aegisLight = aegisLight;
            _baseFireIntensity = baseFireIntensity;
            _baseAegisIntensity = baseAegisIntensity;
            _phaseOffset = (GetInstanceID() & 255) * 0.137f;
        }

        private void Update()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            float t = Time.time + _phaseOffset;
            if (_fireLight != null)
            {
                float wave = (Mathf.Sin(t * 7.3f) * 0.12f) + (Mathf.Sin(t * 17.9f) * 0.07f);
                _fireLight.intensity = Mathf.Max(1.25f, _baseFireIntensity * (1f + wave));
            }

            if (_aegisLight != null)
            {
                float shimmer = Mathf.Sin(t * 3.1f) * 0.16f;
                _aegisLight.intensity = Mathf.Max(0.42f, _baseAegisIntensity * (1f + shimmer));
            }
        }
    }

    /// <summary>
    /// Zero-ZDO embedded OBJ + Valheim Custom/Piece &amp; native Valheim glacier ice material loader
    /// for ValheimDeathrun's custom 3D arena models (<c>deathrun_loki_pedestal</c>,
    /// <c>deathrun_frost_obelisk</c>, 5 distinct organic Voronoi sea-ice floes
    /// <c>deathrun_glacier_floe_tile</c> / <c>_02</c>.. <c>_05</c>, <c>deathrun_pendulum_axe_arch</c>,
    /// and <c>deathrun_siege_aegis_pyre</c>).
    /// Parses OBJ geometry verbatim in Unity Left-Handed space (no X-negation, no winding flip),
    /// welds (v, vt, vn) tuples, clones live Valheim native ice or Custom/Piece materials, and tags every
    /// created Mesh, Texture2D, Material, and GameObject with <see cref="HideFlags.HideAndDontSave"/>.
    /// </summary>
    public static class DeathrunCustomModelBuilder
    {
        public const string FrostObeliskModelId = "deathrun_frost_obelisk";
        public const string LokiPedestalModelId = "deathrun_loki_pedestal";
        public const string GlacierFloeTileModelId = "deathrun_glacier_floe_tile";
        public const string GlacierFloe02ModelId = "deathrun_glacier_floe_02";
        public const string GlacierFloe03ModelId = "deathrun_glacier_floe_03";
        public const string GlacierFloe04ModelId = "deathrun_glacier_floe_04";
        public const string GlacierFloe05ModelId = "deathrun_glacier_floe_05";
        public const string PendulumAxeArchModelId = "deathrun_pendulum_axe_arch";
        public const string SiegeAegisPyreModelId = "deathrun_siege_aegis_pyre";

        public static readonly string[] GlacierFloeVariantModelIds =
        {
            GlacierFloeTileModelId,
            GlacierFloe02ModelId,
            GlacierFloe03ModelId,
            GlacierFloe04ModelId,
            GlacierFloe05ModelId
        };

        private static readonly string[] NativeValheimIceDonorPrefabs =
        {
            "ice1",
            "ice_rock1",
            "ice_rock2",
            "mountainkit_int_ice"
        };

        internal const string FrostObeliskTemplatePrefab = "stone_wall_2x1";
        internal const string LokiPedestalTemplatePrefab = "wood_pole_log_4";
        internal const string GlacierFloeTileTemplatePrefab = "stone_wall_2x1";
        internal const string PendulumAxeArchTemplatePrefab = "stone_wall_2x1";
        internal const string SiegeAegisPyreTemplatePrefab = "stone_wall_2x1";

        private static readonly Color FrostObeliskEmissionColor =
            new Color(0.28f, 0.88f, 1.0f, 1f) * 1.95f;

        private static readonly Color LokiPedestalEmissionColor =
            new Color(0.22f, 1.0f, 0.48f, 1f) * 1.9f;

        private static readonly Color GlacierFloeTileEmissionColor =
            new Color(0.35f, 0.85f, 1.0f, 1f) * 0.45f;

        private static readonly Color GlacierIceArcticTint =
            new Color(0.93f, 0.98f, 1.0f, 1f);

        private static readonly Color GlacierIceFrostTopTint =
            new Color(0.96f, 0.99f, 1.0f, 1f);

        private static readonly Color PendulumAxeArchEmissionColor =
            new Color(0.22f, 1.0f, 0.48f, 1f) * 1.85f;

        private static readonly Color SiegeAegisPyreEmissionColor =
            new Color(0.95f, 0.82f, 0.72f, 1f) * 1.85f;

        private static readonly Vector4 IdentityMainTexSt = new Vector4(1f, 1f, 0f, 0f);

        private static readonly Dictionary<string, CachedCustomModel> ModelCache =
            new Dictionary<string, CachedCustomModel>(StringComparer.OrdinalIgnoreCase);

        private static Mesh _lokiPedestalBodyMesh;
        private static Mesh _lokiPedestalHousingMesh;
        private static Mesh _lokiPedestalLeverArmMesh;
        private static Mesh _lokiPedestalSlotRecessMesh;
        private static Material _lokiPedestalSlotRecessMat;
        private static Material _lokiPedestalHousingIronMat;
        private static Vector3 _lokiPedestalLeverPivotOffset = new Vector3(0.580f, 1.440f, 0f);
        private static bool _lokiPedestalSplitAttempted;

        private static Mesh _pendulumArchFrameMesh;
        private static Mesh _pendulumAxeBladeMesh;
        private static bool _pendulumArchSplitAttempted;
        private const float PendulumObjRestTiltNeutralizeDegrees = -13.5f;

        private sealed class CachedCustomModel
        {
            public Mesh Mesh;
            public ParsedObjMeshData Parsed;
            public Texture2D AlbedoTex;
            public Texture2D NormalTex;
            public Texture2D EmissionTex;
            public Material Material;
        }

        private readonly struct ObjVertexTuple : IEquatable<ObjVertexTuple>
        {
            public readonly int V;
            public readonly int Vt;
            public readonly int Vn;

            public ObjVertexTuple(int v, int vt, int vn)
            {
                V = v;
                Vt = vt;
                Vn = vn;
            }

            public bool Equals(ObjVertexTuple other) => V == other.V && Vt == other.Vt && Vn == other.Vn;

            public override bool Equals(object obj) => obj is ObjVertexTuple other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = V;
                    h = (h * 397) ^ Vt;
                    h = (h * 397) ^ Vn;
                    return h;
                }
            }
        }

        internal sealed class ParsedObjMeshData
        {
            public float[] Positions;
            public float[] Uvs;
            public float[] Normals;
            public int[] Triangles;
            public bool HasNormals;
            public int VertexCount => Positions != null ? Positions.Length / 3 : 0;
            public int TriangleCount => Triangles != null ? Triangles.Length / 3 : 0;
        }

        public static GameObject CreateFrostObeliskInstance(
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3? localScale = null,
            string instanceName = null)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            return TryInstantiateModel(
                FrostObeliskModelId,
                FrostObeliskTemplatePrefab,
                FrostObeliskEmissionColor,
                worldPos,
                worldRot,
                localScale ?? Vector3.one,
                string.IsNullOrEmpty(instanceName) ? "Deathrun_FrostObelisk" : instanceName,
                parent);
        }

        public static GameObject CreateLokiPedestalInstance(
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3? localScale = null,
            string instanceName = null)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            string resolvedName = string.IsNullOrWhiteSpace(instanceName)
                ? "Deathrun_LokiPedestal"
                : instanceName.Trim();

            GameObject go = TryInstantiateModel(
                LokiPedestalModelId,
                LokiPedestalTemplatePrefab,
                LokiPedestalEmissionColor,
                worldPos,
                worldRot,
                localScale ?? Vector3.one,
                resolvedName,
                parent);

            if (go != null)
            {
                go.name = resolvedName;

                Transform leverPivotTransform = null;
                Renderer slotRecessRenderer = null;
                Renderer housingRenderer = null;
                if (ModelCache.TryGetValue(LokiPedestalModelId, out CachedCustomModel cached) &&
                    cached != null &&
                    cached.Material != null)
                {
                    EnsureLokiPedestalSplitMeshes(cached);
                    if (_lokiPedestalBodyMesh != null && _lokiPedestalLeverArmMesh != null)
                    {
                        MeshFilter rootMf = go.GetComponent<MeshFilter>();
                        if (rootMf != null)
                        {
                            rootMf.sharedMesh = _lokiPedestalBodyMesh;
                        }

                        // Dark blackened forged-iron lever pivot housing (backplate + twin cheeks) shaded
                        // separately so it matches the charred-timber/slate value range without pale sky glare,
                        // while preserving the warm hammered-bronze pivot bosses on the primary body mesh.
                        if (_lokiPedestalHousingMesh != null)
                        {
                            EnsureLokiPedestalHousingIronMaterial(cached);
                            Material housingMat = _lokiPedestalHousingIronMat != null
                                ? _lokiPedestalHousingIronMat
                                : cached.Material;

                            var housingObj = new GameObject("Deathrun_LokiPedestal_LeverHousing");
                            housingObj.hideFlags = HideFlags.HideAndDontSave;
                            housingObj.transform.SetParent(go.transform, false);
                            housingObj.transform.localPosition = Vector3.zero;
                            housingObj.transform.localRotation = Quaternion.identity;
                            housingObj.transform.localScale = Vector3.one;

                            MeshFilter housingMf = housingObj.AddComponent<MeshFilter>();
                            housingMf.sharedMesh = _lokiPedestalHousingMesh;

                            MeshRenderer housingMr = housingObj.AddComponent<MeshRenderer>();
                            housingMr.sharedMaterial = housingMat;
                            housingMr.shadowCastingMode = ShadowCastingMode.On;
                            housingMr.receiveShadows = true;
                            housingMr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                            housingRenderer = housingMr;
                        }

                        // Deep matte dark-iron/charred-stone recessed lever slot socket seated cleanly inside
                        // the housing cavity (X[0.502..0.646], Y[1.322..1.638], Z[-0.102..+0.102]) with
                        // 3.9cm recess behind the outer iron bezel and zero Z-fighting against cheeks/backplate.
                        EnsureLokiPedestalSlotRecessAssets();
                        if (_lokiPedestalSlotRecessMesh != null && _lokiPedestalSlotRecessMat != null)
                        {
                            bool isMonumental = cached.Mesh != null && cached.Mesh.bounds.max.y >= 1.65f;
                            var slotObj = new GameObject("Deathrun_LokiPedestal_LeverSlotRecess");
                            slotObj.hideFlags = HideFlags.HideAndDontSave;
                            slotObj.transform.SetParent(go.transform, false);
                            slotObj.transform.localPosition = isMonumental
                                ? new Vector3(0.574f, 1.480f, 0f)
                                : new Vector3(0.373f, 0.895f, 0f);
                            slotObj.transform.localRotation = Quaternion.identity;
                            slotObj.transform.localScale = isMonumental
                                ? Vector3.one
                                : new Vector3(0.68f, 0.62f, 0.68f);

                            MeshFilter slotMf = slotObj.AddComponent<MeshFilter>();
                            slotMf.sharedMesh = _lokiPedestalSlotRecessMesh;

                            MeshRenderer slotMr = slotObj.AddComponent<MeshRenderer>();
                            slotMr.sharedMaterial = _lokiPedestalSlotRecessMat;
                            slotMr.shadowCastingMode = ShadowCastingMode.Off;
                            slotMr.receiveShadows = true;
                            slotMr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                            slotRecessRenderer = slotMr;
                        }

                        var pivotObj = new GameObject("Deathrun_LokiPedestal_LeverArmPivot");
                        pivotObj.hideFlags = HideFlags.HideAndDontSave;
                        pivotObj.transform.SetParent(go.transform, false);
                        pivotObj.transform.localPosition = _lokiPedestalLeverPivotOffset;
                        pivotObj.transform.localRotation = Quaternion.identity;
                        pivotObj.transform.localScale = Vector3.one;

                        MeshFilter leverMf = pivotObj.AddComponent<MeshFilter>();
                        leverMf.sharedMesh = _lokiPedestalLeverArmMesh;

                        MeshRenderer leverMr = pivotObj.AddComponent<MeshRenderer>();
                        leverMr.sharedMaterial = cached.Material;
                        leverMr.shadowCastingMode = ShadowCastingMode.On;
                        leverMr.receiveShadows = true;

                        leverPivotTransform = pivotObj.transform;
                    }
                }

                // Tight cool-emerald accent light centered snugly inside the monumental emerald rune belt
                // so ONLY the rune belt glows while the forged-iron lever box and oak stay rich & crisp.
                var rimLightObj = new GameObject("Deathrun_LokiPedestal_EmeraldRimLight");
                rimLightObj.hideFlags = HideFlags.HideAndDontSave;
                rimLightObj.transform.SetParent(go.transform, false);
                rimLightObj.transform.localPosition = new Vector3(0.0f, 0.96f, 0.0f);
                Light rimLight = rimLightObj.AddComponent<Light>();
                rimLight.type = LightType.Point;
                rimLight.color = new Color(0.28f, 0.95f, 0.62f);
                rimLight.range = 1.65f;
                rimLight.intensity = 0.48f;
                rimLight.shadows = LightShadows.None;

                LokiPedestalVisualAnimator animator = go.AddComponent<LokiPedestalVisualAnimator>();
                animator.Initialize(leverPivotTransform, rimLight, LokiPedestalEmissionColor, slotRecessRenderer, housingRenderer);
            }

            return go;
        }

        public static string GetGlacierFloeModelId(int variantIndex)
        {
            int count = GlacierFloeVariantModelIds.Length;
            int idx = ((variantIndex % count) + count) % count;
            return GlacierFloeVariantModelIds[idx];
        }

        private static bool IsGlacierFloeModelId(string modelId)
        {
            if (string.IsNullOrWhiteSpace(modelId))
            {
                return false;
            }

            return modelId.StartsWith("deathrun_glacier_floe", StringComparison.OrdinalIgnoreCase);
        }

        public static GameObject CreateGlacierFloeTileInstance(
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            int variantIndex = 0,
            Vector3? localScale = null,
            bool addCollider = true)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            string modelId = GetGlacierFloeModelId(variantIndex);
            GameObject go = TryInstantiateModel(
                modelId,
                GlacierFloeTileTemplatePrefab,
                GlacierFloeTileEmissionColor,
                worldPos,
                worldRot,
                localScale ?? Vector3.one,
                "Deathrun_GlacierFloe_" + (((variantIndex % 5) + 5) % 5),
                parent);

            if (go == null)
            {
                return null;
            }

            if (addCollider)
            {
                int pieceLayer = LayerMask.NameToLayer("piece");
                if (pieceLayer >= 0)
                {
                    go.layer = pieceLayer;
                }

                MeshFilter mf = go.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    MeshCollider mc = go.AddComponent<MeshCollider>();
                    mc.sharedMesh = mf.sharedMesh;
                    mc.convex = true;
                    mc.isTrigger = false;
                }
            }

            return go;
        }

        public static GameObject CreatePendulumAxeArchInstance(
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3? localScale = null,
            string instanceName = null)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            // Strictly visual collider-free arch so runners sprint cleanly underneath with zero snagging;
            // articulated central guillotine axe swings continuously via PendulumAxeSwingAnimator.
            GameObject go = TryInstantiateModel(
                PendulumAxeArchModelId,
                PendulumAxeArchTemplatePrefab,
                PendulumAxeArchEmissionColor,
                worldPos,
                worldRot,
                localScale ?? Vector3.one,
                string.IsNullOrEmpty(instanceName) ? "Deathrun_PendulumAxeArch" : instanceName,
                parent);

            if (go != null &&
                ModelCache.TryGetValue(PendulumAxeArchModelId, out CachedCustomModel cached) &&
                cached != null &&
                cached.Material != null)
            {
                EnsurePendulumAxeSplitMeshes(cached);
                if (_pendulumArchFrameMesh != null && _pendulumAxeBladeMesh != null)
                {
                    MeshFilter rootMf = go.GetComponent<MeshFilter>();
                    if (rootMf != null)
                    {
                        rootMf.sharedMesh = _pendulumArchFrameMesh;
                    }

                    var pivotObj = new GameObject("PendulumAxeSwingPivot");
                    pivotObj.hideFlags = HideFlags.HideAndDontSave;
                    pivotObj.transform.SetParent(go.transform, false);
                    pivotObj.transform.localPosition = new Vector3(0f, 3.55f, 0f);
                    pivotObj.transform.localRotation = Quaternion.identity;
                    // Uniform 0.86x XY trim around the centered axle ensures +0.22m clean air gap from both stone
                    // arch pillars at peak +-24 deg swing amplitude with zero silhouette distortion.
                    pivotObj.transform.localScale = new Vector3(0.86f, 0.86f, 1f);

                    MeshFilter bladeMf = pivotObj.AddComponent<MeshFilter>();
                    bladeMf.sharedMesh = _pendulumAxeBladeMesh;

                    MeshRenderer bladeMr = pivotObj.AddComponent<MeshRenderer>();
                    bladeMr.sharedMaterial = cached.Material;
                    bladeMr.shadowCastingMode = ShadowCastingMode.On;
                    bladeMr.receiveShadows = true;

                    PendulumAxeSwingAnimator swing = go.AddComponent<PendulumAxeSwingAnimator>();
                    swing.Initialize(pivotObj.transform, Mathf.Abs(worldPos.z) * 0.21f);
                }
            }

            return go;
        }

        public static GameObject CreateSiegeAegisPyreInstance(
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3? localScale = null,
            string instanceName = null)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            GameObject go = TryInstantiateModel(
                SiegeAegisPyreModelId,
                SiegeAegisPyreTemplatePrefab,
                SiegeAegisPyreEmissionColor,
                worldPos,
                worldRot,
                localScale ?? Vector3.one,
                string.IsNullOrEmpty(instanceName) ? "Deathrun_SiegeAegisPyre" : instanceName,
                parent);

            if (go == null)
            {
                return null;
            }

            var fireLightObj = new GameObject("Deathrun_SiegeAegisPyre_FireLight");
            fireLightObj.hideFlags = HideFlags.HideAndDontSave;
            fireLightObj.transform.SetParent(go.transform, false);
            fireLightObj.transform.localPosition = new Vector3(0f, 2.35f, 0f);
            Light fireLight = fireLightObj.AddComponent<Light>();
            fireLight.type = LightType.Point;
            fireLight.color = new Color(1.0f, 0.54f, 0.18f);
            fireLight.range = 14.5f;
            fireLight.intensity = 2.10f;
            fireLight.shadows = LightShadows.None;

            var aegisLightObj = new GameObject("Deathrun_SiegeAegisPyre_AegisLight");
            aegisLightObj.hideFlags = HideFlags.HideAndDontSave;
            aegisLightObj.transform.SetParent(go.transform, false);
            aegisLightObj.transform.localPosition = new Vector3(0f, 1.15f, 0f);
            Light aegisLight = aegisLightObj.AddComponent<Light>();
            aegisLight.type = LightType.Point;
            aegisLight.color = new Color(0.28f, 0.84f, 1.0f);
            aegisLight.range = 7.5f;
            aegisLight.intensity = 0.85f;
            aegisLight.shadows = LightShadows.None;

            SiegePyreFlickerLight flicker = go.AddComponent<SiegePyreFlickerLight>();
            flicker.Initialize(fireLight, aegisLight, 2.10f, 0.85f);

            return go;
        }

        public static GameObject TryInstantiateFrostObelisk(
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3 localScale,
            string instanceName,
            Transform parent)
        {
            return CreateFrostObeliskInstance(parent, worldPos, worldRot, localScale, instanceName);
        }

        public static GameObject TryInstantiateLokiPedestal(
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3 localScale,
            string instanceName,
            Transform parent)
        {
            return CreateLokiPedestalInstance(parent, worldPos, worldRot, localScale, instanceName);
        }

        public static GameObject TryInstantiateModel(
            string modelId,
            string templatePrefabName,
            Color emissionColor,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3 localScale,
            string instanceName,
            Transform parent)
        {
            if (GUIManager.IsHeadless() || string.IsNullOrWhiteSpace(modelId))
            {
                return null;
            }

            CachedCustomModel cached = GetOrLoadModelAssets(modelId.Trim(), templatePrefabName, emissionColor);
            if (cached == null || cached.Mesh == null || cached.Material == null)
            {
                return null;
            }

            string resolvedName = string.IsNullOrWhiteSpace(instanceName) ? modelId : instanceName.Trim();
            var go = new GameObject(resolvedName);
            go.name = resolvedName;
            go.hideFlags = HideFlags.HideAndDontSave;

            if (parent != null)
            {
                go.transform.SetParent(parent, false);
            }

            go.transform.position = worldPos;
            go.transform.rotation = worldRot;
            go.transform.localScale = localScale;

            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = cached.Mesh;

            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = cached.Material;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;

            return go;
        }

        public static void DisposeAll()
        {
            if (GUIManager.IsHeadless())
            {
                ModelCache.Clear();
                return;
            }

            foreach (CachedCustomModel entry in ModelCache.Values)
            {
                if (entry == null)
                {
                    continue;
                }

                if (entry.Material != null)
                {
                    UnityEngine.Object.Destroy(entry.Material);
                }

                if (entry.AlbedoTex != null)
                {
                    UnityEngine.Object.Destroy(entry.AlbedoTex);
                }

                if (entry.NormalTex != null)
                {
                    UnityEngine.Object.Destroy(entry.NormalTex);
                }

                if (entry.EmissionTex != null)
                {
                    UnityEngine.Object.Destroy(entry.EmissionTex);
                }

                if (entry.Mesh != null)
                {
                    UnityEngine.Object.Destroy(entry.Mesh);
                }
            }

            ModelCache.Clear();

            if (_lokiPedestalBodyMesh != null)
            {
                UnityEngine.Object.Destroy(_lokiPedestalBodyMesh);
                _lokiPedestalBodyMesh = null;
            }

            if (_lokiPedestalHousingMesh != null)
            {
                UnityEngine.Object.Destroy(_lokiPedestalHousingMesh);
                _lokiPedestalHousingMesh = null;
            }

            if (_lokiPedestalLeverArmMesh != null)
            {
                UnityEngine.Object.Destroy(_lokiPedestalLeverArmMesh);
                _lokiPedestalLeverArmMesh = null;
            }

            if (_lokiPedestalSlotRecessMesh != null)
            {
                UnityEngine.Object.Destroy(_lokiPedestalSlotRecessMesh);
                _lokiPedestalSlotRecessMesh = null;
            }

            if (_lokiPedestalSlotRecessMat != null)
            {
                UnityEngine.Object.Destroy(_lokiPedestalSlotRecessMat);
                _lokiPedestalSlotRecessMat = null;
            }

            if (_lokiPedestalHousingIronMat != null)
            {
                UnityEngine.Object.Destroy(_lokiPedestalHousingIronMat);
                _lokiPedestalHousingIronMat = null;
            }

            _lokiPedestalSplitAttempted = false;

            if (_pendulumArchFrameMesh != null)
            {
                UnityEngine.Object.Destroy(_pendulumArchFrameMesh);
                _pendulumArchFrameMesh = null;
            }

            if (_pendulumAxeBladeMesh != null)
            {
                UnityEngine.Object.Destroy(_pendulumAxeBladeMesh);
                _pendulumAxeBladeMesh = null;
            }

            _pendulumArchSplitAttempted = false;
        }

        private static void EnsureLokiPedestalSplitMeshes(CachedCustomModel cached)
        {
            if (_lokiPedestalSplitAttempted || cached == null || cached.Parsed == null || cached.Mesh == null)
            {
                return;
            }

            _lokiPedestalSplitAttempted = true;
            bool isMonumental = cached.Mesh.bounds.max.y >= 1.65f;
            _lokiPedestalLeverPivotOffset = isMonumental
                ? new Vector3(0.580f, 1.440f, 0f)
                : new Vector3(0.375f, 0.860f, 0f);

            Func<float, float, float, bool> predicate = isMonumental
                ? (Func<float, float, float, bool>)((cx, cy, cz) => cx > 0.595f && Mathf.Abs(cz) < 0.095f && cy > 1.38f)
                : (Func<float, float, float, bool>)((cx, cy, cz) => cx > 0.385f && Mathf.Abs(cz) < 0.065f && cy > 0.84f);

            if (isMonumental)
            {
                BuildLokiPedestalThreeWayMeshes(
                    cached.Parsed,
                    predicate,
                    _lokiPedestalLeverPivotOffset,
                    out _lokiPedestalBodyMesh,
                    out _lokiPedestalHousingMesh,
                    out _lokiPedestalLeverArmMesh);
            }
            else
            {
                BuildPartitionedMeshes(
                    cached.Parsed,
                    predicate,
                    _lokiPedestalLeverPivotOffset,
                    LokiPedestalModelId + "_BodyMesh",
                    LokiPedestalModelId + "_LeverArmMesh",
                    out _lokiPedestalBodyMesh,
                    out _lokiPedestalLeverArmMesh);
            }
        }

        private static bool IsLokiPedestalPivotHousingVertex(float x, float y, float z)
        {
            return x >= 0.355f && x <= 0.695f &&
                   y >= 1.235f && y <= 1.725f &&
                   Mathf.Abs(z) <= 0.195f;
        }

        private static bool IsLokiPedestalPivotBossOrAxleVertex(float x, float y)
        {
            float dxBoss = x - 0.580f;
            float dyBoss = y - 1.440f;
            if ((dxBoss * dxBoss) + (dyBoss * dyBoss) <= (0.052f * 0.052f))
            {
                return true;
            }

            float dxAxle = x - 0.556f;
            float dyAxle = y - 1.440f;
            return (dxAxle * dxAxle) + (dyAxle * dyAxle) <= (0.045f * 0.045f);
        }

        private static bool IsLokiPedestalPivotHousingTriangle(float[] pos, int p0, int p1, int p2)
        {
            if (!IsLokiPedestalPivotHousingVertex(pos[p0], pos[p0 + 1], pos[p0 + 2]) ||
                !IsLokiPedestalPivotHousingVertex(pos[p1], pos[p1 + 1], pos[p1 + 2]) ||
                !IsLokiPedestalPivotHousingVertex(pos[p2], pos[p2 + 1], pos[p2 + 2]))
            {
                return false;
            }

            // Keep the circular antique-bronze pivot axle bosses and axle on the primary body mesh
            // so warm bronze hardware contrasts cleanly against the blackened forged-iron cheeks.
            bool allOnBossOrAxle =
                IsLokiPedestalPivotBossOrAxleVertex(pos[p0], pos[p0 + 1]) &&
                IsLokiPedestalPivotBossOrAxleVertex(pos[p1], pos[p1 + 1]) &&
                IsLokiPedestalPivotBossOrAxleVertex(pos[p2], pos[p2 + 1]);
            return !allOnBossOrAxle;
        }

        private static void BuildLokiPedestalThreeWayMeshes(
            ParsedObjMeshData parsed,
            Func<float, float, float, bool> isLeverTri,
            Vector3 leverPivotOffset,
            out Mesh bodyMesh,
            out Mesh housingMesh,
            out Mesh leverMesh)
        {
            bodyMesh = null;
            housingMesh = null;
            leverMesh = null;
            if (parsed == null || parsed.Positions == null || parsed.Triangles == null || isLeverTri == null)
            {
                return;
            }

            int triCount = parsed.TriangleCount;
            if (triCount <= 0)
            {
                return;
            }

            var bodyPos = new List<Vector3>(parsed.VertexCount);
            var bodyUv = new List<Vector2>(parsed.VertexCount);
            var bodyNorm = parsed.HasNormals ? new List<Vector3>(parsed.VertexCount) : null;
            var bodyTris = new List<int>(parsed.Triangles.Length);
            var bodyMap = new Dictionary<int, int>(parsed.VertexCount);

            var housePos = new List<Vector3>(128);
            var houseUv = new List<Vector2>(128);
            var houseNorm = parsed.HasNormals ? new List<Vector3>(128) : null;
            var houseTris = new List<int>(512);
            var houseMap = new Dictionary<int, int>(128);

            var leverPos = new List<Vector3>(256);
            var leverUv = new List<Vector2>(256);
            var leverNorm = parsed.HasNormals ? new List<Vector3>(256) : null;
            var leverTris = new List<int>(512);
            var leverMap = new Dictionary<int, int>(256);

            int[] tris = parsed.Triangles;
            float[] pos = parsed.Positions;
            float[] uvs = parsed.Uvs;
            float[] norms = parsed.Normals;

            for (int t = 0; t < triCount; t++)
            {
                int baseIdx = t * 3;
                int i0 = tris[baseIdx];
                int i1 = tris[baseIdx + 1];
                int i2 = tris[baseIdx + 2];

                int p0 = i0 * 3;
                int p1 = i1 * 3;
                int p2 = i2 * 3;

                float cx = (pos[p0] + pos[p1] + pos[p2]) * (1f / 3f);
                float cy = (pos[p0 + 1] + pos[p1 + 1] + pos[p2 + 1]) * (1f / 3f);
                float cz = (pos[p0 + 2] + pos[p1 + 2] + pos[p2 + 2]) * (1f / 3f);

                if (isLeverTri(cx, cy, cz))
                {
                    AppendRemappedVertex(i0, pos, uvs, norms, leverPos, leverUv, leverNorm, leverTris, leverMap, leverPivotOffset);
                    AppendRemappedVertex(i1, pos, uvs, norms, leverPos, leverUv, leverNorm, leverTris, leverMap, leverPivotOffset);
                    AppendRemappedVertex(i2, pos, uvs, norms, leverPos, leverUv, leverNorm, leverTris, leverMap, leverPivotOffset);
                }
                else if (IsLokiPedestalPivotHousingTriangle(pos, p0, p1, p2))
                {
                    AppendRemappedVertex(i0, pos, uvs, norms, housePos, houseUv, houseNorm, houseTris, houseMap, Vector3.zero);
                    AppendRemappedVertex(i1, pos, uvs, norms, housePos, houseUv, houseNorm, houseTris, houseMap, Vector3.zero);
                    AppendRemappedVertex(i2, pos, uvs, norms, housePos, houseUv, houseNorm, houseTris, houseMap, Vector3.zero);
                }
                else
                {
                    AppendRemappedVertex(i0, pos, uvs, norms, bodyPos, bodyUv, bodyNorm, bodyTris, bodyMap, Vector3.zero);
                    AppendRemappedVertex(i1, pos, uvs, norms, bodyPos, bodyUv, bodyNorm, bodyTris, bodyMap, Vector3.zero);
                    AppendRemappedVertex(i2, pos, uvs, norms, bodyPos, bodyUv, bodyNorm, bodyTris, bodyMap, Vector3.zero);
                }
            }

            if (leverTris.Count == 0 || bodyTris.Count == 0)
            {
                return;
            }

            bodyMesh = FinalizePartitionedMesh(LokiPedestalModelId + "_BodyMesh", bodyPos, bodyUv, bodyNorm, bodyTris);
            leverMesh = FinalizePartitionedMesh(LokiPedestalModelId + "_LeverArmMesh", leverPos, leverUv, leverNorm, leverTris);
            if (houseTris.Count > 0)
            {
                housingMesh = FinalizePartitionedMesh(LokiPedestalModelId + "_HousingMesh", housePos, houseUv, houseNorm, houseTris);
            }
        }

        private static void EnsureLokiPedestalHousingIronMaterial(CachedCustomModel cached)
        {
            if (_lokiPedestalHousingIronMat != null || cached == null || cached.Material == null)
            {
                return;
            }

            var mat = new Material(cached.Material)
            {
                name = LokiPedestalModelId + "_HousingIronMat",
                hideFlags = HideFlags.HideAndDontSave
            };

            // Bring the pale-grey lever housing UVs down to cool blackened forged iron matching the
            // pedestal's charred-timber/slate value range, eliminating coastal sky specular glare.
            if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", new Color(0.28f, 0.32f, 0.38f, 1f));
            }

            if (mat.HasProperty("_Metallic"))
            {
                mat.SetFloat("_Metallic", 0.05f);
            }

            if (mat.HasProperty("_Glossiness"))
            {
                mat.SetFloat("_Glossiness", 0.08f);
            }

            if (mat.HasProperty("_Smoothness"))
            {
                mat.SetFloat("_Smoothness", 0.08f);
            }

            if (mat.HasProperty("_SpecularHighlights"))
            {
                mat.SetFloat("_SpecularHighlights", 0f);
            }

            if (mat.HasProperty("_GlossyReflections"))
            {
                mat.SetFloat("_GlossyReflections", 0f);
            }

            mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            mat.EnableKeyword("_GLOSSYREFLECTIONS_OFF");

            if (mat.HasProperty("_EmissionMap"))
            {
                mat.SetTexture("_EmissionMap", null);
            }

            if (mat.HasProperty("_EmissionColor"))
            {
                mat.SetColor("_EmissionColor", Color.black);
            }

            mat.DisableKeyword("_EMISSION");
            _lokiPedestalHousingIronMat = mat;
        }

        private static void EnsureLokiPedestalSlotRecessAssets()
        {
            if (_lokiPedestalSlotRecessMesh == null)
            {
                _lokiPedestalSlotRecessMesh = BuildProceduralBoxMesh(
                    LokiPedestalModelId + "_SlotRecessMesh",
                    0.144f,
                    0.316f,
                    0.204f);
            }

            if (_lokiPedestalSlotRecessMat == null)
            {
                Shader shader =
                    Shader.Find("Standard") ??
                    Shader.Find("Unlit/Color") ??
                    Shader.Find("Custom/Piece") ??
                    Shader.Find("Sprites/Default");
                if (shader != null)
                {
                    var mat = new Material(shader)
                    {
                        name = LokiPedestalModelId + "_SlotRecessMat",
                        hideFlags = HideFlags.HideAndDontSave
                    };

                    Color darkRecess = new Color(0.04f, 0.045f, 0.055f, 1f);
                    if (mat.HasProperty("_Color"))
                    {
                        mat.SetColor("_Color", darkRecess);
                    }

                    if (mat.HasProperty("_Metallic"))
                    {
                        mat.SetFloat("_Metallic", 0.05f);
                    }

                    if (mat.HasProperty("_Glossiness"))
                    {
                        mat.SetFloat("_Glossiness", 0.05f);
                    }

                    if (mat.HasProperty("_Smoothness"))
                    {
                        mat.SetFloat("_Smoothness", 0.05f);
                    }

                    if (mat.HasProperty("_SpecularHighlights"))
                    {
                        mat.SetFloat("_SpecularHighlights", 0f);
                    }

                    if (mat.HasProperty("_GlossyReflections"))
                    {
                        mat.SetFloat("_GlossyReflections", 0f);
                    }

                    mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                    mat.EnableKeyword("_GLOSSYREFLECTIONS_OFF");

                    if (mat.HasProperty("_EmissionColor"))
                    {
                        mat.SetColor("_EmissionColor", Color.black);
                    }

                    mat.DisableKeyword("_EMISSION");
                    _lokiPedestalSlotRecessMat = mat;
                }
            }
        }

        private static Mesh BuildProceduralBoxMesh(string meshName, float sizeX, float sizeY, float sizeZ)
        {
            float hx = sizeX * 0.5f;
            float hy = sizeY * 0.5f;
            float hz = sizeZ * 0.5f;

            var verts = new Vector3[]
            {
                // +X face
                new Vector3( hx, -hy, -hz), new Vector3( hx,  hy, -hz), new Vector3( hx,  hy,  hz), new Vector3( hx, -hy,  hz),
                // -X face
                new Vector3(-hx, -hy,  hz), new Vector3(-hx,  hy,  hz), new Vector3(-hx,  hy, -hz), new Vector3(-hx, -hy, -hz),
                // +Y face
                new Vector3(-hx,  hy, -hz), new Vector3(-hx,  hy,  hz), new Vector3( hx,  hy,  hz), new Vector3( hx,  hy, -hz),
                // -Y face
                new Vector3(-hx, -hy,  hz), new Vector3(-hx, -hy, -hz), new Vector3( hx, -hy, -hz), new Vector3( hx, -hy,  hz),
                // +Z face
                new Vector3( hx, -hy,  hz), new Vector3( hx,  hy,  hz), new Vector3(-hx,  hy,  hz), new Vector3(-hx, -hy,  hz),
                // -Z face
                new Vector3(-hx, -hy, -hz), new Vector3(-hx,  hy, -hz), new Vector3( hx,  hy, -hz), new Vector3( hx, -hy, -hz)
            };

            var norms = new Vector3[]
            {
                Vector3.right, Vector3.right, Vector3.right, Vector3.right,
                Vector3.left, Vector3.left, Vector3.left, Vector3.left,
                Vector3.up, Vector3.up, Vector3.up, Vector3.up,
                Vector3.down, Vector3.down, Vector3.down, Vector3.down,
                Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward,
                Vector3.back, Vector3.back, Vector3.back, Vector3.back
            };

            var uvs = new Vector2[24];
            for (int f = 0; f < 6; f++)
            {
                int b = f * 4;
                uvs[b] = new Vector2(0f, 0f);
                uvs[b + 1] = new Vector2(0f, 1f);
                uvs[b + 2] = new Vector2(1f, 1f);
                uvs[b + 3] = new Vector2(1f, 0f);
            }

            var tris = new int[36];
            for (int f = 0; f < 6; f++)
            {
                int vb = f * 4;
                int tb = f * 6;
                tris[tb] = vb;
                tris[tb + 1] = vb + 1;
                tris[tb + 2] = vb + 2;
                tris[tb + 3] = vb;
                tris[tb + 4] = vb + 2;
                tris[tb + 5] = vb + 3;
            }

            var mesh = new Mesh
            {
                name = meshName,
                hideFlags = HideFlags.HideAndDontSave
            };
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void EnsurePendulumAxeSplitMeshes(CachedCustomModel cached)
        {
            if (_pendulumArchSplitAttempted || cached == null || cached.Parsed == null)
            {
                return;
            }

            _pendulumArchSplitAttempted = true;
            // Capture the full double-headed blade including the outer right crescent tip (|cx| < 1.30, cy < 2.60)
            // so zero blade triangles remain orphaned on the static stone arch frame.
            BuildPartitionedMeshes(
                cached.Parsed,
                (cx, cy, cz) => (Mathf.Abs(cx) < 0.92f && cy < 3.42f) || (Mathf.Abs(cx) < 1.30f && cy < 2.60f),
                new Vector3(0f, 3.55f, 0f),
                PendulumAxeArchModelId + "_FrameMesh",
                PendulumAxeArchModelId + "_AxeBladeMesh",
                out _pendulumArchFrameMesh,
                out _pendulumAxeBladeMesh);

            // Neutralize the +13.5 deg baked rest tilt in deathrun_pendulum_axe_arch.obj so the blade hangs
            // symmetrically vertical at localRotation = identity and swings cleanly +-24 deg without clipping pillars.
            if (_pendulumAxeBladeMesh != null)
            {
                Quaternion restNeutralize = Quaternion.Euler(0f, 0f, PendulumObjRestTiltNeutralizeDegrees);
                Vector3[] verts = _pendulumAxeBladeMesh.vertices;
                for (int i = 0; i < verts.Length; i++)
                {
                    verts[i] = restNeutralize * verts[i];
                }

                _pendulumAxeBladeMesh.vertices = verts;

                Vector3[] norms = _pendulumAxeBladeMesh.normals;
                if (norms != null && norms.Length == verts.Length)
                {
                    for (int i = 0; i < norms.Length; i++)
                    {
                        norms[i] = (restNeutralize * norms[i]).normalized;
                    }

                    _pendulumAxeBladeMesh.normals = norms;
                }

                _pendulumAxeBladeMesh.RecalculateBounds();
                _pendulumAxeBladeMesh.RecalculateTangents();
            }
        }

        private static void BuildPartitionedMeshes(
            ParsedObjMeshData parsed,
            Func<float, float, float, bool> isSecondaryTri,
            Vector3 secondaryPivotOffset,
            string primaryName,
            string secondaryName,
            out Mesh primaryMesh,
            out Mesh secondaryMesh)
        {
            primaryMesh = null;
            secondaryMesh = null;
            if (parsed == null || parsed.Positions == null || parsed.Triangles == null || isSecondaryTri == null)
            {
                return;
            }

            int triCount = parsed.TriangleCount;
            if (triCount <= 0)
            {
                return;
            }

            var primPos = new List<Vector3>(parsed.VertexCount);
            var primUv = new List<Vector2>(parsed.VertexCount);
            var primNorm = parsed.HasNormals ? new List<Vector3>(parsed.VertexCount) : null;
            var primTris = new List<int>(parsed.Triangles.Length);
            var primMap = new Dictionary<int, int>(parsed.VertexCount);

            var secPos = new List<Vector3>(256);
            var secUv = new List<Vector2>(256);
            var secNorm = parsed.HasNormals ? new List<Vector3>(256) : null;
            var secTris = new List<int>(512);
            var secMap = new Dictionary<int, int>(256);

            int[] tris = parsed.Triangles;
            float[] pos = parsed.Positions;
            float[] uvs = parsed.Uvs;
            float[] norms = parsed.Normals;

            for (int t = 0; t < triCount; t++)
            {
                int baseIdx = t * 3;
                int i0 = tris[baseIdx];
                int i1 = tris[baseIdx + 1];
                int i2 = tris[baseIdx + 2];

                int p0 = i0 * 3;
                int p1 = i1 * 3;
                int p2 = i2 * 3;

                float cx = (pos[p0] + pos[p1] + pos[p2]) * (1f / 3f);
                float cy = (pos[p0 + 1] + pos[p1 + 1] + pos[p2 + 1]) * (1f / 3f);
                float cz = (pos[p0 + 2] + pos[p1 + 2] + pos[p2 + 2]) * (1f / 3f);

                if (isSecondaryTri(cx, cy, cz))
                {
                    AppendRemappedVertex(i0, pos, uvs, norms, secPos, secUv, secNorm, secTris, secMap, secondaryPivotOffset);
                    AppendRemappedVertex(i1, pos, uvs, norms, secPos, secUv, secNorm, secTris, secMap, secondaryPivotOffset);
                    AppendRemappedVertex(i2, pos, uvs, norms, secPos, secUv, secNorm, secTris, secMap, secondaryPivotOffset);
                }
                else
                {
                    AppendRemappedVertex(i0, pos, uvs, norms, primPos, primUv, primNorm, primTris, primMap, Vector3.zero);
                    AppendRemappedVertex(i1, pos, uvs, norms, primPos, primUv, primNorm, primTris, primMap, Vector3.zero);
                    AppendRemappedVertex(i2, pos, uvs, norms, primPos, primUv, primNorm, primTris, primMap, Vector3.zero);
                }
            }

            if (secTris.Count == 0 || primTris.Count == 0)
            {
                return;
            }

            primaryMesh = FinalizePartitionedMesh(primaryName, primPos, primUv, primNorm, primTris);
            secondaryMesh = FinalizePartitionedMesh(secondaryName, secPos, secUv, secNorm, secTris);
        }

        private static void AppendRemappedVertex(
            int origIdx,
            float[] pos,
            float[] uvs,
            float[] norms,
            List<Vector3> outPos,
            List<Vector2> outUv,
            List<Vector3> outNorm,
            List<int> outTris,
            Dictionary<int, int> indexMap,
            Vector3 pivotOffset)
        {
            if (!indexMap.TryGetValue(origIdx, out int mapped))
            {
                mapped = outPos.Count;
                indexMap[origIdx] = mapped;

                int p3 = origIdx * 3;
                int p2 = origIdx * 2;
                outPos.Add(new Vector3(pos[p3] - pivotOffset.x, pos[p3 + 1] - pivotOffset.y, pos[p3 + 2] - pivotOffset.z));
                outUv.Add(new Vector2(uvs[p2], uvs[p2 + 1]));
                if (outNorm != null)
                {
                    outNorm.Add(new Vector3(norms[p3], norms[p3 + 1], norms[p3 + 2]));
                }
            }

            outTris.Add(mapped);
        }

        private static Mesh FinalizePartitionedMesh(
            string meshName,
            List<Vector3> vertices,
            List<Vector2> uvs,
            List<Vector3> normals,
            List<int> triangles)
        {
            var mesh = new Mesh
            {
                name = meshName,
                hideFlags = HideFlags.HideAndDontSave
            };

            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            if (normals != null)
            {
                mesh.SetNormals(normals);
            }

            mesh.SetTriangles(triangles, 0);
            if (normals == null)
            {
                mesh.RecalculateNormals();
            }

            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        private static CachedCustomModel GetOrLoadModelAssets(
            string modelId,
            string templatePrefabName,
            Color emissionColor)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            if (ModelCache.TryGetValue(modelId, out CachedCustomModel existing) &&
                existing != null &&
                existing.Mesh != null &&
                existing.Material != null)
            {
                return existing;
            }

            byte[] objBytes = ReadEmbeddedResourceBytes(modelId + ".obj");
            if (objBytes == null || objBytes.Length == 0)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.CustomModel] Embedded OBJ '{modelId}.obj' not found.");
                return null;
            }

            string objText = Encoding.UTF8.GetString(objBytes);
            if (!TryParseObjData(objText, out ParsedObjMeshData parsed))
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.CustomModel] Failed to parse embedded OBJ '{modelId}.obj'.");
                return null;
            }

            Mesh mesh = BuildUnityMesh(parsed, modelId + "_Mesh");
            if (mesh == null)
            {
                return null;
            }

            bool isGlacierFloe = IsGlacierFloeModelId(modelId);
            Texture2D albedoTex = LoadEmbeddedTexture(modelId + "_albedo.png", linear: false);
            Texture2D normalTex = LoadEmbeddedTexture(modelId + "_normal.png", linear: true);
            // Skip pure-black _emission.png GPU textures on all 5 deathrun_glacier_floe* models
            Texture2D emissionTex = isGlacierFloe
                ? null
                : LoadEmbeddedTexture(modelId + "_emission.png", linear: false);

            Material mat = isGlacierFloe
                ? BuildGlacierIceMaterial(modelId, templatePrefabName, albedoTex, normalTex, emissionTex, emissionColor)
                : BuildClonedPieceMaterial(modelId, templatePrefabName, albedoTex, normalTex, emissionTex, emissionColor);

            if (mat == null)
            {
                if (albedoTex != null) UnityEngine.Object.Destroy(albedoTex);
                if (normalTex != null) UnityEngine.Object.Destroy(normalTex);
                if (emissionTex != null) UnityEngine.Object.Destroy(emissionTex);
                UnityEngine.Object.Destroy(mesh);
                return null;
            }

            var cached = new CachedCustomModel
            {
                Mesh = mesh,
                Parsed = parsed,
                AlbedoTex = albedoTex,
                NormalTex = normalTex,
                EmissionTex = emissionTex,
                Material = mat
            };

            ModelCache[modelId] = cached;
            return cached;
        }

        private static Mesh BuildUnityMesh(ParsedObjMeshData parsed, string meshName)
        {
            if (parsed == null || parsed.VertexCount <= 0 || parsed.TriangleCount <= 0)
            {
                return null;
            }

            int vCount = parsed.VertexCount;
            var vertices = new Vector3[vCount];
            var uvs = new Vector2[vCount];
            Vector3[] normals = parsed.HasNormals ? new Vector3[vCount] : null;

            for (int i = 0; i < vCount; i++)
            {
                int p3 = i * 3;
                int p2 = i * 2;
                vertices[i] = new Vector3(parsed.Positions[p3], parsed.Positions[p3 + 1], parsed.Positions[p3 + 2]);
                uvs[i] = new Vector2(parsed.Uvs[p2], parsed.Uvs[p2 + 1]);
                if (normals != null)
                {
                    normals[i] = new Vector3(parsed.Normals[p3], parsed.Normals[p3 + 1], parsed.Normals[p3 + 2]);
                }
            }

            var mesh = new Mesh
            {
                name = meshName,
                hideFlags = HideFlags.HideAndDontSave
            };

            mesh.vertices = vertices;
            mesh.uv = uvs;
            if (normals != null)
            {
                mesh.normals = normals;
            }

            mesh.triangles = parsed.Triangles;

            if (normals == null)
            {
                mesh.RecalculateNormals();
            }

            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        private static Texture2D LoadEmbeddedTexture(string fileName, bool linear)
        {
            byte[] pngBytes = ReadEmbeddedResourceBytes(fileName);
            if (pngBytes == null || pngBytes.Length == 0)
            {
                return null;
            }

            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true, linear: linear)
            {
                name = fileName,
                hideFlags = HideFlags.HideAndDontSave
            };

            if (!ImageConversion.LoadImage(tex, pngBytes, markNonReadable: false))
            {
                UnityEngine.Object.Destroy(tex);
                return null;
            }

            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        private static Material BuildGlacierIceMaterial(
            string modelId,
            string fallbackTemplatePrefabName,
            Texture2D albedoTex,
            Texture2D normalTex,
            Texture2D emissionTex,
            Color emissionColor)
        {
            Material donorIceMat = FindLiveValheimIceDonorMaterial();
            if (donorIceMat != null)
            {
                var iceMat = new Material(donorIceMat)
                {
                    name = modelId + "_NativeIceMat",
                    hideFlags = HideFlags.HideAndDontSave
                };

                string shaderName = iceMat.shader != null ? iceMat.shader.name : string.Empty;
                bool isTriplanarOrNativeGlacierShader =
                    shaderName.IndexOf("StaticRock", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    shaderName.IndexOf("Triplanar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    shaderName.IndexOf("Ice", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    iceMat.HasProperty("_MossTex") ||
                    iceMat.HasProperty("_TopTex");

                bool isStandardUvPieceShader =
                    shaderName.IndexOf("Custom/Piece", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    !isTriplanarOrNativeGlacierShader;

                if (isStandardUvPieceShader)
                {
                    ApplyGlacierUvPbrProperties(iceMat, albedoTex, normalTex, emissionTex, emissionColor);
                }
                else
                {
                    // Preserve Valheim's real native translucent / triplanar glacier shader while gently
                    // tinting pale arctic cyan-white so the floes match Deep North icebergs.
                    if (iceMat.HasProperty("_Color"))
                    {
                        iceMat.SetColor("_Color", GlacierIceArcticTint);
                    }

                    if (iceMat.HasProperty("_MossColor"))
                    {
                        iceMat.SetColor("_MossColor", GlacierIceFrostTopTint);
                    }

                    if (iceMat.HasProperty("_Glossiness"))
                    {
                        iceMat.SetFloat("_Glossiness", Mathf.Max(iceMat.GetFloat("_Glossiness"), 0.65f));
                    }
                }

                return iceMat;
            }

            // Fallback to Custom/Piece with glossy frosty-top / turquoise-cliff Blender PBR textures
            Material fallbackMat = BuildClonedPieceMaterial(
                modelId,
                fallbackTemplatePrefabName,
                albedoTex,
                normalTex,
                emissionTex,
                emissionColor);

            if (fallbackMat != null)
            {
                ApplyGlacierUvPbrProperties(fallbackMat, albedoTex, normalTex, emissionTex, emissionColor);
            }

            return fallbackMat;
        }

        private static void ApplyGlacierUvPbrProperties(
            Material mat,
            Texture2D albedoTex,
            Texture2D normalTex,
            Texture2D emissionTex,
            Color emissionColor)
        {
            if (mat == null)
            {
                return;
            }

            if (albedoTex != null && mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", albedoTex);
                mat.SetTextureScale("_MainTex", Vector2.one);
                mat.SetTextureOffset("_MainTex", Vector2.zero);
            }

            if (mat.HasProperty("_MainTex_ST"))
            {
                mat.SetVector("_MainTex_ST", IdentityMainTexSt);
            }

            if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", GlacierIceArcticTint);
            }

            if (mat.HasProperty("_MetalTex"))
            {
                mat.SetTexture("_MetalTex", null);
            }

            if (mat.HasProperty("_MetallicGlossMap"))
            {
                mat.SetTexture("_MetallicGlossMap", null);
            }

            if (mat.HasProperty("_Metallic"))
            {
                mat.SetFloat("_Metallic", 0.08f);
            }

            if (mat.HasProperty("_Glossiness"))
            {
                mat.SetFloat("_Glossiness", 0.68f);
            }

            if (normalTex != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normalTex);
                mat.SetTextureScale("_BumpMap", Vector2.one);
                mat.SetTextureOffset("_BumpMap", Vector2.zero);
                mat.EnableKeyword("_NORMALMAP");
            }

            if (mat.HasProperty("_BumpScale"))
            {
                mat.SetFloat("_BumpScale", 1.35f);
            }

            if (mat.HasProperty("_RippleDistance"))
            {
                mat.SetFloat("_RippleDistance", 0f);
            }

            if (mat.HasProperty("_ValueNoise"))
            {
                mat.SetFloat("_ValueNoise", 0f);
            }

            if (emissionTex != null)
            {
                if (mat.HasProperty("_EmissionMap"))
                {
                    mat.SetTexture("_EmissionMap", emissionTex);
                }

                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.SetColor("_EmissionColor", emissionColor);
                }

                mat.EnableKeyword("_EMISSION");
            }
            else
            {
                if (mat.HasProperty("_EmissionMap"))
                {
                    mat.SetTexture("_EmissionMap", null);
                }

                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.SetColor("_EmissionColor", Color.black);
                }

                mat.DisableKeyword("_EMISSION");
            }
        }

        private static Material FindLiveValheimIceDonorMaterial()
        {
            if (ZNetScene.instance == null)
            {
                return null;
            }

            for (int i = 0; i < NativeValheimIceDonorPrefabs.Length; i++)
            {
                GameObject prefab = ZNetScene.instance.GetPrefab(NativeValheimIceDonorPrefabs[i]);
                if (prefab == null)
                {
                    continue;
                }

                MeshRenderer[] renderers = prefab.GetComponentsInChildren<MeshRenderer>(true);
                for (int r = 0; r < renderers.Length; r++)
                {
                    MeshRenderer mr = renderers[r];
                    if (mr == null)
                    {
                        continue;
                    }

                    Material[] mats = mr.sharedMaterials;
                    if (mats == null)
                    {
                        continue;
                    }

                    for (int m = 0; m < mats.Length; m++)
                    {
                        Material candidate = mats[m];
                        if (candidate != null && candidate.shader != null)
                        {
                            return candidate;
                        }
                    }
                }
            }

            return null;
        }

        private static Material BuildClonedPieceMaterial(
            string modelId,
            string templatePrefabName,
            Texture2D albedoTex,
            Texture2D normalTex,
            Texture2D emissionTex,
            Color emissionColor)
        {
            Material sourceMat = FindLiveValheimPieceMaterial(templatePrefabName);
            Material mat;
            if (sourceMat != null)
            {
                mat = new Material(sourceMat);
            }
            else
            {
                Shader fallbackShader =
                    Shader.Find("Custom/Piece") ??
                    Shader.Find("Standard") ??
                    Shader.Find("Sprites/Default");
                if (fallbackShader == null)
                {
                    return null;
                }

                mat = new Material(fallbackShader);
            }

            mat.name = modelId + "_Mat";
            mat.hideFlags = HideFlags.HideAndDontSave;

            if (albedoTex != null && mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", albedoTex);
                mat.SetTextureScale("_MainTex", Vector2.one);
                mat.SetTextureOffset("_MainTex", Vector2.zero);
            }

            if (mat.HasProperty("_MainTex_ST"))
            {
                mat.SetVector("_MainTex_ST", IdentityMainTexSt);
            }

            if (mat.HasProperty("_MetalTex"))
            {
                mat.SetTexture("_MetalTex", null);
            }

            if (mat.HasProperty("_MetallicGlossMap"))
            {
                mat.SetTexture("_MetallicGlossMap", null);
            }

            if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", Color.white);
            }

            if (normalTex != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normalTex);
                mat.SetTextureScale("_BumpMap", Vector2.one);
                mat.SetTextureOffset("_BumpMap", Vector2.zero);
                mat.EnableKeyword("_NORMALMAP");
            }

            if (mat.HasProperty("_BumpScale"))
            {
                mat.SetFloat("_BumpScale", 1.35f);
            }

            if (mat.HasProperty("_RippleDistance"))
            {
                mat.SetFloat("_RippleDistance", 0f);
            }

            if (mat.HasProperty("_ValueNoise"))
            {
                mat.SetFloat("_ValueNoise", 0f);
            }

            if (emissionTex != null)
            {
                if (mat.HasProperty("_EmissionMap"))
                {
                    mat.SetTexture("_EmissionMap", emissionTex);
                }

                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.SetColor("_EmissionColor", emissionColor);
                }

                mat.EnableKeyword("_EMISSION");
            }
            else
            {
                if (mat.HasProperty("_EmissionMap"))
                {
                    mat.SetTexture("_EmissionMap", null);
                }

                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.SetColor("_EmissionColor", Color.black);
                }

                mat.DisableKeyword("_EMISSION");
            }
            return mat;
        }

        private static Material FindLiveValheimPieceMaterial(string templatePrefabName)
        {
            if (ZNetScene.instance == null || string.IsNullOrWhiteSpace(templatePrefabName))
            {
                return null;
            }

            GameObject prefab = ZNetScene.instance.GetPrefab(templatePrefabName);
            if (prefab == null)
            {
                return null;
            }

            Renderer[] renderers = prefab.GetComponentsInChildren<Renderer>(true);
            Material fallback = null;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer rend = renderers[i];
                if (rend == null)
                {
                    continue;
                }

                Material[] mats = rend.sharedMaterials;
                if (mats == null)
                {
                    continue;
                }

                for (int m = 0; m < mats.Length; m++)
                {
                    Material candidate = mats[m];
                    if (candidate == null)
                    {
                        continue;
                    }

                    if (candidate.shader != null &&
                        candidate.shader.name.IndexOf("Custom/Piece", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return candidate;
                    }

                    if (fallback == null)
                    {
                        fallback = candidate;
                    }
                }
            }

            return fallback;
        }

        internal static byte[] ReadEmbeddedResourceBytes(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return null;
            }

            Assembly asm = typeof(DeathrunCustomModelBuilder).Assembly;
            string[] names = asm.GetManifestResourceNames();
            string suffix = "." + fileName;

            for (int i = 0; i < names.Length; i++)
            {
                string resName = names[i];
                if (resName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(resName, fileName, StringComparison.OrdinalIgnoreCase))
                {
                    using (Stream stream = asm.GetManifestResourceStream(resName))
                    {
                        if (stream == null)
                        {
                            return null;
                        }

                        using (var ms = new MemoryStream())
                        {
                            stream.CopyTo(ms);
                            return ms.ToArray();
                        }
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Pure-C# OBJ parser preserving exact Unity Left-Handed vertex coordinates and
        /// exact triangle winding order (no X-negation, no triangle reversal), welding (v, vt, vn) tuples.
        /// </summary>
        internal static bool TryParseObjData(string objText, out ParsedObjMeshData result)
        {
            result = null;
            if (string.IsNullOrWhiteSpace(objText))
            {
                return false;
            }

            var rawPos = new List<float>(1024);
            var rawUv = new List<float>(256);
            var rawNorm = new List<float>(1024);

            var outPos = new List<float>(1024);
            var outUv = new List<float>(512);
            var outNorm = new List<float>(1024);
            var outTris = new List<int>(2048);
            var weldMap = new Dictionary<ObjVertexTuple, int>(512);
            var faceVerts = new List<int>(8);

            bool anyNormalAssigned = false;
            bool anyNormalMissing = false;

            using (var reader = new StringReader(objText))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    int len = line.Length;
                    int start = 0;
                    while (start < len && char.IsWhiteSpace(line[start]))
                    {
                        start++;
                    }

                    if (start >= len || line[start] == '#')
                    {
                        continue;
                    }

                    string trimmed = start > 0 ? line.Substring(start) : line;
                    if (trimmed.StartsWith("v ", StringComparison.Ordinal))
                    {
                        string[] parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 4 &&
                            float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
                            float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) &&
                            float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                        {
                            // Unity Left-Handed verbatim — do NOT negate X!
                            rawPos.Add(x);
                            rawPos.Add(y);
                            rawPos.Add(z);
                        }
                    }
                    else if (trimmed.StartsWith("vt ", StringComparison.Ordinal))
                    {
                        string[] parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 3 &&
                            float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float u) &&
                            float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                        {
                            rawUv.Add(u);
                            rawUv.Add(v);
                        }
                    }
                    else if (trimmed.StartsWith("vn ", StringComparison.Ordinal))
                    {
                        string[] parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 4 &&
                            float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float nx) &&
                            float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float ny) &&
                            float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float nz))
                        {
                            // Unity Left-Handed verbatim — do NOT negate X!
                            rawNorm.Add(nx);
                            rawNorm.Add(ny);
                            rawNorm.Add(nz);
                        }
                    }
                    else if (trimmed.StartsWith("f ", StringComparison.Ordinal))
                    {
                        string[] parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length < 4)
                        {
                            continue;
                        }

                        faceVerts.Clear();
                        int posCount = rawPos.Count / 3;
                        int uvCount = rawUv.Count / 2;
                        int normCount = rawNorm.Count / 3;

                        for (int i = 1; i < parts.Length; i++)
                        {
                            if (!TryParseFaceVertexToken(parts[i], posCount, uvCount, normCount, out ObjVertexTuple tuple))
                            {
                                continue;
                            }

                            if (!weldMap.TryGetValue(tuple, out int weldedIndex))
                            {
                                weldedIndex = outPos.Count / 3;
                                weldMap[tuple] = weldedIndex;

                                int p3 = tuple.V * 3;
                                outPos.Add(rawPos[p3]);
                                outPos.Add(rawPos[p3 + 1]);
                                outPos.Add(rawPos[p3 + 2]);

                                if (tuple.Vt >= 0)
                                {
                                    int t2 = tuple.Vt * 2;
                                    outUv.Add(rawUv[t2]);
                                    outUv.Add(rawUv[t2 + 1]);
                                }
                                else
                                {
                                    outUv.Add(0f);
                                    outUv.Add(0f);
                                }

                                if (tuple.Vn >= 0)
                                {
                                    int n3 = tuple.Vn * 3;
                                    outNorm.Add(rawNorm[n3]);
                                    outNorm.Add(rawNorm[n3 + 1]);
                                    outNorm.Add(rawNorm[n3 + 2]);
                                    anyNormalAssigned = true;
                                }
                                else
                                {
                                    outNorm.Add(0f);
                                    outNorm.Add(1f);
                                    outNorm.Add(0f);
                                    anyNormalMissing = true;
                                }
                            }

                            faceVerts.Add(weldedIndex);
                        }

                        // Preserve exact (i0, i1, i2) winding verbatim — do NOT reverse triangle order!
                        for (int k = 2; k < faceVerts.Count; k++)
                        {
                            outTris.Add(faceVerts[0]);
                            outTris.Add(faceVerts[k - 1]);
                            outTris.Add(faceVerts[k]);
                        }
                    }
                }
            }

            if (outPos.Count == 0 || outTris.Count == 0)
            {
                return false;
            }

            result = new ParsedObjMeshData
            {
                Positions = outPos.ToArray(),
                Uvs = outUv.ToArray(),
                Normals = outNorm.ToArray(),
                Triangles = outTris.ToArray(),
                HasNormals = anyNormalAssigned && !anyNormalMissing
            };
            return true;
        }

        private static bool TryParseFaceVertexToken(
            string token,
            int posCount,
            int uvCount,
            int normCount,
            out ObjVertexTuple tuple)
        {
            tuple = default;
            if (string.IsNullOrEmpty(token))
            {
                return false;
            }

            string[] segs = token.Split('/');
            if (!TryResolveObjIndex(segs[0], posCount, out int vIdx))
            {
                return false;
            }

            int vtIdx = -1;
            if (segs.Length >= 2 && !string.IsNullOrEmpty(segs[1]))
            {
                if (!TryResolveObjIndex(segs[1], uvCount, out vtIdx))
                {
                    vtIdx = -1;
                }
            }

            int vnIdx = -1;
            if (segs.Length >= 3 && !string.IsNullOrEmpty(segs[2]))
            {
                if (!TryResolveObjIndex(segs[2], normCount, out vnIdx))
                {
                    vnIdx = -1;
                }
            }

            tuple = new ObjVertexTuple(vIdx, vtIdx, vnIdx);
            return true;
        }

        private static bool TryResolveObjIndex(string raw, int count, out int zeroBasedIndex)
        {
            zeroBasedIndex = -1;
            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) || parsed == 0)
            {
                return false;
            }

            int idx = parsed > 0 ? (parsed - 1) : (count + parsed);
            if (idx < 0 || idx >= count)
            {
                return false;
            }

            zeroBasedIndex = idx;
            return true;
        }
    }
}
