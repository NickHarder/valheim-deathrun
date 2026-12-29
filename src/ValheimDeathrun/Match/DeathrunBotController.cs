using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Match
{
    /// <summary>
    /// Server-authoritative AI controller for all 3 ValheimDeathrun modes:
    /// - AI Loki TrapBot (tracks leading Runner, applies BotLokiReactionDelaySec, fires traps)
    /// - AI Runner Bots (navigate CourseSidecarData.Waypoints for solo Loki practice)
    /// - AI Siege Undead Horde Director (4-wave Draugr/Oozer/Fenring/Troll spawner tagged dr_course_piece)
    /// - AI Derby Bots (ice-skating MelonBomb bots for solo Knockback Derby practice)
    /// Never uses Queue&lt;T&gt;; zero-ZDO visual proxies wrap Instantiate in ZNetView.m_forceDisableInit.
    /// </summary>
    public static class DeathrunBotController
    {
        private const int MaxLiveSiegeCreatures = 24;
        private const float SiegeSpawnBaseIntervalSec = 6.5f;
        private const float RunnerBotBaseSpeed = 7.2f;
        private const float DerbyBotMoveSpeed = 6.4f;
        private const float DerbyBotBombCooldownMin = 2.6f;
        private const float DerbyBotBombCooldownMax = 4.4f;

        private static readonly string[] Wave1Prefabs = { "Draugr", "Draugr_Ranged" };
        private static readonly string[] Wave2Prefabs = { "Draugr_Elite", "BlobElite", "Draugr_Ranged" };
        private static readonly string[] Wave3Prefabs = { "Fenring", "Draugr_Elite", "BlobElite" };
        private static readonly string[] Wave4Prefabs = { "Troll", "Draugr_Elite", "Fenring", "BlobElite" };

        public sealed class SimulatedBotState
        {
            public string BotPeerId = string.Empty;
            public string DisplayName = string.Empty;
            public DeathrunRole Role = DeathrunRole.None;
            public bool IsAlive = true;
            public Vector3 Position;
            public int WaypointIndex;
            public float PauseTimerSec;
            public float ActionCooldownSec;
            public int DerbyTier;
            public int DerbyRow;
            public int DerbyCol;
            public int MaxBombs = 1;
            public int BlastRange = 2;
            public GameObject VisualProxy;
        }

        private sealed class PendingTrapReaction
        {
            public string TrapId = string.Empty;
            public float DelayRemainingSec;
        }

        private static readonly List<SimulatedBotState> ActiveBots = new List<SimulatedBotState>();
        private static readonly List<PendingTrapReaction> PendingLokiReactions = new List<PendingTrapReaction>();
        private static readonly List<ZDOID> SpawnedSiegeZdos = new List<ZDOID>();
        private static readonly List<GameObject> SpawnedVisualProxies = new List<GameObject>();
        private static readonly System.Random BotRng = new System.Random();

        private static DeathrunGameMode _mode = DeathrunGameMode.LokisGauntlet;
        private static CourseSidecarData _course;
        private static Vector3 _courseOrigin = new Vector3(
            DeathrunConstants.CourseCenterX,
            DeathrunConstants.CourseAltitudeY,
            DeathrunConstants.CourseCenterZ);
        private static bool _aiLokiEnabled;
        private static int _configuredBotCount;
        private static float _siegeSpawnTimerSec;
        private static int _lastAnnouncedWave;
        private static GameObject _aiLokiVisualProxy;

        public static IReadOnlyList<SimulatedBotState> Bots => ActiveBots;
        public static bool IsAiLokiEnabled => _aiLokiEnabled;
        public static int CurrentWaveNumber { get; private set; } = 1;
        public static int ActiveSiegeCreatureCount => SpawnedSiegeZdos.Count;

        // Callbacks wired by DeathrunStateMachine
        public static Func<string, bool> TryTriggerTrapCallback;
        public static Func<bool> IsFreeRunActiveCallback;
        public static Func<DerbyGridSimulation> GetDerbyGridCallback;
        public static Action<string, int, int, int, Vector3> OnDerbyBotDropBomb;
        public static Action<string> OnRunnerBotReachedPortal;
        public static Action<string> OnBotEliminated;
        public static Action<int> OnSiegeWaveAdvanced;

        public static void SetCourseOrigin(Vector3 origin)
        {
            _courseOrigin = origin;
        }

        public static void InitializeForRound(
            DeathrunGameMode mode,
            CourseSidecarData course,
            int botCount,
            bool aiLokiEnabled)
        {
            ClearBotsServer();

            _mode = mode;
            _course = course;
            _configuredBotCount = Math.Max(0, botCount);
            _aiLokiEnabled = aiLokiEnabled;
            _siegeSpawnTimerSec = 1.5f;
            _lastAnnouncedWave = 0;
            CurrentWaveNumber = 1;

            if (DeathrunConfig.CourseCenterX != null &&
                DeathrunConfig.CourseAltitudeY != null &&
                DeathrunConfig.CourseCenterZ != null)
            {
                _courseOrigin = new Vector3(
                    DeathrunConfig.CourseCenterX.Value,
                    DeathrunConfig.CourseAltitudeY.Value,
                    DeathrunConfig.CourseCenterZ.Value);
            }

            if (mode == DeathrunGameMode.LokisGauntlet)
            {
                if (_aiLokiEnabled && _course != null)
                {
                    Vector3 lokiPos = ToWorld(_course.LokiSpawn);
                    _aiLokiVisualProxy = CreateZeroZdoVisualProxy("DR_AiLokiBot", lokiPos, new Color(0.95f, 0.35f, 0.15f, 1f));
                }

                // Spawn AI Runner Bots when requested (e.g., solo Loki practice)
                if (_configuredBotCount > 0 && _course != null)
                {
                    Vector3 startPos = ToWorld(_course.RunnerSpawn);
                    for (int i = 0; i < _configuredBotCount; i++)
                    {
                        Vector3 jitter = new Vector3(((i % 3) - 1) * 1.1f, 0f, -(i / 3) * 1.1f);
                        Vector3 pos = startPos + jitter;
                        var bot = new SimulatedBotState
                        {
                            BotPeerId = "bot_runner_" + (i + 1),
                            DisplayName = "RunnerBot-" + (i + 1),
                            Role = DeathrunRole.Runner,
                            IsAlive = true,
                            Position = pos,
                            WaypointIndex = 0,
                            PauseTimerSec = 0.25f * i,
                            VisualProxy = CreateZeroZdoVisualProxy("DR_RunnerBot_" + (i + 1), pos, new Color(0.32f, 0.86f, 0.98f, 1f))
                        };
                        ActiveBots.Add(bot);
                    }
                }
            }
            else if (mode == DeathrunGameMode.KnockbackDerby)
            {
                DerbyGridSimulation grid = GetDerbyGridCallback?.Invoke();
                int count = _configuredBotCount;
                for (int i = 0; i < count; i++)
                {
                    int row = 2 + ((i * 3) % Math.Max(3, (grid?.Rows ?? 11) - 4));
                    int col = 2 + ((i * 5) % Math.Max(3, (grid?.Cols ?? 11) - 4));
                    DerbyGridCell cell = grid?.GetCell(0, row, col);
                    Vector3 pos = cell != null
                        ? new Vector3(cell.WorldX, cell.WorldY + 1.0f, cell.WorldZ)
                        : _courseOrigin + new Vector3((i - 1) * 4f, 25f, 0f);

                    var bot = new SimulatedBotState
                    {
                        BotPeerId = "bot_derby_" + (i + 1),
                        DisplayName = "SkaterBot-" + (i + 1),
                        Role = DeathrunRole.DerbySkater,
                        IsAlive = true,
                        Position = pos,
                        DerbyTier = 0,
                        DerbyRow = row,
                        DerbyCol = col,
                        ActionCooldownSec = 1.8f + (i * 0.6f),
                        MaxBombs = DeathrunBalanceConfig.Current.DerbyDefaultMaxBombs,
                        BlastRange = DeathrunBalanceConfig.Current.DerbyDefaultBlastRange,
                        VisualProxy = CreateZeroZdoVisualProxy("DR_DerbyBot_" + (i + 1), pos, new Color(0.45f, 0.95f, 0.55f, 1f))
                    };
                    ActiveBots.Add(bot);
                }
            }
        }

        public static void TickServer(
            float dt,
            DeathrunPhase phase,
            float phaseElapsedSec,
            DeathrunBalanceData balance)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            if (dt <= 0f)
            {
                return;
            }

            DeathrunBalanceData cfg = balance ?? DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();

            switch (_mode)
            {
                case DeathrunGameMode.LokisGauntlet:
                    if (phase == DeathrunPhase.Running)
                    {
                        TickRunnerBots(dt);
                        if (_aiLokiEnabled)
                        {
                            TickAiLokiTrapBot(dt, cfg);
                        }
                    }
                    break;

                case DeathrunGameMode.DraugrSiege:
                    if (phase == DeathrunPhase.Siege)
                    {
                        TickSiegeHordeDirector(dt, phaseElapsedSec, cfg);
                    }
                    break;

                case DeathrunGameMode.KnockbackDerby:
                    if (phase == DeathrunPhase.DerbyActive)
                    {
                        TickDerbyBots(dt, cfg);
                    }
                    break;
            }
        }

        public static void ClearBotsServer()
        {
            PendingLokiReactions.Clear();
            ActiveBots.Clear();
            _aiLokiEnabled = false;
            _lastAnnouncedWave = 0;
            CurrentWaveNumber = 1;

            if (_aiLokiVisualProxy != null)
            {
                UnityEngine.Object.Destroy(_aiLokiVisualProxy);
                _aiLokiVisualProxy = null;
            }

            for (int i = SpawnedVisualProxies.Count - 1; i >= 0; i--)
            {
                if (SpawnedVisualProxies[i] != null)
                {
                    UnityEngine.Object.Destroy(SpawnedVisualProxies[i]);
                }
            }
            SpawnedVisualProxies.Clear();

            if (ZNet.instance != null && ZNet.instance.IsServer() && ZDOMan.instance != null)
            {
                for (int i = SpawnedSiegeZdos.Count - 1; i >= 0; i--)
                {
                    DestroyTaggedZdo(SpawnedSiegeZdos[i]);
                }
            }
            SpawnedSiegeZdos.Clear();
        }

        public static int ComputeSiegeWaveNumber(float phaseElapsedSec, float totalSiegeSec)
        {
            float duration = Math.Max(40f, totalSiegeSec);
            float quarter = duration * 0.25f;
            if (phaseElapsedSec < quarter) return 1;
            if (phaseElapsedSec < quarter * 2f) return 2;
            if (phaseElapsedSec < quarter * 3f) return 3;
            return 4;
        }

        // --------------------------------------------------------------------
        // 1. AI Loki TrapBot
        // --------------------------------------------------------------------

        private static void TickAiLokiTrapBot(float dt, DeathrunBalanceData cfg)
        {
            if (_course == null || _course.Traps == null || _course.Traps.Count == 0)
            {
                return;
            }

            if (IsFreeRunActiveCallback != null && IsFreeRunActiveCallback())
            {
                PendingLokiReactions.Clear();
                return;
            }

            // Collect live Runner positions (human players + AI Runner bots)
            var runnerPositions = new List<Vector3>(8);
            Vector3 leadingRunner = ToWorld(_course.RunnerSpawn);
            float bestLeadZ = float.MinValue;

            List<Player> players = Player.GetAllPlayers();
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p == null || p.IsDead())
                    {
                        continue;
                    }

                    Vector3 pos = p.transform.position;
                    if (pos.y < DeathrunConstants.KillFloorY)
                    {
                        continue;
                    }

                    // Skip players sitting on the Loki catwalk offset
                    if (Mathf.Abs(pos.x - (_courseOrigin.x + _course.LokiSpawn.X)) < 2.5f &&
                        pos.y > _courseOrigin.y + 4.5f)
                    {
                        continue;
                    }

                    runnerPositions.Add(pos);
                    if (pos.z > bestLeadZ)
                    {
                        bestLeadZ = pos.z;
                        leadingRunner = pos;
                    }
                }
            }

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState bot = ActiveBots[i];
                if (bot.IsAlive && bot.Role == DeathrunRole.Runner)
                {
                    runnerPositions.Add(bot.Position);
                    if (bot.Position.z > bestLeadZ)
                    {
                        bestLeadZ = bot.Position.z;
                        leadingRunner = bot.Position;
                    }
                }
            }

            // Move AI Loki catwalk marker to track the leading Runner
            if (_aiLokiVisualProxy != null && runnerPositions.Count > 0)
            {
                Vector3 targetCatwalk = new Vector3(
                    _courseOrigin.x + _course.LokiSpawn.X,
                    _courseOrigin.y + _course.LokiSpawn.Y,
                    leadingRunner.z);
                float speed = 7.0f * Mathf.Clamp(cfg.LokiCatwalkSpeedMultiplier, 1.0f, 3.0f);
                _aiLokiVisualProxy.transform.position = Vector3.MoveTowards(
                    _aiLokiVisualProxy.transform.position,
                    targetCatwalk,
                    speed * dt);
            }

            // Advance pending trap reaction timers
            for (int i = PendingLokiReactions.Count - 1; i >= 0; i--)
            {
                PendingTrapReaction pending = PendingLokiReactions[i];
                pending.DelayRemainingSec -= dt;
                if (pending.DelayRemainingSec <= 0f)
                {
                    string trapId = pending.TrapId;
                    PendingLokiReactions.RemoveAt(i);
                    TryTriggerTrapCallback?.Invoke(trapId);
                }
            }

            if (runnerPositions.Count == 0)
            {
                return;
            }

            // Queue reaction when any runner enters a trap's trigger radius
            float reactionDelay = Mathf.Clamp(cfg.BotLokiReactionDelaySec, 0.05f, 2.0f);
            for (int t = 0; t < _course.Traps.Count; t++)
            {
                TrapStationDef trap = _course.Traps[t];
                if (trap == null || string.IsNullOrEmpty(trap.TrapId) || HasPendingReaction(trap.TrapId))
                {
                    continue;
                }

                Vector3 effectPos = ToWorld(trap.EffectOffset);
                float triggerRadiusSq = trap.TriggerRadius * trap.TriggerRadius;

                for (int r = 0; r < runnerPositions.Count; r++)
                {
                    Vector3 delta = runnerPositions[r] - effectPos;
                    delta.y *= 0.5f;
                    if (delta.sqrMagnitude <= triggerRadiusSq)
                    {
                        PendingLokiReactions.Add(new PendingTrapReaction
                        {
                            TrapId = trap.TrapId,
                            DelayRemainingSec = reactionDelay
                        });
                        break;
                    }
                }
            }
        }

        private static bool HasPendingReaction(string trapId)
        {
            for (int i = 0; i < PendingLokiReactions.Count; i++)
            {
                if (string.Equals(PendingLokiReactions[i].TrapId, trapId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        // --------------------------------------------------------------------
        // 2. AI Runner Bots (Waypoints Navigation)
        // --------------------------------------------------------------------

        private static void TickRunnerBots(float dt)
        {
            if (_course == null || _course.Waypoints == null || _course.Waypoints.Count == 0)
            {
                return;
            }

            Vector3 portalWorld = ToWorld(_course.PortalOffset);

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState bot = ActiveBots[i];
                if (!bot.IsAlive || bot.Role != DeathrunRole.Runner)
                {
                    continue;
                }

                if (bot.PauseTimerSec > 0f)
                {
                    bot.PauseTimerSec -= dt;
                    continue;
                }

                Vector3 target = bot.WaypointIndex < _course.Waypoints.Count
                    ? ToWorld(_course.Waypoints[bot.WaypointIndex])
                    : portalWorld;

                bot.Position = Vector3.MoveTowards(bot.Position, target, RunnerBotBaseSpeed * dt);
                if (bot.VisualProxy != null)
                {
                    bot.VisualProxy.transform.position = bot.Position;
                }

                if ((bot.Position - target).sqrMagnitude <= 0.45f)
                {
                    if (bot.WaypointIndex < _course.Waypoints.Count)
                    {
                        bot.WaypointIndex++;
                        // Brief human-like bait hesitation before trap corridors
                        if (BotRng.NextDouble() < 0.22)
                        {
                            bot.PauseTimerSec = 0.35f;
                        }
                    }
                    else
                    {
                        OnRunnerBotReachedPortal?.Invoke(bot.BotPeerId);
                        break;
                    }
                }
            }
        }

        // --------------------------------------------------------------------
        // 3. AI Siege Undead Horde Director (4-Wave Midnight Storm)
        // --------------------------------------------------------------------

        private static void TickSiegeHordeDirector(float dt, float phaseElapsedSec, DeathrunBalanceData cfg)
        {
            if (_course == null || _course.SiegeSpawnPoints == null || _course.SiegeSpawnPoints.Count == 0)
            {
                return;
            }

            PruneDeadSiegeZdos();

            int wave = ComputeSiegeWaveNumber(phaseElapsedSec, cfg.SiegeNightDurationSec);
            CurrentWaveNumber = wave;
            if (wave != _lastAnnouncedWave)
            {
                _lastAnnouncedWave = wave;
                OnSiegeWaveAdvanced?.Invoke(wave);
            }

            _siegeSpawnTimerSec -= dt;
            if (_siegeSpawnTimerSec > 0f)
            {
                return;
            }

            float hordeScale = Mathf.Clamp(cfg.SiegeHordeScale, 0.25f, 4.0f);
            float interval = Mathf.Clamp(SiegeSpawnBaseIntervalSec / hordeScale, 2.2f, 12.0f);
            _siegeSpawnTimerSec = interval;

            int desiredBatch = Mathf.Clamp(Mathf.RoundToInt((2 + wave) * hordeScale), 1, 6);
            int remainingCap = MaxLiveSiegeCreatures - SpawnedSiegeZdos.Count;
            if (remainingCap <= 0)
            {
                return;
            }

            int spawnCount = Math.Min(desiredBatch, remainingCap);
            string[] pool = GetPrefabsForWave(wave);
            for (int i = 0; i < spawnCount; i++)
            {
                string prefabName = pool[BotRng.Next(0, pool.Length)];
                Vec3Data spawnOffset = _course.SiegeSpawnPoints[BotRng.Next(0, _course.SiegeSpawnPoints.Count)];
                Vector3 spawnPos = ToWorld(spawnOffset) + new Vector3(
                    (float)(BotRng.NextDouble() * 2.0 - 1.0),
                    0.2f,
                    (float)(BotRng.NextDouble() * 2.0 - 1.0));
                SpawnSiegeCreatureServer(prefabName, spawnPos);
            }
        }

        private static string[] GetPrefabsForWave(int wave)
        {
            switch (wave)
            {
                case 1: return Wave1Prefabs;
                case 2: return Wave2Prefabs;
                case 3: return Wave3Prefabs;
                default: return Wave4Prefabs;
            }
        }

        private static void SpawnSiegeCreatureServer(string prefabName, Vector3 worldPos)
        {
            if (ZNetScene.instance == null || string.IsNullOrEmpty(prefabName))
            {
                return;
            }

            GameObject prefab = ZNetScene.instance.GetPrefab(prefabName);
            if (prefab == null)
            {
                prefab = ZNetScene.instance.GetPrefab("Draugr");
                if (prefab == null)
                {
                    return;
                }
            }

            GameObject spawned = UnityEngine.Object.Instantiate(prefab, worldPos, Quaternion.identity);
            if (spawned == null)
            {
                return;
            }

            ZNetView nview = spawned.GetComponent<ZNetView>();
            if (nview != null && nview.IsValid())
            {
                ZDO zdo = nview.GetZDO();
                if (zdo != null)
                {
                    zdo.Set(DeathrunZdoKeys.CoursePiece, true);
                    SpawnedSiegeZdos.Add(zdo.m_uid);
                }
            }
        }

        private static void PruneDeadSiegeZdos()
        {
            if (ZDOMan.instance == null)
            {
                return;
            }

            for (int i = SpawnedSiegeZdos.Count - 1; i >= 0; i--)
            {
                if (ZDOMan.instance.GetZDO(SpawnedSiegeZdos[i]) == null)
                {
                    SpawnedSiegeZdos.RemoveAt(i);
                }
            }
        }

        // --------------------------------------------------------------------
        // 4. AI Derby Bots (MelonBomb Grid Practice)
        // --------------------------------------------------------------------

        private static void TickDerbyBots(float dt, DeathrunBalanceData cfg)
        {
            DerbyGridSimulation grid = GetDerbyGridCallback?.Invoke();
            if (grid == null)
            {
                return;
            }

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState bot = ActiveBots[i];
                if (!bot.IsAlive || bot.Role != DeathrunRole.DerbySkater)
                {
                    continue;
                }

                DerbyGridCell currentCell = grid.GetCell(bot.DerbyTier, bot.DerbyRow, bot.DerbyCol);
                if (currentCell == null || currentCell.IsDestroyed)
                {
                    // Drop to lower tier if available; otherwise fall into lava pit
                    if (bot.DerbyTier + 1 < grid.Tiers)
                    {
                        bot.DerbyTier++;
                        currentCell = grid.GetCell(bot.DerbyTier, bot.DerbyRow, bot.DerbyCol);
                    }

                    if (currentCell == null || currentCell.IsDestroyed)
                    {
                        bot.IsAlive = false;
                        if (bot.VisualProxy != null)
                        {
                            bot.VisualProxy.SetActive(false);
                        }
                        OnBotEliminated?.Invoke(bot.BotPeerId);
                        continue;
                    }
                }

                Vector3 targetPos = new Vector3(currentCell.WorldX, currentCell.WorldY + 1.0f, currentCell.WorldZ);
                bot.Position = Vector3.MoveTowards(bot.Position, targetPos, DerbyBotMoveSpeed * dt);
                if (bot.VisualProxy != null)
                {
                    bot.VisualProxy.transform.position = bot.Position;
                }

                if ((bot.Position - targetPos).sqrMagnitude <= 0.35f)
                {
                    // Pick an adjacent alive cell to skate toward
                    TryPickNextDerbyCell(grid, bot);
                }

                bot.ActionCooldownSec -= dt;
                if (bot.ActionCooldownSec <= 0f)
                {
                    bot.ActionCooldownSec = DerbyBotBombCooldownMin +
                        (float)(BotRng.NextDouble() * (DerbyBotBombCooldownMax - DerbyBotBombCooldownMin));
                    OnDerbyBotDropBomb?.Invoke(bot.BotPeerId, bot.DerbyTier, bot.DerbyRow, bot.DerbyCol, bot.Position);
                }
            }
        }

        private static void TryPickNextDerbyCell(DerbyGridSimulation grid, SimulatedBotState bot)
        {
            int[] dRow = { -1, 1, 0, 0 };
            int[] dCol = { 0, 0, -1, 1 };
            var candidates = new List<DerbyGridCell>(4);

            for (int d = 0; d < 4; d++)
            {
                int nr = bot.DerbyRow + dRow[d];
                int nc = bot.DerbyCol + dCol[d];
                DerbyGridCell c = grid.GetCell(bot.DerbyTier, nr, nc);
                if (c != null && !c.IsDestroyed)
                {
                    candidates.Add(c);
                }
            }

            if (candidates.Count > 0)
            {
                DerbyGridCell chosen = candidates[BotRng.Next(0, candidates.Count)];
                bot.DerbyRow = chosen.Row;
                bot.DerbyCol = chosen.Col;
            }
        }

        // --------------------------------------------------------------------
        // Helpers (Zero-ZDO Visual Proxy & Ownership-Claiming ZDO Cleanup)
        // --------------------------------------------------------------------

        private static GameObject CreateZeroZdoVisualProxy(string proxyName, Vector3 pos, Color tint)
        {
            GameObject proxy = null;
            ZNetView.m_forceDisableInit = true;
            try
            {
                proxy = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                proxy.name = proxyName;
                proxy.transform.position = pos + (Vector3.up * 0.9f);
                proxy.transform.localScale = new Vector3(0.65f, 0.9f, 0.65f);

                Collider col = proxy.GetComponent<Collider>();
                if (col != null)
                {
                    UnityEngine.Object.Destroy(col);
                }

                Renderer rend = proxy.GetComponent<Renderer>();
                if (rend != null && rend.material != null)
                {
                    rend.material.color = tint;
                }
            }
            catch
            {
                // Headless or stripped shader environments can safely skip visual proxies.
            }
            finally
            {
                ZNetView.m_forceDisableInit = false;
            }

            if (proxy != null)
            {
                SpawnedVisualProxies.Add(proxy);
            }

            return proxy;
        }

        private static void DestroyTaggedZdo(ZDOID zdoid)
        {
            if (zdoid == ZDOID.None || ZDOMan.instance == null)
            {
                return;
            }

            ZDO zdo = ZDOMan.instance.GetZDO(zdoid);
            if (zdo == null)
            {
                return;
            }

            if (!zdo.IsOwner())
            {
                zdo.SetOwner(ZDOMan.GetSessionID());
            }

            ZDOMan.instance.DestroyZDO(zdo);
        }

        private static Vector3 ToWorld(Vec3Data offset)
        {
            return new Vector3(
                _courseOrigin.x + offset.X,
                _courseOrigin.y + offset.Y,
                _courseOrigin.z + offset.Z);
        }
    }
}
