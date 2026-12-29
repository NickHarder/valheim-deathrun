using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Arena;
using ValheimDeathrun.Combat;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using ValheimDeathrun.UI;

namespace ValheimDeathrun.Match
{
    /// <summary>
    /// Server-authoritative match state machine and client runtime controller for all 3
    /// ValheimDeathrun v1.0.0 game modes:
    /// 1. Loki's Gauntlet (Deathrun + 6 traps + checkpoints + Free-Run + PB splits + 4 Finale Duels)
    /// 2. Draugr Barricade Siege (60s Daylight Fortify -> 180s Midnight Storm 4-Wave + Playable Undead -> 25s Extraction)
    /// 3. Ice-Skate &amp; Basalt Knockback Derby (90s 3-tier grid + MelonBombs + Powerups + Clutch Basalt + Sudden Death)
    /// Never uses Queue&lt;T&gt; or ZNet.IsDedicated(); gates all UI/HUD behind !GUIManager.IsHeadless().
    /// </summary>
    public static class DeathrunStateMachine
    {
        private const float StateSyncIntervalSec = 1.0f;
        private const float ScoreboardSyncIntervalSec = 1.5f;
        private const float SuddenDeathRingIntervalSec = 2.5f;
        private const float BalanceMutationDebounceSec = 0.25f;
        private const float DefaultDerbyBlastForce = 18.0f;

        private sealed class PendingUndeadRespawn
        {
            public string PeerId = string.Empty;
            public float RemainingSec;
        }

        private static readonly Dictionary<string, PlayerRecord> ServerPlayers =
            new Dictionary<string, PlayerRecord>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> AntiRepeatLokiHistory = new List<string>(16);
        private static readonly List<PendingUndeadRespawn> PendingUndeadRespawns = new List<PendingUndeadRespawn>(8);
        private static readonly PersonalBestStore PersonalBests = new PersonalBestStore();
        private static readonly SiegeNailBudgetTracker SiegeNails = new SiegeNailBudgetTracker();
        private static readonly System.Random MatchRng = new System.Random();

        private static bool _initialized;
        private static CourseSidecarData _activeCourse;
        private static DerbyGridSimulation _derbyGrid;
        private static string _finaleWinnerPeerId = string.Empty;
        private static string _finaleLokiPeerId = string.Empty;
        private static bool _practiceSoloLoki;
        private static int _configuredBotCount;
        private static float _phaseElapsedSec;
        private static float _stateSyncTimerSec;
        private static float _scoreboardSyncTimerSec;
        private static float _suddenDeathRingTimerSec;
        private static bool _hostBalanceDirty;
        private static float _hostBalanceDebounceSec;

        // Client-side tracking
        private static DeathrunPhase _lastAppliedClientPhase = DeathrunPhase.Idle;
        private static DeathrunRole _lastAppliedClientRole = DeathrunRole.None;
        private static UndeadClass _lastAppliedClientUndead = UndeadClass.FastDraugr;
        private static int _spectatorTargetIndex;
        private static float _spectatorOrbitYaw;
        private static float _spectatorOrbitPitch = 20f;
        private static float _localKillFloorCooldownSec;

        // --------------------------------------------------------------------
        // Synced Client-Visible Public State
        // --------------------------------------------------------------------

        public static DeathrunGameMode CurrentMode { get; private set; } = DeathrunGameMode.LokisGauntlet;
        public static DeathrunPhase CurrentPhase { get; private set; } = DeathrunPhase.Idle;
        public static string ActiveCourseName { get; private set; } = "BifrostRun";
        public static float PhaseRemainingSec { get; private set; }
        public static float RoundElapsedSec { get; private set; }
        public static DeathrunRole LocalRole { get; private set; } = DeathrunRole.None;
        public static UndeadClass LocalUndeadClass { get; private set; } = UndeadClass.FastDraugr;
        public static int LocalNailsRemaining { get; private set; }
        public static int LocalLivesRemaining { get; private set; }
        public static int LocalMaxBombs { get; private set; } = 1;
        public static int LocalActiveBombs { get; private set; }
        public static int LocalBlastRange { get; private set; } = 2;
        public static int LocalBasaltCharges { get; private set; } = 1;
        public static bool IsFreeRunActive { get; private set; }
        public static DeathrunFinaleMode ActiveFinaleMode { get; private set; } = DeathrunFinaleMode.CrowbarShoveBridge;
        public static int ActiveWaveNumber { get; private set; } = 1;
        public static List<PlayerRecord> CachedScoreboard { get; } = new List<PlayerRecord>(16);
        public static float LocalCoursePersonalBestSec { get; private set; }
        public static string SpectatingTargetName { get; private set; } = string.Empty;

        public static bool IsMatchActive =>
            CurrentPhase != DeathrunPhase.Idle && CurrentPhase != DeathrunPhase.Lobby;

        private static string PersonalBestsFilePath =>
            Path.Combine(DeathrunBalanceConfig.GetModConfigDirectory(), "PersonalBests.json");

        // --------------------------------------------------------------------
        // Lifecycle & Callback Wiring
        // --------------------------------------------------------------------

        public static void Initialize()
        {
            if (_initialized)
            {
                return;
            }

            PersonalBests.LoadFromFile(PersonalBestsFilePath);

            DeathrunCourseManager.OnRunnerReachedValhallaPortal = HandleRunnerReachedValhallaPortal;
            DeathrunCourseManager.OnSurvivorReachedExtractionPortal = HandleSurvivorReachedExtractionPortal;
            DeathrunCourseManager.OnSurvivorUsedArsenalCrate = HandleSurvivorUsedArsenalCrate;
            DeathrunCourseManager.OnDerbyPowerupCollected = HandleDerbyPowerupCollected;

            TrapController.OnLocalLeverActivated = HandleLocalLeverActivated;
            TrapController.OnTrapStateBroadcast = HandleTrapStateBroadcast;

            DeathrunCombatFirewall.ResolvePlayerRole = ResolvePlayerRoleByPeerId;
            DeathrunCombatFirewall.ResolveUndeadClass = ResolveUndeadClassByPeerId;
            DeathrunCombatFirewall.TrySpendSiegeNailsServer = TrySpendSiegeNailsForPlacementServer;
            DeathrunCombatFirewall.OnPlayerEliminatedServer = HandlePlayerEliminatedServer;

            DeathrunBotController.TryTriggerTrapCallback =
                trapKey => TrapController.TryTriggerTrapServer(trapKey, DeathrunBalanceConfig.Current, out _);
            DeathrunBotController.IsFreeRunActiveCallback = () => IsFreeRunActive;
            DeathrunBotController.GetDerbyGridCallback = () => _derbyGrid;
            DeathrunBotController.OnDerbyBotDropBomb = HandleDerbyBotDropBombServer;
            DeathrunBotController.OnRunnerBotReachedPortal = HandleRunnerBotReachedPortalServer;
            DeathrunBotController.OnBotEliminated = HandleBotEliminatedServer;
            DeathrunBotController.OnSiegeWaveAdvanced = HandleSiegeWaveAdvancedServer;

            _initialized = true;
        }

        public static void OnShutdown()
        {
            DeathrunBotController.ClearBotsServer();
            DeathrunMovementAndGadgets.ClearAllServerBasaltPads();
            DeathrunCombatFirewall.ResetFirewallState();
            TrapController.ClearTraps();
            SiegeNails.Clear();
            ServerPlayers.Clear();
            PendingUndeadRespawns.Clear();
            CachedScoreboard.Clear();

            _activeCourse = null;
            _derbyGrid = null;
            _hostBalanceDirty = false;
            CurrentPhase = DeathrunPhase.Idle;
            LocalRole = DeathrunRole.None;
            IsFreeRunActive = false;
            PhaseRemainingSec = 0f;
            RoundElapsedSec = 0f;
            ActiveWaveNumber = 1;
            SpectatingTargetName = string.Empty;
            _lastAppliedClientPhase = DeathrunPhase.Idle;
            _lastAppliedClientRole = DeathrunRole.None;

            if (!GUIManager.IsHeadless())
            {
                DeathrunHostMenuModal.Close();
                DeathrunFinaleVoteModal.Close();
            }
        }

        public static List<PersonalBestEntry> GetCourseLeaderboard(string courseName)
        {
            return PersonalBests.GetCourseLeaderboard(courseName);
        }

        public static void NotifyHostBalanceMutated()
        {
            _hostBalanceDirty = true;
            _hostBalanceDebounceSec = BalanceMutationDebounceSec;
        }

        // --------------------------------------------------------------------
        // Server Match Start / Stop / Free-Run
        // --------------------------------------------------------------------

        public static bool StartMatchServer(
            DeathrunGameMode mode,
            string courseName,
            int botCount,
            bool practiceSoloLoki,
            out string feedback)
        {
            feedback = string.Empty;

            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                feedback = "Only the server host can start a ValheimDeathrun match.";
                return false;
            }

            if (!DeathrunCrossModMutex.TryAcquire(out string blockingMod))
            {
                feedback = $"Cannot start ValheimDeathrun while '{blockingMod}' owns {DeathrunConstants.CrossModMutexKey}. Stop {blockingMod} first.";
                return false;
            }

            string resolvedCourse = ResolveCourseForMode(mode, courseName);
            if (!DeathrunCourseManager.LoadAndSpawnCourseServer(resolvedCourse, out CourseSidecarData sidecar))
            {
                DeathrunCrossModMutex.ReleaseIfOwned();
                feedback = $"Failed to load or spawn course '{resolvedCourse}'.";
                return false;
            }

            DeathrunBalanceData bal = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();
            _activeCourse = sidecar;
            CurrentMode = mode;
            ActiveCourseName = sidecar.CourseName;
            _practiceSoloLoki = practiceSoloLoki;
            _configuredBotCount = Math.Max(0, botCount);
            IsFreeRunActive = false;
            TrapController.SetFreeRunActive(false);
            ActiveWaveNumber = 1;
            _finaleWinnerPeerId = string.Empty;
            _finaleLokiPeerId = string.Empty;
            PendingUndeadRespawns.Clear();
            DeathrunMovementAndGadgets.ClearAllServerBasaltPads();

            BuildServerRoster(mode, bal, practiceSoloLoki);

            if (mode == DeathrunGameMode.DraugrSiege)
            {
                SiegeNails.StartingNails = bal.SiegeStartingNails;
                SiegeNails.RepairCostNails = bal.SiegeRepairCostNails;
                SiegeNails.RepairHpAmount = Mathf.RoundToInt(bal.SiegeRepairHpAmount);
                SiegeNails.Clear();
                foreach (PlayerRecord rec in ServerPlayers.Values)
                {
                    SiegeNails.InitializePlayer(rec.PeerId, bal.SiegeStartingNails);
                    rec.NailsRemaining = bal.SiegeStartingNails;
                }
            }
            else if (mode == DeathrunGameMode.KnockbackDerby)
            {
                Vector3 origin = DeathrunCourseManager.CourseOrigin;
                _derbyGrid = new DerbyGridSimulation(
                    DerbyGridSimulation.DefaultTiers,
                    DerbyGridSimulation.DefaultRows,
                    DerbyGridSimulation.DefaultCols,
                    origin.x,
                    origin.y,
                    origin.z,
                    bal.DerbyPowerupDropChance,
                    Environment.TickCount);
                DeathrunCourseManager.SpawnDerbyGridServer(_derbyGrid);
                _suddenDeathRingTimerSec = SuddenDeathRingIntervalSec;
            }
            else
            {
                _derbyGrid = null;
            }

            bool aiLoki = mode == DeathrunGameMode.LokisGauntlet && !HasHumanLoki();
            int effectiveBots = ComputeEffectiveBotCount(mode, _configuredBotCount, practiceSoloLoki);
            DeathrunBotController.SetCourseOrigin(DeathrunCourseManager.CourseOrigin);
            DeathrunBotController.InitializeForRound(mode, sidecar, effectiveBots, aiLoki);
            MergeBotRecordsIntoRoster();

