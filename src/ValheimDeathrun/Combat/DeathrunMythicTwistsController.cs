using System;
using System.Collections.Generic;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using ValheimDeathrun.Match;

namespace ValheimDeathrun.Combat
{
    /// <summary>
    /// Custom Valheim 1.0 3-method Hoverable + Interactable overlay attached to the
    /// Draugr Siege Meadhall ShieldGenerator Dome Ward for Nail-based refueling ([E])
    /// and fuel-powered Overcharge shockwaves ([Shift+E]).
    /// </summary>
    public sealed class ShieldGeneratorNailRefuel : MonoBehaviour, Hoverable, Interactable
    {
        private ShieldGenerator _generator;

        public void Bind(ShieldGenerator generator)
        {
            _generator = generator;
        }

        public string GetHoverText()
        {
            if (_generator == null)
            {
                _generator = GetComponent<ShieldGenerator>();
            }

            if (_generator != null && _generator.m_nview == null)
            {
                _generator.m_nview = _generator.GetComponent<ZNetView>();
            }

            DeathrunBalanceData cfg = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();
            float fuel = _generator != null && _generator.m_nview != null && _generator.m_nview.IsValid()
                ? _generator.GetFuel()
                : 0f;
            int maxFuel = _generator != null && _generator.m_maxFuel > 0 ? _generator.m_maxFuel : 10;

            string overchargeLine = fuel >= 4f
                ? "[<color=yellow><b>Shift+$KEY_Use</b></color>] Overcharge Shockwave (-3 Fuel)"
                : "<color=#AAAAAA>Overcharge Shockwave (Requires 4+ Fuel)</color>";

            string raw = $"Meadhall Dome Ward ({fuel:0.#}/{maxFuel} Fuel)\n" +
                         $"[<color=yellow><b>$KEY_Use</b></color>] Refuel Dome Ward (-{cfg.SiegeShieldRefuelNailCost} Nails)\n" +
                         overchargeLine;
            return DeathrunConfig.LocalizeHoverText(raw);
        }

        public string GetHoverName() => "Meadhall Dome Ward";

        public float GetHoverOffset() => 1.25f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || !(user is Player player) || player.IsDead())
            {
                return false;
            }

            if (!DeathrunCombatFirewall.IsMatchActive ||
                DeathrunCombatFirewall.ActiveMode != DeathrunGameMode.DraugrSiege ||
                (DeathrunCombatFirewall.ActivePhase != DeathrunPhase.Fortify &&
                 DeathrunCombatFirewall.ActivePhase != DeathrunPhase.Siege))
            {
                return false;
            }

            if (DeathrunCombatFirewall.ResolvePlayerRole != null)
            {
                string peerId = DeathrunCombatFirewall.ResolveNormalizedPeerId(player);
                if (DeathrunCombatFirewall.ResolvePlayerRole(peerId) != DeathrunRole.Survivor)
                {
                    return false;
                }
            }

            if (_generator == null)
            {
                _generator = GetComponent<ShieldGenerator>();
            }

            if (_generator != null && _generator.m_nview == null)
            {
                _generator.m_nview = _generator.GetComponent<ZNetView>();
            }

            ZDOID zdoId = ZDOID.None;
            if (_generator != null && _generator.m_nview != null && _generator.m_nview.IsValid())
            {
                ZDO zdo = _generator.m_nview.GetZDO();
                if (zdo != null)
                {
                    zdoId = zdo.m_uid;
                }
            }

            DeathrunBalanceData cfg = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();
            float fuel = _generator != null && _generator.m_nview != null && _generator.m_nview.IsValid()
                ? _generator.GetFuel()
                : 0f;
            int maxFuel = _generator != null && _generator.m_maxFuel > 0 ? _generator.m_maxFuel : 10;
            int nailCost = Mathf.Max(1, cfg.SiegeShieldRefuelNailCost);

            bool isOvercharge = alt || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (isOvercharge)
            {
                if (fuel < 4f)
                {
                    player.Message(
                        MessageHud.MessageType.Center,
                        "Dome Ward needs at least 4 fuel to Overcharge!",
                        0,
                        null,
                        false);
                    return false;
                }

                player.Message(
                    MessageHud.MessageType.Center,
                    "Overcharging Dome Ward shockwave...",
                    0,
                    null,
                    false);
            }
            else
            {
                if (fuel >= maxFuel - 0.05f)
                {
                    player.Message(
                        MessageHud.MessageType.Center,
                        $"Dome Ward is already at full fuel ({maxFuel}/{maxFuel})!",
                        0,
                        null,
                        false);
                    return false;
                }

                if (DeathrunStateMachine.LocalNailsRemaining < nailCost)
                {
                    player.Message(
                        MessageHud.MessageType.Center,
                        $"Not enough Siege Nails ({nailCost} required)!",
                        0,
                        null,
                        false);
                    return false;
                }

                player.Message(
                    MessageHud.MessageType.Center,
                    $"Refueling Dome Ward (-{nailCost} Nails)...",
                    0,
                    null,
                    false);
            }

            int opCode = isOvercharge
                ? DeathrunRpcBus.BarricadeOpShieldOvercharge
                : DeathrunRpcBus.BarricadeOpShieldRefuel;

