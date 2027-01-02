#nullable disable
using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Arena;
using ValheimDeathrun.Combat;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using ValheimDeathrun.UI;
using ValheimDeathrun.Visuals;

namespace ValheimDeathrun.Match
{
    /// <summary>
    /// Physical destructible server-side body for ValheimDeathrun AI 2.0 bots.
    /// Implements Valheim 1.0's mandatory 3-method <see cref="Hoverable"/> interface
    /// (<see cref="GetHoverText"/>, <see cref="GetHoverName"/>, <see cref="GetHoverOffset"/>)
    /// plus <see cref="IDestructible"/> so all 6 Loki traps, player weapons, and Derby blasts
    /// physically damage and launch AI bots.
    /// </summary>
    public sealed class DeathrunBotAvatar : MonoBehaviour, IDestructible, Hoverable
    {
        public DeathrunBotController.SimulatedBotState State { get; internal set; }
        public CapsuleCollider HitCollider { get; internal set; }

        public string GetHoverText()
        {
            if (State == null)
            {
                return "Norse Warrior";
            }

            string name = string.IsNullOrEmpty(State.DisplayName) ? "Norse Warrior" : State.DisplayName;
            string status = State.IsAlive
                ? $"{Mathf.CeilToInt(State.Hp)}/{Mathf.CeilToInt(State.MaxHp)} HP"
                : "Fallen";
            return $"{name}\n{status}";
        }

        public string GetHoverName()
        {
            return State != null && !string.IsNullOrEmpty(State.DisplayName)
                ? State.DisplayName
                : "Norse Warrior";
        }

        public float GetHoverOffset() => 1.85f;

        public DestructibleType GetDestructibleType() => DestructibleType.Character;

        public void Damage(HitData hit)
        {
            if (State == null || !State.IsAlive || hit == null)
            {
                return;
            }

            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            DeathrunBotController.ApplyHitToBotServer(State, hit);
        }
    }

    /// <summary>
    /// Server-authoritative AI 2.0 &amp; client Viking visual proxy controller for all 3 ValheimDeathrun modes:
    /// - Velocity-leading + anti-bait + cluster-conserving AI Loki TrapBot (<see cref="LokiTrapPredictor"/>)
    /// - Physical destructible AI Runner Bots (<see cref="DeathrunBotAvatar"/>) with gravity, ground raycasts,
    ///   GrapplingPoint pendulum swings, ice-zone drift, Basalt bridge recovery, telegraph caution, and active
    ///   combat across all 5 <see cref="DeathrunFinaleMode"/> arenas
    /// - Danger-heatmap AI Derby Skaters (<see cref="DerbyBotBrain"/>) with ice-friction physics, sledge knockback,
    ///   and 65% clutch Tier-2 Basalt saves
    /// - Solo DraugrSiege Einherjar Hearth-Guards (Meadhall patrol, 22m bow volleys, 8.0s barricade repair)
    /// - DR-3 aggressive MonsterAI Siege Horde Director with KillFloorY void-fall ZDO pruning
    /// - 12 Hz DR_BotSync broadcast + client-side <see cref="VikingVisualCloneFactory"/> proxies + zero-GC radar/spectator helpers
    /// Never uses <c>Queue&lt;T&gt;</c> or <c>ZNet.IsDedicated()</c>.
    /// </summary>
    public static class DeathrunBotController
    {
        private const int MaxLiveSiegeCreatures = 24;
        private const float SiegeSpawnBaseIntervalSec = 6.5f;
        private const float BotSyncIntervalSec = 1f / 12f; // 12 Hz
        private const float BotGravity = -18.0f;
        private const float RunnerBotBaseSpeed = 7.4f;
        private const float DerbyBotAccel = 18.0f;
        private const float DerbyBotIceDrag = 1.6f;
        private const float DerbyBotMaxSpeed = 8.4f;
        private const float EinherjarMoveSpeed = 6.2f;
        private const float EinherjarBowRangeMeters = 22.0f;
        private const float EinherjarBowCadenceSec = 1.8f;
        private const float EinherjarBowDamage = 28.0f;
        private const float EinherjarRepairIntervalSec = 8.0f;
        private const float EinherjarRepairHpFraction = 0.18f;
        private const float TrapCautionBufferMeters = 1.2f;
        private const float DerbyBrainReevalSec = 0.15f;

        private const int AiLokiBotId = 900;

        private static readonly string[] Wave1Prefabs = { "Skeleton", "Draugr", "Draugr_Ranged", "Skeleton_Hildir" };
        private static readonly string[] Wave2Prefabs = { "Skeleton_Hildir", "Draugr_Elite", "Draugr", "Draugr_Ranged", "Skeleton", "BlobElite" };
        private static readonly string[] Wave3Prefabs = { "Fenring", "Draugr_Elite", "Skeleton_Hildir", "BlobElite" };
        private static readonly string[] Wave4Prefabs = { "Troll", "Draugr_Elite", "Fenring", "Skeleton_Hildir" };

        private static readonly string[] HairNames = { "Hair1", "Hair3", "Hair6", "Hair11", "Hair14" };
        private static readonly string[] BeardNames = { "Beard1", "Beard4", "Beard6", "Beard9", "Beard10" };
        private static readonly string[] NorseWarriorBotNames =
        {
            "Ulfgar",
            "Brynhild",
            "Torsten",
            "Astrid",
            "Hakon",
            "Freydis"
        };

        internal static string ResolveNorseBotName(int index)
        {
            int safeIndex = index < 0 ? 0 : index;
            int len = NorseWarriorBotNames.Length;
            int cycle = safeIndex / len;
            string baseName = NorseWarriorBotNames[safeIndex % len];
            return cycle <= 0 ? baseName : baseName + " " + (cycle + 1);
        }

        public sealed class SimulatedBotState
        {
            public int BotId;
            public string BotPeerId = string.Empty;
            public string DisplayName = string.Empty;
            public DeathrunRole Role = DeathrunRole.None;
            public bool IsAlive = true;
            public bool IsEinherjarGuard;
            public bool IsFinaleDuelist;

            public Vector3 Position;
            public Vector3 Velocity;
            public float YawDeg;
            public float Speed;
            public bool IsGrounded = true;

            public float Hp = 100f;
            public float MaxHp = 100f;
            public byte ActionFlags;

            // Gauntlet traversal
            public int WaypointIndex;
            public float PauseTimerSec;
            public bool IsGrappling;
            public Vector3 GrappleStart;
            public Vector3 GrappleEnd;
            public float GrappleApexY;
            public float GrappleProgress;
            public float GrappleCooldownSec;
            public int BasaltCharges = 1;
            public float BasaltCooldownSec;

            // Derby state
            public int DerbyTier;
            public int DerbyRow;
            public int DerbyCol;
            public int DerbyTargetRow;
            public int DerbyTargetCol;
            public int MaxBombs = 1;
            public int BlastRange = 2;
            public float ActionCooldownSec;
            public float BrainCooldownSec;
            public bool ClutchBasaltPending;
            public float ClutchBasaltDelaySec;

            // Combat / Repair / Emote timers
            public float AttackCooldownSec;
            public float AttackFlagTimerSec;
            public float BombThrowFlagTimerSec;
            public float InteractFlagTimerSec;
            public float RepairCooldownSec;
            public float RepairFlagTimerSec;
            public float EmoteLaughTimerSec;
            public float EmoteChallengeTimerSec;
            public float DuelStrafePhase;
            public int PatrolIndex;

            // Parabolic Voronoi ice-floe jump state (Spleef / HotPotato inter-floe ocean gaps)
            public bool IsFloeJumping;
            public float FloeJumpElapsedSec;
            public float FloeJumpDurationSec = 0.42f;
            public Vector3 FloeJumpStartPos;
            public Vector3 FloeJumpEndPos;

            // Grounded Bot Navigation 3.0 state (zero Queue<T>)
            public Vector3 StuckCheckOrigin;
            public bool HasStuckCheckOrigin;
            public float StuckCheckTimerSec;
            public float UnwedgeActiveTimerSec;
            public Vector3 UnwedgeDir;
            public int UnwedgeAttempts;
            public bool IsRecoveringFromWater;

            // Human-Parity AI personality, lane spreading, weaving, & bait state
            public float BaseLaneOffsetX;
            public float ActiveLaneOffsetX;
            public float SpeedMultiplier = 1.0f;
            public float CautionBufferMeters = 1.2f;
            public float ReactionJitterSec = 0.12f;
            public float TrapResumeDelaySec;
            public bool WasHaltedForTrap;
            public float BaitCooldownSec;
            public float BaitHoldTimerSec;
            public float WeavePhase;
            public float WeaveFreq = 1.8f;
            public float IntraTileOffsetX;
            public float IntraTileOffsetZ;
            public float SprintHopCooldownSec;
            public float LokiTrapJitterSec;
            public float LokiPacingPhase;
            public ZDOID ReservedBarricadeZdoId = ZDOID.None;

            // VisEquipment int hashes
            public int WeaponHash;
            public int ChestHash;
            public int LegHash;
            public int HelmetHash;
            public int CapeHash;
            public int ShieldHash;
            public int HairHash;
            public int BeardHash;

            // Server physical avatar (optional, zero-ZDO)
            public DeathrunBotAvatar Avatar;
            public GameObject VisualProxy;
        }

        private sealed class RunnerKinematicsTrack
        {
            public Vector3 LastPos;
            public Vector3 SmoothedVel;
            public float PrevSpeed;
            public float CurrentSpeed;
            public float LastSpeedSampleSec;
            public bool Initialized;
        }

        private static readonly List<SimulatedBotState> ActiveBots = new List<SimulatedBotState>(16);
        private static readonly List<ZDOID> SpawnedSiegeZdos = new List<ZDOID>(32);
        private static readonly List<Vector3> ResolvedSiegeApproachPortals = new List<Vector3>(8);
        private static readonly Dictionary<string, RunnerKinematicsTrack> RunnerTracks =
            new Dictionary<string, RunnerKinematicsTrack>(StringComparer.OrdinalIgnoreCase);

        // Pre-allocated zero-GC scratch buffers
        private static readonly List<TrapStationInfo> TrapInfoScratch = new List<TrapStationInfo>(16);
        private static readonly List<TrapHazardCandidate> LokiCandidatesScratch = new List<TrapHazardCandidate>(16);
        private static readonly List<RunnerKinematicSample> LokiRunnersScratch = new List<RunnerKinematicSample>(16);
        private static readonly List<DerbyActiveBombSample> DerbyBombsScratch = new List<DerbyActiveBombSample>(24);
        private static readonly List<DerbyPowerupSample> DerbyPowerupsScratch = new List<DerbyPowerupSample>(32);
        private static readonly List<DerbyRivalSample> DerbyRivalsScratch = new List<DerbyRivalSample>(16);
        private static readonly List<HotPotatoRivalSample> HotPotatoRivalsScratch = new List<HotPotatoRivalSample>(16);
        private static readonly List<HotPotatoRivalSample> HotPotatoRivalsForBotScratch = new List<HotPotatoRivalSample>(16);
        private static readonly List<(float X, float Z, float Vx, float Vz)> NeighborKinematicsScratch = new List<(float X, float Z, float Vx, float Vz)>(24);
        private static readonly List<DeathrunBotSyncEntry> BotSyncOutScratch = new List<DeathrunBotSyncEntry>(24);
        private static readonly List<int> StaleProxyIdsScratch = new List<int>(16);
        private static readonly RaycastHit[] GroundHitScratch = new RaycastHit[8];
        private static readonly RaycastHit[] WhiskerHitScratch = new RaycastHit[8];

        // Client-side synced snapshots & Viking visual proxies
        private static readonly Dictionary<int, DeathrunBotSyncEntry> ClientSyncedBots =
            new Dictionary<int, DeathrunBotSyncEntry>(24);
        private static readonly Dictionary<int, VikingVisualCloneFactory.VikingVisualProxy> ClientProxies =
            new Dictionary<int, VikingVisualCloneFactory.VikingVisualProxy>(24);
        private static readonly HashSet<int> SeenClientBotIds = new HashSet<int>();

        private static readonly LokiTrapPredictor LokiPredictor = new LokiTrapPredictor();
        private static readonly DerbyBotBrain DerbyBrain = new DerbyBotBrain();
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
        private static float _siegeSwarmDriverTimerSec;
        private static int _lastAnnouncedWave;
        private static float _simElapsedSec;
        private static float _botSyncAccumSec;
        private static SimulatedBotState _aiLokiBot;
        private static DeathrunFinaleMode _activeFinaleMode = DeathrunFinaleMode.CrowbarShoveBridge;
        private static Material _einherjarArrowTracerMat;

        public static IReadOnlyList<SimulatedBotState> Bots => ActiveBots;
        public static bool IsAiLokiEnabled => _aiLokiEnabled;
        public static int CurrentWaveNumber { get; private set; } = 1;
        public static int ActiveSiegeCreatureCount => SpawnedSiegeZdos.Count;

        // Callbacks wired by DeathrunStateMachine
        public static Func<string, bool> TryTriggerTrapCallback;
        public static Func<bool> IsFreeRunActiveCallback;
        public static Func<DerbyGridSimulation> GetDerbyGridCallback;
        public static Func<RunicSpleefSimulation> GetSpleefSimCallback;
        public static Func<HotPotatoSimulation> GetHotPotatoSimCallback;
        public static Action<string, int, int, int, Vector3> OnDerbyBotDropBomb;
        public static Action<string, int, int, int> OnSpleefBotChisel;
        public static Action<string, string, Vector3, Vector3> OnHotPotatoBotPass;
        public static Action<string, Vector3> OnHotPotatoBotJuke;
        public static Action<string> OnRunnerBotReachedPortal;
        public static Action<string> OnBotEliminated;
        public static Action<int> OnSiegeWaveAdvanced;
        public static Func<DeathrunFinaleMode> GetActiveFinaleModeCallback;
        public static Action<long, Vector3, float> OnBotPushPlayerPeer;
        public static Action<string> OnSiegeBarricadeRepairedByBot;

        public static bool TryGetBotPositionByPeerId(string botPeerId, out Vector3 position)
        {
            position = Vector3.zero;
            if (string.IsNullOrEmpty(botPeerId))
            {
                return false;
            }

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState bot = ActiveBots[i];
                if (bot != null && DeathrunPeerIdHelper.AreSamePeer(bot.BotPeerId, botPeerId))
                {
                    position = bot.Position;
                    return true;
                }
            }

            if (TryGetBotVisualTransform(botPeerId, out Transform visualTr) && visualTr != null)
            {
                position = visualTr.position;
                return true;
            }

            return false;
        }

        public static bool TryGetBotVisualTransform(string botPeerId, out Transform botTransform)
        {
            botTransform = null;
            if (string.IsNullOrWhiteSpace(botPeerId))
            {
                return false;
            }

            string trimmed = botPeerId.Trim();
            if (trimmed.StartsWith("bot_", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(trimmed.Substring(4), out int parsedId))
            {
                if (ClientProxies.TryGetValue(parsedId, out VikingVisualCloneFactory.VikingVisualProxy proxy) &&
                    proxy != null &&
                    proxy.Root != null &&
                    proxy.Root.activeInHierarchy)
                {
                    botTransform = proxy.Root.transform;
                    return true;
                }
            }

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState bot = ActiveBots[i];
                if (bot == null || !bot.IsAlive || !DeathrunPeerIdHelper.AreSamePeer(bot.BotPeerId, trimmed))
                {
                    continue;
                }

                if (ClientProxies.TryGetValue(bot.BotId, out VikingVisualCloneFactory.VikingVisualProxy proxy) &&
                    proxy != null &&
                    proxy.Root != null &&
                    proxy.Root.activeInHierarchy)
                {
                    botTransform = proxy.Root.transform;
                    return true;
                }

                if (bot.Avatar != null && bot.Avatar.gameObject != null)
                {
                    botTransform = bot.Avatar.transform;
                    return true;
                }
            }

            foreach (KeyValuePair<int, VikingVisualCloneFactory.VikingVisualProxy> kv in ClientProxies)
            {
                VikingVisualCloneFactory.VikingVisualProxy proxy = kv.Value;
                if (proxy != null &&
                    proxy.Root != null &&
                    proxy.Root.activeInHierarchy &&
                    !string.IsNullOrEmpty(proxy.DisplayName) &&
                    string.Equals(proxy.DisplayName, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    botTransform = proxy.Root.transform;
                    return true;
                }
            }

            return false;
        }

        public static void EliminateBotByPeerIdServer(string botPeerId)
        {
            if (string.IsNullOrEmpty(botPeerId))
            {
                return;
            }

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState bot = ActiveBots[i];
                if (bot != null && bot.IsAlive && DeathrunPeerIdHelper.AreSamePeer(bot.BotPeerId, botPeerId))
                {
                    EliminateBotServer(bot);
                    return;
                }
            }
        }