            // Capture local host snapshot immediately if listening on host
            if (!GUIManager.IsHeadless() && Player.m_localPlayer != null && !CharacterSnapshotService.HasActiveSnapshot)
            {
                CharacterSnapshotService.CaptureLocalSnapshot(Player.m_localPlayer);
            }

            // Transition into mode opening phase
            if (mode == DeathrunGameMode.DraugrSiege)
            {
                EnterPhaseServer(DeathrunPhase.Fortify, bal.SiegeFortifyDurationSec);
                DeathrunCourseManager.SetArenaEnvironment("Clear");
            }
            else
            {
                EnterPhaseServer(DeathrunPhase.Prep, bal.PrepDurationSec);
            }

            DeathrunRpcBus.BroadcastBalanceJson(DeathrunBalanceConfig.SerializeToJson(bal));
            BroadcastCurrentMatchState();
            BroadcastCurrentScoreboard();

            feedback = $"Started {mode} on {ActiveCourseName} ({ServerPlayers.Count} participants, AI Loki={(aiLoki ? "ON" : "OFF")}).";
            Jotunn.Logger.LogInfo("[ValheimDeathrun.StateMachine] " + feedback);
            return true;
        }

        public static void StopMatchServer(string reason = "Stopped by host")
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            DeathrunBotController.ClearBotsServer();
            DeathrunMovementAndGadgets.ClearAllServerBasaltPads();
            DeathrunCourseManager.CleanupAllCourseZdosServer();
            DeathrunCourseManager.ResetArenaEnvironment();
            DeathrunCombatFirewall.ResetFirewallState();
            TrapController.SetFreeRunActive(false);

            CurrentPhase = DeathrunPhase.Lobby;
            PhaseRemainingSec = 0f;
            RoundElapsedSec = 0f;
            IsFreeRunActive = false;
            ActiveWaveNumber = 1;
            _activeCourse = null;
            _derbyGrid = null;
            PendingUndeadRespawns.Clear();
            SiegeNails.Clear();

            if (!GUIManager.IsHeadless() && Player.m_localPlayer != null)
            {
                DeathrunMovementAndGadgets.RestorePhysicsDefaults(Player.m_localPlayer);
                if (CharacterSnapshotService.HasActiveSnapshot)
                {
                    CharacterSnapshotService.RestoreLocalSnapshot(Player.m_localPlayer, saveAfterRestore: false);
                }
                DeathrunFinaleVoteModal.Close();
                DeathrunHudOverlay.SetTransientBanner($"Match ended: {reason}", 3.5f);
            }

