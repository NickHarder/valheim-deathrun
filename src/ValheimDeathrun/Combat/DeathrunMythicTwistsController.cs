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

            DeathrunBalanceData cfg = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();
            float fuel = _generator != null ? _generator.GetFuel() : 0f;
            int maxFuel = _generator != null && _generator.m_maxFuel > 0 ? _generator.m_maxFuel : 10;

            string overchargeLine = fuel >= 4f
                ? "[<color=yellow><b>Shift+E</b></color>] Overcharge Shockwave (-3 Fuel)"
                : "<color=#AAAAAA>Overcharge Shockwave (Requires 4+ Fuel)</color>";

            return $"Meadhall Dome Ward ({fuel:0.#}/{maxFuel} Fuel)\n" +
                   $"[<color=yellow><b>E</b></color>] Refuel Dome Ward (-{cfg.SiegeShieldRefuelNailCost} Nails)\n" +
                   overchargeLine;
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
            float fuel = _generator != null ? _generator.GetFuel() : 0f;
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

        private static readonly int PlayerPrefabHash = "Player".GetStableHashCode();
        private static readonly int DemisterStatusHash = "Demister".GetStableHashCode();

        private static readonly List<ZDOID> ActiveRodeoMountZdos = new List<ZDOID>(16);

        private static ShieldGenerator _activeSiegeWard;
        private static ZDOID _activeSiegeWardZdoId = ZDOID.None;

        private static ZDOID _wave4HeraldZdoId = ZDOID.None;
        private static bool _wave4HeraldSpawned;
        private static bool _hasForcedHeraldEnv;

        private static GameObject _stagingHolder;
        private static GameObject _huginPuppet;
        private static GameObject _muninPuppet;
        private static GameObject _valkyriePuppet;
        private static float _valkyrieElapsedSec;
        private static float _valkyrieLightningTimerSec;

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
            if (nview != null && nview.IsValid())
            {
                ZDO zdo = nview.GetZDO();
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
                shieldGen.m_maxFuel = 10;
                shieldGen.m_maxShieldRadius = 16f;
                shieldGen.m_radius = 16f;
                shieldGen.m_enableAttack = true;
                shieldGen.SetFuel(Mathf.Clamp(initialFuel, 0f, 10f));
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

            if (ward.m_nview != null && ward.m_nview.IsValid())
            {
                ZDO zdo = ward.m_nview.GetZDO();
                if (zdo != null && !zdo.IsOwner())
                {
                    zdo.SetOwner(ZDOMan.GetSessionID());
                }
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

                _valkyrieElapsedSec = 0f;
                _valkyrieLightningTimerSec = 0f;
                return;
            }

            Vector3 startPos = extractionWorldPos + new Vector3(-45f, 38f, -45f);
            if (_valkyriePuppet == null)
            {
                _valkyriePuppet = SpawnStrippedMythicVisual("Valkyrie", startPos, Quaternion.identity);
                _valkyrieElapsedSec = 0f;
                _valkyrieLightningTimerSec = 0.25f;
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

            _valkyrieLightningTimerSec -= step;
            if (_valkyrieLightningTimerSec <= 0f)
            {
                _valkyrieLightningTimerSec = ValkyrieLightningIntervalSec;
                SpawnZeroZdoLightningVfx(extractionWorldPos);
            }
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

        public static void ClearClientVisuals()
        {
            ClearRavenPuppets();

            if (_valkyriePuppet != null)
            {
                UnityEngine.Object.Destroy(_valkyriePuppet);
                _valkyriePuppet = null;
            }

            _valkyrieElapsedSec = 0f;
            _valkyrieLightningTimerSec = 0f;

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

        private static void AttachNailRefuelOverlay(ShieldGenerator gen)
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
        /// Valkyrie, Raven, ZSyncAnimation, ZSyncTransform, ZNetView, Rigidbody, and Collider BEFORE
        /// SetActive(true) so Valkyrie.m_instance and Raven.m_instance are NEVER clobbered.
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

            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = UnityEngine.Object.Instantiate(prefab, worldPos, rot, staging);
                if (clone != null)
                {
                    StripSingletonAndNetworkComponents(clone);
                    clone.transform.SetParent(null, true);
                    clone.SetActive(true);
                }
            }
            finally
            {
                ZNetView.m_forceDisableInit = false;
            }

            return clone;
        }

        private static void StripSingletonAndNetworkComponents(GameObject root)
        {
            if (root == null)
            {
                return;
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
            if (GUIManager.IsHeadless() || ZNetScene.instance == null)
            {
                return;
            }

            GameObject prefab = ZNetScene.instance.GetPrefab("fx_Lightning");
            if (prefab == null)
            {
                return;
            }

            Transform staging = EnsureStagingHolder();
            GameObject fx = null;

            ZNetView.m_forceDisableInit = true;
            try
            {
                fx = UnityEngine.Object.Instantiate(prefab, worldPos, Quaternion.identity, staging);
                if (fx != null)
                {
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

                    fx.transform.SetParent(null, true);
                    fx.SetActive(true);
                }
            }
            finally
            {
                ZNetView.m_forceDisableInit = false;
            }

            if (fx != null)
            {
                UnityEngine.Object.Destroy(fx, 4.0f);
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
            if (zdoId.IsNone() || ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null)
            {
                return;
            }

            ZDO zdo = ZDOMan.instance.GetZDO(zdoId);
            if (zdo == null || !zdo.IsValid() || zdo.GetPrefab() == PlayerPrefabHash)
            {
                return;
            }

            if (!zdo.IsOwner())
            {
                zdo.SetOwner(ZDOMan.GetSessionID());
            }

            zdo.Set(DeathrunZdoKeys.CoursePiece, false);
            zdo.Set(DeathrunZdoKeys.RodeoMount, false);
            zdo.Set(DeathrunZdoKeys.SiegeWard, false);

            ZNetView foundView = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(zdo) : null;
            GameObject go = foundView != null ? foundView.gameObject : null;
            if (go != null)
            {
                ZNetScene.instance.Destroy(go);
            }
            else
            {
                ZDOMan.instance.DestroyZDO(zdo);
            }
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