        public static void ApplyImpulseToBotByPeerIdServer(string botPeerId, Vector3 impulse)
        {
            if (string.IsNullOrEmpty(botPeerId) || impulse.sqrMagnitude <= 0.001f)
            {
                return;
            }

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState bot = ActiveBots[i];
                if (bot != null && bot.IsAlive && DeathrunPeerIdHelper.AreSamePeer(bot.BotPeerId, botPeerId))
                {
                    bot.Velocity += impulse;
                    if (impulse.y > 0.5f)
                    {
                        bot.IsGrounded = false;
                    }

                    return;
                }
            }
        }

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
            _siegeSwarmDriverTimerSec = 0f;
            _lastAnnouncedWave = 0;
            _simElapsedSec = 0f;
            _botSyncAccumSec = 0f;
            CurrentWaveNumber = 1;
            LokiPredictor.Reset();
            RunnerTracks.Clear();

            _courseOrigin = DeathrunCourseManager.CourseOrigin;

            DeathrunBalanceData bal = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();

            if (mode == DeathrunGameMode.LokisGauntlet)
            {
                if (_aiLokiEnabled && _course != null)
                {
                    Vector3 lokiPos = ToWorld(_course.LokiSpawn);
                    if (DeathrunConstants.IsBuiltInGauntletCourse(_course.CourseName))
                    {
                        lokiPos.x = _courseOrigin.x + DeathrunConstants.LokiWalkwayLaneX;
                    }

                    _aiLokiBot = CreateBotState(
                        AiLokiBotId,
                        "bot_loki_ai",
                        "Loki",
                        DeathrunRole.Loki,
                        lokiPos,
                        maxHp: 120f);
                    InitializeBotPersonality(_aiLokiBot, 0, 1);
                    AssignRoleOutfit(_aiLokiBot, DeathrunRole.Loki, isEinherjar: false, variantIndex: 0);
                    AttachPhysicalAvatar(_aiLokiBot);
                    ActiveBots.Add(_aiLokiBot);
                }

                if (_configuredBotCount > 0 && _course != null)
                {
                    Vector3 startPos = ToWorld(_course.RunnerSpawn);
                    for (int i = 0; i < _configuredBotCount; i++)
                    {
                        float laneX = DeathrunBotNavMath.ComputeViaductLaneOffsetX(i, _configuredBotCount, 2.0f);
                        Vector3 jitter = new Vector3(laneX, 0.1f, -(i / 3) * 1.35f);
                        Vector3 pos = startPos + jitter;
                        SimulatedBotState bot = CreateBotState(
                            100 + i,
                            "bot_runner_" + (i + 1),
                            ResolveNorseBotName(i),
                            DeathrunRole.Runner,
                            pos,
                            maxHp: 100f);
                        InitializeBotPersonality(bot, i, _configuredBotCount);
                        bot.PauseTimerSec = Mathf.Clamp(0.05f + ((float)BotRng.NextDouble() * 0.40f), 0.05f, 0.45f);
                        bot.BasaltCharges = 1;
                        AssignRoleOutfit(bot, DeathrunRole.Runner, isEinherjar: false, variantIndex: i);
                        AttachPhysicalAvatar(bot);
                        ActiveBots.Add(bot);
                    }
                }
            }
            else if (mode == DeathrunGameMode.DraugrSiege)
            {
                RefreshResolvedSiegeApproachPortals();

                int guardCount = Mathf.Clamp(bal.SiegeEinherjarCount, 0, 2);
                if (guardCount > 0)
                {
                    for (int i = 0; i < guardCount; i++)
                    {
                        Vector3 offset = i == 0 ? new Vector3(-3.5f, 0.6f, 2.5f) : new Vector3(3.5f, 0.6f, -2.5f);
                        Vector3 pos = _courseOrigin + offset;
                        SimulatedBotState guard = CreateBotState(
                            300 + i,
                            "bot_einherjar_" + (i + 1),
                            ResolveNorseBotName(i),
                            DeathrunRole.Survivor,
                            pos,
                            maxHp: 220f);
                        InitializeBotPersonality(guard, i, guardCount);
                        guard.IsEinherjarGuard = true;
                        guard.PatrolIndex = i * 2;
                        guard.RepairCooldownSec = 3.0f + (i * 2.5f);
                        guard.YawDeg = 180f;
                        AssignRoleOutfit(guard, DeathrunRole.Survivor, isEinherjar: true, variantIndex: i);
                        AttachPhysicalAvatar(guard);
                        ActiveBots.Add(guard);
                    }
                }
            }
            else if (mode == DeathrunGameMode.KnockbackDerby ||
                     mode == DeathrunGameMode.RunicSpleef ||
                     mode == DeathrunGameMode.HotPotato)
            {
                DerbyGridSimulation grid = GetDerbyGridCallback?.Invoke();
                int count = _configuredBotCount;
                for (int i = 0; i < count; i++)
                {
                    Vector3 pos;
                    int row;
                    int col;
                    if (grid != null && grid.TryPickIntactTier0SpawnPosition(i + 4, _courseOrigin, out Vector3 safePos))
                    {
                        pos = safePos;
                        MapWorldPosToDerbyCoords(grid, safePos, out _, out row, out col);
                    }
                    else
                    {
                        row = 2 + ((i * 3) % Math.Max(3, (grid?.Rows ?? 11) - 4));
                        col = 2 + ((i * 5) % Math.Max(3, (grid?.Cols ?? 11) - 4));
                        DerbyGridCell cell = grid?.GetCell(0, row, col);
                        pos = cell != null
                            ? new Vector3(cell.WorldX, cell.WorldY + 0.35f, cell.WorldZ)
                            : _courseOrigin + new Vector3((i - 1) * 4f, 24.5f, 0f);
                    }

                    SimulatedBotState bot = CreateBotState(
                        200 + i,
                        "bot_derby_" + (i + 1),
                        ResolveNorseBotName(i),
                        DeathrunRole.DerbySkater,
                        pos,
                        maxHp: 100f);
                    InitializeBotPersonality(bot, i, count);
                    bot.DerbyTier = 0;
                    bot.DerbyRow = row;
                    bot.DerbyCol = col;
                    bot.DerbyTargetRow = row;
                    bot.DerbyTargetCol = col;
                    bot.ActionCooldownSec = 1.6f + (i * 0.55f);
                    bot.BrainCooldownSec = (0.02f * i) + ((float)BotRng.NextDouble() * 0.04f);
                    bot.PauseTimerSec = Mathf.Clamp(0.05f + ((float)BotRng.NextDouble() * 0.40f), 0.05f, 0.45f);
                    bot.MaxBombs = bal.DerbyDefaultMaxBombs;
                    bot.BlastRange = bal.DerbyDefaultBlastRange;
                    bot.BasaltCharges = 1;
                    AssignRoleOutfit(bot, DeathrunRole.DerbySkater, isEinherjar: false, variantIndex: i);
                    if (mode == DeathrunGameMode.RunicSpleef)
                    {
                        bot.WeaponHash = SafeItemHash("PickaxeIron", "Club");
                    }
                    else if (mode == DeathrunGameMode.HotPotato)
                    {
                        bot.WeaponHash = SafeItemHash("KnifeSilver", "KnifeFlint");
                    }

                    AttachPhysicalAvatar(bot);
                    ActiveBots.Add(bot);
                }
            }

            BroadcastBotSyncServer();
        }

        public static void PrepareBotForFinaleDuelServer(
            string botPeerId,
            Vector3 spawnPos,
            DeathrunFinaleMode finaleMode)
        {
            _activeFinaleMode = finaleMode;
            if (string.IsNullOrEmpty(botPeerId))
            {
                return;
            }

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState bot = ActiveBots[i];
                if (!DeathrunPeerIdHelper.AreSamePeer(bot.BotPeerId, botPeerId))
                {
                    continue;
                }

                bot.IsAlive = true;
                bot.IsFinaleDuelist = true;
                bot.Hp = finaleMode == DeathrunFinaleMode.InstagibArbalest ? 100f : 100f;
                bot.MaxHp = 100f;
                bot.Position = spawnPos;
                bot.Velocity = Vector3.zero;
                bot.IsGrappling = false;
                bot.AttackCooldownSec = 0.8f;
                AssignFinaleWeaponOutfit(bot, finaleMode);
                SyncAvatarTransform(bot);
                break;
            }

            BroadcastBotSyncServer();
        }

        public static void NotifyTrapKillByAiLoki()
        {
            if (_aiLokiBot != null && _aiLokiBot.IsAlive)
            {
                _aiLokiBot.EmoteLaughTimerSec = 2.0f;
            }
        }

        public static void NotifyTrapDodgedByRunner()
        {
            if (_aiLokiBot != null && _aiLokiBot.IsAlive && _aiLokiBot.EmoteLaughTimerSec <= 0f)
            {
                _aiLokiBot.EmoteChallengeTimerSec = 1.6f;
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

            float safeDt = Mathf.Min(dt, 0.1f);
            _simElapsedSec += safeDt;
            DeathrunBalanceData cfg = balance ?? DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();

            if (GetActiveFinaleModeCallback != null)
            {
                _activeFinaleMode = GetActiveFinaleModeCallback();
            }

            switch (_mode)
            {
                case DeathrunGameMode.LokisGauntlet:
                    if (phase == DeathrunPhase.Running)
                    {
                        TrapController.CopyStationInfos(TrapInfoScratch);
                        TickRunnerBots(safeDt, cfg);
                        if (_aiLokiEnabled)
                        {
                            TickAiLokiTrapBot(safeDt, cfg);
                        }
                    }
                    else if (phase == DeathrunPhase.FinaleDuel)
                    {
                        TickFinaleDuelBots(safeDt, _activeFinaleMode, cfg);
                    }
                    break;

                case DeathrunGameMode.DraugrSiege:
                    if (phase == DeathrunPhase.Siege)
                    {
                        TickSiegeHordeDirector(safeDt, phaseElapsedSec, cfg);
                        TickEinherjarGuards(safeDt, phase);
                    }
                    else if (phase == DeathrunPhase.Fortify || phase == DeathrunPhase.Extraction)
                    {
                        if (phase == DeathrunPhase.Fortify)
                        {
                            CurrentWaveNumber = 1;
                            _lastAnnouncedWave = 0;
                        }

                        PruneDeadSiegeZdos();
                        TickEinherjarGuards(safeDt, phase);
                    }
                    break;

                case DeathrunGameMode.KnockbackDerby:
                    if (phase == DeathrunPhase.DerbyActive)
                    {
                        TickDerbyBots(safeDt, cfg);
                    }
                    break;

                case DeathrunGameMode.RunicSpleef:
                    if (phase == DeathrunPhase.DerbyActive)
                    {
                        TickRunicSpleefBots(safeDt, cfg);
                    }
                    break;

                case DeathrunGameMode.HotPotato:
                    if (phase == DeathrunPhase.DerbyActive)
                    {
                        TickHotPotatoBots(safeDt, cfg);
                    }
                    break;
            }

            // Decay transient action flags & broadcast 12 Hz DR_BotSync
            for (int i = 0; i < ActiveBots.Count; i++)
            {
                UpdateBotActionFlags(ActiveBots[i], safeDt);
                SyncAvatarTransform(ActiveBots[i]);
            }

            _botSyncAccumSec += safeDt;
            if (_botSyncAccumSec >= BotSyncIntervalSec)
            {
                _botSyncAccumSec %= BotSyncIntervalSec;
                BroadcastBotSyncServer();
            }
        }

        // --------------------------------------------------------------------
        // Client DR_BotSync Receiver & VikingVisualCloneFactory Proxies
        // --------------------------------------------------------------------

        public static void OnBotSyncReceivedClient(List<DeathrunBotSyncEntry> bots)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            SeenClientBotIds.Clear();

            if (bots != null)
            {
                for (int i = 0; i < bots.Count; i++)
                {
                    DeathrunBotSyncEntry entry = bots[i];
                    if (entry == null)
                    {
                        continue;
                    }

                    SeenClientBotIds.Add(entry.BotId);
                    ClientSyncedBots[entry.BotId] = entry;
                }
            }

            StaleProxyIdsScratch.Clear();
            foreach (KeyValuePair<int, DeathrunBotSyncEntry> kv in ClientSyncedBots)
            {
                if (!SeenClientBotIds.Contains(kv.Key))
                {
                    StaleProxyIdsScratch.Add(kv.Key);
                }
            }

            for (int i = 0; i < StaleProxyIdsScratch.Count; i++)
            {
                int staleId = StaleProxyIdsScratch[i];
                ClientSyncedBots.Remove(staleId);
                if (ClientProxies.TryGetValue(staleId, out VikingVisualCloneFactory.VikingVisualProxy proxy))
                {
                    proxy?.Dispose();
                    ClientProxies.Remove(staleId);
                }
            }
        }

        public static void TickClient(float dt)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            foreach (KeyValuePair<int, DeathrunBotSyncEntry> kv in ClientSyncedBots)
            {
                DeathrunBotSyncEntry entry = kv.Value;
                if (entry == null)
                {
                    continue;
                }

                if (!ClientProxies.TryGetValue(entry.BotId, out VikingVisualCloneFactory.VikingVisualProxy proxy) ||
                    proxy == null ||
                    proxy.Root == null)
                {
                    proxy = VikingVisualCloneFactory.CreateProxy(entry.DisplayName, entry.Role, entry);
                    if (proxy != null)
                    {
                        ClientProxies[entry.BotId] = proxy;
                    }
                }

                if (proxy == null)
                {
                    continue;
                }

                proxy.SetActive(entry.IsAlive);
                if (!entry.IsAlive)
                {
                    continue;
                }

                proxy.ApplyEquipment(
                    entry.WeaponHash,
                    entry.ChestHash,
                    entry.LegHash,
                    entry.HelmetHash,
                    entry.CapeHash,
                    entry.ShieldHash,
                    entry.HairHash,
                    entry.BeardHash);

                proxy.ApplyPose(
                    new Vector3(entry.PosX, entry.PosY, entry.PosZ),
                    entry.YawDeg,
                    entry.Speed,
                    entry.ActionFlags,
                    dt);
            }
        }

        public static void ClearClientProxies()
        {
            ClientSyncedBots.Clear();
            SeenClientBotIds.Clear();
            foreach (KeyValuePair<int, VikingVisualCloneFactory.VikingVisualProxy> kv in ClientProxies)
            {
                kv.Value?.Dispose();
            }

            ClientProxies.Clear();
            VikingVisualCloneFactory.DisposeAll();
            if (_einherjarArrowTracerMat != null)
            {
                UnityEngine.Object.Destroy(_einherjarArrowTracerMat);
                _einherjarArrowTracerMat = null;
            }
        }

        public static void CopyBotRadarBlips(List<DeathrunRadarBlip> dest)
        {
            if (dest == null)
            {
                return;
            }

            if (ClientSyncedBots.Count > 0)
            {
                foreach (DeathrunBotSyncEntry b in ClientSyncedBots.Values)
                {
                    if (b == null || !b.IsAlive)
                    {
                        continue;
                    }

                    byte kind = b.Role == (byte)DeathrunRole.Loki
                        ? DeathrunRadarBlip.KindLoki
                        : DeathrunRadarBlip.KindBot;
                    dest.Add(new DeathrunRadarBlip(b.PosX, b.PosZ, kind));
                }

                return;
            }

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState b = ActiveBots[i];
                if (b == null || !b.IsAlive)
                {
                    continue;
                }

                byte kind = b.Role == DeathrunRole.Loki
                    ? DeathrunRadarBlip.KindLoki
                    : DeathrunRadarBlip.KindBot;
                dest.Add(new DeathrunRadarBlip(b.Position.x, b.Position.z, kind));
            }
        }

        public static void CopyLivingBotSpectatorTargets(List<(Vector3 Pos, string Label)> dest)
        {
            if (dest == null)
            {
                return;
            }

            if (ClientSyncedBots.Count > 0)
            {
                foreach (DeathrunBotSyncEntry b in ClientSyncedBots.Values)
                {
                    if (b == null || !b.IsAlive)
                    {
                        continue;
                    }

                    dest.Add((new Vector3(b.PosX, b.PosY, b.PosZ), string.IsNullOrEmpty(b.DisplayName) ? "Norse Warrior" : b.DisplayName));
                }

                return;
            }

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState b = ActiveBots[i];
                if (b == null || !b.IsAlive)
                {
                    continue;
                }

                dest.Add((b.Position, string.IsNullOrEmpty(b.DisplayName) ? "Norse Warrior" : b.DisplayName));
            }
        }

        public static void ClearBotsServer()
        {
            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState b = ActiveBots[i];
                if (b != null)
                {
                    if (b.Avatar != null && b.Avatar.gameObject != null)
                    {
                        UnityEngine.Object.Destroy(b.Avatar.gameObject);
                        b.Avatar = null;
                    }

                    if (b.VisualProxy != null)
                    {
                        UnityEngine.Object.Destroy(b.VisualProxy);
                        b.VisualProxy = null;
                    }
                }
            }

            ActiveBots.Clear();
            ResolvedSiegeApproachPortals.Clear();
            RunnerTracks.Clear();
            LokiPredictor.Reset();
            _aiLokiBot = null;
            _aiLokiEnabled = false;
            _lastAnnouncedWave = 0;
            CurrentWaveNumber = 1;

            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
                if (ZDOMan.instance != null)
                {
                    for (int i = SpawnedSiegeZdos.Count - 1; i >= 0; i--)
                    {
                        DestroyTaggedZdo(SpawnedSiegeZdos[i]);
                    }
                }

                BotSyncOutScratch.Clear();
                DeathrunRpcBus.BroadcastBotSync(BotSyncOutScratch);
            }

            SpawnedSiegeZdos.Clear();
            ClearClientProxies();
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

        internal static void ApplyHitToBotServer(SimulatedBotState bot, HitData hit)
        {
            if (bot == null || !bot.IsAlive || hit == null)
            {
                return;
            }

            float rawDmg = hit.GetTotalDamage();
            float totalDmg = (float.IsNaN(rawDmg) || float.IsInfinity(rawDmg) || rawDmg < 0f) ? 0f : rawDmg;
            bool isShoveMode = bot.IsFinaleDuelist && _activeFinaleMode == DeathrunFinaleMode.CrowbarShoveBridge;
            bool isDerbyMode = _mode == DeathrunGameMode.KnockbackDerby ||
                               _mode == DeathrunGameMode.RunicSpleef ||
                               _mode == DeathrunGameMode.HotPotato;

            if (!isShoveMode && totalDmg > 0f)
            {
                if (isDerbyMode)
                {
                    bot.Hp = Mathf.Clamp(bot.Hp - totalDmg, 15f, bot.MaxHp);
                }
                else
                {
                    bot.Hp = Mathf.Clamp(bot.Hp - totalDmg, 0f, bot.MaxHp);
                }
            }

            if (hit.m_pushForce > 0.01f)
            {
                Vector3 dir = hit.m_dir.sqrMagnitude > 0.001f ? hit.m_dir.normalized : Vector3.back;
                float mult = isDerbyMode ? 0.65f : 0.55f;
                bot.Velocity += new Vector3(
                    dir.x * hit.m_pushForce * mult,
                    Mathf.Clamp(dir.y * hit.m_pushForce * 0.45f, 1.5f, 11.0f),
                    dir.z * hit.m_pushForce * mult);
                bot.IsGrounded = false;
            }

            if (bot.Hp <= 0f)
            {
                EliminateBotServer(bot);
            }
        }

        // --------------------------------------------------------------------
        // 1. AI 2.0 Loki TrapBot (LokiTrapPredictor + Expressive Catwalk Avatar)
        // --------------------------------------------------------------------

        private static void TickAiLokiTrapBot(float dt, DeathrunBalanceData cfg)
        {
            if (_course == null || TrapInfoScratch.Count == 0)
            {
                return;
            }

            if (IsFreeRunActiveCallback != null && IsFreeRunActiveCallback())
            {
                return;
            }

            LokiRunnersScratch.Clear();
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
                    if (pos.y < DeathrunCourseManager.ActiveKillFloorY)
                    {
                        continue;
                    }

                    // Exclude Loki catwalk players across the widened 6.0m catwalk deck
                    if (Mathf.Abs(pos.x - (_courseOrigin.x + _course.LokiSpawn.X)) < 4.2f &&
                        pos.y > _courseOrigin.y + 4.5f)
                    {
                        continue;
                    }

                    string key = "p_" + p.GetPlayerID();
                    RunnerKinematicSample sample = UpdateAndBuildRunnerSample(key, pos, p.GetVelocity(), dt);
                    LokiRunnersScratch.Add(sample);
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
                if (bot != null && bot.IsAlive && bot.Role == DeathrunRole.Runner)
                {
                    RunnerKinematicSample sample = UpdateAndBuildRunnerSample(bot.BotPeerId, bot.Position, bot.Velocity, dt);
                    LokiRunnersScratch.Add(sample);
                    if (bot.Position.z > bestLeadZ)
                    {
                        bestLeadZ = bot.Position.z;
                        leadingRunner = bot.Position;
                    }
                }
            }

            if (LokiRunnersScratch.Count == 0)
            {
                return;
            }

            LokiCandidatesScratch.Clear();
            for (int i = 0; i < TrapInfoScratch.Count; i++)
            {
                TrapStationInfo info = TrapInfoScratch[i];
                LokiCandidatesScratch.Add(new TrapHazardCandidate
                {
                    TrapId = info.TrapId,
                    CenterX = info.Center.x,
                    CenterY = info.Center.y,
                    CenterZ = info.Center.z,
                    Radius = info.Radius,
                    TelegraphSec = info.TelegraphSec,
                    IsSingleUse = info.IsSingleUse,
                    CanTrigger = info.CanTrigger
                });
            }

            float trapJitter = _aiLokiBot != null ? _aiLokiBot.LokiTrapJitterSec : 0f;
            float reactionDelay = Mathf.Clamp(cfg.BotLokiReactionDelaySec + trapJitter, 0.05f, 2.0f);
            LokiTriggerDecision decision = LokiPredictor.Evaluate(
                LokiCandidatesScratch,
                LokiRunnersScratch,
                reactionDelay,
                _simElapsedSec);

            bool hasDecisionTrap = false;
            TrapStationInfo decisionTrapInfo = default;
            if (decision.ShouldTrigger && !string.IsNullOrEmpty(decision.TrapId))
            {
                for (int i = 0; i < TrapInfoScratch.Count; i++)
                {
                    if (string.Equals(TrapInfoScratch[i].TrapId, decision.TrapId, StringComparison.OrdinalIgnoreCase))
                    {
                        decisionTrapInfo = TrapInfoScratch[i];
                        hasDecisionTrap = true;
                        break;
                    }
                }
            }

            // Expressive catwalk Loki avatar accelerates/decelerates smoothly along Loki's widened 6.0m sprint highway
            // (10.95f centerline, clamped to [10.35f, 11.55f]), sprint-surges (1.25x) to urgent levers, and must reach <= 3.8m before pulling!
            if (_aiLokiBot != null && _aiLokiBot.IsAlive)
            {
                bool isBuiltInGauntlet = DeathrunConstants.IsBuiltInGauntletCourse(_course.CourseName);
                _aiLokiBot.LokiPacingPhase += dt * 1.15f;
                float parapetPacingX = Mathf.Sin(_aiLokiBot.LokiPacingPhase) * 0.40f;
                float builtInLaneX = Mathf.Clamp(
                    DeathrunConstants.LokiWalkwayLaneX + parapetPacingX,
                    10.35f,
                    11.55f);
                float catwalkX = _courseOrigin.x + (isBuiltInGauntlet
                    ? builtInLaneX
                    : _course.LokiSpawn.X);
                float targetZ = leadingRunner.z;
                Vector3 leverTargetPos = new Vector3(
                    _courseOrigin.x + (isBuiltInGauntlet ? DeathrunConstants.UnifiedLokiPedestalX : _course.LokiSpawn.X),
                    _courseOrigin.y + _course.LokiSpawn.Y,
                    leadingRunner.z);

                if (hasDecisionTrap)
                {
                    targetZ = decisionTrapInfo.LeverPos.z;
                    leverTargetPos = decisionTrapInfo.LeverPos;
                }
                else
                {
                    int stagingIdx = LokiTrapPredictor.SelectStagingTrapIndex(LokiCandidatesScratch, leadingRunner.z);
                    if (stagingIdx >= 0 && stagingIdx < TrapInfoScratch.Count)
                    {
                        TrapStationInfo stageInfo = TrapInfoScratch[stagingIdx];
                        targetZ = stageInfo.LeverPos.z;
                        leverTargetPos = stageInfo.LeverPos;
                    }
                }

                Vector3 probeTarget = new Vector3(catwalkX, _aiLokiBot.Position.y, targetZ);
                float snappedY = HasGroundAt(_aiLokiBot, probeTarget, out float deckY)
                    ? deckY
                    : (_courseOrigin.y + _course.LokiSpawn.Y);
                Vector3 targetCatwalk = new Vector3(catwalkX, snappedY, targetZ);

                float urgencySurge = hasDecisionTrap ? 1.25f : 1.0f;
                float maxSpeed = 7.5f * Mathf.Clamp(cfg.LokiCatwalkSpeedMultiplier, 1.0f, 3.0f) * urgencySurge;
                Vector3 toCatwalk = targetCatwalk - _aiLokiBot.Position;
                toCatwalk.y = 0f;
                float distToCatwalk = toCatwalk.magnitude;
                float desiredSpd = distToCatwalk > 0.12f ? Mathf.Min(maxSpeed, distToCatwalk * 5.2f) : 0f;
                Vector3 desiredVel = distToCatwalk > 0.05f ? (toCatwalk / distToCatwalk) * desiredSpd : Vector3.zero;
                Vector3 curVelH = new Vector3(_aiLokiBot.Velocity.x, 0f, _aiLokiBot.Velocity.z);
                curVelH = Vector3.MoveTowards(curVelH, desiredVel, 24.0f * dt);
                _aiLokiBot.Velocity.x = curVelH.x;
                _aiLokiBot.Velocity.z = curVelH.z;

                float nextY = Mathf.MoveTowards(_aiLokiBot.Position.y, snappedY, 14.0f * dt);
                _aiLokiBot.Position = new Vector3(
                    _aiLokiBot.Position.x + (curVelH.x * dt),
                    nextY,
                    _aiLokiBot.Position.z + (curVelH.z * dt));
                _aiLokiBot.Speed = curVelH.magnitude;

                if (_aiLokiBot.InteractFlagTimerSec > 0f || hasDecisionTrap)
                {
                    Vector3 facePedestal = leverTargetPos - _aiLokiBot.Position;
                    facePedestal.y = 0f;
                    if (facePedestal.sqrMagnitude > 0.005f)
                    {
                        UpdateYawSmooth(_aiLokiBot, facePedestal, dt, 480f);
                    }
                    else
                    {
                        _aiLokiBot.YawDeg = Mathf.MoveTowardsAngle(_aiLokiBot.YawDeg, 90f, 480f * dt);
                    }
                }
                else
                {
                    Vector3 lookAtRunner = leadingRunner - _aiLokiBot.Position;
                    lookAtRunner.y = 0f;
                    if (lookAtRunner.sqrMagnitude > 0.01f)
                    {
                        UpdateYawSmooth(_aiLokiBot, lookAtRunner, dt, 360f);
                    }
                }
            }

            bool lokiWithinLeverReach = _aiLokiBot == null ||
                                        !hasDecisionTrap ||
                                        Mathf.Abs(_aiLokiBot.Position.z - decisionTrapInfo.LeverPos.z) <= 3.8f;

            if (decision.ShouldTrigger && !string.IsNullOrEmpty(decision.TrapId) && lokiWithinLeverReach)
            {
                if (TryTriggerTrapCallback != null && TryTriggerTrapCallback(decision.TrapId))
                {
                    if (_aiLokiBot != null)
                    {
                        _aiLokiBot.InteractFlagTimerSec = 0.65f;
                        _aiLokiBot.LokiTrapJitterSec = (float)((BotRng.NextDouble() * 0.16) - 0.08);
                        if (hasDecisionTrap)
                        {
                            Vector3 toLever = decisionTrapInfo.LeverPos - _aiLokiBot.Position;
                            toLever.y = 0f;
                            if (toLever.sqrMagnitude > 0.005f)
                            {
                                UpdateYawSmooth(_aiLokiBot, toLever, dt, 540f);
                            }
                            else
                            {
                                _aiLokiBot.YawDeg = 90f;
                            }
                        }
                        else
                        {
                            _aiLokiBot.YawDeg = 90f;
                        }
                    }

                    if (hasDecisionTrap)
                    {
                        TrapController.TriggerPedestalThrowForTrap(decisionTrapInfo.TrapIndex);
                    }
                }
            }
            else if (decision.HeldForAntiBait && _aiLokiBot != null && _aiLokiBot.EmoteChallengeTimerSec <= 0f)
            {
                _aiLokiBot.EmoteChallengeTimerSec = 1.2f;
            }
        }

        private static RunnerKinematicSample UpdateAndBuildRunnerSample(
            string key,
            Vector3 pos,
            Vector3 rawVel,
            float dt)
        {
            if (!RunnerTracks.TryGetValue(key, out RunnerKinematicsTrack track))
            {
                track = new RunnerKinematicsTrack
                {
                    LastPos = pos,
                    SmoothedVel = rawVel,
                    CurrentSpeed = rawVel.magnitude,
                    PrevSpeed = rawVel.magnitude,
                    LastSpeedSampleSec = _simElapsedSec,
                    Initialized = true
                };
                RunnerTracks[key] = track;
            }
            else
            {
                Vector3 derivedVel = dt > 0.001f ? (pos - track.LastPos) / dt : rawVel;
                Vector3 measuredVel = rawVel.sqrMagnitude > 0.01f ? rawVel : derivedVel;
                track.SmoothedVel = Vector3.Lerp(track.SmoothedVel, measuredVel, Mathf.Clamp01(dt * 10f));
                track.LastPos = pos;

                float curSpeed = new Vector2(track.SmoothedVel.x, track.SmoothedVel.z).magnitude;
                if ((_simElapsedSec - track.LastSpeedSampleSec) >= 0.35f)
                {
                    track.PrevSpeed = track.CurrentSpeed;
                    track.LastSpeedSampleSec = _simElapsedSec;
                }
                else if (curSpeed > track.PrevSpeed)
                {
                    track.PrevSpeed = curSpeed;
                }

                track.CurrentSpeed = curSpeed;
            }

            return new RunnerKinematicSample
            {
                Id = key,
                PosX = pos.x,
                PosY = pos.y,
                PosZ = pos.z,
                VelX = track.SmoothedVel.x,
                VelY = track.SmoothedVel.y,
                VelZ = track.SmoothedVel.z,
                PrevSpeed = track.PrevSpeed,
                CurrentSpeed = track.CurrentSpeed,
                IsAlive = true
            };
        }

        // --------------------------------------------------------------------
        // 2. AI 2.0 Physical Destructible Runner Bots
        // --------------------------------------------------------------------

        private static void TickRunnerBots(float dt, DeathrunBalanceData cfg)
        {
            if (_course == null || _course.Waypoints == null || _course.Waypoints.Count == 0)
            {
                return;
            }

            Vector3 portalWorld = ToWorld(_course.PortalOffset);

            int totalRunners = 0;
            for (int r = 0; r < ActiveBots.Count; r++)
            {
                if (ActiveBots[r] != null && ActiveBots[r].Role == DeathrunRole.Runner)
                {
                    totalRunners++;
                }
            }

            int runnerIdx = -1;
            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState bot = ActiveBots[i];
                if (bot == null || bot.Role != DeathrunRole.Runner)
                {
                    continue;
                }

                runnerIdx++;
                if (!bot.IsAlive)
                {
                    continue;
                }

                if (bot.GrappleCooldownSec > 0f) bot.GrappleCooldownSec = Mathf.Max(0f, bot.GrappleCooldownSec - dt);
                if (bot.BasaltCooldownSec > 0f) bot.BasaltCooldownSec = Mathf.Max(0f, bot.BasaltCooldownSec - dt);
                if (bot.TrapResumeDelaySec > 0f) bot.TrapResumeDelaySec = Mathf.Max(0f, bot.TrapResumeDelaySec - dt);
                if (bot.BaitCooldownSec > 0f) bot.BaitCooldownSec = Mathf.Max(0f, bot.BaitCooldownSec - dt);
                if (bot.BaitHoldTimerSec > 0f) bot.BaitHoldTimerSec = Mathf.Max(0f, bot.BaitHoldTimerSec - dt);
                if (bot.SprintHopCooldownSec > 0f) bot.SprintHopCooldownSec = Mathf.Max(0f, bot.SprintHopCooldownSec - dt);

                if (bot.Position.y < DeathrunCourseManager.ActiveKillFloorY)
                {
                    EliminateBotServer(bot);
                    continue;
                }

                // Active GrapplingPoint pendulum swing arc
                if (bot.IsGrappling)
                {
                    bot.GrappleProgress += dt / 0.85f;
                    float t = Mathf.Clamp01(bot.GrappleProgress);
                    Vector3 flat = Vector3.Lerp(bot.GrappleStart, bot.GrappleEnd, t);
                    float arc = Mathf.Sin(t * Mathf.PI) * Mathf.Max(1.8f, bot.GrappleApexY - flat.y);
                    Vector3 prev = bot.Position;
                    bot.Position = new Vector3(flat.x, flat.y + arc, flat.z);
                    bot.Velocity = dt > 0.001f ? (bot.Position - prev) / dt : Vector3.zero;
                    bot.Speed = new Vector2(bot.Velocity.x, bot.Velocity.z).magnitude;
                    bot.IsGrounded = false;
                    UpdateYawSmooth(bot, bot.GrappleEnd - bot.GrappleStart, dt, 420f);

                    if (t >= 1f)
                    {
                        bot.IsGrappling = false;
                        bot.GrappleCooldownSec = 2.0f;
                    }

                    continue;
                }

                // Probe viaduct deck half-width (+/-2.4m) to assign safe lateral lane + subtle organic micro-weave (+/-0.18m)
                bool wideLeft = HasGroundAt(bot, new Vector3(_courseOrigin.x - 2.4f, bot.Position.y, bot.Position.z), out _);
                bool wideRight = HasGroundAt(bot, new Vector3(_courseOrigin.x + 2.4f, bot.Position.y, bot.Position.z), out _);
                float deckHalfWidth = (wideLeft && wideRight) ? 3.0f : 2.0f;
                float safeHalfWidth = Mathf.Max(0.4f, deckHalfWidth - 0.68f);
                float targetBaseLaneX = DeathrunBotNavMath.ComputeViaductLaneOffsetX(runnerIdx, Math.Max(1, totalRunners), deckHalfWidth);
                bot.BaseLaneOffsetX = Mathf.MoveTowards(bot.BaseLaneOffsetX, targetBaseLaneX, 2.5f * dt);

                bot.WeavePhase += dt * bot.WeaveFreq;
                float weaveOffset = Mathf.Sin(bot.WeavePhase) * 0.18f;
                bot.ActiveLaneOffsetX = Mathf.Clamp(bot.BaseLaneOffsetX + weaveOffset, -safeHalfWidth, safeHalfWidth);

                bool targetingWaypoint = bot.WaypointIndex < _course.Waypoints.Count;
                Vector3 rawTarget = targetingWaypoint
                    ? ToWorld(_course.Waypoints[bot.WaypointIndex])
                    : portalWorld;

                Vector3 target = targetingWaypoint
                    ? new Vector3(rawTarget.x + bot.ActiveLaneOffsetX, rawTarget.y, rawTarget.z)
                    : portalWorld;

                Vector3 toTarget = target - bot.Position;
                Vector3 flatDir = new Vector3(toTarget.x, 0f, toTarget.z);
                float flatDist = flatDir.magnitude;
                if (flatDist > 0.05f)
                {
                    flatDir /= flatDist;
                }

                // Validate lane offset near target if deck narrows unexpectedly
                if (targetingWaypoint && flatDist <= 6.0f &&
                    !HasGroundAt(bot, target, out _) &&
                    HasGroundAt(bot, rawTarget, out _))
                {
                    target = rawTarget;
                    toTarget = target - bot.Position;
                    flatDir = new Vector3(toTarget.x, 0f, toTarget.z);
                    flatDist = flatDir.magnitude;
                    if (flatDist > 0.05f)
                    {
                        flatDir /= flatDist;
                    }
                }

                bool shouldHaltForTrap = ShouldHaltForTelegraphedTrap(bot.Position, flatDir, bot.CautionBufferMeters);
                if (shouldHaltForTrap)
                {
                    bot.WasHaltedForTrap = true;
                }
                else if (bot.WasHaltedForTrap)
                {
                    // Stagger acceleration after trap completes firing so waiting runners never resume in lockstep
                    bot.WasHaltedForTrap = false;
                    bot.TrapResumeDelaySec = bot.ReactionJitterSec;
                }

                // 25% trap-edge bait feints (0.25..0.48s pause / cautious step-back before ready traps)
                if (!shouldHaltForTrap &&
                    bot.BaitCooldownSec <= 0f &&
                    bot.BaitHoldTimerSec <= 0f &&
                    bot.IsGrounded &&
                    IsApproachingReadyTrapEdge(bot.Position, flatDir, bot.CautionBufferMeters))
                {
                    if (BotRng.NextDouble() < 0.25)
                    {
                        bot.BaitHoldTimerSec = 0.25f + ((float)BotRng.NextDouble() * 0.23f);
                        bot.BaitCooldownSec = 3.2f;
                    }
                    else
                    {
                        bot.BaitCooldownSec = 1.6f;
                    }
                }

                if (bot.PauseTimerSec > 0f)
                {
                    bot.PauseTimerSec = Mathf.Max(0f, bot.PauseTimerSec - dt);
                }

                // Chasm / dropped drawbridge detection ahead: try Grapple swing or BombLava Basalt recovery
                bool floorAhead = HasGroundAt(bot, bot.Position + (flatDir * 2.4f), out _);
                if (!floorAhead && bot.IsGrounded)
                {
                    if (TryBeginGrappleSwing(bot, target, flatDir))
                    {
                        continue;
                    }

                    if (bot.BasaltCharges > 0 && bot.BasaltCooldownSec <= 0f)
                    {
                        Vector3 padPos = bot.Position + (flatDir * 2.6f) + new Vector3(0f, -0.35f, 0f);
                        if (DeathrunMovementAndGadgets.TrySpawnBasaltPadServer(padPos, cfg.BasaltPadLifetimeSec))
                        {
                            bot.BasaltCharges--;
                            bot.BasaltCooldownSec = 3.0f;
                            bot.BombThrowFlagTimerSec = 0.45f;
                            bot.Velocity.y = 6.2f;
                            bot.IsGrounded = false;
                        }
                    }
                }

                bool inIceZone = IsInsideCourseIceZone(bot.Position);
                bool baitFeinting = bot.BaitHoldTimerSec > 0f;
                bool halted = shouldHaltForTrap || bot.PauseTimerSec > 0f || bot.TrapResumeDelaySec > 0f;
                Vector3 moveHeading = Vector3.zero;
                if (halted || baitFeinting)
                {
                    ResetStuckTracking(bot);
                }
                else
                {
                    moveHeading = ApplyObstacleAndUnwedgeSteer(bot, flatDir, dt, allowProgressTracking: true);

                    // Personal separation (>= 1.25m) & predictive overtaking validated against viaduct edges
                    PopulateRunnerNeighbors(bot);
                    if (NeighborKinematicsScratch.Count > 0 && moveHeading.sqrMagnitude > 0.001f)
                    {
                        DeathrunBotNavMath.ComputePersonalSeparationAndOvertakeSteer(
                            bot.Position.x,
                            bot.Position.z,
                            bot.Velocity.x,
                            bot.Velocity.z,
                            moveHeading.x,
                            moveHeading.z,
                            bot.BotId,
                            NeighborKinematicsScratch,
                            out float sepX,
                            out float sepZ,
                            minSeparationMeters: 1.25f,
                            overtakeConeMeters: 3.8f);

                        Vector3 candidateHeading = new Vector3(sepX, 0f, sepZ);
                        if (candidateHeading.sqrMagnitude > 0.001f)
                        {
                            Vector3 edgeProbe = bot.Position + (candidateHeading * 1.15f);
                            bool safeFromEdge = HasGroundAt(bot, edgeProbe, out _) &&
                                                Mathf.Abs(edgeProbe.x - _courseOrigin.x) <= (safeHalfWidth + 0.35f);
                            if (safeFromEdge)
                            {
                                moveHeading = candidateHeading;
                            }
                        }
                    }
                }

                // Occasional human-like sprint-hops on clear straightaways
                if (!halted && !baitFeinting && bot.IsGrounded && !inIceZone &&
                    bot.SprintHopCooldownSec <= 0f && floorAhead &&
                    moveHeading.sqrMagnitude > 0.01f &&
                    HasGroundAt(bot, bot.Position + (moveHeading * 4.2f), out _) &&
                    !IsNearAnyTrap(bot.Position, 5.0f))
                {
                    bot.SprintHopCooldownSec = 3.5f + ((float)BotRng.NextDouble() * 3.5f);
                    if (BotRng.NextDouble() < 0.30)
                    {
                        bot.Velocity.y = 5.4f;
                        bot.IsGrounded = false;
                    }
                }

                float runnerSpeed = RunnerBotBaseSpeed * bot.SpeedMultiplier;
                Vector3 desiredHorizVel;
                if (halted)
                {
                    desiredHorizVel = Vector3.zero;
                }
                else if (baitFeinting)
                {
                    Vector3 backProbe = bot.Position - (flatDir * 1.0f);
                    desiredHorizVel = HasGroundAt(bot, backProbe, out _) ? (-flatDir * 1.35f) : Vector3.zero;
                }
                else
                {
                    desiredHorizVel = moveHeading * (inIceZone ? runnerSpeed * 1.18f : runnerSpeed);
                }

                float accel = inIceZone ? 7.5f : 26.0f;
                Vector3 curHoriz = new Vector3(bot.Velocity.x, 0f, bot.Velocity.z);
                curHoriz = Vector3.MoveTowards(curHoriz, desiredHorizVel, accel * dt);

                bot.Velocity.x = curHoriz.x;
                bot.Velocity.z = curHoriz.z;

                IntegrateGravityAndGround(bot, dt);

                if (baitFeinting && flatDir.sqrMagnitude > 0.01f)
                {
                    UpdateYawSmooth(bot, flatDir, dt, 420f);
                }
                else if (moveHeading.sqrMagnitude > 0.01f && !halted)
                {
                    Vector3 lookDir = moveHeading;
                    if (targetingWaypoint && flatDist <= 4.5f && (bot.WaypointIndex + 1) < _course.Waypoints.Count)
                    {
                        Vector3 nextWp = ToWorld(_course.Waypoints[bot.WaypointIndex + 1]);
                        Vector3 toNext = new Vector3((nextWp.x + bot.ActiveLaneOffsetX) - bot.Position.x, 0f, nextWp.z - bot.Position.z);
                        if (toNext.sqrMagnitude > 0.05f)
                        {
                            lookDir = (moveHeading * 0.72f) + (toNext.normalized * 0.28f);
                        }
                    }

                    UpdateYawSmooth(bot, lookDir, dt, 420f);
                }

                // Lane-friendly Waypoint / Portal progression (outer lanes |X| <= 1.75m advance cleanly along Z)
                float dxRaw = Mathf.Abs(bot.Position.x - rawTarget.x);
                float dzRaw = Mathf.Abs(bot.Position.z - rawTarget.z);
                float reachDistSq = (bot.Position.x - target.x) * (bot.Position.x - target.x) +
                                    (bot.Position.z - target.z) * (bot.Position.z - target.z);
                bool reachedTarget = Mathf.Abs(bot.Position.y - rawTarget.y) <= 3.5f &&
                                     (reachDistSq <= 1.35f * 1.35f ||
                                      (dxRaw <= 1.75f && dzRaw <= (targetingWaypoint ? 1.25f : 1.55f)));

                if (reachedTarget)
                {
                    if (targetingWaypoint)
                    {
                        bot.WaypointIndex++;
                    }
                    else
                    {
                        OnRunnerBotReachedPortal?.Invoke(bot.BotPeerId);
                        break;
                    }
                }
            }
        }

        private static bool ShouldHaltForTelegraphedTrap(Vector3 botPos, Vector3 moveDir, float cautionBufferMeters)
        {
            if (moveDir.sqrMagnitude < 0.01f)
            {
                return false;
            }

            float caution = cautionBufferMeters > 0.2f ? cautionBufferMeters : TrapCautionBufferMeters;
            for (int i = 0; i < TrapInfoScratch.Count; i++)
            {
                TrapStationInfo info = TrapInfoScratch[i];
                if (!info.IsTelegraphing && !info.IsActive)
                {
                    continue;
                }

                Vector3 toTrap = info.Center - botPos;
                toTrap.y = 0f;
                float dist = toTrap.magnitude;
                float stopOuter = info.Radius + caution;
                float alreadyInside = info.Radius + 0.35f;

                if (dist <= stopOuter && dist >= alreadyInside)
                {
                    float aheadDot = Vector3.Dot(moveDir, toTrap / Mathf.Max(0.01f, dist));
                    if (aheadDot > 0.35f)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsApproachingReadyTrapEdge(Vector3 botPos, Vector3 moveDir, float cautionBufferMeters)
        {
            if (moveDir.sqrMagnitude < 0.01f)
            {
                return false;
            }

            for (int i = 0; i < TrapInfoScratch.Count; i++)
            {
                TrapStationInfo info = TrapInfoScratch[i];
                if (!info.CanTrigger || info.IsTelegraphing || info.IsActive)
                {
                    continue;
                }

                Vector3 toTrap = info.Center - botPos;
                toTrap.y = 0f;
                float dist = toTrap.magnitude;
                float baitZoneCenter = info.Radius + cautionBufferMeters;
                if (dist >= (baitZoneCenter - 0.55f) && dist <= (baitZoneCenter + 0.55f))
                {
                    float aheadDot = Vector3.Dot(moveDir, toTrap / Mathf.Max(0.01f, dist));
                    if (aheadDot > 0.45f)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsNearAnyTrap(Vector3 botPos, float marginMeters)
        {
            for (int i = 0; i < TrapInfoScratch.Count; i++)
            {
                TrapStationInfo info = TrapInfoScratch[i];
                Vector3 delta = info.Center - botPos;
                delta.y = 0f;
                float limit = info.Radius + marginMeters;
                if (delta.sqrMagnitude <= (limit * limit))
                {
                    return true;
                }
            }

            return false;
        }

        private static void PopulateRunnerNeighbors(SimulatedBotState self)
        {
            NeighborKinematicsScratch.Clear();
            float maxDistSq = 8.0f * 8.0f;

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState other = ActiveBots[i];
                if (other == null || !other.IsAlive || other == self || other.Role != DeathrunRole.Runner)
                {
                    continue;
                }

                if (Mathf.Abs(other.Position.y - self.Position.y) > 3.5f)
                {
                    continue;
                }

                float dx = other.Position.x - self.Position.x;
                float dz = other.Position.z - self.Position.z;
                if (((dx * dx) + (dz * dz)) <= maxDistSq)
                {
                    NeighborKinematicsScratch.Add((other.Position.x, other.Position.z, other.Velocity.x, other.Velocity.z));
                }
            }

            List<Player> players = Player.GetAllPlayers();
            Func<string, DeathrunRole> roleResolver = DeathrunCombatFirewall.ResolvePlayerRole;
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p == null || p.IsDead())
                    {
                        continue;
                    }

                    if (roleResolver != null)
                    {
                        string pid = DeathrunCombatFirewall.ResolveNormalizedPeerId(p);
                        DeathrunRole role = roleResolver(pid);
                        if (role == DeathrunRole.Spectator || role == DeathrunRole.Loki)
                        {
                            continue;
                        }
                    }

                    Vector3 pos = p.transform.position;
                    if (Mathf.Abs(pos.y - self.Position.y) > 3.5f)
                    {
                        continue;
                    }

                    float dx = pos.x - self.Position.x;
                    float dz = pos.z - self.Position.z;
                    if (((dx * dx) + (dz * dz)) <= maxDistSq)
                    {
                        Vector3 vel = p.GetVelocity();
                        NeighborKinematicsScratch.Add((pos.x, pos.z, vel.x, vel.z));
                    }
                }
            }
        }

        private static bool TryBeginGrappleSwing(SimulatedBotState bot, Vector3 waypointTarget, Vector3 moveDir)
        {
            if (bot.GrappleCooldownSec > 0f)
            {
                return false;
            }

            IReadOnlyList<GrapplingPoint> anchors = DeathrunCourseManager.ActiveGrapples;
            if (anchors == null || anchors.Count == 0)
            {
                return false;
            }

            GrapplingPoint best = null;
            float bestDistSq = float.MaxValue;

            for (int i = 0; i < anchors.Count; i++)
            {
                GrapplingPoint gp = anchors[i];
                if (gp == null)
                {
                    continue;
                }

                Vector3 anchorPos = gp.m_attachPoint != null ? gp.m_attachPoint.position : gp.transform.position;
                Vector3 toAnchor = anchorPos - bot.Position;
                float maxRange = gp.m_maxLength > 1f ? gp.m_maxLength : 24f;
                float distSq = toAnchor.sqrMagnitude;
                if (distSq > maxRange * maxRange || distSq < 2.25f)
                {
                    continue;
                }

                Vector3 flatToAnchor = new Vector3(toAnchor.x, 0f, toAnchor.z);
                if (flatToAnchor.sqrMagnitude > 0.1f && Vector3.Dot(moveDir, flatToAnchor.normalized) > 0.25f)
                {
                    if (distSq < bestDistSq)
                    {
                        bestDistSq = distSq;
                        best = gp;
                    }
                }
            }

            if (best == null)
            {
                return false;
            }

            Vector3 anchor = best.m_attachPoint != null ? best.m_attachPoint.position : best.transform.position;
            Vector3 landing = waypointTarget;
            Vector3 toLanding = landing - bot.Position;
            if (toLanding.magnitude > 16f)
            {
                landing = bot.Position + (moveDir * 12f);
                landing.y = bot.Position.y;
                landing.x = _courseOrigin.x + bot.ActiveLaneOffsetX;
            }

            bot.IsGrappling = true;
            bot.GrappleStart = bot.Position;
            bot.GrappleEnd = landing;
            bot.GrappleApexY = Mathf.Max(anchor.y - 1.5f, Mathf.Max(bot.Position.y, landing.y) + 2.4f);
            bot.GrappleProgress = 0f;
            return true;
        }

        // --------------------------------------------------------------------
        // 3. Active AI Duelist Combat Across ALL 5 DeathrunFinaleModes
        // --------------------------------------------------------------------

        private static void TickFinaleDuelBots(float dt, DeathrunFinaleMode finaleMode, DeathrunBalanceData cfg)
        {
            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState bot = ActiveBots[i];
                if (bot == null || !bot.IsAlive || !bot.IsFinaleDuelist)
                {
                    continue;
                }

                if (bot.Position.y < DeathrunCourseManager.ActiveKillFloorY)
                {
                    EliminateBotServer(bot);
                    continue;
                }

                if (bot.AttackCooldownSec > 0f)
                {
                    bot.AttackCooldownSec = Mathf.Max(0f, bot.AttackCooldownSec - dt);
                }

                bot.DuelStrafePhase += dt * 2.2f;

                Player targetPlayer = FindNearestAliveHumanOpponent(bot.Position);
                SimulatedBotState targetBot = targetPlayer == null ? FindNearestAliveDuelistBotOpponent(bot) : null;
                if (targetPlayer == null && targetBot == null)
                {
                    IntegrateGravityAndGround(bot, dt);
                    continue;
                }

                Vector3 targetPos = targetPlayer != null ? targetPlayer.transform.position : targetBot.Position;
                Vector3 targetVel = targetPlayer != null ? targetPlayer.GetVelocity() : targetBot.Velocity;
                Vector3 toTarget = targetPos - bot.Position;
                Vector3 flatDir = new Vector3(toTarget.x, 0f, toTarget.z);
                float flatDist = flatDir.magnitude;
                if (flatDist > 0.01f)
                {
                    flatDir /= flatDist;
                }

                Vector3 right = new Vector3(flatDir.z, 0f, -flatDir.x);
                UpdateYawSmooth(bot, flatDir, dt, 480f);

                Vector3 desiredVel = Vector3.zero;

                switch (finaleMode)
                {
                    case DeathrunFinaleMode.CrowbarShoveBridge:
                    {
                        float centerOffsetX = bot.Position.x - _courseOrigin.x;
                        Vector3 centerPull = new Vector3(-Mathf.Clamp(centerOffsetX, -1.5f, 1.5f) * 2.5f, 0f, 0f);
                        desiredVel = (flatDir * 6.4f) + centerPull;

                        if (flatDist <= 3.0f && bot.AttackCooldownSec <= 0f)
                        {
                            bot.AttackCooldownSec = JitterCooldown(1.25f);
                            bot.AttackFlagTimerSec = 0.45f;
                            Vector3 shoveDir = (flatDir + new Vector3(0f, 0.35f, 0f)).normalized;
                            float force = 16.0f * Mathf.Clamp(cfg.CrowbarShoveMultiplier, 0.5f, 8.0f);
                            if (targetPlayer != null)
                            {
                                ApplyBotPushToHuman(targetPlayer, shoveDir * force, stunSec: 0.35f);
                            }
                            else
                            {
                                ApplyBotDamageAndPushToBot(targetBot, 0f, shoveDir * force);
                            }
                        }
                        break;
                    }

                    case DeathrunFinaleMode.CatapultBasketDuel:
                    {
                        desiredVel = right * (Mathf.Sin(bot.DuelStrafePhase) * 4.2f);
                        if (bot.AttackCooldownSec <= 0f && flatDist <= 42f)
                        {
                            bot.AttackCooldownSec = JitterCooldown(2.6f);
                            bot.BombThrowFlagTimerSec = 0.45f;
                            bot.AttackFlagTimerSec = 0.45f;
                            Vector3 leadPos = targetPos + (targetVel * 0.65f);
                            if (Vector3.Distance(leadPos, targetPos) <= 4.5f)
                            {
                                Vector3 blastDir = (targetPos - bot.Position).normalized;
                                blastDir.y = 0.55f;
                                blastDir.Normalize();
                                if (targetPlayer != null)
                                {
                                    ApplyBotDamageAndPushToHuman(targetPlayer, 35f, blastDir * 22f, isPierce: false);
                                }
                                else
                                {
                                    ApplyBotDamageAndPushToBot(targetBot, 35f, blastDir * 22f);
                                }
                            }
                        }
                        break;
                    }

                    case DeathrunFinaleMode.InstagibArbalest:
                    {
                        float strafeSign = Mathf.Sin(bot.DuelStrafePhase * 0.9f) >= 0f ? 1f : -1f;
                        desiredVel = (right * strafeSign * 4.8f) + (flatDist > 16f ? flatDir * 3.0f : Vector3.zero);
                        if (bot.AttackCooldownSec <= 0f && flatDist <= 30f)
                        {
                            bot.AttackCooldownSec = JitterCooldown(1.65f);
                            bot.AttackFlagTimerSec = 0.45f;
                            Vector3 eye = bot.Position + Vector3.up * 1.4f;
                            Vector3 targetChest = targetPos + Vector3.up * 1.1f;
                            if (!Physics.Linecast(eye, targetChest))
                            {
                                // Probabilistic aim accuracy so human players can out-peek
                                if (BotRng.NextDouble() < 0.52)
                                {
                                    if (targetPlayer != null)
                                    {
                                        ApplyBotDamageAndPushToHuman(targetPlayer, 999f, flatDir * 8f, isPierce: true);
                                    }
                                    else
                                    {
                                        ApplyBotDamageAndPushToBot(targetBot, 999f, flatDir * 8f);
                                    }
                                }
                            }
                        }
                        break;
                    }

                    case DeathrunFinaleMode.AsksvinSkyJoust:
                    {
                        float joustSpeed = 12.2f;
                        desiredVel = (flatDir * joustSpeed) + (right * Mathf.Sin(bot.DuelStrafePhase * 1.4f) * 2.5f);
                        if (flatDist <= 3.6f && bot.AttackCooldownSec <= 0f)
                        {
                            bot.AttackCooldownSec = JitterCooldown(1.5f);
                            bot.AttackFlagTimerSec = 0.5f;
                            bot.BombThrowFlagTimerSec = 0.4f;
                            Vector3 slamDir = (flatDir + new Vector3(0f, 0.45f, 0f)).normalized;
                            float force = 15.0f * Mathf.Clamp(cfg.AsksvinChargeKnockbackMultiplier, 0.5f, 8.0f);
                            if (targetPlayer != null)
                            {
                                ApplyBotDamageAndPushToHuman(targetPlayer, 22f, slamDir * force, isPierce: false);
                            }
                            else
                            {
                                ApplyBotDamageAndPushToBot(targetBot, 22f, slamDir * force);
                            }
                        }
                        break;
                    }

                    case DeathrunFinaleMode.VikingKnifePit:
                    default:
                    {
                        float strafe = Mathf.Sin(bot.DuelStrafePhase * 1.6f) * 4.5f;
                        float approach = flatDist > 2.0f ? 6.8f : -1.5f;
                        desiredVel = (flatDir * approach) + (right * strafe);

                        if (flatDist <= 2.4f && bot.AttackCooldownSec <= 0f)
                        {
                            bot.AttackCooldownSec = JitterCooldown(1.05f);
                            bot.AttackFlagTimerSec = 0.4f;
                            if (targetPlayer != null)
                            {
                                ApplyBotDamageAndPushToHuman(targetPlayer, 24f, flatDir * 4.5f, isPierce: false);
                            }
                            else
                            {
                                ApplyBotDamageAndPushToBot(targetBot, 24f, flatDir * 4.5f);
                            }
                        }
                        break;
                    }
                }

                // Enforce >= 1.20m opponent contact spacing so duelists never clip through each other
                if (flatDist < 1.20f)
                {
                    Vector3 pushAway = flatDir.sqrMagnitude > 0.001f ? -flatDir : Vector3.back;
                    float sepStrafe = (bot.BotId % 2 == 0) ? 2.2f : -2.2f;
                    desiredVel = (pushAway * 4.2f) + (right * sepStrafe);
                }

                Vector3 curH = new Vector3(bot.Velocity.x, 0f, bot.Velocity.z);
                curH = Vector3.MoveTowards(curH, desiredVel, 22f * dt);
                bot.Velocity.x = curH.x;
                bot.Velocity.z = curH.z;
                IntegrateGravityAndGround(bot, dt);
            }
        }

        // --------------------------------------------------------------------
        // 4. DR-3 Siege Horde Director (MonsterAI + KillFloorY Void Pruning)
        //    & AI 2.0 Solo Einherjar Hearth-Guards
        // --------------------------------------------------------------------

        private static bool ShouldUseDryLandSiegeApproachPortals()
        {
            DeathrunPlacementKind kind = DeathrunCourseManager.ActivePlacementKind;
            return DeathrunCourseManager.IsOpenWorldSiegeActive ||
                   kind == DeathrunPlacementKind.OpenWorldHere ||
                   kind == DeathrunPlacementKind.GroundedLand;
        }

        private static void RefreshResolvedSiegeApproachPortals()
        {
            ResolvedSiegeApproachPortals.Clear();
            if (!ShouldUseDryLandSiegeApproachPortals())
            {
                return;
            }

            IReadOnlyList<Vector3> cached = DeathrunCourseManager.SiegeApproachPortals;
            if (cached != null && cached.Count > 0)
            {
                for (int i = 0; i < cached.Count; i++)
                {
                    ResolvedSiegeApproachPortals.Add(cached[i]);
                }

                return;
            }

            List<Vector3> solved = DeathrunGroundedLocator.ResolveDryLandSiegeApproachPortals(
                _courseOrigin,
                DeathrunGroundedMath.SiegeApproachDefaultRadiusMeters);
            for (int i = 0; i < solved.Count; i++)
            {
                ResolvedSiegeApproachPortals.Add(solved[i]);
            }
        }

        private static void TickSiegeHordeDirector(float dt, float phaseElapsedSec, DeathrunBalanceData cfg)
        {
            bool useDryLandPortals = ShouldUseDryLandSiegeApproachPortals();
            if (useDryLandPortals && ResolvedSiegeApproachPortals.Count == 0)
            {
                RefreshResolvedSiegeApproachPortals();
            }

            bool hasCourseOffsets = _course != null && _course.SiegeSpawnPoints != null && _course.SiegeSpawnPoints.Count > 0;
            if (!hasCourseOffsets && ResolvedSiegeApproachPortals.Count == 0)
            {
                return;
            }

            PruneDeadSiegeZdos();

            // 2.0 Hz Siege Swarm Breach Driver: steers stalled/outside mobs through the south breach gate
            // (0, y, -9.0f) and then toward living defenders or the Valkyrie Aegis Pyre, applying melee Pyre damage!
            _siegeSwarmDriverTimerSec -= dt;
            if (_siegeSwarmDriverTimerSec <= 0f)
            {
                _siegeSwarmDriverTimerSec = 0.5f;
                TickSiegeSwarmBreachDriverServer(0.5f);
            }

            int wave = ComputeSiegeWaveNumber(phaseElapsedSec, cfg.SiegeNightDurationSec);
            CurrentWaveNumber = wave;
            if (wave != _lastAnnouncedWave)
            {
                _lastAnnouncedWave = wave;
                SkyArenaPathfindingPatches.PokeArenaNavMesh(_courseOrigin);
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

            bool isBuiltInSiege = _course != null && DeathrunConstants.IsBuiltInSiegeCourse(_course.CourseName);

            int spawnCount = Math.Min(desiredBatch, remainingCap);
            string[] pool = GetPrefabsForWave(wave);
            for (int i = 0; i < spawnCount; i++)
            {
                string prefabName = pool[BotRng.Next(0, pool.Length)];
                Vector3 jitter = new Vector3(
                    (float)(BotRng.NextDouble() * 2.0 - 1.0),
                    0f,
                    (float)(BotRng.NextDouble() * 2.0 - 1.0));

                Vector3 spawnPos;
                if (isBuiltInSiege && BotRng.NextDouble() < 0.78)
                {
                    // Bias all 4 built-in Siege arenas strongly toward the south causeway approach (Z=-18..-30m, X=-4..+4m)
                    // so Skeleton/Draugr/Troll swarms pour cleanly up the southern breach lane!
                    float southX = (float)((BotRng.NextDouble() * 8.0) - 4.0);
                    float southZ = (float)(-18.0 - (BotRng.NextDouble() * 12.0));
                    spawnPos = new Vector3(_courseOrigin.x + southX, _courseOrigin.y + 0.35f, _courseOrigin.z + southZ);
                    if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(spawnPos, out float groundY))
                    {
                        spawnPos.y = Mathf.Max(groundY, DeathrunGroundedMath.SiegeApproachMinDryGroundY) + 0.35f;
                    }
                    else if (WorldGenerator.instance != null)
                    {
                        float wgY = WorldGenerator.instance.GetHeight(spawnPos.x, spawnPos.z);
                        spawnPos.y = Mathf.Max(wgY, DeathrunGroundedMath.SiegeApproachMinDryGroundY) + 0.35f;
                    }
                }
                else if (useDryLandPortals && ResolvedSiegeApproachPortals.Count > 0)
                {
                    Vector3 portal = ResolvedSiegeApproachPortals[BotRng.Next(0, ResolvedSiegeApproachPortals.Count)];
                    spawnPos = new Vector3(portal.x + jitter.x, portal.y + 0.35f, portal.z + jitter.z);
                    if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(spawnPos, out float groundY))
                    {
                        spawnPos.y = Mathf.Max(groundY, DeathrunGroundedMath.SiegeApproachMinDryGroundY) + 0.35f;
                    }
                    else if (WorldGenerator.instance != null)
                    {
                        float wgY = WorldGenerator.instance.GetHeight(spawnPos.x, spawnPos.z);
                        spawnPos.y = Mathf.Max(wgY, DeathrunGroundedMath.SiegeApproachMinDryGroundY) + 0.35f;
                    }
                }
                else
                {
                    Vec3Data spawnOffset = _course.SiegeSpawnPoints[BotRng.Next(0, _course.SiegeSpawnPoints.Count)];
                    spawnPos = ToWorld(spawnOffset) + new Vector3(jitter.x, 0.2f, jitter.z);
                }

                SpawnSiegeCreatureServer(prefabName, spawnPos);
            }
        }

        private static void TickSiegeSwarmBreachDriverServer(float driverStepSec)
        {
            if (ZDOMan.instance == null || ZNetScene.instance == null || SpawnedSiegeZdos.Count == 0)
            {
                return;
            }

            Vector3 pyrePos = DeathrunCourseManager.GetSiegeAegisPyreWorldPos();
            string courseName = _course != null ? _course.CourseName : string.Empty;
            bool isBuiltInSiege = DeathrunConstants.IsBuiltInSiegeCourse(courseName);
            float southGateOffsetZ = SiegeAegisPyreSimulation.ResolveSouthBreachGateOffsetZ(courseName);
            Vector3 southBreachGate = new Vector3(_courseOrigin.x, _courseOrigin.y + 0.4f, _courseOrigin.z + southGateOffsetZ);

            List<Player> allPlayers = Player.GetAllPlayers();

            for (int i = 0; i < SpawnedSiegeZdos.Count; i++)
            {
                ZDO zdo = ZDOMan.instance.GetZDO(SpawnedSiegeZdos[i]);
                if (zdo == null || !zdo.IsValid())
                {
                    continue;
                }

                ZNetView nv = ZNetScene.instance.FindInstance(zdo);
                if (nv == null)
                {
                    continue;
                }

                Character ch = nv.GetComponent<Character>();
                if (ch == null || ch.IsDead())
                {
                    continue;
                }

                MonsterAI ai = nv.GetComponent<MonsterAI>();
                if (ai == null)
                {
                    continue;
                }

                ai.SetHuntPlayer(true);
                ai.m_attackPlayerObjects = true;
                ai.m_alertRange = 80f;
                ai.m_viewRange = 80f;
                ai.SetAlerted(true);

                Vector3 mobPos = ch.transform.position;

                // Alerted Siege monsters within 2.8m of the Aegis Pyre deal Siege integrity damage!
                if ((mobPos - pyrePos).sqrMagnitude <= (2.8f * 2.8f))
                {
                    string mobName = nv.gameObject != null ? nv.gameObject.name : string.Empty;
                    bool isHeavy = mobName.IndexOf("Troll", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   mobName.IndexOf("Fenring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   mobName.IndexOf("Elite", StringComparison.OrdinalIgnoreCase) >= 0;
                    float pyreDamage = (isHeavy ? 18f : 9f) * (driverStepSec / 0.5f);
                    DeathrunStateMachine.DamageSiegeAegisPyreServer(pyreDamage);
                    ai.m_lastKnownTargetPos = pyrePos;
                    continue;
                }

                // Determine breach steering target: south breach gate first when outside any built-in Siege arena,
                // then nearest living Defender or the Aegis Pyre centerpiece!
                bool outsideSouthGate = isBuiltInSiege && (mobPos.z - _courseOrigin.z) < (southGateOffsetZ - 0.5f);
                if (outsideSouthGate)
                {
                    ai.m_lastKnownTargetPos = southBreachGate;
                    ai.SetPatrolPoint(southBreachGate);
                    ai.MoveTo(driverStepSec, southBreachGate, 1.5f, true);
                    continue;
                }

                Player nearestDefender = null;
                float nearestDefDistSq = 16.0f * 16.0f;
                if (allPlayers != null)
                {
                    Func<string, DeathrunRole> roleResolver = DeathrunCombatFirewall.ResolvePlayerRole;
                    for (int p = 0; p < allPlayers.Count; p++)
                    {
                        Player cand = allPlayers[p];
                        if (cand == null || cand.IsDead())
                        {
                            continue;
                        }

                        if (roleResolver != null)
                        {
                            string pid = DeathrunCombatFirewall.ResolveNormalizedPeerId(cand);
                            if (roleResolver(pid) == DeathrunRole.Undead || roleResolver(pid) == DeathrunRole.Spectator)
                            {
                                continue;
                            }
                        }

                        float dSq = (cand.transform.position - mobPos).sqrMagnitude;
                        if (dSq < nearestDefDistSq)
                        {
                            nearestDefDistSq = dSq;
                            nearestDefender = cand;
                        }
                    }
                }

                if (nearestDefender != null)
                {
                    ai.SetTarget(nearestDefender);
                    ai.m_lastKnownTargetPos = nearestDefender.transform.position;
                }
                else
                {
                    ai.m_lastKnownTargetPos = pyrePos;
                    ai.SetPatrolPoint(pyrePos);
                    ai.MoveTo(driverStepSec, pyrePos, 2.0f, true);
                }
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

            // DR-3: Configure aggressive MonsterAI with 80m view/alert range and barricade smashing
            MonsterAI ai = spawned.GetComponent<MonsterAI>();
            if (ai != null)
            {
                ai.SetHuntPlayer(true);
                ai.m_attackPlayerObjects = true;
                ai.m_alertRange = 80f;
                ai.m_viewRange = 80f;
                ai.SetAlerted(true);
            }

            ZNetView nview = spawned.GetComponent<ZNetView>();
            if (nview != null && nview.IsValid())
            {
                ZDO zdo = nview.GetZDO();
                if (zdo != null)
                {
                    zdo.Persistent = false;
                    zdo.Set(DeathrunZdoKeys.CoursePiece, true);
                    zdo.Set(DeathrunZdoKeys.SiegeMob, true);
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
                ZDO zdo = ZDOMan.instance.GetZDO(SpawnedSiegeZdos[i]);
                if (zdo == null || !zdo.IsValid())
                {
                    SpawnedSiegeZdos.RemoveAt(i);
                    continue;
                }

                // DR-3: Destroy & prune mobs that fell below ActiveKillFloorY
                if (zdo.GetPosition().y < DeathrunCourseManager.ActiveKillFloorY)
                {
                    DeathrunCourseManager.DestroyNetworkedZdoSafe(zdo);
                    SpawnedSiegeZdos.RemoveAt(i);
                }
            }
        }

        private static void TickEinherjarGuards(float dt, DeathrunPhase phase)
        {
            bool isCombatPhase = phase == DeathrunPhase.Siege || phase == DeathrunPhase.Extraction;
            bool isExtraction = phase == DeathrunPhase.Extraction;
            Vector3 extractionTarget = _course != null
                ? ToWorld(_course.ExtractionOffset)
                : (_courseOrigin + new Vector3(0f, 0.5f, -24f));

            // Courtyard patrol anchors biased near the south breach gate & Aegis Pyre
            Vector3[] patrolOffsets =
            {
                new Vector3(-3.5f, 0.5f, -5.5f),
                new Vector3(3.5f, 0.5f, -5.5f),
                new Vector3(4.5f, 0.5f, 3.0f),
                new Vector3(-4.5f, 0.5f, 3.0f)
            };

            int meleeAxeHash = SafeItemHash("AxeBlackMetal", "AxeIron");
            int meleeSwordHash = SafeItemHash("SwordBlackmetal", "SwordIron");
            int shieldHash = SafeItemHash("ShieldBlackmetal", "ShieldWood");
            int hammerHash = SafeItemHash("Hammer", "Club");
            int bowHash = SafeItemHash("BowHuntsman", "Bow");
            Vector3 southBreachPos = _courseOrigin + new Vector3(0f, 0f, -9.0f);

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState guard = ActiveBots[i];
                if (guard == null || !guard.IsAlive || !guard.IsEinherjarGuard)
                {
                    continue;
                }

                if (guard.AttackCooldownSec > 0f) guard.AttackCooldownSec = Mathf.Max(0f, guard.AttackCooldownSec - dt);
                if (guard.RepairCooldownSec > 0f) guard.RepairCooldownSec = Mathf.Max(0f, guard.RepairCooldownSec - dt);

                // Shallow water recovery for grounded DraugrSiege Hearth-Guards (Y < 29.8f -> 29.6f swim surface uphill to Hearth)
                bool recoveringFromWater = DeathrunBotNavMath.ComputeWaterRecoverySteer(
                    _mode,
                    DeathrunCourseManager.ActivePlacementKind,
                    DeathrunCourseManager.IsOpenWorldSiegeActive,
                    ToVec3Data(guard.Position),
                    ToVec3Data(_courseOrigin),
                    out Vec3Data waterSteer,
                    out float clampedWaterY);
                guard.IsRecoveringFromWater = recoveringFromWater;

                float threatDist = float.MaxValue;
                Character threat = isCombatPhase
                    ? FindNearestSiegeThreatWithinRange(guard.Position, EinherjarBowRangeMeters, out threatDist)
                    : null;
                if (threat == null)
                {
                    threatDist = float.MaxValue;
                }

                bool closeMeleeThreat = threat != null && threatDist <= 6.0f;

                // Dynamic equipment swap: Hammer while repairing, BowHuntsman for ranged volleys (> 6.0m), melee + shield <= 6.0m
                if (guard.RepairFlagTimerSec > 0f)
                {
                    guard.WeaponHash = hammerHash;
                    guard.ShieldHash = 0;
                }
                else if (isCombatPhase && threat != null && threatDist > 6.0f)
                {
                    guard.WeaponHash = bowHash;
                    guard.ShieldHash = 0;
                }
                else
                {
                    guard.WeaponHash = (guard.BotId % 2 == 0) ? meleeAxeHash : meleeSwordHash;
                    guard.ShieldHash = shieldHash;
                }

                bool keptBarricadeReservation = false;

                if (recoveringFromWater)
                {
                    guard.Position.y = clampedWaterY;
                    if (guard.Velocity.y < 0f)
                    {
                        guard.Velocity.y = 0f;
                    }

                    Vector3 uphillDir = new Vector3(waterSteer.X, 0f, waterSteer.Z);
                    Vector3 steeredUphill = ApplyObstacleAndUnwedgeSteer(guard, uphillDir, dt, allowProgressTracking: true);
                    if (steeredUphill.sqrMagnitude < 0.01f)
                    {
                        steeredUphill = uphillDir;
                    }

                    guard.Velocity.x = steeredUphill.x * EinherjarMoveSpeed;
                    guard.Velocity.z = steeredUphill.z * EinherjarMoveSpeed;
                    UpdateYawSmooth(guard, steeredUphill, dt, 420f);
                }
                else if (isExtraction)
                {
                    // Fan out to +/-1.6m flanking posts at Extraction portal so Einherjar guards never block players!
                    float flankX = (guard.BotId % 2 == 0) ? -1.6f : 1.6f;
                    Vector3 guardExtractPost = extractionTarget + new Vector3(flankX, 0f, 0.8f);
                    Vector3 toExtract = guardExtractPost - guard.Position;
                    toExtract.y = 0f;
                    if (toExtract.magnitude > 1.2f)
                    {
                        Vector3 rawDir = toExtract.normalized;
                        Vector3 steeredDir = ApplyObstacleAndUnwedgeSteer(guard, rawDir, dt, allowProgressTracking: true);
                        steeredDir = ApplyEinherjarSeparation(guard, steeredDir);
                        guard.Velocity.x = steeredDir.x * EinherjarMoveSpeed;
                        guard.Velocity.z = steeredDir.z * EinherjarMoveSpeed;
                        UpdateYawSmooth(guard, steeredDir, dt, 420f);
                    }
                    else
                    {
                        guard.Velocity.x = 0f;
                        guard.Velocity.z = 0f;
                        UpdateYawSmooth(guard, southBreachPos - guard.Position, dt, 360f);
                    }
                }
                else if (closeMeleeThreat)
                {
                    // Angularly flank (+/-40 deg) around shared melee targets when another Einherjar guard is nearby
                    Vector3 threatPos = threat.transform.position;
                    Vector3 approachTarget = threatPos;
                    bool anotherGuardEngaging = IsAnotherEinherjarNear(guard, threatPos, 6.5f);
                    if (anotherGuardEngaging)
                    {
                        Vector3 fromThreat = guard.Position - threatPos;
                        fromThreat.y = 0f;
                        if (fromThreat.sqrMagnitude < 0.01f)
                        {
                            fromThreat = Vector3.forward;
                        }

                        float flankAngle = (guard.BotId % 2 == 0) ? -40f : 40f;
                        Vector3 flankOffset = Quaternion.Euler(0f, flankAngle, 0f) * (fromThreat.normalized * 2.0f);
                        approachTarget = threatPos + flankOffset;
                    }

                    Vector3 toThreat = approachTarget - guard.Position;
                    toThreat.y = 0f;
                    if (toThreat.magnitude > (anotherGuardEngaging ? 0.75f : 2.1f))
                    {
                        Vector3 rawDir = toThreat.normalized;
                        Vector3 steeredDir = ApplyObstacleAndUnwedgeSteer(guard, rawDir, dt, allowProgressTracking: true);
                        steeredDir = ApplyEinherjarSeparation(guard, steeredDir);
                        guard.Velocity.x = steeredDir.x * EinherjarMoveSpeed;
                        guard.Velocity.z = steeredDir.z * EinherjarMoveSpeed;
                        UpdateYawSmooth(guard, threatPos - guard.Position, dt, 420f);
                    }
                    else
                    {
                        guard.Velocity.x = 0f;
                        guard.Velocity.z = 0f;
                        UpdateYawSmooth(guard, threatPos - guard.Position, dt, 420f);
                    }
                }
                else
                {
                    // Autonomous barricade repair scan every 8.0s (< 85% HP -> +18% HP), skipping barricades targeted by another guard
                    bool repairedOrMovingToRepair = false;
                    if (guard.RepairCooldownSec <= 0f && TryFindDamagedBarricadeServer(guard, out ZDOID barricadeZdoId, out Vector3 barricadePos, out float maxHp))
                    {
                        guard.ReservedBarricadeZdoId = barricadeZdoId;
                        keptBarricadeReservation = true;
                        Vector3 toBarricade = barricadePos - guard.Position;
                        toBarricade.y = 0f;
                        if (toBarricade.magnitude <= 3.2f)
                        {
                            float restoreAmount = Mathf.Max(20f, maxHp * EinherjarRepairHpFraction);
                            if (DeathrunMovementAndGadgets.ApplyBarricadeRepairServer(barricadeZdoId, restoreAmount))
                            {
                                guard.RepairFlagTimerSec = 1.0f;
                                guard.WeaponHash = hammerHash;
                                guard.ShieldHash = 0;
                                OnSiegeBarricadeRepairedByBot?.Invoke(guard.BotPeerId);
                            }

                            guard.RepairCooldownSec = EinherjarRepairIntervalSec;
                            guard.ReservedBarricadeZdoId = ZDOID.None;
                            keptBarricadeReservation = false;
                            guard.Velocity.x = 0f;
                            guard.Velocity.z = 0f;
                            ResetStuckTracking(guard);
                            UpdateYawSmooth(guard, toBarricade, dt, 420f);
                            repairedOrMovingToRepair = true;
                        }
                        else
                        {
                            Vector3 rawDir = toBarricade.normalized;
                            Vector3 steeredDir = ApplyObstacleAndUnwedgeSteer(guard, rawDir, dt, allowProgressTracking: true);
                            steeredDir = ApplyEinherjarSeparation(guard, steeredDir);
                            guard.Velocity.x = steeredDir.x * EinherjarMoveSpeed;
                            guard.Velocity.z = steeredDir.z * EinherjarMoveSpeed;
                            UpdateYawSmooth(guard, steeredDir, dt, 420f);
                            repairedOrMovingToRepair = true;
                        }
                    }

                    if (!repairedOrMovingToRepair)
                    {
                        if (isCombatPhase && threat != null)
                        {
                            // Hold the southern breach defense line while facing incoming breach threats cleanly
                            Vector3 toThreat = threat.transform.position - guard.Position;
                            toThreat.y = 0f;
                            Vector3 guardAnchor = _courseOrigin + ((guard.BotId % 2 == 0)
                                ? new Vector3(-3.0f, 0.5f, -5.2f)
                                : new Vector3(3.0f, 0.5f, -5.2f));
                            Vector3 toAnchor = guardAnchor - guard.Position;
                            toAnchor.y = 0f;
                            if (toAnchor.magnitude > 1.8f)
                            {
                                Vector3 steeredDir = ApplyObstacleAndUnwedgeSteer(guard, toAnchor.normalized, dt, allowProgressTracking: true);
                                steeredDir = ApplyEinherjarSeparation(guard, steeredDir);
                                guard.Velocity.x = steeredDir.x * (EinherjarMoveSpeed * 0.80f);
                                guard.Velocity.z = steeredDir.z * (EinherjarMoveSpeed * 0.80f);
                            }
                            else
                            {
                                guard.Velocity.x = 0f;
                                guard.Velocity.z = 0f;
                            }

                            UpdateYawSmooth(guard, toThreat, dt, 420f);
                        }
                        else
                        {
                            Vector3 patrolTarget = _courseOrigin + patrolOffsets[guard.PatrolIndex % patrolOffsets.Length];
                            Vector3 toPatrol = patrolTarget - guard.Position;
                            toPatrol.y = 0f;
                            if (toPatrol.magnitude <= 1.2f)
                            {
                                guard.PatrolIndex = (guard.PatrolIndex + 1) % patrolOffsets.Length;
                                ResetStuckTracking(guard);
                                guard.Velocity.x = 0f;
                                guard.Velocity.z = 0f;
                                UpdateYawSmooth(guard, southBreachPos - guard.Position, dt, 360f);
                            }
                            else
                            {
                                Vector3 rawDir = toPatrol.normalized;
                                Vector3 steeredDir = ApplyObstacleAndUnwedgeSteer(guard, rawDir, dt, allowProgressTracking: true);
                                steeredDir = ApplyEinherjarSeparation(guard, steeredDir);
                                guard.Velocity.x = steeredDir.x * (EinherjarMoveSpeed * 0.75f);
                                guard.Velocity.z = steeredDir.z * (EinherjarMoveSpeed * 0.75f);
                                UpdateYawSmooth(guard, steeredDir, dt, 420f);
                            }
                        }
                    }
                }

                if (!keptBarricadeReservation)
                {
                    guard.ReservedBarricadeZdoId = ZDOID.None;
                }

                // Combat execution: melee axe cleave within 6m (hit <= 2.8m) OR LOS-verified bow volley (6..22m)
                if (isCombatPhase && threat != null && guard.AttackCooldownSec <= 0f)
                {
                    Vector3 eyePos = guard.Position + (Vector3.up * 1.45f);
                    Vector3 targetCenter = threat.transform.position + (Vector3.up * 1.15f);
                    Vector3 aim = threat.transform.position - guard.Position;

                    if (closeMeleeThreat)
                    {
                        if (threatDist <= 2.8f && HasClearEinherjarLineOfSight(eyePos, targetCenter))
                        {
                            UpdateYawSmooth(guard, aim, dt, 540f);
                            var meleeHit = new HitData();
                            meleeHit.m_damage.m_slash = 32f;
                            meleeHit.m_point = targetCenter;
                            meleeHit.m_dir = aim.sqrMagnitude > 0.001f ? aim.normalized : Vector3.forward;
                            meleeHit.m_pushForce = 6.5f;
                            threat.Damage(meleeHit);

                            guard.AttackCooldownSec = JitterCooldown(1.15f);
                            guard.AttackFlagTimerSec = 0.45f;
                        }
                    }
                    else if (HasClearEinherjarLineOfSight(eyePos, targetCenter))
                    {
                        UpdateYawSmooth(guard, aim, dt, 540f);
                        var hit = new HitData();
                        hit.m_damage.m_pierce = EinherjarBowDamage;
                        hit.m_point = targetCenter;
                        hit.m_dir = aim.sqrMagnitude > 0.001f ? aim.normalized : Vector3.forward;
                        hit.m_pushForce = 5.0f;
                        threat.Damage(hit);
                        SpawnEinherjarArrowVisual(eyePos, targetCenter);

                        guard.AttackCooldownSec = JitterCooldown(EinherjarBowCadenceSec);
                        guard.AttackFlagTimerSec = 0.55f;
                    }
                }

                IntegrateGravityAndGround(guard, dt);
            }
        }

        private static bool IsAnotherEinherjarNear(SimulatedBotState self, Vector3 worldPos, float radiusMeters)
        {
            float rSq = radiusMeters * radiusMeters;
            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState other = ActiveBots[i];
                if (other == null || !other.IsAlive || other == self || !other.IsEinherjarGuard)
                {
                    continue;
                }

                Vector3 delta = other.Position - worldPos;
                delta.y = 0f;
                if (delta.sqrMagnitude <= rSq)
                {
                    return true;
                }
            }

            return false;
        }

        private static Vector3 ApplyEinherjarSeparation(SimulatedBotState self, Vector3 desiredDir)
        {
            if (desiredDir.sqrMagnitude < 0.001f)
            {
                return desiredDir;
            }

            NeighborKinematicsScratch.Clear();
            float maxDistSq = 6.5f * 6.5f;

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState other = ActiveBots[i];
                if (other == null || !other.IsAlive || other == self || !other.IsEinherjarGuard)
                {
                    continue;
                }

                float dx = other.Position.x - self.Position.x;
                float dz = other.Position.z - self.Position.z;
                if (((dx * dx) + (dz * dz)) <= maxDistSq)
                {
                    NeighborKinematicsScratch.Add((other.Position.x, other.Position.z, other.Velocity.x, other.Velocity.z));
                }
            }

            List<Player> players = Player.GetAllPlayers();
            Func<string, DeathrunRole> roleResolver = DeathrunCombatFirewall.ResolvePlayerRole;
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p == null || p.IsDead())
                    {
                        continue;
                    }

                    if (roleResolver != null)
                    {
                        string pid = DeathrunCombatFirewall.ResolveNormalizedPeerId(p);
                        DeathrunRole role = roleResolver(pid);
                        if (role == DeathrunRole.Undead || role == DeathrunRole.Spectator)
                        {
                            continue;
                        }
                    }

                    Vector3 pos = p.transform.position;
                    float dx = pos.x - self.Position.x;
                    float dz = pos.z - self.Position.z;
                    if (((dx * dx) + (dz * dz)) <= maxDistSq)
                    {
                        Vector3 vel = p.GetVelocity();
                        NeighborKinematicsScratch.Add((pos.x, pos.z, vel.x, vel.z));
                    }
                }
            }

            if (NeighborKinematicsScratch.Count == 0)
            {
                return desiredDir;
            }

            DeathrunBotNavMath.ComputePersonalSeparationAndOvertakeSteer(
                self.Position.x,
                self.Position.z,
                self.Velocity.x,
                self.Velocity.z,
                desiredDir.x,
                desiredDir.z,
                self.BotId,
                NeighborKinematicsScratch,
                out float outX,
                out float outZ,
                minSeparationMeters: 1.35f,
                overtakeConeMeters: 3.4f);

            Vector3 result = new Vector3(outX, 0f, outZ);
            return result.sqrMagnitude > 0.001f ? result : desiredDir;
        }

        private static bool HasClearEinherjarLineOfSight(Vector3 fromPos, Vector3 toPos)
        {
            int solidMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain");
            if (solidMask == 0)
            {
                solidMask = ~0;
            }

            if (Physics.Linecast(fromPos, toPos, out RaycastHit hit, solidMask, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider != null &&
                    hit.collider.GetComponentInParent<Character>() == null &&
                    hit.collider.GetComponentInParent<DeathrunBotAvatar>() == null)
                {
                    return false;
                }
            }

            return true;
        }

        private static void SpawnEinherjarArrowVisual(Vector3 fromPos, Vector3 toPos)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (_einherjarArrowTracerMat == null)
            {
                Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
                if (shader != null)
                {
                    _einherjarArrowTracerMat = new Material(shader);
                    _einherjarArrowTracerMat.name = "Deathrun_EinherjarArrowMat";
                    _einherjarArrowTracerMat.hideFlags = HideFlags.HideAndDontSave;
                    _einherjarArrowTracerMat.color = new Color(1.0f, 0.88f, 0.52f, 0.92f);
                }
            }

            var boltObj = new GameObject("Deathrun_EinherjarArrowVisual");
            boltObj.hideFlags = HideFlags.HideAndDontSave;
            LineRenderer lr = boltObj.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = 2;
            lr.SetPosition(0, fromPos);
            lr.SetPosition(1, toPos);
            lr.startWidth = 0.045f;
            lr.endWidth = 0.025f;
            lr.startColor = new Color(1.0f, 0.92f, 0.62f, 0.95f);
            lr.endColor = new Color(1.0f, 0.72f, 0.28f, 0.25f);
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            if (_einherjarArrowTracerMat != null)
            {
                lr.sharedMaterial = _einherjarArrowTracerMat;
            }

            UnityEngine.Object.Destroy(boltObj, 0.16f);
        }

        private static Character FindNearestSiegeThreatWithinRange(Vector3 origin, float maxRange, out float distMeters)
        {
            distMeters = float.MaxValue;
            float bestScore = float.MaxValue;
            Character best = null;
            float maxRangeSq = maxRange * maxRange;

            // 1. Scan spawned Siege horde monsters
            if (ZDOMan.instance != null && ZNetScene.instance != null)
            {
                for (int i = 0; i < SpawnedSiegeZdos.Count; i++)
                {
                    ZDO zdo = ZDOMan.instance.GetZDO(SpawnedSiegeZdos[i]);
                    if (zdo == null || !zdo.IsValid())
                    {
                        continue;
                    }

                    Vector3 pos = zdo.GetPosition();
                    float distSq = (pos - origin).sqrMagnitude;
                    if (distSq > maxRangeSq)
                    {
                        continue;
                    }

                    ZNetView nv = ZNetScene.instance.FindInstance(zdo);
                    if (nv == null)
                    {
                        continue;
                    }

                    Character ch = nv.GetComponent<Character>();
                    if (ch == null || ch.IsDead())
                    {
                        continue;
                    }

                    string name = nv.gameObject != null ? nv.gameObject.name : string.Empty;
                    float priorityBias = name.IndexOf("Fenring", StringComparison.OrdinalIgnoreCase) >= 0 ? 0.65f : 1.0f;
                    float score = distSq * priorityBias;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = ch;
                        distMeters = Mathf.Sqrt(distSq);
                    }
                }
            }

            // 2. Also target living DeathrunRole.Undead players!
            List<Player> players = Player.GetAllPlayers();
            Func<string, DeathrunRole> roleResolver = DeathrunCombatFirewall.ResolvePlayerRole;
            if (players != null && roleResolver != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p == null || p.IsDead())
                    {
                        continue;
                    }

                    string pid = DeathrunCombatFirewall.ResolveNormalizedPeerId(p);
                    if (roleResolver(pid) != DeathrunRole.Undead)
                    {
                        continue;
                    }

                    float distSq = (p.transform.position - origin).sqrMagnitude;
                    if (distSq > maxRangeSq)
                    {
                        continue;
                    }

                    float score = distSq * 0.72f;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = p;
                        distMeters = Mathf.Sqrt(distSq);
                    }
                }
            }

            return best;
        }

        private static bool TryFindDamagedBarricadeServer(
            SimulatedBotState requestingGuard,
            out ZDOID lowestZdoId,
            out Vector3 worldPos,
            out float maxHpOut)
        {
            lowestZdoId = ZDOID.None;
            worldPos = Vector3.zero;
            maxHpOut = 250f;

            if (ZDOMan.instance == null || ZDOMan.instance.m_objectsByID == null || ZNetScene.instance == null)
            {
                return false;
            }

            float lowestRatio = 0.85f;
            bool found = false;

            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (zdo == null || !zdo.IsValid() || !zdo.GetBool(DeathrunZdoKeys.BarricadePiece, false))
                {
                    continue;
                }

                // Skip barricades already targeted by another Einherjar guard
                bool reservedByOther = false;
                for (int g = 0; g < ActiveBots.Count; g++)
                {
                    SimulatedBotState other = ActiveBots[g];
                    if (other != null && other.IsAlive && other.IsEinherjarGuard && other != requestingGuard &&
                        !other.ReservedBarricadeZdoId.IsNone() && other.ReservedBarricadeZdoId == zdo.m_uid)
                    {
                        reservedByOther = true;
                        break;
                    }
                }

                if (reservedByOther)
                {
                    continue;
                }

                ZNetView nv = ZNetScene.instance.FindInstance(zdo);
                WearNTear wnt = nv != null ? nv.GetComponent<WearNTear>() : null;
                float maxHp = wnt != null && wnt.m_health > 1f ? wnt.m_health : 300f;
                float curHp = zdo.GetFloat(ZDOVars.s_health, maxHp);
                float ratio = maxHp > 0.01f ? (curHp / maxHp) : 1f;

                if (ratio < lowestRatio && curHp > 0f)
                {
                    lowestRatio = ratio;
                    lowestZdoId = zdo.m_uid;
                    worldPos = zdo.GetPosition();
                    maxHpOut = maxHp;
                    found = true;
                }
            }

            return found;
        }

        // --------------------------------------------------------------------
        // 5. AI 2.0 DerbyBotBrain Skaters (Heatmap + Ice Physics + 65% Clutch Basalt)
        // --------------------------------------------------------------------

        private static void TickDerbyBots(float dt, DeathrunBalanceData cfg)
        {
            DerbyGridSimulation grid = GetDerbyGridCallback?.Invoke();
            if (grid == null)
            {
                return;
            }

            PopulateDerbySharedSamples(grid);

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState bot = ActiveBots[i];
                if (bot == null || !bot.IsAlive || bot.Role != DeathrunRole.DerbySkater)
                {
                    continue;
                }

                if (bot.Position.y < DeathrunCourseManager.ActiveDerbyKillFloorY)
                {
                    EliminateBotServer(bot);
                    continue;
                }

                if (bot.ActionCooldownSec > 0f) bot.ActionCooldownSec = Mathf.Max(0f, bot.ActionCooldownSec - dt);
                if (bot.AttackCooldownSec > 0f) bot.AttackCooldownSec = Mathf.Max(0f, bot.AttackCooldownSec - dt);
                if (bot.BasaltCooldownSec > 0f) bot.BasaltCooldownSec = Mathf.Max(0f, bot.BasaltCooldownSec - dt);
                if (bot.BrainCooldownSec > 0f) bot.BrainCooldownSec = Mathf.Max(0f, bot.BrainCooldownSec - dt);

                MapWorldPosToDerbyCoords(grid, bot.Position, out int curTier, out int curRow, out int curCol);
                bot.DerbyTier = curTier;
                bot.DerbyRow = curRow;
                bot.DerbyCol = curCol;

                DerbyGridCell currentCell = grid.GetCell(curTier, curRow, curCol);
                bool tileIntact = grid.IsGlacierArchipelago
                    ? (bot.IsFloeJumping || grid.TryGetCellAtWorldPos(bot.Position.x, bot.Position.y, bot.Position.z, out _, intactOnly: true))
                    : (currentCell != null && !currentCell.IsDestroyed);

                // Execute pending 65% clutch Tier-2 Basalt pad save after human-like 0.20..0.45s reaction delay
                if (bot.ClutchBasaltPending)
                {
                    bot.ClutchBasaltDelaySec -= dt;
                    if (bot.ClutchBasaltDelaySec <= 0f)
                    {
                        bot.ClutchBasaltPending = false;
                        if (bot.BasaltCharges > 0)
                        {
                            Vector3 padPos = new Vector3(bot.Position.x, bot.Position.y - 1.0f, bot.Position.z);
                            if (DeathrunMovementAndGadgets.TrySpawnBasaltPadServer(padPos, cfg.DerbyBasaltPadLifetimeSec))
                            {
                                bot.BasaltCharges--;
                                bot.BasaltCooldownSec = 6.0f;
                                bot.BombThrowFlagTimerSec = 0.5f;
                                bot.Velocity.y = Mathf.Max(bot.Velocity.y, 6.5f);
                                bot.IsGrounded = false;
                            }
                        }
                    }
                }

                if (bot.BrainCooldownSec <= 0f || !tileIntact)
                {
                    bot.BrainCooldownSec = DerbyBrainReevalSec;
                    PopulateDerbyRivalsForBot(grid, bot);

                    bool canDropBomb = bot.ActionCooldownSec <= 0f &&
                                       grid.CountActiveBombsForOwner(bot.BotPeerId) < Math.Max(1, bot.MaxBombs);
                    bool basaltAvailable = bot.BasaltCharges > 0 && bot.BasaltCooldownSec <= 0f && !bot.ClutchBasaltPending;

                    DerbyBotDecision decision = DerbyBrain.Decide(
                        grid,
                        curTier,
                        curRow,
                        curCol,
                        bot.Position.x,
                        bot.Position.z,
                        bot.BlastRange,
                        canDropBomb,
                        basaltAvailable,
                        DerbyBombsScratch,
                        DerbyPowerupsScratch,
                        DerbyRivalsScratch,
                        botPersonalitySeed: bot.BotId);

                    bot.DerbyTargetRow = decision.TargetRow;
                    bot.DerbyTargetCol = decision.TargetCol;

                    bool triggerClutch = decision.ShouldClutchBasaltSave ||
                                         (!tileIntact && !bot.IsFloeJumping &&
                                          DerbyBotBrain.EvaluateClutchBasaltSave(
                                              isCurrentTileIntact: false,
                                              botTier: curTier,
                                              basaltAvailable: basaltAvailable,
                                              randomRoll01: BotRng.NextDouble(),
                                              isGlacierArchipelago: grid.IsGlacierArchipelago));
                    if (triggerClutch && !bot.ClutchBasaltPending)
                    {
                        bot.ClutchBasaltPending = true;
                        bot.ClutchBasaltDelaySec = 0.20f + ((float)BotRng.NextDouble() * 0.25f);
                    }

                    if (decision.ShouldPlaceBomb && canDropBomb)
                    {
                        bot.ActionCooldownSec = 1.8f;
                        bot.BombThrowFlagTimerSec = 0.4f;
                        OnDerbyBotDropBomb?.Invoke(bot.BotPeerId, curTier, curRow, curCol, bot.Position);
                    }

                    if (decision.ShouldSwingSledge && bot.AttackCooldownSec <= 0f)
                    {
                        bot.AttackCooldownSec = 1.35f;
                        bot.AttackFlagTimerSec = 0.45f;
                        PerformDerbyBotSledgeSwing(bot, cfg);
                    }
                }

                // Steer toward best heatmap tile with intra-tile micro-weaving, personal separation, and ice-skating friction
                DerbyGridCell targetCell = grid.GetCell(curTier, bot.DerbyTargetRow, bot.DerbyTargetCol);
                Vector3 targetWorld = targetCell != null
                    ? ComputeIntraTileWeaveTarget(bot, grid, targetCell, dt)
                    : new Vector3(_courseOrigin.x, bot.Position.y, _courseOrigin.z);

                Vector3 toTarget = new Vector3(targetWorld.x - bot.Position.x, 0f, targetWorld.z - bot.Position.z);
                if (toTarget.sqrMagnitude > 0.04f)
                {
                    Vector3 steerDir = ApplyArenaPersonalSeparation(bot, grid, toTarget.normalized);
                    bot.Velocity.x += steerDir.x * DerbyBotAccel * dt;
                    bot.Velocity.z += steerDir.z * DerbyBotAccel * dt;
                    UpdateYawSmooth(bot, steerDir, dt, 420f);
                }

                float dragFactor = Mathf.Max(0f, 1f - (DerbyBotIceDrag * dt));
                bot.Velocity.x *= dragFactor;
                bot.Velocity.z *= dragFactor;

                float maxDerbySpd = DerbyBotMaxSpeed * bot.SpeedMultiplier;
                Vector2 horiz = new Vector2(bot.Velocity.x, bot.Velocity.z);
                if (horiz.magnitude > maxDerbySpd)
                {
                    horiz = horiz.normalized * maxDerbySpd;
                    bot.Velocity.x = horiz.x;
                    bot.Velocity.z = horiz.y;
                }

                IntegrateGravityAndGround(bot, dt);
            }
        }

        private static void TickRunicSpleefBots(float dt, DeathrunBalanceData cfg)
        {
            DerbyGridSimulation grid = GetDerbyGridCallback?.Invoke();
            RunicSpleefSimulation spleefSim = GetSpleefSimCallback?.Invoke();
            if (grid == null)
            {
                return;
            }

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState bot = ActiveBots[i];
                if (bot == null || !bot.IsAlive || bot.Role != DeathrunRole.DerbySkater)
                {
                    continue;
                }

                if (bot.Position.y < DeathrunCourseManager.ActiveDerbyKillFloorY)
                {
                    EliminateBotServer(bot);
                    continue;
                }

                if (bot.ActionCooldownSec > 0f) bot.ActionCooldownSec = Mathf.Max(0f, bot.ActionCooldownSec - dt);
                if (bot.BasaltCooldownSec > 0f) bot.BasaltCooldownSec = Mathf.Max(0f, bot.BasaltCooldownSec - dt);
                if (bot.BrainCooldownSec > 0f) bot.BrainCooldownSec = Mathf.Max(0f, bot.BrainCooldownSec - dt);

                MapWorldPosToDerbyCoords(grid, bot.Position, out int curTier, out int curRow, out int curCol);
                bot.DerbyTier = curTier;
                bot.DerbyRow = curRow;
                bot.DerbyCol = curCol;

                DerbyGridCell currentCell = grid.GetCell(curTier, curRow, curCol);
                bool tileIntact = grid.IsGlacierArchipelago
                    ? (bot.IsFloeJumping || grid.TryGetCellAtWorldPos(bot.Position.x, bot.Position.y, bot.Position.z, out _, intactOnly: true))
                    : (currentCell != null && !currentCell.IsDestroyed);
                bool currentDecaying = spleefSim != null && spleefSim.IsCellDecaying(curTier, curRow, curCol);

                if (bot.ClutchBasaltPending)
                {
                    bot.ClutchBasaltDelaySec -= dt;
                    if (bot.ClutchBasaltDelaySec <= 0f)
                    {
                        bot.ClutchBasaltPending = false;
                        if (bot.BasaltCharges > 0)
                        {
                            Vector3 padPos = new Vector3(bot.Position.x, bot.Position.y - 1.0f, bot.Position.z);
                            if (DeathrunMovementAndGadgets.TrySpawnBasaltPadServer(padPos, cfg.DerbyBasaltPadLifetimeSec))
                            {
                                bot.BasaltCharges--;
                                bot.BasaltCooldownSec = 6.0f;
                                bot.BombThrowFlagTimerSec = 0.5f;
                                bot.Velocity.y = Mathf.Max(bot.Velocity.y, 6.5f);
                                bot.IsGrounded = false;
                            }
                        }
                    }
                }

                if (bot.BrainCooldownSec <= 0f || !tileIntact || currentDecaying)
                {
                    bot.BrainCooldownSec = 0.12f;
                    PopulateDerbyRivalsForBot(grid, bot);
                    float[,] decayMap = spleefSim != null ? spleefSim.BuildDecayRemainingMap(curTier) : null;
                    bool chiselReady = bot.ActionCooldownSec <= 0f &&
                                       (spleefSim == null || spleefSim.GetChiselCooldown(bot.BotPeerId) <= 0.01f);
                    bool basaltAvailable = bot.BasaltCharges > 0 && bot.BasaltCooldownSec <= 0f && !bot.ClutchBasaltPending;

                    SpleefBotDecision decision = DerbyBrain.DecideRunicSpleef(
                        grid,
                        curTier,
                        curRow,
                        curCol,
                        chiselReady,
                        basaltAvailable,
                        decayMap,
                        DerbyRivalsScratch,
                        botPersonalitySeed: bot.BotId);

                    bot.DerbyTargetRow = decision.TargetRow;
                    bot.DerbyTargetCol = decision.TargetCol;

                    bool triggerClutch = decision.ShouldClutchBasaltSave ||
                                         (!tileIntact && !bot.IsFloeJumping &&
                                          DerbyBotBrain.EvaluateClutchBasaltSave(
                                              isCurrentTileIntact: false,
                                              botTier: curTier,
                                              basaltAvailable: basaltAvailable,
                                              randomRoll01: BotRng.NextDouble(),
                                              isGlacierArchipelago: grid.IsGlacierArchipelago));
                    if (triggerClutch && !bot.ClutchBasaltPending)
                    {
                        bot.ClutchBasaltPending = true;
                        bot.ClutchBasaltDelaySec = 0.20f + ((float)BotRng.NextDouble() * 0.20f);
                    }

                    if (decision.ShouldChisel && chiselReady)
                    {
                        bot.ActionCooldownSec = RunicSpleefSimulation.DefaultChiselCooldownSec;
                        bot.AttackFlagTimerSec = 0.45f;
                        OnSpleefBotChisel?.Invoke(bot.BotPeerId, decision.ChiselTier, decision.ChiselRow, decision.ChiselCol);
                    }
                }

                DerbyGridCell targetCell = grid.GetCell(curTier, bot.DerbyTargetRow, bot.DerbyTargetCol);
                Vector3 targetWorld = targetCell != null
                    ? ComputeIntraTileWeaveTarget(bot, grid, targetCell, dt)
                    : new Vector3(_courseOrigin.x, bot.Position.y, _courseOrigin.z);

                float spleefMoveSpeed = RunnerBotBaseSpeed * bot.SpeedMultiplier;
                if (TickVoronoiFloeJumpOrMove(bot, grid, currentCell, targetCell, targetWorld, spleefMoveSpeed, dt))
                {
                    continue;
                }

                Vector3 toTarget = new Vector3(targetWorld.x - bot.Position.x, 0f, targetWorld.z - bot.Position.z);
                Vector3 moveDir = toTarget.sqrMagnitude > 0.04f
                    ? ApplyArenaPersonalSeparation(bot, grid, toTarget.normalized)
                    : Vector3.zero;
                if (grid.IsGlacierArchipelago && tileIntact && bot.IsGrounded && moveDir.sqrMagnitude > 0.01f)
                {
                    Vector3 stepProbe = bot.Position + (moveDir * 0.85f);
                    if (!grid.TryGetCellAtWorldPos(stepProbe.x, stepProbe.y, stepProbe.z, out _, intactOnly: true))
                    {
                        // Never walk off an intact Voronoi floe into an unjumpable ocean gap
                        moveDir = Vector3.zero;
                    }
                }

                Vector3 desiredHoriz = moveDir.sqrMagnitude > 0.01f
                    ? moveDir * spleefMoveSpeed
                    : Vector3.zero;
                if (moveDir.sqrMagnitude > 0.01f)
                {
                    UpdateYawSmooth(bot, moveDir, dt, 420f);
                }

                Vector3 curHoriz = new Vector3(bot.Velocity.x, 0f, bot.Velocity.z);
                curHoriz = Vector3.MoveTowards(curHoriz, desiredHoriz, 24.0f * dt);
                bot.Velocity.x = curHoriz.x;
                bot.Velocity.z = curHoriz.z;

                IntegrateGravityAndGround(bot, dt);
            }
        }

        private static void TickHotPotatoBots(float dt, DeathrunBalanceData cfg)
        {
            DerbyGridSimulation grid = GetDerbyGridCallback?.Invoke();
            HotPotatoSimulation hpSim = GetHotPotatoSimCallback?.Invoke();
            if (grid == null || hpSim == null)
            {
                return;
            }

            PopulateHotPotatoParticipants(grid, hpSim);

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState bot = ActiveBots[i];
                if (bot == null || !bot.IsAlive || bot.Role != DeathrunRole.DerbySkater)
                {
                    continue;
                }

                if (bot.Position.y < DeathrunCourseManager.ActiveDerbyKillFloorY)
                {
                    EliminateBotServer(bot);
                    continue;
                }

                if (bot.ActionCooldownSec > 0f) bot.ActionCooldownSec = Mathf.Max(0f, bot.ActionCooldownSec - dt);
                if (bot.BrainCooldownSec > 0f) bot.BrainCooldownSec = Mathf.Max(0f, bot.BrainCooldownSec - dt);

                MapWorldPosToDerbyCoords(grid, bot.Position, out int curTier, out int curRow, out int curCol);
                bot.DerbyTier = curTier;
                bot.DerbyRow = curRow;
                bot.DerbyCol = curCol;

                bool isHolder = hpSim.TryGetHolderState(bot.BotPeerId, out HotPotatoHolderState holderState);

                if (bot.BrainCooldownSec <= 0f)
                {
                    bot.BrainCooldownSec = 0.12f;
                    bool jukeReady = !isHolder && hpSim.CanUseJuke(bot.BotPeerId);
                    HotPotatoRivalsForBotScratch.Clear();
                    for (int pIdx = 0; pIdx < HotPotatoRivalsScratch.Count; pIdx++)
                    {
                        HotPotatoRivalSample sample = HotPotatoRivalsScratch[pIdx];
                        if (sample != null && !DeathrunPeerIdHelper.AreSamePeer(sample.PeerId, bot.BotPeerId))
                        {
                            HotPotatoRivalsForBotScratch.Add(sample);
                        }
                    }

                    HotPotatoBotDecision decision = DerbyBrain.DecideHotPotato(
                        grid,
                        curTier,
                        curRow,
                        curCol,
                        bot.Position.x,
                        bot.Position.z,
                        isHolder,
                        holderState != null ? holderState.LastPasserPeerId : string.Empty,
                        holderState != null ? holderState.PassBackImmunitySec : 0f,
                        jukeReady,
                        HotPotatoRivalsForBotScratch,
                        botPersonalitySeed: bot.BotId);

                    bot.DerbyTargetRow = decision.TargetRow;
                    bot.DerbyTargetCol = decision.TargetCol;

                    if (isHolder && decision.ShouldPassCore && !string.IsNullOrEmpty(decision.PassTargetPeerId) && bot.ActionCooldownSec <= 0f)
                    {
                        if (TryResolveHotPotatoSamplePos(decision.PassTargetPeerId, out Vector3 targetPos))
                        {
                            bot.ActionCooldownSec = 0.35f;
                            bot.BombThrowFlagTimerSec = 0.45f;
                            OnHotPotatoBotPass?.Invoke(bot.BotPeerId, decision.PassTargetPeerId, bot.Position, targetPos);
                        }
                    }

                    if (!isHolder && decision.ShouldSmokeJuke && hpSim.TryUseJuke(bot.BotPeerId))
                    {
                        Vector3 jukeDir = new Vector3(decision.JukeDirX, 0.16f, decision.JukeDirZ).normalized;
                        bot.Velocity += jukeDir * 10.5f;
                        bot.IsGrounded = false;
                        bot.BombThrowFlagTimerSec = 0.35f;
                        OnHotPotatoBotJuke?.Invoke(bot.BotPeerId, bot.Position);
                    }

                    if (decision.ShouldJumpGap && bot.IsGrounded)
                    {
                        bot.Velocity.y = 9.2f;
                        bot.IsGrounded = false;
                    }
                }

                DerbyGridCell targetCell = grid.GetCell(curTier, bot.DerbyTargetRow, bot.DerbyTargetCol);
                Vector3 targetWorld = targetCell != null
                    ? ComputeIntraTileWeaveTarget(bot, grid, targetCell, dt)
                    : new Vector3(_courseOrigin.x, bot.Position.y, _courseOrigin.z);

                float moveSpeed = RunnerBotBaseSpeed * bot.SpeedMultiplier * (isHolder ? hpSim.HolderSprintMultiplier : 1.0f);
                DerbyGridCell currentHpCell = grid.GetCell(curTier, curRow, curCol);
                if (TickVoronoiFloeJumpOrMove(bot, grid, currentHpCell, targetCell, targetWorld, moveSpeed, dt))
                {
                    continue;
                }

                Vector3 toTarget = new Vector3(targetWorld.x - bot.Position.x, 0f, targetWorld.z - bot.Position.z);
                Vector3 moveDir = toTarget.sqrMagnitude > 0.04f
                    ? ApplyArenaPersonalSeparation(bot, grid, toTarget.normalized)
                    : Vector3.zero;
                if (grid.IsGlacierArchipelago && bot.IsGrounded && moveDir.sqrMagnitude > 0.01f &&
                    grid.TryGetCellAtWorldPos(bot.Position.x, bot.Position.y, bot.Position.z, out _, intactOnly: true))
                {
                    Vector3 stepProbe = bot.Position + (moveDir * 0.85f);
                    if (!grid.TryGetCellAtWorldPos(stepProbe.x, stepProbe.y, stepProbe.z, out _, intactOnly: true))
                    {
                        moveDir = Vector3.zero;
                    }
                }

                Vector3 desiredHoriz = moveDir.sqrMagnitude > 0.01f
                    ? moveDir * moveSpeed
                    : Vector3.zero;
                if (moveDir.sqrMagnitude > 0.01f)
                {
                    Vector3 lookDir = moveDir;
                    if (!isHolder && TryFindNearestHotPotatoHolderPos(curTier, bot.Position, 10.0f, out Vector3 holderPos))
                    {
                        // Fleeing skaters glance/angle partially toward nearby holders while strafing away (sideway_speed != 0)
                        Vector3 toHolder = new Vector3(holderPos.x - bot.Position.x, 0f, holderPos.z - bot.Position.z);
                        if (toHolder.sqrMagnitude > 0.05f)
                        {
                            Vector3 blended = (moveDir * 0.55f) + (toHolder.normalized * 0.45f);
                            if (blended.sqrMagnitude > 0.05f)
                            {
                                lookDir = blended.normalized;
                            }
                        }
                    }

                    UpdateYawSmooth(bot, lookDir, dt, 420f);
                }

                Vector3 curHoriz = new Vector3(bot.Velocity.x, 0f, bot.Velocity.z);
                curHoriz = Vector3.MoveTowards(curHoriz, desiredHoriz, 24.0f * dt);
                bot.Velocity.x = curHoriz.x;
                bot.Velocity.z = curHoriz.z;

                IntegrateGravityAndGround(bot, dt);
            }
        }

        private static bool TickVoronoiFloeJumpOrMove(
            SimulatedBotState bot,
            DerbyGridSimulation grid,
            DerbyGridCell currentCell,
            DerbyGridCell targetCell,
            Vector3 targetWorld,
            float moveSpeed,
            float dt)
        {
            if (bot == null || grid == null)
            {
                return false;
            }

            if (bot.IsFloeJumping)
            {
                bot.FloeJumpElapsedSec += dt;
                float dur = Mathf.Max(0.25f, bot.FloeJumpDurationSec);
                float t = Mathf.Clamp01(bot.FloeJumpElapsedSec / dur);
                Vector3 flat = Vector3.Lerp(bot.FloeJumpStartPos, bot.FloeJumpEndPos, t);
                float arcY = Mathf.Sin(t * Mathf.PI) * 0.95f;
                bot.Position = new Vector3(flat.x, flat.y + arcY, flat.z);
                bot.IsGrounded = false;
                bot.Speed = moveSpeed;

                Vector3 jumpDir = bot.FloeJumpEndPos - bot.FloeJumpStartPos;
                UpdateYawSmooth(bot, jumpDir, dt, 420f);

                if (t >= 1f)
                {
                    bot.IsFloeJumping = false;
                    bot.Position = bot.FloeJumpEndPos;
                    bot.Velocity.y = 0f;
                    bool landingStillIntact = grid.TryGetCellAtWorldPos(
                        bot.Position.x,
                        bot.Position.y,
                        bot.Position.z,
                        out DerbyGridCell landedCell,
                        intactOnly: true) && landedCell != null;
                    bot.IsGrounded = landingStillIntact;
                }

                return true;
            }

            if (!bot.IsGrounded || targetCell == null || targetCell.IsDestroyed)
            {
                return false;
            }

            bool hoppingCellToCell = targetCell.Row != bot.DerbyRow || targetCell.Col != bot.DerbyCol;
            if (!hoppingCellToCell)
            {
                return false;
            }

            Vector3 toTarget = new Vector3(targetWorld.x - bot.Position.x, 0f, targetWorld.z - bot.Position.z);
            float dist = toTarget.magnitude;
            if (dist < 1.15f || dist > 9.8f)
            {
                return false;
            }

            Vector3 dir = toTarget / dist;
            bool onIntactFloe = grid.TryGetCellAtWorldPos(bot.Position.x, bot.Position.y, bot.Position.z, out DerbyGridCell standing, intactOnly: true);
            bool offIntactByGap = !onIntactFloe;
            if (onIntactFloe && standing != null)
            {
                float radial = Mathf.Sqrt(
                    ((bot.Position.x - standing.WorldX) * (bot.Position.x - standing.WorldX)) +
                    ((bot.Position.z - standing.WorldZ) * (bot.Position.z - standing.WorldZ)));
                float floeEdge = standing.FloeRadius > 0.5f ? standing.FloeRadius : (DerbyGridSimulation.DefaultTileSpacing * 0.5f);
                if (radial > (floeEdge - 0.35f))
                {
                    offIntactByGap = true;
                }
            }

            Vector3 probeAhead = bot.Position + (dir * 0.85f);
            bool aheadIsGap = !grid.TryGetCellAtWorldPos(probeAhead.x, probeAhead.y, probeAhead.z, out _, intactOnly: true);

            if (grid.IsGlacierArchipelago || offIntactByGap || aheadIsGap)
            {
                if (offIntactByGap || aheadIsGap)
                {
                    // Offset Voronoi floe jump landings by 0.35f * floeRadius at per-bot golden angle so bots never stack on center
                    Vector3 landingPos = new Vector3(targetCell.WorldX, targetCell.WorldY + 0.08f, targetCell.WorldZ);
                    float floeR = targetCell.FloeRadius > 0.5f ? targetCell.FloeRadius : (DerbyGridSimulation.DefaultTileSpacing * 0.5f);
                    float offsetR = 0.35f * floeR;
                    float landAngle = (bot.BotId * 2.3999632f) + (bot.WeavePhase * 0.25f);
                    Vector3 candidateEnd = new Vector3(
                        targetCell.WorldX + (Mathf.Cos(landAngle) * offsetR),
                        targetCell.WorldY + 0.08f,
                        targetCell.WorldZ + (Mathf.Sin(landAngle) * offsetR));
                    if (grid.TryGetCellAtWorldPos(candidateEnd.x, candidateEnd.y, candidateEnd.z, out DerbyGridCell landCheck, intactOnly: true) &&
                        landCheck != null)
                    {
                        landingPos = candidateEnd;
                    }

                    bot.IsFloeJumping = true;
                    bot.FloeJumpElapsedSec = 0f;
                    bot.FloeJumpDurationSec = 0.42f;
                    bot.FloeJumpStartPos = bot.Position;
                    bot.FloeJumpEndPos = landingPos;
                    bot.IsGrounded = false;
                    bot.Velocity.x = dir.x * moveSpeed;
                    bot.Velocity.z = dir.z * moveSpeed;
                    bot.Velocity.y = 6.5f;
                    UpdateYawSmooth(bot, dir, dt, 480f);
                    return true;
                }
            }

            return false;
        }

        private static void PopulateHotPotatoParticipants(DerbyGridSimulation grid, HotPotatoSimulation hpSim)
        {
            HotPotatoRivalsScratch.Clear();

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
                    if (pos.y < DeathrunCourseManager.ActiveDerbyKillFloorY)
                    {
                        continue;
                    }

                    string pid = DeathrunCombatFirewall.ResolveNormalizedPeerId(p);
                    if (string.IsNullOrEmpty(pid))
                    {
                        continue;
                    }

                    MapWorldPosToDerbyCoords(grid, pos, out int t, out int r, out int c);
                    HotPotatoRivalsScratch.Add(new HotPotatoRivalSample
                    {
                        PeerId = pid,
                        Tier = t,
                        X = pos.x,
                        Z = pos.z,
                        Row = r,
                        Col = c,
                        IsHolder = hpSim.IsHolder(pid)
                    });
                }
            }

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState b = ActiveBots[i];
                if (b == null || !b.IsAlive || b.Role != DeathrunRole.DerbySkater)
                {
                    continue;
                }

                HotPotatoRivalsScratch.Add(new HotPotatoRivalSample
                {
                    PeerId = b.BotPeerId,
                    Tier = b.DerbyTier,
                    X = b.Position.x,
                    Z = b.Position.z,
                    Row = b.DerbyRow,
                    Col = b.DerbyCol,
                    IsHolder = hpSim.IsHolder(b.BotPeerId)
                });
            }
        }

        private static bool TryResolveHotPotatoSamplePos(string peerId, out Vector3 worldPos)
        {
            worldPos = Vector3.zero;
            if (string.IsNullOrEmpty(peerId))
            {
                return false;
            }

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

                    string pid = DeathrunCombatFirewall.ResolveNormalizedPeerId(p);
                    if (DeathrunPeerIdHelper.AreSamePeer(pid, peerId))
                    {
                        worldPos = p.transform.position;
                        return true;
                    }
                }
            }

            return TryGetBotPositionByPeerId(peerId, out worldPos);
        }

        private static void PopulateDerbySharedSamples(DerbyGridSimulation grid)
        {
            DerbyBombsScratch.Clear();
            IReadOnlyList<DerbyBombRecord> bombs = grid.ActiveBombs;
            for (int i = 0; i < bombs.Count; i++)
            {
                DerbyBombRecord b = bombs[i];
                if (b != null && !b.Detonated)
                {
                    DerbyBombsScratch.Add(new DerbyActiveBombSample
                    {
                        Tier = b.Tier,
                        Row = b.Row,
                        Col = b.Col,
                        BlastRange = b.BlastRange,
                        FuseRemainingSec = b.FuseRemaining
                    });
                }
            }

            DerbyPowerupsScratch.Clear();
            IReadOnlyList<DerbyGridCell> cells = grid.AllCells;
            for (int i = 0; i < cells.Count; i++)
            {
                DerbyGridCell c = cells[i];
                if (c != null && c.Powerup.HasValue)
                {
                    DerbyPowerupsScratch.Add(new DerbyPowerupSample
                    {
                        Tier = c.Tier,
                        Row = c.Row,
                        Col = c.Col,
                        Type = c.Powerup.Value
                    });
                }
            }
        }

        private static void PopulateDerbyRivalsForBot(DerbyGridSimulation grid, SimulatedBotState self)
        {
            DerbyRivalsScratch.Clear();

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
                    if (pos.y < DeathrunCourseManager.ActiveDerbyKillFloorY)
                    {
                        continue;
                    }

                    MapWorldPosToDerbyCoords(grid, pos, out int t, out int r, out int c);
                    DerbyRivalsScratch.Add(new DerbyRivalSample { Tier = t, X = pos.x, Z = pos.z, Row = r, Col = c });
                }
            }

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState other = ActiveBots[i];
                if (other == null || !other.IsAlive || other == self || other.Role != DeathrunRole.DerbySkater)
                {
                    continue;
                }

                DerbyRivalsScratch.Add(new DerbyRivalSample
                {
                    Tier = other.DerbyTier,
                    X = other.Position.x,
                    Z = other.Position.z,
                    Row = other.DerbyRow,
                    Col = other.DerbyCol
                });
            }
        }

        private static void PerformDerbyBotSledgeSwing(SimulatedBotState bot, DeathrunBalanceData cfg)
        {
            float knockForce = 14.5f * Mathf.Clamp(cfg.DerbyKnockbackMultiplier / 2.6f, 0.5f, 3.0f);
            float rangeSq = DerbyBotBrain.SledgeSwingRangeMeters * DerbyBotBrain.SledgeSwingRangeMeters;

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

                    Vector3 delta = p.transform.position - bot.Position;
                    if (delta.sqrMagnitude <= rangeSq)
                    {
                        Vector3 push = (new Vector3(delta.x, 0f, delta.z).normalized + new Vector3(0f, 0.35f, 0f)).normalized;
                        ApplyBotPushToHuman(p, push * knockForce, stunSec: 0.25f);
                        return;
                    }
                }
            }

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState other = ActiveBots[i];
                if (other == null || !other.IsAlive || other == bot || other.Role != DeathrunRole.DerbySkater)
                {
                    continue;
                }

                Vector3 delta = other.Position - bot.Position;
                if (delta.sqrMagnitude <= rangeSq)
                {
                    Vector3 push = (new Vector3(delta.x, 0f, delta.z).normalized + new Vector3(0f, 0.35f, 0f)).normalized;
                    other.Velocity += push * (knockForce * 0.7f);
                    other.IsGrounded = false;
                    return;
                }
            }
        }

        // --------------------------------------------------------------------
        // Physics, Outfit & Network Sync Helpers
        // --------------------------------------------------------------------

        private static void IntegrateGravityAndGround(SimulatedBotState bot, float dt)
        {
            bool wasGrounded = bot.IsGrounded;
            bot.Velocity.y += BotGravity * dt;
            bot.Position += bot.Velocity * dt;

            bool hasPieceHit = ProbePieceDeckOrStairGround(bot, bot.Position, out float pieceHitY);
            bool hasTerrainGround = ProbeZoneTerrainGround(bot.Position, out float terrainGroundY);

            float snappedY = DeathrunBotNavMath.ComputeSmoothedVerticalSnap(
                bot.Position.y,
                bot.Velocity.y,
                wasGrounded,
                hasPieceHit,
                pieceHitY,
                hasTerrainGround,
                terrainGroundY,
                dt,
                out bool grounded,
                out _);

            if (grounded)
            {
                bot.Position.y = snappedY;
                if (bot.Velocity.y < 0f)
                {
                    bot.Velocity.y = 0f;
                }

                bot.IsGrounded = true;
            }
            else
            {
                bot.IsGrounded = false;
            }

            // Grounded DraugrSiege Hearth-Guards stay afloat at 29.6f when stepping into shallow coastal/pond water (< 29.8f)
            if (bot.IsEinherjarGuard &&
                DeathrunBotNavMath.ComputeWaterRecoverySteer(
                    _mode,
                    DeathrunCourseManager.ActivePlacementKind,
                    DeathrunCourseManager.IsOpenWorldSiegeActive,
                    ToVec3Data(bot.Position),
                    ToVec3Data(_courseOrigin),
                    out _,
                    out float swimClampedY))
            {
                bot.Position.y = swimClampedY;
                if (bot.Velocity.y < 0f)
                {
                    bot.Velocity.y = 0f;
                }

                bot.IsGrounded = true;
                bot.IsRecoveringFromWater = true;
            }
            else
            {
                bot.IsRecoveringFromWater = false;
            }

            bot.Speed = new Vector2(bot.Velocity.x, bot.Velocity.z).magnitude;
        }

        private static bool HasGroundAt(SimulatedBotState bot, Vector3 probePos, out float groundY)
        {
            groundY = probePos.y;
            bool hasPiece = ProbePieceDeckOrStairGround(bot, probePos, out float pieceY);
            bool hasTerrain = ProbeZoneTerrainGround(probePos, out float terrainY);

            bool pieceInRange = hasPiece &&
                                (pieceY - probePos.y) <= DeathrunBotNavMath.MaxStepUpHeightMeters &&
                                (probePos.y - pieceY) <= DeathrunBotNavMath.MaxSnapDownDistanceMeters;
            bool terrainInRange = hasTerrain &&
                                  (terrainY - probePos.y) <= DeathrunBotNavMath.MaxStepUpHeightMeters &&
                                  (probePos.y - terrainY) <= DeathrunBotNavMath.MaxSnapDownDistanceMeters;

            if (pieceInRange && terrainInRange)
            {
                groundY = Mathf.Max(pieceY, terrainY);
                return true;
            }

            if (pieceInRange)
            {
                groundY = pieceY;
                return true;
            }

            if (terrainInRange)
            {
                groundY = terrainY;
                return true;
            }

            return false;
        }

        private static bool ProbePieceDeckOrStairGround(SimulatedBotState bot, Vector3 probePos, out float hitY)
        {
            hitY = probePos.y;
            Vector3 rayOrigin = new Vector3(
                probePos.x,
                probePos.y + DeathrunBotNavMath.OverheadCeilingIgnoreHeightMeters + 0.25f,
                probePos.z);
            float rayLength = DeathrunBotNavMath.OverheadCeilingIgnoreHeightMeters + 0.25f + DeathrunBotNavMath.MaxSnapDownDistanceMeters;
            int hits = Physics.RaycastNonAlloc(rayOrigin, Vector3.down, GroundHitScratch, rayLength);

            float bestY = float.MinValue;
            bool found = false;
            Collider ownCol = bot.Avatar != null ? bot.Avatar.HitCollider : null;

            for (int i = 0; i < hits; i++)
            {
                RaycastHit h = GroundHitScratch[i];
                if (h.collider == null || h.collider.isTrigger || h.collider == ownCol)
                {
                    continue;
                }

                if (h.collider.GetComponentInParent<DeathrunBotAvatar>() != null ||
                    h.collider.GetComponentInParent<Character>() != null)
                {
                    continue;
                }

                float deltaY = h.point.y - probePos.y;
                if (deltaY > DeathrunBotNavMath.OverheadCeilingIgnoreHeightMeters ||
                    deltaY > DeathrunBotNavMath.MaxStepUpHeightMeters)
                {
                    continue;
                }

                if (h.normal.y < 0.45f)
                {
                    continue;
                }

                if (h.point.y > bestY)
                {
                    bestY = h.point.y;
                    found = true;
                }
            }

            if (found)
            {
                hitY = bestY;
            }

            return found;
        }

        private static bool ProbeZoneTerrainGround(Vector3 probePos, out float groundY)
        {
            groundY = probePos.y;
            if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(probePos, out float zgY))
            {
                groundY = zgY;
                return true;
            }

            return false;
        }

        private static void ResetStuckTracking(SimulatedBotState bot)
        {
            if (bot == null)
            {
                return;
            }

            bot.HasStuckCheckOrigin = false;
            bot.StuckCheckTimerSec = 0f;
            bot.UnwedgeActiveTimerSec = 0f;
            bot.UnwedgeAttempts = 0;
        }

        private static Vector3 ApplyObstacleAndUnwedgeSteer(
            SimulatedBotState bot,
            Vector3 desiredHorizDir,
            float dt,
            bool allowProgressTracking)
        {
            Vec3Data desiredNorm = DeathrunBotNavMath.NormalizeHorizontal(new Vec3Data(desiredHorizDir.x, 0f, desiredHorizDir.z));
            if (desiredNorm.Equals(Vec3Data.Zero))
            {
                ResetStuckTracking(bot);
                return Vector3.zero;
            }

            Vec3Data activeHeading = desiredNorm;

            if (bot.UnwedgeActiveTimerSec > 0f)
            {
                bot.UnwedgeActiveTimerSec = Mathf.Max(0f, bot.UnwedgeActiveTimerSec - dt);
                Vec3Data uw = DeathrunBotNavMath.NormalizeHorizontal(new Vec3Data(bot.UnwedgeDir.x, 0f, bot.UnwedgeDir.z));
                if (!uw.Equals(Vec3Data.Zero))
                {
                    activeHeading = uw;
                }
            }
            else if (allowProgressTracking)
            {
                if (!bot.HasStuckCheckOrigin)
                {
                    bot.StuckCheckOrigin = bot.Position;
                    bot.HasStuckCheckOrigin = true;
                    bot.StuckCheckTimerSec = 0f;
                }
                else
                {
                    bot.StuckCheckTimerSec += dt;
                    if (bot.StuckCheckTimerSec >= DeathrunBotNavMath.StuckCheckWindowSec)
                    {
                        if (DeathrunBotNavMath.IsHorizontallyStuck(
                            ToVec3Data(bot.StuckCheckOrigin),
                            ToVec3Data(bot.Position),
                            bot.StuckCheckTimerSec))
                        {
                            ProbeWhiskers(
                                bot,
                                desiredNorm,
                                out _,
                                out _,
                                out bool lBlocked,
                                out _,
                                out bool rBlocked,
                                out _);

                            Vec3Data unwedge = DeathrunBotNavMath.ComputeUnwedgeHeading(
                                desiredNorm,
                                bot.UnwedgeAttempts,
                                bot.BotId,
                                leftClear: !lBlocked,
                                rightClear: !rBlocked);

                            bot.UnwedgeDir = new Vector3(unwedge.X, 0f, unwedge.Z);
                            bot.UnwedgeActiveTimerSec = 0.85f;
                            bot.UnwedgeAttempts++;
                            activeHeading = unwedge;
                        }
                        else
                        {
                            bot.UnwedgeAttempts = 0;
                        }

                        bot.StuckCheckOrigin = bot.Position;
                        bot.StuckCheckTimerSec = 0f;
                    }
                }
            }

            ProbeWhiskers(
                bot,
                activeHeading,
                out bool fwdBlocked,
                out float fwdClear,
                out bool leftBlocked,
                out float leftClear,
                out bool rightBlocked,
                out float rightClear);

            int tieBreakSign = (bot.BotId % 2 == 0) ? 1 : -1;
            Vec3Data steered = DeathrunBotNavMath.ComputeWhiskerSteerDirection(
                activeHeading,
                fwdBlocked,
                leftBlocked,
                rightBlocked,
                fwdClear,
                leftClear,
                rightClear,
                tieBreakSign);

            return new Vector3(steered.X, 0f, steered.Z);
        }

        private static void ProbeWhiskers(
            SimulatedBotState bot,
            Vec3Data forwardDir,
            out bool fwdBlocked,
            out float fwdClearDist,
            out bool leftBlocked,
            out float leftClearDist,
            out bool rightBlocked,
            out float rightClearDist)
        {
            Vector3 origin = bot.Position + (Vector3.up * 0.95f);
            Vec3Data leftDir = DeathrunBotNavMath.RotateHorizontalXZ(forwardDir, -DeathrunBotNavMath.WhiskerSideAngleDeg);
            Vec3Data rightDir = DeathrunBotNavMath.RotateHorizontalXZ(forwardDir, DeathrunBotNavMath.WhiskerSideAngleDeg);

            fwdBlocked = ProbeSingleWhisker(
                bot,
                origin,
                new Vector3(forwardDir.X, 0f, forwardDir.Z),
                DeathrunBotNavMath.WhiskerForwardRangeMeters,
                out fwdClearDist);
            leftBlocked = ProbeSingleWhisker(
                bot,
                origin,
                new Vector3(leftDir.X, 0f, leftDir.Z),
                DeathrunBotNavMath.WhiskerSideRangeMeters,
                out leftClearDist);
            rightBlocked = ProbeSingleWhisker(
                bot,
                origin,
                new Vector3(rightDir.X, 0f, rightDir.Z),
                DeathrunBotNavMath.WhiskerSideRangeMeters,
                out rightClearDist);
        }

        private static bool ProbeSingleWhisker(
            SimulatedBotState bot,
            Vector3 origin,
            Vector3 dir,
            float maxDist,
            out float clearDist)
        {
            clearDist = maxDist;
            if (dir.sqrMagnitude < 0.0001f)
            {
                return false;
            }

            int hits = Physics.RaycastNonAlloc(origin, dir.normalized, WhiskerHitScratch, maxDist);
            Collider ownCol = bot.Avatar != null ? bot.Avatar.HitCollider : null;
            bool blocked = false;
            float closest = maxDist;

            for (int i = 0; i < hits; i++)
            {
                RaycastHit h = WhiskerHitScratch[i];
                if (h.collider == null || h.collider.isTrigger || h.collider == ownCol)
                {
                    continue;
                }

                if (h.collider.GetComponentInParent<DeathrunBotAvatar>() != null ||
                    h.collider.GetComponentInParent<Character>() != null)
                {
                    continue;
                }

                // Ignore walkable ramps/stairs so Siege guards climb steps instead of treating them as walls
                if (h.normal.y >= 0.65f)
                {
                    continue;
                }

                if (h.distance < closest)
                {
                    closest = h.distance;
                    blocked = true;
                }
            }

            clearDist = closest;
            return blocked;
        }

        private static Vec3Data ToVec3Data(Vector3 v)
        {
            return new Vec3Data(v.x, v.y, v.z);
        }

        private static int SafeItemHash(string itemName, string fallbackItemName = "")
        {
            if (ObjectDB.instance != null)
            {
                return VikingVisualCloneFactory.ResolveSafeHashOrZero(itemName, fallbackItemName);
            }

            return VikingVisualCloneFactory.HashOrZero(itemName);
        }

        private static bool IsInsideCourseIceZone(Vector3 worldPos)
        {
            if (_course == null || _course.IceZones == null || _course.IceZones.Count == 0)
            {
                return false;
            }

            Vector3 rel = worldPos - _courseOrigin;
            var local = new Vec3Data(rel.x, rel.y, rel.z);
            for (int i = 0; i < _course.IceZones.Count; i++)
            {
                if (_course.IceZones[i] != null && _course.IceZones[i].Contains(local))
                {
                    return true;
                }
            }

            return false;
        }

        private static void UpdateBotActionFlags(SimulatedBotState bot, float dt)
        {
            if (bot.AttackFlagTimerSec > 0f) bot.AttackFlagTimerSec = Mathf.Max(0f, bot.AttackFlagTimerSec - dt);
            if (bot.BombThrowFlagTimerSec > 0f) bot.BombThrowFlagTimerSec = Mathf.Max(0f, bot.BombThrowFlagTimerSec - dt);
            if (bot.InteractFlagTimerSec > 0f) bot.InteractFlagTimerSec = Mathf.Max(0f, bot.InteractFlagTimerSec - dt);
            if (bot.RepairFlagTimerSec > 0f) bot.RepairFlagTimerSec = Mathf.Max(0f, bot.RepairFlagTimerSec - dt);
            if (bot.EmoteLaughTimerSec > 0f) bot.EmoteLaughTimerSec = Mathf.Max(0f, bot.EmoteLaughTimerSec - dt);
            if (bot.EmoteChallengeTimerSec > 0f) bot.EmoteChallengeTimerSec = Mathf.Max(0f, bot.EmoteChallengeTimerSec - dt);

            byte flags = 0;
            if (!bot.IsGrounded) flags |= VikingVisualCloneFactory.ActionFlagJumping;
            if (bot.AttackFlagTimerSec > 0f) flags |= VikingVisualCloneFactory.ActionFlagAttacking;
            if (bot.IsGrappling) flags |= VikingVisualCloneFactory.ActionFlagGrappling;
            if (bot.RepairFlagTimerSec > 0f) flags |= VikingVisualCloneFactory.ActionFlagRepairing;
            if (bot.EmoteLaughTimerSec > 0f) flags |= VikingVisualCloneFactory.ActionFlagEmoteLaugh;
            if (bot.EmoteChallengeTimerSec > 0f) flags |= VikingVisualCloneFactory.ActionFlagEmoteChallenge;
            if (bot.BombThrowFlagTimerSec > 0f) flags |= VikingVisualCloneFactory.ActionFlagBombThrow;
            if (bot.InteractFlagTimerSec > 0f) flags |= VikingVisualCloneFactory.ActionFlagInteracting;
            bot.ActionFlags = flags;
        }

        private static void BroadcastBotSyncServer()
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            BotSyncOutScratch.Clear();
            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState b = ActiveBots[i];
                if (b == null)
                {
                    continue;
                }

                BotSyncOutScratch.Add(new DeathrunBotSyncEntry
                {
                    BotId = b.BotId,
                    Role = (byte)b.Role,
                    DisplayName = b.DisplayName,
                    PosX = b.Position.x,
                    PosY = b.Position.y,
                    PosZ = b.Position.z,
                    YawDeg = b.YawDeg,
                    Speed = b.Speed,
                    ActionFlags = b.ActionFlags,
                    WeaponHash = b.WeaponHash,
                    ChestHash = b.ChestHash,
                    LegHash = b.LegHash,
                    HelmetHash = b.HelmetHash,
                    CapeHash = b.CapeHash,
                    ShieldHash = b.ShieldHash,
                    HairHash = b.HairHash,
                    BeardHash = b.BeardHash,
                    Hp = b.Hp,
                    MaxHp = b.MaxHp,
                    IsAlive = b.IsAlive
                });
            }

            DeathrunRpcBus.BroadcastBotSync(BotSyncOutScratch);
        }

        private static SimulatedBotState CreateBotState(
            int botId,
            string peerId,
            string displayName,
            DeathrunRole role,
            Vector3 pos,
            float maxHp)
        {
            return new SimulatedBotState
            {
                BotId = botId,
                BotPeerId = peerId,
                DisplayName = displayName,
                Role = role,
                IsAlive = true,
                Position = pos,
                Hp = maxHp,
                MaxHp = maxHp
            };
        }

        private static void AttachPhysicalAvatar(SimulatedBotState bot)
        {
            if (bot == null)
            {
                return;
            }

            var root = new GameObject("DR_BotAvatar_" + bot.BotId);
            root.transform.position = bot.Position;

            CapsuleCollider col = root.AddComponent<CapsuleCollider>();
            col.radius = 0.42f;
            col.height = 1.85f;
            col.center = new Vector3(0f, 0.92f, 0f);
            col.isTrigger = false;

            DeathrunBotAvatar avatar = root.AddComponent<DeathrunBotAvatar>();
            avatar.State = bot;
            avatar.HitCollider = col;

            bot.Avatar = avatar;
            bot.VisualProxy = root;
        }

        private static void SyncAvatarTransform(SimulatedBotState bot)
        {
            if (bot?.Avatar == null)
            {
                return;
            }

            GameObject go = bot.Avatar.gameObject;
            if (go.activeSelf != bot.IsAlive)
            {
                go.SetActive(bot.IsAlive);
            }

            if (bot.IsAlive)
            {
                go.transform.position = bot.Position;
                go.transform.rotation = Quaternion.Euler(0f, bot.YawDeg, 0f);
            }
        }

        private static void EliminateBotServer(SimulatedBotState bot)
        {
            if (bot == null || !bot.IsAlive)
            {
                return;
            }

            bot.IsAlive = false;
            bot.Hp = 0f;
            SyncAvatarTransform(bot);
            OnBotEliminated?.Invoke(bot.BotPeerId);
        }

        private static void AssignRoleOutfit(SimulatedBotState bot, DeathrunRole role, bool isEinherjar, int variantIndex)
        {
            bot.HairHash = SafeItemHash(HairNames[Math.Abs(variantIndex) % HairNames.Length], "Hair1");
            bot.BeardHash = SafeItemHash(BeardNames[Math.Abs(variantIndex) % BeardNames.Length], string.Empty);

            if (role == DeathrunRole.Loki)
            {
                bot.HelmetHash = SafeItemHash("HelmetMage", "HelmetLeather");
                bot.ChestHash = SafeItemHash("ArmorMageChest", "ArmorLeatherChest");
                bot.LegHash = SafeItemHash("ArmorMageLegs", "ArmorLeatherLegs");
                bot.CapeHash = SafeItemHash("CapeFeather", "CapeDeerHide");
                bot.WeaponHash = SafeItemHash("StaffFireball", "Club");
                bot.ShieldHash = 0;
            }
            else if (isEinherjar)
            {
                bot.HelmetHash = SafeItemHash("HelmetPadded", "HelmetIron");
                bot.ChestHash = SafeItemHash("ArmorWolfChest", "ArmorIronChest");
                bot.LegHash = SafeItemHash("ArmorWolfLegs", "ArmorIronLegs");
                bot.CapeHash = SafeItemHash("CapeWolf", "CapeDeerHide");
                bot.WeaponHash = variantIndex % 2 == 0
                    ? SafeItemHash("AxeBlackMetal", "AxeIron")
                    : SafeItemHash("SwordBlackmetal", "SwordIron");
                bot.ShieldHash = SafeItemHash("ShieldBlackmetal", "ShieldWood");
            }
            else if (role == DeathrunRole.DerbySkater)
            {
                bot.HelmetHash = SafeItemHash("HelmetDrake", "HelmetIron");
                bot.ChestHash = SafeItemHash("ArmorCarapaceChest", "ArmorIronChest");
                bot.LegHash = SafeItemHash("ArmorCarapaceLegs", "ArmorIronLegs");
                bot.CapeHash = SafeItemHash("CapeLinen", "CapeDeerHide");
                bot.WeaponHash = SafeItemHash("SledgeIron", "Club");
                bot.ShieldHash = 0;
            }
            else
            {
                bot.HelmetHash = SafeItemHash(variantIndex % 2 == 0 ? "HelmetFenring" : "HelmetTrollLeather", "HelmetLeather");
                bot.ChestHash = SafeItemHash("ArmorFenringChest", "ArmorLeatherChest");
                bot.LegHash = SafeItemHash("ArmorFenringLegs", "ArmorLeatherLegs");
                bot.CapeHash = SafeItemHash("CapeLinen", "CapeDeerHide");
                bot.WeaponHash = SafeItemHash("KnifeSilver", "KnifeFlint");
                bot.ShieldHash = 0;
            }
        }

        private static void AssignFinaleWeaponOutfit(SimulatedBotState bot, DeathrunFinaleMode mode)
        {
            switch (mode)
            {
                case DeathrunFinaleMode.CrowbarShoveBridge:
                    bot.WeaponHash = SafeItemHash("SledgeIron", "Club");
                    break;
                case DeathrunFinaleMode.CatapultBasketDuel:
                    bot.WeaponHash = SafeItemHash("SledgeIron", "Club");
                    break;
                case DeathrunFinaleMode.InstagibArbalest:
                    bot.WeaponHash = SafeItemHash("CrossbowArbalest", "Bow");
                    break;
                case DeathrunFinaleMode.AsksvinSkyJoust:
                    bot.WeaponHash = SafeItemHash("SpearCarapace", "SpearFlint");
                    break;
                case DeathrunFinaleMode.VikingKnifePit:
                default:
                    bot.WeaponHash = SafeItemHash("KnifeSilver", "KnifeFlint");
                    break;
            }
        }

        private static Player FindNearestAliveHumanOpponent(Vector3 fromPos)
        {
            List<Player> players = Player.GetAllPlayers();
            if (players == null)
            {
                return null;
            }

            Func<string, DeathrunRole> roleResolver = DeathrunCombatFirewall.ResolvePlayerRole;
            Player best = null;
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < players.Count; i++)
            {
                Player p = players[i];
                if (p == null || p.IsDead() || p.transform.position.y < DeathrunCourseManager.ActiveKillFloorY)
                {
                    continue;
                }

                if (roleResolver != null)
                {
                    string pid = DeathrunCombatFirewall.ResolveNormalizedPeerId(p);
                    if (roleResolver(pid) == DeathrunRole.Spectator)
                    {
                        continue;
                    }
                }

                float dSq = (p.transform.position - fromPos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = p;
                }
            }

            return best;
        }

        private static SimulatedBotState FindNearestAliveDuelistBotOpponent(SimulatedBotState self)
        {
            if (self == null)
            {
                return null;
            }

            SimulatedBotState bestOpposingRole = null;
            float bestOpposingDistSq = float.MaxValue;
            SimulatedBotState bestAny = null;
            float bestAnyDistSq = float.MaxValue;

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState other = ActiveBots[i];
                if (other == null || other == self || !other.IsAlive || !other.IsFinaleDuelist ||
                    other.Position.y < DeathrunCourseManager.ActiveKillFloorY)
                {
                    continue;
                }

                float dSq = (other.Position - self.Position).sqrMagnitude;
                if (other.Role != self.Role)
                {
                    if (dSq < bestOpposingDistSq)
                    {
                        bestOpposingDistSq = dSq;
                        bestOpposingRole = other;
                    }
                }
                else if (dSq < bestAnyDistSq)
                {
                    bestAnyDistSq = dSq;
                    bestAny = other;
                }
            }

            return bestOpposingRole ?? bestAny;
        }

        private static void ApplyBotDamageAndPushToBot(SimulatedBotState targetBot, float damage, Vector3 impulse)
        {
            if (targetBot == null || !targetBot.IsAlive)
            {
                return;
            }

            var hit = new HitData();
            if (damage > 0f)
            {
                hit.m_damage.m_blunt = damage;
            }

            hit.m_point = targetBot.Position + Vector3.up;
            hit.m_dir = impulse.sqrMagnitude > 0.001f ? impulse.normalized : Vector3.forward;
            hit.m_pushForce = impulse.magnitude;
            ApplyHitToBotServer(targetBot, hit);
        }

        private static void InitializeBotPersonality(SimulatedBotState bot, int index, int totalCount)
        {
            if (bot == null)
            {
                return;
            }

            bot.BaseLaneOffsetX = DeathrunBotNavMath.ComputeViaductLaneOffsetX(index, Math.Max(1, totalCount), 2.0f);
            bot.ActiveLaneOffsetX = bot.BaseLaneOffsetX;
            bot.SpeedMultiplier = 0.95f + ((float)BotRng.NextDouble() * 0.10f);
            bot.CautionBufferMeters = 0.80f + ((float)BotRng.NextDouble() * 1.25f);
            bot.ReactionJitterSec = 0.06f + ((float)BotRng.NextDouble() * 0.22f);
            bot.WeavePhase = (float)(BotRng.NextDouble() * Math.PI * 2.0);
            bot.WeaveFreq = 1.3f + ((float)BotRng.NextDouble() * 1.1f);
            bot.IntraTileOffsetX = (float)((BotRng.NextDouble() * 0.96) - 0.48);
            bot.IntraTileOffsetZ = (float)((BotRng.NextDouble() * 0.96) - 0.48);
            bot.BaitCooldownSec = 0.8f + ((float)BotRng.NextDouble() * 1.4f);
            bot.SprintHopCooldownSec = 1.8f + ((float)BotRng.NextDouble() * 2.6f);
            bot.LokiTrapJitterSec = (float)((BotRng.NextDouble() * 0.16) - 0.08);
            bot.LokiPacingPhase = (float)(BotRng.NextDouble() * Math.PI * 2.0);
        }

        private static float JitterCooldown(float baseSeconds)
        {
            return baseSeconds * (0.85f + ((float)BotRng.NextDouble() * 0.30f));
        }

        private static Vector3 ComputeIntraTileWeaveTarget(
            SimulatedBotState bot,
            DerbyGridSimulation grid,
            DerbyGridCell targetCell,
            float dt)
        {
            Vector3 center = new Vector3(targetCell.WorldX, targetCell.WorldY, targetCell.WorldZ);
            bot.WeavePhase += dt * bot.WeaveFreq;

            float weaveX = Mathf.Clamp((Mathf.Cos(bot.WeavePhase) * 0.40f) + (bot.IntraTileOffsetX * 0.20f), -0.48f, 0.48f);
            float weaveZ = Mathf.Clamp((Mathf.Sin(bot.WeavePhase * 0.85f) * 0.40f) + (bot.IntraTileOffsetZ * 0.20f), -0.48f, 0.48f);
            Vector3 candidate = new Vector3(center.x + weaveX, center.y, center.z + weaveZ);

            if (grid != null &&
                grid.TryGetCellAtWorldPos(candidate.x, candidate.y, candidate.z, out DerbyGridCell check, intactOnly: true) &&
                check != null)
            {
                return candidate;
            }

            return center;
        }

        private static Vector3 ApplyArenaPersonalSeparation(
            SimulatedBotState self,
            DerbyGridSimulation grid,
            Vector3 desiredDir)
        {
            if (desiredDir.sqrMagnitude < 0.001f)
            {
                return desiredDir;
            }

            NeighborKinematicsScratch.Clear();
            float maxDistSq = 6.5f * 6.5f;

            for (int i = 0; i < ActiveBots.Count; i++)
            {
                SimulatedBotState other = ActiveBots[i];
                if (other == null || !other.IsAlive || other == self || other.Role != DeathrunRole.DerbySkater)
                {
                    continue;
                }

                if (Mathf.Abs(other.Position.y - self.Position.y) > 4.0f)
                {
                    continue;
                }

                float dx = other.Position.x - self.Position.x;
                float dz = other.Position.z - self.Position.z;
                if (((dx * dx) + (dz * dz)) <= maxDistSq)
                {
                    NeighborKinematicsScratch.Add((other.Position.x, other.Position.z, other.Velocity.x, other.Velocity.z));
                }
            }

            List<Player> players = Player.GetAllPlayers();
            Func<string, DeathrunRole> roleResolver = DeathrunCombatFirewall.ResolvePlayerRole;
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p == null || p.IsDead())
                    {
                        continue;
                    }

                    if (roleResolver != null)
                    {
                        string pid = DeathrunCombatFirewall.ResolveNormalizedPeerId(p);
                        if (roleResolver(pid) == DeathrunRole.Spectator)
                        {
                            continue;
                        }
                    }

                    Vector3 pos = p.transform.position;
                    if (Mathf.Abs(pos.y - self.Position.y) > 4.0f)
                    {
                        continue;
                    }

                    float dx = pos.x - self.Position.x;
                    float dz = pos.z - self.Position.z;
                    if (((dx * dx) + (dz * dz)) <= maxDistSq)
                    {
                        Vector3 vel = p.GetVelocity();
                        NeighborKinematicsScratch.Add((pos.x, pos.z, vel.x, vel.z));
                    }
                }
            }

            if (NeighborKinematicsScratch.Count == 0)
            {
                return desiredDir;
            }

            DeathrunBotNavMath.ComputePersonalSeparationAndOvertakeSteer(
                self.Position.x,
                self.Position.z,
                self.Velocity.x,
                self.Velocity.z,
                desiredDir.x,
                desiredDir.z,
                self.BotId,
                NeighborKinematicsScratch,
                out float outX,
                out float outZ,
                minSeparationMeters: 1.25f,
                overtakeConeMeters: 3.2f);

            Vector3 candidate = new Vector3(outX, 0f, outZ);
            if (candidate.sqrMagnitude <= 0.001f)
            {
                return desiredDir;
            }

            if (grid != null)
            {
                Vector3 probe = self.Position + (candidate * 0.90f);
                if (!grid.TryGetCellAtWorldPos(probe.x, self.Position.y, probe.z, out _, intactOnly: true))
                {
                    return desiredDir;
                }
            }

            return candidate;
        }

        private static bool TryFindNearestHotPotatoHolderPos(int tier, Vector3 fromPos, float maxDistMeters, out Vector3 holderPos)
        {
            holderPos = Vector3.zero;
            float bestDistSq = maxDistMeters * maxDistMeters;
            bool found = false;

            for (int i = 0; i < HotPotatoRivalsScratch.Count; i++)
            {
                HotPotatoRivalSample sample = HotPotatoRivalsScratch[i];
                if (sample == null || !sample.IsHolder || sample.Tier != tier)
                {
                    continue;
                }

                float dx = sample.X - fromPos.x;
                float dz = sample.Z - fromPos.z;
                float dSq = (dx * dx) + (dz * dz);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    holderPos = new Vector3(sample.X, fromPos.y, sample.Z);
                    found = true;
                }
            }

            return found;
        }

        private static void ApplyBotPushToHuman(Player target, Vector3 impulse, float stunSec)
        {
            if (target == null)
            {
                return;
            }

            if (impulse.sqrMagnitude > 0.01f)
            {
                target.ApplyPushback(impulse.normalized, impulse.magnitude);
                ApplyKnockbackToMountedAsksvin(target, impulse);
                long uid = ResolvePeerUidForPlayer(target);
                OnBotPushPlayerPeer?.Invoke(uid, impulse, stunSec);
            }
        }

        private static void ApplyKnockbackToMountedAsksvin(Player targetPlayer, Vector3 impulse)
        {
            if (targetPlayer == null || !targetPlayer.IsAttached() || impulse.sqrMagnitude <= 0.01f)
            {
                return;
            }

            Character mountChar = null;
            IDoodadController doodad = targetPlayer.GetDoodadController();
            if (doodad is Sadle sadle)
            {
                mountChar = sadle.GetCharacter();
            }
            else if (doodad != null)
            {
                Component controlled = doodad.GetControlledComponent();
                if (controlled != null)
                {
                    mountChar = controlled.GetComponentInParent<Character>();
                }
            }

            if (mountChar == null)
            {
                List<Character> allChars = Character.GetAllCharacters();
                if (allChars != null)
                {
                    Vector3 riderPos = targetPlayer.transform.position;
                    float bestDistSq = 4.0f * 4.0f;
                    for (int i = 0; i < allChars.Count; i++)
                    {
                        Character ch = allChars[i];
                        if (ch == null || ch == targetPlayer || ch.IsDead() || ch.IsPlayer())
                        {
                            continue;
                        }

                        bool isRodeoMount = false;
                        if (ch.m_nview != null && ch.m_nview.IsValid())
                        {
                            ZDO zdo = ch.m_nview.GetZDO();
                            if (zdo != null && zdo.GetBool(DeathrunZdoKeys.RodeoMount, false))
                            {
                                isRodeoMount = true;
                            }
                        }

                        if (!isRodeoMount && !ch.IsTamed())
                        {
                            continue;
                        }

                        float distSq = (ch.transform.position - riderPos).sqrMagnitude;
                        if (distSq < bestDistSq)
                        {
                            bestDistSq = distSq;
                            mountChar = ch;
                        }
                    }
                }
            }

            if (mountChar != null && !mountChar.IsDead())
            {
                mountChar.ApplyPushback(impulse.normalized, Mathf.Clamp(impulse.magnitude, 6f, 65f));
            }
        }

        private static void ApplyBotDamageAndPushToHuman(Player target, float damage, Vector3 impulse, bool isPierce)
        {
            if (target == null)
            {
                return;
            }

            if (damage > 0f)
            {
                var hit = new HitData();
                if (isPierce)
                {
                    hit.m_damage.m_pierce = damage;
                }
                else
                {
                    hit.m_damage.m_blunt = damage;
                }

                hit.m_point = target.transform.position + Vector3.up;
                hit.m_dir = impulse.sqrMagnitude > 0.001f ? impulse.normalized : Vector3.forward;
                hit.m_pushForce = impulse.magnitude;
                target.Damage(hit);
            }

            ApplyBotPushToHuman(target, impulse, stunSec: 0.25f);
        }

        private static long ResolvePeerUidForPlayer(Player player)
        {
            if (player == null)
            {
                return 0L;
            }

            ZDOID charId = player.GetZDOID();
            if (ZNet.instance != null)
            {
                List<ZNetPeer> peers = ZNet.instance.GetPeers();
                if (peers != null)
                {
                    for (int i = 0; i < peers.Count; i++)
                    {
                        ZNetPeer peer = peers[i];
                        if (peer != null && !charId.IsNone() && peer.m_characterID == charId)
                        {
                            return peer.m_uid;
                        }
                    }
                }
            }

            return ZDOMan.instance != null ? ZDOMan.GetSessionID() : 0L;
        }

        private static void MapWorldPosToDerbyCoords(
            DerbyGridSimulation grid,
            Vector3 worldPos,
            out int tier,
            out int row,
            out int col)
        {
            if (grid != null && grid.IsGlacierArchipelago)
            {
                if (grid.TryGetCellAtWorldPos(worldPos.x, worldPos.y, worldPos.z, out DerbyGridCell hit, intactOnly: false) &&
                    hit != null)
                {
                    tier = hit.Tier;
                    row = hit.Row;
                    col = hit.Col;
                    return;
                }

                // Fallback: nearest active Tier-0 archipelago floe when mid-leap over an ocean channel
                tier = 0;
                row = grid.Rows / 2;
                col = grid.Cols / 2;
                float bestDistSq = float.MaxValue;
                for (int r = 0; r < grid.Rows; r++)
                {
                    for (int c = 0; c < grid.Cols; c++)
                    {
                        if (!GlacierArchipelagoMath.IsActiveArchipelagoCell(0, r, c))
                        {
                            continue;
                        }

                        DerbyGridCell cell = grid.GetCell(0, r, c);
                        if (cell == null)
                        {
                            continue;
                        }

                        float dx = worldPos.x - cell.WorldX;
                        float dz = worldPos.z - cell.WorldZ;
                        float dSq = (dx * dx) + (dz * dz);
                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            row = r;
                            col = c;
                        }
                    }
                }

                return;
            }

            float spacing = DeathrunCourseManager.GetActiveDerbyTileSpacing();
            float tierSpacing = DerbyGridSimulation.DefaultTierSpacingY;
            float relY = worldPos.y - _courseOrigin.y;
            int fromBottom = Mathf.Clamp(Mathf.RoundToInt(relY / tierSpacing), 0, grid.Tiers - 1);
            tier = (grid.Tiers - 1) - fromBottom;

            float halfRow = (grid.Rows - 1) * 0.5f;
            float halfCol = (grid.Cols - 1) * 0.5f;
            row = Mathf.Clamp(Mathf.RoundToInt(((worldPos.z - _courseOrigin.z) / spacing) + halfRow), 0, grid.Rows - 1);
            col = Mathf.Clamp(Mathf.RoundToInt(((worldPos.x - _courseOrigin.x) / spacing) + halfCol), 0, grid.Cols - 1);
        }

        private static void UpdateYawSmooth(SimulatedBotState bot, Vector3 dir, float dt, float maxTurnDegPerSec = 420f)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude <= 0.001f)
            {
                return;
            }

            float targetYaw = Quaternion.LookRotation(dir.normalized, Vector3.up).eulerAngles.y;
            float maxStep = Mathf.Max(30f, maxTurnDegPerSec) * Mathf.Clamp(dt, 0.001f, 0.1f);
            bot.YawDeg = Mathf.MoveTowardsAngle(bot.YawDeg, targetYaw, maxStep);
        }

        private static void DestroyTaggedZdo(ZDOID zdoid)
        {
            DeathrunCourseManager.DestroyNetworkedZdoSafe(zdoid);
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
