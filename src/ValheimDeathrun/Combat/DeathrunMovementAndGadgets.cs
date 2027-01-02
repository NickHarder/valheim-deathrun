using System;
using System.Collections.Generic;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Arena;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using ValheimDeathrun.Match;

namespace ValheimDeathrun.Combat
{
    /// <summary>
    /// Handles Valheim 1.0 movement physics tuning (parkour air control, m_iceShoes
    /// glacier speedways &amp; Derby ice-skating, Loki catwalk boost, Undead class mobility),
    /// GrapplingPoint casting, BombLava FloatingTerrain pads, Derby explosion visuals &amp;
    /// knockback, Siege barricade raycast/repair, and temporary role loadouts.
    /// </summary>
    public static class DeathrunMovementAndGadgets
    {
        public const string TempKitCustomDataKey = "dr_temp_kit";

        private const float DefaultAirControl = 0.3f;
        private const float DefaultJumpForce = 10f;
        private const float DefaultJumpForceForward = 0f;
        private const float DefaultPushForceScale = 1f;
        private const float DefaultRunSpeed = 7f;
        private const float DefaultWalkSpeed = 4f;
        private const float GrappleConeMinDot = 0.72f;
        private const float BarricadeRepairRange = 6.5f;
        private const int MaxDerbyVfxBurstsPerDetonation = 16;
        private const float BasaltClutchVfxDebounceSec = 0.25f;
        private const float SpleefTileFallDurationSec = 0.70f;
        private const float HotPotatoCoreOffsetY = 2.25f;
        private const float HotPotatoPassArcDurationSec = 0.14f;

        private sealed class BasaltPadEntry
        {
            public ZDOID ZdoId;
            public float RemainingSec;
        }

        private static readonly List<BasaltPadEntry> ActiveBasaltPads = new List<BasaltPadEntry>();
        private static readonly List<SpleefTileCrumbleRunner> ActiveSpleefCrumblers = new List<SpleefTileCrumbleRunner>(32);
        private static readonly List<HotPotatoPassArcRunner> ActiveHotPotatoPassArcs = new List<HotPotatoPassArcRunner>(8);
        private static readonly List<Material> OwnedArcadeMaterials = new List<Material>(8);

        private static readonly int SpleefColorPropId = Shader.PropertyToID("_Color");
        private static readonly int SpleefTintColorPropId = Shader.PropertyToID("_TintColor");
        private static readonly int SpleefEmissionColorPropId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color FrostIceShatterColor = new Color(0.68f, 0.90f, 1.0f, 0.85f);

        private static Material _frostShatterParticleMat;
        private static Texture2D _frostShatterParticleTex;
        private static MaterialPropertyBlock _frostShatterMpb;

        private static GameObject _vfxStagingHolder;
        private static GameObject _hotPotatoCoreRoot;
        private static Transform _hotPotatoCoreVisual;
        private static Vector3 _hotPotatoCoreBaseScale = Vector3.one;
        private static ParticleSystem _hotPotatoCoreEmbers;
        private static Light _hotPotatoCoreLight;
        private static Transform _lastHotPotatoHolderTransform;
        private static float _hotPotatoAnimTime;
        private static float _hotPotatoSpinDeg;
        private static float _lastBasaltClutchVfxTime = -10f;

        private static readonly string[] BasaltPadPrefabs =
        {
            "BasaltPlatform",
            "LavaBombPlatform",
            "BombLava_platform",
            "ashlands_basalt_platform",
            "stone_floor_2x2",
            "wood_floor"
        };

        private static readonly string[] DerbyExplosionVfxPrefabs =
        {
            "vfx_siege_bomb_explode",
            "fx_siegebomb_explode",
            "vfx_fireball_explode",
            "vfx_RockDestroyed",
            "vfx_SawDust"
        };

        private static readonly string[] DerbyExplosionSfxPrefabs =
        {
            "sfx_siege_bomb_explode",
            "sfx_fireball_explode",
            "sfx_rock_destroyed",
            "sfx_wood_destroyed"
        };

        private static bool _hasCachedDefaults;
        private static long _cachedPlayerId;
        private static float _origAirControl = DefaultAirControl;
        private static float _origJumpForce = DefaultJumpForce;
        private static float _origJumpForceForward = DefaultJumpForceForward;
        private static float _origRunSpeed = DefaultRunSpeed;
        private static float _origWalkSpeed = DefaultWalkSpeed;

        public static bool IsPlayerInIceZone { get; private set; }
        public static GrapplingPoint AimedGrappleAnchor { get; private set; }
        public static int LocalDerbySkateSpeedStacks { get; set; }

        public static void ApplyModePhysics(
            Player player,
            DeathrunGameMode mode,
            DeathrunRole role,
            UndeadClass undeadClass,
            DeathrunBalanceData balance,
            CourseSidecarData course,
            Vector3 origin)
        {
            if (player == null)
            {
                IsPlayerInIceZone = false;
                AimedGrappleAnchor = null;
                return;
            }

            CachePlayerDefaultsIfNeeded(player);
            DeathrunBalanceData cfg = balance ?? DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();

            if (role == DeathrunRole.None || role == DeathrunRole.Spectator)
            {
                ApplyBaselineValues(player);
                IsPlayerInIceZone = false;
                AimedGrappleAnchor = null;
                return;
            }

            switch (mode)
            {
                case DeathrunGameMode.LokisGauntlet:
                {
                    bool inIce = IsInsideCourseIceZone(player.transform.position, course, origin);
                    IsPlayerInIceZone = role == DeathrunRole.Runner && inIce;

                    if (role == DeathrunRole.Loki)
                    {
                        float catwalkMult = Mathf.Clamp(cfg.LokiCatwalkSpeedMultiplier, 1.0f, 3.0f);
                        player.m_iceShoes = false;
                        player.m_airControl = Mathf.Max(_origAirControl, 0.55f);
                        player.m_jumpForce = _origJumpForce;
                        player.m_jumpForceForward = _origJumpForceForward;
                        player.m_runSpeed = _origRunSpeed * catwalkMult;
                        player.m_speed = _origWalkSpeed * catwalkMult;
                        AimedGrappleAnchor = null;
                    }
                    else
                    {
                        float runnerAir = Mathf.Clamp(cfg.RunnerAirControl, 0.1f, 2.0f);
                        bool isKnifeFinale =
                            DeathrunCombatFirewall.ActivePhase == DeathrunPhase.FinaleDuel &&
                            DeathrunCombatFirewall.ActiveFinaleMode == DeathrunFinaleMode.VikingKnifePit;
                        float speedMult = isKnifeFinale ? 1.25f : 1.0f;

                        player.m_iceShoes = IsPlayerInIceZone;
                        player.m_airControl = runnerAir;
                        player.m_jumpForce = _origJumpForce;
                        player.m_jumpForceForward = _origJumpForceForward;
                        player.m_runSpeed = _origRunSpeed * speedMult;
                        player.m_speed = _origWalkSpeed * speedMult;
                        AimedGrappleAnchor = FindAimedGrappleAnchor(player, 24f);
                        CheckLocalMidAirBasaltClutchKey(player);
                    }

                    break;
                }

                case DeathrunGameMode.DraugrSiege:
                {
                    IsPlayerInIceZone = false;
                    AimedGrappleAnchor = null;
                    player.m_iceShoes = false;

                    if (role == DeathrunRole.Undead)
                    {
                        ApplyUndeadClassPhysics(player, undeadClass);
                    }
                    else
                    {
                        ApplyBaselineValues(player);
                    }

                    break;
                }

                case DeathrunGameMode.KnockbackDerby:
                {
                    IsPlayerInIceZone = true;
                    AimedGrappleAnchor = null;
                    int stacks = Mathf.Clamp(LocalDerbySkateSpeedStacks, 0, 3);
                    float skateMult = 1.0f + (0.12f * stacks);

                    player.m_iceShoes = true;
                    player.m_airControl = Mathf.Max(_origAirControl, 0.55f);
                    player.m_jumpForce = _origJumpForce;
                    player.m_jumpForceForward = _origJumpForceForward;
                    player.m_runSpeed = _origRunSpeed * skateMult;
                    player.m_speed = _origWalkSpeed * skateMult;
                    CheckLocalMidAirBasaltClutchKey(player);
                    break;
                }

                default:
                {
                    IsPlayerInIceZone = false;
                    AimedGrappleAnchor = null;
                    ApplyBaselineValues(player);
                    break;
                }
            }
        }

        public static void RestorePhysicsDefaults(Player player)
        {
            IsPlayerInIceZone = false;
            AimedGrappleAnchor = null;
            LocalDerbySkateSpeedStacks = 0;

            if (player != null)
            {
                player.m_iceShoes = false;
                player.m_airControl = _hasCachedDefaults ? _origAirControl : DefaultAirControl;
                player.m_jumpForce = _hasCachedDefaults ? _origJumpForce : DefaultJumpForce;
                player.m_jumpForceForward = _hasCachedDefaults ? _origJumpForceForward : DefaultJumpForceForward;
                player.m_runSpeed = _hasCachedDefaults ? _origRunSpeed : DefaultRunSpeed;
                player.m_speed = _hasCachedDefaults ? _origWalkSpeed : DefaultWalkSpeed;
            }

            _hasCachedDefaults = false;
            _cachedPlayerId = 0L;
            CleanupArcadeModeVisuals();
        }

