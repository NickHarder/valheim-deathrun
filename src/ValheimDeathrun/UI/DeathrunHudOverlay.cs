using System;
using System.Collections.Generic;
using System.Globalization;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Camera;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using ValheimDeathrun.Match;

namespace ValheimDeathrun.UI
{
    /// <summary>
    /// Near-zero-GC IMGUI HUD overlay for ValheimDeathrun v1.2.0:
    /// - Procedural 4x-SSAA DeathrunIconAtlas crests &amp; trap/class/powerup badges (zero-GC GUI.DrawTextureWithTexCoords)
    /// - Cached static GUILayoutOption[] arrays &amp; dirty-checked HUD strings (DR-6)
    /// - Resolution-adaptive 1440p/4K/Steam Deck GUI.matrix scaling via DeathrunConfig.UiScale
    /// - Speedrun timer, PB delta &amp; PB Ghost checkpoint split badge (#44FF88 / #FF6655)
    /// - Killcam subtle edge vignette &amp; center-bottom attribution banner with trap icon ([Space] Skip)
    /// - Dual-mode Spectator Camera bar (Freecam [RMB] / Orbit [LMB or ;])
    /// - Draugr Siege Nail Budget, Wave 1-4, Hearth Dome, Undead class &amp; Extraction countdown HUD
    /// - Knockback Derby MelonBomb, Blast Range, Basalt Clutch, Asksvin Rodeo &amp; Sudden Death HUD
    /// - Dedicated Runic Spleef (0.55s crumble / [L] Frost-Pick / [;] Basalt) &amp; Hot Potato (Cursed Surtling Core fuse) HUDs
    /// - [F9] Scoreboard overlay &amp; RoundEnd Superlative Match Awards card
    /// Guarded behind !GUIManager.IsHeadless().
    /// </summary>
    public static class DeathrunHudOverlay
    {
        private const float TopRightHudY = 228f;
        private const string DerbyAsksvinHintText = "[E] Ride Saddled Asksvin (2.8x Slam)";
        private const string SiegeDomeHintText = "Hearth Dome: [E] Refuel (-25 Nails) | [Shift+E] Shockwave";
        // Cached static GUILayoutOption[] to eliminate per-frame array allocations in OnGUI (DR-6)
        private static readonly GUILayoutOption[] OptWidth190 = { GUILayout.Width(190f) };
        private static readonly GUILayoutOption[] OptWidth180 = { GUILayout.Width(180f) };
        private static readonly GUILayoutOption[] OptWidth170 = { GUILayout.Width(170f) };
        private static readonly GUILayoutOption[] OptWidth120 = { GUILayout.Width(120f) };
        private static readonly GUILayoutOption[] OptWidth95 = { GUILayout.Width(95f) };
        private static readonly GUILayoutOption[] OptWidth55 = { GUILayout.Width(55f) };

        private static bool _initialized;
        private static string _transientBannerText = string.Empty;
        private static float _transientBannerUntil;
        private static float _clutchSaveUntil;
        private static float _clutchSaveDuration = 1.4f;
        private static string _reticleHintText = string.Empty;
        private static string _reticleTrapIconKey = string.Empty;
        private static bool _reticleHighlighted;

        // Spleef & HotPotato HUD state pushed by match controllers (safe defaults when idle)
        private static float _spleefChiselCooldownSec;
        private static int _spleefIntactTiles = DerbyGridSimulation.DefaultTiers * DerbyGridSimulation.DefaultRows * DerbyGridSimulation.DefaultCols;
        private static int _spleefTotalTiles = DerbyGridSimulation.DefaultTiers * DerbyGridSimulation.DefaultRows * DerbyGridSimulation.DefaultCols;
        private static bool _hotPotatoLocalIsHolder;
        private static string _hotPotatoHolderName = string.Empty;
        private static float _hotPotatoFuseRemainingSec;
        private static float _hotPotatoFuseMaxSec = 14f;
        private static bool _hotPotatoSmokeJukeReady = true;
        private static int _hotPotatoCycleIndex;

        // Dirty-checked cached HUD strings (DR-6)
        private static DeathrunGameMode _cachedTopMode = (DeathrunGameMode)(-1);
        private static DeathrunPhase _cachedTopPhase = (DeathrunPhase)(-1);
        private static DeathrunFinaleMode _cachedTopFinale = (DeathrunFinaleMode)(-1);
        private static string _cachedTopCourse = string.Empty;
        private static int _cachedTopWave = -1;
        private static int _cachedTopRemSec = -1;
        private static bool _cachedTopFreeRun;
        private static string _cachedTopTitleText = string.Empty;

        private static DeathrunRole _cachedRoleBarRole = (DeathrunRole)(-1);
        private static DeathrunPhase _cachedRoleBarPhase = (DeathrunPhase)(-1);
        private static int _cachedRoleBarAlive = -1;
        private static int _cachedRoleBarCheckpoint = -1;
        private static string _cachedRoleBarText = string.Empty;

        private static int _cachedGauntletTimerKey = -1;
        private static string _cachedGauntletTimerText = "00:00.000";
        private static int _cachedPbDeltaKey = int.MinValue;
        private static int _cachedPbValueKey = int.MinValue;
        private static DeathrunPhase _cachedPbPhase = (DeathrunPhase)(-1);
        private static string _cachedPbText = "Course PB: --:--.---";
        private static bool _cachedPbAhead;
        private static bool _cachedPbHasLiveDelta;

        private static DeathrunRole _cachedGauntletFooterRole = (DeathrunRole)(-1);
        private static int _cachedGauntletLives = -1;
        private static int _cachedGauntletBasalt = -1;
        private static int _cachedGauntletConfigLives = -1;
        private static int _cachedGauntletCp = -1;
        private static string _cachedGauntletFooterText = string.Empty;

        private static DeathrunPhase _cachedSiegePhase = (DeathrunPhase)(-1);
        private static int _cachedSiegeWave = -1;
        private static int _cachedSiegeRemSec = -1;
        private static string _cachedSiegeHeaderText = string.Empty;
        private static DeathrunRole _cachedSiegeRole = (DeathrunRole)(-1);
        private static UndeadClass _cachedSiegeUndeadClass = (UndeadClass)(-1);
        private static int _cachedSiegeNails = -1;
        private static int _cachedSiegeRepairCost = -1;
        private static int _cachedSiegeRepairHp = -1;
        private static string _cachedSiegeLine1Text = string.Empty;
        private static string _cachedSiegeLine2Text = string.Empty;

        private static DeathrunPhase _cachedDerbyPhase = (DeathrunPhase)(-1);
        private static bool _cachedDerbySuddenDeath;
        private static int _cachedDerbyRemSec = -1;
        private static string _cachedDerbyHeaderText = string.Empty;
        private static int _cachedDerbyAvailBombs = -1;
        private static int _cachedDerbyMaxBombs = -1;
        private static int _cachedDerbyBlastRange = -1;
        private static int _cachedDerbyBasalt = -1;
        private static string _cachedDerbyLine1Text = string.Empty;
        private static string _cachedDerbyLine2Text = string.Empty;

        private static int _cachedSpleefRemSec = -1;
        private static bool _cachedSpleefSuddenDeath;
        private static string _cachedSpleefHeaderText = string.Empty;
        private static int _cachedSpleefChiselDeci = -1;
        private static int _cachedSpleefBasalt = -1;
        private static int _cachedSpleefIntact = -1;
        private static int _cachedSpleefTotal = -1;
        private static string _cachedSpleefLine1Text = string.Empty;
        private static string _cachedSpleefLine2Text = string.Empty;

        private static bool _cachedPotatoHolder;
        private static string _cachedPotatoHolderName = string.Empty;
        private static int _cachedPotatoFuseDeci = -1;
        private static bool _cachedPotatoJukeReady;
        private static int _cachedPotatoCycle = -1;
        private static string _cachedPotatoBannerText = string.Empty;
        private static string _cachedPotatoCardLine1 = string.Empty;
        private static string _cachedPotatoCardLine2 = string.Empty;

        private static bool _cachedSpecCamActive;
        private static bool _cachedSpecFreecam;
        private static string _cachedSpecTarget = string.Empty;
        private static string _cachedSpecKey = string.Empty;
        private static string _cachedSpecBannerText = string.Empty;

        private static KeyCode _cachedMenuKey = KeyCode.None;
        private static KeyCode _cachedScoreKey = KeyCode.None;
        private static KeyCode _cachedActionKey = KeyCode.None;
        private static KeyCode _cachedSecondaryKey = KeyCode.None;
        private static string _cachedHotkeyStripText = string.Empty;

        private static DeathrunGameMode _cachedScoreMode = (DeathrunGameMode)(-1);
        private static string _cachedScoreCourse = string.Empty;
        private static string _cachedScoreHeaderText = string.Empty;

        private static DeathrunGameMode _cachedObjectiveMode = (DeathrunGameMode)(-1);
        private static DeathrunRole _cachedObjectiveRole = (DeathrunRole)(-1);
        private static string _cachedObjectiveCueText = string.Empty;

