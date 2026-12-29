using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Arena
{
    /// <summary>
    /// Physical glowing rune lever along Loki's elevated catwalk.
    /// Implements Valheim 1.0 3-method Hoverable + Interactable.
    /// </summary>
    public sealed class LokiTrapLever : MonoBehaviour, Hoverable, Interactable
    {
        public int TrapId { get; set; }
        public string TrapKey { get; set; } = string.Empty;
        public string DisplayName { get; set; } = "Rune Lever";
        public TrapArchetype Archetype { get; set; }
        public bool IsTelegraphing { get; set; }
        public bool IsActive { get; set; }
        public float CooldownRemaining { get; set; }
        public bool IsSpent { get; set; }

        private Renderer _renderer;

        private void Awake()
        {
            _renderer = GetComponentInChildren<Renderer>();
            RefreshVisualColor();
        }

        public void ApplyState(bool isTelegraphing, bool isActive, float cooldownRemaining, bool isSpent)
        {
            IsTelegraphing = isTelegraphing;
            IsActive = isActive;
            CooldownRemaining = Mathf.Max(0f, cooldownRemaining);
            IsSpent = isSpent;
            RefreshVisualColor();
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

            return $"{DisplayName} [{Archetype}]\nStatus: {status}\n[<color=yellow><b>E</b></color>] or [<color=yellow><b>L</b></color>] Activate Trap";
        }

        public string GetHoverName() => string.IsNullOrEmpty(DisplayName) ? "Loki Rune Lever" : DisplayName;

        public float GetHoverOffset() => 0.6f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || user != Player.m_localPlayer)
            {
                return false;
            }

            TrapController.OnLocalLeverActivated?.Invoke(TrapId);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;

        private void RefreshVisualColor()
        {
            if (GUIManager.IsHeadless() || _renderer == null || _renderer.material == null)
            {
                return;
            }

            if (IsSpent)
            {
                _renderer.material.color = new Color(0.35f, 0.35f, 0.35f);
            }
            else if (IsTelegraphing)
            {
                _renderer.material.color = new Color(1.0f, 0.85f, 0.15f);
            }
            else if (IsActive)
            {
                _renderer.material.color = new Color(1.0f, 0.25f, 0.18f);
            }
            else if (CooldownRemaining > 0.05f)
            {
                _renderer.material.color = new Color(0.95f, 0.52f, 0.15f);
            }
            else
            {
                _renderer.material.color = new Color(0.22f, 0.95f, 0.45f);
            }
        }
    }

    /// <summary>
    /// Server-authoritative controller for all 6 authentic Valheim 1.0 Deathrun trap archetypes:
    /// DrawbridgeDrop, TrollSpringTrap, DvergrBallistaVolley, RollingCrushers (TreeLog &amp; SnowRoller),
    /// ThorObliteratorStrike (Incinerator + lightning Aoe), and AshlandsFlameJet (Cinder + fire Aoe).
    /// Never uses Queue&lt;T&gt; or ZNet.IsDedicated().
    /// </summary>
    public static class TrapController
    {
        public static Action<int> OnLocalLeverActivated;
        public static Action<int, string, bool, bool, float, bool> OnTrapStateBroadcast;

        private sealed class TrapRuntimeStation
        {
            public int TrapId;
            public TrapStationDef Def;
            public Vector3 LeverWorldPos;
            public Vector3 EffectWorldPos;
            public LokiTrapLever Lever;
            public GameObject TelegraphBeacon;
            public readonly List<GameObject> RigObjects = new List<GameObject>(4);
            public readonly List<GameObject> ActiveProjectiles = new List<GameObject>(4);
            public readonly List<ZDOID> SpawnedZdos = new List<ZDOID>(8);

            public bool IsTelegraphing;
            public bool IsActive;
            public bool IsSpent;
            public float TelegraphRemaining;
            public float ActiveRemaining;
            public float CooldownRemaining;
            public float SubTickTimer;
        }

        private static readonly List<TrapRuntimeStation> Stations = new List<TrapRuntimeStation>(16);
        private static readonly Dictionary<int, TrapRuntimeStation> StationById = new Dictionary<int, TrapRuntimeStation>();
        private static readonly Dictionary<string, int> TrapIdByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        private static bool _freeRunActive;

        public static bool IsFreeRunActive => _freeRunActive;
        public static int TrapCount => Stations.Count;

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
                    LeverWorldPos = origin + new Vector3(def.LeverOffset.X, def.LeverOffset.Y, def.LeverOffset.Z),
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

            float telegraph = station.Def.TelegraphSec;
            if (station.Def.Archetype == TrapArchetype.ThorObliteratorStrike && balance != null && balance.ThorTelegraphSec > 0f)
            {
                telegraph = balance.ThorTelegraphSec;
            }

            station.IsTelegraphing = true;
            station.IsActive = false;
            station.TelegraphRemaining = Mathf.Max(0.1f, telegraph);
            station.SubTickTimer = 0f;

            SpawnTelegraphVisual(station);
            SyncStationZdoState(station, active: true);
            NotifyStationState(station);
            return true;
        }

        public static void TickServer(float dt, DeathrunBalanceData balance)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || dt <= 0f)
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
                        NotifyStationState(station);
                    }
                }
            }
        }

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

            station.IsTelegraphing = isTelegraphing;
            station.IsActive = isActive;
            station.CooldownRemaining = Mathf.Max(0f, cooldownRemaining);
            station.IsSpent = isSpent;

            if (station.Lever != null)
            {
                station.Lever.ApplyState(isTelegraphing, isActive, cooldownRemaining, isSpent);
            }

            if (isTelegraphing && station.TelegraphBeacon == null)
            {
                SpawnTelegraphVisual(station);
            }
            else if (!isTelegraphing && station.TelegraphBeacon != null)
            {
                ClearTelegraphVisual(station);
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
            Camera cam = Utils.GetMainCamera();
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
            for (int i = 0; i < Stations.Count; i++)
            {
                TrapRuntimeStation st = Stations[i];
                ClearTelegraphVisual(st);

                if (st.Lever != null && st.Lever.gameObject != null)
                {
                    UnityEngine.Object.Destroy(st.Lever.gameObject);
                }

                for (int j = 0; j < st.RigObjects.Count; j++)
                {
                    if (st.RigObjects[j] != null)
                    {
                        UnityEngine.Object.Destroy(st.RigObjects[j]);
                    }
                }

                for (int j = 0; j < st.ActiveProjectiles.Count; j++)
                {
                    if (st.ActiveProjectiles[j] != null)
                    {
                        UnityEngine.Object.Destroy(st.ActiveProjectiles[j]);
                    }
                }

                if (ZNet.instance != null && ZNet.instance.IsServer() && ZDOMan.instance != null)
                {
                    long myUid = ZDOMan.GetSessionID();
                    for (int j = 0; j < st.SpawnedZdos.Count; j++)
                    {
                        ZDOID id = st.SpawnedZdos[j];
                        if (id.IsNone())
                        {
                            continue;
                        }

                        ZDO zdo = ZDOMan.instance.GetZDO(id);
                        if (zdo != null && zdo.IsValid())
                        {
                            if (!zdo.IsOwner())
                            {
                                zdo.SetOwner(myUid);
                            }

                            zdo.Set(DeathrunZdoKeys.CoursePiece, false);
                            ZDOMan.instance.DestroyZDO(zdo);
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

        private static LokiTrapLever SpawnLeverObject(TrapRuntimeStation station)
        {
            GameObject leverObj = GameObject.CreatePrimitive(PrimitiveType.Cube);
            leverObj.name = "Deathrun_LokiLever_" + station.TrapId;
            leverObj.transform.position = station.LeverWorldPos;
            leverObj.transform.localScale = new Vector3(0.45f, 1.15f, 0.45f);

            LokiTrapLever lever = leverObj.AddComponent<LokiTrapLever>();
            lever.TrapId = station.TrapId;
            lever.TrapKey = station.Def.TrapId ?? station.TrapId.ToString();
            lever.DisplayName = string.IsNullOrEmpty(station.Def.DisplayName)
                ? station.Def.Archetype.ToString()
                : station.Def.DisplayName;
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
                    GameObject bridge = SpawnTaggedTrapPrefab(
                        "piece_drawbridge",
                        "wood_floor",
                        station.EffectWorldPos,
                        Quaternion.identity,
                        station);
                    if (bridge != null)
                    {
                        Door door = bridge.GetComponentInChildren<Door>();
                        if (door != null)
                        {
                            door.m_canNotBeClosed = false;
                            door.SetState(0);
                        }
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

                Collider[] cols = obj.GetComponentsInChildren<Collider>(true);
                for (int c = 0; c < cols.Length; c++)
                {
                    if (cols[c] != null)
                    {
                        cols[c].enabled = !dropped;
                    }
                }

                obj.transform.rotation = dropped
                    ? Quaternion.Euler(78f, 0f, 0f)
                    : Quaternion.identity;
            }
        }

        private static void ExecuteTrollSpringTrap(TrapRuntimeStation station)
        {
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
                    trap.RequestStateChange(Trap.TrapState.Armed);
                    trap.TriggerTrap();
                }
            }

            ApplyTrapRadiusImpact(station.EffectWorldPos, station.Def.TriggerRadius, 45f, 14f, applyStagger: true, isFire: false, isLightning: false);
        }

        private static void ExecuteBallistaVolley(TrapRuntimeStation station, bool armed)
        {
            long serverId = ZNet.instance != null ? ZNet.GetUID() : 0L;

            for (int i = 0; i < station.RigObjects.Count; i++)
            {
                GameObject obj = station.RigObjects[i];
                if (obj == null)
                {
                    continue;
                }

                Turret turret = obj.GetComponent<Turret>();
                if (turret == null)
                {
                    continue;
                }

                turret.m_targetPlayers = armed;
                turret.m_targetEnemies = false;
                turret.m_targetTamed = false;

                if (armed)
                {
                    for (int ammo = 0; ammo < 6; ammo++)
                    {
                        turret.RPC_AddAmmo(serverId, "TurretBoltWood");
                    }
                }
            }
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

            if (ZNetScene.instance != null)
            {
                GameObject vfx = DeathrunCourseManager.SpawnVisualOnlyPrefab(
                    "fx_Lightning",
                    station.EffectWorldPos,
                    Quaternion.identity);
                if (vfx != null)
                {
                    UnityEngine.Object.Destroy(vfx, 2.5f);
                }
            }

            ApplyTrapRadiusImpact(station.EffectWorldPos, station.Def.TriggerRadius, 140f, 16f, applyStagger: true, isFire: false, isLightning: true);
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

            ApplyTrapRadiusImpact(station.EffectWorldPos, station.Def.TriggerRadius, 32f, 8f, applyStagger: false, isFire: true, isLightning: false);
        }

        private static void TickActiveTrapServer(TrapRuntimeStation station, float dt)
        {
            station.SubTickTimer += dt;

            if (station.Def.Archetype == TrapArchetype.RollingCrushers)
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

                        ApplyTrapRadiusImpact(proj.transform.position, 2.8f, 65f, 22f, applyStagger: true, isFire: false, isLightning: false);
                    }
                }
            }
            else if (station.Def.Archetype == TrapArchetype.AshlandsFlameJet)
            {
                if (station.SubTickTimer >= 0.55f)
                {
                    station.SubTickTimer = 0f;
                    ApplyTrapRadiusImpact(station.EffectWorldPos, station.Def.TriggerRadius, 22f, 6f, applyStagger: false, isFire: true, isLightning: false);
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
                    for (int i = 0; i < station.RigObjects.Count; i++)
                    {
                        Trap trap = station.RigObjects[i] != null ? station.RigObjects[i].GetComponent<Trap>() : null;
                        if (trap != null)
                        {
                            trap.UpdateState(Trap.TrapState.Unarmed);
                        }
                    }
                    break;
                }

                case TrapArchetype.RollingCrushers:
                case TrapArchetype.AshlandsFlameJet:
                {
                    for (int i = 0; i < station.ActiveProjectiles.Count; i++)
                    {
                        GameObject proj = station.ActiveProjectiles[i];
                        if (proj == null)
                        {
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
                    break;
                }
            }

            SyncStationZdoState(station, active: false);
        }

        // --------------------------------------------------------------------
        // Helpers
        // --------------------------------------------------------------------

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
            Vector3 center,
            float radius,
            float damage,
            float pushForce,
            bool applyStagger,
            bool isFire,
            bool isLightning)
        {
            List<Player> players = Player.GetAllPlayers();
            if (players == null)
            {
                return;
            }

            float radSq = radius * radius;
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
                pushDir.y = 0.25f;
                pushDir.Normalize();

                if (damage > 0f)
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
                    else
                    {
                        hit.m_damage.m_blunt = damage;
                    }

                    hit.m_point = p.transform.position;
                    hit.m_dir = pushDir;
                    hit.m_pushForce = pushForce;
                    p.Damage(hit);
                }

                if (pushForce > 0f)
                {
                    p.ApplyPushback(pushDir, pushForce);
                }

                if (applyStagger)
                {
                    p.Stagger(pushDir);
                }
            }
        }

        private static void SpawnTelegraphVisual(TrapRuntimeStation station)
        {
            ClearTelegraphVisual(station);
            if (GUIManager.IsHeadless())
            {
                return;
            }

            bool isThor = station.Def.Archetype == TrapArchetype.ThorObliteratorStrike;
            GameObject beacon = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beacon.name = "Deathrun_TrapTelegraph_" + station.TrapId;
            beacon.transform.position = station.EffectWorldPos + new Vector3(0f, isThor ? 6.0f : 1.5f, 0f);
            beacon.transform.localScale = isThor
                ? new Vector3(2.4f, 6.0f, 2.4f)
                : new Vector3(1.6f, 1.5f, 1.6f);

            Collider col = beacon.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = false;
            }

            Renderer rend = beacon.GetComponent<Renderer>();
            if (rend != null && rend.material != null)
            {
                rend.material.color = isThor
                    ? new Color(0.35f, 0.85f, 1.0f)
                    : new Color(1.0f, 0.72f, 0.12f);
            }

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