            BroadcastCurrentMatchState();
            BroadcastCurrentScoreboard();
            DeathrunCrossModMutex.ReleaseIfOwned();
            Jotunn.Logger.LogInfo($"[ValheimDeathrun.StateMachine] Match stopped ({reason}).");
        }

        public static bool ToggleFreeRunServer(long senderPeerId)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return false;
            }

            if (CurrentMode != DeathrunGameMode.LokisGauntlet ||
                (CurrentPhase != DeathrunPhase.Prep && CurrentPhase != DeathrunPhase.Running))
            {
                return false;
            }

            string senderId = DeathrunRpcBus.ResolvePeerId(senderPeerId);
            bool isHostOrAdmin = DeathrunRpcBus.IsPeerHostOrAdmin(senderPeerId);
            bool isLoki = ServerPlayers.TryGetValue(senderId, out PlayerRecord rec) && rec.Role == DeathrunRole.Loki;
            if (!isHostOrAdmin && !isLoki)
            {
                return false;
            }

            IsFreeRunActive = !IsFreeRunActive;
            TrapController.SetFreeRunActive(IsFreeRunActive);
            BroadcastCurrentMatchState();

            string msg = IsFreeRunActive
                ? "LOKI DECLARED FREE-RUN! All traps disabled — race for the melee finale!"
                : "Free-Run disabled — traps armed!";
            NotifyLocalBannerAndToast(msg);
            return true;
        }

        // --------------------------------------------------------------------
        // Server Tick
        // --------------------------------------------------------------------

        public static void TickServer(float dt)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            if (dt <= 0f)
            {
                return;
            }

            if (_hostBalanceDirty)
            {
                _hostBalanceDebounceSec -= dt;
                if (_hostBalanceDebounceSec <= 0f)
                {
                    _hostBalanceDirty = false;
                    DeathrunBalanceConfig.SaveToDisk(DeathrunBalanceConfig.Current);
                    DeathrunRpcBus.BroadcastBalanceJson(DeathrunBalanceConfig.SerializeToJson(DeathrunBalanceConfig.Current));
                }
            }

            if (!IsMatchActive)
            {
                return;
            }

            DeathrunBalanceData bal = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();
            _phaseElapsedSec += dt;
            PhaseRemainingSec = Mathf.Max(0f, PhaseRemainingSec - dt);

            if (CurrentPhase == DeathrunPhase.Running ||
                CurrentPhase == DeathrunPhase.Siege ||
                CurrentPhase == DeathrunPhase.DerbyActive)
            {
                RoundElapsedSec += dt;
            }

            DeathrunMovementAndGadgets.TickServerBasaltPads(dt);

            if (CurrentMode == DeathrunGameMode.LokisGauntlet)
            {
                TickGauntletServer(dt, bal);
            }
            else if (CurrentMode == DeathrunGameMode.DraugrSiege)
            {
                TickSiegeServer(dt, bal);
            }
            else if (CurrentMode == DeathrunGameMode.KnockbackDerby)
            {
                TickDerbyServer(dt, bal);
            }

            DeathrunBotController.TickServer(dt, CurrentPhase, _phaseElapsedSec, bal);

            _stateSyncTimerSec -= dt;
            if (_stateSyncTimerSec <= 0f)
            {
                _stateSyncTimerSec = StateSyncIntervalSec;
                BroadcastCurrentMatchState();
            }

            _scoreboardSyncTimerSec -= dt;
            if (_scoreboardSyncTimerSec <= 0f)
            {
                _scoreboardSyncTimerSec = ScoreboardSyncIntervalSec;
                BroadcastCurrentScoreboard();
            }
        }

        private static void TickGauntletServer(float dt, DeathrunBalanceData bal)
        {
            if (CurrentPhase == DeathrunPhase.Running)
            {
                TrapController.TickServer(dt, bal);
            }

            if (CurrentPhase == DeathrunPhase.Prep && PhaseRemainingSec <= 0f)
            {
                RoundElapsedSec = 0f;
                EnterPhaseServer(DeathrunPhase.Running, bal.GauntletDurationSec);
                NotifyLocalBannerAndToast("GO! RACE THROUGH LOKI'S GAUNTLET!");
                return;
            }

            if (CurrentPhase == DeathrunPhase.Running)
            {
                if (CountAliveByRole(DeathrunRole.Runner) == 0 && ServerPlayers.Count > 0)
                {
                    AwardRoleWins(DeathrunRole.Loki);
                    EnterPhaseServer(DeathrunPhase.RoundEnd, bal.RoundEndDurationSec);
                    NotifyLocalBannerAndToast("ALL RUNNERS ELIMINATED — LOKI WINS THE ROUND!");
                    return;
                }

                if (PhaseRemainingSec <= 0f)
                {
                    AwardRoleWins(DeathrunRole.Loki);
                    EnterPhaseServer(DeathrunPhase.RoundEnd, bal.RoundEndDurationSec);
                    NotifyLocalBannerAndToast("TIME EXPIRED — LOKI WINS!");
                    return;
                }
            }
            else if (CurrentPhase == DeathrunPhase.FinaleSelect && PhaseRemainingSec <= 0f)
            {
                DeathrunFinaleMode autoPick = IsFreeRunActive
                    ? (MatchRng.Next(0, 2) == 0 ? DeathrunFinaleMode.VikingKnifePit : DeathrunFinaleMode.CrowbarShoveBridge)
                    : (DeathrunFinaleMode)MatchRng.Next(0, 4);
                LaunchFinaleDuelServer(autoPick, bal);
                return;
            }
            else if (CurrentPhase == DeathrunPhase.FinaleDuel)
            {
                bool runnerAlive = !string.IsNullOrEmpty(_finaleWinnerPeerId) &&
                                   ServerPlayers.TryGetValue(_finaleWinnerPeerId, out PlayerRecord rRec) &&
                                   rRec.IsAlive;
                bool lokiAlive = !string.IsNullOrEmpty(_finaleLokiPeerId) &&
                                 ServerPlayers.TryGetValue(_finaleLokiPeerId, out PlayerRecord lRec) &&
                                 lRec.IsAlive;

                if (!lokiAlive)
                {
                    AwardRoleWins(DeathrunRole.Runner);
                    EnterPhaseServer(DeathrunPhase.RoundEnd, bal.RoundEndDurationSec);
                    NotifyLocalBannerAndToast("RUNNER VICTORY IN VALHALLA FINALE!");
                }
                else if (!runnerAlive || PhaseRemainingSec <= 0f)
                {
                    AwardRoleWins(DeathrunRole.Loki);
                    EnterPhaseServer(DeathrunPhase.RoundEnd, bal.RoundEndDurationSec);
                    NotifyLocalBannerAndToast("LOKI PREVAILS IN VALHALLA FINALE!");
                }
            }
            else if (CurrentPhase == DeathrunPhase.RoundEnd && PhaseRemainingSec <= 0f)
            {
                HandleRoundEndTransitionServer();
            }
        }

        private static void TickSiegeServer(float dt, DeathrunBalanceData bal)
        {
            if (CurrentPhase == DeathrunPhase.Fortify && PhaseRemainingSec <= 0f)
            {
                RoundElapsedSec = 0f;
                ActiveWaveNumber = 1;
                DeathrunCourseManager.SetArenaEnvironment("ThunderStorm");
                EnterPhaseServer(DeathrunPhase.Siege, bal.SiegeNightDurationSec);
                NotifyLocalBannerAndToast("MIDNIGHT FALLS! WAVE 1 DRAUGR HORDE APPROACHING!");
                return;
            }

            if (CurrentPhase == DeathrunPhase.Siege)
            {
                ActiveWaveNumber = DeathrunBotController.ComputeSiegeWaveNumber(_phaseElapsedSec, bal.SiegeNightDurationSec);
                TickPendingUndeadRespawns(dt);

                if (CountAliveByRole(DeathrunRole.Survivor) == 0 && ServerPlayers.Count > 0)
                {
                    AwardRoleWins(DeathrunRole.Undead);
                    EnterPhaseServer(DeathrunPhase.RoundEnd, bal.RoundEndDurationSec);
                    NotifyLocalBannerAndToast("THE MEADHALL HAS FALLEN — UNDEAD HORDE WINS!");
                    return;
                }

                if (PhaseRemainingSec <= 0f)
                {
                    DeathrunCourseManager.SetArenaEnvironment("Clear");
                    EnterPhaseServer(DeathrunPhase.Extraction, bal.SiegeExtractionDurationSec);
                    NotifyLocalBannerAndToast("VALKYRIE BIFROST EXTRACTION OPEN! REACH THE COURTYARD PORTAL!");
                    return;
                }
            }
            else if (CurrentPhase == DeathrunPhase.Extraction)
            {
                TickPendingUndeadRespawns(dt);

                int remainingUnextracted = CountUnextractedAliveSurvivors();
                int extracted = CountExtractedSurvivors();

                if (remainingUnextracted == 0)
                {
                    if (extracted > 0)
                    {
                        AwardRoleWins(DeathrunRole.Survivor);
                        NotifyLocalBannerAndToast($"SURVIVORS EXTRACTED ({extracted}) — VIKING VICTORY!");
                    }
                    else
                    {
                        AwardRoleWins(DeathrunRole.Undead);
                        NotifyLocalBannerAndToast("NO SURVIVORS EXTRACTED — UNDEAD HORDE WINS!");
                    }

                    EnterPhaseServer(DeathrunPhase.RoundEnd, bal.RoundEndDurationSec);
                    return;
                }

                if (PhaseRemainingSec <= 0f)
                {
                    if (extracted > 0)
                    {
                        AwardRoleWins(DeathrunRole.Survivor);
                        NotifyLocalBannerAndToast($"EXTRACTION COMPLETE ({extracted} SAVED) — SURVIVORS WIN!");
                    }
                    else
                    {
                        AwardRoleWins(DeathrunRole.Undead);
                        NotifyLocalBannerAndToast("EXTRACTION FAILED — UNDEAD HORDE WINS!");
                    }

                    EnterPhaseServer(DeathrunPhase.RoundEnd, bal.RoundEndDurationSec);
                    return;
                }
            }
            else if (CurrentPhase == DeathrunPhase.RoundEnd && PhaseRemainingSec <= 0f)
            {
                HandleRoundEndTransitionServer();
            }
        }

        private static void TickDerbyServer(float dt, DeathrunBalanceData bal)
        {
            if (CurrentPhase == DeathrunPhase.Prep && PhaseRemainingSec <= 0f)
            {
                RoundElapsedSec = 0f;
                EnterPhaseServer(DeathrunPhase.DerbyActive, bal.DerbyDurationSec);
                NotifyLocalBannerAndToast("SKATE! DROP MELONBOMBS [L] & KNOCK RIVALS INTO THE LAVA!");
                return;
            }

            if (CurrentPhase == DeathrunPhase.DerbyActive && _derbyGrid != null)
            {
                DerbyDetonationResult boom = _derbyGrid.TickBombs(dt);
                if (boom.DetonatedBombs.Count > 0)
                {
                    ProcessDerbyDetonationServer(boom, bal);
                }

                // Sudden Death perimeter crumble when PhaseRemainingSec <= DerbySuddenDeathSec
                if (PhaseRemainingSec <= bal.DerbySuddenDeathSec)
                {
                    _suddenDeathRingTimerSec -= dt;
                    if (_suddenDeathRingTimerSec <= 0f)
                    {
                        _suddenDeathRingTimerSec = SuddenDeathRingIntervalSec;
                        List<DerbyGridCell> crumbled = _derbyGrid.AdvanceSuddenDeathRing();
                        for (int i = 0; i < crumbled.Count; i++)
                        {
                            DerbyGridCell c = crumbled[i];
                            DeathrunCourseManager.DestroyDerbyTileVisualServer(c.Tier, c.Row, c.Col);
                        }
                    }
                }

                int aliveSkaters = CountAliveByRole(DeathrunRole.DerbySkater);
                if ((ServerPlayers.Count > 1 && aliveSkaters <= 1) ||
                    (ServerPlayers.Count == 1 && aliveSkaters == 0) ||
                    PhaseRemainingSec <= 0f)
                {
                    AwardLastStandingDerbyWin();
                    EnterPhaseServer(DeathrunPhase.RoundEnd, bal.RoundEndDurationSec);
                    NotifyLocalBannerAndToast("KNOCKBACK DERBY COMPLETE!");
                    return;
                }
            }
            else if (CurrentPhase == DeathrunPhase.RoundEnd && PhaseRemainingSec <= 0f)
            {
                HandleRoundEndTransitionServer();
            }
        }

        private static void HandleRoundEndTransitionServer()
        {
            bool autoChain = DeathrunConfig.AutoChainRounds != null && DeathrunConfig.AutoChainRounds.Value;
            if (autoChain)
            {
                string nextCourse = PickNextCourse(CurrentMode, ActiveCourseName);
                StartMatchServer(CurrentMode, nextCourse, _configuredBotCount, _practiceSoloLoki, out _);
            }
            else
            {
                StopMatchServer("Round completed");
            }
        }

        // --------------------------------------------------------------------
        // Client Tick & Hotkeys ([F8], [F9], [L], [;])
        // --------------------------------------------------------------------

        public static void TickClient(float dt)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (dt < 0f)
            {
                dt = 0f;
            }

            DeathrunFinaleVoteModal.TickCountdown(dt);

            if (IsMatchActive && (ZNet.instance == null || !ZNet.instance.IsServer()))
            {
                PhaseRemainingSec = Mathf.Max(0f, PhaseRemainingSec - dt);
                if (CurrentPhase == DeathrunPhase.Running ||
                    CurrentPhase == DeathrunPhase.Siege ||
                    CurrentPhase == DeathrunPhase.DerbyActive)
                {
                    RoundElapsedSec += dt;
                }
            }

            HandleGlobalHotkeys();

            Player localPlayer = Player.m_localPlayer;
            if (localPlayer == null)
            {
                return;
            }

            if (!IsMatchActive)
            {
                DeathrunHudOverlay.SetReticleHint(string.Empty, false);
                return;
            }

            // Ensure local player snapshot is captured before participating
            if (!CharacterSnapshotService.HasActiveSnapshot && LocalRole != DeathrunRole.None)
            {
                CharacterSnapshotService.CaptureLocalSnapshot(localPlayer);
            }

            EnsureLocalCourseLoadedClient();
            ApplyLocalPhaseAndRoleTransitions(localPlayer);

            DeathrunMovementAndGadgets.ApplyModePhysics(
                localPlayer,
                CurrentMode,
                LocalRole,
                LocalUndeadClass,
                DeathrunBalanceConfig.Current,
                _activeCourse,
                DeathrunCourseManager.CourseOrigin);

            UpdateContextualReticleHint(localPlayer);
            HandleMatchActionHotkeys(localPlayer);
            TickLocalSpectatorControls(dt);
            TickLocalKillFloorAndCheckpoints(localPlayer, dt);
        }

        private static void HandleGlobalHotkeys()
        {
            if (IsTextInputFocused())
            {
                return;
            }

            KeyCode menuKey = DeathrunConfig.MenuKey != null ? DeathrunConfig.MenuKey.Value : KeyCode.F8;
            KeyCode scoreKey = DeathrunConfig.ScoreboardKey != null ? DeathrunConfig.ScoreboardKey.Value : KeyCode.F9;

            if (Input.GetKeyDown(menuKey))
            {
                DeathrunHostMenuModal.Toggle();
            }

            if (Input.GetKeyDown(scoreKey))
            {
                DeathrunHudOverlay.IsScoreboardVisible = !DeathrunHudOverlay.IsScoreboardVisible;
            }
        }

        private static void HandleMatchActionHotkeys(Player localPlayer)
        {
            if (DeathrunHostMenuModal.IsOpen || DeathrunFinaleVoteModal.IsOpen || IsTextInputFocused())
            {
                return;
            }

            KeyCode actionKey = DeathrunConfig.ActionKey != null ? DeathrunConfig.ActionKey.Value : KeyCode.L;
            KeyCode secondaryKey = DeathrunConfig.SecondaryKey != null ? DeathrunConfig.SecondaryKey.Value : KeyCode.Semicolon;

            if (Input.GetKeyDown(actionKey))
            {
                ExecuteLocalPrimaryAction(localPlayer);
            }

            if (Input.GetKeyDown(secondaryKey))
            {
                ExecuteLocalSecondaryAction(localPlayer);
            }
        }

        private static void ExecuteLocalPrimaryAction(Player localPlayer)
        {
            if (localPlayer == null || localPlayer.IsDead())
            {
                return;
            }

            if (CurrentMode == DeathrunGameMode.LokisGauntlet)
            {
                if (LocalRole == DeathrunRole.Runner)
                {
                    if (DeathrunMovementAndGadgets.TryCastGrappleLocal(localPlayer, 24f))
                    {
                        ShowLocalMessage(localPlayer, "Grapple latched!");
                    }
                }
                else if (LocalRole == DeathrunRole.Loki)
                {
                    if (TrapController.TryFindAimedLever(localPlayer, 14f, out int trapId))
                    {
                        DeathrunRpcBus.SendTrapTriggerRequest(TrapController.GetTrapKey(trapId));
                    }
                }
            }
            else if (CurrentMode == DeathrunGameMode.DraugrSiege && LocalRole == DeathrunRole.Survivor)
            {
                if (DeathrunMovementAndGadgets.TryRepairAimedBarricadeLocal(localPlayer, out ZDOID zdoId))
                {
                    DeathrunRpcBus.SendBarricadeActionRequest(
                        1,
                        string.Empty,
                        localPlayer.transform.position,
                        Quaternion.identity,
                        zdoId);
                }
                else
                {
                    ShowLocalMessage(localPlayer, "Aim at a damaged barricade plank to repair (+80 HP / 8 nails).");
                }
            }
            else if (CurrentMode == DeathrunGameMode.KnockbackDerby && LocalRole == DeathrunRole.DerbySkater)
            {
                MapWorldPosToDerbyCell(localPlayer.transform.position, out int tier, out int row, out int col);
                DeathrunRpcBus.SendDerbyBombDropRequest(tier, row, col, localPlayer.transform.position);
            }
        }

        private static void ExecuteLocalSecondaryAction(Player localPlayer)
        {
            if (LocalRole == DeathrunRole.Spectator)
            {
                CycleSpectatorTarget();
                return;
            }

            if (CurrentMode == DeathrunGameMode.DraugrSiege && LocalRole == DeathrunRole.Undead)
            {
                int nextIdx = ((int)LocalUndeadClass + 1) % 4;
                LocalUndeadClass = (UndeadClass)nextIdx;
                DeathrunRpcBus.SendUndeadClassRequest(LocalUndeadClass);
                ShowLocalMessage(localPlayer, $"Selected Undead Class: {LocalUndeadClass}");
                return;
            }

            if ((CurrentMode == DeathrunGameMode.KnockbackDerby && LocalRole == DeathrunRole.DerbySkater) ||
                (CurrentMode == DeathrunGameMode.LokisGauntlet && LocalRole == DeathrunRole.Runner))
            {
                if (LocalBasaltCharges <= 0)
                {
                    ShowLocalMessage(localPlayer, "No BombLava Basalt Pad charges remaining.");
                    return;
                }

                Vector3 padPos = localPlayer.transform.position + new Vector3(0f, -1.2f, 0f);
                DeathrunRpcBus.SendBasaltPadRequest(padPos, CurrentMode == DeathrunGameMode.KnockbackDerby);
            }
        }

        private static void TickLocalSpectatorControls(float dt)
        {
            if (LocalRole != DeathrunRole.Spectator)
            {
                SpectatingTargetName = string.Empty;
                return;
            }

            // Valheim 1.0 parameterless ZInput right-stick getters for spectator camera orbit
            float stickX = ZInput.GetJoyRightStickX();
            float stickY = ZInput.GetJoyRightStickY();
            if (Mathf.Abs(stickX) > 0.08f || Mathf.Abs(stickY) > 0.08f)
            {
                _spectatorOrbitYaw += stickX * 110f * dt;
                _spectatorOrbitPitch = Mathf.Clamp(_spectatorOrbitPitch - (stickY * 80f * dt), -25f, 75f);
            }
        }

        private static void CycleSpectatorTarget()
        {
            var aliveTargets = new List<PlayerRecord>(CachedScoreboard.Count);
            for (int i = 0; i < CachedScoreboard.Count; i++)
            {
                PlayerRecord r = CachedScoreboard[i];
                if (r.IsAlive && r.Role != DeathrunRole.Spectator)
                {
                    aliveTargets.Add(r);
                }
            }

            if (aliveTargets.Count == 0)
            {
                SpectatingTargetName = "Arena Overview";
                return;
            }

            _spectatorTargetIndex = (_spectatorTargetIndex + 1) % aliveTargets.Count;
            SpectatingTargetName = aliveTargets[_spectatorTargetIndex].DisplayName;
        }

        private static void UpdateContextualReticleHint(Player localPlayer)
        {
            if (CurrentMode == DeathrunGameMode.LokisGauntlet)
            {
                if (LocalRole == DeathrunRole.Runner && DeathrunMovementAndGadgets.AimedGrappleAnchor != null)
                {
                    DeathrunHudOverlay.SetReticleHint("[L] GRAPPLE SWING", true);
                    return;
                }

                if (LocalRole == DeathrunRole.Loki && TrapController.TryFindAimedLever(localPlayer, 14f, out int trapId))
                {
                    DeathrunHudOverlay.SetReticleHint($"[L] / [E] FIRE TRAP: {TrapController.GetTrapKey(trapId)}", true);
                    return;
                }
            }
            else if (CurrentMode == DeathrunGameMode.DraugrSiege && LocalRole == DeathrunRole.Survivor)
            {
                if (DeathrunMovementAndGadgets.TryRepairAimedBarricadeLocal(localPlayer, out _))
                {
                    DeathrunHudOverlay.SetReticleHint("[L] REPAIR BARRICADE (+80 HP / 8 Nails)", true);
                    return;
                }
            }

            DeathrunHudOverlay.SetReticleHint(string.Empty, false);
        }

        private static void TickLocalKillFloorAndCheckpoints(Player localPlayer, float dt)
        {
            if (_localKillFloorCooldownSec > 0f)
            {
                _localKillFloorCooldownSec -= dt;
            }

            if (localPlayer == null || localPlayer.IsDead() || LocalRole == DeathrunRole.Spectator)
            {
                return;
            }

            float killFloor = CurrentMode == DeathrunGameMode.KnockbackDerby
                ? DeathrunConstants.DerbyKillFloorY
                : DeathrunConstants.KillFloorY;

            if (localPlayer.transform.position.y < killFloor && _localKillFloorCooldownSec <= 0f)
            {
                _localKillFloorCooldownSec = 1.25f;
                if (ZNet.instance == null || ZNet.instance.IsServer())
                {
                    string peerId = DeathrunCombatFirewall.ResolveNormalizedPeerId(localPlayer);
                    HandlePlayerEliminatedServer(peerId, string.Empty);
                }
                else
                {
                    DeathrunRpcBus.SendHostCommandRequest("__fall_void");
                }
                return;
            }

            // Check gauntlet checkpoints on host/local
            if (CurrentMode == DeathrunGameMode.LokisGauntlet &&
                CurrentPhase == DeathrunPhase.Running &&
                LocalRole == DeathrunRole.Runner &&
                _activeCourse != null &&
                _activeCourse.Checkpoints != null)
            {
                string localPeer = DeathrunCombatFirewall.ResolveNormalizedPeerId(localPlayer);
                if (ServerPlayers.TryGetValue(localPeer, out PlayerRecord rec))
                {
                    for (int i = 0; i < _activeCourse.Checkpoints.Count; i++)
                    {
                        CheckpointDef cp = _activeCourse.Checkpoints[i];
                        if (cp.CheckpointIndex <= rec.CheckpointIndex)
                        {
                            continue;
                        }

                        Vector3 cpWorld = DeathrunCourseManager.ToWorld(cp.Offset);
                        if (Vector3.Distance(localPlayer.transform.position, cpWorld) <= cp.Radius)
                        {
                            rec.CheckpointIndex = cp.CheckpointIndex;
                            ShowLocalMessage(localPlayer, $"Checkpoint #{cp.CheckpointIndex} reached!");
                            break;
                        }
                    }
                }
            }
        }

        private static void ApplyLocalPhaseAndRoleTransitions(Player localPlayer)
        {
            bool phaseChanged = _lastAppliedClientPhase != CurrentPhase;
            bool roleChanged = _lastAppliedClientRole != LocalRole;
            bool undeadChanged = _lastAppliedClientUndead != LocalUndeadClass;

            if (!phaseChanged && !roleChanged && !undeadChanged)
            {
                return;
            }

            _lastAppliedClientPhase = CurrentPhase;
            _lastAppliedClientRole = LocalRole;
            _lastAppliedClientUndead = LocalUndeadClass;

            DeathrunFinaleMode? finaleForLoadout =
                CurrentPhase == DeathrunPhase.FinaleDuel ? ActiveFinaleMode : (DeathrunFinaleMode?)null;

            if (CurrentPhase == DeathrunPhase.Prep ||
                CurrentPhase == DeathrunPhase.Fortify ||
                CurrentPhase == DeathrunPhase.FinaleDuel ||
                roleChanged ||
                (LocalRole == DeathrunRole.Undead && undeadChanged))
            {
                DeathrunMovementAndGadgets.GrantRoleLoadout(
                    localPlayer,
                    CurrentMode,
                    LocalRole,
                    finaleForLoadout,
                    LocalUndeadClass);
            }

            if (phaseChanged && _activeCourse != null)
            {
                if (CurrentPhase == DeathrunPhase.Prep || CurrentPhase == DeathrunPhase.Fortify)
                {
                    Vector3 spawnPos = ResolveSpawnPositionForRole(LocalRole);
                    localPlayer.TeleportTo(spawnPos, Quaternion.identity, false);
                }
                else if (CurrentPhase == DeathrunPhase.FinaleSelect)
                {
                    if (LocalRole == DeathrunRole.Runner)
                    {
                        DeathrunFinaleVoteModal.Open(PhaseRemainingSec);
                    }
                }
                else if (CurrentPhase == DeathrunPhase.RoundEnd)
                {
                    DeathrunFinaleVoteModal.Close();
                }
            }
            else if (roleChanged && LocalRole == DeathrunRole.Spectator && _activeCourse != null)
            {
                localPlayer.TeleportTo(DeathrunCourseManager.ToWorld(_activeCourse.SpectatorOffset), Quaternion.identity, false);
            }
        }

        // --------------------------------------------------------------------
        // Command Router (/dr & dr)
        // --------------------------------------------------------------------

        public static string ExecuteCommand(string[] args, bool isLocalAdmin)
        {
            if (args == null || args.Length == 0)
            {
                return "Usage: /dr <start [gauntlet|siege|derby] [course] | stop | practice [runner|loki|siege|derby] [course] | freerun | pb [course] | profile <save|load|list|reset> [name] | status | menu>";
            }

            string sub = args[0].Trim().ToLowerInvariant();
            switch (sub)
            {
                case "menu":
                {
                    if (!GUIManager.IsHeadless())
                    {
                        DeathrunHostMenuModal.Toggle();
                        return "Toggled ValheimDeathrun [F8] Host & Live Balance Studio menu.";
                    }
                    return "Menu is unavailable on a headless dedicated server.";
                }

                case "status":
                {
                    string mutexOwner = DeathrunCrossModMutex.GetCurrentOwner();
                    return $"ValheimDeathrun v{DeathrunConstants.PluginVersion} | Mode={CurrentMode} | Phase={CurrentPhase} ({PhaseRemainingSec:0.0}s) | Course={ActiveCourseName} | Players={ServerPlayers.Count} | Wave={ActiveWaveNumber} | SiegeMobs={DeathrunBotController.ActiveSiegeCreatureCount} | Mutex={(string.IsNullOrEmpty(mutexOwner) ? "Free" : mutexOwner)}";
                }

                case "pb":
                {
                    string course = args.Length > 1 ? args[1].Trim() : ActiveCourseName;
                    List<PersonalBestEntry> list = PersonalBests.GetCourseLeaderboard(course);
                    if (list.Count == 0)
                    {
                        return $"No Personal Best times recorded on '{course}' yet.";
                    }

                    var sb = new StringBuilder(256);
                    sb.Append($"Personal Bests ({course}): ");
                    int limit = Math.Min(5, list.Count);
                    for (int i = 0; i < limit; i++)
                    {
                        if (i > 0) sb.Append(" | ");
                        sb.Append($"#{i + 1} {list[i].DisplayName}: {list[i].BestTimeSec:0.000}s");
                    }
                    return sb.ToString();
                }

                case "freerun":
                {
                    if (ZNet.instance != null && !ZNet.instance.IsServer())
                    {
                        DeathrunRpcBus.SendHostCommandRequest("freerun");
                        return "Sent /dr freerun request to server.";
                    }

                    return ToggleFreeRunServer(0L)
                        ? $"Free-Run is now {(IsFreeRunActive ? "ENABLED" : "DISABLED")}."
                        : "Free-Run can only be toggled by Loki or Host during Loki's Gauntlet Prep/Running.";
                }

                case "stop":
                {
                    if (!isLocalAdmin)
                    {
                        DeathrunRpcBus.SendHostCommandRequest("stop");
                        return "Sent /dr stop request to server.";
                    }

                    StopMatchServer("Stopped via /dr stop");
                    return "Stopped ValheimDeathrun match, restored snapshots, swept sky ZDOs, and released mutex.";
                }

                case "start":
                {
                    if (!isLocalAdmin)
                    {
                        DeathrunRpcBus.SendHostCommandRequest(string.Join(" ", args));
                        return "Sent /dr start request to server.";
                    }

                    DeathrunGameMode mode = args.Length > 1
                        ? ParseGameMode(args[1], DeathrunConfig.DefaultGameMode != null ? DeathrunConfig.DefaultGameMode.Value : DeathrunGameMode.LokisGauntlet)
                        : (DeathrunConfig.DefaultGameMode != null ? DeathrunConfig.DefaultGameMode.Value : DeathrunGameMode.LokisGauntlet);

                    string course = args.Length > 2 ? args[2] : ResolveCourseForMode(mode, string.Empty);
                    int bots = DeathrunConfig.DefaultBotCount != null ? DeathrunConfig.DefaultBotCount.Value : 3;
                    if (args.Length > 3 && int.TryParse(args[3], out int parsedBots))
                    {
                        bots = Mathf.Clamp(parsedBots, 0, 11);
                    }

                    StartMatchServer(mode, course, bots, practiceSoloLoki: false, out string feedback);
                    return feedback;
                }

                case "practice":
                {
                    if (!isLocalAdmin)
                    {
                        DeathrunRpcBus.SendHostCommandRequest(string.Join(" ", args));
                        return "Sent /dr practice request to server.";
                    }

                    string kind = args.Length > 1 ? args[1].Trim().ToLowerInvariant() : "runner";
                    string courseArg = args.Length > 2 ? args[2].Trim() : string.Empty;
                    int defaultBots = DeathrunConfig.DefaultBotCount != null ? Math.Max(1, DeathrunConfig.DefaultBotCount.Value) : 3;

                    if (kind == "loki")
                    {
                        StartMatchServer(DeathrunGameMode.LokisGauntlet, courseArg, defaultBots, practiceSoloLoki: true, out string fb);
                        return fb;
                    }

                    if (kind == "siege")
                    {
                        StartMatchServer(DeathrunGameMode.DraugrSiege, "MeadhallHoldout", 0, practiceSoloLoki: false, out string fb);
                        return fb;
                    }

                    if (kind == "derby")
                    {
                        StartMatchServer(DeathrunGameMode.KnockbackDerby, "GlacierDerbyGrid", defaultBots, practiceSoloLoki: false, out string fb);
                        return fb;
                    }

                    StartMatchServer(DeathrunGameMode.LokisGauntlet, courseArg, 0, practiceSoloLoki: false, out string fbRunner);
                    return fbRunner;
                }

                case "profile":
                {
                    return ExecuteProfileCommand(args, isLocalAdmin);
                }

                default:
                    return $"Unknown /dr subcommand '{sub}'. Run '/dr' for usage.";
            }
        }

        private static string ExecuteProfileCommand(string[] args, bool isLocalAdmin)
        {
            if (args.Length < 2)
            {
                return "Usage: /dr profile <save|load|list|reset> [name]";
            }

            string action = args[1].Trim().ToLowerInvariant();
            if (action == "list")
            {
                List<string> profiles = DeathrunProfileManager.ListProfiles();
                return "Available Deathrun profiles: " + string.Join(", ", profiles);
            }

            if (!isLocalAdmin)
            {
                DeathrunRpcBus.SendHostCommandRequest(string.Join(" ", args));
                return $"Sent '/dr {string.Join(" ", args)}' request to server.";
            }

            if (action == "reset")
            {
                DeathrunBalanceData defaults = DeathrunProfileManager.ResetToDefault(persistToDisk: true);
                DeathrunRpcBus.BroadcastBalanceJson(DeathrunBalanceConfig.SerializeToJson(defaults));
                return "Reset DeathrunBalance.json to Default values and synced to all clients.";
            }

            string profileName = args.Length > 2 ? args[2].Trim() : string.Empty;
            if (action == "save")
            {
                DeathrunProfileManager.SaveProfile(profileName, DeathrunBalanceConfig.Current, out string feedback);
                return feedback;
            }

            if (action == "load")
            {
                if (DeathrunProfileManager.TryLoadProfile(profileName, out DeathrunBalanceData loaded, out string feedback))
                {
                    DeathrunBalanceConfig.SaveToDisk(loaded);
                    DeathrunRpcBus.BroadcastBalanceJson(DeathrunBalanceConfig.SerializeToJson(loaded));
                }
                return feedback;
            }

            return "Usage: /dr profile <save|load|list|reset> [name]";
        }

        // --------------------------------------------------------------------
        // RPC Handlers (Invoked by DeathrunRpcBus for all 14 DR_* channels)
        // --------------------------------------------------------------------

        public static void OnRpcMatchState(long sender, ZPackage pkg)
        {
            if (pkg == null)
            {
                return;
            }

            pkg.SetPos(0);
            CurrentMode = (DeathrunGameMode)pkg.ReadInt();
            CurrentPhase = (DeathrunPhase)pkg.ReadInt();
            ActiveCourseName = pkg.ReadString();
            PhaseRemainingSec = pkg.ReadSingle();
            RoundElapsedSec = pkg.ReadSingle();
            IsFreeRunActive = pkg.ReadBool();
            ActiveFinaleMode = (DeathrunFinaleMode)pkg.ReadInt();
            ActiveWaveNumber = pkg.ReadInt();

            DeathrunCombatFirewall.IsMatchActive = IsMatchActive;
            DeathrunCombatFirewall.ActiveMode = CurrentMode;
            DeathrunCombatFirewall.ActivePhase = CurrentPhase;
            DeathrunCombatFirewall.ActiveFinaleMode = ActiveFinaleMode;

            int recordCount = pkg.ReadInt();
            string localPeerId = GetLocalPeerKey();
            for (int i = 0; i < recordCount; i++)
            {
                string peerId = pkg.ReadString();
                DeathrunRole role = (DeathrunRole)pkg.ReadInt();
                UndeadClass undead = (UndeadClass)pkg.ReadInt();
                int nails = pkg.ReadInt();
                int lives = pkg.ReadInt();
                int maxBombs = pkg.ReadInt();
                int activeBombs = pkg.ReadInt();
                int blastRange = pkg.ReadInt();
                int speedStacks = pkg.ReadInt();
                int basaltCharges = pkg.ReadInt();

                if (DeathrunPeerIdHelper.AreSamePeer(peerId, localPeerId))
                {
                    LocalRole = role;
                    LocalUndeadClass = undead;
                    LocalNailsRemaining = nails;
                    LocalLivesRemaining = lives;
                    LocalMaxBombs = maxBombs;
                    LocalActiveBombs = activeBombs;
                    LocalBlastRange = blastRange;
                    LocalBasaltCharges = basaltCharges;
                    DeathrunMovementAndGadgets.LocalDerbySkateSpeedStacks = speedStacks;
                }
            }

            RefreshLocalCoursePb();

            if (!IsMatchActive && !GUIManager.IsHeadless() && Player.m_localPlayer != null)
            {
                DeathrunMovementAndGadgets.RestorePhysicsDefaults(Player.m_localPlayer);
                if (CharacterSnapshotService.HasActiveSnapshot)
                {
                    CharacterSnapshotService.RestoreLocalSnapshot(Player.m_localPlayer, saveAfterRestore: false);
                }
                DeathrunFinaleVoteModal.Close();
            }
        }

        public static void OnRpcTrapTriggerReq(long sender, string trapId)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            if (CurrentMode != DeathrunGameMode.LokisGauntlet || CurrentPhase != DeathrunPhase.Running)
            {
                return;
            }

            string peerId = DeathrunRpcBus.ResolvePeerId(sender);
            bool isLoki = ServerPlayers.TryGetValue(peerId, out PlayerRecord rec) && rec.Role == DeathrunRole.Loki;
            if (!isLoki && !DeathrunRpcBus.IsPeerHostOrAdmin(sender))
            {
                return;
            }

            TrapController.TryTriggerTrapServer(trapId, DeathrunBalanceConfig.Current, out _);
        }

        public static void OnRpcTrapStateSync(long sender, string trapId, int stateCode, float remainingSec)
        {
            TrapController.ApplySyncedTrapStateClient(trapId, stateCode, remainingSec);
        }

        public static void OnRpcFinaleSelectReq(long sender, int finaleMode)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            if (CurrentMode != DeathrunGameMode.LokisGauntlet || CurrentPhase != DeathrunPhase.FinaleSelect)
            {
                return;
            }

            string peerId = DeathrunRpcBus.ResolvePeerId(sender);
            bool isWinner = string.IsNullOrEmpty(_finaleWinnerPeerId) ||
                            DeathrunPeerIdHelper.AreSamePeer(peerId, _finaleWinnerPeerId);
            if (!isWinner && !DeathrunRpcBus.IsPeerHostOrAdmin(sender))
            {
                return;
            }

            DeathrunFinaleMode mode = Enum.IsDefined(typeof(DeathrunFinaleMode), finaleMode)
                ? (DeathrunFinaleMode)finaleMode
                : DeathrunFinaleMode.CrowbarShoveBridge;

            LaunchFinaleDuelServer(mode, DeathrunBalanceConfig.Current ?? new DeathrunBalanceData());
        }

        public static void OnRpcBarricadeActionReq(long sender, ZPackage pkg)
        {
            if (pkg == null || (ZNet.instance != null && !ZNet.instance.IsServer()))
            {
                return;
            }

            if (CurrentMode != DeathrunGameMode.DraugrSiege ||
                (CurrentPhase != DeathrunPhase.Fortify && CurrentPhase != DeathrunPhase.Siege))
            {
                return;
            }

            pkg.SetPos(0);
            int actionType = pkg.ReadInt(); // 0 = Place, 1 = Repair
            string prefabName = pkg.ReadString();
            Vector3 worldPos = pkg.ReadVector3();
            Quaternion rot = pkg.ReadQuaternion();
            ZDOID targetZdoId = pkg.ReadZDOID();

            string peerId = DeathrunRpcBus.ResolvePeerId(sender);
            if (!ServerPlayers.TryGetValue(peerId, out PlayerRecord rec) || rec.Role != DeathrunRole.Survivor || !rec.IsAlive)
            {
                return;
            }

            if (actionType == 1)
            {
                if (!SiegeNails.TryRepairBarricade(peerId, out int hpRestored, out int cost))
                {
                    return;
                }

                if (!DeathrunMovementAndGadgets.ApplyBarricadeRepairServer(targetZdoId, hpRestored))
                {
                    SiegeNails.RefundNails(peerId, cost);
                    return;
                }

                rec.NailsRemaining = SiegeNails.GetNails(peerId);
                BroadcastCurrentMatchState();
                BroadcastCurrentScoreboard();
            }
            else if (actionType == 0)
            {
                if (!SiegeNails.TrySpendNails(peerId, prefabName, out int _))
                {
                    return;
                }

                rec.NailsRemaining = SiegeNails.GetNails(peerId);
                BroadcastCurrentMatchState();
            }
        }

        public static void OnRpcDerbyBombDropReq(long sender, ZPackage pkg)
        {
            if (pkg == null || (ZNet.instance != null && !ZNet.instance.IsServer()))
            {
                return;
            }

            if (CurrentMode != DeathrunGameMode.KnockbackDerby || CurrentPhase != DeathrunPhase.DerbyActive || _derbyGrid == null)
            {
                return;
            }

            pkg.SetPos(0);
            int tier = pkg.ReadInt();
            int row = pkg.ReadInt();
            int col = pkg.ReadInt();
            Vector3 worldPos = pkg.ReadVector3();

            string peerId = DeathrunRpcBus.ResolvePeerId(sender);
            TryDropDerbyBombForPeerServer(peerId, tier, row, col, worldPos);
        }

        public static void OnRpcDerbyBombBoom(long sender, ZPackage pkg)
        {
            if (pkg == null)
            {
                return;
            }

            pkg.SetPos(0);
            int count = pkg.ReadInt();
            float knockbackForce = pkg.ReadSingle();
            Vector3 epicentre = pkg.ReadVector3();
            var blastedCells = new List<Vec3Data>(count);

            for (int i = 0; i < count; i++)
            {
                float x = pkg.ReadSingle();
                float y = pkg.ReadSingle();
                float z = pkg.ReadSingle();
                blastedCells.Add(new Vec3Data(x, y, z));
            }

            if (!GUIManager.IsHeadless())
            {
                DeathrunMovementAndGadgets.SpawnDerbyExplosionVisualClient(blastedCells);

                Player local = Player.m_localPlayer;
                if (local != null && !local.IsDead() && LocalRole == DeathrunRole.DerbySkater)
                {
                    float dist = Vector3.Distance(local.transform.position, epicentre);
                    if (dist <= 7.5f)
                    {
                        DeathrunMovementAndGadgets.ApplyDerbyBlastPushback(local, epicentre, knockbackForce);
                    }
                }
            }
        }

        public static void OnRpcDerbyPowerupPickup(long sender, ZPackage pkg)
        {
            if (pkg == null)
            {
                return;
            }

            pkg.SetPos(0);
            string peerId = pkg.ReadString();
            DerbyPowerupType powerup = (DerbyPowerupType)pkg.ReadInt();
            int tier = pkg.ReadInt();
            int row = pkg.ReadInt();
            int col = pkg.ReadInt();
            int maxBombs = pkg.ReadInt();
            int blastRange = pkg.ReadInt();
            int speedStacks = pkg.ReadInt();

            DeathrunCourseManager.RemoveDerbyPowerupVisual(tier, row, col);

            if (DeathrunPeerIdHelper.AreSamePeer(peerId, GetLocalPeerKey()))
            {
                LocalMaxBombs = maxBombs;
                LocalBlastRange = blastRange;
                DeathrunMovementAndGadgets.LocalDerbySkateSpeedStacks = speedStacks;

                if (!GUIManager.IsHeadless() && Player.m_localPlayer != null)
                {
                    ShowLocalMessage(Player.m_localPlayer, $"Derby Powerup: +{powerup}!");
                }
            }
        }

        public static void OnRpcBasaltPadReq(long sender, ZPackage pkg)
        {
            if (pkg == null || (ZNet.instance != null && !ZNet.instance.IsServer()))
            {
                return;
            }

            if (!IsMatchActive)
            {
                return;
            }

            pkg.SetPos(0);
            Vector3 worldPos = pkg.ReadVector3();
            bool isDerby = pkg.ReadBool();

            string peerId = DeathrunRpcBus.ResolvePeerId(sender);
            if (!ServerPlayers.TryGetValue(peerId, out PlayerRecord rec) || !rec.IsAlive || rec.BasaltCharges <= 0)
            {
                return;
            }

            DeathrunBalanceData bal = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();
            float lifetime = isDerby ? bal.DerbyBasaltPadLifetimeSec : bal.BasaltPadLifetimeSec;
            if (DeathrunMovementAndGadgets.TrySpawnBasaltPadServer(worldPos, lifetime))
            {
                rec.BasaltCharges--;
                BroadcastCurrentMatchState();
            }
        }

        public static void OnRpcUndeadClassReq(long sender, int undeadClass)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            if (CurrentMode != DeathrunGameMode.DraugrSiege || !Enum.IsDefined(typeof(UndeadClass), undeadClass))
            {
                return;
            }

            string peerId = DeathrunRpcBus.ResolvePeerId(sender);
            if (ServerPlayers.TryGetValue(peerId, out PlayerRecord rec))
            {
                rec.SelectedUndeadClass = (UndeadClass)undeadClass;
                BroadcastCurrentMatchState();
                BroadcastCurrentScoreboard();
            }
        }

        public static void OnRpcHostCommandReq(long sender, string commandLine)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer() || string.IsNullOrWhiteSpace(commandLine))
            {
                return;
            }

            string trimmed = commandLine.Trim();
            if (string.Equals(trimmed, "__fall_void", StringComparison.Ordinal))
            {
                string peerId = DeathrunRpcBus.ResolvePeerId(sender);
                HandlePlayerEliminatedServer(peerId, string.Empty);
                return;
            }

            if (string.Equals(trimmed, "freerun", StringComparison.OrdinalIgnoreCase))
            {
                ToggleFreeRunServer(sender);
                return;
            }

            if (!DeathrunRpcBus.IsPeerHostOrAdmin(sender))
            {
                return;
            }

            string[] args = trimmed.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            ExecuteCommand(args, isLocalAdmin: true);
        }

        public static void OnRpcScoreboardSync(long sender, ZPackage pkg)
        {
            if (pkg == null)
            {
                return;
            }

            pkg.SetPos(0);
            int count = pkg.ReadInt();
            CachedScoreboard.Clear();

            for (int i = 0; i < count; i++)
            {
                CachedScoreboard.Add(new PlayerRecord
                {
                    PeerId = pkg.ReadString(),
                    DisplayName = pkg.ReadString(),
                    Role = (DeathrunRole)pkg.ReadInt(),
                    IsAlive = pkg.ReadBool(),
                    IsBot = pkg.ReadBool(),
                    CheckpointIndex = pkg.ReadInt(),
                    LivesRemaining = pkg.ReadInt(),
                    NailsRemaining = pkg.ReadInt(),
                    SelectedUndeadClass = (UndeadClass)pkg.ReadInt(),
                    MaxBombs = pkg.ReadInt(),
                    ActiveBombs = pkg.ReadInt(),
                    BlastRange = pkg.ReadInt(),
                    SkateSpeedStacks = pkg.ReadInt(),
                    BasaltCharges = pkg.ReadInt(),
                    RoundsWon = pkg.ReadInt(),
                    BestRunTimeSec = pkg.ReadSingle(),
                    Extracted = pkg.ReadBool()
                });
            }
        }

        public static void OnRpcBalanceSync(long sender, string balanceJson)
        {
            if (string.IsNullOrWhiteSpace(balanceJson))
            {
                return;
            }

            DeathrunBalanceConfig.ApplyRemoteJson(balanceJson);
        }

        public static void OnRpcPersonalBestSync(long sender, ZPackage pkg)
        {
            if (pkg == null)
            {
                return;
            }

            pkg.SetPos(0);
            string courseName = pkg.ReadString();
            string peerId = pkg.ReadString();
            string displayName = pkg.ReadString();
            float bestTimeSec = pkg.ReadSingle();
            float previousBestSec = pkg.ReadSingle();
            bool isNewBest = pkg.ReadBool();

            PersonalBests.RecordRun(courseName, peerId, displayName, bestTimeSec, out _, out _);
            PersonalBests.SaveToFile(PersonalBestsFilePath);
            RefreshLocalCoursePb();

            if (!GUIManager.IsHeadless() && isNewBest)
            {
                string delta = previousBestSec > 0f
                    ? $" (-{Mathf.Max(0f, previousBestSec - bestTimeSec):0.00}s!)"
                    : " (FIRST PB!)";
                DeathrunHudOverlay.SetTransientBanner(
                    $"NEW PERSONAL BEST on {courseName}: {displayName} — {bestTimeSec:0.000}s{delta}",
                    4.5f);
            }
        }

        // --------------------------------------------------------------------
        // Internal Callbacks from Arena / Traps / CombatFirewall / Bots
        // --------------------------------------------------------------------

        private static void HandleLocalLeverActivated(int trapId)
        {
            DeathrunRpcBus.SendTrapTriggerRequest(TrapController.GetTrapKey(trapId));
        }

        private static void HandleTrapStateBroadcast(
            int trapId,
            string trapKey,
            bool isTelegraphing,
            bool isActive,
            float cooldownRemaining,
            bool isSpent)
        {
            int stateCode = 0;
            if (isSpent) stateCode = 4;
            else if (isTelegraphing) stateCode = 1;
            else if (isActive) stateCode = 2;
            else if (cooldownRemaining > 0.01f) stateCode = 3;

            DeathrunRpcBus.BroadcastTrapState(trapKey, stateCode, cooldownRemaining);
        }

        private static void HandleRunnerReachedValhallaPortal(Player runner)
        {
            if (runner == null || (ZNet.instance != null && !ZNet.instance.IsServer()))
            {
                return;
            }

            if (CurrentMode != DeathrunGameMode.LokisGauntlet || CurrentPhase != DeathrunPhase.Running)
            {
                return;
            }

            string peerId = DeathrunCombatFirewall.ResolveNormalizedPeerId(runner);
            if (!ServerPlayers.TryGetValue(peerId, out PlayerRecord rec) || rec.Role != DeathrunRole.Runner || !rec.IsAlive)
            {
                return;
            }

            float runTime = Mathf.Max(0.01f, RoundElapsedSec);
            if (PersonalBests.RecordRun(ActiveCourseName, peerId, rec.DisplayName, runTime, out float prevBest, out bool isNewBest))
            {
                PersonalBests.SaveToFile(PersonalBestsFilePath);
                if (rec.BestRunTimeSec <= 0f || runTime < rec.BestRunTimeSec)
                {
                    rec.BestRunTimeSec = runTime;
                }

                DeathrunRpcBus.BroadcastPersonalBest(ActiveCourseName, peerId, rec.DisplayName, runTime, prevBest, isNewBest);
            }

            BeginFinaleSelectionServer(peerId);
        }

        private static void HandleRunnerBotReachedPortalServer(string botPeerId)
        {
            if (CurrentMode != DeathrunGameMode.LokisGauntlet || CurrentPhase != DeathrunPhase.Running)
            {
                return;
            }

            BeginFinaleSelectionServer(botPeerId);
        }

        private static void BeginFinaleSelectionServer(string winnerPeerId)
        {
            _finaleWinnerPeerId = winnerPeerId ?? string.Empty;
            _finaleLokiPeerId = FindFirstAlivePeerIdByRole(DeathrunRole.Loki);
            TrapController.SetFreeRunActive(true);

            // Move other runners to Spectator ring
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (rec.Role == DeathrunRole.Runner && !DeathrunPeerIdHelper.AreSamePeer(rec.PeerId, _finaleWinnerPeerId))
                {
                    rec.Role = DeathrunRole.Spectator;
                    rec.IsAlive = false;
                }
            }

            DeathrunBalanceData bal = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();
            if (string.IsNullOrEmpty(_finaleLokiPeerId))
            {
                // Solo practice vs AI Loki completes cleanly on portal touch
                AwardRoleWins(DeathrunRole.Runner);
                EnterPhaseServer(DeathrunPhase.RoundEnd, bal.RoundEndDurationSec);
                NotifyLocalBannerAndToast($"COURSE CLEARED IN {RoundElapsedSec:0.000}s! VICTORY!");
                return;
            }

            EnterPhaseServer(DeathrunPhase.FinaleSelect, bal.FinaleSelectDurationSec);
            BroadcastCurrentMatchState();
            BroadcastCurrentScoreboard();
        }

        private static void LaunchFinaleDuelServer(DeathrunFinaleMode mode, DeathrunBalanceData bal)
        {
            ActiveFinaleMode = mode;
            DeathrunCourseManager.SpawnFinaleArenaServer(mode, out Vector3 runnerPos, out Vector3 lokiPos);
            EnterPhaseServer(DeathrunPhase.FinaleDuel, bal.FinaleDuelDurationSec);

            TeleportPeerToServer(_finaleWinnerPeerId, runnerPos);
            TeleportPeerToServer(_finaleLokiPeerId, lokiPos);

            NotifyLocalBannerAndToast($"VALHALLA 1v1 FINALE: {mode}!");
            BroadcastCurrentMatchState();
            BroadcastCurrentScoreboard();
        }

        private static void HandleSurvivorReachedExtractionPortal(Player survivor)
        {
            if (survivor == null || (ZNet.instance != null && !ZNet.instance.IsServer()))
            {
                return;
            }

            if (CurrentMode != DeathrunGameMode.DraugrSiege || CurrentPhase != DeathrunPhase.Extraction)
            {
                return;
            }

            string peerId = DeathrunCombatFirewall.ResolveNormalizedPeerId(survivor);
            if (ServerPlayers.TryGetValue(peerId, out PlayerRecord rec) && rec.Role == DeathrunRole.Survivor && rec.IsAlive)
            {
                rec.Extracted = true;
                rec.Role = DeathrunRole.Spectator;
                NotifyLocalBannerAndToast($"{rec.DisplayName} EXTRACTED VIA VALKYRIE BIFROST!");
                BroadcastCurrentMatchState();
                BroadcastCurrentScoreboard();
            }
        }

        private static void HandleSurvivorUsedArsenalCrate(Player survivor)
        {
            if (survivor == null || CurrentMode != DeathrunGameMode.DraugrSiege)
            {
                return;
            }

            DeathrunMovementAndGadgets.GrantRoleLoadout(
                survivor,
                DeathrunGameMode.DraugrSiege,
                DeathrunRole.Survivor,
                null,
                UndeadClass.FastDraugr);
            ShowLocalMessage(survivor, "Arsenal Resupply: weapons, arrows & barricade nails refreshed!");
        }

        private static void HandleDerbyPowerupCollected(Player player, DerbyPowerupType powerup, int tier, int row, int col)
        {
            if (player == null || _derbyGrid == null || (ZNet.instance != null && !ZNet.instance.IsServer()))
            {
                return;
            }

            if (!_derbyGrid.TryPickupPowerup(tier, row, col, out DerbyPowerupType confirmed))
            {
                return;
            }

            string peerId = DeathrunCombatFirewall.ResolveNormalizedPeerId(player);
            if (!ServerPlayers.TryGetValue(peerId, out PlayerRecord rec))
            {
                return;
            }

            switch (confirmed)
            {
                case DerbyPowerupType.ExtraBomb:
                    rec.MaxBombs = Math.Min(5, rec.MaxBombs + 1);
                    break;
                case DerbyPowerupType.BlastRange:
                    rec.BlastRange = Math.Min(6, rec.BlastRange + 1);
                    break;
                case DerbyPowerupType.SkateSpeed:
                    rec.SkateSpeedStacks = Math.Min(3, rec.SkateSpeedStacks + 1);
                    break;
            }

            var pkg = new ZPackage();
            pkg.Write(rec.PeerId);
            pkg.Write((int)confirmed);
            pkg.Write(tier);
            pkg.Write(row);
            pkg.Write(col);
            pkg.Write(rec.MaxBombs);
            pkg.Write(rec.BlastRange);
            pkg.Write(rec.SkateSpeedStacks);

            DeathrunRpcBus.BroadcastDerbyPowerupPickup(pkg);
            BroadcastCurrentMatchState();
            BroadcastCurrentScoreboard();
        }

        private static void HandleDerbyBotDropBombServer(string botPeerId, int tier, int row, int col, Vector3 pos)
        {
            TryDropDerbyBombForPeerServer(botPeerId, tier, row, col, pos);
        }

        private static void TryDropDerbyBombForPeerServer(string peerId, int tier, int row, int col, Vector3 worldPos)
        {
            if (_derbyGrid == null || !ServerPlayers.TryGetValue(peerId, out PlayerRecord rec) || !rec.IsAlive)
            {
                return;
            }

            DeathrunBalanceData bal = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();
            if (_derbyGrid.DropBomb(
                    rec.PeerId,
                    tier,
                    row,
                    col,
                    bal.DerbyBombFuseSec,
                    rec.BlastRange,
                    rec.MaxBombs,
                    out _))
            {
                rec.ActiveBombs = _derbyGrid.CountActiveBombsForOwner(rec.PeerId);
                BroadcastCurrentMatchState();
            }
        }

        private static void ProcessDerbyDetonationServer(DerbyDetonationResult boom, DeathrunBalanceData bal)
        {
            for (int i = 0; i < boom.DestroyedCells.Count; i++)
            {
                DerbyGridCell c = boom.DestroyedCells[i];
                DeathrunCourseManager.DestroyDerbyTileVisualServer(c.Tier, c.Row, c.Col);
            }

            for (int i = 0; i < boom.SpawnedPowerupCells.Count; i++)
            {
                DeathrunCourseManager.SpawnDerbyPowerupPickupServer(boom.SpawnedPowerupCells[i]);
            }

            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (rec.Role == DeathrunRole.DerbySkater && _derbyGrid != null)
                {
                    rec.ActiveBombs = _derbyGrid.CountActiveBombsForOwner(rec.PeerId);
                }
            }

            Vector3 epicentre = DeathrunCourseManager.CourseOrigin;
            if (boom.DamagedCells.Count > 0)
            {
                DerbyGridCell first = boom.DamagedCells[0];
                epicentre = new Vector3(first.WorldX, first.WorldY, first.WorldZ);
            }

            var pkg = new ZPackage();
            pkg.Write(boom.DamagedCells.Count);
            pkg.Write(DefaultDerbyBlastForce * Mathf.Clamp(bal.DerbyKnockbackMultiplier / 2.6f, 0.5f, 3.0f));
            pkg.Write(epicentre);
            for (int i = 0; i < boom.DamagedCells.Count; i++)
            {
                DerbyGridCell c = boom.DamagedCells[i];
                pkg.Write(c.WorldX);
                pkg.Write(c.WorldY);
                pkg.Write(c.WorldZ);
            }

            DeathrunRpcBus.BroadcastDerbyBombBoom(pkg);
            BroadcastCurrentMatchState();
        }

        private static void HandlePlayerEliminatedServer(string victimPeerId, string killerPeerId)
        {
            if (string.IsNullOrEmpty(victimPeerId) || !ServerPlayers.TryGetValue(victimPeerId, out PlayerRecord rec))
            {
                return;
            }

            DeathrunBalanceData bal = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();

            if (CurrentMode == DeathrunGameMode.LokisGauntlet &&
                CurrentPhase == DeathrunPhase.Running &&
                rec.Role == DeathrunRole.Runner &&
                rec.LivesRemaining > 0)
            {
                rec.LivesRemaining--;
                Vector3 respawnPos = ResolveCheckpointWorldPos(rec.CheckpointIndex);
                TeleportPeerToServer(rec.PeerId, respawnPos);
                BroadcastCurrentMatchState();
                BroadcastCurrentScoreboard();
                return;
            }

            if (CurrentMode == DeathrunGameMode.DraugrSiege &&
                (CurrentPhase == DeathrunPhase.Siege || CurrentPhase == DeathrunPhase.Extraction))
            {
                rec.Role = DeathrunRole.Undead;
                rec.IsAlive = false;
                PendingUndeadRespawns.Add(new PendingUndeadRespawn
                {
                    PeerId = rec.PeerId,
                    RemainingSec = Mathf.Clamp(bal.SiegeUndeadRespawnSec, 1f, 30f)
                });
                NotifyLocalBannerAndToast($"{rec.DisplayName} FELL AND JOINS THE UNDEAD HORDE IN {bal.SiegeUndeadRespawnSec:0}s!");
                BroadcastCurrentMatchState();
                BroadcastCurrentScoreboard();
                return;
            }

            rec.IsAlive = false;
            if (CurrentPhase != DeathrunPhase.FinaleDuel)
            {
                rec.Role = DeathrunRole.Spectator;
            }

            BroadcastCurrentMatchState();
            BroadcastCurrentScoreboard();
        }

        private static void HandleBotEliminatedServer(string botPeerId)
        {
            if (ServerPlayers.TryGetValue(botPeerId, out PlayerRecord rec))
            {
                rec.IsAlive = false;
                BroadcastCurrentScoreboard();
            }
        }

        private static void HandleSiegeWaveAdvancedServer(int wave)
        {
            ActiveWaveNumber = wave;
            string waveDesc;
            switch (wave)
            {
                case 1: waveDesc = "WAVE 1: DRAUGR & ARCHERS!"; break;
                case 2: waveDesc = "WAVE 2: DRAUGR ELITES & VENOM OOZERS!"; break;
                case 3: waveDesc = "WAVE 3: FENRING WINDOW FLANKERS!"; break;
                default: waveDesc = "WAVE 4: SIEGE TROLLS APPROACHING!"; break;
            }

            NotifyLocalBannerAndToast(waveDesc);
            BroadcastCurrentMatchState();
        }

        private static DeathrunRole ResolvePlayerRoleByPeerId(string peerId)
        {
            if (string.IsNullOrEmpty(peerId))
            {
                return DeathrunRole.None;
            }

            if (ServerPlayers.TryGetValue(peerId, out PlayerRecord rec))
            {
                return rec.Role;
            }

            if (DeathrunPeerIdHelper.AreSamePeer(peerId, GetLocalPeerKey()))
            {
                return LocalRole;
            }

            return DeathrunRole.None;
        }

        private static UndeadClass ResolveUndeadClassByPeerId(string peerId)
        {
            if (string.IsNullOrEmpty(peerId))
            {
                return UndeadClass.FastDraugr;
            }

            if (ServerPlayers.TryGetValue(peerId, out PlayerRecord rec))
            {
                return rec.SelectedUndeadClass;
            }

            return LocalUndeadClass;
        }

        private static bool TrySpendSiegeNailsForPlacementServer(string peerId, string prefabName)
        {
            if (CurrentMode != DeathrunGameMode.DraugrSiege ||
                (CurrentPhase != DeathrunPhase.Fortify && CurrentPhase != DeathrunPhase.Siege))
            {
                return false;
            }

            if (!SiegeNails.TrySpendNails(peerId, prefabName, out _))
            {
                return false;
            }

            if (ServerPlayers.TryGetValue(peerId, out PlayerRecord rec))
            {
                rec.NailsRemaining = SiegeNails.GetNails(peerId);
            }

            BroadcastCurrentMatchState();
            return true;
        }

        // --------------------------------------------------------------------
        // Server Roster, Spawns & Helpers
        // --------------------------------------------------------------------

        private static void EnterPhaseServer(DeathrunPhase phase, float durationSec)
        {
            CurrentPhase = phase;
            PhaseRemainingSec = Mathf.Max(0f, durationSec);
            _phaseElapsedSec = 0f;
            _stateSyncTimerSec = 0f;
            _scoreboardSyncTimerSec = 0f;

            DeathrunCombatFirewall.IsMatchActive = IsMatchActive;
            DeathrunCombatFirewall.ActiveMode = CurrentMode;
            DeathrunCombatFirewall.ActivePhase = CurrentPhase;
            DeathrunCombatFirewall.ActiveFinaleMode = ActiveFinaleMode;
        }

        private static void BuildServerRoster(DeathrunGameMode mode, DeathrunBalanceData bal, bool practiceSoloLoki)
        {
            var prevWins = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (PlayerRecord old in ServerPlayers.Values)
            {
                prevWins[old.PeerId] = old.RoundsWon;
            }

            ServerPlayers.Clear();
            var humanIds = new List<string>(16);

            // Include local host player if present
            if (!GUIManager.IsHeadless() && Player.m_localPlayer != null)
            {
                string localId = DeathrunCombatFirewall.ResolveNormalizedPeerId(Player.m_localPlayer);
                if (string.IsNullOrEmpty(localId))
                {
                    localId = DeathrunRpcBus.GetLocalHostPeerId();
                }

                AddHumanRecord(localId, Player.m_localPlayer.GetPlayerName() ?? "Host", prevWins, bal);
                humanIds.Add(localId);
            }

            if (ZNet.instance != null)
            {
                List<ZNetPeer> peers = ZNet.instance.GetPeers();
                if (peers != null)
                {
                    for (int i = 0; i < peers.Count; i++)
                    {
                        ZNetPeer peer = peers[i];
                        if (peer == null || peer.m_socket == null)
                        {
                            continue;
                        }

                        string peerId = DeathrunPeerIdHelper.NormalizePeerId(peer.m_socket.GetHostName());
                        if (string.IsNullOrEmpty(peerId) || ServerPlayers.ContainsKey(peerId))
                        {
                            continue;
                        }

                        AddHumanRecord(peerId, string.IsNullOrEmpty(peer.m_playerName) ? peerId : peer.m_playerName, prevWins, bal);
                        humanIds.Add(peerId);
                    }
                }
            }

            if (mode == DeathrunGameMode.LokisGauntlet)
            {
                AssignGauntletRoles(humanIds, bal, practiceSoloLoki);
            }
            else if (mode == DeathrunGameMode.DraugrSiege)
            {
                for (int i = 0; i < humanIds.Count; i++)
                {
                    ServerPlayers[humanIds[i]].Role = DeathrunRole.Survivor;
                }
            }
            else if (mode == DeathrunGameMode.KnockbackDerby)
            {
                for (int i = 0; i < humanIds.Count; i++)
                {
                    ServerPlayers[humanIds[i]].Role = DeathrunRole.DerbySkater;
                }
            }
        }

        private static void AddHumanRecord(
            string peerId,
            string displayName,
            Dictionary<string, int> prevWins,
            DeathrunBalanceData bal)
        {
            prevWins.TryGetValue(peerId, out int wins);
            ServerPlayers[peerId] = new PlayerRecord
            {
                PeerId = peerId,
                DisplayName = displayName,
                Role = DeathrunRole.Runner,
                IsAlive = true,
                IsBot = false,
                CheckpointIndex = 0,
                LivesRemaining = Math.Max(0, bal.CheckpointLives),
                NailsRemaining = bal.SiegeStartingNails,
                SelectedUndeadClass = UndeadClass.FastDraugr,
                MaxBombs = bal.DerbyDefaultMaxBombs,
                ActiveBombs = 0,
                BlastRange = bal.DerbyDefaultBlastRange,
                SkateSpeedStacks = 0,
                BasaltCharges = 1,
                RoundsWon = wins,
                Extracted = false
            };
        }

        private static void AssignGauntletRoles(List<string> humanIds, DeathrunBalanceData bal, bool practiceSoloLoki)
        {
            if (humanIds.Count == 0)
            {
                return;
            }

            if (humanIds.Count == 1)
            {
                ServerPlayers[humanIds[0]].Role = practiceSoloLoki ? DeathrunRole.Loki : DeathrunRole.Runner;
                return;
            }

            int desiredLokis = humanIds.Count >= Math.Max(2, bal.LokiRatioThreshold) ? 2 : 1;
            int assignedLokis = 0;

            // Prefer humans who were not recently Loki (anti-repeat queue using List<string>)
            for (int i = 0; i < humanIds.Count && assignedLokis < desiredLokis; i++)
            {
                string id = humanIds[i];
                if (!AntiRepeatLokiHistory.Contains(id))
                {
                    ServerPlayers[id].Role = DeathrunRole.Loki;
                    AntiRepeatLokiHistory.Add(id);
                    assignedLokis++;
                }
            }

            if (assignedLokis < desiredLokis)
            {
                AntiRepeatLokiHistory.Clear();
                for (int i = 0; i < humanIds.Count && assignedLokis < desiredLokis; i++)
                {
                    string id = humanIds[i];
                    if (ServerPlayers[id].Role != DeathrunRole.Loki)
                    {
                        ServerPlayers[id].Role = DeathrunRole.Loki;
                        AntiRepeatLokiHistory.Add(id);
                        assignedLokis++;
                    }
                }
            }

            for (int i = 0; i < humanIds.Count; i++)
            {
                if (ServerPlayers[humanIds[i]].Role != DeathrunRole.Loki)
                {
                    ServerPlayers[humanIds[i]].Role = DeathrunRole.Runner;
                }
            }
        }

        private static void MergeBotRecordsIntoRoster()
        {
            IReadOnlyList<DeathrunBotController.SimulatedBotState> bots = DeathrunBotController.Bots;
            for (int i = 0; i < bots.Count; i++)
            {
                DeathrunBotController.SimulatedBotState bot = bots[i];
                ServerPlayers[bot.BotPeerId] = new PlayerRecord
                {
                    PeerId = bot.BotPeerId,
                    DisplayName = bot.DisplayName,
                    Role = bot.Role,
                    IsAlive = bot.IsAlive,
                    IsBot = true,
                    MaxBombs = bot.MaxBombs,
                    BlastRange = bot.BlastRange
                };
            }
        }

        private static void TickPendingUndeadRespawns(float dt)
        {
            for (int i = PendingUndeadRespawns.Count - 1; i >= 0; i--)
            {
                PendingUndeadRespawn item = PendingUndeadRespawns[i];
                item.RemainingSec -= dt;
                if (item.RemainingSec <= 0f)
                {
                    PendingUndeadRespawns.RemoveAt(i);
                    if (ServerPlayers.TryGetValue(item.PeerId, out PlayerRecord rec))
                    {
                        rec.Role = DeathrunRole.Undead;
                        rec.IsAlive = true;
                        Vector3 spawnPos = ResolveSpawnPositionForRole(DeathrunRole.Undead);
                        TeleportPeerToServer(rec.PeerId, spawnPos);
                        BroadcastCurrentMatchState();
                        BroadcastCurrentScoreboard();
                    }
                }
            }
        }

        private static void BroadcastCurrentMatchState()
        {
            var pkg = new ZPackage();
            pkg.Write((int)CurrentMode);
            pkg.Write((int)CurrentPhase);
            pkg.Write(ActiveCourseName ?? string.Empty);
            pkg.Write(PhaseRemainingSec);
            pkg.Write(RoundElapsedSec);
            pkg.Write(IsFreeRunActive);
            pkg.Write((int)ActiveFinaleMode);
            pkg.Write(ActiveWaveNumber);

            pkg.Write(ServerPlayers.Count);
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                pkg.Write(rec.PeerId ?? string.Empty);
                pkg.Write((int)rec.Role);
                pkg.Write((int)rec.SelectedUndeadClass);
                pkg.Write(rec.NailsRemaining);
                pkg.Write(rec.LivesRemaining);
                pkg.Write(rec.MaxBombs);
                pkg.Write(rec.ActiveBombs);
                pkg.Write(rec.BlastRange);
                pkg.Write(rec.SkateSpeedStacks);
                pkg.Write(rec.BasaltCharges);
            }

            DeathrunRpcBus.BroadcastMatchState(pkg);
        }

        private static void BroadcastCurrentScoreboard()
        {
            var list = new List<PlayerRecord>(ServerPlayers.Values);
            list.Sort((a, b) =>
            {
                int aliveCmp = b.IsAlive.CompareTo(a.IsAlive);
                if (aliveCmp != 0) return aliveCmp;
                int winsCmp = b.RoundsWon.CompareTo(a.RoundsWon);
                if (winsCmp != 0) return winsCmp;
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });

            DeathrunRpcBus.BroadcastScoreboard(list);
        }

        private static void EnsureLocalCourseLoadedClient()
        {
            if (_activeCourse != null &&
                string.Equals(_activeCourse.CourseName, ActiveCourseName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (DeathrunCourseManager.ActiveCourse != null &&
                string.Equals(DeathrunCourseManager.ActiveCourse.CourseName, ActiveCourseName, StringComparison.OrdinalIgnoreCase))
            {
                _activeCourse = DeathrunCourseManager.ActiveCourse;
                return;
            }

            if (DeathrunCourseManager.LoadEmbeddedCourse(ActiveCourseName, out _, out CourseSidecarData sidecar))
            {
                _activeCourse = sidecar;
            }
        }

        private static Vector3 ResolveSpawnPositionForRole(DeathrunRole role)
        {
            if (_activeCourse == null)
            {
                return DeathrunCourseManager.CourseOrigin + Vector3.up * 2f;
            }

            if (role == DeathrunRole.Loki)
            {
                return DeathrunCourseManager.ToWorld(_activeCourse.LokiSpawn);
            }

            if (role == DeathrunRole.Spectator)
            {
                return DeathrunCourseManager.ToWorld(_activeCourse.SpectatorOffset);
            }

            if (role == DeathrunRole.Undead &&
                _activeCourse.SiegeSpawnPoints != null &&
                _activeCourse.SiegeSpawnPoints.Count > 0)
            {
                Vec3Data sp = _activeCourse.SiegeSpawnPoints[MatchRng.Next(0, _activeCourse.SiegeSpawnPoints.Count)];
                return DeathrunCourseManager.ToWorld(sp);
            }

            if (CurrentMode == DeathrunGameMode.KnockbackDerby)
            {
                return DeathrunCourseManager.CourseOrigin + new Vector3(0f, 25.5f, 0f);
            }

            return DeathrunCourseManager.ToWorld(_activeCourse.RunnerSpawn);
        }

        private static Vector3 ResolveCheckpointWorldPos(int checkpointIndex)
        {
            if (_activeCourse != null && _activeCourse.Checkpoints != null)
            {
                for (int i = 0; i < _activeCourse.Checkpoints.Count; i++)
                {
                    if (_activeCourse.Checkpoints[i].CheckpointIndex == checkpointIndex)
                    {
                        return DeathrunCourseManager.ToWorld(_activeCourse.Checkpoints[i].Offset);
                    }
                }
            }

            return ResolveSpawnPositionForRole(DeathrunRole.Runner);
        }

        private static void TeleportPeerToServer(string peerId, Vector3 worldPos)
        {
            if (string.IsNullOrEmpty(peerId))
            {
                return;
            }

            if (!GUIManager.IsHeadless() &&
                Player.m_localPlayer != null &&
                DeathrunPeerIdHelper.AreSamePeer(peerId, GetLocalPeerKey()))
            {
                Player.m_localPlayer.TeleportTo(worldPos, Quaternion.identity, false);
            }
        }

        private static void MapWorldPosToDerbyCell(Vector3 worldPos, out int tier, out int row, out int col)
        {
            Vector3 origin = DeathrunCourseManager.CourseOrigin;
            float spacing = DerbyGridSimulation.DefaultTileSpacing;
            float tierSpacing = DerbyGridSimulation.DefaultTierSpacingY;
            int tiers = DerbyGridSimulation.DefaultTiers;
            int rows = DerbyGridSimulation.DefaultRows;
            int cols = DerbyGridSimulation.DefaultCols;

            float relY = worldPos.y - origin.y;
            int fromBottom = Mathf.Clamp(Mathf.RoundToInt(relY / tierSpacing), 0, tiers - 1);
            tier = (tiers - 1) - fromBottom;

            float halfRow = (rows - 1) * 0.5f;
            float halfCol = (cols - 1) * 0.5f;
            row = Mathf.Clamp(Mathf.RoundToInt(((worldPos.z - origin.z) / spacing) + halfRow), 0, rows - 1);
            col = Mathf.Clamp(Mathf.RoundToInt(((worldPos.x - origin.x) / spacing) + halfCol), 0, cols - 1);
        }

        private static string GetLocalPeerKey()
        {
            if (!GUIManager.IsHeadless() && Player.m_localPlayer != null)
            {
                string id = DeathrunCombatFirewall.ResolveNormalizedPeerId(Player.m_localPlayer);
                if (!string.IsNullOrEmpty(id))
                {
                    return id;
                }
            }

            return DeathrunRpcBus.GetLocalHostPeerId();
        }

        private static void RefreshLocalCoursePb()
        {
            string peerId = GetLocalPeerKey();
            if (PersonalBests.TryGetBest(ActiveCourseName, peerId, out PersonalBestEntry entry))
            {
                LocalCoursePersonalBestSec = entry.BestTimeSec;
            }
            else
            {
                LocalCoursePersonalBestSec = 0f;
            }
        }

        private static bool HasHumanLoki()
        {
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (!rec.IsBot && rec.Role == DeathrunRole.Loki)
                {
                    return true;
                }
            }

            return false;
        }

        private static int ComputeEffectiveBotCount(DeathrunGameMode mode, int requested, bool practiceSoloLoki)
        {
            if (mode == DeathrunGameMode.DraugrSiege)
            {
                return 0; // Siege uses 4-wave Horde Director rather than simulated player bots
            }

            if (mode == DeathrunGameMode.LokisGauntlet)
            {
                return practiceSoloLoki ? Math.Max(1, requested) : 0;
            }

            // Knockback Derby spawns AI skaters when requested or when playing solo with EnableAiBotsInSolo
            if (ServerPlayers.Count <= 1 &&
                requested == 0 &&
                DeathrunConfig.EnableAiBotsInSolo != null &&
                DeathrunConfig.EnableAiBotsInSolo.Value)
            {
                return 3;
            }

            return requested;
        }

        private static int CountAliveByRole(DeathrunRole role)
        {
            int count = 0;
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (rec.Role == role && rec.IsAlive)
                {
                    count++;
                }
            }

            return count;
        }

        private static int CountUnextractedAliveSurvivors()
        {
            int count = 0;
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (rec.Role == DeathrunRole.Survivor && rec.IsAlive && !rec.Extracted)
                {
                    count++;
                }
            }

            return count;
        }

        private static int CountExtractedSurvivors()
        {
            int count = 0;
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (rec.Extracted)
                {
                    count++;
                }
            }

            return count;
        }

        private static string FindFirstAlivePeerIdByRole(DeathrunRole role)
        {
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (rec.Role == role && rec.IsAlive && !rec.IsBot)
                {
                    return rec.PeerId;
                }
            }

            return string.Empty;
        }

        private static void AwardRoleWins(DeathrunRole winningRole)
        {
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (rec.Role == winningRole || (winningRole == DeathrunRole.Survivor && rec.Extracted))
                {
                    rec.RoundsWon++;
                }
            }
        }

        private static void AwardLastStandingDerbyWin()
        {
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (rec.Role == DeathrunRole.DerbySkater && rec.IsAlive)
                {
                    rec.RoundsWon++;
                }
            }
        }

        private static DeathrunGameMode ParseGameMode(string token, DeathrunGameMode fallback)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return fallback;
            }

            string t = token.Trim().ToLowerInvariant();
            if (t.StartsWith("g") || t.Contains("loki") || t.Contains("deathrun"))
            {
                return DeathrunGameMode.LokisGauntlet;
            }

            if (t.StartsWith("s") || t.Contains("draugr") || t.Contains("zombie"))
            {
                return DeathrunGameMode.DraugrSiege;
            }

            if (t.StartsWith("d") || t.Contains("derby") || t.Contains("melon") || t.Contains("spleef"))
            {
                return DeathrunGameMode.KnockbackDerby;
            }

            return fallback;
        }

        private static string ResolveCourseForMode(DeathrunGameMode mode, string requested)
        {
            if (!string.IsNullOrWhiteSpace(requested))
            {
                return requested.Trim();
            }

            switch (mode)
            {
                case DeathrunGameMode.DraugrSiege:
                    return "MeadhallHoldout";
                case DeathrunGameMode.KnockbackDerby:
                    return "GlacierDerbyGrid";
                default:
                    return DeathrunConfig.DefaultCourseName != null && !string.IsNullOrWhiteSpace(DeathrunConfig.DefaultCourseName.Value)
                        ? DeathrunConfig.DefaultCourseName.Value
                        : "BifrostRun";
            }
        }

        private static string PickNextCourse(DeathrunGameMode mode, string current)
        {
            if (mode == DeathrunGameMode.DraugrSiege) return "MeadhallHoldout";
            if (mode == DeathrunGameMode.KnockbackDerby) return "GlacierDerbyGrid";

            string[] courses = DeathrunCourseManager.GauntletCourseNames;
            for (int i = 0; i < courses.Length; i++)
            {
                if (string.Equals(courses[i], current, StringComparison.OrdinalIgnoreCase))
                {
                    return courses[(i + 1) % courses.Length];
                }
            }

            return courses[0];
        }

        private static bool IsTextInputFocused()
        {
            return global::Console.IsVisible() ||
                   TextInput.IsVisible() ||
                   (Chat.instance != null && Chat.instance.HasFocus());
        }

        private static void NotifyLocalBannerAndToast(string message)
        {
            if (GUIManager.IsHeadless() || string.IsNullOrEmpty(message))
            {
                return;
            }

            DeathrunHudOverlay.SetTransientBanner(message, 4.0f);
            if (Player.m_localPlayer != null)
            {
                ShowLocalMessage(Player.m_localPlayer, message);
            }
        }

        private static void ShowLocalMessage(Player player, string text)
        {
            if (GUIManager.IsHeadless() || player == null || string.IsNullOrEmpty(text))
            {
                return;
            }

            // Valheim 1.0 mandatory 5-argument Character.Message signature
            player.Message(MessageHud.MessageType.TopLeft, text, 0, null, false);
        }
    }
}