        private static GUIStyle _panelStyle;
        private static GUIStyle _topTitleStyle;
        private static GUIStyle _roleStyle;
        private static GUIStyle _timerStyle;
        private static GUIStyle _pbAheadStyle;
        private static GUIStyle _pbBehindStyle;
        private static GUIStyle _pbNeutralStyle;
        private static GUIStyle _splitBadgeAheadStyle;
        private static GUIStyle _splitBadgeBehindStyle;
        private static GUIStyle _reticleStyle;
        private static GUIStyle _reticleHotStyle;
        private static GUIStyle _bannerStyle;
        private static GUIStyle _spectatorStyle;
        private static GUIStyle _hotkeyStripStyle;
        private static GUIStyle _scoreHeaderStyle;
        private static GUIStyle _scoreRowStyle;
        private static GUIStyle _killcamCauseStyle;
        private static GUIStyle _killcamKillerStyle;
        private static GUIStyle _killcamHintStyle;
        private static GUIStyle _awardsHeaderStyle;
        private static GUIStyle _awardsSummaryStyle;
        private static GUIStyle _awardsTitleStyle;
        private static GUIStyle _awardsWinnerStyle;
        private static GUIStyle _awardsMetricStyle;
        private static GUIStyle _twistHintStyle;
        private static GUIStyle _hotPotatoHolderStyle;
        private static GUIStyle _hotPotatoSafeStyle;
        private static GUIStyle _clutchSaveStyle;
        private static GUIStyle _objectiveStripStyle;

        private static Texture2D _panelTex;
        private static Texture2D _bannerTex;
        private static Texture2D _vignetteTex;
        private static Texture2D _killcamBoxTex;
        private static Texture2D _splitAheadTex;
        private static Texture2D _splitBehindTex;
        private static Texture2D _awardsBoxTex;
        private static Texture2D _hotPotatoDangerTex;
        private static Texture2D _hotPotatoSafeTex;
        private static Texture2D _fuseFillTex;
        private static Texture2D _clutchGoldTex;
        private static Texture2D _objectiveStripTex;

        public static bool IsScoreboardVisible { get; set; }

        public static void Initialize()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            _initialized = true;
            IsScoreboardVisible = false;
            _transientBannerText = string.Empty;
            _transientBannerUntil = 0f;
            _clutchSaveUntil = 0f;
            _reticleHintText = string.Empty;
            _reticleTrapIconKey = string.Empty;
            _reticleHighlighted = false;
            ResetModeTransientStates();
            ResetDirtyCaches();
        }

        public static void Dispose()
        {
            _initialized = false;
            IsScoreboardVisible = false;
            _transientBannerText = string.Empty;
            _clutchSaveUntil = 0f;
            _reticleHintText = string.Empty;
            _reticleTrapIconKey = string.Empty;
            _panelStyle = null;
            DeathrunIconAtlas.Dispose();
            ResetModeTransientStates();
            ResetDirtyCaches();
        }