        public static void ForceDetachAllGrapples(Player player)
        {
            IReadOnlyList<GrapplingPoint> anchors = DeathrunCourseManager.ActiveGrapples;
            if (anchors != null)
            {
                for (int i = 0; i < anchors.Count; i++)
                {
                    GrapplingPoint gp = anchors[i];
                    if (gp != null && gp.m_anim != null)
                    {
                        gp.Deactivate();
                    }
                }
            }

            AimedGrappleAnchor = null;
        }

        public static void ForceLocalDismount(Player player)
        {
            if (player == null)
            {
                return;
            }

            player.AttachStop();
            player.StopDoodadControl();
        }

        public static void ApplyTrapImpulseLocal(Vector3 impulse, float stunSec)
        {
            Player local = Player.m_localPlayer;
            if (local == null || local.IsDead())
            {
                return;
            }

            if (float.IsNaN(impulse.x) || float.IsNaN(impulse.y) || float.IsNaN(impulse.z) ||
                float.IsInfinity(impulse.x) || float.IsInfinity(impulse.y) || float.IsInfinity(impulse.z))
            {
                return;
            }

            float mag = impulse.magnitude;
            Vector3 clampedImpulse = mag > 45f ? (impulse * (45f / mag)) : impulse;

            Vector3 nextVel = local.GetVelocity() + clampedImpulse;
            local.SetVelocity(nextVel);

            if (local.m_body != null)
            {
                local.m_body.linearVelocity = nextVel;
            }

            if (clampedImpulse.sqrMagnitude > 0.0625f)
            {
                Vector3 pushDir = clampedImpulse.normalized;
                local.ApplyPushback(pushDir, Mathf.Clamp(clampedImpulse.magnitude, 2f, 45f));

                if (stunSec > 0.05f)
                {
                    local.Stagger(pushDir);
                }
            }
        }

        public static bool TryCastGrappleLocal(Player player, float maxRange = 24f)
        {
            if (player == null || player.IsDead())
            {
                AimedGrappleAnchor = null;
                return false;
            }

            GrapplingPoint anchor = FindAimedGrappleAnchor(player, maxRange);
            AimedGrappleAnchor = anchor;
            if (anchor == null)
            {
                return false;
            }

            if (!anchor.CanAttach(player.gameObject))
            {
                return false;
            }

            anchor.Activate(player);
            return true;
        }

        public static bool TrySpawnBasaltPadServer(Vector3 pos, float lifetimeSec)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZNetScene.instance == null)
            {
                return false;
            }

            GameObject prefab = FindFirstAvailablePrefab(BasaltPadPrefabs);
            if (prefab == null)
            {
                Jotunn.Logger.LogWarning("[ValheimDeathrun] No basalt platform prefab found in ZNetScene.");
                return false;
            }

