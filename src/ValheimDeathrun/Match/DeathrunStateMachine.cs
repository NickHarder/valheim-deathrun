#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Arena;
using ValheimDeathrun.Audio;
using ValheimDeathrun.Camera;
using ValheimDeathrun.Combat;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using ValheimDeathrun.UI;

namespace ValheimDeathrun.Match
{
    /// <summary>
    /// Server-authoritative match state machine and client runtime controller for all 3
    /// ValheimDeathrun v1.1.0 game modes:
    /// 1. Loki's Gauntlet (Deathrun + 6 traps + checkpoints + Free-Run + PB ghost + 5 Finale Duels + Mistlands Demister)
    /// 2. Draugr Barricade Siege (Fortify -> 4-Wave Midnight Storm + Dome Ward + Wave 4 Herald + Einherjar + Valkyrie Extraction)
    /// 3. Ice-Skate &amp; Basalt Knockback Derby (zero-ZDO 363-tile grid + 46-byte bitmask + MelonBombs + Asksvin Rodeo + Sudden Death)
    /// Never uses <c>Queue&lt;T&gt;</c> or <c>ZNet.IsDedicated()</c>; gates all UI/HUD/camera/audio behind <c>!GUIManager.IsHeadless()</c>.
    /// </summary>
    public static class DeathrunStateMachine
    {
        private const float StateSyncIntervalSec = 1.0f;
        private const float ScoreboardSyncIntervalSec = 1.5f;
        private const float SuddenDeathRingIntervalSec = 2.5f;
        private const float BalanceMutationDebounceSec = 0.25f;
        private const float DefaultDerbyBlastForce = 18.0f;
        private const float MaxBasaltPadDistanceMeters = 6.0f;
        private const float MaxDerbyBombDropDistanceMeters = 4.5f;
        private const float DemisterLeaderRefreshSec = 0.5f;
        private const float DisconnectPruneIntervalSec = 1.0f;
        private const float MaxPortalObjectiveDistanceMeters = 10.0f;
        private const float MaxCheckpointObjectiveDistanceMeters = 14.0f;
        private const float MaxDerbyPowerupDistanceMeters = 10.0f;
        private const float MaxSpleefChiselDistanceMeters = 5.5f;
        private const float HotPotatoSyncIntervalSec = 0.25f;

        private const byte TeleportReasonCourseStart = 0;
        private const byte TeleportReasonCheckpoint = 1;
        private const byte TeleportReasonFinaleDuel = 2;
        private const byte TeleportReasonSiegeSpawn = 3;
        private const byte TeleportReasonSpectator = 4;

        private sealed class PendingUndeadRespawn
        {
            public string PeerId = string.Empty;
            public float RemainingSec;
        }

        private static readonly Dictionary<string, PlayerRecord> ServerPlayers =
            new Dictionary<string, PlayerRecord>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, DeathrunPlayerTelemetry> RoundTelemetry =
            new Dictionary<string, DeathrunPlayerTelemetry>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> AntiRepeatLokiHistory = new List<string>(16);
        private static readonly List<PendingUndeadRespawn> PendingUndeadRespawns = new List<PendingUndeadRespawn>(8);
        private static readonly PersonalBestStore PersonalBests = new PersonalBestStore();
        private static readonly SiegeNailBudgetTracker SiegeNails = new SiegeNailBudgetTracker();
        private static readonly System.Random MatchRng = new System.Random();

        // Pre-allocated zero-GC scratch lists for radar, spectator targets, traps, and Demister leaders
        private static readonly List<DeathrunRadarBlip> RadarBlipsScratch = new List<DeathrunRadarBlip>(64);
        private static readonly List<TrapStationInfo> RadarTrapsScratch = new List<TrapStationInfo>(16);
        private static readonly List<(Vector3 Pos, string Label)> SpectatorTargetsScratch = new List<(Vector3 Pos, string Label)>(24);
        private static readonly List<string> ServerDemisterLeaders = new List<string>(4);
        private static readonly List<string> ClientDemisterLeaders = new List<string>(4);
        private static readonly List<(string PeerId, float Progress)> LeaderSortScratch = new List<(string PeerId, float Progress)>(16);
        private static readonly HashSet<string> ConnectedPeerIdsScratch = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> AliveSkatersScratch = new List<string>(16);
        private static readonly List<string> ClientHotPotatoHolderPeerIds = new List<string>(4);
        private static readonly HashSet<string> ClientHotPotatoUsedJukePeerIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static bool _initialized;
        private static CourseSidecarData _activeCourse;
        private static DerbyGridSimulation _derbyGrid;
        private static RunicSpleefSimulation _spleefSim;
        private static HotPotatoSimulation _hotPotatoSim;
        private static string _finaleWinnerPeerId = string.Empty;
        private static string _finaleLokiPeerId = string.Empty;
        private static bool _practiceSoloLoki;
        private static int _configuredBotCount;
        private static float _phaseElapsedSec;
        private static float _stateSyncTimerSec;
        private static float _scoreboardSyncTimerSec;
        private static float _suddenDeathRingTimerSec;
        private static float _hotPotatoSyncTimerSec;
        private static float _demisterLeaderTimerSec;
        private static float _disconnectPruneTimerSec;
        private static bool _hostBalanceDirty;
        private static float _hostBalanceDebounceSec;
        private static int _lastHotPotatoPassArcId;
        private static int _lastClientHotPotatoCycleIndex = -1;

        // PartyHub leg orchestration state
        private static bool _partyHubLegActive;
        private static int _partyHubCurrentRound = 1;
        private static int _partyHubTargetRounds = 1;
        private static bool _publishedRoundSummaryForCurrentRound;
        private static DeathrunRole _roundWinningRole = DeathrunRole.None;
        private static string _roundWinnerSummary = string.Empty;
        private static DeathrunBalanceData _prePartyHubBalanceSnapshot;
        private static bool _partyHubLegFreeRun;
        private static bool _partyHubLegDoubleSpeed;

        // Client-side tracking
        private static DeathrunPhase _lastAppliedClientPhase = DeathrunPhase.Idle;
        private static DeathrunRole _lastAppliedClientRole = DeathrunRole.None;
        private static UndeadClass _lastAppliedClientUndead = UndeadClass.FastDraugr;
        private static string _clientLoadedCourseKey = string.Empty;
        private static bool _clientDerbyGridSpawned;
        private static float _localKillFloorCooldownSec;
        private static int _localCheckpointReached;

        // Cross-sector ZDO-synced warp & kinematic 3.5s floor-hold arrival driver
        private const float WarpFloorHoldMaxSec = 3.5f;
        private const float WarpFloorHoldMinSec = 0.12f;
        private static bool _warpFloorHoldActive;
        private static Vector3 _warpFloorHoldPos;
        private static Quaternion _warpFloorHoldRot = Quaternion.identity;
        private static float _warpFloorHoldElapsedSec;

        // --------------------------------------------------------------------
        // Synced Client-Visible Public State & Pinned UI API (DR2-5b)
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

        public static DeathrunMatchAwardsData LatestMatchAwards { get; private set; }

        public const float SiegeAegisPyreMaxHp = DeathrunConstants.SiegeAegisPyreMaxHp;
        private static float _siegeAegisPyreHp = SiegeAegisPyreMaxHp;
        public static int SiegeAegisPyreIntegrityPct { get; private set; } = 100;

        // v1.2.0 RunicSpleef & HotPotato Client-Visible Synced State & Events
        public static IReadOnlyList<string> HotPotatoHolderPeerIds => ClientHotPotatoHolderPeerIds;
        public static float HotPotatoFuseRemaining { get; private set; }
        public static float HotPotatoFuseMax { get; private set; }
        public static bool IsLocalHotPotatoHolder { get; private set; }
        public static float LocalSpleefChiselCooldown { get; private set; }
        public static float LocalJukeCooldown { get; private set; }

        public static event Action<int, float> OnSpleefTileWarnedClient;
        public static event Action<string, string, Vector3, Vector3> OnHotPotatoPassedClient;
        public static event Action<string, string, Vector3> OnHotPotatoExplodedClient;

        public static bool IsSkyGridMode(DeathrunGameMode mode)
        {
            return mode == DeathrunGameMode.KnockbackDerby ||
                   mode == DeathrunGameMode.RunicSpleef ||
                   mode == DeathrunGameMode.HotPotato;
        }

        public static bool IsMatchActive =>
            CurrentPhase != DeathrunPhase.Idle && CurrentPhase != DeathrunPhase.Lobby;

        private static string PersonalBestsFilePath =>
            Path.Combine(DeathrunBalanceConfig.GetModConfigDirectory(), "PersonalBests.json");

        // --------------------------------------------------------------------
        // Pinned Public UI Entrypoints (DR2-5b)
        // --------------------------------------------------------------------

        public static string ExecuteCaptureFromUi(string courseName, string modeToken)
        {
            DeathrunCourseCaptureService.TryCaptureNearbyCourse(
                courseName,
                modeToken,
                out _,
                out _,
                out string statusMessage);
            return statusMessage;
        }

        public static void ApplyBalanceToggleFromHostMenu(Action<DeathrunBalanceData> mutator)
        {
            if (mutator == null)
            {
                return;
            }

            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            DeathrunBalanceData current = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();
            mutator(current);
            DeathrunBalanceConfig.SaveToDisk(current);
            DeathrunRpcBus.BroadcastBalanceJson(DeathrunBalanceConfig.SerializeToJson(DeathrunBalanceConfig.Current));
        }

        public static void RequestSelectFinaleMode(DeathrunFinaleMode mode)
        {
            DeathrunRpcBus.SendFinaleSelectRequest(mode);
        }

        // --------------------------------------------------------------------
        // Track 5 — ValheimPartyHub Leg Start / Stop Entrypoints
        // --------------------------------------------------------------------

        public static bool StartLegFromPartyHub(IDictionary<string, object> options)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return false;
            }

            string subModeStr = ReadOptionString(options, "SubMode", "LokisGauntlet");
            string arenaStr = ReadOptionString(options, "Arena", string.Empty);
            if (string.Equals(arenaStr, "Random", StringComparison.OrdinalIgnoreCase))
            {
                arenaStr = string.Empty;
            }

            int rounds = Mathf.Clamp(ReadOptionInt(options, "Rounds", 2), 1, 10);
            int bots = Mathf.Clamp(ReadOptionInt(options, "Bots", 0), 0, 11);
            string twistPreset = ReadOptionString(options, "TwistPreset", string.Empty);

            DeathrunGameMode mode = ParseGameMode(subModeStr, DeathrunGameMode.LokisGauntlet);

            // Snapshot pre-leg balance once so temporary PartyHub twists never leak across legs
            if (_prePartyHubBalanceSnapshot == null)
            {
                _prePartyHubBalanceSnapshot = (DeathrunBalanceConfig.Current ?? new DeathrunBalanceData()).Clone();
            }

            DeathrunBalanceData twistedBal = _prePartyHubBalanceSnapshot.Clone();
            bool applyFreeRun = false;
            bool applyDoubleSpeed = false;

            if (!string.IsNullOrWhiteSpace(twistPreset))
            {
                string normTwist = twistPreset.Trim().ToLowerInvariant();
                if (normTwist.Contains("hardcore"))
                {
                    if (DeathrunProfileManager.TryGetBuiltInPreset(
                            DeathrunProfileManager.PresetHardcoreClassic,
                            out DeathrunBalanceData hardcorePreset))
                    {
                        twistedBal = hardcorePreset;
                    }
                }
                else if (normTwist.Contains("chaos"))
                {
                    if (DeathrunProfileManager.TryGetBuiltInPreset(
                            DeathrunProfileManager.PresetChaosParty,
                            out DeathrunBalanceData chaosPreset))
                    {
                        twistedBal = chaosPreset;
                    }

                    twistedBal.EnableAsksvinLavaRodeoMutator = (mode == DeathrunGameMode.KnockbackDerby);
                }

                if (normTwist.Contains("doublespeed") || normTwist.Contains("double_speed"))
                {
                    applyDoubleSpeed = true;
                    twistedBal.LokiCatwalkSpeedMultiplier = Mathf.Min(3.0f, twistedBal.LokiCatwalkSpeedMultiplier * 1.35f);
                    twistedBal.RunnerAirControl = Mathf.Min(2.0f, twistedBal.RunnerAirControl * 1.45f);
                    twistedBal.RunnerStaminaCostMultiplier = Mathf.Max(0.05f, twistedBal.RunnerStaminaCostMultiplier * 0.5f);
                    twistedBal.TrapCooldownScale = Mathf.Max(0.25f, twistedBal.TrapCooldownScale * 0.6f);
                    twistedBal.DerbyBombFuseSec = Mathf.Max(0.8f, twistedBal.DerbyBombFuseSec * 0.7f);
                    twistedBal.DerbyKnockbackMultiplier = Mathf.Min(8.0f, twistedBal.DerbyKnockbackMultiplier * 1.25f);
                }

                if (normTwist.Contains("freerun") || normTwist.Contains("free_run"))
                {
                    applyFreeRun = true;
                }

                if (normTwist.Contains("rodeo") || normTwist.Contains("asksvin"))
                {
                    twistedBal.EnableAsksvinLavaRodeoMutator = true;
                }

                if (normTwist.Contains("mist") || normTwist.Contains("demister") || normTwist.Contains("fog"))
                {
                    twistedBal.EnableMistlandsDemisterGauntlet = true;
                }
            }

            DeathrunBalanceConfig.SetCurrent(twistedBal, raiseEvent: false);

            _partyHubLegActive = true;
            _partyHubCurrentRound = 1;
            _partyHubTargetRounds = rounds;
            _partyHubLegFreeRun = applyFreeRun;
            _partyHubLegDoubleSpeed = applyDoubleSpeed;

            bool started = StartMatchServer(mode, arenaStr, bots, practiceSoloLoki: false, out _);
            if (!started)
            {
                _partyHubLegActive = false;
                _partyHubLegFreeRun = false;
                _partyHubLegDoubleSpeed = false;
                RestorePrePartyHubBalanceIfNeeded();
                return false;
            }