            DeathrunRpcBus.SendBarricadeActionReq(
                opCode,
                "piece_shieldgenerator",
                zdoId,
                transform.position);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
    }

    /// <summary>
    /// Orchestrates all four ValheimDeathrun v1.1.0 Mythic Twists:
    /// 1. Ashlands Asksvin/Lox Lava Rodeo &amp; AsksvinSkyJoust Finale (with safe pre-destroy dismount)
    /// 2. DraugrSiege ShieldGenerator Dome Ward (Nail refuel / Overcharge) &amp; Wave 4 Forsaken Herald
    /// 3. Swooping zero-ZDO Valkyrie extraction + Hugin/Munin shoutcasters (strict singleton strip)
    /// 4. Mistlands Demister Leader-Draft Gauntlet fog &amp; SE_Demister leader aura
    /// Uses ZNet.instance.IsServer() and GUIManager.IsHeadless(); every ephemeral ZDO sets Persistent = false.
    /// </summary>
    public static class DeathrunMythicTwistsController
    {
        private const float ValkyrieDescentDurationSec = 6.0f;
        private const float ValkyrieHoverHeightMeters = 6.0f;
        private const float ValkyrieLightningIntervalSec = 3.5f;
        private const float Wave4HeraldMaxHp = 1200f;
        private const float ExtractionAscensionRadiusMeters = 4.0f;
        private const float ExtractionAscensionDebounceSec = 1.25f;

        private static readonly int PlayerPrefabHash = "Player".GetStableHashCode();
        private static readonly int DemisterStatusHash = "Demister".GetStableHashCode();

        private static readonly List<ZDOID> ActiveRodeoMountZdos = new List<ZDOID>(16);
        private static readonly List<Material> ExtractionBeamMaterials = new List<Material>(8);

        private static ShieldGenerator _activeSiegeWard;
        private static ZDOID _activeSiegeWardZdoId = ZDOID.None;

        private static ZDOID _wave4HeraldZdoId = ZDOID.None;
        private static bool _wave4HeraldSpawned;
        private static bool _hasForcedHeraldEnv;

        private static GameObject _stagingHolder;
        private static GameObject _huginPuppet;
        private static GameObject _muninPuppet;
        private static GameObject _valkyriePuppet;
        private static GameObject _extractionBeamRoot;
        private static LineRenderer _extractionOuterBeamLine;
        private static LineRenderer _extractionInnerBeamLine;
        private static Transform _extractionRuneRing;
        private static ParticleSystem _extractionMotes;
        private static Light _extractionLight;
        private static float _valkyrieElapsedSec;
        private static float _valkyrieLightningTimerSec;
        private static bool _localAscensionTriggeredThisExtraction;
        private static float _lastAscensionGestureTime = -10f;

        private static bool _mistlandsEnvActive;
        private static bool _localHasDemisterBuff;

        // -----------------------------------------------------------------
        // 1. Ashlands Asksvin / Lox Lava Rodeo & AsksvinSkyJoust Finale
        // -----------------------------------------------------------------

        public static void SpawnAsksvinRodeoMountsServer(IReadOnlyList<Vector3> spawnPositions, float mountHp = 800f)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZNetScene.instance == null ||
                spawnPositions == null || spawnPositions.Count == 0)
            {
                return;
            }

            GameObject prefab = ZNetScene.instance.GetPrefab("Asksvin")
                                ?? ZNetScene.instance.GetPrefab("Lox");
            if (prefab == null)
            {
                Jotunn.Logger.LogWarning("[ValheimDeathrun.MythicTwists] Neither Asksvin nor Lox prefab found in ZNetScene.");
                return;
            }

            float clampedHp = Mathf.Clamp(mountHp, 100f, 5000f);

            for (int i = 0; i < spawnPositions.Count; i++)
            {
                Vector3 pos = spawnPositions[i];
                GameObject mountObj = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity);
                if (mountObj == null)
                {
                    continue;
                }

                ZNetView nview = mountObj.GetComponent<ZNetView>();
                ZDO zdo = null;
                if (nview != null && nview.IsValid())
                {
                    zdo = nview.GetZDO();
                    if (zdo != null && zdo.IsValid())
                    {
                        zdo.Persistent = false;
                        zdo.Set(DeathrunZdoKeys.CoursePiece, true);
                        zdo.Set(DeathrunZdoKeys.RodeoMount, true);
                        ActiveRodeoMountZdos.Add(zdo.m_uid);
                    }
                }

                Tameable tameable = mountObj.GetComponent<Tameable>();
                if (tameable != null)
                {
                    tameable.Tame();
                    tameable.SetSaddle(true);
                }

                Character ch = mountObj.GetComponent<Character>();
                if (ch != null)
                {
                    ch.SetMaxHealth(clampedHp);
                    ch.SetHealth(clampedHp);
                }

                if (zdo != null && zdo.IsValid())
                {
                    zdo.Set(ZDOVars.s_health, clampedHp);
                }
            }
        }

        public static void DespawnAsksvinMountsSafeServer(Action broadcastForceDismountCallback)
        {
            // Mandatory invariant: force-dismount ALL remote & local riders BEFORE destroying any mount ZDO.
            broadcastForceDismountCallback?.Invoke();

            if (!GUIManager.IsHeadless() && Player.m_localPlayer != null)
            {
                DeathrunMovementAndGadgets.ForceLocalDismount(Player.m_localPlayer);
            }

            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null)
            {
                ActiveRodeoMountZdos.Clear();
                return;
            }

            // Ensure any local saddle instance also runs OnUseStop before destruction.
            if (!GUIManager.IsHeadless() && Player.m_localPlayer != null && ZNetScene.instance != null)
            {
                for (int i = 0; i < ActiveRodeoMountZdos.Count; i++)
                {
                    ZDO zdo = ZDOMan.instance.GetZDO(ActiveRodeoMountZdos[i]);
                    if (zdo == null || !zdo.IsValid())
                    {
                        continue;
                    }

                    ZNetView view = ZNetScene.instance.FindInstance(zdo);
                    if (view != null)
                    {
                        Tameable tameable = view.GetComponent<Tameable>();
                        if (tameable != null && tameable.m_saddle != null)
                        {
                            tameable.m_saddle.OnUseStop(Player.m_localPlayer);
                        }
                    }
                }
            }

            var seen = new HashSet<ZDOID>();
            for (int i = ActiveRodeoMountZdos.Count - 1; i >= 0; i--)
            {
                ZDOID id = ActiveRodeoMountZdos[i];
                if (!id.IsNone() && seen.Add(id))
                {
                    DestroyServerZdoSafe(id);
                }
            }

            ActiveRodeoMountZdos.Clear();

            // Sweep any remaining tagged rodeo mounts in ZDOMan to prevent orphaned ZDOs.
            if (ZDOMan.instance.m_objectsByID != null)
            {
                var extras = new List<ZDOID>();
                foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
                {
                    if (zdo == null || !zdo.IsValid() || zdo.GetPrefab() == PlayerPrefabHash)
                    {
                        continue;
                    }

                    if (zdo.GetBool(DeathrunZdoKeys.RodeoMount, false) && seen.Add(zdo.m_uid))
                    {
                        extras.Add(zdo.m_uid);
                    }
                }

                for (int i = 0; i < extras.Count; i++)
                {
                    DestroyServerZdoSafe(extras[i]);
                }
            }
        }

        /// <summary>
        /// Server tick helper pruning any Rodeo or AsksvinSkyJoust mount ZDOs that fell
        /// below the active KillFloorY mid-round so fallen mounts are cleaned up promptly.
        /// </summary>
        public static void TickServerPruneFallenMounts(float killFloorY = DeathrunConstants.KillFloorY)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null || ActiveRodeoMountZdos.Count == 0)
            {
                return;
            }

            for (int i = ActiveRodeoMountZdos.Count - 1; i >= 0; i--)
            {
                ZDOID id = ActiveRodeoMountZdos[i];
                if (id.IsNone())
                {
                    ActiveRodeoMountZdos.RemoveAt(i);
                    continue;
                }

                ZDO zdo = ZDOMan.instance.GetZDO(id);
                if (zdo == null || !zdo.IsValid())
                {
                    ActiveRodeoMountZdos.RemoveAt(i);
                    continue;
                }

                if (zdo.GetPosition().y < killFloorY)
                {
                    DestroyServerZdoSafe(id);
                    ActiveRodeoMountZdos.RemoveAt(i);
                }
            }
        }

        // -----------------------------------------------------------------
        // 2. DraugrSiege ShieldGenerator Dome Ward + Wave 4 Forsaken Herald
        // -----------------------------------------------------------------

        public static void SpawnSiegeDomeWardServer(Vector3 hearthPos, float initialFuel = 5f)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZNetScene.instance == null)
            {
                return;
            }

            if (!_activeSiegeWardZdoId.IsNone())
            {
                DestroyServerZdoSafe(_activeSiegeWardZdoId);
                _activeSiegeWardZdoId = ZDOID.None;
                _activeSiegeWard = null;
            }

            GameObject prefab = ZNetScene.instance.GetPrefab("piece_shieldgenerator");
            if (prefab == null)
            {
                Jotunn.Logger.LogWarning("[ValheimDeathrun.MythicTwists] Prefab 'piece_shieldgenerator' not found in ZNetScene.");
                return;
            }

            GameObject wardObj = UnityEngine.Object.Instantiate(prefab, hearthPos, Quaternion.identity);
            if (wardObj == null)
            {
                return;
            }

            WearNTear wnt = wardObj.GetComponent<WearNTear>();
            if (wnt != null)
            {
                wnt.m_noSupportWear = true;
                wnt.m_noRoofWear = true;
            }

            ZNetView nview = wardObj.GetComponent<ZNetView>();
            ZDO zdo = null;
            if (nview != null && nview.IsValid())
            {
                zdo = nview.GetZDO();
                if (zdo != null && zdo.IsValid())
                {
                    zdo.Persistent = false;
                    zdo.Set(DeathrunZdoKeys.CoursePiece, true);
                    zdo.Set(DeathrunZdoKeys.SiegeWard, true);
                    _activeSiegeWardZdoId = zdo.m_uid;
                }
            }

            ShieldGenerator shieldGen = wardObj.GetComponent<ShieldGenerator>();
            if (shieldGen != null)
            {
                if (shieldGen.m_nview == null)
                {
                    shieldGen.m_nview = nview;
                }

                shieldGen.m_maxFuel = 10;
                shieldGen.m_maxShieldRadius = 16f;
                shieldGen.m_radius = 16f;
                shieldGen.m_enableAttack = true;

                // ShieldGenerator initializes m_nview and registers "RPC_SetFuel" in Start(),
                // not Awake(); write initial fuel directly onto ZDO on the instantiation frame.
                if (zdo != null && zdo.IsValid())
                {
                    zdo.Set(ZDOVars.s_fuel, Mathf.Clamp(initialFuel, 0f, 10f));
                }

                AttachNailRefuelOverlay(shieldGen);
                _activeSiegeWard = shieldGen;
            }
        }

        public static bool TryHandleShieldWardBarricadeOpServer(int opCode, Func<int, bool> spendNailsCallback)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return false;
            }

            ShieldGenerator ward = ResolveActiveSiegeWardServer();
            if (ward == null)
            {
                return false;
            }

            if (ward.m_nview == null)
            {
                ward.m_nview = ward.GetComponent<ZNetView>();
            }

            if (ward.m_nview == null || !ward.m_nview.IsValid())
            {
                return false;
            }

            ZDO wardZdo = ward.m_nview.GetZDO();
            if (wardZdo != null && !wardZdo.IsOwner())
            {
                wardZdo.SetOwner(ZDOMan.GetSessionID());
            }

            DeathrunBalanceData cfg = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();

            if (opCode == DeathrunRpcBus.BarricadeOpShieldRefuel)
            {
                float currentFuel = ward.GetFuel();
                float maxFuel = ward.m_maxFuel > 0 ? ward.m_maxFuel : 10f;
                if (currentFuel >= maxFuel - 0.05f)
                {
                    return false;
                }

                int nailCost = Mathf.Max(1, cfg.SiegeShieldRefuelNailCost);
                if (spendNailsCallback == null || !spendNailsCallback(nailCost))
                {
                    return false;
                }

                float nextFuel = Mathf.Min(maxFuel, currentFuel + Mathf.Clamp(cfg.SiegeShieldRefuelAmount, 0.5f, 10f));
                ward.RPC_SetFuel(0L, nextFuel);
                SpawnTransientEffect("sfx_build_hammer_stone", ward.transform.position, 3.0f);
                return true;
            }

            if (opCode == DeathrunRpcBus.BarricadeOpShieldOvercharge)
            {
                float currentFuel = ward.GetFuel();
                if (currentFuel < 4f)
                {
                    return false;
                }

                float nextFuel = Mathf.Max(0f, currentFuel - 3f);
                ward.RPC_SetFuel(0L, nextFuel);
                ward.RPC_Attack(0L);
                return true;
            }

            return false;
        }

        public static void TrySpawnWave4ForsakenHeraldServer(Vector3 spawnPos, string prefabName)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZNetScene.instance == null || _wave4HeraldSpawned)
            {
                return;
            }

            if (EnvMan.instance != null)
            {
                EnvMan.instance.SetForceEnvironment("Eikthyr");
                _hasForcedHeraldEnv = true;
            }

            string normalized = string.Equals(
                prefabName != null ? prefabName.Trim() : string.Empty,
                "Abomination",
                StringComparison.OrdinalIgnoreCase)
                ? "Abomination"
                : "Eikthyr";

            GameObject prefab = ZNetScene.instance.GetPrefab(normalized)
                                ?? ZNetScene.instance.GetPrefab("Eikthyr")
                                ?? ZNetScene.instance.GetPrefab("Abomination");
            if (prefab == null)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.MythicTwists] Forsaken Herald prefab '{normalized}' not found.");
                return;
            }

            GameObject heraldObj = UnityEngine.Object.Instantiate(prefab, spawnPos, Quaternion.identity);
            if (heraldObj == null)
            {
                return;
            }

            ZNetView nview = heraldObj.GetComponent<ZNetView>();
            ZDO zdo = null;
            if (nview != null && nview.IsValid())
            {
                zdo = nview.GetZDO();
                if (zdo != null && zdo.IsValid())
                {
                    zdo.Persistent = false;
                    zdo.Set(DeathrunZdoKeys.CoursePiece, true);
                    zdo.Set(DeathrunZdoKeys.SiegeMob, true);
                    _wave4HeraldZdoId = zdo.m_uid;
                }
            }

            Character ch = heraldObj.GetComponent<Character>();
            if (ch != null)
            {
                ch.SetMaxHealth(Wave4HeraldMaxHp);
                ch.SetHealth(Wave4HeraldMaxHp);
            }

            if (zdo != null && zdo.IsValid())
            {
                zdo.Set(ZDOVars.s_health, Wave4HeraldMaxHp);
            }

            MonsterAI ai = heraldObj.GetComponent<MonsterAI>();
            if (ai != null)
            {
                ai.SetHuntPlayer(true);
                ai.m_attackPlayerObjects = true;
                ai.m_alertRange = 90f;
                ai.m_viewRange = 90f;
                ai.SetAlerted(true);
            }

            _wave4HeraldSpawned = true;
        }

        // -----------------------------------------------------------------
        // 3. Swooping Valkyrie Extraction & Hugin/Munin Shoutcasters
        // -----------------------------------------------------------------

        public static void SpawnClientMythicVisuals(CourseSidecarData sidecar, Vector3 origin, DeathrunGameMode mode)
        {
            if (GUIManager.IsHeadless() || sidecar == null)
            {
                return;
            }

            ClearRavenPuppets();

            Vector3 runnerSpawn = origin + new Vector3(sidecar.RunnerSpawn.X, sidecar.RunnerSpawn.Y, sidecar.RunnerSpawn.Z);
            Vector3 lokiSpawn = origin + new Vector3(sidecar.LokiSpawn.X, sidecar.LokiSpawn.Y, sidecar.LokiSpawn.Z);

            Vector3 huginPos = runnerSpawn + new Vector3(2.5f, 0.2f, 2.0f);
            Vector3 huginLook = runnerSpawn - huginPos;
            huginLook.y = 0f;
            Quaternion huginRot = huginLook.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(huginLook.normalized, Vector3.up)
                : Quaternion.identity;

            _huginPuppet = SpawnStrippedMythicVisual("Hugin", huginPos, huginRot);

            Vector3 muninPos = lokiSpawn + new Vector3(2.0f, 0.2f, 1.5f);
            Vector3 muninLook = lokiSpawn - muninPos;
            muninLook.y = 0f;
            Quaternion muninRot = muninLook.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(muninLook.normalized, Vector3.up)
                : Quaternion.identity;

            _muninPuppet = SpawnStrippedMythicVisual("Munin", muninPos, muninRot);
        }

        public static void TriggerRavenCalloutClient(bool useMunin, string text)
        {
            if (GUIManager.IsHeadless() || string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            GameObject puppet = useMunin
                ? (_muninPuppet != null ? _muninPuppet : _huginPuppet)
                : (_huginPuppet != null ? _huginPuppet : _muninPuppet);
            if (puppet == null)
            {
                return;
            }

            Chat.instance?.SetNpcText(
                puppet,
                new Vector3(0f, 1.35f, 0f),
                55f,
                4.5f,
                useMunin ? "Munin" : "Hugin",
                text,
                false);
        }

        public static void UpdateValkyrieExtractionClient(float dt, bool isExtractionActive, Vector3 extractionWorldPos)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (!isExtractionActive)
            {
                if (_valkyriePuppet != null)
                {
                    UnityEngine.Object.Destroy(_valkyriePuppet);
                    _valkyriePuppet = null;
                }

                ClearExtractionBeamVisual();
                _valkyrieElapsedSec = 0f;
                _valkyrieLightningTimerSec = 0f;
                _localAscensionTriggeredThisExtraction = false;
                return;
            }

            Vector3 startPos = extractionWorldPos + new Vector3(-45f, 38f, -45f);
            if (_valkyriePuppet == null)
            {
                _valkyriePuppet = SpawnStrippedMythicVisual("Valkyrie", startPos, Quaternion.identity);
                _valkyrieElapsedSec = 0f;
                _valkyrieLightningTimerSec = 0.25f;
                _localAscensionTriggeredThisExtraction = false;
            }

            float step = Mathf.Max(0f, dt);
            _valkyrieElapsedSec += step;

            if (_valkyriePuppet != null)
            {
                Vector3 hoverCenter = extractionWorldPos + new Vector3(0f, ValkyrieHoverHeightMeters, 0f);
                if (_valkyrieElapsedSec < ValkyrieDescentDurationSec)
                {
                    float t = Mathf.Clamp01(_valkyrieElapsedSec / ValkyrieDescentDurationSec);
                    Vector3 p0 = startPos;
                    Vector3 p1 = extractionWorldPos + new Vector3(-22f, 24f, -12f);
                    Vector3 p2 = extractionWorldPos + new Vector3(-6f, 11f, 6f);
                    Vector3 p3 = hoverCenter;

                    Vector3 pos = EvaluateCubicBezier(p0, p1, p2, p3, t);
                    Vector3 tangent = EvaluateCubicBezierTangent(p0, p1, p2, p3, t);
                    tangent.y = 0f;

                    _valkyriePuppet.transform.position = pos;
                    if (tangent.sqrMagnitude > 0.001f)
                    {
                        _valkyriePuppet.transform.rotation = Quaternion.LookRotation(tangent.normalized, Vector3.up);
                    }
                }
                else
                {
                    float hoverTime = _valkyrieElapsedSec - ValkyrieDescentDurationSec;
                    float angle = hoverTime * 0.85f;
                    const float orbitRadius = 2.75f;
                    float bobY = Mathf.Sin(hoverTime * 2.4f) * 0.45f;

                    Vector3 pos = hoverCenter + new Vector3(
                        Mathf.Cos(angle) * orbitRadius,
                        bobY,
                        Mathf.Sin(angle) * orbitRadius);

                    Vector3 forward = new Vector3(-Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                    _valkyriePuppet.transform.position = pos;
                    if (forward.sqrMagnitude > 0.001f)
                    {
                        _valkyriePuppet.transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
                    }
                }
            }

            UpdateExtractionPillarBeamClient(extractionWorldPos, step);

            if (!_localAscensionTriggeredThisExtraction)
            {
                Player local = Player.m_localPlayer;
                if (local != null && !local.IsDead())
                {
                    Vector3 delta = local.transform.position - extractionWorldPos;
                    delta.y = 0f;
                    if (delta.sqrMagnitude <= (ExtractionAscensionRadiusMeters * ExtractionAscensionRadiusMeters))
                    {
                        _localAscensionTriggeredThisExtraction = true;
                        TriggerLocalExtractionAscensionGesture();
                    }
                }
            }

            _valkyrieLightningTimerSec -= step;
            if (_valkyrieLightningTimerSec <= 0f)
            {
                _valkyrieLightningTimerSec = ValkyrieLightningIntervalSec;
                SpawnZeroZdoLightningVfx(extractionWorldPos);
            }
        }

        /// <summary>
        /// Fires Valheim 1.0's Forsaken ascension gesture (<c>"gpower"</c>) and a zero-ZDO
        /// <c>"vfx_portal_teleport"</c> flash on the local extracting Viking.
        /// </summary>
        public static void TriggerLocalExtractionAscensionGesture()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            Player local = Player.m_localPlayer;
            if (local == null || local.IsDead())
            {
                return;
            }

            float now = Time.unscaledTime;
            if ((now - _lastAscensionGestureTime) < ExtractionAscensionDebounceSec)
            {
                return;
            }

            _lastAscensionGestureTime = now;
            local.m_zanim?.SetTrigger("gpower");
            SpawnZeroZdoVfxPrefab("vfx_portal_teleport", local.transform.position + (Vector3.up * 0.5f), 3.5f);
        }

        // -----------------------------------------------------------------
        // 4. Mistlands Demister Leader-Draft Gauntlet
        // -----------------------------------------------------------------

        public static void ApplyMistlandsDemisterClient(bool enabled, bool isLocalLeader, bool isGauntletRunning)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            Player local = Player.m_localPlayer;
            SEMan seMan = local != null ? local.GetSEMan() : null;

            if (enabled && isGauntletRunning)
            {
                if (!_mistlandsEnvActive)
                {
                    EnvMan.instance?.SetForceEnvironment("Misty");
                    _mistlandsEnvActive = true;
                }

                if (seMan != null)
                {
                    if (isLocalLeader)
                    {
                        seMan.AddStatusEffect(DemisterStatusHash, resetTime: true);
                        _localHasDemisterBuff = true;
                    }
                    else if (_localHasDemisterBuff || seMan.HaveStatusEffect(DemisterStatusHash))
                    {
                        seMan.RemoveStatusEffect(DemisterStatusHash, quiet: true);
                        _localHasDemisterBuff = false;
                    }
                }

                return;
            }

            if (_mistlandsEnvActive)
            {
                EnvMan.instance?.SetForceEnvironment(string.Empty);
                _mistlandsEnvActive = false;
            }

            if (seMan != null && (_localHasDemisterBuff || seMan.HaveStatusEffect(DemisterStatusHash)))
            {
                seMan.RemoveStatusEffect(DemisterStatusHash, quiet: true);
            }

            _localHasDemisterBuff = false;
        }

        // -----------------------------------------------------------------
        // 5. Lifecycle Cleanup
        // -----------------------------------------------------------------

        public static void CleanupAllVisuals()
        {
            ClearClientVisuals();
        }

        public static void ClearClientVisuals()
        {
            ClearRavenPuppets();

            if (_valkyriePuppet != null)
            {
                UnityEngine.Object.Destroy(_valkyriePuppet);
                _valkyriePuppet = null;
            }

            ClearExtractionBeamVisual();

            _valkyrieElapsedSec = 0f;
            _valkyrieLightningTimerSec = 0f;
            _localAscensionTriggeredThisExtraction = false;

            ApplyMistlandsDemisterClient(false, false, false);
        }

        public static void ResetAll()
        {
            DespawnAsksvinMountsSafeServer(null);

            if (!_activeSiegeWardZdoId.IsNone())
            {
                DestroyServerZdoSafe(_activeSiegeWardZdoId);
                _activeSiegeWardZdoId = ZDOID.None;
            }

            _activeSiegeWard = null;

            if (!_wave4HeraldZdoId.IsNone())
            {
                DestroyServerZdoSafe(_wave4HeraldZdoId);
                _wave4HeraldZdoId = ZDOID.None;
            }

            _wave4HeraldSpawned = false;

            if (_hasForcedHeraldEnv)
            {
                EnvMan.instance?.SetForceEnvironment(string.Empty);
                _hasForcedHeraldEnv = false;
            }

            ClearClientVisuals();
        }

        // -----------------------------------------------------------------
        // Private Helpers & Remote Client ShieldGenerator Overlay Hook
        // -----------------------------------------------------------------

        internal static void AttachNailRefuelOverlay(ShieldGenerator gen)
        {
            if (gen == null)
            {
                return;
            }

            ShieldGeneratorNailRefuel refuel = gen.GetComponent<ShieldGeneratorNailRefuel>();
            if (refuel == null)
            {
                refuel = gen.gameObject.AddComponent<ShieldGeneratorNailRefuel>();
            }

            refuel.Bind(gen);

            if (gen.m_addFuelSwitch != null)
            {
                gen.m_addFuelSwitch.m_onHover = refuel.GetHoverText;
                gen.m_addFuelSwitch.m_onUse = (sw, user, item) =>
                {
                    bool alt = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                    return refuel.Interact(user, false, alt);
                };
            }
        }

        private static ShieldGenerator ResolveActiveSiegeWardServer()
        {
            if (_activeSiegeWard != null)
            {
                return _activeSiegeWard;
            }

            if (_activeSiegeWardZdoId.IsNone() || ZDOMan.instance == null || ZNetScene.instance == null)
            {
                return null;
            }

            ZDO zdo = ZDOMan.instance.GetZDO(_activeSiegeWardZdoId);
            if (zdo == null || !zdo.IsValid())
            {
                return null;
            }

            ZNetView view = ZNetScene.instance.FindInstance(zdo);
            if (view != null)
            {
                _activeSiegeWard = view.GetComponent<ShieldGenerator>();
            }

            return _activeSiegeWard;
        }

        private static Transform EnsureStagingHolder()
        {
            if (_stagingHolder == null)
            {
                _stagingHolder = new GameObject("ValheimDeathrun_MythicInactiveStaging");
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

        /// <summary>
        /// Instantiates a zero-ZDO visual clone of Hugin, Munin, or Valkyrie under an inactive
        /// staging holder with ZNetView.m_forceDisableInit = true, immediately DestroyImmediate-ing
        /// Valkyrie, Raven, ZSyncAnimation, ZSyncTransform, ZNetView, Rigidbody, and Collider and
        /// disabling Animator.fireEvents on every child Animator BEFORE SetActive(true) so
        /// Valkyrie.m_instance / Raven.m_instance are NEVER clobbered and no AnimationEvent errors fire.
        /// </summary>
        private static GameObject SpawnStrippedMythicVisual(string prefabName, Vector3 worldPos, Quaternion rot)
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

            Transform staging = EnsureStagingHolder();
            GameObject clone = null;

            bool prevForceDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = UnityEngine.Object.Instantiate(prefab, worldPos, rot, staging);
                if (clone != null)
                {
                    StripSingletonAndNetworkComponents(clone);
                    Character.s_characters?.RemoveAll(c => c == null);
                    DisableAllAnimatorEvents(clone);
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

        private static void DisableAllAnimatorEvents(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            Animator[] animators = root.GetComponentsInChildren<Animator>(true);
            for (int i = 0; i < animators.Length; i++)
            {
                Animator anim = animators[i];
                if (anim != null)
                {
                    anim.fireEvents = false;
                    anim.applyRootMotion = false;
                    anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                }
            }
        }

        private static void UpdateExtractionPillarBeamClient(Vector3 extractionWorldPos, float dt)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (_extractionBeamRoot == null)
            {
                BuildExtractionPillarBeamVisual(extractionWorldPos);
            }

            if (_extractionBeamRoot == null)
            {
                return;
            }

            _extractionBeamRoot.transform.position = extractionWorldPos;

            Vector3 beamTop;
            if (_valkyriePuppet != null)
            {
                Vector3 valkPos = _valkyriePuppet.transform.position;
                Vector3 horizDelta = new Vector3(valkPos.x - extractionWorldPos.x, 0f, valkPos.z - extractionWorldPos.z);
                float horizDist = horizDelta.magnitude;
                float linkBlend = Mathf.Clamp01(1f - ((horizDist - 6f) / 14f));
                float targetY = Mathf.Max(extractionWorldPos.y + 8f, valkPos.y);
                beamTop = new Vector3(
                    Mathf.Lerp(extractionWorldPos.x, valkPos.x, linkBlend),
                    targetY,
                    Mathf.Lerp(extractionWorldPos.z, valkPos.z, linkBlend));
            }
            else
            {
                beamTop = extractionWorldPos + (Vector3.up * 24f);
            }

            Vector3 axis = beamTop - extractionWorldPos;
            float beamHeight = Mathf.Clamp(axis.magnitude, 6f, 48f);
            Vector3 axisDir = axis.sqrMagnitude > 0.001f ? axis.normalized : Vector3.up;
            Vector3 clampedTop = extractionWorldPos + (axisDir * beamHeight);

            float outerDiam = 1.6f + (Mathf.Sin(_valkyrieElapsedSec * 3.6f) * 0.18f);
            float coreDiam = 0.45f + (Mathf.Sin(_valkyrieElapsedSec * 6.2f) * 0.03f);
            float outerAlpha = 0.24f + (Mathf.Sin(_valkyrieElapsedSec * 4.4f) * 0.06f);
            float coreAlpha = 0.62f + (Mathf.Sin(_valkyrieElapsedSec * 7.2f) * 0.10f);

            if (_extractionOuterBeamLine != null)
            {
                _extractionOuterBeamLine.SetPosition(0, extractionWorldPos);
                _extractionOuterBeamLine.SetPosition(1, clampedTop);
                _extractionOuterBeamLine.startWidth = outerDiam;
                _extractionOuterBeamLine.endWidth = outerDiam * 0.72f;
                _extractionOuterBeamLine.startColor = new Color(0.32f, 0.90f, 1.0f, outerAlpha);
                _extractionOuterBeamLine.endColor = new Color(0.45f, 0.95f, 1.0f, outerAlpha * 0.35f);
            }

            if (_extractionInnerBeamLine != null)
            {
                _extractionInnerBeamLine.SetPosition(0, extractionWorldPos);
                _extractionInnerBeamLine.SetPosition(1, clampedTop);
                _extractionInnerBeamLine.startWidth = coreDiam;
                _extractionInnerBeamLine.endWidth = coreDiam * 0.65f;
                _extractionInnerBeamLine.startColor = new Color(1.0f, 0.95f, 0.72f, coreAlpha);
                _extractionInnerBeamLine.endColor = new Color(1.0f, 0.90f, 0.48f, coreAlpha * 0.45f);
            }

            if (_extractionRuneRing != null)
            {
                _extractionRuneRing.position = extractionWorldPos + (Vector3.up * 0.12f);
                _extractionRuneRing.Rotate(0f, 52f * dt, 0f, Space.World);
            }

            if (_extractionMotes != null)
            {
                _extractionMotes.transform.position = extractionWorldPos + (Vector3.up * 0.25f);
            }

            if (_extractionLight != null)
            {
                _extractionLight.transform.position = extractionWorldPos + (Vector3.up * 2.0f);
                _extractionLight.intensity = 2.4f + (Mathf.Sin(_valkyrieElapsedSec * 5.0f) * 0.45f);
            }
        }

        private static void BuildExtractionPillarBeamVisual(Vector3 extractionWorldPos)
        {
            ClearExtractionBeamVisual();
            if (GUIManager.IsHeadless())
            {
                return;
            }

            _extractionBeamRoot = new GameObject("ValheimDeathrun_ValkyrieExtractionBeam");
            _extractionBeamRoot.hideFlags = HideFlags.HideAndDontSave;
            _extractionBeamRoot.transform.position = extractionWorldPos;

            Material outerMat = CreateTranslucentBeamMaterial(Color.white);
            Material coreMat = CreateTranslucentBeamMaterial(Color.white);
            Material ringMat = CreateTranslucentBeamMaterial(new Color(1.0f, 0.88f, 0.42f, 0.85f));
            Material moteMat = CreateTranslucentBeamMaterial(new Color(1.0f, 0.92f, 0.55f, 0.95f));

            // 0. Real zero-ZDO stripped Valheim beacon base + mythic Forsaken activation VFX
            TrySpawnStrippedExtractionProp(
                new[] { "guard_stone", "piece_groundtorch_blue" },
                _extractionBeamRoot.transform,
                Vector3.zero,
                Vector3.one * 0.95f);
            TrySpawnStrippedExtractionProp(
                new[] { "fx_GP_Activation", "vfx_LevelUp" },
                _extractionBeamRoot.transform,
                new Vector3(0f, 0.2f, 0f),
                Vector3.one * 1.15f);

            // 1. Outer translucent golden-cyan vertical LineRenderer energy beam (pulses 1.6m +/- 0.18m)
            var outerObj = new GameObject("OuterPillarBeam");
            outerObj.hideFlags = HideFlags.HideAndDontSave;
            outerObj.transform.SetParent(_extractionBeamRoot.transform, false);
            LineRenderer outerLine = outerObj.AddComponent<LineRenderer>();
            outerLine.useWorldSpace = true;
            outerLine.positionCount = 2;
            outerLine.SetPosition(0, extractionWorldPos);
            outerLine.SetPosition(1, extractionWorldPos + (Vector3.up * 24f));
            outerLine.startWidth = 1.6f;
            outerLine.endWidth = 1.15f;
            outerLine.startColor = new Color(0.32f, 0.90f, 1.0f, 0.24f);
            outerLine.endColor = new Color(0.45f, 0.95f, 1.0f, 0.08f);
            outerLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            outerLine.receiveShadows = false;
            if (outerMat != null)
            {
                outerLine.sharedMaterial = outerMat;
            }

            _extractionOuterBeamLine = outerLine;

            // 2. Inner bright white-gold vertical LineRenderer energy core (0.45m)
            var coreObj = new GameObject("InnerGoldCore");
            coreObj.hideFlags = HideFlags.HideAndDontSave;
            coreObj.transform.SetParent(_extractionBeamRoot.transform, false);
            LineRenderer innerLine = coreObj.AddComponent<LineRenderer>();
            innerLine.useWorldSpace = true;
            innerLine.positionCount = 2;
            innerLine.SetPosition(0, extractionWorldPos);
            innerLine.SetPosition(1, extractionWorldPos + (Vector3.up * 24f));
            innerLine.startWidth = 0.45f;
            innerLine.endWidth = 0.29f;
            innerLine.startColor = new Color(1.0f, 0.95f, 0.72f, 0.62f);
            innerLine.endColor = new Color(1.0f, 0.90f, 0.48f, 0.28f);
            innerLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            innerLine.receiveShadows = false;
            if (coreMat != null)
            {
                innerLine.sharedMaterial = coreMat;
            }

            _extractionInnerBeamLine = innerLine;

            // 3. Rising gold-mote ParticleSystem
            var motesObj = new GameObject("RisingGoldMotes");
            motesObj.hideFlags = HideFlags.HideAndDontSave;
            motesObj.transform.SetParent(_extractionBeamRoot.transform, false);
            motesObj.transform.localPosition = new Vector3(0f, 0.25f, 0f);
            motesObj.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);

            ParticleSystem ps = motesObj.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = ps.main;
            main.loop = true;
            main.startLifetime = 2.6f;
            main.startSpeed = 4.2f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.20f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.88f, 0.42f, 0.95f),
                new Color(0.45f, 0.95f, 1.0f, 0.85f));
            main.maxParticles = 120;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(28f);

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 3.5f;
            shape.radius = 1.35f;

            ParticleSystemRenderer psr = motesObj.GetComponent<ParticleSystemRenderer>();
            if (psr != null && moteMat != null)
            {
                psr.sharedMaterial = moteMat;
                psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }

            _extractionMotes = ps;

            // 4. Rotating ground rune ring (outer circle + inner inscribed rune diamond)
            var runeRingObj = new GameObject("GroundRuneRing");
            runeRingObj.hideFlags = HideFlags.HideAndDontSave;
            runeRingObj.transform.SetParent(_extractionBeamRoot.transform, false);
            runeRingObj.transform.localPosition = new Vector3(0f, 0.12f, 0f);

            LineRenderer outerRing = runeRingObj.AddComponent<LineRenderer>();
            ConfigureRuneRingLine(outerRing, 32, 2.55f, 0.12f, ringMat,
                new Color(0.38f, 0.92f, 1.0f, 0.85f), new Color(1.0f, 0.88f, 0.42f, 0.85f));

            var innerDiamondObj = new GameObject("GroundRuneDiamond");
            innerDiamondObj.hideFlags = HideFlags.HideAndDontSave;
            innerDiamondObj.transform.SetParent(runeRingObj.transform, false);
            LineRenderer innerDiamond = innerDiamondObj.AddComponent<LineRenderer>();
            ConfigureRuneRingLine(innerDiamond, 8, 1.65f, 0.08f, ringMat,
                new Color(1.0f, 0.92f, 0.55f, 0.90f), new Color(0.42f, 0.95f, 1.0f, 0.90f));

            _extractionRuneRing = runeRingObj.transform;

            // 5. Golden-cyan point light
            var lightObj = new GameObject("ExtractionBeamLight");
            lightObj.hideFlags = HideFlags.HideAndDontSave;
            lightObj.transform.SetParent(_extractionBeamRoot.transform, false);
            lightObj.transform.localPosition = new Vector3(0f, 2.0f, 0f);
            Light lightComp = lightObj.AddComponent<Light>();
            lightComp.type = LightType.Point;
            lightComp.color = new Color(0.75f, 0.94f, 1.0f);
            lightComp.range = 12f;
            lightComp.intensity = 2.4f;
            _extractionLight = lightComp;
        }

        private static void ConfigureRuneRingLine(
            LineRenderer lr,
            int segments,
            float radius,
            float width,
            Material mat,
            Color startColor,
            Color endColor)
        {
            lr.useWorldSpace = false;
            lr.loop = true;
            lr.positionCount = segments;
            lr.startWidth = width;
            lr.endWidth = width;
            lr.startColor = startColor;
            lr.endColor = endColor;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            if (mat != null)
            {
                lr.sharedMaterial = mat;
            }

            float stepRad = (Mathf.PI * 2f) / segments;
            for (int i = 0; i < segments; i++)
            {
                float a = i * stepRad;
                lr.SetPosition(i, new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
            }
        }

        private static Material CreateTranslucentBeamMaterial(Color color)
        {
            Shader shader = Shader.Find("Sprites/Default")
                            ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                            ?? Shader.Find("Unlit/Transparent")
                            ?? Shader.Find("Standard");
            if (shader == null)
            {
                return null;
            }

            var mat = new Material(shader);
            mat.hideFlags = HideFlags.HideAndDontSave;
            mat.color = color;
            ExtractionBeamMaterials.Add(mat);
            return mat;
        }

        private static void ClearExtractionBeamVisual()
        {
            if (_extractionBeamRoot != null)
            {
                UnityEngine.Object.Destroy(_extractionBeamRoot);
                _extractionBeamRoot = null;
            }

            _extractionOuterBeamLine = null;
            _extractionInnerBeamLine = null;
            _extractionRuneRing = null;
            _extractionMotes = null;
            _extractionLight = null;

            for (int i = 0; i < ExtractionBeamMaterials.Count; i++)
            {
                if (ExtractionBeamMaterials[i] != null)
                {
                    UnityEngine.Object.Destroy(ExtractionBeamMaterials[i]);
                }
            }

            ExtractionBeamMaterials.Clear();
        }

        private static GameObject TrySpawnStrippedExtractionProp(
            string[] candidateNames,
            Transform parent,
            Vector3 localPos,
            Vector3 localScale)
        {
            if (GUIManager.IsHeadless() || candidateNames == null || ZNetScene.instance == null)
            {
                return null;
            }

            GameObject prefab = null;
            for (int i = 0; i < candidateNames.Length; i++)
            {
                if (!string.IsNullOrEmpty(candidateNames[i]))
                {
                    prefab = ZNetScene.instance.GetPrefab(candidateNames[i]);
                    if (prefab != null)
                    {
                        break;
                    }
                }
            }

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
                clone = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity, staging);
                if (clone != null)
                {
                    StripDecorativeBeamComponents(clone);
                    DisableAllAnimatorEvents(clone);
                    clone.transform.SetParent(parent, false);
                    clone.transform.localPosition = localPos;
                    clone.transform.localRotation = Quaternion.identity;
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

        private static void StripDecorativeBeamComponents(GameObject root)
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

        private static void StripSingletonAndNetworkComponents(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            BaseAI[] ais = root.GetComponentsInChildren<BaseAI>(true);
            for (int i = 0; i < ais.Length; i++)
            {
                if (ais[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(ais[i]);
                }
            }

            Character[] characters = root.GetComponentsInChildren<Character>(true);
            for (int i = 0; i < characters.Length; i++)
            {
                if (characters[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(characters[i]);
                }
            }

            Valkyrie[] valkyries = root.GetComponentsInChildren<Valkyrie>(true);
            for (int i = 0; i < valkyries.Length; i++)
            {
                if (valkyries[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(valkyries[i]);
                }
            }

            Raven[] ravens = root.GetComponentsInChildren<Raven>(true);
            for (int i = 0; i < ravens.Length; i++)
            {
                if (ravens[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(ravens[i]);
                }
            }

            ZSyncAnimation[] animSyncs = root.GetComponentsInChildren<ZSyncAnimation>(true);
            for (int i = 0; i < animSyncs.Length; i++)
            {
                if (animSyncs[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(animSyncs[i]);
                }
            }

            ZSyncTransform[] transformSyncs = root.GetComponentsInChildren<ZSyncTransform>(true);
            for (int i = 0; i < transformSyncs.Length; i++)
            {
                if (transformSyncs[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(transformSyncs[i]);
                }
            }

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

            ZNetView[] nviews = root.GetComponentsInChildren<ZNetView>(true);
            for (int i = 0; i < nviews.Length; i++)
            {
                if (nviews[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(nviews[i]);
                }
            }

            Rigidbody[] bodies = root.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < bodies.Length; i++)
            {
                if (bodies[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(bodies[i]);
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

        private static void SpawnZeroZdoLightningVfx(Vector3 worldPos)
        {
            SpawnZeroZdoVfxPrefab("fx_Lightning", worldPos, 4.0f);
        }

        private static void SpawnZeroZdoVfxPrefab(string prefabName, Vector3 worldPos, float lifetimeSec)
        {
            if (GUIManager.IsHeadless() || string.IsNullOrEmpty(prefabName) || ZNetScene.instance == null)
            {
                return;
            }

            GameObject prefab = ZNetScene.instance.GetPrefab(prefabName);
            if (prefab == null)
            {
                return;
            }

            Transform staging = EnsureStagingHolder();
            GameObject fx = null;

            bool prevForceDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                fx = UnityEngine.Object.Instantiate(prefab, worldPos, Quaternion.identity, staging);
                if (fx != null)
                {
                    RandomMaterialValues[] randMatVals = fx.GetComponentsInChildren<RandomMaterialValues>(true);
                    for (int i = 0; i < randMatVals.Length; i++)
                    {
                        if (randMatVals[i] != null)
                        {
                            UnityEngine.Object.DestroyImmediate(randMatVals[i]);
                        }
                    }

                    EffectArea[] effectAreas = fx.GetComponentsInChildren<EffectArea>(true);
                    for (int i = 0; i < effectAreas.Length; i++)
                    {
                        if (effectAreas[i] != null)
                        {
                            UnityEngine.Object.DestroyImmediate(effectAreas[i]);
                        }
                    }

                    ZSyncTransform[] syncs = fx.GetComponentsInChildren<ZSyncTransform>(true);
                    for (int i = 0; i < syncs.Length; i++)
                    {
                        if (syncs[i] != null)
                        {
                            UnityEngine.Object.DestroyImmediate(syncs[i]);
                        }
                    }

                    ZNetView[] nviews = fx.GetComponentsInChildren<ZNetView>(true);
                    for (int i = 0; i < nviews.Length; i++)
                    {
                        if (nviews[i] != null)
                        {
                            UnityEngine.Object.DestroyImmediate(nviews[i]);
                        }
                    }

                    DisableAllAnimatorEvents(fx);
                    fx.transform.SetParent(null, true);
                    fx.SetActive(true);
                }
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevForceDisable;
            }

            if (fx != null)
            {
                UnityEngine.Object.Destroy(fx, Mathf.Max(0.5f, lifetimeSec));
            }
        }

        private static void SpawnTransientEffect(string prefabName, Vector3 worldPos, float lifetimeSec)
        {
            if (string.IsNullOrEmpty(prefabName) || ZNetScene.instance == null)
            {
                return;
            }

            GameObject prefab = ZNetScene.instance.GetPrefab(prefabName);
            if (prefab == null)
            {
                return;
            }

            GameObject fx = UnityEngine.Object.Instantiate(prefab, worldPos, Quaternion.identity);
            if (fx != null)
            {
                ZNetView nview = fx.GetComponent<ZNetView>();
                if (nview != null && nview.IsValid())
                {
                    ZDO zdo = nview.GetZDO();
                    if (zdo != null && zdo.IsValid())
                    {
                        zdo.Persistent = false;
                    }
                }
                else
                {
                    UnityEngine.Object.Destroy(fx, Mathf.Max(0.5f, lifetimeSec));
                }
            }
        }

        private static void ClearRavenPuppets()
        {
            if (_huginPuppet != null)
            {
                Chat.instance?.ClearNpcText(_huginPuppet);
                UnityEngine.Object.Destroy(_huginPuppet);
                _huginPuppet = null;
            }

            if (_muninPuppet != null)
            {
                Chat.instance?.ClearNpcText(_muninPuppet);
                UnityEngine.Object.Destroy(_muninPuppet);
                _muninPuppet = null;
            }
        }

        private static void DestroyServerZdoSafe(ZDOID zdoId)
        {
            if (zdoId.IsNone() || ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            ValheimDeathrun.Arena.DeathrunCourseManager.DestroyNetworkedZdoSafe(zdoId);
        }

        private static Vector3 EvaluateCubicBezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float u = 1f - t;
            float tt = t * t;
            float uu = u * u;
            float uuu = uu * u;
            float ttt = tt * t;
            return (uuu * p0) + (3f * uu * t * p1) + (3f * u * tt * p2) + (ttt * p3);
        }

        private static Vector3 EvaluateCubicBezierTangent(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float u = 1f - t;
            return (3f * u * u * (p1 - p0)) +
                   (6f * u * t * (p2 - p1)) +
                   (3f * t * t * (p3 - p2));
        }

        [HarmonyPatch(typeof(ShieldGenerator), nameof(ShieldGenerator.Start), new Type[0])]
        private static class ShieldGeneratorStartPatch
        {
            [HarmonyPostfix]
            private static void Postfix(ShieldGenerator __instance)
            {
                if (__instance == null || __instance.m_nview == null || !__instance.m_nview.IsValid())
                {
                    return;
                }

                ZDO zdo = __instance.m_nview.GetZDO();
                if (zdo == null || !zdo.GetBool(DeathrunZdoKeys.SiegeWard, false))
                {
                    return;
                }

                __instance.m_maxFuel = 10;
                __instance.m_maxShieldRadius = 16f;
                __instance.m_radius = 16f;
                __instance.m_enableAttack = true;
                AttachNailRefuelOverlay(__instance);
            }
        }
    }
}