            GameObject instance = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity);
            if (instance == null)
            {
                return false;
            }

            FloatingTerrain floating = instance.GetComponent<FloatingTerrain>();
            if (floating != null)
            {
                floating.m_waveAmp = 0.04f;
                floating.m_waveFreq = 0.6f;
            }

            WearNTear wnt = instance.GetComponent<WearNTear>();
            if (wnt != null)
            {
                wnt.m_noSupportWear = true;
                wnt.m_noRoofWear = true;
                wnt.m_ashDamageImmune = true;
            }

            ZNetView nview = instance.GetComponent<ZNetView>();
            if (nview != null && nview.IsValid())
            {
                ZDO zdo = nview.GetZDO();
                if (zdo != null)
                {
                    zdo.Persistent = false;
                    zdo.Set(DeathrunZdoKeys.CoursePiece, true);
                    zdo.Set(DeathrunZdoKeys.BasaltPad, true);

                    ActiveBasaltPads.Add(new BasaltPadEntry
                    {
                        ZdoId = zdo.m_uid,
                        RemainingSec = Mathf.Clamp(lifetimeSec, 1.0f, 30.0f)
                    });
                }
            }

            if (!GUIManager.IsHeadless())
            {
                Player local = Player.m_localPlayer;
                if (local != null &&
                    !local.IsDead() &&
                    !local.IsOnGround() &&
                    (local.transform.position - pos).sqrMagnitude <= 16f)
                {
                    TriggerLocalBasaltClutchSaveVisual(local, pos);
                }
            }

            return true;
        }

        /// <summary>
        /// Fires the Basalt Pad mid-air clutch-save downward <c>"throw_bomb"</c> animation
        /// and spawns a zero-ZDO <c>"vfx_fireball_explode"</c> magma splash at <paramref name="padPos"/>.
        /// </summary>
        public static void TriggerLocalBasaltClutchSaveVisual(Player localPlayer)
        {
            if (localPlayer == null)
            {
                return;
            }

            TriggerLocalBasaltClutchSaveVisual(localPlayer, localPlayer.transform.position + new Vector3(0f, -1.2f, 0f));
        }

        /// <summary>
        /// Fires the Basalt Pad mid-air clutch-save downward <c>"throw_bomb"</c> animation
        /// and spawns a zero-ZDO <c>"vfx_fireball_explode"</c> magma splash at <paramref name="padPos"/>.
        /// </summary>
        public static void TriggerLocalBasaltClutchSaveVisual(Player localPlayer, Vector3 padPos)
        {
            if (GUIManager.IsHeadless() || localPlayer == null || localPlayer.IsDead())
            {
                return;
            }

            float now = Time.unscaledTime;
            if ((now - _lastBasaltClutchVfxTime) < BasaltClutchVfxDebounceSec)
            {
                return;
            }

            _lastBasaltClutchVfxTime = now;
            localPlayer.m_zanim?.SetTrigger("throw_bomb");
            SpawnZeroZdoStrippedVfx("vfx_fireball_explode", padPos + (Vector3.up * 0.25f), 2.5f);
        }

        /// <summary>
        /// Client-side zero-ZDO RunicSpleef glacier floe warning &amp; crumble sequence:
        /// <paramref name="warningSec"/> (default 0.55s) of controlled MaterialPropertyBlock icy-cyan-to-amber
        /// fissure pulse (&lt;= 0.35 emission, preserving chiseled ice albedo &amp; cracks), unmistakable physical
        /// instability (7.5° pre-tilt wobble, -0.14m initial dip, ±0.09m lateral shudder), then disables
        /// colliders, emits translucent frosty cyan-white ice shatter debris, and runs a 0.7s tumbling free-fall.
        /// </summary>
        public static bool HasActiveSpleefCrumbler(GameObject tileGo)
        {
            return tileGo != null && tileGo.GetComponent<SpleefTileCrumbleRunner>() != null;
        }

        public static void TriggerSpleefTileWarningAndCrumble(GameObject tileGo, float warningSec = 0.55f)
        {
            if (GUIManager.IsHeadless() || tileGo == null)
            {
                return;
            }

            if (tileGo.GetComponent<SpleefTileCrumbleRunner>() != null)
            {
                return;
            }

            SpleefTileCrumbleRunner runner = tileGo.AddComponent<SpleefTileCrumbleRunner>();
            runner.Begin(warningSec, SpleefTileFallDurationSec);
        }

        /// <summary>
        /// Updates or spawns the zero-ZDO spinning/pulsing HotPotato overhead SurtlingCore
        /// (or glowing fiery orb fallback) + rising embers + warm->red point Light 2.25m above
        /// <paramref name="holder"/>'s head. Pass <c>null</c> or <c>fuseRemaining &lt;= 0f</c> to hide.
        /// </summary>
        public static void UpdateHotPotatoOverheadCore(Player holder, float fuseRemaining, float fuseMax)
        {
            Transform holderTransform = holder != null && !holder.IsDead() ? holder.transform : null;
            UpdateHotPotatoOverheadCore(holderTransform, holder, fuseRemaining, fuseMax);
        }

        public static void UpdateHotPotatoOverheadCore(
            Transform holderTransform,
            Player holderPlayer,
            float fuseRemaining,
            float fuseMax)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (holderTransform == null || (holderPlayer != null && holderPlayer.IsDead()) || fuseRemaining <= 0f)
            {
                DestroyHotPotatoCoreVisual();
                _lastHotPotatoHolderTransform = null;
                return;
            }

            if (_lastHotPotatoHolderTransform != holderTransform)
            {
                if (_lastHotPotatoHolderTransform != null && holderPlayer != null)
                {
                    TriggerPlayerAnimIfOwned(holderPlayer, "stagger");
                }

                _lastHotPotatoHolderTransform = holderTransform;
            }

            if (_hotPotatoCoreRoot == null)
            {
                BuildHotPotatoCoreVisual(holderTransform.position + new Vector3(0f, HotPotatoCoreOffsetY, 0f));
            }

            if (_hotPotatoCoreRoot == null)
            {
                return;
            }

            float dt = Mathf.Clamp(Time.deltaTime, 0.001f, 0.05f);
            float safeMax = Mathf.Max(0.1f, fuseMax);
            float remainingFrac = Mathf.Clamp01(fuseRemaining / safeMax);
            float urgency = 1.0f - remainingFrac;

            _hotPotatoAnimTime += dt;
            _hotPotatoSpinDeg += Mathf.Lerp(140f, 620f, urgency) * dt;

            float bobY = Mathf.Sin(_hotPotatoAnimTime * Mathf.Lerp(3.0f, 11.0f, urgency)) * 0.08f;
            _hotPotatoCoreRoot.transform.position = holderTransform.position + new Vector3(0f, HotPotatoCoreOffsetY + bobY, 0f);

            if (_hotPotatoCoreVisual != null)
            {
                float pulseHz = Mathf.Lerp(2.2f, 10.5f, urgency);
                float pulseAmp = Mathf.Lerp(0.10f, 0.28f, urgency);
                float pulse = 1.0f + (Mathf.Sin(_hotPotatoAnimTime * pulseHz * Mathf.PI * 2f) * pulseAmp);
                _hotPotatoCoreVisual.localScale = _hotPotatoCoreBaseScale * pulse;
                _hotPotatoCoreVisual.localRotation = Quaternion.Euler(
                    Mathf.Sin(_hotPotatoAnimTime * 4.2f) * 18f,
                    _hotPotatoSpinDeg,
                    Mathf.Cos(_hotPotatoAnimTime * 3.5f) * 12f);
            }

            Color lightColor = Color.Lerp(
                new Color(1.0f, 0.68f, 0.18f),
                new Color(1.0f, 0.10f, 0.03f),
                urgency);

            if (_hotPotatoCoreLight != null)
            {
                float flicker = Mathf.Sin(_hotPotatoAnimTime * Mathf.Lerp(8f, 28f, urgency)) * 0.35f;
                _hotPotatoCoreLight.color = lightColor;
                _hotPotatoCoreLight.range = Mathf.Lerp(4.5f, 7.8f, urgency);
                _hotPotatoCoreLight.intensity = Mathf.Lerp(2.2f, 5.2f, urgency) + flicker;
            }

            if (_hotPotatoCoreEmbers != null)
            {
                ParticleSystem.EmissionModule emission = _hotPotatoCoreEmbers.emission;
                emission.rateOverTime = new ParticleSystem.MinMaxCurve(Mathf.Lerp(14f, 52f, urgency));
            }
        }

        /// <summary>
        /// Spawns a 0.14s zero-ZDO quadratic-Bezier fireball pass streak from <paramref name="fromPos"/>
        /// to <paramref name="toPos"/> and triggers <c>"throw_bomb"</c> / <c>"stagger"</c> on matching
        /// owned local players.
        /// </summary>
        public static void SpawnHotPotatoPassArc(Vector3 fromPos, Vector3 toPos)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            Player passer = null;
            Player receiver = null;
            Player local = Player.m_localPlayer;
            if (local != null && !local.IsDead())
            {
                float distFromSq = (local.transform.position - fromPos).sqrMagnitude;
                float distToSq = (local.transform.position - toPos).sqrMagnitude;
                if (distFromSq <= 9.0f && distFromSq <= distToSq)
                {
                    passer = local;
                }
                else if (distToSq <= 9.0f)
                {
                    receiver = local;
                }
            }

            SpawnHotPotatoPassArc(fromPos, toPos, passer, receiver);
        }

        /// <summary>
        /// Spawns a 0.14s zero-ZDO quadratic-Bezier fireball pass streak with explicit passer/receiver
        /// references for <c>"throw_bomb"</c> and <c>"stagger"</c> triggers.
        /// </summary>
        public static void SpawnHotPotatoPassArc(Vector3 fromPos, Vector3 toPos, Player passer, Player receiver)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            TriggerPlayerAnimIfOwned(passer, "throw_bomb");
            TriggerPlayerAnimIfOwned(receiver, "stagger");

            Vector3 p0 = LiftPassEndpointIfFootLevel(fromPos, passer);
            Vector3 p2 = LiftPassEndpointIfFootLevel(toPos, receiver);

            var arcGo = new GameObject("DR_HotPotatoPassArc");
            arcGo.hideFlags = HideFlags.HideAndDontSave;
            arcGo.transform.position = p0;

            HotPotatoPassArcRunner runner = arcGo.AddComponent<HotPotatoPassArcRunner>();
            runner.Begin(p0, p2, HotPotatoPassArcDurationSec);
        }

        /// <summary>
        /// Destroys all client-side zero-ZDO arcade mode visuals (HotPotato overhead core,
        /// pass fireball arcs, Spleef crumble runners, owned materials, and staging holder).
        /// </summary>
        public static void CleanupArcadeModeVisuals()
        {
            DestroyHotPotatoCoreVisual();
            _lastHotPotatoHolderTransform = null;
            _hotPotatoAnimTime = 0f;
            _hotPotatoSpinDeg = 0f;

            for (int i = ActiveHotPotatoPassArcs.Count - 1; i >= 0; i--)
            {
                HotPotatoPassArcRunner arc = ActiveHotPotatoPassArcs[i];
                if (arc != null && arc.gameObject != null)
                {
                    UnityEngine.Object.Destroy(arc.gameObject);
                }
            }

            ActiveHotPotatoPassArcs.Clear();

            for (int i = ActiveSpleefCrumblers.Count - 1; i >= 0; i--)
            {
                SpleefTileCrumbleRunner crumbler = ActiveSpleefCrumblers[i];
                if (crumbler != null)
                {
                    UnityEngine.Object.Destroy(crumbler);
                }
            }

            ActiveSpleefCrumblers.Clear();

            for (int i = 0; i < OwnedArcadeMaterials.Count; i++)
            {
                if (OwnedArcadeMaterials[i] != null)
                {
                    UnityEngine.Object.Destroy(OwnedArcadeMaterials[i]);
                }
            }

            OwnedArcadeMaterials.Clear();
            _frostShatterParticleMat = null;

            if (_frostShatterParticleTex != null)
            {
                UnityEngine.Object.Destroy(_frostShatterParticleTex);
                _frostShatterParticleTex = null;
            }

            if (_vfxStagingHolder != null)
            {
                UnityEngine.Object.Destroy(_vfxStagingHolder);
                _vfxStagingHolder = null;
            }
        }

        public static void TickServerBasaltPads(float dt)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ActiveBasaltPads.Count == 0)
            {
                return;
            }

            float step = Mathf.Max(0f, dt);
            for (int i = ActiveBasaltPads.Count - 1; i >= 0; i--)
            {
                BasaltPadEntry entry = ActiveBasaltPads[i];
                entry.RemainingSec -= step;
                if (entry.RemainingSec > 0f)
                {
                    continue;
                }

                DestroyServerZdo(entry.ZdoId);
                ActiveBasaltPads.RemoveAt(i);
            }
        }

        public static void ClearAllServerBasaltPads()
        {
            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
                for (int i = ActiveBasaltPads.Count - 1; i >= 0; i--)
                {
                    DestroyServerZdo(ActiveBasaltPads[i].ZdoId);
                }
            }

            ActiveBasaltPads.Clear();
        }

        public static void SpawnDerbyExplosionVisualClient(List<Vec3Data> blastedCells)
        {
            if (blastedCells == null || blastedCells.Count == 0 || ZNetScene.instance == null)
            {
                return;
            }

            GameObject vfxPrefab = FindFirstAvailablePrefab(DerbyExplosionVfxPrefabs);
            GameObject sfxPrefab = FindFirstAvailablePrefab(DerbyExplosionSfxPrefabs);

            int burstCount = Mathf.Min(blastedCells.Count, MaxDerbyVfxBurstsPerDetonation);
            for (int i = 0; i < burstCount; i++)
            {
                Vec3Data cell = blastedCells[i];
                Vector3 worldPos = new Vector3(cell.X, cell.Y + 0.35f, cell.Z);

                if (vfxPrefab != null)
                {
                    UnityEngine.Object.Instantiate(vfxPrefab, worldPos, Quaternion.identity);
                }

                if (i == 0 && sfxPrefab != null)
                {
                    UnityEngine.Object.Instantiate(sfxPrefab, worldPos, Quaternion.identity);
                }
            }
        }

        public static void ApplyDerbyBlastPushback(Player target, Vector3 bombPos, float force)
        {
            if (target == null || target.IsDead())
            {
                return;
            }

            Vector3 delta = target.transform.position - bombPos;
            delta.y = 0f;
            if (delta.sqrMagnitude < 0.001f)
            {
                delta = -target.transform.forward;
                delta.y = 0f;
                if (delta.sqrMagnitude < 0.001f)
                {
                    delta = Vector3.forward;
                }
            }

            Vector3 dir = (delta.normalized + (Vector3.up * 0.25f)).normalized;
            float clampedForce = Mathf.Clamp(force, 2f, 65f);
            target.ApplyPushback(dir, clampedForce);
            target.Stagger(dir);
        }

        public static bool TryRepairAimedBarricadeLocal(Player player, out ZDOID targetZdoid)
        {
            targetZdoid = ZDOID.None;
            if (player == null || player.IsDead())
            {
                return false;
            }

            Vector3 rayOrigin;
            Vector3 rayDir;
            UnityEngine.Camera mainCam = UnityEngine.Camera.main;
            if (mainCam != null)
            {
                rayOrigin = mainCam.transform.position;
                rayDir = mainCam.transform.forward;
            }
            else
            {
                rayOrigin = player.transform.position + (Vector3.up * 1.5f);
                rayDir = player.GetLookDir();
            }

            if (!Physics.Raycast(rayOrigin, rayDir, out RaycastHit hit, BarricadeRepairRange))
            {
                return false;
            }

            WearNTear wnt = hit.collider != null ? hit.collider.GetComponentInParent<WearNTear>() : null;
            if (wnt == null || wnt.m_nview == null || !wnt.m_nview.IsValid())
            {
                return false;
            }

            ZDO zdo = wnt.m_nview.GetZDO();
            if (zdo == null || !zdo.GetBool(DeathrunZdoKeys.BarricadePiece, false))
            {
                return false;
            }

            if (wnt.GetHealthPercentage() >= 0.999f)
            {
                return false;
            }

            targetZdoid = zdo.m_uid;
            return true;
        }

        public static bool ApplyBarricadeRepairServer(ZDOID zdoid, float hpAmount)
        {
            if (ZNet.instance == null ||
                !ZNet.instance.IsServer() ||
                zdoid == ZDOID.None ||
                ZDOMan.instance == null)
            {
                return false;
            }

            ZDO zdo = ZDOMan.instance.GetZDO(zdoid);
            if (zdo == null || !zdo.GetBool(DeathrunZdoKeys.BarricadePiece, false))
            {
                return false;
            }

            if (!zdo.IsOwner())
            {
                zdo.SetOwner(ZDOMan.GetSessionID());
            }

            ZNetView foundView = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(zdo) : null;
            GameObject go = foundView != null ? foundView.gameObject : null;
            WearNTear wnt = go != null ? go.GetComponent<WearNTear>() : null;
            float maxHp = wnt != null && wnt.m_health > 0f ? wnt.m_health : 320f;
            float currentHp = zdo.GetFloat(ZDOVars.s_health, maxHp);

            if (currentHp >= maxHp - 0.5f)
            {
                return false;
            }

            float newHp = Mathf.Min(maxHp, currentHp + Mathf.Max(1f, hpAmount));
            zdo.Set(ZDOVars.s_health, newHp);

            if (wnt != null)
            {
                if (newHp >= maxHp - 0.5f)
                {
                    wnt.Repair();
                }

                if (wnt.m_nview != null && wnt.m_nview.IsValid())
                {
                    wnt.m_nview.InvokeRPC(ZNetView.Everybody, "RPC_HealthChanged", newHp);
                }
            }

            return true;
        }

        public static void GrantRoleLoadout(
            Player player,
            DeathrunGameMode mode,
            DeathrunRole role,
            DeathrunFinaleMode? finaleMode,
            UndeadClass undeadClass)
        {
            if (player == null || ObjectDB.instance == null)
            {
                return;
            }

            Inventory inv = player.GetInventory();
            if (inv == null)
            {
                return;
            }

            StripTemporaryLoadout(player);

            if (CharacterSnapshotService.HasSavedInventory)
            {
                player.UnequipAllItems();
                inv.RemoveAll();
            }

            if (role == DeathrunRole.None || role == DeathrunRole.Spectator)
            {
                player.m_visEquipment?.UpdateEquipmentVisuals();
                return;
            }

            if (finaleMode.HasValue)
            {
                GrantFinaleLoadout(player, inv, finaleMode.Value);
                player.m_visEquipment?.UpdateEquipmentVisuals();
                return;
            }

            switch (mode)
            {
                case DeathrunGameMode.LokisGauntlet:
                {
                    if (role == DeathrunRole.Runner)
                    {
                        CreateAndAddTempItem(inv, "BombLava", 3, 0, 0);
                        CreateAndAddTempItem(inv, "KnifeSilver", 1, 1, 0);
                    }
                    else if (role == DeathrunRole.Loki)
                    {
                        ItemDrop.ItemData staff = CreateAndAddTempItem(inv, "StaffFireball", 1, 0, 0)
                                                  ?? CreateAndAddTempItem(inv, "Torch", 1, 0, 0);
                        if (staff != null)
                        {
                            player.EquipItem(staff, false);
                        }
                    }

                    break;
                }

                case DeathrunGameMode.DraugrSiege:
                {
                    if (role == DeathrunRole.Survivor)
                    {
                        CreateAndAddTempItem(inv, "Hammer", 1, 0, 0);
                        ItemDrop.ItemData sword = CreateAndAddTempItem(inv, "SwordSilver", 1, 1, 0)
                                                  ?? CreateAndAddTempItem(inv, "SwordIron", 1, 1, 0);
                        ItemDrop.ItemData shield = CreateAndAddTempItem(inv, "ShieldBanded", 1, 2, 0)
                                                   ?? CreateAndAddTempItem(inv, "ShieldWood", 1, 2, 0);
                        CreateAndAddTempItem(inv, "BowDraugrFang", 1, 3, 0);
                        CreateAndAddTempItem(inv, "ArrowNeedle", 60, 4, 0);
                        CreateAndAddTempItem(inv, "Wood", 50, 5, 0);
                        CreateAndAddTempItem(inv, "FineWood", 50, 6, 0);
                        CreateAndAddTempItem(inv, "IronNails", 50, 7, 0);

                        if (sword != null)
                        {
                            player.EquipItem(sword, false);
                        }

                        if (shield != null)
                        {
                            player.EquipItem(shield, false);
                        }
                    }
                    else if (role == DeathrunRole.Undead)
                    {
                        GrantUndeadLoadout(player, inv, undeadClass);
                    }

                    break;
                }

                case DeathrunGameMode.KnockbackDerby:
                {
                    ItemDrop.ItemData sledge = CreateAndAddTempItem(inv, "SledgeIron", 1, 0, 0)
                                               ?? CreateAndAddTempItem(inv, "SledgeStagbreaker", 1, 0, 0);
                    CreateAndAddTempItem(inv, "SpearChitin", 1, 1, 0);
                    CreateAndAddTempItem(inv, "BombLava", 1, 2, 0);
                    CreateAndAddTempItem(inv, "BombSiege", 5, 3, 0);
                    if (sledge != null)
                    {
                        player.EquipItem(sledge, false);
                    }

                    break;
                }
            }

            player.m_visEquipment?.UpdateEquipmentVisuals();
        }

        public static void StripTemporaryLoadout(Player player)
        {
            if (player == null)
            {
                return;
            }

            Inventory inv = player.GetInventory();
            if (inv == null)
            {
                return;
            }

            List<ItemDrop.ItemData> allItems = inv.GetAllItems();
            if (allItems == null || allItems.Count == 0)
            {
                return;
            }

            List<ItemDrop.ItemData> toRemove = null;
            for (int i = 0; i < allItems.Count; i++)
            {
                ItemDrop.ItemData item = allItems[i];
                if (IsTemporaryKitItem(item))
                {
                    if (toRemove == null)
                    {
                        toRemove = new List<ItemDrop.ItemData>(6);
                    }

                    toRemove.Add(item);
                }
            }

            if (toRemove == null)
            {
                return;
            }

            for (int i = 0; i < toRemove.Count; i++)
            {
                ItemDrop.ItemData item = toRemove[i];
                if (player.IsItemEquiped(item))
                {
                    player.UnequipItem(item, false);
                }

                inv.RemoveItem(item);
            }

            player.m_visEquipment?.UpdateEquipmentVisuals();
        }

        public static bool IsTemporaryKitItem(ItemDrop.ItemData item)
        {
            return item != null &&
                   item.m_customData != null &&
                   item.m_customData.ContainsKey(TempKitCustomDataKey);
        }

        private static void CachePlayerDefaultsIfNeeded(Player player)
        {
            long id = player.GetPlayerID();
            if (_hasCachedDefaults && _cachedPlayerId == id)
            {
                return;
            }

            _cachedPlayerId = id;
            _origAirControl = player.m_airControl > 0.01f ? player.m_airControl : DefaultAirControl;
            _origJumpForce = player.m_jumpForce > 0.1f ? player.m_jumpForce : DefaultJumpForce;
            _origJumpForceForward = player.m_jumpForceForward;
            _origRunSpeed = player.m_runSpeed > 0.1f ? player.m_runSpeed : DefaultRunSpeed;
            _origWalkSpeed = player.m_speed > 0.1f ? player.m_speed : DefaultWalkSpeed;
            _hasCachedDefaults = true;
        }

        private static void ApplyBaselineValues(Player player)
        {
            player.m_iceShoes = false;
            player.m_airControl = _origAirControl;
            player.m_jumpForce = _origJumpForce;
            player.m_jumpForceForward = _origJumpForceForward;
            player.m_runSpeed = _origRunSpeed;
            player.m_speed = _origWalkSpeed;
        }

        private static void ApplyUndeadClassPhysics(Player player, UndeadClass undeadClass)
        {
            float speedMult;
            float jumpMult;
            float airControl;
            float targetMaxHp;

            switch (undeadClass)
            {
                case UndeadClass.FastDraugr:
                    speedMult = 1.35f;
                    jumpMult = 1.15f;
                    airControl = Mathf.Max(_origAirControl, 0.45f);
                    targetMaxHp = 90f;
                    break;
                case UndeadClass.VenomOozer:
                    speedMult = 1.0f;
                    jumpMult = 1.0f;
                    airControl = _origAirControl;
                    targetMaxHp = 140f;
                    break;
                case UndeadClass.FenringLeaper:
                    speedMult = 1.15f;
                    jumpMult = 1.60f;
                    airControl = Mathf.Max(_origAirControl, 0.75f);
                    targetMaxHp = 120f;
                    break;
                case UndeadClass.SiegeBrute:
                    speedMult = 0.85f;
                    jumpMult = 0.95f;
                    airControl = _origAirControl;
                    targetMaxHp = 320f;
                    break;
                default:
                    speedMult = 1.0f;
                    jumpMult = 1.0f;
                    airControl = _origAirControl;
                    targetMaxHp = 100f;
                    break;
            }

            player.m_runSpeed = _origRunSpeed * speedMult;
            player.m_speed = _origWalkSpeed * speedMult;
            player.m_jumpForce = _origJumpForce * jumpMult;
            player.m_jumpForceForward = _origJumpForceForward;
            player.m_airControl = airControl;

            if (Mathf.Abs(player.GetMaxHealth() - targetMaxHp) > 1f)
            {
                float ratio = player.GetMaxHealth() > 1f
                    ? Mathf.Clamp01(player.GetHealth() / player.GetMaxHealth())
                    : 1f;
                player.SetMaxHealth(targetMaxHp);
                player.SetHealth(Mathf.Clamp(targetMaxHp * ratio, 1f, targetMaxHp));
            }
        }

        private static bool IsInsideCourseIceZone(Vector3 worldPos, CourseSidecarData course, Vector3 origin)
        {
            if (course == null || course.IceZones == null || course.IceZones.Count == 0)
            {
                return false;
            }

            Vector3 rel = worldPos - origin;
            var local = new Vec3Data(rel.x, rel.y, rel.z);
            for (int i = 0; i < course.IceZones.Count; i++)
            {
                IceZoneDef zone = course.IceZones[i];
                if (zone != null && zone.Contains(local))
                {
                    return true;
                }
            }

            return false;
        }

        private static GrapplingPoint FindAimedGrappleAnchor(Player player, float maxRange)
        {
            if (player == null)
            {
                return null;
            }

            IReadOnlyList<GrapplingPoint> points = DeathrunCourseManager.ActiveGrapples;
            if (points == null || points.Count == 0)
            {
                return null;
            }

            Vector3 eyePos = player.transform.position + (Vector3.up * 1.5f);
            Vector3 lookDir;
            UnityEngine.Camera mainCam = UnityEngine.Camera.main;
            if (mainCam != null)
            {
                lookDir = mainCam.transform.forward;
            }
            else
            {
                lookDir = player.GetLookDir();
            }

            if (lookDir.sqrMagnitude < 0.001f)
            {
                lookDir = player.transform.forward;
            }

            lookDir.Normalize();

            GrapplingPoint best = null;
            float bestScore = float.MinValue;

            for (int i = 0; i < points.Count; i++)
            {
                GrapplingPoint gp = points[i];
                if (gp == null || !gp.isActiveAndEnabled)
                {
                    continue;
                }

                Vector3 anchorPos = gp.m_attachPoint != null ? gp.m_attachPoint.position : gp.transform.position;
                Vector3 toAnchor = anchorPos - eyePos;
                float dist = toAnchor.magnitude;
                float effectiveRange = gp.m_maxLength > 0.5f ? Mathf.Min(maxRange, gp.m_maxLength) : maxRange;
                if (dist < 1.25f || dist > effectiveRange)
                {
                    continue;
                }

                float dot = Vector3.Dot(lookDir, toAnchor / dist);
                if (dot < GrappleConeMinDot)
                {
                    continue;
                }

                if (!gp.CanAttach(player.gameObject))
                {
                    continue;
                }

                float score = (dot * 2.0f) - (dist / Mathf.Max(1f, effectiveRange));
                if (score > bestScore)
                {
                    bestScore = score;
                    best = gp;
                }
            }

            return best;
        }

        public static void GrantFinaleLoadout(Player player, DeathrunFinaleMode mode)
        {
            if (player == null || ObjectDB.instance == null)
            {
                return;
            }

            Inventory inv = player.GetInventory();
            if (inv == null)
            {
                return;
            }

            StripTemporaryLoadout(player);
            if (CharacterSnapshotService.HasSavedInventory)
            {
                player.UnequipAllItems();
                inv.RemoveAll();
            }

            GrantFinaleLoadout(player, inv, mode);
            player.m_visEquipment?.UpdateEquipmentVisuals();
        }

        private static void GrantFinaleLoadout(Player player, Inventory inv, DeathrunFinaleMode finaleMode)
        {
            switch (finaleMode)
            {
                case DeathrunFinaleMode.CrowbarShoveBridge:
                {
                    ItemDrop.ItemData sledge = CreateAndAddTempItem(inv, "SledgeIron", 1, 0, 0)
                                               ?? CreateAndAddTempItem(inv, "Club", 1, 0, 0);
                    if (sledge != null)
                    {
                        player.EquipItem(sledge, false);
                    }

                    break;
                }

                case DeathrunFinaleMode.CatapultBasketDuel:
                {
                    ItemDrop.ItemData sledge = CreateAndAddTempItem(inv, "SledgeIron", 1, 0, 0)
                                               ?? CreateAndAddTempItem(inv, "Club", 1, 0, 0);
                    CreateAndAddTempItem(inv, "Stone", 20, 1, 0);
                    CreateAndAddTempItem(inv, "BombSiege", 10, 2, 0);
                    if (sledge != null)
                    {
                        player.EquipItem(sledge, false);
                    }

                    break;
                }

                case DeathrunFinaleMode.InstagibArbalest:
                {
                    ItemDrop.ItemData arbalest = CreateAndAddTempItem(inv, "CrossbowArbalest", 1, 0, 0)
                                                 ?? CreateAndAddTempItem(inv, "BowDraugrFang", 1, 0, 0);
                    CreateAndAddTempItem(inv, "BoltBlackmetal", 50, 1, 0);
                    CreateAndAddTempItem(inv, "BoltBone", 50, 2, 0);
                    if (arbalest != null)
                    {
                        player.EquipItem(arbalest, false);
                    }

                    break;
                }

                case DeathrunFinaleMode.VikingKnifePit:
                {
                    ItemDrop.ItemData knife = CreateAndAddTempItem(inv, "KnifeSilver", 1, 0, 0)
                                              ?? CreateAndAddTempItem(inv, "KnifeFlint", 1, 0, 0);
                    if (knife != null)
                    {
                        player.EquipItem(knife, false);
                    }

                    player.SetMaxHealth(100f);
                    player.SetHealth(100f);
                    break;
                }

                case DeathrunFinaleMode.AsksvinSkyJoust:
                {
                    ItemDrop.ItemData lance = CreateAndAddTempItem(inv, "SpearCarapace", 1, 0, 0)
                                              ?? CreateAndAddTempItem(inv, "SledgeIron", 1, 0, 0)
                                              ?? CreateAndAddTempItem(inv, "Club", 1, 0, 0);
                    CreateAndAddTempItem(inv, "BombSiege", 10, 1, 0);
                    if (lance != null)
                    {
                        player.EquipItem(lance, false);
                    }

                    break;
                }
            }
        }

        private static void GrantUndeadLoadout(Player player, Inventory inv, UndeadClass undeadClass)
        {
            ItemDrop.ItemData primary;
            switch (undeadClass)
            {
                case UndeadClass.FastDraugr:
                    primary = CreateAndAddTempItem(inv, "FistFenrirClaw", 1, 0, 0)
                              ?? CreateAndAddTempItem(inv, "AxeIron", 1, 0, 0);
                    break;
                case UndeadClass.VenomOozer:
                    primary = CreateAndAddTempItem(inv, "Club", 1, 0, 0);
                    CreateAndAddTempItem(inv, "BombOoze", 5, 1, 0);
                    break;
                case UndeadClass.FenringLeaper:
                    primary = CreateAndAddTempItem(inv, "FistFenrirClaw", 1, 0, 0)
                              ?? CreateAndAddTempItem(inv, "KnifeSilver", 1, 0, 0);
                    break;
                case UndeadClass.SiegeBrute:
                    primary = CreateAndAddTempItem(inv, "SledgeDemolisher", 1, 0, 0)
                              ?? CreateAndAddTempItem(inv, "SledgeIron", 1, 0, 0);
                    break;
                default:
                    primary = CreateAndAddTempItem(inv, "AxeIron", 1, 0, 0);
                    break;
            }

            if (primary != null)
            {
                player.EquipItem(primary, false);
            }
        }

        private static ItemDrop.ItemData CreateAndAddTempItem(Inventory inv, string prefabName, int stack, int x, int y)
        {
            if (inv == null || string.IsNullOrEmpty(prefabName) || ObjectDB.instance == null)
            {
                return null;
            }

            GameObject prefab = ObjectDB.instance.GetItemPrefab(prefabName);
            if (prefab == null)
            {
                return null;
            }

            ItemDrop drop = prefab.GetComponent<ItemDrop>();
            if (drop == null || drop.m_itemData == null)
            {
                return null;
            }

            ItemDrop.ItemData clone = drop.m_itemData.Clone();
            clone.m_dropPrefab = prefab;
            clone.m_quality = 1;

            int maxStack = clone.m_shared != null && clone.m_shared.m_maxStackSize > 0
                ? clone.m_shared.m_maxStackSize
                : 1;
            clone.m_stack = Mathf.Clamp(stack, 1, maxStack);

            if (clone.m_shared != null && clone.m_shared.m_maxDurability > 0f)
            {
                clone.m_durability = clone.m_shared.m_maxDurability;
            }

            if (clone.m_customData == null)
            {
                clone.m_customData = new Dictionary<string, string>();
            }

            clone.m_customData[TempKitCustomDataKey] = "1";

            if (!inv.AddItem(clone, new Vector2i(x, y)))
            {
                return null;
            }

            return inv.GetItemAt(x, y) ?? clone;
        }

        private static void CheckLocalMidAirBasaltClutchKey(Player player)
        {
            if (GUIManager.IsHeadless() ||
                player == null ||
                player != Player.m_localPlayer ||
                player.IsDead() ||
                player.IsOnGround())
            {
                return;
            }

            if (DeathrunStateMachine.LocalBasaltCharges <= 0)
            {
                return;
            }

            if (ValheimDeathrun.UI.DeathrunHostMenuModal.IsOpen ||
                ValheimDeathrun.UI.DeathrunFinaleVoteModal.IsOpen ||
                ValheimDeathrun.UI.DeathrunHostMenuModal.IsVanillaUiBlockingInput())
            {
                return;
            }

            KeyCode secondaryKey = DeathrunConfig.SecondaryKey != null
                ? DeathrunConfig.SecondaryKey.Value
                : KeyCode.Semicolon;

            if (Input.GetKeyDown(secondaryKey))
            {
                Vector3 padPos = player.transform.position + new Vector3(0f, -1.2f, 0f);
                TriggerLocalBasaltClutchSaveVisual(player, padPos);
            }
        }

        private static Transform EnsureVfxStagingHolder()
        {
            if (_vfxStagingHolder == null)
            {
                _vfxStagingHolder = new GameObject("DR_MovementArcadeStaging");
                _vfxStagingHolder.hideFlags = HideFlags.HideAndDontSave;
                _vfxStagingHolder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_vfxStagingHolder);
            }
            else if (_vfxStagingHolder.activeSelf)
            {
                _vfxStagingHolder.SetActive(false);
            }

            return _vfxStagingHolder.transform;
        }

        private static GameObject SpawnZeroZdoStrippedVfx(string prefabName, Vector3 worldPos, float lifetimeSec)
        {
            if (GUIManager.IsHeadless() || string.IsNullOrEmpty(prefabName) || ZNetScene.instance == null)
            {
                return null;
            }

            GameObject prefab = ZNetScene.instance.GetPrefab(prefabName);
            if (prefab == null)
            {
                return null;
            }

            Transform staging = EnsureVfxStagingHolder();
            GameObject fx = null;

            bool prevForceDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                fx = UnityEngine.Object.Instantiate(prefab, worldPos, Quaternion.identity, staging);
                if (fx != null)
                {
                    StripNetworkAndPhysicsImmediate(fx);
                    DisableChildAnimatorEvents(fx);
                    fx.transform.SetParent(null, true);
                    fx.SetActive(true);
                }
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevForceDisable;
            }

            if (fx != null && lifetimeSec > 0f)
            {
                UnityEngine.Object.Destroy(fx, lifetimeSec);
            }

            return fx;
        }

        private static void StripNetworkAndPhysicsImmediate(GameObject root)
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

        private static GameObject TryInstantiateStrippedOrbPrefab(
            Transform parent,
            float surtlingScale,
            float altScale,
            out string resolvedName)
        {
            resolvedName = null;
            GameObject prefab = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab("SurtlingCore") : null;
            if (prefab != null)
            {
                resolvedName = "SurtlingCore";
            }
            else if (ZNetScene.instance != null)
            {
                string[] candidates = { "SurtlingCore", "LuredWisp", "piece_groundtorch_blue", "vfx_LevelUp" };
                for (int i = 0; i < candidates.Length; i++)
                {
                    prefab = ZNetScene.instance.GetPrefab(candidates[i]);
                    if (prefab != null)
                    {
                        resolvedName = candidates[i];
                        break;
                    }
                }
            }

            if (prefab == null)
            {
                return null;
            }

            Transform staging = EnsureVfxStagingHolder();
            GameObject clone = null;
            bool prevForceDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity, staging);
                if (clone != null)
                {
                    StripNetworkAndPhysicsImmediate(clone);
                    DisableChildAnimatorEvents(clone);
                    clone.transform.SetParent(parent, false);
                    clone.transform.localPosition = Vector3.zero;
                    clone.transform.localRotation = Quaternion.identity;
                    float scale = string.Equals(resolvedName, "SurtlingCore", StringComparison.OrdinalIgnoreCase)
                        ? surtlingScale
                        : altScale;
                    clone.transform.localScale = Vector3.one * scale;
                    clone.SetActive(true);
                }
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevForceDisable;
            }

            return clone;
        }

        private static void DisableChildAnimatorEvents(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            Animator[] animators = root.GetComponentsInChildren<Animator>(true);
            for (int i = 0; i < animators.Length; i++)
            {
                if (animators[i] != null)
                {
                    animators[i].fireEvents = false;
                    animators[i].applyRootMotion = false;
                    animators[i].cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                }
            }
        }

        private static void TriggerPlayerAnimIfOwned(Player player, string triggerName)
        {
            if (player == null || player.IsDead() || string.IsNullOrEmpty(triggerName))
            {
                return;
            }

            bool owned = player == Player.m_localPlayer ||
                         (player.m_nview != null && player.m_nview.IsValid() && player.m_nview.IsOwner());
            if (owned)
            {
                player.m_zanim?.SetTrigger(triggerName);
            }
        }

        private static Vector3 LiftPassEndpointIfFootLevel(Vector3 pos, Player playerHint)
        {
            if (playerHint != null && Mathf.Abs(pos.y - playerHint.transform.position.y) < 0.75f)
            {
                return pos + (Vector3.up * 1.65f);
            }

            return pos + (Vector3.up * 1.45f);
        }

        private static void BuildHotPotatoCoreVisual(Vector3 worldPos)
        {
            DestroyHotPotatoCoreVisual();
            if (GUIManager.IsHeadless())
            {
                return;
            }

            _hotPotatoCoreRoot = new GameObject("DR_HotPotatoOverheadCore");
            _hotPotatoCoreRoot.hideFlags = HideFlags.HideAndDontSave;
            _hotPotatoCoreRoot.transform.position = worldPos;

            string resolvedCoreName;
            GameObject visualChild = TryInstantiateStrippedOrbPrefab(
                _hotPotatoCoreRoot.transform,
                surtlingScale: 1.8f,
                altScale: 0.72f,
                out resolvedCoreName);

            if (visualChild == null)
            {
                visualChild = new GameObject("HotPotatoCoreOrb");
                visualChild.hideFlags = HideFlags.HideAndDontSave;
                visualChild.transform.SetParent(_hotPotatoCoreRoot.transform, false);
                visualChild.transform.localPosition = Vector3.zero;
                visualChild.transform.localScale = Vector3.one;

                // Fiery energy halo ring fallback (non-primitive)
                LineRenderer halo = visualChild.AddComponent<LineRenderer>();
                halo.useWorldSpace = false;
                halo.loop = true;
                const int ringSegments = 16;
                halo.positionCount = ringSegments;
                halo.startWidth = 0.08f;
                halo.endWidth = 0.08f;
                halo.startColor = new Color(1.0f, 0.80f, 0.20f, 0.95f);
                halo.endColor = new Color(1.0f, 0.26f, 0.04f, 0.95f);
                halo.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                halo.receiveShadows = false;
                float step = (Mathf.PI * 2f) / ringSegments;
                for (int i = 0; i < ringSegments; i++)
                {
                    float angle = i * step;
                    halo.SetPosition(i, new Vector3(Mathf.Cos(angle) * 0.26f, Mathf.Sin(angle) * 0.26f, 0f));
                }

                Material haloMat = CreateOwnedArcadeMaterial(new Color(1.0f, 0.45f, 0.08f, 1f), emissive: false);
                if (haloMat != null)
                {
                    halo.sharedMaterial = haloMat;
                }
            }

            _hotPotatoCoreVisual = visualChild.transform;
            _hotPotatoCoreBaseScale = _hotPotatoCoreVisual.localScale;

            // Rising embers ParticleSystem
            var emberObj = new GameObject("HotPotatoEmbers");
            emberObj.hideFlags = HideFlags.HideAndDontSave;
            emberObj.transform.SetParent(_hotPotatoCoreRoot.transform, false);
            ParticleSystem ps = emberObj.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = ps.main;
            main.loop = true;
            main.startLifetime = 0.55f;
            main.startSpeed = 1.6f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.14f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.85f, 0.22f, 0.95f),
                new Color(1.0f, 0.18f, 0.04f, 0.90f));
            main.maxParticles = 90;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(18f);

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.26f;

            ParticleSystemRenderer psr = emberObj.GetComponent<ParticleSystemRenderer>();
            Material emberMat = CreateOwnedArcadeMaterial(new Color(1.0f, 0.65f, 0.18f, 0.95f), emissive: false);
            if (psr != null && emberMat != null)
            {
                psr.sharedMaterial = emberMat;
                psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }

            _hotPotatoCoreEmbers = ps;

            // Warm->Red Point Light
            var lightObj = new GameObject("HotPotatoCoreLight");
            lightObj.hideFlags = HideFlags.HideAndDontSave;
            lightObj.transform.SetParent(_hotPotatoCoreRoot.transform, false);
            Light lightComp = lightObj.AddComponent<Light>();
            lightComp.type = LightType.Point;
            lightComp.color = new Color(1.0f, 0.68f, 0.18f);
            lightComp.range = 5.0f;
            lightComp.intensity = 2.4f;
            _hotPotatoCoreLight = lightComp;
        }

        private static void DestroyHotPotatoCoreVisual()
        {
            if (_hotPotatoCoreRoot != null)
            {
                UnityEngine.Object.Destroy(_hotPotatoCoreRoot);
                _hotPotatoCoreRoot = null;
            }

            _hotPotatoCoreVisual = null;
            _hotPotatoCoreEmbers = null;
            _hotPotatoCoreLight = null;
        }

        private static Material CreateOwnedArcadeMaterial(Color color, bool emissive)
        {
            Shader shader = emissive
                ? (Shader.Find("Standard") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color"))
                : (Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
            if (shader == null)
            {
                return null;
            }

            var mat = new Material(shader);
            mat.hideFlags = HideFlags.HideAndDontSave;
            mat.color = color;
            if (emissive && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", color * 1.8f);
            }

            OwnedArcadeMaterials.Add(mat);
            return mat;
        }

        private static Texture2D EnsureFrostShatterParticleTexture()
        {
            if (_frostShatterParticleTex != null)
            {
                return _frostShatterParticleTex;
            }

            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                name = "Deathrun_FrostShatterShardTex",
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                float dy = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    // Faceted elongated crystal diamond silhouette so shards read as crisp ice splinters
                    float d = (Mathf.Abs(dx) / 0.56f) + (Mathf.Abs(dy) / 0.94f);
                    float edgeAlpha = Mathf.Clamp01((1.0f - d) * 6.5f);
                    float facet = (dx < 0.08f && dy > -0.15f) ? 1.0f : 0.84f;
                    float alpha = edgeAlpha * (0.78f + (0.22f * Mathf.Clamp01(1.0f - d)));
                    tex.SetPixel(x, y, new Color(facet, Mathf.Min(1f, facet + 0.06f), 1f, alpha));
                }
            }

            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            _frostShatterParticleTex = tex;
            return tex;
        }

        private static Material EnsureFrostShatterParticleMaterial()
        {
            if (_frostShatterParticleMat != null)
            {
                return _frostShatterParticleMat;
            }

            Material mat = CreateOwnedArcadeMaterial(Color.white, emissive: false);
            if (mat != null)
            {
                mat.name = "Deathrun_FrostShatterParticleMat";
                mat.mainTexture = EnsureFrostShatterParticleTexture();
                if (mat.HasProperty(SpleefColorPropId))
                {
                    mat.SetColor(SpleefColorPropId, Color.white);
                }
            }

            _frostShatterParticleMat = mat;
            return mat;
        }

        private static void SpawnFrostIceShatterVfx(Vector3 worldPos)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            // Skip vanilla vfx_ice_destroyed / vfx_RockDestroyed smoke/dust billboard prefabs so no
            // oversized opaque billboard puff can white-out the camera; emit only crisp crystalline
            // ice shards centered at the floe base position while keeping the plunging floe 100% visible.
            Material particleMat = EnsureFrostShatterParticleMaterial();
            if (_frostShatterMpb == null)
            {
                _frostShatterMpb = new MaterialPropertyBlock();
            }

            _frostShatterMpb.Clear();
            _frostShatterMpb.SetColor(SpleefColorPropId, FrostIceShatterColor);
            _frostShatterMpb.SetColor(SpleefTintColorPropId, FrostIceShatterColor);

            var burstObj = new GameObject("Deathrun_IceShatterBurst");
            burstObj.hideFlags = HideFlags.HideAndDontSave;
            burstObj.transform.position = worldPos;
            burstObj.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);

            ParticleSystem burstPs = burstObj.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule bMain = burstPs.main;
            bMain.loop = false;
            bMain.duration = 0.35f;
            bMain.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
            bMain.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 5.5f);
            bMain.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.22f);
            bMain.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            bMain.gravityModifier = new ParticleSystem.MinMaxCurve(1.4f);
            bMain.startColor = new ParticleSystem.MinMaxGradient(
                FrostIceShatterColor,
                new Color(0.90f, 0.97f, 1.0f, 0.85f));
            bMain.maxParticles = 32;
            bMain.simulationSpace = ParticleSystemSimulationSpace.World;

            ParticleSystem.EmissionModule bEmission = burstPs.emission;
            bEmission.enabled = false;

            ParticleSystem.ShapeModule bShape = burstPs.shape;
            bShape.enabled = true;
            bShape.shapeType = ParticleSystemShapeType.Cone;
            bShape.angle = 65f;
            bShape.radius = 0.85f;

            ParticleSystemRenderer bPsr = burstObj.GetComponent<ParticleSystemRenderer>();
            if (bPsr != null)
            {
                bPsr.renderMode = ParticleSystemRenderMode.Billboard;
                bPsr.maxParticleSize = 0.07f;
                if (particleMat != null)
                {
                    bPsr.sharedMaterial = particleMat;
                }

                bPsr.SetPropertyBlock(_frostShatterMpb);
                bPsr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                bPsr.receiveShadows = false;
            }

            burstPs.Emit(24);
            UnityEngine.Object.Destroy(burstObj, 1.4f);
        }

        private sealed class SpleefTileCrumbleRunner : MonoBehaviour
        {
            public const float WarningPreTiltDegrees = 7.5f;
            public const float WarningInitialDipMeters = -0.14f;
            public const float WarningLateralShudderMeters = 0.09f;
            public const float MaxWarningEmissionIntensity = 0.35f;

            private float _warningSec = 0.55f;
            private float _fallSec = 0.70f;
            private float _elapsed;
            private float _fallElapsed;
            private float _fallVelY;
            private float _seed;
            private float _tiltSignX = 1f;
            private float _tiltSignZ = 1f;
            private bool _isFalling;
            private bool _hasNetView;

            private Vector3 _basePos;
            private Quaternion _baseRot;
            private Vector3 _baseScale;
            private Vector3 _driftVelXZ;
            private Vector3 _tumbleAngularVel;

            private Renderer[] _renderers;
            private Color[] _baseAlbedoColors;
            private MaterialPropertyBlock _mpb;

            public void Begin(float warningSec, float fallSec)
            {
                _warningSec = Mathf.Max(0.05f, warningSec);
                _fallSec = Mathf.Max(0.15f, fallSec);
                _elapsed = 0f;
                _fallElapsed = 0f;
                _isFalling = false;
                _hasNetView = GetComponent<ZNetView>() != null;

                _basePos = transform.position;
                _baseRot = transform.rotation;
                _baseScale = transform.localScale;

                int hash = gameObject.GetInstanceID();
                _seed = (hash & 0xFFFF) * 0.0137f;
                float s1 = ((hash & 1) == 0) ? 1f : -1f;
                float s2 = ((hash & 2) == 0) ? 1f : -1f;
                float s3 = ((hash & 4) == 0) ? 1f : -1f;
                _tiltSignX = s1;
                _tiltSignZ = s3;
                _tumbleAngularVel = new Vector3(175f * s1, 145f * s2, 160f * s3);
                _driftVelXZ = new Vector3(0.45f * s1, 0f, 0.45f * s3);

                _mpb = new MaterialPropertyBlock();
                _renderers = GetComponentsInChildren<Renderer>(true);
                if (_renderers != null && _renderers.Length > 0)
                {
                    _baseAlbedoColors = new Color[_renderers.Length];
                    for (int i = 0; i < _renderers.Length; i++)
                    {
                        Renderer rend = _renderers[i];
                        Material shared = rend != null ? rend.sharedMaterial : null;
                        _baseAlbedoColors[i] = (shared != null && shared.HasProperty(SpleefColorPropId))
                            ? shared.GetColor(SpleefColorPropId)
                            : new Color(0.93f, 0.98f, 1.0f, 1f);
                    }
                }

                ActiveSpleefCrumblers.Add(this);
            }

            private void Update()
            {
                float dt = Mathf.Min(Time.deltaTime, 0.05f);
                if (dt <= 0f)
                {
                    return;
                }

                if (!_isFalling)
                {
                    _elapsed += dt;
                    float u = Mathf.Clamp01(_elapsed / _warningSec);

                    // Controlled icy-cyan-to-amber crack highlight via MaterialPropertyBlock (<= 0.35 emission)
                    // so the chiseled glacier albedo, fissures, and normal relief stay crisp (never flat unlit washout).
                    float pulse = 0.5f + (0.5f * Mathf.Sin((_elapsed * 26f) + _seed));
                    float emissionIntensity = Mathf.Min(
                        MaxWarningEmissionIntensity,
                        (0.14f + (0.16f * u)) + (0.05f * pulse));
                    Color crackHighlight = Color.Lerp(
                        new Color(0.38f, 0.88f, 1.0f, 1f),
                        new Color(1.0f, 0.62f, 0.22f, 1f),
                        u);
                    Color controlledEmission = crackHighlight * emissionIntensity;
                    Color subtleAlbedoShift = Color.Lerp(
                        new Color(0.76f, 0.94f, 1.0f, 1f),
                        new Color(1.0f, 0.84f, 0.58f, 1f),
                        u);

                    if (_renderers != null && _mpb != null)
                    {
                        float albedoBlend = 0.18f + (0.20f * u);
                        for (int i = 0; i < _renderers.Length; i++)
                        {
                            Renderer rend = _renderers[i];
                            if (rend == null)
                            {
                                continue;
                            }

                            Color baseCol = (_baseAlbedoColors != null && i < _baseAlbedoColors.Length)
                                ? _baseAlbedoColors[i]
                                : new Color(0.93f, 0.98f, 1.0f, 1f);
                            _mpb.Clear();
                            _mpb.SetColor(SpleefColorPropId, Color.Lerp(baseCol, subtleAlbedoShift, albedoBlend));
                            _mpb.SetColor(SpleefEmissionColorPropId, controlledEmission);
                            rend.SetPropertyBlock(_mpb);
                        }
                    }

                    // Unmistakable physical instability during warning (prominent by Frame 2 +0.30s):
                    // -0.14m initial dip, ±0.09m lateral shudder, and 7.5° pre-tilt lean + wobble
                    float dipY = WarningInitialDipMeters * (0.45f + (0.55f * u));
                    float jitterAmp = WarningLateralShudderMeters * (0.55f + (0.45f * u));
                    float jx = Mathf.Sin((_elapsed * 78f) + _seed) * jitterAmp;
                    float jz = Mathf.Cos((_elapsed * 92f) + (_seed * 1.7f)) * jitterAmp;
                    transform.position = _basePos + new Vector3(jx, dipY, jz);

                    float preTiltDeg = WarningPreTiltDegrees * (0.55f + (0.45f * u));
                    float wobbleAmp = 3.2f * (0.50f + (0.50f * u));
                    float wx = (_tiltSignX * preTiltDeg) + (Mathf.Sin((_elapsed * 54f) + (_seed * 0.7f)) * wobbleAmp);
                    float wz = (_tiltSignZ * (preTiltDeg * 0.75f)) + (Mathf.Cos((_elapsed * 62f) + (_seed * 1.3f)) * wobbleAmp);
                    transform.rotation = _baseRot * Quaternion.Euler(wx, 0f, wz);

                    if (_elapsed >= _warningSec)
                    {
                        EnterTumblingFreeFall();
                    }

                    return;
                }

                // 0.7s accelerating tumbling free-fall
                _fallElapsed += dt;
                _fallVelY -= 24.0f * dt;
                transform.position += new Vector3(_driftVelXZ.x * dt, _fallVelY * dt, _driftVelXZ.z * dt);
                transform.Rotate(_tumbleAngularVel * dt, Space.Self);

                float fallU = Mathf.Clamp01(_fallElapsed / _fallSec);
                if (fallU > 0.65f)
                {
                    float shrink = 1f - ((fallU - 0.65f) / 0.35f);
                    transform.localScale = _baseScale * Mathf.Clamp01(shrink);
                }

                if (_fallElapsed >= _fallSec)
                {
                    if (_hasNetView)
                    {
                        if (_renderers != null)
                        {
                            for (int i = 0; i < _renderers.Length; i++)
                            {
                                if (_renderers[i] != null)
                                {
                                    _renderers[i].enabled = false;
                                }
                            }
                        }
                    }
                    else
                    {
                        gameObject.SetActive(false);
                        UnityEngine.Object.Destroy(gameObject);
                        return;
                    }

                    UnityEngine.Object.Destroy(this);
                }
            }

            private void EnterTumblingFreeFall()
            {
                _isFalling = true;
                _fallElapsed = 0f;
                _fallVelY = -1.6f;

                Collider[] cols = GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] != null)
                    {
                        cols[i].enabled = false;
                    }
                }

                SpawnFrostIceShatterVfx(_basePos);
            }

            private void OnDestroy()
            {
                ActiveSpleefCrumblers.Remove(this);
            }
        }

        private sealed class HotPotatoPassArcRunner : MonoBehaviour
        {
            private const int TrailSegments = 10;

            private Vector3 _p0;
            private Vector3 _p1;
            private Vector3 _p2;
            private float _duration = 0.14f;
            private float _elapsed;

            private Transform _orbTransform;
            private LineRenderer _trail;
            private Material _orbMat;
            private Material _trailMat;

            public void Begin(Vector3 fromPos, Vector3 toPos, float durationSec)
            {
                _p0 = fromPos;
                _p2 = toPos;
                _p1 = ((fromPos + toPos) * 0.5f) + (Vector3.up * 2.1f);
                _duration = Mathf.Max(0.05f, durationSec);
                _elapsed = 0f;

                // Glowing fireball orb (zero-ZDO stripped Valheim core + ParticleSystem + Light)
                var orb = new GameObject("FireballPassOrb");
                orb.hideFlags = HideFlags.HideAndDontSave;
                orb.transform.SetParent(transform, false);
                _orbTransform = orb.transform;

                string passCoreName;
                TryInstantiateStrippedOrbPrefab(orb.transform, surtlingScale: 1.4f, altScale: 0.55f, out passCoreName);

                ParticleSystem corePs = orb.AddComponent<ParticleSystem>();
                ParticleSystem.MainModule psMain = corePs.main;
                psMain.loop = true;
                psMain.startLifetime = 0.22f;
                psMain.startSpeed = 0.6f;
                psMain.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.28f);
                psMain.startColor = new ParticleSystem.MinMaxGradient(
                    new Color(1.0f, 0.90f, 0.32f, 1f),
                    new Color(1.0f, 0.32f, 0.06f, 0.95f));
                psMain.maxParticles = 32;
                psMain.simulationSpace = ParticleSystemSimulationSpace.World;

                ParticleSystem.EmissionModule psEmission = corePs.emission;
                psEmission.enabled = true;
                psEmission.rateOverTime = new ParticleSystem.MinMaxCurve(45f);

                ParticleSystem.ShapeModule psShape = corePs.shape;
                psShape.enabled = true;
                psShape.shapeType = ParticleSystemShapeType.Sphere;
                psShape.radius = 0.14f;

                Shader orbShader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard");
                if (orbShader != null)
                {
                    _orbMat = new Material(orbShader);
                    _orbMat.hideFlags = HideFlags.HideAndDontSave;
                    _orbMat.color = new Color(1.0f, 0.72f, 0.16f, 1f);
                    ParticleSystemRenderer psr = orb.GetComponent<ParticleSystemRenderer>();
                    if (psr != null)
                    {
                        psr.sharedMaterial = _orbMat;
                        psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        psr.receiveShadows = false;
                    }
                }

                Light pointLight = orb.AddComponent<Light>();
                pointLight.type = LightType.Point;
                pointLight.color = new Color(1.0f, 0.45f, 0.08f);
                pointLight.range = 5.5f;
                pointLight.intensity = 3.5f;

                // Fiery streak ribbon LineRenderer
                LineRenderer lr = gameObject.AddComponent<LineRenderer>();
                lr.useWorldSpace = true;
                lr.positionCount = TrailSegments;
                lr.startWidth = 0.04f;
                lr.endWidth = 0.26f;
                lr.startColor = new Color(1.0f, 0.20f, 0.04f, 0.15f);
                lr.endColor = new Color(1.0f, 0.90f, 0.32f, 0.98f);
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;

                Shader trailShader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard");
                if (trailShader != null)
                {
                    _trailMat = new Material(trailShader);
                    _trailMat.hideFlags = HideFlags.HideAndDontSave;
                    _trailMat.color = Color.white;
                    lr.sharedMaterial = _trailMat;
                }

                _trail = lr;
                ActiveHotPotatoPassArcs.Add(this);
                UpdatePositions(0f);
            }

            private void Update()
            {
                _elapsed += Mathf.Min(Time.deltaTime, 0.05f);
                float t = Mathf.Clamp01(_elapsed / _duration);
                UpdatePositions(t);

                if (_elapsed >= _duration)
                {
                    SpawnZeroZdoStrippedVfx("vfx_fireball_explode", _p2, 1.4f);
                    UnityEngine.Object.Destroy(gameObject);
                }
            }

            private void UpdatePositions(float headT)
            {
                Vector3 headPos = EvaluateQuadraticBezier(_p0, _p1, _p2, headT);
                if (_orbTransform != null)
                {
                    _orbTransform.position = headPos;
                }

                if (_trail != null)
                {
                    float tailT = Mathf.Max(0f, headT - 0.55f);
                    for (int i = 0; i < TrailSegments; i++)
                    {
                        float segFrac = i / (float)(TrailSegments - 1);
                        float sampleT = Mathf.Lerp(tailT, headT, segFrac);
                        _trail.SetPosition(i, EvaluateQuadraticBezier(_p0, _p1, _p2, sampleT));
                    }
                }
            }

            private static Vector3 EvaluateQuadraticBezier(Vector3 p0, Vector3 p1, Vector3 p2, float t)
            {
                float u = 1f - t;
                return (u * u * p0) + (2f * u * t * p1) + (t * t * p2);
            }

            private void OnDestroy()
            {
                ActiveHotPotatoPassArcs.Remove(this);
                if (_orbMat != null)
                {
                    UnityEngine.Object.Destroy(_orbMat);
                    _orbMat = null;
                }

                if (_trailMat != null)
                {
                    UnityEngine.Object.Destroy(_trailMat);
                    _trailMat = null;
                }
            }
        }

        private static GameObject FindFirstAvailablePrefab(string[] candidates)
        {
            if (candidates == null || ZNetScene.instance == null)
            {
                return null;
            }

            for (int i = 0; i < candidates.Length; i++)
            {
                GameObject prefab = ZNetScene.instance.GetPrefab(candidates[i]);
                if (prefab != null)
                {
                    return prefab;
                }
            }

            return null;
        }

        private static void DestroyServerZdo(ZDOID zdoid)
        {
            DeathrunCourseManager.DestroyNetworkedZdoSafe(zdoid);
        }

        // -----------------------------------------------------------------
        // Movement Stamina Scaling & Temp Loadout Drop Guard
        // -----------------------------------------------------------------

        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.DropItem), new[] { typeof(Inventory), typeof(ItemDrop.ItemData), typeof(int) })]
        private static class HumanoidDropItemGuardPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Humanoid __instance, ItemDrop.ItemData item, ref bool __result)
            {
                if (DeathrunCombatFirewall.IsMatchActive &&
                    __instance is Player &&
                    IsTemporaryKitItem(item))
                {
                    __result = false;
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.UseStamina), new[] { typeof(float) })]
        private static class PlayerUseStaminaScalingPatch
        {
            [HarmonyPrefix]
            private static void Prefix(Player __instance, ref float v)
            {
                if (!DeathrunCombatFirewall.IsMatchActive ||
                    __instance == null ||
                    __instance != Player.m_localPlayer ||
                    v <= 0f)
                {
                    return;
                }

                if (DeathrunCombatFirewall.ActiveMode == DeathrunGameMode.LokisGauntlet ||
                    DeathrunCombatFirewall.ActiveMode == DeathrunGameMode.KnockbackDerby)
                {
                    DeathrunBalanceData cfg = DeathrunBalanceConfig.Current;
                    float scale = cfg != null ? Mathf.Clamp(cfg.RunnerStaminaCostMultiplier, 0f, 2f) : 0.25f;
                    v *= scale;
                }
            }
        }
    }
}