            ApplyActivePartyHubLegModifiersServer(mode);
            return true;
        }

        public static void StopLegFromPartyHub(string reason)
        {
            string winnerSummary = !string.IsNullOrWhiteSpace(_roundWinnerSummary)
                ? _roundWinnerSummary
                : (LatestMatchAwards != null ? LatestMatchAwards.WinnerSummary : string.Empty);

            _partyHubLegActive = false;
            _partyHubCurrentRound = 1;
            _partyHubTargetRounds = 1;
            _partyHubLegFreeRun = false;
            _partyHubLegDoubleSpeed = false;

            string stopReason = string.IsNullOrWhiteSpace(reason) ? "Stopped by PartyHub" : reason;
            StopMatchServer(stopReason);
            RestorePrePartyHubBalanceIfNeeded();

            bool isSilentReset = stopReason.IndexOf("TrailerDirector", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 stopReason.IndexOf("Reset", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isSilentReset)
            {
                if (!string.IsNullOrWhiteSpace(winnerSummary))
                {
                    NotifyLocalBannerAndToast($"Leg Complete: {winnerSummary} — Rotating to next PartyHub game!");
                }
                else
                {
                    NotifyLocalBannerAndToast($"Deathrun Leg Ended ({stopReason}) — Rotating!");
                }
            }
        }

        private static void ApplyActivePartyHubLegModifiersServer(DeathrunGameMode mode)
        {
            bool changed = false;
            if (_partyHubLegFreeRun && mode == DeathrunGameMode.LokisGauntlet)
            {
                IsFreeRunActive = true;
                TrapController.SetFreeRunActive(true);
                changed = true;
            }

            if (_partyHubLegDoubleSpeed && IsSkyGridMode(mode))
            {
                foreach (PlayerRecord rec in ServerPlayers.Values)
                {
                    if (rec.Role == DeathrunRole.DerbySkater)
                    {
                        rec.SkateSpeedStacks = Math.Max(rec.SkateSpeedStacks, 3);
                    }
                }

                changed = true;
            }

            if (changed)
            {
                BroadcastCurrentMatchState();
                BroadcastCurrentScoreboard();
            }
        }

        private static void RestorePrePartyHubBalanceIfNeeded()
        {
            DeathrunRoundPolicy.RestoreSnapshotIfPresent(
                ref _prePartyHubBalanceSnapshot,
                snap => snap.Clone(),
                restored =>
                {
                    DeathrunBalanceConfig.SetCurrent(restored, raiseEvent: false);
                    if (ZNet.instance == null || ZNet.instance.IsServer())
                    {
                        DeathrunRpcBus.BroadcastBalanceJson(DeathrunBalanceConfig.SerializeToJson(DeathrunBalanceConfig.Current));
                    }
                });
        }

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
            TrapController.OnTrapImpulsePeerRequested += HandleTrapImpulsePeerRequestedServer;
            TrapController.OnTrapKillAttributed += HandleTrapKillAttributedServer;

            DeathrunCombatFirewall.ResolvePlayerRole = ResolvePlayerRoleByPeerId;
            DeathrunCombatFirewall.ResolveUndeadClass = ResolveUndeadClassByPeerId;
            DeathrunCombatFirewall.TrySpendSiegeNailsServer = TrySpendSiegeNailsForPlacementServer;
            DeathrunCombatFirewall.OnPlayerEliminatedServer = HandlePlayerEliminatedServer;

            DeathrunBotController.TryTriggerTrapCallback =
                trapKey => TrapController.TryTriggerTrapServer(trapKey, DeathrunBalanceConfig.Current, out _);
            DeathrunBotController.IsFreeRunActiveCallback = () => IsFreeRunActive;
            DeathrunBotController.GetDerbyGridCallback = () => _derbyGrid;
            DeathrunBotController.GetSpleefSimCallback = () => _spleefSim;
            DeathrunBotController.GetHotPotatoSimCallback = () => _hotPotatoSim;
            DeathrunBotController.OnDerbyBotDropBomb = HandleDerbyBotDropBombServer;
            DeathrunBotController.OnSpleefBotChisel = HandleSpleefBotChiselServer;
            DeathrunBotController.OnHotPotatoBotPass = HandleHotPotatoBotPassServer;
            DeathrunBotController.OnHotPotatoBotJuke = HandleHotPotatoBotJukeServer;
            DeathrunBotController.OnRunnerBotReachedPortal = HandleRunnerBotReachedPortalServer;
            DeathrunBotController.OnBotEliminated = HandleBotEliminatedServer;
            DeathrunBotController.OnSiegeWaveAdvanced = HandleSiegeWaveAdvancedServer;
            DeathrunBotController.GetActiveFinaleModeCallback = () => ActiveFinaleMode;
            DeathrunBotController.OnBotPushPlayerPeer = HandleTrapImpulsePeerRequestedServer;
            DeathrunBotController.OnSiegeBarricadeRepairedByBot = HandleBarricadeRepairedTelemetryServer;

            // Wire v1.1.0 + v1.2.0 DeathrunRpcBus client events
            DeathrunRpcBus.OnDerbyBitmaskSyncClient += HandleDerbyBitmaskSyncClient;
            DeathrunRpcBus.OnDemisterLeadersSyncClient += HandleDemisterLeadersSyncClient;
            DeathrunRpcBus.OnTeleportPeerClient += HandleTeleportPeerClient;
            DeathrunRpcBus.OnTrapImpulseClient += HandleTrapImpulseClient;
            DeathrunRpcBus.OnBotSyncClient += DeathrunBotController.OnBotSyncReceivedClient;
            DeathrunRpcBus.OnCustomCourseClient += HandleCustomCourseSyncClient;
            DeathrunRpcBus.OnKillcamEventClient += HandleKillcamEventClient;
            DeathrunRpcBus.OnForceDismountClient += HandleForceDismountClient;
            DeathrunRpcBus.OnMatchAwardsClient += HandleMatchAwardsClient;
            DeathrunRpcBus.OnSpleefTileWarnClient += HandleSpleefTileWarnClient;
            DeathrunRpcBus.OnObjectiveReqServer += HandleObjectiveReqServer;

            string menuKeyLabel = DeathrunConfig.MenuKey != null ? DeathrunConfig.MenuKey.Value.ToString() : "F8";
            PartyHubBridge.Register(
                "Valheim Deathrun, Siege & Derby",
                DeathrunConstants.PluginVersion,
                menuKeyLabel,
                new[] { "LokisGauntlet", "DraugrSiege", "KnockbackDerby", "RunicSpleef", "HotPotato" },
                DeathrunCourseManager.ListAvailableCourses,
                StartLegFromPartyHub,
                StopLegFromPartyHub,
                () => DeathrunCrossModMutex.IsOwnedByDeathrun());

            _initialized = true;
        }

        public static void OnShutdown()
        {
            if (_initialized)
            {
                TrapController.OnTrapImpulsePeerRequested -= HandleTrapImpulsePeerRequestedServer;
                TrapController.OnTrapKillAttributed -= HandleTrapKillAttributedServer;

                DeathrunRpcBus.OnDerbyBitmaskSyncClient -= HandleDerbyBitmaskSyncClient;
                DeathrunRpcBus.OnDemisterLeadersSyncClient -= HandleDemisterLeadersSyncClient;
                DeathrunRpcBus.OnTeleportPeerClient -= HandleTeleportPeerClient;
                DeathrunRpcBus.OnTrapImpulseClient -= HandleTrapImpulseClient;
                DeathrunRpcBus.OnBotSyncClient -= DeathrunBotController.OnBotSyncReceivedClient;
                DeathrunRpcBus.OnCustomCourseClient -= HandleCustomCourseSyncClient;
                DeathrunRpcBus.OnKillcamEventClient -= HandleKillcamEventClient;
                DeathrunRpcBus.OnForceDismountClient -= HandleForceDismountClient;
                DeathrunRpcBus.OnMatchAwardsClient -= HandleMatchAwardsClient;
                DeathrunRpcBus.OnSpleefTileWarnClient -= HandleSpleefTileWarnClient;
                DeathrunRpcBus.OnObjectiveReqServer -= HandleObjectiveReqServer;

                _initialized = false;
            }

            if ((GUIManager.IsHeadless() || Player.m_localPlayer == null) && ZNet.instance != null && ZNet.instance.IsServer())
            {
                ZNet.instance.SetReferencePosition(Vector3.zero);
            }

            RestorePrePartyHubBalanceIfNeeded();
            _partyHubLegFreeRun = false;
            _partyHubLegDoubleSpeed = false;

            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
                DeathrunMythicTwistsController.DespawnAsksvinMountsSafeServer(DeathrunRpcBus.BroadcastForceDismount);
            }

            DeathrunMythicTwistsController.ResetAll();
            DeathrunMythicTwistsController.ClearClientVisuals();
            DeathrunBotController.ClearBotsServer();
            DeathrunMovementAndGadgets.ClearAllServerBasaltPads();
            DeathrunCombatFirewall.ResetFirewallState();
            TrapController.ClearTraps();
            DeathrunCourseManager.ClearClientCourseInteractables();
            SiegeNails.Clear();
            ServerPlayers.Clear();
            RoundTelemetry.Clear();
            PendingUndeadRespawns.Clear();
            CachedScoreboard.Clear();
            ServerDemisterLeaders.Clear();
            ClientDemisterLeaders.Clear();

            _activeCourse = null;
            _derbyGrid = null;
            _spleefSim = null;
            _hotPotatoSim = null;
            ResetSubmodeClientState();
            _hostBalanceDirty = false;
            _partyHubLegActive = false;
            _clientLoadedCourseKey = string.Empty;
            _clientDerbyGridSpawned = false;
            LatestMatchAwards = null;
            CurrentPhase = DeathrunPhase.Idle;
            LocalRole = DeathrunRole.None;
            IsFreeRunActive = false;
            PhaseRemainingSec = 0f;
            RoundElapsedSec = 0f;
            ActiveWaveNumber = 1;
            ResetSiegeAegisPyreState();
            SpectatingTargetName = string.Empty;
            _lastAppliedClientPhase = DeathrunPhase.Idle;
            _lastAppliedClientRole = DeathrunRole.None;

            if (!GUIManager.IsHeadless())
            {
                DeathrunGhostController.StopAndCleanup();
                DeathrunKillcamController.CancelKillcam();
                DeathrunSpectatorCameraPatches.ExitSpectator();
                DeathrunAtmosphereController.Reset();
                DeathrunTacticalRadar.Dispose();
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
            return StartMatchServer(mode, courseName, botCount, practiceSoloLoki, out feedback, hostAnchorPos: null);
        }

        public static bool StartMatchServer(
            DeathrunGameMode mode,
            string courseName,
            int botCount,
            bool practiceSoloLoki,
            out string feedback,
            Vector3? hostAnchorPos)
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

            // Sync custom captured courses to all remote peers before loading (DR_CustomCourseSync)
            TryBroadcastCustomCourseIfNeededServer(resolvedCourse);

            if (!hostAnchorPos.HasValue && !GUIManager.IsHeadless() && Player.m_localPlayer != null)
            {
                hostAnchorPos = Player.m_localPlayer.transform.position;
            }

            // Safe dismount & reset any prior round mythic entities before spawning new course
            DeathrunMythicTwistsController.DespawnAsksvinMountsSafeServer(DeathrunRpcBus.BroadcastForceDismount);
            DeathrunMythicTwistsController.ResetAll();

            if (!DeathrunCourseManager.LoadAndSpawnCourseServer(resolvedCourse, out CourseSidecarData sidecar, hostAnchorPos, mode))
            {
                if ((GUIManager.IsHeadless() || Player.m_localPlayer == null) && ZNet.instance != null && ZNet.instance.IsServer())
                {
                    ZNet.instance.SetReferencePosition(Vector3.zero);
                }

                DeathrunCrossModMutex.ReleaseIfOwned();
                feedback = $"Failed to load or spawn course '{resolvedCourse}'.";
                return false;
            }

            // Pin headless/no-local-player server reference position to resolved grounded/coastal/sky course origin
            if ((GUIManager.IsHeadless() || Player.m_localPlayer == null) && ZNet.instance != null && ZNet.instance.IsServer())
            {
                ZNet.instance.SetReferencePosition(DeathrunCourseManager.CourseOrigin);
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
            _disconnectPruneTimerSec = DisconnectPruneIntervalSec;
            _publishedRoundSummaryForCurrentRound = false;
            _roundWinningRole = DeathrunRole.None;
            _roundWinnerSummary = string.Empty;
            LatestMatchAwards = null;
            PendingUndeadRespawns.Clear();
            ServerDemisterLeaders.Clear();
            DeathrunMovementAndGadgets.ClearAllServerBasaltPads();

            BuildServerRoster(mode, bal, practiceSoloLoki);
            ResetRoundTelemetryServer();

            Vector3 origin = DeathrunCourseManager.CourseOrigin;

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

                if (bal.EnableSiegeShieldGeneratorDome)
                {
                    DeathrunMythicTwistsController.SpawnSiegeDomeWardServer(origin + new Vector3(0f, 0.5f, 0f), 5f);
                }
            }
            else if (IsSkyGridMode(mode))
            {
                DerbyGridLayoutKind layoutKind = DerbyGridSimulation.ResolveLayoutKind(sidecar.CourseName);
                float dropChance = mode == DeathrunGameMode.KnockbackDerby ? bal.DerbyPowerupDropChance : 0f;
                _derbyGrid = new DerbyGridSimulation(
                    DerbyGridSimulation.DefaultTiers,
                    DerbyGridSimulation.DefaultRows,
                    DerbyGridSimulation.DefaultCols,
                    origin.x,
                    origin.y,
                    origin.z,
                    dropChance,
                    Environment.TickCount,
                    layoutKind);

                _spleefSim = mode == DeathrunGameMode.RunicSpleef
                    ? new RunicSpleefSimulation(_derbyGrid)
                    : null;
                _hotPotatoSim = mode == DeathrunGameMode.HotPotato
                    ? new HotPotatoSimulation(Environment.TickCount)
                    : null;
                ResetSubmodeClientState();

                DeathrunCourseManager.SpawnDerbyGridLocalDeterministic(_derbyGrid, origin);
                _suddenDeathRingTimerSec = SuddenDeathRingIntervalSec;
                _hotPotatoSyncTimerSec = 0f;

                if (mode == DeathrunGameMode.KnockbackDerby && bal.EnableAsksvinLavaRodeoMutator)
                {
                    var mountPositions = BuildDerbyMountSpawnPositions(origin, Math.Max(2, ServerPlayers.Count));
                    DeathrunMythicTwistsController.SpawnAsksvinRodeoMountsServer(mountPositions, 800f);
                }
            }
            else
            {
                _derbyGrid = null;
                _spleefSim = null;
                _hotPotatoSim = null;
                ResetSubmodeClientState();
            }

            bool aiLoki = mode == DeathrunGameMode.LokisGauntlet && !HasHumanLoki();
            int effectiveBots = ComputeEffectiveBotCount(mode, _configuredBotCount, practiceSoloLoki);
            DeathrunBotController.SetCourseOrigin(origin);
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
                ResetSiegeAegisPyreState();
                EnterPhaseServer(DeathrunPhase.Fortify, bal.SiegeFortifyDurationSec);
                if (!DeathrunCourseManager.IsOpenWorldSiegeActive)
                {
                    DeathrunCourseManager.SetArenaEnvironment("Clear");
                }

                string useKey = DeathrunConfig.GetUseKeyLabel();
                string fortifyToast = DeathrunCourseManager.IsOpenWorldSiegeActive
                    ? "OPEN-WORLD SIEGE! Defend your base! World structures are protected — fortify with barricades!"
                    : (bal.EnableSiegeShieldGeneratorDome
                        ? $"FORTIFY THE MEADHALL! Place barricades & tend the Meadhall Hearth Dome Ward ([{useKey}] Refuel / [Shift+{useKey}] Overcharge)!"
                        : "FORTIFY THE MEADHALL! Place barricades before the Draugr horde arrives!");
                NotifyLocalBannerAndToast(fortifyToast);
            }
            else
            {
                EnterPhaseServer(DeathrunPhase.Prep, bal.PrepDurationSec);
            }

            // DR-1: Authoritatively teleport all human peers to their role spawn pads
            TeleportAllHumanPeersToRoleSpawnsServer(TeleportReasonCourseStart);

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

            // Mandatory safe Asksvin dismount BEFORE destroying ZDOs
            DeathrunMythicTwistsController.DespawnAsksvinMountsSafeServer(DeathrunRpcBus.BroadcastForceDismount);
            DeathrunMythicTwistsController.ResetAll();
            DeathrunMythicTwistsController.ClearClientVisuals();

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
            _spleefSim = null;
            _hotPotatoSim = null;
            ResetSubmodeClientState();
            _clientLoadedCourseKey = string.Empty;
            _clientDerbyGridSpawned = false;
            _partyHubLegActive = false;
            _partyHubLegFreeRun = false;
            _partyHubLegDoubleSpeed = false;
            LatestMatchAwards = null;
            PendingUndeadRespawns.Clear();
            ServerDemisterLeaders.Clear();
            ClientDemisterLeaders.Clear();
            SiegeNails.Clear();

            if ((GUIManager.IsHeadless() || Player.m_localPlayer == null) && ZNet.instance != null && ZNet.instance.IsServer())
            {
                ZNet.instance.SetReferencePosition(Vector3.zero);
            }

            RestorePrePartyHubBalanceIfNeeded();

            if (!GUIManager.IsHeadless())
            {
                DeathrunGhostController.StopAndCleanup();
                DeathrunKillcamController.CancelKillcam();
                DeathrunSpectatorCameraPatches.ExitSpectator();
                DeathrunAtmosphereController.Reset();
                DeathrunTacticalRadar.RestoreOriginalMap();
                DeathrunMythicTwistsController.ApplyMistlandsDemisterClient(false, false, false);

                if (Player.m_localPlayer != null)
                {
                    DeathrunMovementAndGadgets.ForceDetachAllGrapples(Player.m_localPlayer);
                    DeathrunMovementAndGadgets.ForceLocalDismount(Player.m_localPlayer);
                    DeathrunMovementAndGadgets.RestorePhysicsDefaults(Player.m_localPlayer);
                    if (CharacterSnapshotService.HasActiveSnapshot)
                    {
                        CharacterSnapshotService.RestoreLocalSnapshot(Player.m_localPlayer, saveAfterRestore: false);
                    }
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

            if ((GUIManager.IsHeadless() || Player.m_localPlayer == null) && ZNet.instance != null && ZNet.instance.IsServer())
            {
                ZNet.instance.SetReferencePosition(DeathrunCourseManager.CourseOrigin);

                bool isBuiltGroundedSiegeHeadless =
                    CurrentMode == DeathrunGameMode.DraugrSiege &&
                    DeathrunCourseManager.ActivePlacementKind == DeathrunPlacementKind.GroundedLand &&
                    !DeathrunCourseManager.IsOpenWorldSiegeActive;
                DeathrunGroundedLocator.TickContinuousFoliageSweep(
                    dt,
                    isBuiltGroundedSiegeHeadless,
                    DeathrunCourseManager.CourseOrigin);
            }

            _disconnectPruneTimerSec -= dt;
            if (_disconnectPruneTimerSec <= 0f)
            {
                _disconnectPruneTimerSec = DisconnectPruneIntervalSec;
                PruneDisconnectedPeersServer();
                if (!IsMatchActive)
                {
                    return;
                }
            }

            DeathrunMythicTwistsController.TickServerPruneFallenMounts(
                IsSkyGridMode(CurrentMode)
                    ? DeathrunCourseManager.ActiveDerbyKillFloorY
                    : DeathrunCourseManager.ActiveKillFloorY);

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
            else if (CurrentMode == DeathrunGameMode.RunicSpleef)
            {
                TickRunicSpleefServer(dt, bal);
            }
            else if (CurrentMode == DeathrunGameMode.HotPotato)
            {
                TickHotPotatoServer(dt, bal);
            }

            float botPhaseElapsed = (CurrentMode == DeathrunGameMode.DraugrSiege && CurrentPhase == DeathrunPhase.Siege)
                ? Mathf.Max(_phaseElapsedSec, Mathf.Max(0f, bal.SiegeNightDurationSec - PhaseRemainingSec))
                : _phaseElapsedSec;
            DeathrunBotController.TickServer(dt, CurrentPhase, botPhaseElapsed, bal);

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

                if (bal.EnableMistlandsDemisterGauntlet)
                {
                    _demisterLeaderTimerSec -= dt;
                    if (_demisterLeaderTimerSec <= 0f)
                    {
                        _demisterLeaderTimerSec = DemisterLeaderRefreshSec;
                        RefreshMistlandsDemisterLeadersServer();
                    }
                }
                else if (ServerDemisterLeaders.Count > 0)
                {
                    ServerDemisterLeaders.Clear();
                }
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
                    EnterRoundEndServer(DeathrunRole.Loki, "Loki Eliminated All Runners", bal);
                    NotifyLocalBannerAndToast("ALL RUNNERS ELIMINATED — LOKI WINS THE ROUND!");
                    return;
                }

                if (PhaseRemainingSec <= 0f)
                {
                    AwardRoleWins(DeathrunRole.Loki);
                    EnterRoundEndServer(DeathrunRole.Loki, "Time Expired — Loki Wins", bal);
                    NotifyLocalBannerAndToast("TIME EXPIRED — LOKI WINS!");
                    return;
                }
            }
            else if (CurrentPhase == DeathrunPhase.FinaleSelect && PhaseRemainingSec <= 0f)
            {
                int maxExclusive = bal.EnableAsksvinSkyJoustFinale ? 5 : 4;
                DeathrunFinaleMode autoPick = IsFreeRunActive
                    ? (MatchRng.Next(0, 2) == 0 ? DeathrunFinaleMode.VikingKnifePit : DeathrunFinaleMode.CrowbarShoveBridge)
                    : (DeathrunFinaleMode)MatchRng.Next(0, maxExclusive);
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
                    EnterRoundEndServer(DeathrunRole.Runner, "Runner Won Valhalla Finale", bal);
                    NotifyLocalBannerAndToast("RUNNER VICTORY IN VALHALLA FINALE!");
                }
                else if (!runnerAlive || PhaseRemainingSec <= 0f)
                {
                    AwardRoleWins(DeathrunRole.Loki);
                    EnterRoundEndServer(DeathrunRole.Loki, "Loki Prevailed in Valhalla Finale", bal);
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
                ResetSiegeAegisPyreState();
                DeathrunCourseManager.SetArenaEnvironment("ThunderStorm");
                EnterPhaseServer(DeathrunPhase.Siege, bal.SiegeNightDurationSec);
                NotifyLocalBannerAndToast("MIDNIGHT FALLS! WAVE 1 DRAUGR HORDE APPROACHING!");
                return;
            }

            if (CurrentPhase == DeathrunPhase.Siege)
            {
                int prevWave = ActiveWaveNumber;
                float effectiveElapsed = Mathf.Max(_phaseElapsedSec, Mathf.Max(0f, bal.SiegeNightDurationSec - PhaseRemainingSec));
                ActiveWaveNumber = DeathrunBotController.ComputeSiegeWaveNumber(effectiveElapsed, bal.SiegeNightDurationSec);
                if (ActiveWaveNumber != prevWave)
                {
                    BroadcastCurrentMatchState();
                }

                TickPendingUndeadRespawns(dt);

                if (CountAliveHumanByRole(DeathrunRole.Survivor) == 0 && CountAliveByRole(DeathrunRole.Survivor) == 0 && ServerPlayers.Count > 0)
                {
                    AwardRoleWins(DeathrunRole.Undead);
                    EnterRoundEndServer(DeathrunRole.Undead, "Meadhall Fell — Undead Horde Wins", bal);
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

                int remainingUnextracted = CountUnextractedAliveHumanSurvivors();
                int extracted = CountExtractedSurvivors();

                if (remainingUnextracted == 0)
                {
                    if (extracted > 0)
                    {
                        AwardRoleWins(DeathrunRole.Survivor);
                        EnterRoundEndServer(DeathrunRole.Survivor, $"Survivors Extracted ({extracted})", bal);
                        NotifyLocalBannerAndToast($"SURVIVORS EXTRACTED ({extracted}) — VIKING VICTORY!");
                    }
                    else
                    {
                        AwardRoleWins(DeathrunRole.Undead);
                        EnterRoundEndServer(DeathrunRole.Undead, "No Survivors Extracted", bal);
                        NotifyLocalBannerAndToast("NO SURVIVORS EXTRACTED — UNDEAD HORDE WINS!");
                    }

                    return;
                }

                if (PhaseRemainingSec <= 0f)
                {
                    if (extracted > 0)
                    {
                        AwardRoleWins(DeathrunRole.Survivor);
                        EnterRoundEndServer(DeathrunRole.Survivor, $"Extraction Complete ({extracted} Saved)", bal);
                        NotifyLocalBannerAndToast($"EXTRACTION COMPLETE ({extracted} SAVED) — SURVIVORS WIN!");
                    }
                    else
                    {
                        AwardRoleWins(DeathrunRole.Undead);
                        EnterRoundEndServer(DeathrunRole.Undead, "Extraction Failed", bal);
                        NotifyLocalBannerAndToast("EXTRACTION FAILED — UNDEAD HORDE WINS!");
                    }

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
                string actionKey = DeathrunConfig.GetActionKeyLabel();
                string useKey = DeathrunConfig.GetUseKeyLabel();
                string derbyStartToast = bal.EnableAsksvinLavaRodeoMutator
                    ? $"ASKSVIN LAVA RODEO! MOUNT ASKSVINS [{useKey}], DROP MELONBOMBS [{actionKey}] & KNOCK RIVALS INTO THE LAVA!"
                    : $"SKATE! DROP MELONBOMBS [{actionKey}] & KNOCK RIVALS INTO THE LAVA!";
                NotifyLocalBannerAndToast(derbyStartToast);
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
                        if (crumbled.Count > 0)
                        {
                            for (int i = 0; i < crumbled.Count; i++)
                            {
                                DerbyGridCell c = crumbled[i];
                                DeathrunCourseManager.DestroyDerbyTileVisualServer(c.Tier, c.Row, c.Col);
                            }

                            BroadcastCurrentMatchState();
                        }
                    }
                }

                int aliveSkaters = CountAliveByRole(DeathrunRole.DerbySkater);
                if ((ServerPlayers.Count > 1 && aliveSkaters <= 1) ||
                    (ServerPlayers.Count == 1 && aliveSkaters == 0) ||
                    PhaseRemainingSec <= 0f)
                {
                    AwardLastStandingDerbyWin();
                    EnterRoundEndServer(DeathrunRole.DerbySkater, "Knockback Derby Complete", bal);
                    NotifyLocalBannerAndToast("KNOCKBACK DERBY COMPLETE!");
                    return;
                }
            }
            else if (CurrentPhase == DeathrunPhase.RoundEnd && PhaseRemainingSec <= 0f)
            {
                HandleRoundEndTransitionServer();
            }
        }

        private static void TickRunicSpleefServer(float dt, DeathrunBalanceData bal)
        {
            if (CurrentPhase == DeathrunPhase.Prep && PhaseRemainingSec <= 0f)
            {
                RoundElapsedSec = 0f;
                EnterPhaseServer(DeathrunPhase.DerbyActive, bal.DerbyDurationSec);
                string actionKey = DeathrunConfig.GetActionKeyLabel();
                string secKey = DeathrunConfig.GetSecondaryKeyLabel();
                NotifyLocalBannerAndToast($"RUNIC SPLEEF! TILES CRUMBLE IN 0.55s — [{actionKey}] FROST-PICK CHISEL | [{secKey}] BASALT SAVE!");
                return;
            }

            if (CurrentPhase == DeathrunPhase.DerbyActive && _derbyGrid != null && _spleefSim != null)
            {
                SampleRunicSpleefFootstepsServer();
                SpleefTickResult spleefTick = _spleefSim.Tick(dt);

                if (spleefTick.WarningStartedCellIndices.Count > 0)
                {
                    DeathrunRpcBus.BroadcastSpleefTileWarn(
                        spleefTick.WarningStartedCellIndices,
                        _spleefSim.TileDecaySec);
                }

                if (spleefTick.NewlyCrumbledCells.Count > 0)
                {
                    for (int i = 0; i < spleefTick.NewlyCrumbledCells.Count; i++)
                    {
                        DerbyGridCell c = spleefTick.NewlyCrumbledCells[i];
                        DeathrunCourseManager.DestroyDerbyTileVisualServer(c.Tier, c.Row, c.Col);
                    }

                    BroadcastCurrentMatchState();
                }

                // Sudden Death perimeter crumble when PhaseRemainingSec <= DerbySuddenDeathSec
                if (PhaseRemainingSec <= bal.DerbySuddenDeathSec)
                {
                    _suddenDeathRingTimerSec -= dt;
                    if (_suddenDeathRingTimerSec <= 0f)
                    {
                        _suddenDeathRingTimerSec = SuddenDeathRingIntervalSec;
                        List<DerbyGridCell> crumbled = _derbyGrid.AdvanceSuddenDeathRing();
                        if (crumbled.Count > 0)
                        {
                            for (int i = 0; i < crumbled.Count; i++)
                            {
                                DerbyGridCell c = crumbled[i];
                                DeathrunCourseManager.DestroyDerbyTileVisualServer(c.Tier, c.Row, c.Col);
                            }

                            BroadcastCurrentMatchState();
                        }
                    }
                }

                int aliveSkaters = CountAliveByRole(DeathrunRole.DerbySkater);
                if ((ServerPlayers.Count > 1 && aliveSkaters <= 1) ||
                    (ServerPlayers.Count == 1 && aliveSkaters == 0) ||
                    PhaseRemainingSec <= 0f)
                {
                    AwardLastStandingDerbyWin();
                    EnterRoundEndServer(DeathrunRole.DerbySkater, "Runic Spleef Complete", bal);
                    NotifyLocalBannerAndToast("RUNIC SPLEEF COMPLETE!");
                    return;
                }
            }
            else if (CurrentPhase == DeathrunPhase.RoundEnd && PhaseRemainingSec <= 0f)
            {
                HandleRoundEndTransitionServer();
            }
        }

        private static void SampleRunicSpleefFootstepsServer()
        {
            if (_derbyGrid == null || _spleefSim == null)
            {
                return;
            }

            Vector3 origin = DeathrunCourseManager.CourseOrigin;

            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (rec == null || !rec.IsAlive || rec.Role != DeathrunRole.DerbySkater)
                {
                    continue;
                }

                if (!TryResolveParticipantWorldPositionServer(rec.PeerId, out Vector3 pos))
                {
                    continue;
                }

                if (pos.y < DeathrunCourseManager.ActiveDerbyKillFloorY)
                {
                    continue;
                }

                if (_derbyGrid.IsGlacierArchipelago)
                {
                    if (_derbyGrid.TryGetCellAtWorldPos(pos.x, pos.y, pos.z, out DerbyGridCell floeCell, intactOnly: true) &&
                        floeCell != null &&
                        Mathf.Abs(pos.y - floeCell.WorldY) <= 1.45f)
                    {
                        _spleefSim.TriggerFootstepDecay(floeCell.Tier, floeCell.Row, floeCell.Col, out _);
                    }
                }
                else
                {
                    MapWorldPosToDerbyCell(pos, out int tier, out int row, out int col);
                    float tierWorldY = origin.y + ((_derbyGrid.Tiers - 1 - tier) * DerbyGridSimulation.DefaultTierSpacingY);
                    if (Mathf.Abs(pos.y - tierWorldY) <= 1.45f)
                    {
                        _spleefSim.TriggerFootstepDecay(tier, row, col, out _);
                    }
                }
            }
        }

        private static void TickHotPotatoServer(float dt, DeathrunBalanceData bal)
        {
            if (CurrentPhase == DeathrunPhase.Prep && PhaseRemainingSec <= 0f)
            {
                RoundElapsedSec = 0f;
                EnterPhaseServer(DeathrunPhase.DerbyActive, Mathf.Max(bal.DerbyDurationSec, 120f));
                CollectAliveSkaterPeerIds(AliveSkatersScratch);
                if (_hotPotatoSim != null && AliveSkatersScratch.Count > 1)
                {
                    _hotPotatoSim.StartNextCycle(AliveSkatersScratch);
                    BroadcastHotPotatoSyncServer();
                }

                _hotPotatoSyncTimerSec = HotPotatoSyncIntervalSec;
                string actionKey = DeathrunConfig.GetActionKeyLabel();
                string secKey = DeathrunConfig.GetSecondaryKeyLabel();
                NotifyLocalBannerAndToast($"HOT POTATO! PASS THE CURSED CORE [{actionKey}] BEFORE DETONATION! CLEAN RUNNERS: [{secKey}] SMOKE JUKE!");
                return;
            }

            if (CurrentPhase == DeathrunPhase.DerbyActive && _hotPotatoSim != null)
            {
                CollectAliveSkaterPeerIds(AliveSkatersScratch);
                if (_hotPotatoSim.ActiveHolders.Count == 0 && !_hotPotatoSim.IsRoundComplete && AliveSkatersScratch.Count > 1)
                {
                    _hotPotatoSim.StartNextCycle(AliveSkatersScratch);
                    BroadcastHotPotatoSyncServer();
                }

                HotPotatoTickResult hpRes = _hotPotatoSim.Tick(dt, AliveSkatersScratch);
                if (hpRes.EliminatedPeerIds.Count > 0)
                {
                    // Mark all simultaneously detonated participants dead up-front so callbacks never see stale alive counts
                    for (int i = 0; i < hpRes.EliminatedPeerIds.Count; i++)
                    {
                        if (ServerPlayers.TryGetValue(hpRes.EliminatedPeerIds[i], out PlayerRecord preDeadRec) && preDeadRec != null)
                        {
                            preDeadRec.IsAlive = false;
                        }
                    }

                    for (int i = 0; i < hpRes.EliminatedPeerIds.Count; i++)
                    {
                        string victimId = hpRes.EliminatedPeerIds[i];
                        string victimName = ServerPlayers.TryGetValue(victimId, out PlayerRecord vRec)
                            ? vRec.DisplayName
                            : victimId;
                        Vector3 boomPos = TryResolveParticipantWorldPositionServer(victimId, out Vector3 resolvedPos)
                            ? resolvedPos
                            : DeathrunCourseManager.CourseOrigin + new Vector3(0f, 25.5f, 0f);

                        if (vRec != null && vRec.IsBot)
                        {
                            DeathrunBotController.EliminateBotByPeerIdServer(victimId);
                        }
                        else if (vRec != null)
                        {
                            vRec.Role = DeathrunRole.Spectator;
                            if (_activeCourse != null)
                            {
                                TeleportPeerToServer(
                                    vRec.PeerId,
                                    DeathrunCourseManager.ToWorld(_activeCourse.SpectatorOffset),
                                    Quaternion.identity,
                                    TeleportReasonSpectator);
                            }
                        }

                        BroadcastHotPotatoSyncServer(
                            hasExplosion: true,
                            victimPeerId: victimId,
                            victimName: victimName,
                            boomPos: boomPos);
                        NotifyLocalBannerAndToast($"{victimName} DETONATED WITH THE CURSED CORE!");
                    }

                    BroadcastCurrentMatchState();
                    BroadcastCurrentScoreboard();
                }
                else if (hpRes.StartedNewCycle)
                {
                    BroadcastHotPotatoSyncServer();
                }

                _hotPotatoSyncTimerSec -= dt;
                if (_hotPotatoSyncTimerSec <= 0f)
                {
                    _hotPotatoSyncTimerSec = HotPotatoSyncIntervalSec;
                    BroadcastHotPotatoSyncServer();
                }

                int aliveSkaters = CountAliveByRole(DeathrunRole.DerbySkater);
                if (hpRes.RoundComplete ||
                    (ServerPlayers.Count > 1 && aliveSkaters <= 1) ||
                    (ServerPlayers.Count == 1 && aliveSkaters == 0) ||
                    PhaseRemainingSec <= 0f)
                {
                    AwardLastStandingDerbyWin();
                    EnterRoundEndServer(DeathrunRole.DerbySkater, "Hot Potato Complete", bal);
                    NotifyLocalBannerAndToast("HOT POTATO COMPLETE!");
                    return;
                }
            }
            else if (CurrentPhase == DeathrunPhase.RoundEnd && PhaseRemainingSec <= 0f)
            {
                HandleRoundEndTransitionServer();
            }
        }

        private static void EnterRoundEndServer(DeathrunRole winningRole, string summary, DeathrunBalanceData bal)
        {
            _roundWinningRole = winningRole;
            _roundWinnerSummary = summary ?? "Round Complete";

            // Safe Asksvin mount teardown BEFORE RoundEnd cleanup
            DeathrunMythicTwistsController.DespawnAsksvinMountsSafeServer(DeathrunRpcBus.BroadcastForceDismount);

            EnterPhaseServer(DeathrunPhase.RoundEnd, bal.RoundEndDurationSec);

            // Compute & broadcast Match Superlative Awards (DR_MatchAwardsSync)
            DeathrunMatchAwardsData awards = BuildRoundAwardsServer(_roundWinnerSummary);
            LatestMatchAwards = awards;
            DeathrunRpcBus.BroadcastMatchAwards(awards);

            // Publish human-only summary to ValheimPartyHub
            PublishPartyHubRoundCompletedServer();

            BroadcastCurrentMatchState();
            BroadcastCurrentScoreboard();
        }

        private static void HandleRoundEndTransitionServer()
        {
            if (_partyHubLegActive)
            {
                if (_partyHubCurrentRound < _partyHubTargetRounds)
                {
                    _partyHubCurrentRound++;
                    string nextCourse = PickNextCourse(CurrentMode, ActiveCourseName);
                    if (StartMatchServer(CurrentMode, nextCourse, _configuredBotCount, _practiceSoloLoki, out _))
                    {
                        ApplyActivePartyHubLegModifiersServer(CurrentMode);
                    }
                }
                else
                {
                    _partyHubLegActive = false;
                    _partyHubLegFreeRun = false;
                    _partyHubLegDoubleSpeed = false;
                    StopMatchServer("PartyHub leg completed");
                    RestorePrePartyHubBalanceIfNeeded();
                }

                return;
            }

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
            DeathrunBotController.TickClient(dt);

            if (IsMatchActive && (ZNet.instance == null || !ZNet.instance.IsServer()))
            {
                PhaseRemainingSec = Mathf.Max(0f, PhaseRemainingSec - dt);
                if (CurrentPhase == DeathrunPhase.Running ||
                    CurrentPhase == DeathrunPhase.Siege ||
                    CurrentPhase == DeathrunPhase.DerbyActive)
                {
                    RoundElapsedSec += dt;
                }

                if (CurrentMode == DeathrunGameMode.HotPotato && CurrentPhase == DeathrunPhase.DerbyActive && HotPotatoFuseRemaining > 0f)
                {
                    HotPotatoFuseRemaining = Mathf.Max(0f, HotPotatoFuseRemaining - dt);
                }
            }

            if (LocalSpleefChiselCooldown > 0f)
            {
                LocalSpleefChiselCooldown = Mathf.Max(0f, LocalSpleefChiselCooldown - dt);
            }

            if (LocalJukeCooldown > 0f)
            {
                LocalJukeCooldown = Mathf.Max(0f, LocalJukeCooldown - dt);
            }

            HandleGlobalHotkeys();

            DeathrunBalanceData bal = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();
            bool isDerbySuddenDeath = (CurrentMode == DeathrunGameMode.KnockbackDerby || CurrentMode == DeathrunGameMode.RunicSpleef) &&
                                      CurrentPhase == DeathrunPhase.DerbyActive &&
                                      PhaseRemainingSec <= bal.DerbySuddenDeathSec;

            DeathrunAtmosphereController.UpdateAtmosphere(
                dt,
                IsMatchActive,
                CurrentMode,
                CurrentPhase,
                ActiveWaveNumber,
                isDerbySuddenDeath,
                bal.EnableDynamicMusicAndIndoorAudio);

            Player localPlayer = Player.m_localPlayer;
            if (localPlayer == null)
            {
                _warpFloorHoldActive = false;
                return;
            }

            if (_warpFloorHoldActive)
            {
                TickWarpFloorHoldClient(localPlayer, dt);
            }

            bool isBuiltGroundedSiegeClient =
                IsMatchActive &&
                CurrentMode == DeathrunGameMode.DraugrSiege &&
                DeathrunCourseManager.ActivePlacementKind == DeathrunPlacementKind.GroundedLand &&
                !DeathrunCourseManager.IsOpenWorldSiegeActive;
            DeathrunGroundedLocator.TickContinuousFoliageSweep(
                dt,
                isBuiltGroundedSiegeClient,
                DeathrunCourseManager.CourseOrigin);

            if (IsMatchActive && CurrentMode == DeathrunGameMode.HotPotato && CurrentPhase == DeathrunPhase.DerbyActive && ClientHotPotatoHolderPeerIds.Count > 0)
            {
                Player primaryHolder = null;
                Transform primaryHolderTransform = null;
                string primaryPeerId = ClientHotPotatoHolderPeerIds[0];

                if (IsLocalHotPotatoHolder)
                {
                    primaryHolder = localPlayer;
                    primaryHolderTransform = localPlayer.transform;
                }
                else
                {
                    List<Player> allPlayers = Player.GetAllPlayers();
                    if (allPlayers != null)
                    {
                        for (int i = 0; i < allPlayers.Count; i++)
                        {
                            Player candidate = allPlayers[i];
                            if (candidate == null || candidate.IsDead())
                            {
                                continue;
                            }

                            string candidateKey = DeathrunCombatFirewall.ResolveNormalizedPeerId(candidate);
                            if (!string.IsNullOrEmpty(candidateKey) && DeathrunPeerIdHelper.AreSamePeer(candidateKey, primaryPeerId))
                            {
                                primaryHolder = candidate;
                                primaryHolderTransform = candidate.transform;
                                break;
                            }
                        }
                    }

                    if (primaryHolderTransform == null)
                    {
                        DeathrunBotController.TryGetBotVisualTransform(primaryPeerId, out primaryHolderTransform);
                    }
                }

                DeathrunMovementAndGadgets.UpdateHotPotatoOverheadCore(
                    primaryHolderTransform,
                    primaryHolder,
                    HotPotatoFuseRemaining,
                    HotPotatoFuseMax);
            }
            else if (CurrentMode != DeathrunGameMode.HotPotato || CurrentPhase != DeathrunPhase.DerbyActive)
            {
                DeathrunMovementAndGadgets.UpdateHotPotatoOverheadCore(null, 0f, 1f);
            }

            // Live mode HUD state updates (Spleef intact floes, Hot Potato holder/fuse/juke, Siege Aegis Pyre)
            if (IsMatchActive)
            {
                if (CurrentMode == DeathrunGameMode.RunicSpleef)
                {
                    int intactTiles = _derbyGrid != null
                        ? (_derbyGrid.IsGlacierArchipelago
                            ? _derbyGrid.CountAliveCells(0)
                            : (_derbyGrid.CountAliveCells(0) + _derbyGrid.CountAliveCells(1) + _derbyGrid.CountAliveCells(2)))
                        : 0;
                    int totalTiles = _derbyGrid != null && _derbyGrid.IsGlacierArchipelago
                        ? GlacierArchipelagoMath.ArchipelagoFloeCount
                        : (DerbyGridSimulation.DefaultTiers * DerbyGridSimulation.DefaultRows * DerbyGridSimulation.DefaultCols);
                    DeathrunHudOverlay.SetSpleefHudState(LocalSpleefChiselCooldown, intactTiles, totalTiles);
                }
                else if (CurrentMode == DeathrunGameMode.HotPotato)
                {
                    string holderPeerId = ClientHotPotatoHolderPeerIds.Count > 0 ? ClientHotPotatoHolderPeerIds[0] : string.Empty;
                    string holderName = ResolveDisplayNameForPeerId(holderPeerId);
                    bool jukeReady = LocalJukeCooldown <= 0.05f && !ClientHotPotatoUsedJukePeerIds.Contains(GetLocalPeerKey());
                    DeathrunHudOverlay.SetHotPotatoHudState(
                        IsLocalHotPotatoHolder,
                        holderName,
                        HotPotatoFuseRemaining,
                        HotPotatoFuseMax,
                        jukeReady,
                        Mathf.Max(0, _lastClientHotPotatoCycleIndex));
                }
                else if (CurrentMode == DeathrunGameMode.DraugrSiege)
                {
                    DeathrunHudOverlay.SetSiegeAegisPyreIntegrity(SiegeAegisPyreIntegrityPct);
                }
            }

            if (!IsMatchActive)
            {
                if (_warpFloorHoldActive)
                {
                    ReleaseWarpFloorHold(localPlayer);
                }

                DeathrunMovementAndGadgets.CleanupArcadeModeVisuals();
                DeathrunHudOverlay.SetReticleHint(string.Empty, false);
                DeathrunTacticalRadar.UpdateRadar(
                    dt,
                    isActive: false,
                    enabled: false,
                    DeathrunCourseManager.CourseOrigin,
                    DeathrunTacticalRadar.DefaultRadarHalfSpanMeters,
                    localPlayer.transform.position,
                    localPlayer.transform.eulerAngles.y,
                    null);
                DeathrunMythicTwistsController.ApplyMistlandsDemisterClient(false, false, false);
                if (DeathrunSpectatorCameraPatches.IsSpectatorCamActive)
                {
                    DeathrunSpectatorCameraPatches.ExitSpectator();
                }

                return;
            }

            if (!CharacterSnapshotService.HasActiveSnapshot && LocalRole != DeathrunRole.None)
            {
                CharacterSnapshotService.CaptureLocalSnapshot(localPlayer);
            }

            CharacterSnapshotService.ClearThermalDebuffs(localPlayer);

            EnsureLocalCourseLoadedClient();
            ApplyLocalPhaseAndRoleTransitions(localPlayer);

            DeathrunMovementAndGadgets.ApplyModePhysics(
                localPlayer,
                CurrentMode,
                LocalRole,
                LocalUndeadClass,
                bal,
                _activeCourse,
                DeathrunCourseManager.CourseOrigin);

            // v1.2.0 RunicSpleef & HotPotato traction + +18% Cursed Core holder sprint multiplier
            if (LocalRole == DeathrunRole.DerbySkater)
            {
                if (CurrentMode == DeathrunGameMode.RunicSpleef)
                {
                    localPlayer.m_iceShoes = false;
                    localPlayer.m_airControl = Mathf.Max(localPlayer.m_airControl, 0.55f);
                }
                else if (CurrentMode == DeathrunGameMode.HotPotato)
                {
                    localPlayer.m_iceShoes = false;
                    localPlayer.m_airControl = Mathf.Max(localPlayer.m_airControl, 0.65f);
                    if (IsLocalHotPotatoHolder)
                    {
                        localPlayer.m_runSpeed *= HotPotatoSimulation.DefaultHolderSprintMultiplier;
                        localPlayer.m_speed *= HotPotatoSimulation.DefaultHolderSprintMultiplier;
                    }
                }
            }

            // PB Racing Ghost Wisp tick
            if (CurrentMode == DeathrunGameMode.LokisGauntlet &&
                CurrentPhase == DeathrunPhase.Running &&
                LocalRole == DeathrunRole.Runner)
            {
                DeathrunGhostController.TickRun(
                    dt,
                    RoundElapsedSec,
                    localPlayer.transform.position,
                    localPlayer.transform.eulerAngles.y,
                    DeathrunCourseManager.CourseOrigin);
            }

            // Valkyrie swooping extraction visual
            bool extractionActive = CurrentMode == DeathrunGameMode.DraugrSiege &&
                                    CurrentPhase == DeathrunPhase.Extraction &&
                                    bal.EnableValkyrieExtractionAndRavenCast;
            Vector3 extractWorld = _activeCourse != null
                ? DeathrunCourseManager.ToWorld(_activeCourse.ExtractionOffset)
                : DeathrunCourseManager.CourseOrigin;
            DeathrunMythicTwistsController.UpdateValkyrieExtractionClient(dt, extractionActive, extractWorld);

            // Mistlands Demister Leader-Draft
            bool isGauntletRunning = CurrentMode == DeathrunGameMode.LokisGauntlet && CurrentPhase == DeathrunPhase.Running;
            bool isLocalDemisterLeader = IsLocalPlayerDemisterLeader();
            DeathrunMythicTwistsController.ApplyMistlandsDemisterClient(
                bal.EnableMistlandsDemisterGauntlet,
                isLocalDemisterLeader,
                isGauntletRunning);

            // 128x128 4 Hz Tactical Minimap Radar
            UpdateTacticalRadarClient(dt, localPlayer, bal);

            UpdateContextualReticleHint(localPlayer);
            HandleMatchActionHotkeys(localPlayer);
            TickLocalSpectatorControls(localPlayer);
            TickLocalKillFloorAndCheckpoints(localPlayer, dt);
        }

        private static void UpdateTacticalRadarClient(float dt, Player localPlayer, DeathrunBalanceData bal)
        {
            RadarBlipsScratch.Clear();

            if (_activeCourse != null)
            {
                if (_activeCourse.Checkpoints != null)
                {
                    for (int i = 0; i < _activeCourse.Checkpoints.Count; i++)
                    {
                        CheckpointDef cp = _activeCourse.Checkpoints[i];
                        if (cp != null)
                        {
                            Vector3 cpPos = DeathrunCourseManager.ToWorld(cp.Offset);
                            RadarBlipsScratch.Add(new DeathrunRadarBlip(cpPos.x, cpPos.z, DeathrunRadarBlip.KindCheckpoint));
                        }
                    }
                }

                if (CurrentMode == DeathrunGameMode.LokisGauntlet)
                {
                    Vector3 portalPos = DeathrunCourseManager.ToWorld(_activeCourse.PortalOffset);
                    RadarBlipsScratch.Add(new DeathrunRadarBlip(portalPos.x, portalPos.z, DeathrunRadarBlip.KindPortalOrExtract));
                }
                else if (CurrentMode == DeathrunGameMode.DraugrSiege)
                {
                    Vector3 extPos = DeathrunCourseManager.ToWorld(_activeCourse.ExtractionOffset);
                    RadarBlipsScratch.Add(new DeathrunRadarBlip(extPos.x, extPos.z, DeathrunRadarBlip.KindPortalOrExtract));
                }
            }

            // Traps: Loki sees all armed traps; Runners only see telegraphing/active traps
            TrapController.CopyStationInfos(RadarTrapsScratch);
            for (int i = 0; i < RadarTrapsScratch.Count; i++)
            {
                TrapStationInfo st = RadarTrapsScratch[i];
                if (LocalRole == DeathrunRole.Loki || st.IsTelegraphing || st.IsActive)
                {
                    RadarBlipsScratch.Add(new DeathrunRadarBlip(st.Center.x, st.Center.z, DeathrunRadarBlip.KindTrapActive));
                }
            }

            // Living human players
            List<Player> players = Player.GetAllPlayers();
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p == null || p == localPlayer || p.IsDead())
                    {
                        continue;
                    }

                    string pid = DeathrunCombatFirewall.ResolveNormalizedPeerId(p);
                    DeathrunRole role = ResolvePlayerRoleByPeerId(pid);
                    if (role == DeathrunRole.Spectator || role == DeathrunRole.None)
                    {
                        continue;
                    }

                    byte kind;
                    if (role == DeathrunRole.Loki) kind = DeathrunRadarBlip.KindLoki;
                    else if (role == DeathrunRole.Undead || role == DeathrunRole.DerbySkater) kind = DeathrunRadarBlip.KindUndeadOrRival;
                    else kind = DeathrunRadarBlip.KindRunner;

                    Vector3 pos = p.transform.position;
                    RadarBlipsScratch.Add(new DeathrunRadarBlip(pos.x, pos.z, kind));
                }
            }

            // Living AI 2.0 bots
            DeathrunBotController.CopyBotRadarBlips(RadarBlipsScratch);

            DeathrunTacticalRadar.UpdateRadar(
                dt,
                IsMatchActive,
                bal.EnableTacticalMinimapRadar,
                DeathrunCourseManager.CourseOrigin,
                DeathrunTacticalRadar.DefaultRadarHalfSpanMeters,
                localPlayer.transform.position,
                localPlayer.transform.eulerAngles.y,
                RadarBlipsScratch);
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
                    else if (TrapController.TryFindNearestPedestalTrap(
                        localPlayer.transform.position,
                        4.2f,
                        out int nearTrapId,
                        out string nearName,
                        out bool nearReady,
                        out bool nearActive,
                        out bool nearSpent,
                        out float nearCd))
                    {
                        if (nearReady)
                        {
                            DeathrunRpcBus.SendTrapTriggerRequest(TrapController.GetTrapKey(nearTrapId));
                        }
                        else if (nearActive)
                        {
                            ShowLocalMessage(localPlayer, $"{nearName} is already active!");
                        }
                        else if (nearSpent)
                        {
                            ShowLocalMessage(localPlayer, $"{nearName} is spent for this round.");
                        }
                        else if (nearCd > 0.05f)
                        {
                            ShowLocalMessage(localPlayer, $"{nearName} cooling down ({nearCd:0.0}s).");
                        }
                    }
                }
            }
            else if (CurrentMode == DeathrunGameMode.DraugrSiege && LocalRole == DeathrunRole.Survivor)
            {
                if (DeathrunMovementAndGadgets.TryRepairAimedBarricadeLocal(localPlayer, out ZDOID zdoId))
                {
                    DeathrunRpcBus.SendBarricadeActionRequest(
                        DeathrunRpcBus.BarricadeOpRepair,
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
            else if (CurrentMode == DeathrunGameMode.RunicSpleef && LocalRole == DeathrunRole.DerbySkater)
            {
                if (LocalSpleefChiselCooldown > 0.01f)
                {
                    ShowLocalMessage(localPlayer, $"Frost-Pick Chisel recharging ({LocalSpleefChiselCooldown:0.0}s)...");
                    return;
                }

                Vector3 lookDir = localPlayer.GetLookDir();
                lookDir.y = 0f;
                if (lookDir.sqrMagnitude < 0.01f)
                {
                    lookDir = localPlayer.transform.forward;
                    lookDir.y = 0f;
                }

                lookDir = lookDir.sqrMagnitude > 0.001f ? lookDir.normalized : Vector3.forward;
                Vector3 targetWorld = localPlayer.transform.position + (lookDir * DeathrunCourseManager.GetActiveDerbyTileSpacing());
                MapWorldPosToDerbyCell(targetWorld, out int tier, out int row, out int col);
                int cellIndex = DeathrunRoundPolicy.PackDerbyCellIndex(tier, row, col);
                LocalSpleefChiselCooldown = RunicSpleefSimulation.DefaultChiselCooldownSec;
                DeathrunRpcBus.SendObjectiveReq(DeathrunRpcBus.ObjectiveOpSpleefChisel, cellIndex, targetWorld);
            }
            else if (CurrentMode == DeathrunGameMode.HotPotato && LocalRole == DeathrunRole.DerbySkater)
            {
                if (!IsLocalHotPotatoHolder)
                {
                    string secKey = DeathrunConfig.GetSecondaryKeyLabel();
                    ShowLocalMessage(localPlayer, $"You are clean — press [{secKey}] for Smoke Juke when chased!");
                    return;
                }

                Vector3 lookDir = localPlayer.GetLookDir();
                lookDir.y = 0f;
                if (lookDir.sqrMagnitude < 0.01f)
                {
                    lookDir = localPlayer.transform.forward;
                    lookDir.y = 0f;
                }

                lookDir = lookDir.sqrMagnitude > 0.001f ? lookDir.normalized : Vector3.forward;
                Vector3 aimPos = localPlayer.transform.position + (lookDir * 2.5f);
                DeathrunRpcBus.SendObjectiveReq(DeathrunRpcBus.ObjectiveOpHotPotatoPass, 0, aimPos);
            }
        }

        private static void ExecuteLocalSecondaryAction(Player localPlayer)
        {
            if (LocalRole == DeathrunRole.Spectator)
            {
                // Spectator cycling is handled directly by DeathrunSpectatorCameraPatches ([;] / LMB)
                SpectatingTargetName = DeathrunSpectatorCameraPatches.CurrentTargetLabel;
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

            if (CurrentMode == DeathrunGameMode.HotPotato && LocalRole == DeathrunRole.DerbySkater)
            {
                if (IsLocalHotPotatoHolder)
                {
                    string actionKey = DeathrunConfig.GetActionKeyLabel();
                    ShowLocalMessage(localPlayer, $"Core holders cannot Smoke Juke — press [{actionKey}] to PASS!");
                    return;
                }

                string localKey = GetLocalPeerKey();
                if (LocalJukeCooldown > 0.01f || ClientHotPotatoUsedJukePeerIds.Contains(localKey))
                {
                    ShowLocalMessage(localPlayer, "Smoke Juke recharging (resets on next fuse)!");
                    return;
                }

                Vector3 dashDir = localPlayer.GetLookDir();
                dashDir.y = 0f;
                if (dashDir.sqrMagnitude < 0.01f)
                {
                    dashDir = localPlayer.transform.forward;
                    dashDir.y = 0f;
                }

                dashDir = dashDir.sqrMagnitude > 0.001f ? dashDir.normalized : Vector3.forward;
                LocalJukeCooldown = HotPotatoSimulation.DefaultJukeCooldownSec;
                DeathrunRpcBus.SendObjectiveReq(DeathrunRpcBus.ObjectiveOpHotPotatoJuke, 0, dashDir);
                return;
            }

            if (((CurrentMode == DeathrunGameMode.KnockbackDerby || CurrentMode == DeathrunGameMode.RunicSpleef) && LocalRole == DeathrunRole.DerbySkater) ||
                (CurrentMode == DeathrunGameMode.LokisGauntlet && LocalRole == DeathrunRole.Runner))
            {
                if (LocalBasaltCharges <= 0)
                {
                    ShowLocalMessage(localPlayer, "No BombLava Basalt Pad charges remaining.");
                    return;
                }

                Vector3 padPos = localPlayer.transform.position + new Vector3(0f, -1.2f, 0f);
                DeathrunRpcBus.SendBasaltPadRequest(padPos, CurrentMode == DeathrunGameMode.KnockbackDerby || CurrentMode == DeathrunGameMode.RunicSpleef);
            }
        }

        private static void TickLocalSpectatorControls(Player localPlayer)
        {
            bool shouldSpectate = IsMatchActive &&
                                  CurrentPhase != DeathrunPhase.RoundEnd &&
                                  LocalRole == DeathrunRole.Spectator &&
                                  !DeathrunKillcamController.IsKillcamActive;

            if (!shouldSpectate)
            {
                if (DeathrunSpectatorCameraPatches.IsSpectatorCamActive)
                {
                    DeathrunSpectatorCameraPatches.ExitSpectator();
                }

                SpectatingTargetName = string.Empty;
                return;
            }

            if (!DeathrunSpectatorCameraPatches.IsSpectatorCamActive)
            {
                Vector3 startPos = _activeCourse != null
                    ? DeathrunCourseManager.ToWorld(_activeCourse.SpectatorOffset)
                    : (localPlayer != null ? localPlayer.transform.position + Vector3.up * 6f : DeathrunCourseManager.CourseOrigin);
                DeathrunSpectatorCameraPatches.EnterSpectator(startPos);
            }

            SpectatorTargetsScratch.Clear();
            List<Player> players = Player.GetAllPlayers();
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p == null || p == localPlayer || p.IsDead())
                    {
                        continue;
                    }

                    string pid = DeathrunCombatFirewall.ResolveNormalizedPeerId(p);
                    DeathrunRole role = ResolvePlayerRoleByPeerId(pid);
                    if (role == DeathrunRole.Spectator || role == DeathrunRole.None)
                    {
                        continue;
                    }

                    SpectatorTargetsScratch.Add((p.transform.position, p.GetPlayerName() ?? "Viking"));
                }
            }

            DeathrunBotController.CopyLivingBotSpectatorTargets(SpectatorTargetsScratch);
            DeathrunSpectatorCameraPatches.UpdateTargets(SpectatorTargetsScratch);
            SpectatingTargetName = DeathrunSpectatorCameraPatches.CurrentTargetLabel;
        }

        private static void UpdateContextualReticleHint(Player localPlayer)
        {
            string actionKey = DeathrunConfig.GetActionKeyLabel();
            string secKey = DeathrunConfig.GetSecondaryKeyLabel();
            string useKey = DeathrunConfig.GetUseKeyLabel();

            if (CurrentMode == DeathrunGameMode.LokisGauntlet)
            {
                if (LocalRole == DeathrunRole.Runner)
                {
                    bool hasGrappleHint = DeathrunMovementAndGadgets.AimedGrappleAnchor != null;
                    if (!hasGrappleHint && localPlayer != null)
                    {
                        IReadOnlyList<GrapplingPoint> grapples = DeathrunCourseManager.ActiveGrapples;
                        if (grapples != null && grapples.Count > 0)
                        {
                            Vector3 playerPos = localPlayer.transform.position;
                            Vector3 lookDir = localPlayer.GetLookDir();
                            for (int i = 0; i < grapples.Count; i++)
                            {
                                GrapplingPoint gp = grapples[i];
                                if (gp == null)
                                {
                                    continue;
                                }

                                Vector3 delta = gp.transform.position - playerPos;
                                float dist = delta.magnitude;
                                if (dist <= 16f && dist > 0.5f && (dist <= 10.5f || Vector3.Dot(lookDir, delta / dist) >= 0.35f))
                                {
                                    hasGrappleHint = true;
                                    break;
                                }
                            }
                        }
                    }

                    if (hasGrappleHint)
                    {
                        DeathrunHudOverlay.SetReticleHint($"[{actionKey}] GRAPPLE SWING", true);
                        return;
                    }
                }

                if (LocalRole == DeathrunRole.Loki && localPlayer != null)
                {
                    if (TrapController.TryFindNearestPedestalTrap(
                        localPlayer.transform.position,
                        4.2f,
                        out int nearTrapId,
                        out string nearName,
                        out bool nearReady,
                        out bool nearActive,
                        out bool nearSpent,
                        out float nearCd))
                    {
                        if (nearReady)
                        {
                            DeathrunHudOverlay.SetReticleHint($"[{actionKey}] / [{useKey}] FIRE TRAP: {nearName} (READY)", true);
                        }
                        else if (nearActive)
                        {
                            DeathrunHudOverlay.SetReticleHint($"TRAP ACTIVE: {nearName}", false);
                        }
                        else if (nearSpent)
                        {
                            DeathrunHudOverlay.SetReticleHint($"TRAP SPENT: {nearName}", false);
                        }
                        else
                        {
                            DeathrunHudOverlay.SetReticleHint($"TRAP COOLING: {nearName} ({nearCd:0.0}s)", false);
                        }

                        return;
                    }

                    if (TrapController.TryFindAimedLever(localPlayer, 14f, out int trapId))
                    {
                        string disp = TrapController.GetTrapDisplayName(trapId);
                        DeathrunHudOverlay.SetReticleHint($"[{actionKey}] / [{useKey}] FIRE TRAP: {disp} (READY)", true);
                        return;
                    }
                }
            }
            else if (CurrentMode == DeathrunGameMode.DraugrSiege && LocalRole == DeathrunRole.Survivor)
            {
                if (DeathrunMovementAndGadgets.TryRepairAimedBarricadeLocal(localPlayer, out _))
                {
                    DeathrunHudOverlay.SetReticleHint($"[{actionKey}] REPAIR BARRICADE (+80 HP / 8 Nails)", true);
                    return;
                }
            }

            else if (CurrentMode == DeathrunGameMode.RunicSpleef && LocalRole == DeathrunRole.DerbySkater)
            {
                if (LocalSpleefChiselCooldown <= 0.01f)
                {
                    DeathrunHudOverlay.SetReticleHint($"[{actionKey}] FROST-PICK CHISEL | [{secKey}] BASALT SAVE", true);
                    return;
                }
            }
            else if (CurrentMode == DeathrunGameMode.HotPotato && LocalRole == DeathrunRole.DerbySkater)
            {
                if (IsLocalHotPotatoHolder)
                {
                    DeathrunHudOverlay.SetReticleHint($"[{actionKey}] PASS CURSED CORE! ({HotPotatoFuseRemaining:0.0}s)", true);
                    return;
                }

                if (LocalJukeCooldown <= 0.01f && !ClientHotPotatoUsedJukePeerIds.Contains(GetLocalPeerKey()))
                {
                    DeathrunHudOverlay.SetReticleHint($"[{secKey}] SMOKE JUKE READY", true);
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

            float killFloor = IsSkyGridMode(CurrentMode)
                ? DeathrunCourseManager.ActiveDerbyKillFloorY
                : DeathrunCourseManager.ActiveKillFloorY;

            if (localPlayer.transform.position.y < killFloor && _localKillFloorCooldownSec <= 0f)
            {
                _localKillFloorCooldownSec = 1.25f;
                DeathrunMovementAndGadgets.ForceLocalDismount(localPlayer);
                DeathrunMovementAndGadgets.ForceDetachAllGrapples(localPlayer);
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

            // Checkpoints for PB Ghost splits and respawn anchor
            if (CurrentMode == DeathrunGameMode.LokisGauntlet &&
                CurrentPhase == DeathrunPhase.Running &&
                LocalRole == DeathrunRole.Runner &&
                _activeCourse != null &&
                _activeCourse.Checkpoints != null)
            {
                string localPeer = DeathrunCombatFirewall.ResolveNormalizedPeerId(localPlayer);
                for (int i = 0; i < _activeCourse.Checkpoints.Count; i++)
                {
                    CheckpointDef cp = _activeCourse.Checkpoints[i];
                    if (cp == null || cp.CheckpointIndex <= _localCheckpointReached)
                    {
                        continue;
                    }

                    Vector3 cpWorld = DeathrunCourseManager.ToWorld(cp.Offset);
                    if (Vector3.Distance(localPlayer.transform.position, cpWorld) <= cp.Radius)
                    {
                        _localCheckpointReached = cp.CheckpointIndex;
                        if (ZNet.instance == null || ZNet.instance.IsServer())
                        {
                            if (ServerPlayers.TryGetValue(localPeer, out PlayerRecord rec) && cp.CheckpointIndex > rec.CheckpointIndex)
                            {
                                rec.CheckpointIndex = cp.CheckpointIndex;
                                BroadcastCurrentScoreboard();
                            }
                        }
                        else
                        {
                            DeathrunRpcBus.SendObjectiveReq(
                                DeathrunRpcBus.ObjectiveOpCheckpointReached,
                                cp.CheckpointIndex,
                                localPlayer.transform.position);
                        }

                        DeathrunGhostController.RecordCheckpointSplit(cp.CheckpointIndex, RoundElapsedSec);
                        if (DeathrunGhostController.ActiveSplitIsAhead &&
                            (DeathrunBalanceConfig.Current?.EnableValkyrieExtractionAndRavenCast ?? true))
                        {
                            DeathrunMythicTwistsController.TriggerRavenCalloutClient(
                                useMunin: false,
                                "Swift as Sleipnir! Ahead of PB!");
                        }

                        ShowLocalMessage(localPlayer, $"Checkpoint #{cp.CheckpointIndex} reached!");
                        break;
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

            DeathrunCourseManager.SetExtractionPortalOpen(CurrentPhase == DeathrunPhase.Extraction);

            if (LocalRole == DeathrunRole.Spectator || localPlayer.IsDead())
            {
                DeathrunMovementAndGadgets.ForceLocalDismount(localPlayer);
            }

            DeathrunBalanceData bal = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();

            DeathrunFinaleMode? finaleForLoadout =
                CurrentPhase == DeathrunPhase.FinaleDuel ? ActiveFinaleMode : (DeathrunFinaleMode?)null;

            if (CurrentPhase == DeathrunPhase.Prep ||
                CurrentPhase == DeathrunPhase.Fortify ||
                CurrentPhase == DeathrunPhase.Siege ||
                CurrentPhase == DeathrunPhase.Extraction ||
                CurrentPhase == DeathrunPhase.Running ||
                CurrentPhase == DeathrunPhase.DerbyActive ||
                CurrentPhase == DeathrunPhase.FinaleDuel)
            {
                CharacterSnapshotService.ClearWeatherDebuffs(localPlayer);
            }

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
                    _localCheckpointReached = 0;
                    DeathrunKillcamController.CancelKillcam();
                    DeathrunSpectatorCameraPatches.ExitSpectator();
                    DeathrunGhostController.StopAndCleanup();

                    Vector3 spawnPos = ResolveSpawnPositionForRole(LocalRole);
                    WarpLocalPlayerWithFloorHold(localPlayer, spawnPos, Quaternion.identity);

                    if (CurrentPhase == DeathrunPhase.Fortify &&
                        CurrentMode == DeathrunGameMode.DraugrSiege &&
                        (ZNet.instance == null || !ZNet.instance.IsServer()))
                    {
                        string useKey = DeathrunConfig.GetUseKeyLabel();
                        string fortifyToast = bal.EnableSiegeShieldGeneratorDome
                            ? $"FORTIFY THE MEADHALL! Place barricades & tend the Meadhall Hearth Dome Ward ([{useKey}] Refuel / [Shift+{useKey}] Overcharge)!"
                            : "FORTIFY THE MEADHALL! Place barricades before the Draugr horde arrives!";
                        NotifyLocalBannerAndToast(fortifyToast);
                    }
                }
                else if (CurrentPhase == DeathrunPhase.DerbyActive)
                {
                    if (ZNet.instance == null || !ZNet.instance.IsServer())
                    {
                        string actionKey = DeathrunConfig.GetActionKeyLabel();
                        string secKey = DeathrunConfig.GetSecondaryKeyLabel();
                        string useKey = DeathrunConfig.GetUseKeyLabel();
                        string startToast;
                        if (CurrentMode == DeathrunGameMode.RunicSpleef)
                        {
                            startToast = $"RUNIC SPLEEF! TILES CRUMBLE IN 0.55s — [{actionKey}] FROST-PICK CHISEL | [{secKey}] BASALT SAVE!";
                        }
                        else if (CurrentMode == DeathrunGameMode.HotPotato)
                        {
                            startToast = $"HOT POTATO! PASS THE CURSED CORE [{actionKey}] BEFORE DETONATION! CLEAN RUNNERS: [{secKey}] SMOKE JUKE!";
                        }
                        else
                        {
                            startToast = bal.EnableAsksvinLavaRodeoMutator
                                ? $"ASKSVIN LAVA RODEO! MOUNT ASKSVINS [{useKey}], DROP MELONBOMBS [{actionKey}] & KNOCK RIVALS INTO THE LAVA!"
                                : $"SKATE! DROP MELONBOMBS [{actionKey}] & KNOCK RIVALS INTO THE LAVA!";
                        }

                        NotifyLocalBannerAndToast(startToast);
                    }
                }
                else if (CurrentPhase == DeathrunPhase.Running)
                {
                    _localCheckpointReached = 0;
                    if (CurrentMode == DeathrunGameMode.LokisGauntlet && LocalRole == DeathrunRole.Runner)
                    {
                        DeathrunGhostController.BeginRun(
                            ActiveCourseName,
                            localPlayer.GetPlayerName() ?? "Runner",
                            DeathrunCourseManager.CourseOrigin,
                            IsFreeRunActive,
                            bal.EnablePbGhostWisp);
                    }

                    if (bal.EnableValkyrieExtractionAndRavenCast)
                    {
                        DeathrunMythicTwistsController.TriggerRavenCalloutClient(
                            useMunin: false,
                            "Sprint true, Vikings — Loki watches from above!");
                    }
                }
                else if (CurrentPhase == DeathrunPhase.FinaleSelect)
                {
                    if (CurrentMode == DeathrunGameMode.LokisGauntlet && LocalRole == DeathrunRole.Runner)
                    {
                        DeathrunGhostController.CompleteRun(RoundElapsedSec);
                        DeathrunFinaleVoteModal.Open(PhaseRemainingSec);
                    }
                    else
                    {
                        DeathrunGhostController.StopAndCleanup();
                    }
                }
                else if (CurrentPhase == DeathrunPhase.Extraction)
                {
                    if (bal.EnableValkyrieExtractionAndRavenCast)
                    {
                        DeathrunMythicTwistsController.TriggerRavenCalloutClient(
                            useMunin: false,
                            "The Valkyrie descends! Reach the Bifrost extraction beam!");
                    }
                }
                else if (CurrentPhase == DeathrunPhase.RoundEnd)
                {
                    DeathrunGhostController.StopAndCleanup();
                    DeathrunKillcamController.CancelKillcam();
                    DeathrunSpectatorCameraPatches.ExitSpectator();
                    DeathrunFinaleVoteModal.Close();
                }
            }
            else if (roleChanged && LocalRole == DeathrunRole.Spectator && _activeCourse != null)
            {
                WarpLocalPlayerWithFloorHold(
                    localPlayer,
                    DeathrunCourseManager.ToWorld(_activeCourse.SpectatorOffset),
                    Quaternion.identity);
            }
        }

        // --------------------------------------------------------------------
        // Command Router (/dr & dr)
        // --------------------------------------------------------------------

        public static string ExecuteCommand(string[] args, bool isLocalAdmin)
        {
            if (args == null || args.Length == 0)
            {
                return "Usage: /dr <start [gauntlet|siege|derby|spleef|hotpotato] [course] | here | stop | capture <name> [gauntlet|siege|derby] | practice [runner|loki|siege|derby|spleef|hotpotato] [course] | freerun | pb [course] | profile <save|load|list|reset> [name] | status | menu>";
            }

            string sub = args[0].Trim().ToLowerInvariant();
            switch (sub)
            {
                case "menu":
                {
                    if (!GUIManager.IsHeadless())
                    {
                        DeathrunHostMenuModal.Toggle();
                        return $"Toggled ValheimDeathrun [{DeathrunConfig.GetMenuKeyLabel()}] Host & Live Balance Studio menu.";
                    }
                    return "Menu is unavailable on a headless dedicated server.";
                }

                case "status":
                {
                    string mutexOwner = DeathrunCrossModMutex.GetCurrentOwner();
                    return $"ValheimDeathrun v{DeathrunConstants.PluginVersion} | Mode={CurrentMode} | Phase={CurrentPhase} ({PhaseRemainingSec:0.0}s) | Course={ActiveCourseName} | Players={ServerPlayers.Count} | Wave={ActiveWaveNumber} | SiegeMobs={DeathrunBotController.ActiveSiegeCreatureCount} | Mutex={(string.IsNullOrEmpty(mutexOwner) ? "Free" : mutexOwner)}";
                }

                case "capture":
                {
                    if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
                    {
                        return "Usage: /dr capture <name> [gauntlet|siege|derby]";
                    }

                    string captureName = args[1].Trim();
                    string modeToken = args.Length > 2 ? args[2].Trim() : "gauntlet";
                    return ExecuteCaptureFromUi(captureName, modeToken);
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

                case "here":
                {
                    if (!isLocalAdmin)
                    {
                        DeathrunRpcBus.SendHostCommandRequest("here");
                        return "Sent /dr here Open-World Siege request to server.";
                    }

                    Vector3? anchor = (!GUIManager.IsHeadless() && Player.m_localPlayer != null)
                        ? (Vector3?)Player.m_localPlayer.transform.position
                        : null;
                    StartMatchServer(
                        DeathrunGameMode.DraugrSiege,
                        DeathrunGroundedMath.OpenWorldSiegeCourseName,
                        0,
                        practiceSoloLoki: false,
                        out string hereFeedback,
                        hostAnchorPos: anchor);
                    return hereFeedback;
                }

                case "village":
                {
                    if (!isLocalAdmin)
                    {
                        DeathrunRpcBus.SendHostCommandRequest("village");
                        return "Sent /dr village Real Valheim Village Siege request to server.";
                    }

                    Vector3? anchor = (!GUIManager.IsHeadless() && Player.m_localPlayer != null)
                        ? (Vector3?)Player.m_localPlayer.transform.position
                        : null;
                    StartMatchServer(
                        DeathrunGameMode.DraugrSiege,
                        DeathrunGroundedMath.OpenWorldRealVillageCourseName,
                        0,
                        practiceSoloLoki: false,
                        out string villageFeedback,
                        hostAnchorPos: anchor);
                    return villageFeedback;
                }

                case "placement":
                {
                    if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
                    {
                        string currentPlacement = DeathrunConfig.CoursePlacementMode != null
                            ? DeathrunGroundedMath.NormalizePlacementMode(DeathrunConfig.CoursePlacementMode.Value)
                            : DeathrunGroundedMath.PlacementModeGrounded;
                        return $"Current CoursePlacementMode: {currentPlacement}. Usage: /dr placement <Grounded|OpenWorld|SkyCourseFallback>";
                    }

                    if (!isLocalAdmin)
                    {
                        DeathrunRpcBus.SendHostCommandRequest(string.Join(" ", args));
                        return $"Sent '/dr {string.Join(" ", args)}' request to server.";
                    }

                    string normalized = DeathrunGroundedMath.NormalizePlacementMode(args[1]);
                    if (DeathrunConfig.CoursePlacementMode != null)
                    {
                        DeathrunConfig.CoursePlacementMode.Value = normalized;
                    }

                    return $"Set CoursePlacementMode to '{normalized}'.";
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
                        StartMatchServer(DeathrunGameMode.KnockbackDerby, string.IsNullOrEmpty(courseArg) ? "GlacierDerbyGrid" : courseArg, defaultBots, practiceSoloLoki: false, out string fb);
                        return fb;
                    }

                    if (kind == "spleef" || kind == "runicspleef")
                    {
                        StartMatchServer(DeathrunGameMode.RunicSpleef, string.IsNullOrEmpty(courseArg) ? "GlacierDerbyGrid" : courseArg, defaultBots, practiceSoloLoki: false, out string fb);
                        return fb;
                    }

                    if (kind == "hotpotato" || kind == "potato")
                    {
                        StartMatchServer(DeathrunGameMode.HotPotato, string.IsNullOrEmpty(courseArg) ? "GlacierDerbyGrid" : courseArg, defaultBots, practiceSoloLoki: false, out string fb);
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
        // RPC Handlers (Invoked by DeathrunRpcBus)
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
            DeathrunCourseManager.SetExtractionPortalOpen(CurrentPhase == DeathrunPhase.Extraction);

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

            if (!IsMatchActive)
            {
                LatestMatchAwards = null;
                ResetSubmodeClientState();
            }

            if (!IsMatchActive && !GUIManager.IsHeadless())
            {
                DeathrunGhostController.StopAndCleanup();
                DeathrunKillcamController.CancelKillcam();
                DeathrunSpectatorCameraPatches.ExitSpectator();
                DeathrunAtmosphereController.Reset();
                DeathrunTacticalRadar.RestoreOriginalMap();
                DeathrunMythicTwistsController.ClearClientVisuals();
                DeathrunMythicTwistsController.ApplyMistlandsDemisterClient(false, false, false);
                DeathrunCourseManager.ClearClientCourseInteractables();
                DeathrunBotController.ClearClientProxies();
                _clientLoadedCourseKey = string.Empty;
                _clientDerbyGridSpawned = false;

                if (Player.m_localPlayer != null)
                {
                    DeathrunMovementAndGadgets.ForceDetachAllGrapples(Player.m_localPlayer);
                    DeathrunMovementAndGadgets.ForceLocalDismount(Player.m_localPlayer);
                    DeathrunMovementAndGadgets.RestorePhysicsDefaults(Player.m_localPlayer);
                    if (CharacterSnapshotService.HasActiveSnapshot)
                    {
                        CharacterSnapshotService.RestoreLocalSnapshot(Player.m_localPlayer, saveAfterRestore: false);
                    }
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

            DeathrunBalanceData bal = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();
            if (mode == DeathrunFinaleMode.AsksvinSkyJoust && !bal.EnableAsksvinSkyJoustFinale)
            {
                mode = DeathrunFinaleMode.CrowbarShoveBridge;
            }

            LaunchFinaleDuelServer(mode, bal);
        }

        /// <summary>
        /// DR-2 &amp; Track 4 server barricade/ShieldGenerator action handler.
        /// Validates DraugrSiege (Fortify/Siege) + living Survivor, spends/refunds Nails,
        /// destroys rejected remote barricade ZDOs, and routes ShieldGenerator refuel/overcharge.
        /// </summary>
        public static void OnRpcBarricadeActionReq(long sender, ZPackage pkg)
        {
            if (pkg == null || (ZNet.instance != null && !ZNet.instance.IsServer()))
            {
                return;
            }

            pkg.SetPos(0);
            int opCode = pkg.ReadInt();
            string prefabName = pkg.ReadString();
            Vector3 worldPos = pkg.ReadVector3();
            Quaternion rot = pkg.ReadQuaternion();
            ZDOID targetZdoId = pkg.ReadZDOID();

            string peerId = DeathrunRpcBus.ResolvePeerId(sender);
            bool validPhase = CurrentMode == DeathrunGameMode.DraugrSiege &&
                              (CurrentPhase == DeathrunPhase.Fortify || CurrentPhase == DeathrunPhase.Siege);
            bool validSurvivor = ServerPlayers.TryGetValue(peerId, out PlayerRecord rec) &&
                                 rec.Role == DeathrunRole.Survivor &&
                                 rec.IsAlive;

            if (!validPhase || !validSurvivor)
            {
                if (opCode == DeathrunRpcBus.BarricadeOpPlace)
                {
                    DestroyRejectedBarricadeZdoServer(targetZdoId);
                }

                return;
            }

            switch (opCode)
            {
                case DeathrunRpcBus.BarricadeOpPlace:
                {
                    if (!SiegeNailBudgetTracker.TryGetBarricadeSpec(prefabName, out BarricadePrefabSpec spec) ||
                        !SiegeNails.TrySpendNails(peerId, prefabName, out _))
                    {
                        DestroyRejectedBarricadeZdoServer(targetZdoId);
                        return;
                    }

                    StampAcceptedBarricadeZdoServer(targetZdoId, spec.MaxHp);
                    rec.NailsRemaining = SiegeNails.GetNails(peerId);
                    BroadcastCurrentMatchState();
                    BroadcastCurrentScoreboard();
                    break;
                }

                case DeathrunRpcBus.BarricadeOpRepair:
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

                    HandleBarricadeRepairedTelemetryServer(peerId);
                    rec.NailsRemaining = SiegeNails.GetNails(peerId);
                    BroadcastCurrentMatchState();
                    BroadcastCurrentScoreboard();
                    break;
                }

                case DeathrunRpcBus.BarricadeOpRefund:
                {
                    int refundAmount = SiegeNailBudgetTracker.TryGetBarricadeSpec(prefabName, out BarricadePrefabSpec spec)
                        ? spec.NailCost
                        : 10;
                    SiegeNails.RefundNails(peerId, refundAmount);
                    rec.NailsRemaining = SiegeNails.GetNails(peerId);
                    BroadcastCurrentMatchState();
                    BroadcastCurrentScoreboard();
                    break;
                }

                case DeathrunRpcBus.BarricadeOpShieldRefuel:
                case DeathrunRpcBus.BarricadeOpShieldOvercharge:
                {
                    bool handled = DeathrunMythicTwistsController.TryHandleShieldWardBarricadeOpServer(
                        opCode,
                        cost => TrySpendRawSiegeNailsServer(peerId, cost));
                    if (handled)
                    {
                        rec.NailsRemaining = SiegeNails.GetNails(peerId);
                        BroadcastCurrentMatchState();
                        BroadcastCurrentScoreboard();
                    }
                    break;
                }

                case DeathrunRpcBus.BarricadeOpStokeAegisPyre:
                {
                    if (HandleStokeAegisPyreServer(peerId))
                    {
                        rec.NailsRemaining = SiegeNails.GetNails(peerId);
                        BroadcastCurrentMatchState();
                        BroadcastCurrentScoreboard();
                    }
                    break;
                }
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

            // DR-6: Spatial proximity anti-cheat (<= 4.5m from authoritative player position)
            if (TryResolveAuthoritativeSenderPositionServer(sender, out Vector3 authPos) &&
                Vector3.Distance(authPos, worldPos) > MaxDerbyBombDropDistanceMeters)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.AntiCheat] Rejected DerbyBombDropReq from sender {sender} (dist > {MaxDerbyBombDropDistanceMeters}m).");
                return;
            }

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

            bool isSpawn = pkg.GetPos() < pkg.Size() && pkg.ReadBool();
            if (isSpawn)
            {
                Vector3 worldPos = pkg.GetPos() < pkg.Size() ? pkg.ReadVector3() : Vector3.zero;
                if (!GUIManager.IsHeadless() && (ZNet.instance == null || !ZNet.instance.IsServer()))
                {
                    DeathrunCourseManager.SpawnDerbyPowerupVisualLocal(powerup, tier, row, col, worldPos);
                }

                return;
            }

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

            // DR-6: Spatial proximity anti-cheat (<= 6.0m from authoritative player position)
            if (TryResolveAuthoritativeSenderPositionServer(sender, out Vector3 authPos) &&
                Vector3.Distance(authPos, worldPos) > MaxBasaltPadDistanceMeters)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.AntiCheat] Rejected BasaltPadReq from sender {sender} (dist > {MaxBasaltPadDistanceMeters}m).");
                return;
            }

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
            if ((ZNet.instance != null && !ZNet.instance.IsServer()) || string.IsNullOrWhiteSpace(commandLine))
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
            if (args.Length > 0 && string.Equals(args[0], "here", StringComparison.OrdinalIgnoreCase))
            {
                Vector3? senderAnchor = TryResolveAuthoritativeSenderPositionServer(sender, out Vector3 authPos)
                    ? (Vector3?)authPos
                    : null;
                StartMatchServer(
                    DeathrunGameMode.DraugrSiege,
                    DeathrunGroundedMath.OpenWorldSiegeCourseName,
                    0,
                    practiceSoloLoki: false,
                    out _,
                    hostAnchorPos: senderAnchor);
                return;
            }

            if (args.Length > 0 && string.Equals(args[0], "village", StringComparison.OrdinalIgnoreCase))
            {
                Vector3? senderAnchor = TryResolveAuthoritativeSenderPositionServer(sender, out Vector3 authPos)
                    ? (Vector3?)authPos
                    : null;
                StartMatchServer(
                    DeathrunGameMode.DraugrSiege,
                    DeathrunGroundedMath.OpenWorldRealVillageCourseName,
                    0,
                    practiceSoloLoki: false,
                    out _,
                    hostAnchorPos: senderAnchor);
                return;
            }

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
            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
                return;
            }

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
        // v1.1.0 Client & Server Event Handlers (DR-1, DR-4, DR-5, Track 3 & 4)
        // --------------------------------------------------------------------

        private static void HandleDerbyBitmaskSyncClient(byte[] bitmask)
        {
            if (bitmask == null || bitmask.Length != DerbyGridSimulation.BitmaskByteLength)
            {
                return;
            }

            _derbyGrid?.ApplyIntactBitmask(bitmask);
            DeathrunCourseManager.ApplyDerbyIntactBitmaskClient(bitmask);
        }

        private static void HandleDemisterLeadersSyncClient(string[] leaders)
        {
            ClientDemisterLeaders.Clear();
            if (leaders != null)
            {
                for (int i = 0; i < leaders.Length; i++)
                {
                    if (!string.IsNullOrWhiteSpace(leaders[i]))
                    {
                        ClientDemisterLeaders.Add(leaders[i]);
                    }
                }
            }
        }

        private static void HandleTeleportPeerClient(Vector3 pos, Quaternion rot, byte reasonCode)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            Player local = Player.m_localPlayer;
            if (local == null)
            {
                return;
            }

            Quaternion safeRot = (rot.x == 0f && rot.y == 0f && rot.z == 0f && rot.w == 0f)
                ? Quaternion.identity
                : rot;
            WarpLocalPlayerWithFloorHold(local, pos, safeRot);
        }

        private static void HandleTrapImpulseClient(Vector3 impulse, float stunSec)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            DeathrunMovementAndGadgets.ApplyTrapImpulseLocal(impulse, stunSec);
        }

        private static void HandleCustomCourseSyncClient(string courseName, byte[] blueprintGzip, byte[] sidecarGzip)
        {
            if (string.IsNullOrWhiteSpace(courseName))
            {
                return;
            }

            if (DeathrunCourseCaptureService.TryDecompressGzip(blueprintGzip, out string bpText) &&
                DeathrunCourseCaptureService.TryDecompressGzip(sidecarGzip, out string sidecarJson))
            {
                DeathrunCourseManager.RegisterRemoteCustomCourse(courseName, bpText, sidecarJson);
                Jotunn.Logger.LogInfo($"[ValheimDeathrun.StateMachine] Cached remote custom course '{courseName}' from server.");
            }
        }

        private static void HandleKillcamEventClient(DeathrunKillcamData data)
        {
            if (GUIManager.IsHeadless() || data == null)
            {
                return;
            }

            if (!(DeathrunBalanceConfig.Current?.EnableSlowMoKillcam ?? true))
            {
                return;
            }

            DeathrunKillcamController.StartKillcam(
                new Vector3(data.FocusX, data.FocusY, data.FocusZ),
                data.KillerLabel,
                data.CauseLabel,
                data.IsTrap,
                data.DurationSec);
        }

        private static void HandleForceDismountClient()
        {
            if (GUIManager.IsHeadless() || Player.m_localPlayer == null)
            {
                return;
            }

            DeathrunMovementAndGadgets.ForceLocalDismount(Player.m_localPlayer);
        }

        private static void HandleMatchAwardsClient(DeathrunMatchAwardsData awards)
        {
            LatestMatchAwards = awards;
        }

        private static void HandleSpleefTileWarnClient(int cellIndex, float durationSec)
        {
            if (!GUIManager.IsHeadless() &&
                DeathrunCourseManager.TryGetDerbyTileObjectByCellIndex(cellIndex, out GameObject tileObj))
            {
                DeathrunMovementAndGadgets.TriggerSpleefTileWarningAndCrumble(tileObj, durationSec);
            }

            OnSpleefTileWarnedClient?.Invoke(cellIndex, durationSec);
        }

        public static void OnRpcHotPotatoSync(long sender, ZPackage pkg)
        {
            if (pkg == null)
            {
                return;
            }

            pkg.SetPos(0);
            int cycleIndex = pkg.ReadInt();
            int holderCount = Mathf.Clamp(pkg.ReadInt(), 0, DeathrunRpcBus.MaxHotPotatoHolders);

            ClientHotPotatoHolderPeerIds.Clear();
            string localKey = GetLocalPeerKey();
            bool localIsHolder = false;
            float minFuseRem = float.MaxValue;
            float minFuseMax = HotPotatoSimulation.DefaultInitialFuseSec;

            for (int i = 0; i < holderCount && pkg.GetPos() < pkg.Size(); i++)
            {
                string holderId = pkg.ReadString();
                float fuseRem = Mathf.Max(0f, pkg.ReadSingle());
                float fuseMax = Mathf.Max(1f, pkg.ReadSingle());
                float _ = pkg.ReadSingle(); // immunitySec

                if (!string.IsNullOrEmpty(holderId))
                {
                    ClientHotPotatoHolderPeerIds.Add(holderId);
                    if (DeathrunPeerIdHelper.AreSamePeer(holderId, localKey))
                    {
                        localIsHolder = true;
                    }
                }

                if (fuseRem < minFuseRem)
                {
                    minFuseRem = fuseRem;
                    minFuseMax = fuseMax;
                }
            }

            IsLocalHotPotatoHolder = localIsHolder;
            HotPotatoFuseRemaining = holderCount > 0 && minFuseRem < float.MaxValue ? minFuseRem : 0f;
            HotPotatoFuseMax = holderCount > 0 ? minFuseMax : HotPotatoSimulation.DefaultInitialFuseSec;

            if (cycleIndex != _lastClientHotPotatoCycleIndex)
            {
                _lastClientHotPotatoCycleIndex = cycleIndex;
                LocalJukeCooldown = 0f;
            }

            bool hasPass = pkg.GetPos() < pkg.Size() && pkg.ReadBool();
            if (hasPass)
            {
                int arcId = pkg.ReadInt();
                string fromPeer = pkg.ReadString();
                string toPeer = pkg.ReadString();
                Vector3 fromPos = pkg.ReadVector3();
                Vector3 toPos = pkg.ReadVector3();
                if (arcId != _lastHotPotatoPassArcId)
                {
                    _lastHotPotatoPassArcId = arcId;
                    if (!GUIManager.IsHeadless())
                    {
                        DeathrunMovementAndGadgets.SpawnHotPotatoPassArc(fromPos, toPos);
                    }
                    OnHotPotatoPassedClient?.Invoke(fromPeer, toPeer, fromPos, toPos);
                }
            }

            bool hasExplosion = pkg.GetPos() < pkg.Size() && pkg.ReadBool();
            if (hasExplosion)
            {
                string victimPeer = pkg.ReadString();
                string victimName = pkg.ReadString();
                Vector3 boomPos = pkg.ReadVector3();
                OnHotPotatoExplodedClient?.Invoke(victimPeer, victimName, boomPos);
                if (!GUIManager.IsHeadless() && !string.IsNullOrEmpty(victimName))
                {
                    DeathrunHudOverlay.SetTransientBanner($"{victimName} DETONATED WITH THE CURSED CORE!", 3.0f);
                }
            }

            ClientHotPotatoUsedJukePeerIds.Clear();
            if (pkg.GetPos() < pkg.Size())
            {
                int usedCount = Mathf.Clamp(pkg.ReadInt(), 0, DeathrunRpcBus.MaxHotPotatoUsedJukes);
                for (int i = 0; i < usedCount && pkg.GetPos() < pkg.Size(); i++)
                {
                    string usedPeer = pkg.ReadString();
                    if (!string.IsNullOrEmpty(usedPeer))
                    {
                        ClientHotPotatoUsedJukePeerIds.Add(DeathrunPeerIdHelper.NormalizePeerId(usedPeer));
                    }
                }
            }
        }

        private static void ResetSubmodeClientState()
        {
            ClientHotPotatoHolderPeerIds.Clear();
            ClientHotPotatoUsedJukePeerIds.Clear();
            HotPotatoFuseRemaining = 0f;
            HotPotatoFuseMax = HotPotatoSimulation.DefaultInitialFuseSec;
            IsLocalHotPotatoHolder = false;
            LocalSpleefChiselCooldown = 0f;
            LocalJukeCooldown = 0f;
            _lastHotPotatoPassArcId = 0;
            _lastClientHotPotatoCycleIndex = -1;
            ResetSiegeAegisPyreState();
        }

        private static void ResetSiegeAegisPyreState()
        {
            _siegeAegisPyreHp = SiegeAegisPyreMaxHp;
            SiegeAegisPyreIntegrityPct = 100;
            if (!GUIManager.IsHeadless())
            {
                DeathrunHudOverlay.SetSiegeAegisPyreIntegrity(100);
            }
        }

        public static void ApplySyncedSiegeAegisPyreIntegrityClient(int integrityPct)
        {
            SiegeAegisPyreIntegrityPct = Mathf.Clamp(integrityPct, 0, 100);
            if (!GUIManager.IsHeadless())
            {
                DeathrunHudOverlay.SetSiegeAegisPyreIntegrity(SiegeAegisPyreIntegrityPct);
            }
        }

        public static void DamageSiegeAegisPyreServer(float damage)
        {
            if ((ZNet.instance != null && !ZNet.instance.IsServer()) ||
                CurrentMode != DeathrunGameMode.DraugrSiege ||
                CurrentPhase != DeathrunPhase.Siege ||
                float.IsNaN(damage) ||
                float.IsInfinity(damage) ||
                damage <= 0f ||
                _siegeAegisPyreHp <= 0f)
            {
                return;
            }

            int prevPct = SiegeAegisPyreIntegrityPct;
            _siegeAegisPyreHp = Mathf.Max(0f, _siegeAegisPyreHp - damage);
            SiegeAegisPyreIntegrityPct = Mathf.Clamp(Mathf.RoundToInt((_siegeAegisPyreHp / SiegeAegisPyreMaxHp) * 100f), 0, 100);

            if (!GUIManager.IsHeadless())
            {
                DeathrunHudOverlay.SetSiegeAegisPyreIntegrity(SiegeAegisPyreIntegrityPct);
            }

            if (SiegeAegisPyreIntegrityPct != prevPct)
            {
                BroadcastCurrentMatchState();
            }

            if (_siegeAegisPyreHp <= 0f)
            {
                DeathrunBalanceData bal = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();
                AwardRoleWins(DeathrunRole.Undead);
                EnterRoundEndServer(DeathrunRole.Undead, "Aegis Pyre Extinguished — Undead Horde Wins", bal);
                NotifyLocalBannerAndToast("THE AEGIS PYRE HAS FALLEN — UNDEAD HORDE WINS!");
            }
        }

        public static bool RequestStokeAegisPyreLocal(Player localPlayer)
        {
            if (localPlayer == null || localPlayer.IsDead())
            {
                return false;
            }

            if (!IsMatchActive ||
                CurrentMode != DeathrunGameMode.DraugrSiege ||
                (CurrentPhase != DeathrunPhase.Fortify && CurrentPhase != DeathrunPhase.Siege) ||
                LocalRole != DeathrunRole.Survivor)
            {
                return false;
            }

            if (SiegeAegisPyreIntegrityPct >= 100)
            {
                ShowLocalMessage(localPlayer, "Aegis Pyre is already at 100% integrity!");
                return false;
            }

            if (LocalNailsRemaining < SiegeAegisPyreInteractable.StokeNailCost)
            {
                ShowLocalMessage(localPlayer, $"Need {SiegeAegisPyreInteractable.StokeNailCost} Nails to stoke the Aegis Pyre!");
                return false;
            }

            localPlayer.m_zanim?.SetTrigger("interact");
            DeathrunRpcBus.SendBarricadeActionReq(
                DeathrunRpcBus.BarricadeOpStokeAegisPyre,
                "aegis_pyre",
                ZDOID.None,
                localPlayer.transform.position);
            ShowLocalMessage(localPlayer, "Stoked the Valkyrie Aegis Pyre (+15% Integrity)!");
            return true;
        }

        private static bool HandleStokeAegisPyreServer(string peerId)
        {
            if ((ZNet.instance != null && !ZNet.instance.IsServer()) ||
                CurrentMode != DeathrunGameMode.DraugrSiege ||
                (CurrentPhase != DeathrunPhase.Fortify && CurrentPhase != DeathrunPhase.Siege) ||
                _siegeAegisPyreHp <= 0f ||
                _siegeAegisPyreHp >= (SiegeAegisPyreMaxHp - 1f))
            {
                return false;
            }

            if (!TrySpendRawSiegeNailsServer(peerId, SiegeAegisPyreInteractable.StokeNailCost))
            {
                return false;
            }

            _siegeAegisPyreHp = Mathf.Min(SiegeAegisPyreMaxHp, _siegeAegisPyreHp + (SiegeAegisPyreMaxHp * 0.15f));
            SiegeAegisPyreIntegrityPct = Mathf.Clamp(Mathf.RoundToInt((_siegeAegisPyreHp / SiegeAegisPyreMaxHp) * 100f), 0, 100);
            if (!GUIManager.IsHeadless())
            {
                DeathrunHudOverlay.SetSiegeAegisPyreIntegrity(SiegeAegisPyreIntegrityPct);
            }

            return true;
        }

        private static string ResolveDisplayNameForPeerId(string peerId)
        {
            if (string.IsNullOrWhiteSpace(peerId))
            {
                return string.Empty;
            }

            for (int i = 0; i < CachedScoreboard.Count; i++)
            {
                PlayerRecord rec = CachedScoreboard[i];
                if (rec != null && DeathrunPeerIdHelper.AreSamePeer(rec.PeerId, peerId) && !string.IsNullOrWhiteSpace(rec.DisplayName))
                {
                    return rec.DisplayName;
                }
            }

            return peerId;
        }

        private static void HandleTrapImpulsePeerRequestedServer(long peerUid, Vector3 impulse, float stunSec)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            DeathrunRpcBus.SendTrapImpulse(peerUid, impulse, stunSec);
        }

        private static void HandleTrapKillAttributedServer(
            string victimPeerId,
            Vector3 trapPos,
            string killerLabel,
            string causeLabel)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            // Attribute trap kill telemetry to active Loki(s)
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (rec.Role == DeathrunRole.Loki)
                {
                    DeathrunPlayerTelemetry t = GetOrCreateTelemetry(rec.PeerId, rec.DisplayName, rec.IsBot);
                    t.TrapKills++;
                }
            }

            DeathrunBotController.NotifyTrapKillByAiLoki();

            if (!GUIManager.IsHeadless() && (DeathrunBalanceConfig.Current?.EnableValkyrieExtractionAndRavenCast ?? true))
            {
                DeathrunMythicTwistsController.TriggerRavenCalloutClient(
                    useMunin: true,
                    $"Haha! {causeLabel} claims another Viking!");
            }

            long victimUid = ResolvePeerUidByPeerId(victimPeerId);
            if (victimUid != 0L || DeathrunPeerIdHelper.AreSamePeer(victimPeerId, GetLocalPeerKey()))
            {
                DeathrunRpcBus.SendKillcamEvent(victimUid, new DeathrunKillcamData
                {
                    FocusX = trapPos.x,
                    FocusY = trapPos.y,
                    FocusZ = trapPos.z,
                    KillerLabel = string.IsNullOrEmpty(killerLabel) ? "Loki" : killerLabel,
                    CauseLabel = string.IsNullOrEmpty(causeLabel) ? "Loki Trap" : causeLabel,
                    IsTrap = true,
                    DurationSec = DeathrunKillcamController.DefaultDurationSec
                });
            }
        }

        private static void HandleBarricadeRepairedTelemetryServer(string peerId)
        {
            if (string.IsNullOrEmpty(peerId))
            {
                return;
            }

            string name = ServerPlayers.TryGetValue(peerId, out PlayerRecord rec) ? rec.DisplayName : peerId;
            bool isBot = rec != null && rec.IsBot;
            DeathrunPlayerTelemetry t = GetOrCreateTelemetry(peerId, name, isBot);
            t.BarricadesRepaired++;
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

        public static void RequestLocalValhallaPortalReached(Vector3 clientPos)
        {
            if (ZNet.instance == null || ZNet.instance.IsServer())
            {
                HandleValhallaPortalReachedServer(0L, GetLocalPeerKey(), clientPos, Player.m_localPlayer);
                return;
            }

            DeathrunRpcBus.SendObjectiveReq(DeathrunRpcBus.ObjectiveOpValhallaPortalReached, 0, clientPos);
        }

        public static void RequestLocalExtractionPortalReached(Vector3 clientPos)
        {
            if (ZNet.instance == null || ZNet.instance.IsServer())
            {
                HandleExtractionPortalReachedServer(0L, GetLocalPeerKey(), clientPos);
                return;
            }

            DeathrunRpcBus.SendObjectiveReq(DeathrunRpcBus.ObjectiveOpExtractionPortalReached, 0, clientPos);
        }

        public static void RequestLocalDerbyPowerupClaim(int tier, int row, int col, Vector3 clientPos)
        {
            int cellIndex = DeathrunRoundPolicy.PackDerbyCellIndex(tier, row, col);
            if (ZNet.instance == null || ZNet.instance.IsServer())
            {
                HandleDerbyPowerupClaimServer(0L, GetLocalPeerKey(), cellIndex, clientPos);
                return;
            }

            DeathrunRpcBus.SendObjectiveReq(DeathrunRpcBus.ObjectiveOpDerbyPowerupClaim, cellIndex, clientPos);
        }

        private static void HandleObjectiveReqServer(long senderPeerId, byte opCode, int intArg, Vector3 clientPos)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            string peerId = DeathrunRpcBus.ResolvePeerId(senderPeerId);
            if (string.IsNullOrEmpty(peerId))
            {
                return;
            }

            switch (opCode)
            {
                case DeathrunRpcBus.ObjectiveOpValhallaPortalReached:
                    HandleValhallaPortalReachedServer(senderPeerId, peerId, clientPos, null);
                    break;
                case DeathrunRpcBus.ObjectiveOpExtractionPortalReached:
                    HandleExtractionPortalReachedServer(senderPeerId, peerId, clientPos);
                    break;
                case DeathrunRpcBus.ObjectiveOpCheckpointReached:
                    HandleCheckpointReachedServer(senderPeerId, peerId, intArg, clientPos);
                    break;
                case DeathrunRpcBus.ObjectiveOpDerbyPowerupClaim:
                    HandleDerbyPowerupClaimServer(senderPeerId, peerId, intArg, clientPos);
                    break;
                case DeathrunRpcBus.ObjectiveOpSpleefChisel:
                    HandleSpleefChiselServer(senderPeerId, peerId, intArg, clientPos);
                    break;
                case DeathrunRpcBus.ObjectiveOpHotPotatoPass:
                    HandleHotPotatoPassServer(senderPeerId, peerId, clientPos);
                    break;
                case DeathrunRpcBus.ObjectiveOpHotPotatoJuke:
                    HandleHotPotatoJukeServer(senderPeerId, peerId, clientPos);
                    break;
            }
        }

        private static void HandleSpleefChiselServer(
            long senderPeerId,
            string peerId,
            int cellIndex,
            Vector3 clientTargetPos)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            if (CurrentMode != DeathrunGameMode.RunicSpleef ||
                CurrentPhase != DeathrunPhase.DerbyActive ||
                _spleefSim == null ||
                _derbyGrid == null)
            {
                return;
            }

            if (!ServerPlayers.TryGetValue(peerId, out PlayerRecord rec) ||
                rec.Role != DeathrunRole.DerbySkater ||
                !rec.IsAlive)
            {
                return;
            }

            if (!DeathrunRoundPolicy.UnpackDerbyCellIndex(cellIndex, out int tier, out int row, out int col))
            {
                return;
            }

            DerbyGridCell cell = _derbyGrid.GetCell(tier, row, col);
            if (cell == null || cell.IsDestroyed)
            {
                return;
            }

            Vector3 cellPos = new Vector3(cell.WorldX, cell.WorldY, cell.WorldZ);
            if (TryResolveAuthoritativeSenderPositionServer(senderPeerId, out Vector3 authPos) &&
                Vector3.Distance(authPos, cellPos) > MaxSpleefChiselDistanceMeters)
            {
                return;
            }

            ExecuteSpleefChiselServer(peerId, tier, row, col);
        }

        private static void HandleSpleefBotChiselServer(string botPeerId, int tier, int row, int col)
        {
            if (CurrentMode != DeathrunGameMode.RunicSpleef || CurrentPhase != DeathrunPhase.DerbyActive)
            {
                return;
            }

            ExecuteSpleefChiselServer(botPeerId, tier, row, col);
        }

        private static void ExecuteSpleefChiselServer(string actorPeerId, int tier, int row, int col)
        {
            if (_spleefSim == null || _derbyGrid == null)
            {
                return;
            }

            if (!_spleefSim.TryChiselTile(actorPeerId, tier, row, col, out DerbyGridCell chiseled, out int chiseledIdx))
            {
                return;
            }

            // Broadcast molten-ice tremor/crumble warning BEFORE removing the floe from tracking so
            // SpleefTileCrumbleRunner visibly shakes, glows, and tumbles the chiseled ice floe into the sea!
            DeathrunRpcBus.BroadcastSpleefTileWarn(chiseledIdx, 0.42f);
            DeathrunCourseManager.DestroyDerbyTileVisualServer(tier, row, col);

            // Mild non-lethal knockback shove to rivals near the chiseled cell
            Vector3 cellPos = new Vector3(chiseled.WorldX, chiseled.WorldY, chiseled.WorldZ);
            Vector3 actorPos = TryResolveParticipantWorldPositionServer(actorPeerId, out Vector3 resolvedActor)
                ? resolvedActor
                : cellPos;

            foreach (PlayerRecord rival in ServerPlayers.Values)
            {
                if (rival == null || !rival.IsAlive || rival.Role != DeathrunRole.DerbySkater ||
                    DeathrunPeerIdHelper.AreSamePeer(rival.PeerId, actorPeerId))
                {
                    continue;
                }

                if (!TryResolveParticipantWorldPositionServer(rival.PeerId, out Vector3 rivalPos))
                {
                    continue;
                }

                if (Vector3.Distance(rivalPos, cellPos) <= 3.2f)
                {
                    Vector3 dir = rivalPos - actorPos;
                    dir.y = 0f;
                    dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward;
                    Vector3 impulse = (dir * RunicSpleefSimulation.DefaultChiselKnockbackForce) + (Vector3.up * 3.5f);

                    if (rival.IsBot)
                    {
                        DeathrunBotController.ApplyImpulseToBotByPeerIdServer(rival.PeerId, impulse);
                    }
                    else
                    {
                        long rivalUid = ResolvePeerUidByPeerId(rival.PeerId);
                        DeathrunRpcBus.SendTrapImpulse(rivalUid, impulse, 0.2f);
                    }
                }
            }

            BroadcastCurrentMatchState();
        }

        private static void HandleHotPotatoPassServer(long senderPeerId, string peerId, Vector3 aimHintPos)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            if (CurrentMode != DeathrunGameMode.HotPotato ||
                CurrentPhase != DeathrunPhase.DerbyActive ||
                _hotPotatoSim == null ||
                !_hotPotatoSim.TryGetHolderState(peerId, out HotPotatoHolderState holderState))
            {
                return;
            }

            if (!TryResolveAuthoritativeSenderPositionServer(senderPeerId, out Vector3 fromPos))
            {
                if (!TryResolveParticipantWorldPositionServer(peerId, out fromPos))
                {
                    return;
                }
            }

            Vector3 aimDir = aimHintPos - fromPos;
            aimDir.y = 0f;
            bool hasAim = aimDir.sqrMagnitude > 0.01f;
            if (hasAim)
            {
                aimDir.Normalize();
            }

            float maxRange = _hotPotatoSim.PassRadiusMeters + 0.35f;
            string bestTargetPeer = string.Empty;
            Vector3 bestTargetPos = Vector3.zero;
            float bestScore = float.MaxValue;

            foreach (PlayerRecord candidate in ServerPlayers.Values)
            {
                if (candidate == null || !candidate.IsAlive || candidate.Role != DeathrunRole.DerbySkater)
                {
                    continue;
                }

                if (DeathrunPeerIdHelper.AreSamePeer(candidate.PeerId, peerId) ||
                    _hotPotatoSim.IsHolder(candidate.PeerId))
                {
                    continue;
                }

                if (holderState.PassBackImmunitySec > 0.001f &&
                    !string.IsNullOrEmpty(holderState.LastPasserPeerId) &&
                    DeathrunPeerIdHelper.AreSamePeer(holderState.LastPasserPeerId, candidate.PeerId))
                {
                    continue;
                }

                if (!TryResolveParticipantWorldPositionServer(candidate.PeerId, out Vector3 candPos))
                {
                    continue;
                }

                float dist = Vector3.Distance(fromPos, candPos);
                if (dist > maxRange)
                {
                    continue;
                }

                float score = dist;
                if (hasAim)
                {
                    Vector3 toCand = candPos - fromPos;
                    toCand.y = 0f;
                    if (toCand.sqrMagnitude > 0.001f)
                    {
                        float dot = Vector3.Dot(aimDir, toCand.normalized);
                        score -= dot * 1.25f;
                    }
                }

                if (score < bestScore)
                {
                    bestScore = score;
                    bestTargetPeer = candidate.PeerId;
                    bestTargetPos = candPos;
                }
            }

            if (!string.IsNullOrEmpty(bestTargetPeer))
            {
                TryExecuteHotPotatoPassServer(peerId, bestTargetPeer, fromPos, bestTargetPos, 0.35f);
            }
        }

        private static void HandleHotPotatoBotPassServer(
            string fromBotPeerId,
            string toPeerId,
            Vector3 fromPos,
            Vector3 toPos)
        {
            if (CurrentMode != DeathrunGameMode.HotPotato || CurrentPhase != DeathrunPhase.DerbyActive)
            {
                return;
            }

            TryExecuteHotPotatoPassServer(fromBotPeerId, toPeerId, fromPos, toPos, 0.25f);
        }

        private static void TryExecuteHotPotatoPassServer(
            string fromPeerId,
            string toPeerId,
            Vector3 fromPos,
            Vector3 toPos,
            float rangeTolerance)
        {
            if (_hotPotatoSim == null)
            {
                return;
            }

            CollectAliveSkaterPeerIds(AliveSkatersScratch);
            if (!_hotPotatoSim.TryPassCore(
                    fromPeerId,
                    toPeerId,
                    new Vec3Data(fromPos.x, fromPos.y, fromPos.z),
                    new Vec3Data(toPos.x, toPos.y, toPos.z),
                    AliveSkatersScratch,
                    out HotPotatoPassEvent passEvt,
                    rangeTolerance))
            {
                return;
            }

            // Mild tag recoil on receiver
            Vector3 pushDir = toPos - fromPos;
            pushDir.y = 0f;
            pushDir = pushDir.sqrMagnitude > 0.01f ? pushDir.normalized : Vector3.forward;
            Vector3 impulse = (pushDir * 4.5f) + (Vector3.up * 1.8f);

            if (ServerPlayers.TryGetValue(toPeerId, out PlayerRecord targetRec))
            {
                if (targetRec.IsBot)
                {
                    DeathrunBotController.ApplyImpulseToBotByPeerIdServer(toPeerId, impulse);
                }
                else
                {
                    long uid = ResolvePeerUidByPeerId(toPeerId);
                    DeathrunRpcBus.SendTrapImpulse(uid, impulse, 0.2f);
                }
            }

            BroadcastHotPotatoSyncServer(
                hasPass: true,
                passArcId: passEvt.ArcId,
                passFromPeerId: passEvt.FromPeerId,
                passToPeerId: passEvt.ToPeerId,
                passFromPos: fromPos,
                passToPos: toPos);
        }

        private static void HandleHotPotatoJukeServer(long senderPeerId, string peerId, Vector3 dashDir)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            if (CurrentMode != DeathrunGameMode.HotPotato ||
                CurrentPhase != DeathrunPhase.DerbyActive ||
                _hotPotatoSim == null)
            {
                return;
            }

            if (!ServerPlayers.TryGetValue(peerId, out PlayerRecord rec) ||
                rec.Role != DeathrunRole.DerbySkater ||
                !rec.IsAlive)
            {
                return;
            }

            if (!_hotPotatoSim.TryUseJuke(peerId))
            {
                return;
            }

            Vector3 horiz = new Vector3(dashDir.x, 0f, dashDir.z);
            horiz = horiz.sqrMagnitude > 0.01f ? horiz.normalized : Vector3.forward;
            Vector3 impulse = (horiz * 10.5f) + (Vector3.up * 2.2f);
            DeathrunRpcBus.SendTrapImpulse(senderPeerId, impulse, 0f);
            BroadcastHotPotatoSyncServer();
        }

        private static void HandleHotPotatoBotJukeServer(string botPeerId, Vector3 botPos)
        {
            if (CurrentMode == DeathrunGameMode.HotPotato && CurrentPhase == DeathrunPhase.DerbyActive)
            {
                BroadcastHotPotatoSyncServer();
            }
        }

        private static void BroadcastHotPotatoSyncServer(
            bool hasPass = false,
            int passArcId = 0,
            string passFromPeerId = "",
            string passToPeerId = "",
            Vector3 passFromPos = default,
            Vector3 passToPos = default,
            bool hasExplosion = false,
            string victimPeerId = "",
            string victimName = "",
            Vector3 boomPos = default)
        {
            if (_hotPotatoSim == null)
            {
                return;
            }

            List<string> usedJukes = _hotPotatoSim.CopyUsedJukePeerIds();
            DeathrunRpcBus.BroadcastHotPotatoSync(
                _hotPotatoSim.CycleIndex,
                _hotPotatoSim.ActiveHolders,
                hasPass,
                passArcId,
                passFromPeerId,
                passToPeerId,
                passFromPos,
                passToPos,
                hasExplosion,
                victimPeerId,
                victimName,
                boomPos,
                usedJukes);
        }

        private static void CollectAliveSkaterPeerIds(List<string> dest)
        {
            dest.Clear();
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (rec != null && rec.IsAlive && !rec.IsDisconnected && rec.Role == DeathrunRole.DerbySkater)
                {
                    dest.Add(rec.PeerId);
                }
            }
        }

        private static bool TryResolveParticipantWorldPositionServer(string peerId, out Vector3 worldPos)
        {
            worldPos = Vector3.zero;
            if (string.IsNullOrEmpty(peerId))
            {
                return false;
            }

            if (DeathrunBotController.TryGetBotPositionByPeerId(peerId, out worldPos))
            {
                return true;
            }

            if (!GUIManager.IsHeadless() &&
                Player.m_localPlayer != null &&
                DeathrunPeerIdHelper.AreSamePeer(peerId, GetLocalPeerKey()))
            {
                worldPos = Player.m_localPlayer.transform.position;
                return true;
            }

            long uid = ResolvePeerUidByPeerId(peerId);
            if (uid != 0L && TryResolveAuthoritativeSenderPositionServer(uid, out worldPos))
            {
                return true;
            }

            List<Player> players = Player.GetAllPlayers();
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p != null && DeathrunPeerIdHelper.AreSamePeer(DeathrunCombatFirewall.ResolveNormalizedPeerId(p), peerId))
                    {
                        worldPos = p.transform.position;
                        return true;
                    }
                }
            }

            return false;
        }

        private static void HandleValhallaPortalReachedServer(
            long senderPeerId,
            string peerId,
            Vector3 clientPos,
            Player localRunnerOrNull)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            if (CurrentMode != DeathrunGameMode.LokisGauntlet || CurrentPhase != DeathrunPhase.Running || _activeCourse == null)
            {
                return;
            }

            if (!ServerPlayers.TryGetValue(peerId, out PlayerRecord rec) || rec.Role != DeathrunRole.Runner || !rec.IsAlive)
            {
                return;
            }

            Vector3 portalWorld = DeathrunCourseManager.ToWorld(_activeCourse.PortalOffset);
            Vector3 authPos = TryResolveAuthoritativeSenderPositionServer(senderPeerId, out Vector3 resolvedPos)
                ? resolvedPos
                : clientPos;
            if (Vector3.Distance(authPos, portalWorld) > MaxPortalObjectiveDistanceMeters)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.Objective] Rejected ValhallaPortalReached from {peerId} (dist > {MaxPortalObjectiveDistanceMeters}m).");
                return;
            }

            float runTime = Mathf.Max(0.01f, RoundElapsedSec);
            DeathrunPlayerTelemetry t = GetOrCreateTelemetry(peerId, rec.DisplayName, rec.IsBot);
            if (t.BestFinishSec <= 0f || runTime < t.BestFinishSec)
            {
                t.BestFinishSec = runTime;
            }

            if (!IsFreeRunActive &&
                PersonalBests.RecordRun(ActiveCourseName, peerId, rec.DisplayName, runTime, out float prevBest, out bool isNewBest))
            {
                PersonalBests.SaveToFile(PersonalBestsFilePath);
                if (rec.BestRunTimeSec <= 0f || runTime < rec.BestRunTimeSec)
                {
                    rec.BestRunTimeSec = runTime;
                }

                DeathrunRpcBus.BroadcastPersonalBest(ActiveCourseName, peerId, rec.DisplayName, runTime, prevBest, isNewBest);
            }

            if (!GUIManager.IsHeadless() && localRunnerOrNull != null && localRunnerOrNull == Player.m_localPlayer)
            {
                DeathrunGhostController.CompleteRun(runTime);
            }

            BeginFinaleSelectionServer(peerId);
        }

        private static void HandleExtractionPortalReachedServer(long senderPeerId, string peerId, Vector3 clientPos)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            if (CurrentMode != DeathrunGameMode.DraugrSiege || CurrentPhase != DeathrunPhase.Extraction || _activeCourse == null)
            {
                return;
            }

            if (!ServerPlayers.TryGetValue(peerId, out PlayerRecord rec) ||
                rec.Role != DeathrunRole.Survivor ||
                !rec.IsAlive ||
                rec.Extracted)
            {
                return;
            }

            Vector3 extractWorld = DeathrunCourseManager.ToWorld(_activeCourse.ExtractionOffset);
            Vector3 authPos = TryResolveAuthoritativeSenderPositionServer(senderPeerId, out Vector3 resolvedPos)
                ? resolvedPos
                : clientPos;
            if (Vector3.Distance(authPos, extractWorld) > MaxPortalObjectiveDistanceMeters)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.Objective] Rejected ExtractionPortalReached from {peerId} (dist > {MaxPortalObjectiveDistanceMeters}m).");
                return;
            }

            rec.Extracted = true;
            rec.Role = DeathrunRole.Spectator;
            NotifyLocalBannerAndToast($"{rec.DisplayName} EXTRACTED VIA VALKYRIE BIFROST!");
            BroadcastCurrentMatchState();
            BroadcastCurrentScoreboard();
        }

        private static void HandleCheckpointReachedServer(
            long senderPeerId,
            string peerId,
            int checkpointIndex,
            Vector3 clientPos)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            if (CurrentMode != DeathrunGameMode.LokisGauntlet ||
                CurrentPhase != DeathrunPhase.Running ||
                _activeCourse == null ||
                _activeCourse.Checkpoints == null)
            {
                return;
            }

            if (!ServerPlayers.TryGetValue(peerId, out PlayerRecord rec) ||
                rec.Role != DeathrunRole.Runner ||
                !rec.IsAlive ||
                checkpointIndex <= rec.CheckpointIndex)
            {
                return;
            }

            CheckpointDef matchedCp = null;
            for (int i = 0; i < _activeCourse.Checkpoints.Count; i++)
            {
                CheckpointDef cp = _activeCourse.Checkpoints[i];
                if (cp != null && cp.CheckpointIndex == checkpointIndex)
                {
                    matchedCp = cp;
                    break;
                }
            }

            if (matchedCp == null)
            {
                return;
            }

            Vector3 cpWorld = DeathrunCourseManager.ToWorld(matchedCp.Offset);
            Vector3 authPos = TryResolveAuthoritativeSenderPositionServer(senderPeerId, out Vector3 resolvedPos)
                ? resolvedPos
                : clientPos;
            if (Vector3.Distance(authPos, cpWorld) > MaxCheckpointObjectiveDistanceMeters)
            {
                return;
            }

            rec.CheckpointIndex = checkpointIndex;
            BroadcastCurrentScoreboard();
        }

        private static void HandleDerbyPowerupClaimServer(
            long senderPeerId,
            string peerId,
            int cellIndex,
            Vector3 clientPos)
        {
            if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                return;
            }

            if (CurrentMode != DeathrunGameMode.KnockbackDerby ||
                CurrentPhase != DeathrunPhase.DerbyActive ||
                _derbyGrid == null)
            {
                return;
            }

            if (!DeathrunRoundPolicy.UnpackDerbyCellIndex(cellIndex, out int tier, out int row, out int col))
            {
                return;
            }

            if (!ServerPlayers.TryGetValue(peerId, out PlayerRecord rec) ||
                rec.Role != DeathrunRole.DerbySkater ||
                !rec.IsAlive)
            {
                return;
            }

            DerbyGridCell cell = _derbyGrid.GetCell(tier, row, col);
            if (cell == null || !cell.Powerup.HasValue)
            {
                return;
            }

            Vector3 cellPos = new Vector3(cell.WorldX, cell.WorldY, cell.WorldZ);
            Vector3 authPos = TryResolveAuthoritativeSenderPositionServer(senderPeerId, out Vector3 resolvedPos)
                ? resolvedPos
                : clientPos;
            if (Vector3.Distance(authPos, cellPos) > MaxDerbyPowerupDistanceMeters)
            {
                return;
            }

            if (!_derbyGrid.TryPickupPowerup(tier, row, col, out DerbyPowerupType confirmed))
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

            DeathrunCourseManager.RemoveDerbyPowerupVisual(tier, row, col);

            var pkg = new ZPackage();
            pkg.Write(rec.PeerId);
            pkg.Write((int)confirmed);
            pkg.Write(tier);
            pkg.Write(row);
            pkg.Write(col);
            pkg.Write(rec.MaxBombs);
            pkg.Write(rec.BlastRange);
            pkg.Write(rec.SkateSpeedStacks);
            pkg.Write(false);

            DeathrunRpcBus.BroadcastDerbyPowerupPickup(pkg);
            BroadcastCurrentMatchState();
            BroadcastCurrentScoreboard();
        }

        private static void BroadcastDerbyPowerupSpawnServer(DerbyGridCell cell)
        {
            if (cell == null || !cell.Powerup.HasValue)
            {
                return;
            }

            var pkg = new ZPackage();
            pkg.Write(string.Empty);
            pkg.Write((int)cell.Powerup.Value);
            pkg.Write(cell.Tier);
            pkg.Write(cell.Row);
            pkg.Write(cell.Col);
            pkg.Write(0);
            pkg.Write(0);
            pkg.Write(0);
            pkg.Write(true);
            pkg.Write(new Vector3(cell.WorldX, cell.WorldY, cell.WorldZ));

            DeathrunRpcBus.BroadcastDerbyPowerupPickup(pkg);
        }

        private static void PruneDisconnectedPeersServer()
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || !IsMatchActive)
            {
                return;
            }

            ConnectedPeerIdsScratch.Clear();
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

                    string norm = DeathrunPeerIdHelper.NormalizePeerId(peer.m_socket.GetHostName());
                    if (!string.IsNullOrEmpty(norm))
                    {
                        ConnectedPeerIdsScratch.Add(norm);
                    }
                }
            }

            string localHostId = !GUIManager.IsHeadless() && Player.m_localPlayer != null
                ? GetLocalPeerKey()
                : string.Empty;

            DisconnectPruneOutcome outcome = DeathrunRoundPolicy.PruneDisconnectedPeers(
                ServerPlayers,
                ConnectedPeerIdsScratch,
                localHostId,
                CurrentPhase,
                _finaleWinnerPeerId,
                _finaleLokiPeerId);

            if (outcome.PrunedPeerIds.Count > 0)
            {
                for (int i = PendingUndeadRespawns.Count - 1; i >= 0; i--)
                {
                    string pendingPeer = PendingUndeadRespawns[i].PeerId;
                    for (int j = 0; j < outcome.PrunedPeerIds.Count; j++)
                    {
                        if (DeathrunPeerIdHelper.AreSamePeer(pendingPeer, outcome.PrunedPeerIds[j]))
                        {
                            PendingUndeadRespawns.RemoveAt(i);
                            break;
                        }
                    }
                }
            }

            if (outcome.FinaleWinnerOverride != DeathrunRole.None)
            {
                DeathrunBalanceData bal = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();
                AwardRoleWins(outcome.FinaleWinnerOverride);
                EnterRoundEndServer(outcome.FinaleWinnerOverride, outcome.FinaleReason, bal);
                NotifyLocalBannerAndToast(outcome.FinaleReason.ToUpperInvariant());
                return;
            }

            if (outcome.AnyPruned)
            {
                BroadcastCurrentMatchState();
                BroadcastCurrentScoreboard();
            }
        }

        private static void HandleRunnerReachedValhallaPortal(Player runner)
        {
            if (runner == null || (ZNet.instance != null && !ZNet.instance.IsServer()))
            {
                return;
            }

            string peerId = DeathrunCombatFirewall.ResolveNormalizedPeerId(runner);
            HandleValhallaPortalReachedServer(0L, peerId, runner.transform.position, runner);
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
            _finaleLokiPeerId = DeathrunRoundPolicy.SelectFinaleLokiPeerId(ServerPlayers.Values);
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
                AwardRoleWins(DeathrunRole.Runner);
                EnterRoundEndServer(DeathrunRole.Runner, $"Course Cleared in {RoundElapsedSec:0.000}s", bal);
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
            long runnerUid = ResolvePeerUidByPeerId(_finaleWinnerPeerId);
            long lokiUid = ResolvePeerUidByPeerId(_finaleLokiPeerId);

            // DR-5: Pass duelist peer UIDs so each duelist owns their Catapult ZDO
            DeathrunCourseManager.SpawnFinaleArenaServer(mode, out Vector3 runnerPos, out Vector3 lokiPos, runnerUid, lokiUid);

            if (mode == DeathrunFinaleMode.AsksvinSkyJoust)
            {
                var joustSpawns = new List<Vector3>(2);
                if (DeathrunRoundPolicy.ShouldSpawnJoustMount(ServerPlayers, _finaleWinnerPeerId))
                {
                    joustSpawns.Add(runnerPos + new Vector3(0f, 0.2f, 1.5f));
                }

                if (DeathrunRoundPolicy.ShouldSpawnJoustMount(ServerPlayers, _finaleLokiPeerId))
                {
                    joustSpawns.Add(lokiPos + new Vector3(0f, 0.2f, -1.5f));
                }

                if (joustSpawns.Count > 0)
                {
                    DeathrunMythicTwistsController.SpawnAsksvinRodeoMountsServer(joustSpawns, 800f);
                }
            }

            EnterPhaseServer(DeathrunPhase.FinaleDuel, bal.FinaleDuelDurationSec);

            // Prepare bot duelist if winner or Loki is a simulated bot
            if (ServerPlayers.TryGetValue(_finaleWinnerPeerId, out PlayerRecord winRec) && winRec.IsBot)
            {
                DeathrunBotController.PrepareBotForFinaleDuelServer(_finaleWinnerPeerId, runnerPos, mode);
            }
            else
            {
                TeleportPeerToServer(_finaleWinnerPeerId, runnerPos, Quaternion.identity, TeleportReasonFinaleDuel);
            }

            if (ServerPlayers.TryGetValue(_finaleLokiPeerId, out PlayerRecord lokiRec) && lokiRec.IsBot)
            {
                DeathrunBotController.PrepareBotForFinaleDuelServer(_finaleLokiPeerId, lokiPos, mode);
            }
            else
            {
                TeleportPeerToServer(_finaleLokiPeerId, lokiPos, Quaternion.Euler(0f, 180f, 0f), TeleportReasonFinaleDuel);
            }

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

            string peerId = DeathrunCombatFirewall.ResolveNormalizedPeerId(survivor);
            HandleExtractionPortalReachedServer(0L, peerId, survivor.transform.position);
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

            string peerId = DeathrunCombatFirewall.ResolveNormalizedPeerId(player);
            int cellIndex = DeathrunRoundPolicy.PackDerbyCellIndex(tier, row, col);
            HandleDerbyPowerupClaimServer(0L, peerId, cellIndex, player.transform.position);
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
                DerbyGridCell spawnedCell = boom.SpawnedPowerupCells[i];
                DeathrunCourseManager.SpawnDerbyPowerupPickupServer(spawnedCell);
                BroadcastDerbyPowerupSpawnServer(spawnedCell);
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

            if (!string.IsNullOrEmpty(killerPeerId) && ServerPlayers.TryGetValue(killerPeerId, out PlayerRecord killerRec))
            {
                DeathrunPlayerTelemetry kt = GetOrCreateTelemetry(killerRec.PeerId, killerRec.DisplayName, killerRec.IsBot);
                if (CurrentMode == DeathrunGameMode.KnockbackDerby)
                {
                    kt.DerbyKnockouts++;
                }
            }

            DeathrunBalanceData bal = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();

            if (CurrentMode == DeathrunGameMode.LokisGauntlet &&
                CurrentPhase == DeathrunPhase.Running &&
                rec.Role == DeathrunRole.Runner &&
                rec.LivesRemaining > 0)
            {
                rec.LivesRemaining--;
                Vector3 respawnPos = ResolveCheckpointWorldPos(rec.CheckpointIndex);
                TeleportPeerToServer(rec.PeerId, respawnPos, Quaternion.identity, TeleportReasonCheckpoint);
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
                if (_activeCourse != null)
                {
                    TeleportPeerToServer(
                        rec.PeerId,
                        DeathrunCourseManager.ToWorld(_activeCourse.SpectatorOffset),
                        Quaternion.identity,
                        TeleportReasonSpectator);
                }
            }

            if (CurrentMode == DeathrunGameMode.HotPotato &&
                CurrentPhase == DeathrunPhase.DerbyActive &&
                _hotPotatoSim != null)
            {
                CollectAliveSkaterPeerIds(AliveSkatersScratch);
                if (_hotPotatoSim.HandleParticipantEliminatedExternally(rec.PeerId, AliveSkatersScratch))
                {
                    BroadcastHotPotatoSyncServer();
                }
            }

            BroadcastCurrentMatchState();
            BroadcastCurrentScoreboard();
        }

        private static void HandleBotEliminatedServer(string botPeerId)
        {
            if (ServerPlayers.TryGetValue(botPeerId, out PlayerRecord rec))
            {
                rec.IsAlive = false;
                if (CurrentMode == DeathrunGameMode.HotPotato &&
                    CurrentPhase == DeathrunPhase.DerbyActive &&
                    _hotPotatoSim != null)
                {
                    CollectAliveSkaterPeerIds(AliveSkatersScratch);
                    if (_hotPotatoSim.HandleParticipantEliminatedExternally(botPeerId, AliveSkatersScratch))
                    {
                        BroadcastHotPotatoSyncServer();
                    }
                }

                BroadcastCurrentScoreboard();
            }
        }

        private static void HandleSiegeWaveAdvancedServer(int wave)
        {
            ActiveWaveNumber = wave;
            DeathrunBalanceData bal = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();

            string waveDesc;
            switch (wave)
            {
                case 1: waveDesc = "WAVE 1: DRAUGR & ARCHERS!"; break;
                case 2: waveDesc = "WAVE 2: DRAUGR ELITES & VENOM OOZERS!"; break;
                case 3: waveDesc = "WAVE 3: FENRING WINDOW FLANKERS!"; break;
                default: waveDesc = "WAVE 4: THE FORSAKEN HERALD DESCENDS!"; break;
            }

            if (wave >= 4 && bal.EnableSiegeWave4ForsakenHerald)
            {
                DeathrunCourseManager.SetArenaEnvironment("Eikthyr");
                Vector3 heraldPos;
                if (_activeCourse != null && DeathrunConstants.IsBuiltInSiegeCourse(_activeCourse.CourseName))
                {
                    heraldPos = DeathrunCourseManager.CourseOrigin + new Vector3(0f, 1.0f, -24f);
                }
                else if (DeathrunCourseManager.SiegeApproachPortals != null && DeathrunCourseManager.SiegeApproachPortals.Count > 0)
                {
                    heraldPos = DeathrunCourseManager.SiegeApproachPortals[0] + new Vector3(0f, 0.5f, 0f);
                }
                else
                {
                    heraldPos = _activeCourse != null && _activeCourse.SiegeSpawnPoints != null && _activeCourse.SiegeSpawnPoints.Count > 0
                        ? DeathrunCourseManager.ToWorld(_activeCourse.SiegeSpawnPoints[0])
                        : DeathrunCourseManager.CourseOrigin + new Vector3(0f, 1.5f, -24f);
                }

                if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(heraldPos, out float groundY))
                {
                    heraldPos.y = Mathf.Max(groundY, DeathrunGroundedMath.SiegeApproachMinDryGroundY) + 0.5f;
                }

                DeathrunMythicTwistsController.TrySpawnWave4ForsakenHeraldServer(heraldPos, bal.SiegeWave4HeraldPrefab);

                if (!GUIManager.IsHeadless() && bal.EnableValkyrieExtractionAndRavenCast)
                {
                    DeathrunMythicTwistsController.TriggerRavenCalloutClient(
                        useMunin: true,
                        "THE FORSAKEN HERALD ARRIVES! HOLD THE MEADHALL!");
                }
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

        private static bool TrySpendRawSiegeNailsServer(string peerId, int nailCost)
        {
            if (nailCost <= 0)
            {
                return true;
            }

            int available = SiegeNails.GetNails(peerId);
            if (available < nailCost)
            {
                return false;
            }

            SiegeNails.InitializePlayer(peerId, available - nailCost);
            return true;
        }

        private static void DestroyRejectedBarricadeZdoServer(ZDOID zdoId)
        {
            if (zdoId.IsNone() || ZDOMan.instance == null)
            {
                return;
            }

            ZDO zdo = ZDOMan.instance.GetZDO(zdoId);
            if (zdo == null || !zdo.IsValid())
            {
                return;
            }

            long myUid = ZDOMan.GetSessionID();
            if (!zdo.IsOwner())
            {
                zdo.SetOwner(myUid);
            }

            ZDOMan.instance.DestroyZDO(zdo);
        }

        private static void StampAcceptedBarricadeZdoServer(ZDOID zdoId, int maxHp)
        {
            if (zdoId.IsNone() || ZDOMan.instance == null)
            {
                return;
            }

            ZDO zdo = ZDOMan.instance.GetZDO(zdoId);
            if (zdo == null || !zdo.IsValid())
            {
                return;
            }

            zdo.Persistent = false;
            zdo.Set(DeathrunZdoKeys.BarricadePiece, true);
            zdo.Set(DeathrunZdoKeys.CoursePiece, true);
            zdo.Set(DeathrunZdoKeys.CourseInstanceId, DeathrunCourseManager.ActiveCourseInstanceId);
            zdo.Set(ZDOVars.s_health, (float)maxHp);
            DeathrunCourseManager.RegisterTrackedCourseZdo(zdo.m_uid);
        }

        // --------------------------------------------------------------------
        // Server Roster, Telemetry, Awards & PartyHub Round Summary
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
            DeathrunCourseManager.SetExtractionPortalOpen(CurrentPhase == DeathrunPhase.Extraction);
        }

        private static void ResetRoundTelemetryServer()
        {
            RoundTelemetry.Clear();
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                GetOrCreateTelemetry(rec.PeerId, rec.DisplayName, rec.IsBot);
            }
        }

        private static DeathrunPlayerTelemetry GetOrCreateTelemetry(string peerId, string displayName, bool isBot)
        {
            string key = DeathrunPeerIdHelper.NormalizePeerId(peerId);
            if (string.IsNullOrEmpty(key))
            {
                key = peerId ?? "unknown";
            }

            if (!RoundTelemetry.TryGetValue(key, out DeathrunPlayerTelemetry t))
            {
                t = new DeathrunPlayerTelemetry
                {
                    PeerId = key,
                    DisplayName = string.IsNullOrWhiteSpace(displayName) ? key : displayName.Trim(),
                    IsBot = isBot
                };
                RoundTelemetry[key] = t;
            }

            return t;
        }

        private static DeathrunMatchAwardsData BuildRoundAwardsServer(string winnerSummary)
        {
            var awards = new DeathrunMatchAwardsData
            {
                WinnerSummary = string.IsNullOrWhiteSpace(winnerSummary) ? "Round Complete" : winnerSummary
            };

            DeathrunPlayerTelemetry fastest = null;
            DeathrunPlayerTelemetry topLoki = null;
            DeathrunPlayerTelemetry topCarpenter = null;
            DeathrunPlayerTelemetry topDerby = null;
            PlayerRecord topRunnerProgress = null;

            foreach (DeathrunPlayerTelemetry t in RoundTelemetry.Values)
            {
                if (t.BestFinishSec > 0f && (fastest == null || t.BestFinishSec < fastest.BestFinishSec))
                {
                    fastest = t;
                }

                if (t.TrapKills > 0 && (topLoki == null || t.TrapKills > topLoki.TrapKills))
                {
                    topLoki = t;
                }

                if (t.BarricadesRepaired > 0 && (topCarpenter == null || t.BarricadesRepaired > topCarpenter.BarricadesRepaired))
                {
                    topCarpenter = t;
                }

                if (t.DerbyKnockouts > 0 && (topDerby == null || t.DerbyKnockouts > topDerby.DerbyKnockouts))
                {
                    topDerby = t;
                }
            }

            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (rec.Role == DeathrunRole.Runner &&
                    (topRunnerProgress == null || rec.CheckpointIndex > topRunnerProgress.CheckpointIndex))
                {
                    topRunnerProgress = rec;
                }
            }

            if (fastest != null)
            {
                awards.Awards.Add(new DeathrunMatchAwardEntry
                {
                    AwardTitle = "Speed Demon",
                    WinnerName = fastest.DisplayName,
                    MetricText = $"{fastest.BestFinishSec:0.00}s"
                });
            }
            else if (topRunnerProgress != null && topRunnerProgress.CheckpointIndex > 0)
            {
                awards.Awards.Add(new DeathrunMatchAwardEntry
                {
                    AwardTitle = "Speed Demon",
                    WinnerName = topRunnerProgress.DisplayName,
                    MetricText = $"CP #{topRunnerProgress.CheckpointIndex}"
                });
            }

            if (topLoki != null)
            {
                awards.Awards.Add(new DeathrunMatchAwardEntry
                {
                    AwardTitle = "Hand of Loki",
                    WinnerName = topLoki.DisplayName,
                    MetricText = $"{topLoki.TrapKills} trap kill(s)"
                });
            }

            if (topCarpenter != null)
            {
                awards.Awards.Add(new DeathrunMatchAwardEntry
                {
                    AwardTitle = "Master Carpenter",
                    WinnerName = topCarpenter.DisplayName,
                    MetricText = $"{topCarpenter.BarricadesRepaired} repair(s)"
                });
            }

            if (topDerby != null)
            {
                awards.Awards.Add(new DeathrunMatchAwardEntry
                {
                    AwardTitle = "Demolition Jarl",
                    WinnerName = topDerby.DisplayName,
                    MetricText = $"{topDerby.DerbyKnockouts} KO(s)"
                });
            }

            return awards;
        }

        private static void PublishPartyHubRoundCompletedServer()
        {
            if (_publishedRoundSummaryForCurrentRound || (ZNet.instance != null && !ZNet.instance.IsServer()))
            {
                return;
            }

            _publishedRoundSummaryForCurrentRound = true;

            var humanEntries = new List<IDictionary<string, object>>(ServerPlayers.Count);
            string mvpPeerId = string.Empty;
            string mvpTitle = string.Empty;
            float bestMvpScore = -1f;

            var rankedHumans = new List<(PlayerRecord Rec, bool Won, float Score)>(ServerPlayers.Count);
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (rec == null || rec.IsBot || IsSyntheticBotId(rec.PeerId))
                {
                    continue;
                }

                bool won = rec.Role == _roundWinningRole ||
                           (_roundWinningRole == DeathrunRole.Survivor && rec.Extracted) ||
                           (IsSkyGridMode(CurrentMode) && rec.Role == DeathrunRole.DerbySkater && rec.IsAlive);

                DeathrunPlayerTelemetry tel = RoundTelemetry.TryGetValue(rec.PeerId, out DeathrunPlayerTelemetry existingTel)
                    ? existingTel
                    : null;

                float score = (won ? 100f : 0f) +
                              (rec.CheckpointIndex * 15f) +
                              (rec.Extracted ? 50f : 0f) +
                              (tel != null ? (tel.TrapKills * 30f + tel.BarricadesRepaired * 12f + tel.DerbyKnockouts * 35f) : 0f);
                if (tel != null && tel.BestFinishSec > 0f)
                {
                    score += Mathf.Max(0f, 180f - tel.BestFinishSec);
                }

                rankedHumans.Add((rec, won, score));
                if (score > bestMvpScore)
                {
                    bestMvpScore = score;
                    mvpPeerId = rec.PeerId;
                    mvpTitle = rec.Role == DeathrunRole.Loki ? "Hand of Loki" : "Loki's Bane";
                }
            }

            rankedHumans.Sort((a, b) => b.Score.CompareTo(a.Score));

            for (int i = 0; i < rankedHumans.Count; i++)
            {
                PlayerRecord rec = rankedHumans[i].Rec;
                bool isMvp = !string.IsNullOrEmpty(mvpPeerId) && DeathrunPeerIdHelper.AreSamePeer(rec.PeerId, mvpPeerId);
                humanEntries.Add(PartyHubBridge.BuildPlayerEntry(
                    rec.PeerId,
                    rec.DisplayName,
                    rankedHumans[i].Won,
                    i + 1,
                    rankedHumans[i].Score,
                    isMvp,
                    isMvp ? mvpTitle : string.Empty));
            }

            int roundIndex = _partyHubLegActive ? _partyHubCurrentRound : 1;
            int targetRounds = _partyHubLegActive ? _partyHubTargetRounds : 1;
            bool isLegComplete = !_partyHubLegActive || _partyHubCurrentRound >= _partyHubTargetRounds;

            IDictionary<string, object> payload = PartyHubBridge.BuildRoundCompletedPayload(
                CurrentMode.ToString(),
                ActiveCourseName,
                roundIndex,
                targetRounds,
                isLegComplete,
                humanEntries);

            PartyHubBridge.PublishRoundCompleted(payload);
        }

        private static bool IsSyntheticBotId(string peerId)
        {
            if (string.IsNullOrWhiteSpace(peerId))
            {
                return true;
            }

            string t = peerId.Trim();
            return t.StartsWith("bot_", StringComparison.OrdinalIgnoreCase) ||
                   t.StartsWith("ai_", StringComparison.OrdinalIgnoreCase);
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
            else if (IsSkyGridMode(mode))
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
                        TeleportPeerToServer(rec.PeerId, spawnPos, Quaternion.identity, TeleportReasonSiegeSpawn);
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

            byte[] derbyBitmask = IsSkyGridMode(CurrentMode) && _derbyGrid != null
                ? _derbyGrid.ExportIntactBitmask()
                : null;

            DeathrunRpcBus.BroadcastMatchState(pkg, derbyBitmask, ServerDemisterLeaders);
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

        private static void TryBroadcastCustomCourseIfNeededServer(string courseName)
        {
            if (string.IsNullOrWhiteSpace(courseName) || IsBuiltInCourse(courseName))
            {
                return;
            }

            if (DeathrunCourseManager.TryGetRawCourseFiles(courseName, out string bpText, out string sidecarJson))
            {
                byte[] bpGzip = DeathrunCourseCaptureService.CompressGzip(bpText);
                byte[] sidecarGzip = DeathrunCourseCaptureService.CompressGzip(sidecarJson);
                DeathrunRpcBus.BroadcastCustomCourse(courseName, bpGzip, sidecarGzip);
            }
        }

        private static bool IsBuiltInCourse(string courseName)
        {
            if (DeathrunGroundedMath.IsOpenWorldAnySiegeCourseName(courseName))
            {
                return true;
            }

            for (int i = 0; i < DeathrunCourseManager.BuiltInCourseNames.Length; i++)
            {
                if (string.Equals(DeathrunCourseManager.BuiltInCourseNames[i], courseName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static void RefreshMistlandsDemisterLeadersServer()
        {
            ServerDemisterLeaders.Clear();
            LeaderSortScratch.Clear();

            List<Player> players = Player.GetAllPlayers();
            if (players == null)
            {
                return;
            }

            for (int i = 0; i < players.Count; i++)
            {
                Player p = players[i];
                if (p == null || p.IsDead())
                {
                    continue;
                }

                string peerId = DeathrunCombatFirewall.ResolveNormalizedPeerId(p);
                if (ServerPlayers.TryGetValue(peerId, out PlayerRecord rec) && rec.Role == DeathrunRole.Runner && rec.IsAlive)
                {
                    float progress = (rec.CheckpointIndex * 1000f) + p.transform.position.z;
                    LeaderSortScratch.Add((rec.PeerId, progress));
                }
            }

            LeaderSortScratch.Sort((a, b) => b.Progress.CompareTo(a.Progress));
            int count = Math.Min(2, LeaderSortScratch.Count);
            for (int i = 0; i < count; i++)
            {
                ServerDemisterLeaders.Add(LeaderSortScratch[i].PeerId);
            }
        }

        private static bool IsLocalPlayerDemisterLeader()
        {
            string localKey = GetLocalPeerKey();
            for (int i = 0; i < ClientDemisterLeaders.Count; i++)
            {
                if (DeathrunPeerIdHelper.AreSamePeer(ClientDemisterLeaders[i], localKey))
                {
                    return true;
                }
            }

            return false;
        }

        private static void EnsureLocalCourseLoadedClient()
        {
            string desiredCourse = ActiveCourseName ?? string.Empty;
            bool needLoad = _activeCourse == null ||
                            !string.Equals(_activeCourse.CourseName, desiredCourse, StringComparison.OrdinalIgnoreCase);

            if (needLoad)
            {
                if (DeathrunCourseManager.ActiveCourse != null &&
                    string.Equals(DeathrunCourseManager.ActiveCourse.CourseName, desiredCourse, StringComparison.OrdinalIgnoreCase))
                {
                    _activeCourse = DeathrunCourseManager.ActiveCourse;
                }
                else if (DeathrunCourseManager.LoadCourse(desiredCourse, out _, out CourseSidecarData sidecar))
                {
                    _activeCourse = sidecar;
                }
            }

            if (_activeCourse == null)
            {
                return;
            }

            Vector3 origin = DeathrunCourseManager.CourseOrigin;
            string courseKey = $"{_activeCourse.CourseName}_{CurrentMode}_{Mathf.RoundToInt(origin.x)}_{Mathf.RoundToInt(origin.y)}_{Mathf.RoundToInt(origin.z)}";
            if (!string.Equals(_clientLoadedCourseKey, courseKey, StringComparison.OrdinalIgnoreCase))
            {
                _clientLoadedCourseKey = courseKey;
                _clientDerbyGridSpawned = false;

                // DR-1: Deterministically spawn GrapplingPoints, portals, checkpoints, and Loki levers on clients
                DeathrunCourseManager.SpawnClientCourseInteractables(_activeCourse, origin, courseKey);

                if ((DeathrunBalanceConfig.Current?.EnableValkyrieExtractionAndRavenCast ?? true) && !GUIManager.IsHeadless())
                {
                    DeathrunMythicTwistsController.SpawnClientMythicVisuals(_activeCourse, origin, CurrentMode);
                }
            }

            // DR-4: Deterministically spawn zero-ZDO 363-tile Derby/Spleef/HotPotato grid on remote clients
            if (IsSkyGridMode(CurrentMode) &&
                !_clientDerbyGridSpawned &&
                (ZNet.instance == null || !ZNet.instance.IsServer()))
            {
                _clientDerbyGridSpawned = true;
                DerbyGridLayoutKind layoutKind = DerbyGridSimulation.ResolveLayoutKind(ActiveCourseName);
                _derbyGrid = new DerbyGridSimulation(
                    DerbyGridSimulation.DefaultTiers,
                    DerbyGridSimulation.DefaultRows,
                    DerbyGridSimulation.DefaultCols,
                    origin.x,
                    origin.y,
                    origin.z,
                    0f,
                    1337,
                    layoutKind);
                DeathrunCourseManager.SpawnDerbyGridLocalDeterministic(_derbyGrid, origin);
            }
        }

        private static void TeleportAllHumanPeersToRoleSpawnsServer(byte reasonCode)
        {
            int slotIndex = 0;
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (rec == null || rec.IsBot)
                {
                    continue;
                }

                Vector3 spawnPos = ResolveSpawnPositionForRole(rec.Role, slotIndex++);
                TeleportPeerToServer(rec.PeerId, spawnPos, Quaternion.identity, reasonCode);
            }
        }

        private static Vector3 ResolveSpawnPositionForRole(DeathrunRole role, int slotIndex = 0)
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

            if (IsSkyGridMode(CurrentMode))
            {
                if (_derbyGrid != null &&
                    _derbyGrid.TryPickIntactTier0SpawnPosition(slotIndex, DeathrunCourseManager.CourseOrigin, out Vector3 intactPos))
                {
                    return intactPos;
                }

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

        /// <summary>
        /// DR-1 Authoritative Teleport: locally detaches grapples &amp; teleports listen-host,
        /// or unicasts DR_TeleportPeer to remote peer UIDs.
        /// </summary>
        private static void TeleportPeerToServer(
            string peerId,
            Vector3 worldPos,
            Quaternion rot = default,
            byte reasonCode = TeleportReasonCourseStart)
        {
            if (string.IsNullOrEmpty(peerId))
            {
                return;
            }

            Quaternion safeRot = (rot.x == 0f && rot.y == 0f && rot.z == 0f && rot.w == 0f)
                ? Quaternion.identity
                : rot;

            if (!GUIManager.IsHeadless() &&
                Player.m_localPlayer != null &&
                DeathrunPeerIdHelper.AreSamePeer(peerId, GetLocalPeerKey()))
            {
                WarpLocalPlayerWithFloorHold(Player.m_localPlayer, worldPos, safeRot);
                return;
            }

            long peerUid = ResolvePeerUidByPeerId(peerId);
            if (peerUid != 0L)
            {
                DeathrunRpcBus.SendForceDismount(peerUid);
                DeathrunRpcBus.SendTeleportPeer(peerUid, worldPos, safeRot, reasonCode);
            }
        }

        private static void WarpLocalPlayerWithFloorHold(Player localPlayer, Vector3 worldPos, Quaternion rot)
        {
            if (GUIManager.IsHeadless() || localPlayer == null)
            {
                return;
            }

            Quaternion safeRot = (rot.x == 0f && rot.y == 0f && rot.z == 0f && rot.w == 0f)
                ? Quaternion.identity
                : rot;

            DeathrunMovementAndGadgets.ForceLocalDismount(localPlayer);
            DeathrunMovementAndGadgets.ForceDetachAllGrapples(localPlayer);

            CharacterSnapshotService.WarpPlayerImmediate(localPlayer, worldPos, safeRot);
            if (IsMatchActive)
            {
                CharacterSnapshotService.ClearWeatherDebuffs(localPlayer);
            }
            PokeLocalZone3x3(worldPos);

            _warpFloorHoldPos = worldPos;
            _warpFloorHoldRot = safeRot;
            _warpFloorHoldElapsedSec = 0f;
            _warpFloorHoldActive = true;

            localPlayer.m_maxAirAltitude = worldPos.y;
            localPlayer.transform.SetPositionAndRotation(worldPos, safeRot);
            if (localPlayer.m_body != null)
            {
                localPlayer.m_body.position = worldPos;
                localPlayer.m_body.rotation = safeRot;
                if (!localPlayer.m_body.isKinematic)
                {
                    localPlayer.m_body.linearVelocity = Vector3.zero;
                    localPlayer.m_body.angularVelocity = Vector3.zero;
                }
            }

            Physics.SyncTransforms();
            localPlayer.m_nview?.GetZDO()?.SetPosition(worldPos);
            ZNet.instance?.SetReferencePosition(worldPos);
        }

        private static void TickWarpFloorHoldClient(Player localPlayer, float dt)
        {
            if (!_warpFloorHoldActive)
            {
                return;
            }

            if (localPlayer == null || localPlayer.IsDead())
            {
                ReleaseWarpFloorHold(localPlayer);
                return;
            }

            _warpFloorHoldElapsedSec += Mathf.Max(0f, dt);

            PokeLocalZone3x3(_warpFloorHoldPos);
            localPlayer.InvalidateCachedLiquidDepth();
            localPlayer.m_maxAirAltitude = _warpFloorHoldPos.y;
            localPlayer.transform.SetPositionAndRotation(_warpFloorHoldPos, _warpFloorHoldRot);
            if (localPlayer.m_body != null)
            {
                localPlayer.m_body.position = _warpFloorHoldPos;
                localPlayer.m_body.rotation = _warpFloorHoldRot;
                if (!localPlayer.m_body.isKinematic)
                {
                    localPlayer.m_body.linearVelocity = Vector3.zero;
                }
            }

            Physics.SyncTransforms();
            localPlayer.m_nview?.GetZDO()?.SetPosition(_warpFloorHoldPos);
            ZNet.instance?.SetReferencePosition(_warpFloorHoldPos);

            bool areaReady = ZNetScene.instance == null || ZNetScene.instance.IsAreaReady(_warpFloorHoldPos);
            bool hasFloor = HasSolidFloorBeneath(localPlayer, _warpFloorHoldPos, out float floorY);
            bool timedOut = _warpFloorHoldElapsedSec >= WarpFloorHoldMaxSec;

            if ((areaReady && hasFloor && _warpFloorHoldElapsedSec >= WarpFloorHoldMinSec) || timedOut)
            {
                if (hasFloor && floorY + 0.15f > _warpFloorHoldPos.y && (floorY - _warpFloorHoldPos.y) <= 2.5f)
                {
                    _warpFloorHoldPos.y = floorY + 0.15f;
                    localPlayer.transform.SetPositionAndRotation(_warpFloorHoldPos, _warpFloorHoldRot);
                    if (localPlayer.m_body != null)
                    {
                        localPlayer.m_body.position = _warpFloorHoldPos;
                        localPlayer.m_body.rotation = _warpFloorHoldRot;
                    }

                    Physics.SyncTransforms();
                    localPlayer.m_nview?.GetZDO()?.SetPosition(_warpFloorHoldPos);
                    ZNet.instance?.SetReferencePosition(_warpFloorHoldPos);
                }

                ReleaseWarpFloorHold(localPlayer);
            }
        }

        private static void ReleaseWarpFloorHold(Player localPlayer)
        {
            _warpFloorHoldActive = false;
            _warpFloorHoldElapsedSec = 0f;

            if (localPlayer != null)
            {
                if (localPlayer.m_body != null && !localPlayer.m_body.isKinematic)
                {
                    localPlayer.m_body.linearVelocity = Vector3.zero;
                }

                localPlayer.m_maxAirAltitude = localPlayer.transform.position.y;
            }
        }

        private static void PokeLocalZone3x3(Vector3 worldPos)
        {
            if (ZoneSystem.instance == null)
            {
                return;
            }

            Vector2s centerZone = ZoneSystem.GetZone(worldPos);
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    ZoneSystem.instance.PokeLocalZone(
                        new Vector2s((short)(centerZone.x + dx), (short)(centerZone.y + dz)));
                }
            }
        }

        private static bool HasSolidFloorBeneath(Player localPlayer, Vector3 pos, out float highestFloorY)
        {
            highestFloorY = pos.y;
            Vector3 rayOrigin = pos + (Vector3.up * 1.5f);
            RaycastHit[] hits = Physics.RaycastAll(rayOrigin, Vector3.down, 7.5f, ~0, QueryTriggerInteraction.Ignore);
            if (hits == null || hits.Length == 0)
            {
                return false;
            }

            bool found = false;
            float bestY = float.MinValue;
            Transform playerRoot = localPlayer != null ? localPlayer.transform : null;

            for (int i = 0; i < hits.Length; i++)
            {
                Collider col = hits[i].collider;
                if (col == null || !col.enabled || col.isTrigger)
                {
                    continue;
                }

                // Ignore Water layer (4) and the player's own hierarchy colliders
                if (col.gameObject.layer == 4)
                {
                    continue;
                }

                if (playerRoot != null && col.transform.IsChildOf(playerRoot))
                {
                    continue;
                }

                if (hits[i].point.y > bestY)
                {
                    bestY = hits[i].point.y;
                    found = true;
                }
            }

            if (found)
            {
                highestFloorY = bestY;
            }

            return found;
        }

        private static long ResolvePeerUidByPeerId(string peerId)
        {
            if (string.IsNullOrEmpty(peerId) || ZNet.instance == null)
            {
                return 0L;
            }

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

                    string norm = DeathrunPeerIdHelper.NormalizePeerId(peer.m_socket.GetHostName());
                    if (DeathrunPeerIdHelper.AreSamePeer(norm, peerId))
                    {
                        return peer.m_uid;
                    }
                }
            }

            if (DeathrunPeerIdHelper.AreSamePeer(peerId, GetLocalPeerKey()))
            {
                return ZNet.GetUID();
            }

            return 0L;
        }

        private static bool TryResolveAuthoritativeSenderPositionServer(long senderPeerId, out Vector3 worldPos)
        {
            worldPos = Vector3.zero;

            if (DeathrunRpcBus.IsLocalSender(senderPeerId) && !GUIManager.IsHeadless() && Player.m_localPlayer != null)
            {
                worldPos = Player.m_localPlayer.transform.position;
                return true;
            }

            if (ZNet.instance == null)
            {
                return false;
            }

            ZNetPeer peer = ZNet.instance.GetPeer(senderPeerId);
            if (peer == null)
            {
                return false;
            }

            if (ZDOMan.instance != null && !peer.m_characterID.IsNone())
            {
                ZDO charZdo = ZDOMan.instance.GetZDO(peer.m_characterID);
                if (charZdo != null && charZdo.IsValid())
                {
                    worldPos = charZdo.GetPosition();
                    return true;
                }
            }

            worldPos = peer.GetRefPos();
            return true;
        }

        private static List<Vector3> BuildDerbyMountSpawnPositions(Vector3 origin, int count)
        {
            int clamped = Mathf.Clamp(count, 2, 12);
            var list = new List<Vector3>(clamped);
            float radius = 9.0f;
            float tier0Y = origin.y + ((DerbyGridSimulation.DefaultTiers - 1) * DerbyGridSimulation.DefaultTierSpacingY) + 0.6f;

            for (int i = 0; i < clamped; i++)
            {
                if (_derbyGrid != null && _derbyGrid.TryPickIntactTier0SpawnPosition(i, origin, out Vector3 safePos))
                {
                    list.Add(safePos);
                    continue;
                }

                float angle = (i / (float)clamped) * Mathf.PI * 2f;
                list.Add(new Vector3(
                    origin.x + Mathf.Cos(angle) * radius,
                    tier0Y,
                    origin.z + Mathf.Sin(angle) * radius));
            }

            return list;
        }

        private static void MapWorldPosToDerbyCell(Vector3 worldPos, out int tier, out int row, out int col)
        {
            if (_derbyGrid != null &&
                _derbyGrid.IsGlacierArchipelago &&
                _derbyGrid.TryGetCellAtWorldPos(worldPos.x, worldPos.y, worldPos.z, out DerbyGridCell floeHit, intactOnly: false) &&
                floeHit != null)
            {
                tier = floeHit.Tier;
                row = floeHit.Row;
                col = floeHit.Col;
                return;
            }

            Vector3 origin = DeathrunCourseManager.CourseOrigin;
            float spacing = DeathrunCourseManager.GetActiveDerbyTileSpacing();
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
                return 0;
            }

            if (mode == DeathrunGameMode.LokisGauntlet)
            {
                return practiceSoloLoki ? Math.Max(1, requested) : 0;
            }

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

        private static int CountAliveHumanByRole(DeathrunRole role)
        {
            int count = 0;
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (!rec.IsBot && rec.Role == role && rec.IsAlive)
                {
                    count++;
                }
            }

            return count;
        }

        private static int CountUnextractedAliveHumanSurvivors()
        {
            int count = 0;
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (!rec.IsBot && rec.Role == DeathrunRole.Survivor && rec.IsAlive && !rec.Extracted)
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

        private static string FindFirstAlivePeerIdByRole(DeathrunRole role, bool includeBots)
        {
            foreach (PlayerRecord rec in ServerPlayers.Values)
            {
                if (rec.Role == role && rec.IsAlive && (includeBots || !rec.IsBot))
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
                    DeathrunPlayerTelemetry t = GetOrCreateTelemetry(rec.PeerId, rec.DisplayName, rec.IsBot);
                    t.RoundWins++;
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
                    DeathrunPlayerTelemetry t = GetOrCreateTelemetry(rec.PeerId, rec.DisplayName, rec.IsBot);
                    t.RoundWins++;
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
            if (t.Contains("spleef") || t.Contains("runicspleef") || t == "rs")
            {
                return DeathrunGameMode.RunicSpleef;
            }

            if (t.Contains("potato") || t.Contains("hotpotato") || t.Contains("surtling") || t == "hp")
            {
                return DeathrunGameMode.HotPotato;
            }

            if (t.StartsWith("g") || t.Contains("loki") || t.Contains("deathrun"))
            {
                return DeathrunGameMode.LokisGauntlet;
            }

            if (t.StartsWith("s") || t.Contains("draugr") || t.Contains("zombie") || t.Contains("siege"))
            {
                return DeathrunGameMode.DraugrSiege;
            }

            if (t.StartsWith("d") || t.Contains("derby") || t.Contains("melon"))
            {
                return DeathrunGameMode.KnockbackDerby;
            }

            return fallback;
        }

        private static string ResolveCourseForMode(DeathrunGameMode mode, string requested)
        {
            if (!string.IsNullOrWhiteSpace(requested))
            {
                string trimmed = requested.Trim();
                bool compatible = DeathrunCourseManager.IsCourseCompatibleWithMode(trimmed, mode) ||
                                  (IsSkyGridMode(mode) && DeathrunCourseManager.IsCourseCompatibleWithMode(trimmed, DeathrunGameMode.KnockbackDerby));
                if (compatible)
                {
                    return trimmed;
                }

                Jotunn.Logger.LogWarning(
                    $"[ValheimDeathrun.StateMachine] Course '{trimmed}' is not compatible with mode '{mode}'. Falling back to mode default.");
            }

            switch (mode)
            {
                case DeathrunGameMode.DraugrSiege:
                    return "MeadhallHoldout";
                case DeathrunGameMode.KnockbackDerby:
                case DeathrunGameMode.RunicSpleef:
                case DeathrunGameMode.HotPotato:
                    return "GlacierDerbyGrid";
                default:
                    string configuredDefault = DeathrunConfig.DefaultCourseName != null
                        ? DeathrunConfig.DefaultCourseName.Value
                        : string.Empty;
                    if (!string.IsNullOrWhiteSpace(configuredDefault) &&
                        DeathrunCourseManager.IsCourseCompatibleWithMode(configuredDefault.Trim(), mode))
                    {
                        return configuredDefault.Trim();
                    }

                    return "BifrostRun";
            }
        }

        private static string PickNextCourse(DeathrunGameMode mode, string current)
        {
            if (mode == DeathrunGameMode.DraugrSiege)
            {
                if (DeathrunGroundedMath.IsOpenWorldSiegeCourseName(current))
                {
                    return DeathrunGroundedMath.OpenWorldSiegeCourseName;
                }

                if (DeathrunGroundedMath.IsRealVillageSiegeCourseName(current))
                {
                    return DeathrunGroundedMath.OpenWorldRealVillageCourseName;
                }

                string[] siegeRotation = { "MeadhallHoldout", "AshlandsCharredBastion", "MistlandsDvergrKeep", "DeepNorthFrosthold" };
                for (int i = 0; i < siegeRotation.Length; i++)
                {
                    if (string.Equals(siegeRotation[i], current, StringComparison.OrdinalIgnoreCase))
                    {
                        return siegeRotation[(i + 1) % siegeRotation.Length];
                    }
                }

                return siegeRotation[0];
            }
            if (IsSkyGridMode(mode))
            {
                string[] gridCandidates = { "GlacierDerbyGrid", "AshlandsMagmaDonut", "BifrostIslandPads", "DeepNorthShatterRink" };
                var available = new List<string>(gridCandidates.Length);
                for (int i = 0; i < gridCandidates.Length; i++)
                {
                    if (DeathrunCourseManager.IsCourseCompatibleWithMode(gridCandidates[i], DeathrunGameMode.KnockbackDerby))
                    {
                        available.Add(gridCandidates[i]);
                    }
                }

                if (available.Count == 0)
                {
                    return "GlacierDerbyGrid";
                }

                for (int i = 0; i < available.Count; i++)
                {
                    if (string.Equals(available[i], current, StringComparison.OrdinalIgnoreCase))
                    {
                        return available[(i + 1) % available.Count];
                    }
                }

                return available[0];
            }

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

        private static string ReadOptionString(IDictionary<string, object> options, string key, string fallback)
        {
            if (options != null && options.TryGetValue(key, out object raw) && raw != null)
            {
                string str = raw.ToString();
                if (!string.IsNullOrWhiteSpace(str))
                {
                    return str.Trim();
                }
            }

            return fallback;
        }

        private static int ReadOptionInt(IDictionary<string, object> options, string key, int fallback)
        {
            if (options != null && options.TryGetValue(key, out object raw) && raw != null)
            {
                if (raw is int i) return i;
                if (int.TryParse(raw.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                {
                    return parsed;
                }
            }

            return fallback;
        }

        private static bool IsTextInputFocused()
        {
            return DeathrunHostMenuModal.IsVanillaUiBlockingInput();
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