        public static void SetTransientBanner(string text, float durationSec = 3.5f)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            _transientBannerText = text ?? string.Empty;
            _transientBannerUntil = Time.unscaledTime + Mathf.Max(0.5f, durationSec);
        }

        public static void SetClutchSaveFlash(float durationSec = 1.4f)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            _clutchSaveDuration = Mathf.Max(0.4f, durationSec);
            _clutchSaveUntil = Time.unscaledTime + _clutchSaveDuration;
        }

        public static void SetReticleHint(string hint, bool isHighlighted)
        {
            SetReticleTrapHint(hint, isHighlighted, null);
        }

        public static void SetReticleTrapHint(string hint, bool isHighlighted, TrapArchetype? trapArchetype)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            _reticleHintText = hint ?? string.Empty;
            _reticleHighlighted = isHighlighted;
            _reticleTrapIconKey = trapArchetype.HasValue
                ? DeathrunIconAtlas.GetTrapKey(trapArchetype.Value)
                : DeathrunIconAtlas.TryResolveTrapKeyFromBanner(_reticleHintText);
        }

        public static void SetSpleefHudState(float chiselCooldownRemainingSec, int intactTileCount, int totalTileCount = 363)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            _spleefChiselCooldownSec = Mathf.Max(0f, chiselCooldownRemainingSec);
            _spleefTotalTiles = Mathf.Max(1, totalTileCount);
            _spleefIntactTiles = Mathf.Clamp(intactTileCount, 0, _spleefTotalTiles);
        }

        public static void SetHotPotatoHudState(
            bool localIsHolder,
            string holderDisplayName,
            float fuseRemainingSec,
            float fuseMaxSec,
            bool smokeJukeReady,
            int cycleIndex)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            _hotPotatoLocalIsHolder = localIsHolder;
            _hotPotatoHolderName = holderDisplayName ?? string.Empty;
            _hotPotatoFuseRemainingSec = Mathf.Max(0f, fuseRemainingSec);
            _hotPotatoFuseMaxSec = Mathf.Max(0.5f, fuseMaxSec);
            _hotPotatoSmokeJukeReady = smokeJukeReady;
            _hotPotatoCycleIndex = Mathf.Max(0, cycleIndex);
        }

        private static void ResetModeTransientStates()
        {
            _spleefChiselCooldownSec = 0f;
            _spleefTotalTiles = DerbyGridSimulation.DefaultTiers * DerbyGridSimulation.DefaultRows * DerbyGridSimulation.DefaultCols;
            _spleefIntactTiles = _spleefTotalTiles;
            _hotPotatoLocalIsHolder = false;
            _hotPotatoHolderName = string.Empty;
            _hotPotatoFuseRemainingSec = 0f;
            _hotPotatoFuseMaxSec = 14f;
            _hotPotatoSmokeJukeReady = true;
            _hotPotatoCycleIndex = 0;
        }

        internal static Matrix4x4 BeginGuiScale(out float vw, out float vh)
        {
            float uiScale = DeathrunConfig.UiScale != null
                ? Mathf.Clamp(DeathrunConfig.UiScale.Value, 0.75f, 2.0f)
                : 1.0f;
            float scale = Mathf.Clamp((Screen.height / 1080f) * uiScale, 0.80f, 2.25f);
            vw = Screen.width / scale;
            vh = Screen.height / scale;

            Matrix4x4 prev = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            return prev;
        }

        internal static void EndGuiScale(Matrix4x4 prev)
        {
            GUI.matrix = prev;
        }

        public static void OnGuiDraw()
        {
            if (GUIManager.IsHeadless() || !_initialized)
            {
                return;
            }

            bool inMatch = DeathrunStateMachine.IsMatchActive;
            bool killcamActive = DeathrunKillcamController.IsKillcamActive;
            bool specCamActive = DeathrunSpectatorCameraPatches.IsSpectatorCamActive;
            bool hasSplitBadge = DeathrunGhostController.ActiveSplitBadgeRemainingSec > 0f &&
                                 !string.IsNullOrEmpty(DeathrunGhostController.ActiveSplitBadgeText);
            DeathrunMatchAwardsData awards = DeathrunStateMachine.LatestMatchAwards;
            bool showAwards = awards != null &&
                              inMatch &&
                              (DeathrunStateMachine.CurrentPhase == DeathrunPhase.RoundEnd ||
                               IsScoreboardVisible);
            bool showScoreboard = IsScoreboardVisible ||
                                  (inMatch && DeathrunStateMachine.CurrentPhase == DeathrunPhase.RoundEnd);
            bool showTransient = !string.IsNullOrEmpty(_transientBannerText) &&
                                 Time.unscaledTime < _transientBannerUntil;
            bool showClutchFlash = Time.unscaledTime < _clutchSaveUntil;

            if (!inMatch && !showScoreboard && !showTransient && !showClutchFlash && !killcamActive && !specCamActive && !hasSplitBadge && !showAwards)
            {
                return;
            }

            EnsureStyles();

            Matrix4x4 prevMatrix = BeginGuiScale(out float vw, out float vh);
            try
            {
                if (killcamActive)
                {
                    DrawKillcamVignette(vw, vh);
                }

                if (inMatch)
                {
                    int aliveCount = CountAliveAndLocalCheckpoint(out int localCheckpoint);
                    DrawTopStatusBar(aliveCount, localCheckpoint, vw);
                    if (!showScoreboard)
                    {
                        DrawRoleObjectiveStrip(vw);
                    }
                    DrawModeSpecificHud(localCheckpoint, vw);
                    DrawReticleHint(vw, vh);
                    DrawHotkeyStrip(vh);
                }

                if (hasSplitBadge)
                {
                    DrawPbSplitBadge(vw, inMatch);
                }

                if (killcamActive)
                {
                    DrawKillcamBanner(vw, vh);
                }
                else if (specCamActive || (inMatch && DeathrunStateMachine.LocalRole == DeathrunRole.Spectator))
                {
                    DrawSpectatorBanner(specCamActive, vw, vh);
                }

                if (showClutchFlash)
                {
                    DrawClutchSaveFlash(vw, vh);
                }

                if (showTransient)
                {
                    DrawTransientBanner(vw);
                }

                if (showScoreboard)
                {
                    float scoreboardBottomY = DrawScoreboardOverlay(showAwards, vw, vh);
                    if (showAwards)
                    {
                        DrawMatchAwardsCard(awards, scoreboardBottomY + 10f, vw, vh);
                    }
                }
                else if (showAwards)
                {
                    DrawMatchAwardsCard(awards, -1f, vw, vh);
                }
            }
            finally
            {
                EndGuiScale(prevMatrix);
            }
        }

        private static void DrawTopStatusBar(int aliveCount, int localCheckpoint, float vw)
        {
            float barWidth = 616f;
            float barHeight = 56f;
            Rect rect = new Rect((vw - barWidth) * 0.5f, 14f, barWidth, barHeight);
            GUI.Box(rect, GUIContent.none, _panelStyle);

            DeathrunGameMode mode = DeathrunStateMachine.CurrentMode;
            DeathrunIconAtlas.DrawIcon(
                new Rect(rect.x + 10f, rect.y + 10f, 36f, 36f),
                DeathrunIconAtlas.GetModeKey(mode));

            DeathrunPhase phase = DeathrunStateMachine.CurrentPhase;
            DeathrunFinaleMode finale = DeathrunStateMachine.ActiveFinaleMode;
            string course = DeathrunStateMachine.ActiveCourseName ?? string.Empty;
            int wave = Mathf.Clamp(DeathrunStateMachine.ActiveWaveNumber, 1, 4);
            int remSec = Mathf.CeilToInt(Mathf.Max(0f, DeathrunStateMachine.PhaseRemainingSec));
            bool freeRun = DeathrunStateMachine.IsFreeRunActive;

            if (mode != _cachedTopMode ||
                phase != _cachedTopPhase ||
                finale != _cachedTopFinale ||
                wave != _cachedTopWave ||
                remSec != _cachedTopRemSec ||
                freeRun != _cachedTopFreeRun ||
                !string.Equals(course, _cachedTopCourse, StringComparison.Ordinal))
            {
                _cachedTopMode = mode;
                _cachedTopPhase = phase;
                _cachedTopFinale = finale;
                _cachedTopWave = wave;
                _cachedTopRemSec = remSec;
                _cachedTopFreeRun = freeRun;
                _cachedTopCourse = course;

                string modeLabel = FormatModeName(mode);
                string phaseLabel = FormatPhaseLabel(phase, wave, finale);
                string countdown = FormatMinutesSecondsInt(remSec);
                string freeRunBadge = freeRun ? "  [FREE-RUN]" : string.Empty;
                _cachedTopTitleText = $"{modeLabel}  •  {course}  •  {phaseLabel} ({countdown}){freeRunBadge}";
            }

            DeathrunRole role = DeathrunStateMachine.LocalRole;
            if (role != _cachedRoleBarRole ||
                phase != _cachedRoleBarPhase ||
                aliveCount != _cachedRoleBarAlive ||
                localCheckpoint != _cachedRoleBarCheckpoint)
            {
                _cachedRoleBarRole = role;
                _cachedRoleBarPhase = phase;
                _cachedRoleBarAlive = aliveCount;
                _cachedRoleBarCheckpoint = localCheckpoint;

                if (mode == DeathrunGameMode.LokisGauntlet && role == DeathrunRole.Runner)
                {
                    _cachedRoleBarText = $"Role: {role}   |   Alive: {aliveCount}   |   CP: {localCheckpoint}   |   Phase: {phase}";
                }
                else
                {
                    _cachedRoleBarText = $"Role: {role}   |   Alive: {aliveCount}   |   Mode Phase: {phase}";
                }
            }

            GUILayout.BeginArea(new Rect(rect.x + 54f, rect.y + 6f, rect.width - 66f, rect.height - 12f));
            GUILayout.Label(_cachedTopTitleText, _topTitleStyle);
            GUILayout.Label(_cachedRoleBarText, _roleStyle);
            GUILayout.EndArea();
        }

        private static void DrawRoleObjectiveStrip(float vw)
        {
            DeathrunGameMode mode = DeathrunStateMachine.CurrentMode;
            DeathrunRole role = DeathrunStateMachine.LocalRole;
            if (mode != _cachedObjectiveMode ||
                role != _cachedObjectiveRole ||
                string.IsNullOrEmpty(_cachedObjectiveCueText))
            {
                _cachedObjectiveMode = mode;
                _cachedObjectiveRole = role;
                _cachedObjectiveCueText = DeathrunHudObjectiveHelper.FormatRoleObjectiveCue(mode, role);
            }

            if (string.IsNullOrEmpty(_cachedObjectiveCueText))
            {
                return;
            }

            float stripW = Mathf.Min(760f, vw - 40f);
            float stripH = 24f;
            Rect rect = new Rect((vw - stripW) * 0.5f, 74f, stripW, stripH);
            GUI.Box(rect, _cachedObjectiveCueText, _objectiveStripStyle);
        }

        private static void DrawModeSpecificHud(int localCheckpoint, float vw)
        {
            switch (DeathrunStateMachine.CurrentMode)
            {
                case DeathrunGameMode.LokisGauntlet:
                    DrawGauntletHud(localCheckpoint, vw);
                    break;
                case DeathrunGameMode.DraugrSiege:
                    DrawSiegeHud(vw);
                    break;
                case DeathrunGameMode.KnockbackDerby:
                    DrawDerbyHud(vw);
                    break;
                case DeathrunGameMode.RunicSpleef:
                    DrawRunicSpleefHud(vw);
                    break;
                case DeathrunGameMode.HotPotato:
                    DrawHotPotatoHud(vw);
                    break;
            }
        }

        private static void DrawGauntletHud(int localCheckpoint, float vw)
        {
            float boxW = 248f;
            float boxH = 88f;
            Rect rect = new Rect(vw - boxW - 18f, TopRightHudY, boxW, boxH);
            GUI.Box(rect, GUIContent.none, _panelStyle);

            float elapsed = Mathf.Max(0f, DeathrunStateMachine.RoundElapsedSec);
            // Dirty-check speedrun clock at 10 Hz (0.1s) while running or integer seconds otherwise to keep GC near zero
            int timerKey = DeathrunStateMachine.CurrentPhase == DeathrunPhase.Running
                ? Mathf.FloorToInt(elapsed * 10f)
                : Mathf.FloorToInt(elapsed) * 10;
            if (timerKey != _cachedGauntletTimerKey)
            {
                _cachedGauntletTimerKey = timerKey;
                _cachedGauntletTimerText = FormatSplitTime(timerKey * 0.1f);
            }

            float pb = DeathrunStateMachine.LocalCoursePersonalBestSec;
            DeathrunPhase phase = DeathrunStateMachine.CurrentPhase;
            int pbKey = Mathf.RoundToInt(pb * 100f);
            int deltaKey = pb > 0f && phase == DeathrunPhase.Running
                ? Mathf.RoundToInt((elapsed - pb) * 10f)
                : int.MinValue;

            if (pbKey != _cachedPbValueKey || deltaKey != _cachedPbDeltaKey || phase != _cachedPbPhase)
            {
                _cachedPbValueKey = pbKey;
                _cachedPbDeltaKey = deltaKey;
                _cachedPbPhase = phase;

                if (pb > 0f && phase == DeathrunPhase.Running)
                {
                    float delta = deltaKey * 0.1f;
                    _cachedPbHasLiveDelta = true;
                    _cachedPbAhead = delta <= 0f;
                    _cachedPbText = delta <= 0f
                        ? string.Format(CultureInfo.InvariantCulture, "PB Delta: -{0:0.0}s (PB {1})", Mathf.Abs(delta), FormatSplitTime(pb))
                        : string.Format(CultureInfo.InvariantCulture, "PB Delta: +{0:0.0}s (PB {1})", delta, FormatSplitTime(pb));
                }
                else if (pb > 0f)
                {
                    _cachedPbHasLiveDelta = false;
                    _cachedPbText = "Course PB: " + FormatSplitTime(pb);
                }
                else
                {
                    _cachedPbHasLiveDelta = false;
                    _cachedPbText = "Course PB: --:--.---";
                }
            }

            DeathrunRole role = DeathrunStateMachine.LocalRole;
            int lives = DeathrunStateMachine.LocalLivesRemaining;
            int basalt = DeathrunStateMachine.LocalBasaltCharges;
            int cfgLives = DeathrunBalanceConfig.Current.CheckpointLives;

            if (role != _cachedGauntletFooterRole ||
                lives != _cachedGauntletLives ||
                basalt != _cachedGauntletBasalt ||
                cfgLives != _cachedGauntletConfigLives ||
                localCheckpoint != _cachedGauntletCp)
            {
                _cachedGauntletFooterRole = role;
                _cachedGauntletLives = lives;
                _cachedGauntletBasalt = basalt;
                _cachedGauntletConfigLives = cfgLives;
                _cachedGauntletCp = localCheckpoint;

                if (role == DeathrunRole.Runner)
                {
                    _cachedGauntletFooterText = cfgLives > 0
                        ? $"CP {localCheckpoint}  |  Lives: {lives}  |  Basalt: {basalt}"
                        : $"CP {localCheckpoint}  |  1-Life  |  Basalt: {basalt}";
                }
                else if (role == DeathrunRole.Loki)
                {
                    _cachedGauntletFooterText = "Loki Catwalk — [E] or [L] Fire Traps";
                }
                else
                {
                    _cachedGauntletFooterText = string.Empty;
                }
            }

            GUILayout.BeginArea(new Rect(rect.x + 10f, rect.y + 8f, rect.width - 20f, rect.height - 16f));
            GUILayout.Label(_cachedGauntletTimerText, _timerStyle);
            GUILayout.Label(
                _cachedPbText,
                _cachedPbHasLiveDelta ? (_cachedPbAhead ? _pbAheadStyle : _pbBehindStyle) : _pbNeutralStyle);
            if (!string.IsNullOrEmpty(_cachedGauntletFooterText))
            {
                GUILayout.Label(_cachedGauntletFooterText, _roleStyle);
            }
            GUILayout.EndArea();
        }

        private static void DrawSiegeHud(float vw)
        {
            bool showDomeHint = DeathrunBalanceConfig.Current.EnableSiegeShieldGeneratorDome;
            float boxW = showDomeHint ? 392f : 316f;
            float boxH = showDomeHint ? 118f : 98f;
            Rect rect = new Rect(vw - boxW - 18f, TopRightHudY, boxW, boxH);
            GUI.Box(rect, GUIContent.none, _panelStyle);

            DeathrunPhase phase = DeathrunStateMachine.CurrentPhase;
            int wave = Mathf.Clamp(DeathrunStateMachine.ActiveWaveNumber, 1, 4);
            int remSec = Mathf.CeilToInt(Mathf.Max(0f, DeathrunStateMachine.PhaseRemainingSec));

            if (phase != _cachedSiegePhase || wave != _cachedSiegeWave || remSec != _cachedSiegeRemSec)
            {
                _cachedSiegePhase = phase;
                _cachedSiegeWave = wave;
                _cachedSiegeRemSec = remSec;

                if (phase == DeathrunPhase.Fortify)
                {
                    _cachedSiegeHeaderText = $"FORTIFY MEADHALL — {remSec}s";
                }
                else if (phase == DeathrunPhase.Siege)
                {
                    _cachedSiegeHeaderText = $"MIDNIGHT STORM — WAVE {wave} / 4";
                }
                else if (phase == DeathrunPhase.Extraction)
                {
                    _cachedSiegeHeaderText = $"VALKYRIE EXTRACTION — {remSec}s!";
                }
                else
                {
                    _cachedSiegeHeaderText = $"DRAUGR SIEGE — {phase}";
                }
            }

            DeathrunRole role = DeathrunStateMachine.LocalRole;
            UndeadClass undeadClass = DeathrunStateMachine.LocalUndeadClass;
            int nails = DeathrunStateMachine.LocalNailsRemaining;
            int repairCost = DeathrunBalanceConfig.Current.SiegeRepairCostNails;
            int repairHp = Mathf.RoundToInt(DeathrunBalanceConfig.Current.SiegeRepairHpAmount);

            if (role != _cachedSiegeRole ||
                undeadClass != _cachedSiegeUndeadClass ||
                nails != _cachedSiegeNails ||
                repairCost != _cachedSiegeRepairCost ||
                repairHp != _cachedSiegeRepairHp)
            {
                _cachedSiegeRole = role;
                _cachedSiegeUndeadClass = undeadClass;
                _cachedSiegeNails = nails;
                _cachedSiegeRepairCost = repairCost;
                _cachedSiegeRepairHp = repairHp;

                if (role == DeathrunRole.Undead)
                {
                    _cachedSiegeLine1Text = $"Undead Class: {undeadClass}";
                    _cachedSiegeLine2Text = "Press [;] to cycle Undead class before respawn";
                }
                else
                {
                    _cachedSiegeLine1Text = $"Nail Budget: {nails} Nails";
                    _cachedSiegeLine2Text = $"[L] Repair Barricade (+{repairHp} HP / {repairCost} nails)";
                }
            }

            string primaryIconKey = phase == DeathrunPhase.Extraction
                ? DeathrunIconAtlas.KeyUtilValkyrieWings
                : (role == DeathrunRole.Undead
                    ? DeathrunIconAtlas.GetUndeadClassKey(undeadClass)
                    : DeathrunIconAtlas.KeySiegeNails);
            DeathrunIconAtlas.DrawIcon(new Rect(rect.x + 10f, rect.y + 12f, 34f, 34f), primaryIconKey);

            if (showDomeHint)
            {
                DeathrunIconAtlas.DrawIcon(
                    new Rect(rect.x + 14f, rect.y + boxH - 28f, 22f, 22f),
                    DeathrunIconAtlas.KeySiegeDomeWard);
            }

            GUIStyle headerStyle = phase == DeathrunPhase.Siege
                ? _pbBehindStyle
                : (phase == DeathrunPhase.Extraction ? _pbAheadStyle : _topTitleStyle);

            GUILayout.BeginArea(new Rect(rect.x + 48f, rect.y + 8f, rect.width - 58f, rect.height - 16f));
            GUILayout.Label(_cachedSiegeHeaderText, headerStyle);
            GUILayout.Label(_cachedSiegeLine1Text, role == DeathrunRole.Undead ? _pbBehindStyle : _pbAheadStyle);
            GUILayout.Label(_cachedSiegeLine2Text, _roleStyle);
            if (showDomeHint)
            {
                GUILayout.Label(SiegeDomeHintText, _twistHintStyle);
            }
            GUILayout.EndArea();
        }

        private static void DrawDerbyHud(float vw)
        {
            bool showAsksvinHint = DeathrunBalanceConfig.Current.EnableAsksvinLavaRodeoMutator;
            float boxW = showAsksvinHint ? 326f : 316f;
            float boxH = showAsksvinHint ? 136f : 118f;
            Rect rect = new Rect(vw - boxW - 18f, TopRightHudY, boxW, boxH);
            GUI.Box(rect, GUIContent.none, _panelStyle);

            DeathrunPhase phase = DeathrunStateMachine.CurrentPhase;
            int remSec = Mathf.CeilToInt(Mathf.Max(0f, DeathrunStateMachine.PhaseRemainingSec));
            bool suddenDeath = phase == DeathrunPhase.DerbyActive &&
                               DeathrunStateMachine.PhaseRemainingSec <= DeathrunBalanceConfig.Current.DerbySuddenDeathSec;

            if (phase != _cachedDerbyPhase || suddenDeath != _cachedDerbySuddenDeath || remSec != _cachedDerbyRemSec)
            {
                _cachedDerbyPhase = phase;
                _cachedDerbySuddenDeath = suddenDeath;
                _cachedDerbyRemSec = remSec;

                _cachedDerbyHeaderText = suddenDeath
                    ? $"SUDDEN DEATH! CRUMBLING ({remSec}s)"
                    : $"KNOCKBACK DERBY — {FormatMinutesSecondsInt(remSec)}";
            }

            int maxBombs = Math.Max(1, DeathrunStateMachine.LocalMaxBombs);
            int availBombs = Math.Max(0, maxBombs - DeathrunStateMachine.LocalActiveBombs);
            int blastRange = DeathrunStateMachine.LocalBlastRange;
            int basalt = DeathrunStateMachine.LocalBasaltCharges;

            if (availBombs != _cachedDerbyAvailBombs ||
                maxBombs != _cachedDerbyMaxBombs ||
                blastRange != _cachedDerbyBlastRange ||
                basalt != _cachedDerbyBasalt)
            {
                _cachedDerbyAvailBombs = availBombs;
                _cachedDerbyMaxBombs = maxBombs;
                _cachedDerbyBlastRange = blastRange;
                _cachedDerbyBasalt = basalt;

                _cachedDerbyLine1Text = $"[L] MelonBombs: {availBombs}/{maxBombs}   |   Range: {blastRange}";
                _cachedDerbyLine2Text = $"[;] Clutch Basalt Pad: {basalt}   |   Ice Skates: ON";
            }

            // 4 Derby powerup icon badges along top-left strip of card
            float badgeY = rect.y + 8f;
            float badgeX = rect.x + 10f;
            DeathrunIconAtlas.DrawIcon(new Rect(badgeX, badgeY, 22f, 22f), DeathrunIconAtlas.KeyPowerupExtraBomb);
            DeathrunIconAtlas.DrawIcon(new Rect(badgeX + 26f, badgeY, 22f, 22f), DeathrunIconAtlas.KeyPowerupBlastRange);
            DeathrunIconAtlas.DrawIcon(new Rect(badgeX + 52f, badgeY, 22f, 22f), DeathrunIconAtlas.KeyPowerupSkateSpeed);
            DeathrunIconAtlas.DrawIcon(new Rect(badgeX + 78f, badgeY, 22f, 22f), DeathrunIconAtlas.KeyPowerupBasalt);

            GUILayout.BeginArea(new Rect(rect.x + 10f, rect.y + 34f, rect.width - 20f, rect.height - 40f));
            GUILayout.Label(_cachedDerbyHeaderText, suddenDeath ? _pbBehindStyle : _topTitleStyle);
            GUILayout.Label(_cachedDerbyLine1Text, _pbAheadStyle);
            GUILayout.Label(_cachedDerbyLine2Text, _roleStyle);
            if (showAsksvinHint)
            {
                GUILayout.Label(DerbyAsksvinHintText, _twistHintStyle);
            }
            GUILayout.EndArea();
        }

        private static void DrawRunicSpleefHud(float vw)
        {
            float boxW = 336f;
            float boxH = 104f;
            Rect rect = new Rect(vw - boxW - 18f, TopRightHudY, boxW, boxH);
            GUI.Box(rect, GUIContent.none, _panelStyle);

            DeathrunPhase phase = DeathrunStateMachine.CurrentPhase;
            int remSec = Mathf.CeilToInt(Mathf.Max(0f, DeathrunStateMachine.PhaseRemainingSec));
            bool suddenDeath = phase == DeathrunPhase.DerbyActive &&
                               DeathrunStateMachine.PhaseRemainingSec <= DeathrunBalanceConfig.Current.DerbySuddenDeathSec;

            if (remSec != _cachedSpleefRemSec || suddenDeath != _cachedSpleefSuddenDeath)
            {
                _cachedSpleefRemSec = remSec;
                _cachedSpleefSuddenDeath = suddenDeath;
                _cachedSpleefHeaderText = suddenDeath
                    ? $"RUNIC SPLEEF — SUDDEN DEATH ({remSec}s)"
                    : $"RUNIC SPLEEF — {FormatMinutesSecondsInt(remSec)}";
            }

            float liveChiselCd = Mathf.Max(_spleefChiselCooldownSec, DeathrunStateMachine.LocalSpleefChiselCooldown);
            int chiselDeci = Mathf.CeilToInt(Mathf.Max(0f, liveChiselCd) * 10f);
            int basalt = DeathrunStateMachine.LocalBasaltCharges;
            if (chiselDeci != _cachedSpleefChiselDeci ||
                basalt != _cachedSpleefBasalt ||
                _spleefIntactTiles != _cachedSpleefIntact ||
                _spleefTotalTiles != _cachedSpleefTotal)
            {
                _cachedSpleefChiselDeci = chiselDeci;
                _cachedSpleefBasalt = basalt;
                _cachedSpleefIntact = _spleefIntactTiles;
                _cachedSpleefTotal = _spleefTotalTiles;

                string chiselStatus = chiselDeci <= 0
                    ? "Ready"
                    : string.Format(CultureInfo.InvariantCulture, "{0:0.0}s", chiselDeci * 0.1f);
                _cachedSpleefLine1Text = $"[L] Frost-Pick Chisel ({chiselStatus})  |  [;] Basalt: {basalt}/1";
                _cachedSpleefLine2Text = $"Tiles Intact: {_spleefIntactTiles}/{_spleefTotalTiles}  |  0.55s Crumble";
            }

            DeathrunIconAtlas.DrawIcon(new Rect(rect.x + 10f, rect.y + 12f, 34f, 34f), DeathrunIconAtlas.KeyModeRunicSpleef);
            DeathrunIconAtlas.DrawIcon(new Rect(rect.x + 14f, rect.y + 54f, 24f, 24f), DeathrunIconAtlas.KeyPowerupBasalt);

            GUILayout.BeginArea(new Rect(rect.x + 48f, rect.y + 10f, rect.width - 58f, rect.height - 16f));
            GUILayout.Label(_cachedSpleefHeaderText, suddenDeath ? _pbBehindStyle : _topTitleStyle);
            GUILayout.Label(_cachedSpleefLine1Text, chiselDeci <= 0 ? _pbAheadStyle : _roleStyle);
            GUILayout.Label(_cachedSpleefLine2Text, _twistHintStyle);
            GUILayout.EndArea();
        }

        private static void DrawHotPotatoHud(float vw)
        {
            bool localIsHolder = _hotPotatoLocalIsHolder || DeathrunStateMachine.IsLocalHotPotatoHolder;
            float fuseRem = DeathrunStateMachine.HotPotatoFuseRemaining > 0f
                ? DeathrunStateMachine.HotPotatoFuseRemaining
                : (_hotPotatoFuseRemainingSec > 0f
                    ? _hotPotatoFuseRemainingSec
                    : Mathf.Max(0f, DeathrunStateMachine.PhaseRemainingSec));
            float fuseMax = DeathrunStateMachine.HotPotatoFuseMax > 0.5f
                ? DeathrunStateMachine.HotPotatoFuseMax
                : Mathf.Max(0.5f, _hotPotatoFuseMaxSec);
            bool smokeJukeReady = DeathrunStateMachine.LocalJukeCooldown <= 0.05f && _hotPotatoSmokeJukeReady;
            int fuseDeci = Mathf.CeilToInt(fuseRem * 10f);
            string holderName = ResolveHotPotatoHolderName();

            if (localIsHolder != _cachedPotatoHolder ||
                !string.Equals(holderName, _cachedPotatoHolderName, StringComparison.Ordinal) ||
                fuseDeci != _cachedPotatoFuseDeci ||
                smokeJukeReady != _cachedPotatoJukeReady ||
                _hotPotatoCycleIndex != _cachedPotatoCycle)
            {
                _cachedPotatoHolder = localIsHolder;
                _cachedPotatoHolderName = holderName;
                _cachedPotatoFuseDeci = fuseDeci;
                _cachedPotatoJukeReady = smokeJukeReady;
                _cachedPotatoCycle = _hotPotatoCycleIndex;

                string fuseStr = string.Format(CultureInfo.InvariantCulture, "{0:0.0}s", fuseDeci * 0.1f);
                if (localIsHolder)
                {
                    _cachedPotatoBannerText = $"YOU HAVE THE CURSED CORE! PASS [L] — {fuseStr}";
                    _cachedPotatoCardLine1 = "[L] Pass Cursed Core (4.2m)  |  +18% Sprint";
                    _cachedPotatoCardLine2 = $"Cycle #{_hotPotatoCycleIndex + 1}  |  Fuse: {fuseStr}";
                }
                else
                {
                    string jukeLabel = smokeJukeReady ? "[;] SMOKE JUKE READY" : "[;] SMOKE JUKE SPENT";
                    _cachedPotatoBannerText = $"CLEAN RUNNER — {jukeLabel}  |  CORE HOLDER: {holderName} ({fuseStr})";
                    _cachedPotatoCardLine1 = smokeJukeReady
                        ? "[;] Smoke Juke Dash: READY (1/1)"
                        : "[;] Smoke Juke Dash: SPENT (0/1)";
                    _cachedPotatoCardLine2 = $"Holder: {holderName}  |  Fuse: {fuseStr}";
                }
            }

            // Center-top pulsing fiery fuse bar below top status bar & objective cue strip (zero overlap at 1080p/1440p)
            float bannerW = 616f;
            float bannerH = 44f;
            Rect bannerRect = new Rect((vw - bannerW) * 0.5f, 102f, bannerW, bannerH);

            float pulse = localIsHolder
                ? (0.78f + (0.22f * Mathf.Sin(Time.unscaledTime * (fuseRem <= 3.5f ? 14f : 6f))))
                : 1.0f;
            Color prevColor = GUI.color;
            GUI.color = new Color(1f, pulse, pulse, 1f);
            Texture2D bannerBg = localIsHolder ? _hotPotatoDangerTex : _hotPotatoSafeTex;
            if (bannerBg != null)
            {
                GUI.DrawTexture(bannerRect, bannerBg);
            }
            else
            {
                GUI.Box(bannerRect, GUIContent.none, _panelStyle);
            }
            GUI.color = prevColor;

            // Progress fuse strip along bottom edge of banner
            float fuseRatio = Mathf.Clamp01(fuseRem / fuseMax);
            if (_fuseFillTex != null && fuseRatio > 0.005f)
            {
                Color prevFill = GUI.color;
                GUI.color = localIsHolder
                    ? new Color(1f, Mathf.Lerp(0.18f, 0.78f, fuseRatio), 0.12f, 0.95f)
                    : new Color(0.95f, 0.62f, 0.18f, 0.85f);
                GUI.DrawTexture(new Rect(bannerRect.x + 2f, bannerRect.yMax - 6f, (bannerRect.width - 4f) * fuseRatio, 4f), _fuseFillTex);
                GUI.color = prevFill;
            }

            DeathrunIconAtlas.DrawIcon(
                new Rect(bannerRect.x + 8f, bannerRect.y + 6f, 28f, 28f),
                DeathrunIconAtlas.KeyModeHotPotato);
            GUI.Label(
                new Rect(bannerRect.x + 42f, bannerRect.y + 4f, bannerRect.width - 50f, 30f),
                _cachedPotatoBannerText,
                localIsHolder ? _hotPotatoHolderStyle : _hotPotatoSafeStyle);

            // Top-right compact mode card
            float boxW = 326f;
            float boxH = 92f;
            Rect cardRect = new Rect(vw - boxW - 18f, TopRightHudY, boxW, boxH);
            GUI.Box(cardRect, GUIContent.none, _panelStyle);
            DeathrunIconAtlas.DrawIcon(new Rect(cardRect.x + 10f, cardRect.y + 12f, 34f, 34f), DeathrunIconAtlas.KeyModeHotPotato);

            GUILayout.BeginArea(new Rect(cardRect.x + 48f, cardRect.y + 8f, cardRect.width - 58f, cardRect.height - 14f));
            GUILayout.Label("CURSED SURTLING CORE", localIsHolder ? _pbBehindStyle : _topTitleStyle);
            GUILayout.Label(_cachedPotatoCardLine1, localIsHolder ? _pbBehindStyle : _pbAheadStyle);
            GUILayout.Label(_cachedPotatoCardLine2, _roleStyle);
            GUILayout.EndArea();
        }

        private static string ResolveHotPotatoHolderName()
        {
            if (!string.IsNullOrWhiteSpace(_hotPotatoHolderName))
            {
                return _hotPotatoHolderName;
            }

            IReadOnlyList<string> holders = DeathrunStateMachine.HotPotatoHolderPeerIds;
            if (holders != null && holders.Count > 0)
            {
                string firstPeerId = holders[0];
                List<PlayerRecord> board = DeathrunStateMachine.CachedScoreboard;
                for (int i = 0; i < board.Count; i++)
                {
                    PlayerRecord rec = board[i];
                    if (rec != null && DeathrunPeerIdHelper.AreSamePeer(rec.PeerId, firstPeerId))
                    {
                        return string.IsNullOrWhiteSpace(rec.DisplayName) ? firstPeerId : rec.DisplayName;
                    }
                }

                return firstPeerId;
            }

            return "Core Carrier";
        }

        private static void DrawClutchSaveFlash(float vw, float vh)
        {
            float remaining = Mathf.Max(0f, _clutchSaveUntil - Time.unscaledTime);
            float t = 1f - Mathf.Clamp01(remaining / Mathf.Max(0.1f, _clutchSaveDuration));
            float alpha = t < 0.75f ? 1f : Mathf.Clamp01((1f - t) / 0.25f);
            float scaleBoost = t < 0.20f ? Mathf.Lerp(1.22f, 1.0f, t / 0.20f) : 1.0f;

            float w = 280f * scaleBoost;
            float h = 44f * scaleBoost;
            Rect rect = new Rect((vw - w) * 0.5f, (vh * 0.28f) - (h * 0.5f), w, h);

            Color prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);
            if (_clutchGoldTex != null)
            {
                GUI.DrawTexture(rect, _clutchGoldTex);
            }
            DeathrunIconAtlas.DrawIcon(new Rect(rect.x + 10f, rect.y + 8f, 28f, 28f), DeathrunIconAtlas.KeyPowerupBasalt);
            GUI.Label(new Rect(rect.x + 40f, rect.y, rect.width - 48f, rect.height), "CLUTCH SAVE!", _clutchSaveStyle);
            GUI.color = prev;
        }

        private static void DrawPbSplitBadge(float vw, bool inMatch)
        {
            float boxW = 248f;
            float boxH = 34f;
            float y = inMatch ? TopRightHudY + 94f : TopRightHudY;
            Rect rect = new Rect(vw - boxW - 18f, y, boxW, boxH);
            GUIStyle style = DeathrunGhostController.ActiveSplitIsAhead
                ? _splitBadgeAheadStyle
                : _splitBadgeBehindStyle;
            GUI.Box(rect, DeathrunGhostController.ActiveSplitBadgeText, style);
        }

        private static void DrawKillcamVignette(float vw, float vh)
        {
            float alpha = Mathf.Clamp01(DeathrunKillcamController.VignetteAlpha);
            if (alpha <= 0.005f || _vignetteTex == null)
            {
                return;
            }

            Color prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, alpha);

            float hBand = Mathf.Clamp(vh * 0.14f, 48f, 140f);
            float vBand = Mathf.Clamp(vw * 0.08f, 40f, 120f);

            GUI.DrawTexture(new Rect(0f, 0f, vw, hBand), _vignetteTex);
            GUI.DrawTexture(new Rect(0f, vh - hBand, vw, hBand), _vignetteTex);
            GUI.DrawTexture(new Rect(0f, hBand, vBand, Mathf.Max(0f, vh - (hBand * 2f))), _vignetteTex);
            GUI.DrawTexture(new Rect(vw - vBand, hBand, vBand, Mathf.Max(0f, vh - (hBand * 2f))), _vignetteTex);

            GUI.color = prev;
        }

        private static void DrawKillcamBanner(float vw, float vh)
        {
            float w = Mathf.Min(560f, vw - 40f);
            float h = 84f;
            Rect rect = new Rect((vw - w) * 0.5f, vh - h - 42f, w, h);
            GUI.Box(rect, GUIContent.none, _killcamBoxTex != null ? _panelStyle : GUI.skin.box);
            if (_killcamBoxTex != null)
            {
                GUI.DrawTexture(rect, _killcamBoxTex);
            }

            string cause = string.IsNullOrEmpty(DeathrunKillcamController.ActiveCauseBanner)
                ? "ELIMINATED"
                : DeathrunKillcamController.ActiveCauseBanner;
            string killer = DeathrunKillcamController.ActiveKillerBanner ?? string.Empty;

            string killIconKey = DeathrunIconAtlas.TryResolveTrapKeyFromBanner(cause);
            bool hasIcon = !string.IsNullOrEmpty(killIconKey);
            if (hasIcon)
            {
                DeathrunIconAtlas.DrawIcon(new Rect(rect.x + 14f, rect.y + 18f, 48f, 48f), killIconKey);
            }

            float contentOffset = hasIcon ? 68f : 14f;
            GUILayout.BeginArea(new Rect(rect.x + contentOffset, rect.y + 8f, rect.width - contentOffset - 14f, rect.height - 14f));
            GUILayout.Label(cause, _killcamCauseStyle);
            if (!string.IsNullOrEmpty(killer))
            {
                GUILayout.Label(killer, _killcamKillerStyle);
            }
            GUILayout.Label("[Space] Skip", _killcamHintStyle);
            GUILayout.EndArea();
        }

        private static void DrawReticleHint(float vw, float vh)
        {
            if (string.IsNullOrEmpty(_reticleHintText))
            {
                return;
            }

            float w = 368f;
            float h = 28f;
            Rect rect = new Rect((vw - w) * 0.5f, (vh * 0.5f) + 26f, w, h);
            if (!string.IsNullOrEmpty(_reticleTrapIconKey))
            {
                DeathrunIconAtlas.DrawIcon(new Rect(rect.x, rect.y + 2f, 24f, 24f), _reticleTrapIconKey);
                GUI.Label(
                    new Rect(rect.x + 28f, rect.y, rect.width - 28f, rect.height),
                    _reticleHintText,
                    _reticleHighlighted ? _reticleHotStyle : _reticleStyle);
            }
            else
            {
                GUI.Label(rect, _reticleHintText, _reticleHighlighted ? _reticleHotStyle : _reticleStyle);
            }
        }

        private static void DrawSpectatorBanner(bool specCamActive, float vw, float vh)
        {
            string target = specCamActive
                ? (string.IsNullOrEmpty(DeathrunSpectatorCameraPatches.CurrentTargetLabel)
                    ? "Arena Overview"
                    : DeathrunSpectatorCameraPatches.CurrentTargetLabel)
                : (string.IsNullOrEmpty(DeathrunStateMachine.SpectatingTargetName)
                    ? "Arena Overview"
                    : DeathrunStateMachine.SpectatingTargetName);

            bool freecam = specCamActive && DeathrunSpectatorCameraPatches.IsFreecamMode;
            string secKey = DeathrunConfig.SecondaryKey != null ? DeathrunConfig.SecondaryKey.Value.ToString() : "Semicolon";

            if (specCamActive != _cachedSpecCamActive ||
                freecam != _cachedSpecFreecam ||
                !string.Equals(target, _cachedSpecTarget, StringComparison.Ordinal) ||
                !string.Equals(secKey, _cachedSpecKey, StringComparison.Ordinal))
            {
                _cachedSpecCamActive = specCamActive;
                _cachedSpecFreecam = freecam;
                _cachedSpecTarget = target;
                _cachedSpecKey = secKey;

                if (specCamActive)
                {
                    _cachedSpecBannerText = freecam
                        ? $"Freecam [RMB] / Orbit: {target} [LMB or ;]  •  WASD/Shift/Space/Ctrl"
                        : $"Freecam [RMB] / Orbit: {target} [LMB or ;]";
                }
                else
                {
                    _cachedSpecBannerText = $"SPECTATING: {target}  —  Press [{secKey}] to cycle target";
                }
            }

            float w = 580f;
            float h = 38f;
            Rect rect = new Rect((vw - w) * 0.5f, vh - 82f, w, h);
            GUI.Box(rect, GUIContent.none, _panelStyle);
            GUI.Label(rect, _cachedSpecBannerText, _spectatorStyle);
        }

        private static void DrawHotkeyStrip(float vh)
        {
            KeyCode menu = DeathrunConfig.MenuKey != null ? DeathrunConfig.MenuKey.Value : KeyCode.F8;
            KeyCode score = DeathrunConfig.ScoreboardKey != null ? DeathrunConfig.ScoreboardKey.Value : KeyCode.F9;
            KeyCode action = DeathrunConfig.ActionKey != null ? DeathrunConfig.ActionKey.Value : KeyCode.L;
            KeyCode secondary = DeathrunConfig.SecondaryKey != null ? DeathrunConfig.SecondaryKey.Value : KeyCode.Semicolon;

            if (menu != _cachedMenuKey ||
                score != _cachedScoreKey ||
                action != _cachedActionKey ||
                secondary != _cachedSecondaryKey ||
                string.IsNullOrEmpty(_cachedHotkeyStripText))
            {
                _cachedMenuKey = menu;
                _cachedScoreKey = score;
                _cachedActionKey = action;
                _cachedSecondaryKey = secondary;
                _cachedHotkeyStripText = $"[{menu}] Menu   [{score}] Scoreboard   [{action}] Action   [{secondary}] Secondary";
            }

            Rect rect = new Rect(16f, vh - 30f, 520f, 24f);
            GUI.Label(rect, _cachedHotkeyStripText, _hotkeyStripStyle);
        }

        private static void DrawTransientBanner(float vw)
        {
            float w = 620f;
            float h = 44f;
            float y = (DeathrunStateMachine.IsMatchActive && DeathrunStateMachine.CurrentMode == DeathrunGameMode.HotPotato)
                ? 150f
                : 104f;
            Rect rect = new Rect((vw - w) * 0.5f, y, w, h);
            GUI.Box(rect, GUIContent.none, _bannerStyle);
            GUI.Label(rect, _transientBannerText, _bannerStyle);
        }

        private static float DrawScoreboardOverlay(bool reserveRoomForAwards, float vw, float vh)
        {
            float w = Mathf.Min(700f, vw - 40f);
            float maxH = reserveRoomForAwards
                ? Mathf.Min(330f, vh - 260f)
                : Mathf.Min(420f, vh - 120f);
            float h = Mathf.Max(180f, maxH);
            float topY = reserveRoomForAwards
                ? Mathf.Max(90f, (vh - h - 180f) * 0.5f)
                : (vh - h) * 0.5f;

            Rect rect = new Rect((vw - w) * 0.5f, topY, w, h);
            GUI.Box(rect, GUIContent.none, _panelStyle);

            DeathrunGameMode mode = DeathrunStateMachine.CurrentMode;
            string course = DeathrunStateMachine.ActiveCourseName ?? string.Empty;
            if (mode != _cachedScoreMode || !string.Equals(course, _cachedScoreCourse, StringComparison.Ordinal))
            {
                _cachedScoreMode = mode;
                _cachedScoreCourse = course;
                _cachedScoreHeaderText = $"VALHEIM DEATHRUN SCOREBOARD — {FormatModeName(mode)} ({course})";
            }

            GUILayout.BeginArea(new Rect(rect.x + 16f, rect.y + 12f, rect.width - 32f, rect.height - 24f));
            GUILayout.Label(_cachedScoreHeaderText, _scoreHeaderStyle);
            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Player", _scoreHeaderStyle, OptWidth190);
            GUILayout.Label("Role", _scoreHeaderStyle, OptWidth95);
            GUILayout.Label("Status", _scoreHeaderStyle, OptWidth95);
            GUILayout.Label("Mode Stat", _scoreHeaderStyle, OptWidth120);
            GUILayout.Label("Wins", _scoreHeaderStyle, OptWidth55);
            GUILayout.Label("Best Run", _scoreHeaderStyle, OptWidth95);
            GUILayout.EndHorizontal();

            List<PlayerRecord> list = DeathrunStateMachine.CachedScoreboard;
            for (int i = 0; i < list.Count; i++)
            {
                PlayerRecord r = list[i];
                string name = r.IsBot ? r.DisplayName + " [BOT]" : r.DisplayName;
                string status = r.Extracted ? "EXTRACTED" : (r.IsAlive ? "ALIVE" : "OUT");
                string modeStat;
                if (mode == DeathrunGameMode.DraugrSiege)
                {
                    modeStat = r.Role == DeathrunRole.Undead
                        ? r.SelectedUndeadClass.ToString()
                        : $"{r.NailsRemaining} nails";
                }
                else if (mode == DeathrunGameMode.KnockbackDerby)
                {
                    modeStat = $"B:{r.MaxBombs} R:{r.BlastRange} S:{r.BasaltCharges}";
                }
                else if (mode == DeathrunGameMode.RunicSpleef)
                {
                    modeStat = $"Basalt:{r.BasaltCharges}";
                }
                else if (mode == DeathrunGameMode.HotPotato)
                {
                    modeStat = r.IsAlive ? "SURVIVING" : "DETONATED";
                }
                else
                {
                    modeStat = $"CP:{r.CheckpointIndex} L:{r.LivesRemaining}";
                }

                GUILayout.BeginHorizontal();
                GUILayout.Label(name, _scoreRowStyle, OptWidth190);
                GUILayout.Label(r.Role.ToString(), _scoreRowStyle, OptWidth95);
                GUILayout.Label(status, _scoreRowStyle, OptWidth95);
                GUILayout.Label(modeStat, _scoreRowStyle, OptWidth120);
                GUILayout.Label(r.RoundsWon.ToString(CultureInfo.InvariantCulture), _scoreRowStyle, OptWidth55);
                GUILayout.Label(r.BestRunTimeSec > 0f ? FormatSplitTime(r.BestRunTimeSec) : "--", _scoreRowStyle, OptWidth95);
                GUILayout.EndHorizontal();
            }

            GUILayout.EndArea();
            return rect.yMax;
        }

        private static void DrawMatchAwardsCard(DeathrunMatchAwardsData awards, float anchorTopY, float vw, float vh)
        {
            if (awards == null)
            {
                return;
            }

            int rowCount = awards.Awards != null ? Math.Min(awards.Awards.Count, 6) : 0;
            float w = Mathf.Min(700f, vw - 40f);
            float h = 68f + (rowCount * 24f);
            float y = anchorTopY > 0f
                ? Mathf.Min(anchorTopY, vh - h - 36f)
                : vh - h - 96f;

            Rect rect = new Rect((vw - w) * 0.5f, Mathf.Max(80f, y), w, h);
            if (_awardsBoxTex != null)
            {
                GUI.DrawTexture(rect, _awardsBoxTex);
            }
            else
            {
                GUI.Box(rect, GUIContent.none, _panelStyle);
            }

            GUILayout.BeginArea(new Rect(rect.x + 16f, rect.y + 10f, rect.width - 32f, rect.height - 18f));
            GUILayout.Label("MATCH SUPERLATIVE AWARDS", _awardsHeaderStyle);

            if (!string.IsNullOrEmpty(awards.WinnerSummary))
            {
                GUILayout.Label(awards.WinnerSummary, _awardsSummaryStyle);
            }

            if (awards.Awards != null)
            {
                for (int i = 0; i < rowCount; i++)
                {
                    DeathrunMatchAwardEntry entry = awards.Awards[i];
                    if (entry == null)
                    {
                        continue;
                    }

                    GUILayout.BeginHorizontal();
                    GUILayout.Label(entry.AwardTitle ?? string.Empty, _awardsTitleStyle, OptWidth180);
                    GUILayout.Label(entry.WinnerName ?? string.Empty, _awardsWinnerStyle, OptWidth170);
                    GUILayout.Label(entry.MetricText ?? string.Empty, _awardsMetricStyle);
                    GUILayout.EndHorizontal();
                }
            }

            GUILayout.EndArea();
        }

        private static int CountAliveAndLocalCheckpoint(out int localCheckpoint)
        {
            localCheckpoint = 0;
            string localName = Player.m_localPlayer != null ? Player.m_localPlayer.GetPlayerName() : string.Empty;
            List<PlayerRecord> list = DeathrunStateMachine.CachedScoreboard;
            int alive = 0;
            for (int i = 0; i < list.Count; i++)
            {
                PlayerRecord rec = list[i];
                if (rec.IsAlive)
                {
                    alive++;
                }

                if (!string.IsNullOrEmpty(localName) &&
                    !rec.IsBot &&
                    string.Equals(rec.DisplayName, localName, StringComparison.OrdinalIgnoreCase))
                {
                    localCheckpoint = rec.CheckpointIndex;
                }
            }

            return alive;
        }

        private static void ResetDirtyCaches()
        {
            _cachedTopMode = (DeathrunGameMode)(-1);
            _cachedTopPhase = (DeathrunPhase)(-1);
            _cachedTopFinale = (DeathrunFinaleMode)(-1);
            _cachedTopCourse = string.Empty;
            _cachedTopWave = -1;
            _cachedTopRemSec = -1;
            _cachedTopFreeRun = false;
            _cachedTopTitleText = string.Empty;

            _cachedRoleBarRole = (DeathrunRole)(-1);
            _cachedRoleBarPhase = (DeathrunPhase)(-1);
            _cachedRoleBarAlive = -1;
            _cachedRoleBarCheckpoint = -1;
            _cachedRoleBarText = string.Empty;

            _cachedGauntletTimerKey = -1;
            _cachedGauntletTimerText = "00:00.000";
            _cachedPbDeltaKey = int.MinValue;
            _cachedPbValueKey = int.MinValue;
            _cachedPbPhase = (DeathrunPhase)(-1);
            _cachedPbText = "Course PB: --:--.---";
            _cachedPbAhead = false;
            _cachedPbHasLiveDelta = false;

            _cachedGauntletFooterRole = (DeathrunRole)(-1);
            _cachedGauntletLives = -1;
            _cachedGauntletBasalt = -1;
            _cachedGauntletConfigLives = -1;
            _cachedGauntletCp = -1;
            _cachedGauntletFooterText = string.Empty;

            _cachedSiegePhase = (DeathrunPhase)(-1);
            _cachedSiegeWave = -1;
            _cachedSiegeRemSec = -1;
            _cachedSiegeHeaderText = string.Empty;
            _cachedSiegeRole = (DeathrunRole)(-1);
            _cachedSiegeUndeadClass = (UndeadClass)(-1);
            _cachedSiegeNails = -1;
            _cachedSiegeRepairCost = -1;
            _cachedSiegeRepairHp = -1;
            _cachedSiegeLine1Text = string.Empty;
            _cachedSiegeLine2Text = string.Empty;

            _cachedDerbyPhase = (DeathrunPhase)(-1);
            _cachedDerbySuddenDeath = false;
            _cachedDerbyRemSec = -1;
            _cachedDerbyHeaderText = string.Empty;
            _cachedDerbyAvailBombs = -1;
            _cachedDerbyMaxBombs = -1;
            _cachedDerbyBlastRange = -1;
            _cachedDerbyBasalt = -1;
            _cachedDerbyLine1Text = string.Empty;
            _cachedDerbyLine2Text = string.Empty;

            _cachedSpleefRemSec = -1;
            _cachedSpleefSuddenDeath = false;
            _cachedSpleefHeaderText = string.Empty;
            _cachedSpleefChiselDeci = -1;
            _cachedSpleefBasalt = -1;
            _cachedSpleefIntact = -1;
            _cachedSpleefTotal = -1;
            _cachedSpleefLine1Text = string.Empty;
            _cachedSpleefLine2Text = string.Empty;

            _cachedPotatoHolder = false;
            _cachedPotatoHolderName = string.Empty;
            _cachedPotatoFuseDeci = -1;
            _cachedPotatoJukeReady = false;
            _cachedPotatoCycle = -1;
            _cachedPotatoBannerText = string.Empty;
            _cachedPotatoCardLine1 = string.Empty;
            _cachedPotatoCardLine2 = string.Empty;

            _cachedSpecCamActive = false;
            _cachedSpecFreecam = false;
            _cachedSpecTarget = string.Empty;
            _cachedSpecKey = string.Empty;
            _cachedSpecBannerText = string.Empty;

            _cachedMenuKey = KeyCode.None;
            _cachedScoreKey = KeyCode.None;
            _cachedActionKey = KeyCode.None;
            _cachedSecondaryKey = KeyCode.None;
            _cachedHotkeyStripText = string.Empty;

            _cachedScoreMode = (DeathrunGameMode)(-1);
            _cachedScoreCourse = string.Empty;
            _cachedScoreHeaderText = string.Empty;

            _cachedObjectiveMode = (DeathrunGameMode)(-1);
            _cachedObjectiveRole = (DeathrunRole)(-1);
            _cachedObjectiveCueText = string.Empty;
        }

        private static string FormatModeName(DeathrunGameMode mode)
        {
            switch (mode)
            {
                case DeathrunGameMode.DraugrSiege:
                    return "DRAUGR SIEGE";
                case DeathrunGameMode.KnockbackDerby:
                    return "KNOCKBACK DERBY";
                case DeathrunGameMode.RunicSpleef:
                    return "RUNIC SPLEEF";
                case DeathrunGameMode.HotPotato:
                    return "HOT POTATO";
                default:
                    return "LOKI'S GAUNTLET";
            }
        }

        private static string FormatPhaseLabel(DeathrunPhase phase, int wave, DeathrunFinaleMode finaleMode)
        {
            if (phase == DeathrunPhase.Siege)
            {
                return $"WAVE {wave}/4";
            }

            if (phase == DeathrunPhase.FinaleDuel)
            {
                return $"DUEL: {finaleMode}";
            }

            return phase.ToString().ToUpperInvariant();
        }

        private static string FormatMinutesSecondsInt(int totalSeconds)
        {
            int clamped = totalSeconds < 0 ? 0 : totalSeconds;
            int mins = clamped / 60;
            int rem = clamped % 60;
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", mins, rem);
        }

        private static string FormatSplitTime(float sec)
        {
            float clamped = Mathf.Max(0f, sec);
            int mins = (int)(clamped / 60f);
            float rem = clamped - (mins * 60f);
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00.000}", mins, rem);
        }

        private static void EnsureStyles()
        {
            if (_panelStyle != null)
            {
                return;
            }

            _panelTex = MakeSolidTexture(new Color(0.05f, 0.06f, 0.09f, 0.84f));
            _bannerTex = MakeSolidTexture(new Color(0.55f, 0.34f, 0.08f, 0.90f));
            _vignetteTex = MakeSolidTexture(Color.white);
            _killcamBoxTex = MakeSolidTexture(new Color(0.14f, 0.04f, 0.04f, 0.90f));
            _splitAheadTex = MakeSolidTexture(new Color(0.06f, 0.22f, 0.12f, 0.92f));
            _splitBehindTex = MakeSolidTexture(new Color(0.26f, 0.07f, 0.07f, 0.92f));
            _awardsBoxTex = MakeSolidTexture(new Color(0.08f, 0.09f, 0.14f, 0.92f));
            _hotPotatoDangerTex = MakeSolidTexture(new Color(0.42f, 0.08f, 0.05f, 0.94f));
            _hotPotatoSafeTex = MakeSolidTexture(new Color(0.07f, 0.14f, 0.19f, 0.90f));
            _fuseFillTex = MakeSolidTexture(Color.white);
            _clutchGoldTex = MakeSolidTexture(new Color(0.62f, 0.40f, 0.06f, 0.94f));
            _objectiveStripTex = MakeSolidTexture(new Color(0.06f, 0.09f, 0.14f, 0.86f));

            _panelStyle = new GUIStyle(GUI.skin.box) { normal = { background = _panelTex } };
            _topTitleStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.88f, 0.45f, 1f) }
            };
            _roleStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 12,
                normal = { textColor = new Color(0.90f, 0.92f, 0.96f, 0.96f) }
            };
            _timerStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 22,
                fontStyle = FontStyle.Bold,
                normal = { textColor = Color.white }
            };
            _pbAheadStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.267f, 1.0f, 0.533f, 1f) } // #44FF88
            };
            _pbBehindStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.40f, 0.333f, 1f) } // #FF6655
            };
            _pbNeutralStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 12,
                normal = { textColor = new Color(0.84f, 0.86f, 0.90f, 0.92f) }
            };
            _splitBadgeAheadStyle = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { background = _splitAheadTex, textColor = new Color(0.267f, 1.0f, 0.533f, 1f) } // #44FF88
            };
            _splitBadgeBehindStyle = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { background = _splitBehindTex, textColor = new Color(1.0f, 0.40f, 0.333f, 1f) } // #FF6655
            };
            _reticleStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.92f, 0.94f, 0.98f, 0.92f) }
            };
            _reticleHotStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.86f, 0.34f, 1f) }
            };
            _bannerStyle = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                normal = { background = _bannerTex, textColor = Color.white }
            };
            _spectatorStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.62f, 0.92f, 1.0f, 1f) }
            };
            _hotkeyStripStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                normal = { textColor = new Color(0.86f, 0.86f, 0.82f, 0.86f) }
            };
            _scoreHeaderStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.86f, 0.44f, 1f) }
            };
            _scoreRowStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                normal = { textColor = Color.white }
            };
            _killcamCauseStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.42f, 0.35f, 1f) }
            };
            _killcamKillerStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.90f, 0.56f, 1f) }
            };
            _killcamHintStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 11,
                normal = { textColor = new Color(0.86f, 0.88f, 0.92f, 0.90f) }
            };
            _awardsHeaderStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.86f, 0.42f, 1f) }
            };
            _awardsSummaryStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.54f, 0.92f, 1.0f, 1f) }
            };
            _awardsTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.90f, 0.55f, 1f) }
            };
            _awardsWinnerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = Color.white }
            };
            _awardsMetricStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                normal = { textColor = new Color(0.65f, 0.95f, 0.72f, 1f) }
            };
            _twistHintStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.88f, 0.48f, 1f) }
            };
            _hotPotatoHolderStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.92f, 0.42f, 1f) }
            };
            _hotPotatoSafeStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.64f, 0.94f, 1.0f, 1f) }
            };
            _clutchSaveStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.95f, 0.65f, 1f) }
            };
            _objectiveStripStyle = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { background = _objectiveStripTex, textColor = new Color(0.76f, 0.95f, 1.0f, 1f) }
            };
        }

        private static Texture2D MakeSolidTexture(Color color)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }
    }
}
