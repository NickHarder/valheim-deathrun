using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Camera;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using ValheimDeathrun.Match;

namespace ValheimDeathrun.UI
{
    /// <summary>
    /// Near-zero-GC IMGUI HUD overlay for ValheimDeathrun — UI Skin B (Ultra-Minimal Diegetic HUD, 90% Pure Screen):
    /// - Transparent top-center Valheim Gold (#FFE294) drop-shadowed header with NO opaque grey box
    /// - Single crisp 1-line Warm Parchment (#E8D8B8) drop-shadowed sub-cue right below the header
    /// - Zero permanent right-hand boxes blocking the viewport (all timer/wave/nails/floe/PB stats folded cleanly into the 2-line top header)
    /// - Lifted minimal drop-shadowed bottom hotkey cue &amp; spectator/killcam prompts cleared above vanilla Attack [Mouse-1] hints
    /// - Dramatic weathered-oak &amp; hammered-gold transient banners, killcam banner, [F9] Scoreboard, and RoundEnd Awards card
    /// - Procedural 4x-SSAA DeathrunIconAtlas badges (zero-GC GUI.DrawTextureWithTexCoords)
    /// - Cached static GUILayoutOption[] arrays &amp; dirty-checked HUD strings (DR-6)
    /// - Resolution-adaptive 1440p/4K/Steam Deck GUI.matrix scaling via DeathrunConfig.UiScale
    /// Guarded behind !GUIManager.IsHeadless().
    /// </summary>
    public static class DeathrunHudOverlay
    {
        // Valheim Skin B & Weathered Dark Oak palette
        private static readonly Color ColValheimGold = new Color(1.000f, 0.886f, 0.580f, 1.00f);       // #FFE294
        private static readonly Color ColHammeredGold = new Color(0.784f, 0.608f, 0.235f, 1.00f);      // #C89B3C
        private static readonly Color ColWarmParchment = new Color(0.910f, 0.847f, 0.722f, 0.98f);     // #E8D8B8
        private static readonly Color ColLightParchment = new Color(0.949f, 0.894f, 0.776f, 1.00f);    // #F2E4C6
        private static readonly Color ColMutedParchment = new Color(0.788f, 0.722f, 0.604f, 0.92f);    // #C9B89A
        private static readonly Color ColDarkOak = new Color(0.036f, 0.024f, 0.015f, 0.94f);           // Deep linear charred oak
        private static readonly Color ColDeepOak = new Color(0.024f, 0.016f, 0.010f, 0.95f);           // Deepest linear charred oak
        private static readonly Color ColBannerOak = new Color(0.110f, 0.072f, 0.044f, 0.86f);
        private static readonly Color ColHeaderScrim = new Color(0.078f, 0.051f, 0.033f, 0.70f);
        private static readonly Color ColFooterOak = new Color(0.112f, 0.075f, 0.047f, 0.82f);
        private static readonly Color ColWarmBronze = new Color(0.690f, 0.502f, 0.220f, 0.86f);
        private static readonly Color ColDropShadow = new Color(0.030f, 0.018f, 0.010f, 0.92f);
        private static readonly Color ColUrgentAmber = new Color(1.000f, 0.540f, 0.340f, 1.00f);
        private static readonly Color ColPbAhead = new Color(0.267f, 1.000f, 0.533f, 1.00f);           // #44FF88
        private static readonly Color ColPbBehind = new Color(1.000f, 0.400f, 0.333f, 1.00f);          // #FF6655

        // Vertical anchor offsets (1080p virtual coordinates) — vanilla KeyHints is suppressed during matches,
        // so +22px bottom clearance keeps bottom cues crisp above the screen edge without crowding foreground props.
        private const float TopHeaderY = 14f;
        private const float TopSubCueY = 44f;
        private const float HotPotatoFuseBarY = 70f;
        private const float SplitToastY = 76f;
        private const float TransientBannerY = 104f;
        private const float BottomHotkeyLiftPx = 30f;
        private const float BottomActionBarLiftPx = 64f;
        private const float SpectatorLiftPx = 104f;
        private const float KillcamLiftPx = 112f;
        private static readonly float BottomKeyHintsClearanceLiftPx = 22f;

        // Cached static GUILayoutOption[] to eliminate per-frame array allocations in OnGUI (DR-6)
        private static readonly GUILayoutOption[] OptWidth190 = { GUILayout.Width(190f) };
        private static readonly GUILayoutOption[] OptWidth180 = { GUILayout.Width(180f) };
        private static readonly GUILayoutOption[] OptWidth170 = { GUILayout.Width(170f) };
        private static readonly GUILayoutOption[] OptWidth120 = { GUILayout.Width(120f) };
        private static readonly GUILayoutOption[] OptWidth95 = { GUILayout.Width(95f) };
        private static readonly GUILayoutOption[] OptWidth55 = { GUILayout.Width(55f) };

        private struct CachedScoreboardRow
        {
            public string RawDisplayName;
            public bool IsBot;
            public DeathrunRole Role;
            public bool IsAlive;
            public bool Extracted;
            public UndeadClass UndeadClass;
            public int NailsRemaining;
            public int MaxBombs;
            public int BlastRange;
            public int BasaltCharges;
            public int CheckpointIndex;
            public int LivesRemaining;
            public int RoundsWon;
            public float BestRunTimeSec;
            public DeathrunGameMode Mode;

            public string NameText;
            public string RoleText;
            public string StatusText;
            public string ModeStatText;
            public string WinsText;
            public string BestRunText;
        }

        private static readonly List<CachedScoreboardRow> CachedScoreRows = new List<CachedScoreboardRow>(16);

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
        private static int _siegeAegisPyreIntegrityPct = 100;

        // Dirty-checked cached HUD header state (DR-6)
        private static DeathrunGameMode _cachedHeaderMode = (DeathrunGameMode)(-1);
        private static DeathrunPhase _cachedHeaderPhase = (DeathrunPhase)(-1);
        private static DeathrunFinaleMode _cachedHeaderFinale = (DeathrunFinaleMode)(-1);
        private static int _cachedHeaderWave = -1;
        private static int _cachedHeaderRemSec = -1;
        private static int _cachedHeaderElapsedSec = -1;
        private static bool _cachedHeaderFreeRun;
        private static bool _cachedHeaderUrgent;
        private static int _cachedHeaderSpleefIntact = -1;
        private static bool _cachedHeaderPotatoHolder;
        private static int _cachedHeaderPotatoFuseDeci = -1;
        private static string _cachedHeaderText = string.Empty;

        // Dirty-checked cached 1-line sub-cue state (DR-6)
        private static DeathrunGameMode _cachedSubMode = (DeathrunGameMode)(-1);
        private static DeathrunPhase _cachedSubPhase = (DeathrunPhase)(-1);
        private static DeathrunRole _cachedSubRole = (DeathrunRole)(-1);
        private static DeathrunFinaleMode _cachedSubFinale = (DeathrunFinaleMode)(-1);
        private static int _cachedSubAlive = -1;
        private static int _cachedSubCp = -1;
        private static int _cachedSubLives = -1;
        private static int _cachedSubConfigLives = -1;
        private static int _cachedSubBasalt = -1;
        private static int _cachedSubPbDeltaDeci = int.MinValue;
        private static int _cachedSubNails = -1;
        private static int _cachedSubPyrePct = -1;
        private static bool _cachedSubDomeEnabled;
        private static UndeadClass _cachedSubUndeadClass = (UndeadClass)(-1);
        private static int _cachedSubAvailBombs = -1;
        private static int _cachedSubMaxBombs = -1;
        private static int _cachedSubBlastRange = -1;
        private static bool _cachedSubAsksvinEnabled;
        private static int _cachedSubChiselDeci = -1;
        private static bool _cachedSubPotatoHolder;
        private static string _cachedSubPotatoHolderName = string.Empty;
        private static bool _cachedSubPotatoJukeReady;
        private static int _cachedSubPotatoCycle = -1;
        private static string _cachedSubActionKey = string.Empty;
        private static string _cachedSubSecKey = string.Empty;
        private static string _cachedSubUseKey = string.Empty;
        private static string _cachedSubCueText = string.Empty;

        private static bool _cachedSpecCamActive;
        private static bool _cachedSpecFreecam;
        private static string _cachedSpecTarget = string.Empty;
        private static string _cachedSpecKey = string.Empty;
        private static string _cachedSpecBannerText = string.Empty;

        private static KeyCode _cachedMenuKey = KeyCode.None;
        private static KeyCode _cachedScoreKey = KeyCode.None;
        private static KeyCode _cachedActionKey = KeyCode.None;
        private static KeyCode _cachedSecondaryKey = KeyCode.None;
        private static string _cachedHotkeyUseKey = string.Empty;
        private static DeathrunGameMode _cachedHotkeyMode = (DeathrunGameMode)(-1);
        private static DeathrunPhase _cachedHotkeyPhase = (DeathrunPhase)(-1);
        private static DeathrunRole _cachedHotkeyRole = (DeathrunRole)(-1);
        private static bool _cachedHotkeyHasActionPill;
        private static bool _cachedHotkeyDomeEnabled;
        private static bool _cachedHotkeyPotatoHolder;
        private static string _cachedHotkeyStripText = string.Empty;

        private static DeathrunGameMode _cachedScoreMode = (DeathrunGameMode)(-1);
        private static string _cachedScoreCourse = string.Empty;
        private static string _cachedScoreHeaderText = string.Empty;

        // Cached IMGUI styles & minimal textures
        private static bool _stylesReady;
        private static GUIStyle _headerGoldStyle;
        private static GUIStyle _headerUrgentStyle;
        private static GUIStyle _headerShadowStyle;
        private static GUIStyle _subCueStyle;
        private static GUIStyle _subCueUrgentStyle;
        private static GUIStyle _subCueShadowStyle;
        private static GUIStyle _splitAheadStyle;
        private static GUIStyle _splitBehindStyle;
        private static GUIStyle _splitShadowStyle;
        private static GUIStyle _reticleStyle;
        private static GUIStyle _reticleHotStyle;
        private static GUIStyle _reticleShadowStyle;
        private static GUIStyle _reticleHotShadowStyle;
        private static GUIStyle _bannerTextStyle;
        private static GUIStyle _bannerShadowStyle;
        private static GUIStyle _spectatorStyle;
        private static GUIStyle _spectatorShadowStyle;
        private static GUIStyle _hotkeyStripStyle;
        private static GUIStyle _hotkeyShadowStyle;
        private static GUIStyle _clutchSaveStyle;
        private static GUIStyle _clutchShadowStyle;
        private static GUIStyle _panelStyle;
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

        private static Texture2D _panelTex;
        private static Texture2D _deepOakTex;
        private static Texture2D _goldLineTex;
        private static Texture2D _bannerOakTex;
        private static Texture2D _headerScrimTex;
        private static Texture2D _footerOakTex;
        private static Texture2D _bronzeLineTex;
        private static Texture2D _vignetteTex;
        private static Texture2D _killcamBoxTex;
        private static Texture2D _awardsBoxTex;
        private static Texture2D _whiteTex;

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
            _stylesReady = false;
            _panelStyle = null;
            DestroyTexture(ref _panelTex);
            DestroyTexture(ref _deepOakTex);
            DestroyTexture(ref _goldLineTex);
            DestroyTexture(ref _bannerOakTex);
            DestroyTexture(ref _headerScrimTex);
            DestroyTexture(ref _footerOakTex);
            DestroyTexture(ref _bronzeLineTex);
            DestroyTexture(ref _vignetteTex);
            DestroyTexture(ref _killcamBoxTex);
            DestroyTexture(ref _awardsBoxTex);
            DestroyTexture(ref _whiteTex);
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

        /// <summary>
        /// Formats Unity <see cref="KeyCode"/> values into crisp player-facing key labels
        /// (e.g. <see cref="KeyCode.Semicolon"/> -&gt; ";", never raw "Semicolon").
        /// </summary>
        public static string FormatKeyCode(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.Semicolon: return ";";
                case KeyCode.Comma: return ",";
                case KeyCode.Period: return ".";
                case KeyCode.Slash: return "/";
                case KeyCode.Backslash: return "\\";
                case KeyCode.LeftBracket: return "[";
                case KeyCode.RightBracket: return "]";
                case KeyCode.Minus: return "-";
                case KeyCode.Equals: return "=";
                case KeyCode.Quote: return "'";
                case KeyCode.BackQuote: return "`";
                case KeyCode.Mouse0: return "LMB";
                case KeyCode.Mouse1: return "RMB";
                case KeyCode.Mouse2: return "MMB";
                case KeyCode.LeftShift:
                case KeyCode.RightShift: return "Shift";
                case KeyCode.LeftControl:
                case KeyCode.RightControl: return "Ctrl";
                case KeyCode.LeftAlt:
                case KeyCode.RightAlt: return "Alt";
                case KeyCode.Alpha0: return "0";
                case KeyCode.Alpha1: return "1";
                case KeyCode.Alpha2: return "2";
                case KeyCode.Alpha3: return "3";
                case KeyCode.Alpha4: return "4";
                case KeyCode.Alpha5: return "5";
                case KeyCode.Alpha6: return "6";
                case KeyCode.Alpha7: return "7";
                case KeyCode.Alpha8: return "8";
                case KeyCode.Alpha9: return "9";
                default: return key.ToString();
            }
        }

        /// <summary>
        /// Turns internal snake_case or PascalCase trap IDs into clean Norse display titles
        /// (e.g. <c>"bifrost_drawbridge_1"</c> -&gt; <c>"Bifrost Drawbridge"</c>,
        /// <c>"bifrost_saw_2"</c> -&gt; <c>"Bifrost Saw"</c>,
        /// <c>"bifrost_boulder_1"</c> -&gt; <c>"Bifrost Boulder"</c>).
        /// </summary>
        public static string FormatTrapDisplayName(string rawId)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                return "Trap";
            }

            string trimmed = rawId.Trim();
            int lastUnderscore = trimmed.LastIndexOf('_');
            if (lastUnderscore > 0 && lastUnderscore < trimmed.Length - 1)
            {
                bool trailingDigits = true;
                for (int i = lastUnderscore + 1; i < trimmed.Length; i++)
                {
                    if (trimmed[i] < '0' || trimmed[i] > '9')
                    {
                        trailingDigits = false;
                        break;
                    }
                }

                if (trailingDigits)
                {
                    trimmed = trimmed.Substring(0, lastUnderscore);
                }
            }

            var sb = new StringBuilder(trimmed.Length + 8);
            bool hasSeparators = trimmed.IndexOf('_') >= 0 || trimmed.IndexOf(' ') >= 0 || trimmed.IndexOf('-') >= 0;
            bool newWord = true;
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (c == '_' || c == '-' || char.IsWhiteSpace(c))
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] != ' ')
                    {
                        sb.Append(' ');
                    }

                    newWord = true;
                    continue;
                }

                if (!hasSeparators && i > 0 && char.IsUpper(c) && char.IsLower(trimmed[i - 1]))
                {
                    sb.Append(' ');
                    newWord = true;
                }

                sb.Append(newWord ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
                newWord = false;
            }

            string formatted = sb.ToString().Trim();
            return string.IsNullOrEmpty(formatted) ? "Trap" : formatted;
        }

        /// <summary>
        /// Formats internal PascalCase/snake_case course identifiers into crisp spaced display names
        /// (e.g. <c>"BifrostRun"</c> -&gt; <c>"Bifrost Run"</c>,
        /// <c>"DeepNorthShatterRink"</c> -&gt; <c>"Deep North Shatter Rink"</c>).
        /// </summary>
        public static string FormatCourseDisplayName(string rawCourse)
        {
            if (string.IsNullOrWhiteSpace(rawCourse))
            {
                return string.Empty;
            }

            string trimmed = rawCourse.Trim();
            var sb = new StringBuilder(trimmed.Length + 8);
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (c == '_' || c == '-')
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] != ' ')
                    {
                        sb.Append(' ');
                    }

                    continue;
                }

                if (i > 0 && char.IsUpper(c))
                {
                    char prev = trimmed[i - 1];
                    bool prevIsLowerOrDigit = char.IsLower(prev) || char.IsDigit(prev);
                    bool nextIsLower = (i + 1) < trimmed.Length && char.IsLower(trimmed[i + 1]);
                    if ((prevIsLowerOrDigit || (char.IsUpper(prev) && nextIsLower)) &&
                        sb.Length > 0 &&
                        sb[sb.Length - 1] != ' ')
                    {
                        sb.Append(' ');
                    }
                }

                sb.Append(c);
            }

            return sb.ToString().Trim();
        }

        /// <summary>
        /// Formats <see cref="DeathrunGameMode"/> into a clean spaced title-case label
        /// (e.g. <c>"Loki's Gauntlet"</c>, <c>"Runic Spleef"</c>).
        /// </summary>
        public static string FormatModeDisplayName(DeathrunGameMode mode)
        {
            switch (mode)
            {
                case DeathrunGameMode.DraugrSiege:
                    return "Draugr Siege";
                case DeathrunGameMode.KnockbackDerby:
                    return "Knockback Derby";
                case DeathrunGameMode.RunicSpleef:
                    return "Runic Spleef";
                case DeathrunGameMode.HotPotato:
                    return "Hot Potato";
                default:
                    return "Loki's Gauntlet";
            }
        }

        private static string NormalizeKeyDisplayText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            string normalized = text;
            if (normalized.IndexOf("Semicolon", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                normalized = normalized.Replace("[Semicolon]", "[;]").Replace("Semicolon", ";");
            }

            const string fireTrapToken = "FIRE TRAP:";
            int fireIdx = normalized.IndexOf(fireTrapToken, StringComparison.OrdinalIgnoreCase);
            if (fireIdx >= 0)
            {
                int afterColon = fireIdx + fireTrapToken.Length;
                string rawTrapId = normalized.Substring(afterColon).Trim();
                if (!string.IsNullOrEmpty(rawTrapId))
                {
                    normalized = normalized.Substring(0, afterColon) + " " + FormatTrapDisplayName(rawTrapId);
                }
            }

            return normalized;
        }

        public static void SetReticleTrapHint(string hint, bool isHighlighted, TrapArchetype? trapArchetype)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            _reticleHintText = NormalizeKeyDisplayText(hint ?? string.Empty);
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

        public static void SetSiegeAegisPyreIntegrity(int integrityPercent)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            _siegeAegisPyreIntegrityPct = Mathf.Clamp(integrityPercent, 0, 100);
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
            _siegeAegisPyreIntegrityPct = 100;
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

            if (Menu.IsVisible())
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
                    DrawMinimalTopHud(aliveCount, localCheckpoint, showScoreboard, vw);
                    if (!showScoreboard)
                    {
                        if (!killcamActive)
                        {
                            DrawReticleHint(vw, vh);
                        }

                        DrawHotkeyStrip(vw, vh);
                    }
                }

                if (hasSplitBadge && !showScoreboard)
                {
                    DrawPbSplitToast(vw);
                }

                if (killcamActive)
                {
                    DrawKillcamBanner(vw, vh);
                }
                else if (specCamActive || (inMatch && DeathrunStateMachine.LocalRole == DeathrunRole.Spectator))
                {
                    if (!showScoreboard)
                    {
                        DrawSpectatorBanner(specCamActive, vw, vh);
                    }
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

        /// <summary>
        /// UI Skin B (90% Pure Screen):
        /// 1. Transparent top-center Valheim Gold (#FFE294) drop-shadowed header.
        /// 2. Single crisp 1-line Warm Parchment (#E8D8B8) drop-shadowed sub-cue directly below.
        /// Zero opaque boxes and zero permanent right-hand panels.
        /// </summary>
        private static int ResolveActiveSiegeWave(DeathrunGameMode mode, DeathrunPhase phase)
        {
            int wave = DeathrunStateMachine.ActiveWaveNumber;
            if (mode == DeathrunGameMode.DraugrSiege &&
                phase == DeathrunPhase.Siege &&
                ZNet.instance != null &&
                ZNet.instance.IsServer())
            {
                int directorWave = DeathrunBotController.CurrentWaveNumber;
                if (directorWave >= 1 && directorWave <= 4)
                {
                    wave = Mathf.Max(wave, directorWave);
                }
            }

            return Mathf.Clamp(wave, 1, 4);
        }

        private static void DrawMinimalTopHud(int aliveCount, int localCheckpoint, bool showScoreboard, float vw)
        {
            DeathrunGameMode mode = DeathrunStateMachine.CurrentMode;
            DeathrunPhase phase = DeathrunStateMachine.CurrentPhase;
            DeathrunRole role = DeathrunStateMachine.LocalRole;
            DeathrunFinaleMode finale = DeathrunStateMachine.ActiveFinaleMode;
            int wave = ResolveActiveSiegeWave(mode, phase);
            int remSec = Mathf.CeilToInt(Mathf.Max(0f, DeathrunStateMachine.PhaseRemainingSec));
            int elapsedSec = Mathf.FloorToInt(Mathf.Max(0f, DeathrunStateMachine.RoundElapsedSec));
            bool freeRun = DeathrunStateMachine.IsFreeRunActive;

            bool localIsPotatoHolder = mode == DeathrunGameMode.HotPotato &&
                                       (_hotPotatoLocalIsHolder || DeathrunStateMachine.IsLocalHotPotatoHolder);
            float potatoFuseRem = 0f;
            float potatoFuseMax = 14f;
            int potatoFuseDeci = 0;
            if (mode == DeathrunGameMode.HotPotato)
            {
                potatoFuseRem = DeathrunStateMachine.HotPotatoFuseRemaining > 0f
                    ? DeathrunStateMachine.HotPotatoFuseRemaining
                    : (_hotPotatoFuseRemainingSec > 0f
                        ? _hotPotatoFuseRemainingSec
                        : Mathf.Max(0f, DeathrunStateMachine.PhaseRemainingSec));
                potatoFuseMax = DeathrunStateMachine.HotPotatoFuseMax > 0.5f
                    ? DeathrunStateMachine.HotPotatoFuseMax
                    : Mathf.Max(0.5f, _hotPotatoFuseMaxSec);
                potatoFuseDeci = Mathf.CeilToInt(potatoFuseRem * 10f);
            }

            bool suddenDeath = (mode == DeathrunGameMode.KnockbackDerby || mode == DeathrunGameMode.RunicSpleef) &&
                               phase == DeathrunPhase.DerbyActive &&
                               DeathrunStateMachine.PhaseRemainingSec <= DeathrunBalanceConfig.Current.DerbySuddenDeathSec;
            bool urgent = suddenDeath ||
                          localIsPotatoHolder ||
                          phase == DeathrunPhase.Extraction;

            // Update dirty-checked top-center header string
            if (mode != _cachedHeaderMode ||
                phase != _cachedHeaderPhase ||
                finale != _cachedHeaderFinale ||
                wave != _cachedHeaderWave ||
                remSec != _cachedHeaderRemSec ||
                elapsedSec != _cachedHeaderElapsedSec ||
                freeRun != _cachedHeaderFreeRun ||
                urgent != _cachedHeaderUrgent ||
                _spleefIntactTiles != _cachedHeaderSpleefIntact ||
                localIsPotatoHolder != _cachedHeaderPotatoHolder ||
                potatoFuseDeci != _cachedHeaderPotatoFuseDeci ||
                string.IsNullOrEmpty(_cachedHeaderText))
            {
                _cachedHeaderMode = mode;
                _cachedHeaderPhase = phase;
                _cachedHeaderFinale = finale;
                _cachedHeaderWave = wave;
                _cachedHeaderRemSec = remSec;
                _cachedHeaderElapsedSec = elapsedSec;
                _cachedHeaderFreeRun = freeRun;
                _cachedHeaderUrgent = urgent;
                _cachedHeaderSpleefIntact = _spleefIntactTiles;
                _cachedHeaderPotatoHolder = localIsPotatoHolder;
                _cachedHeaderPotatoFuseDeci = potatoFuseDeci;

                _cachedHeaderText = BuildHeaderText(
                    mode,
                    phase,
                    finale,
                    wave,
                    remSec,
                    elapsedSec,
                    freeRun,
                    suddenDeath,
                    localIsPotatoHolder,
                    potatoFuseDeci);
            }

            // Update dirty-checked 1-line Warm Parchment (#E8D8B8) sub-cue before rendering so the
            // subtle translucent dark-oak header scrim sizes cleanly to both lines (100% legible over snow/dusk).
            if (!showScoreboard)
            {
                UpdateSubCueCache(mode, phase, role, finale, aliveCount, localCheckpoint, localIsPotatoHolder);
            }

            bool hasSubCue = !showScoreboard && !string.IsNullOrEmpty(_cachedSubCueText);
            float headerEstW = (_cachedHeaderText.Length * 11.4f) + 42f;
            float subEstW = hasSubCue ? ((_cachedSubCueText.Length * 7.6f) + 38f) : 0f;
            float scrimW = Mathf.Clamp(Mathf.Max(headerEstW, subEstW), 320f, Mathf.Min(880f, vw - 36f));
            float scrimH = hasSubCue ? 58f : 32f;
            Rect scrimRect = new Rect((vw - scrimW) * 0.5f, TopHeaderY - 2f, scrimW, scrimH);

            if (_headerScrimTex != null)
            {
                GUI.DrawTexture(scrimRect, _headerScrimTex);
            }
            if (_bronzeLineTex != null)
            {
                GUI.DrawTexture(new Rect(scrimRect.x, scrimRect.y, scrimRect.width, 1.0f), _bronzeLineTex);
                GUI.DrawTexture(new Rect(scrimRect.x, scrimRect.yMax - 1.0f, scrimRect.width, 1.0f), _bronzeLineTex);
            }

            float headerWidth = Mathf.Min(920f, vw - 40f);
            Rect headerRect = new Rect((vw - headerWidth) * 0.5f, TopHeaderY, headerWidth, 28f);
            DrawShadowedLabel(
                headerRect,
                _cachedHeaderText,
                urgent ? _headerUrgentStyle : _headerGoldStyle,
                _headerShadowStyle);

            if (showScoreboard)
            {
                return;
            }

            if (hasSubCue)
            {
                float subWidth = Mathf.Min(960f, vw - 40f);
                Rect subRect = new Rect((vw - subWidth) * 0.5f, TopSubCueY, subWidth, 22f);
                DrawShadowedLabel(
                    subRect,
                    _cachedSubCueText,
                    localIsPotatoHolder ? _subCueUrgentStyle : _subCueStyle,
                    _subCueShadowStyle);
            }

            // Razor-thin diegetic 3px ember fuse bar during active Hot Potato (no heavy box)
            if (mode == DeathrunGameMode.HotPotato &&
                (phase == DeathrunPhase.DerbyActive || phase == DeathrunPhase.Running) &&
                _whiteTex != null)
            {
                float fuseRatio = Mathf.Clamp01(potatoFuseRem / Mathf.Max(0.5f, potatoFuseMax));
                float barW = Mathf.Min(320f, vw - 120f);
                float barX = (vw - barW) * 0.5f;

                Color prev = GUI.color;
                GUI.color = new Color(0.05f, 0.03f, 0.02f, 0.65f);
                GUI.DrawTexture(new Rect(barX, HotPotatoFuseBarY, barW, 3f), _whiteTex);

                if (fuseRatio > 0.005f)
                {
                    float pulse = localIsPotatoHolder
                        ? (0.80f + (0.20f * Mathf.Sin(Time.unscaledTime * (potatoFuseRem <= 3.5f ? 14f : 6f))))
                        : 1.0f;
                    GUI.color = localIsPotatoHolder
                        ? new Color(1.0f, Mathf.Lerp(0.22f, 0.72f, fuseRatio) * pulse, 0.14f, 0.96f)
                        : new Color(0.95f, 0.72f, 0.28f, 0.90f);
                    GUI.DrawTexture(new Rect(barX, HotPotatoFuseBarY, barW * fuseRatio, 3f), _whiteTex);
                }

                GUI.color = prev;
            }
        }

        private static string BuildHeaderText(
            DeathrunGameMode mode,
            DeathrunPhase phase,
            DeathrunFinaleMode finale,
            int wave,
            int remSec,
            int elapsedSec,
            bool freeRun,
            bool suddenDeath,
            bool localIsPotatoHolder,
            int potatoFuseDeci)
        {
            string modeName = FormatModeName(mode);
            string remFormatted = FormatMinutesSecondsInt(remSec);

            if (phase == DeathrunPhase.Lobby)
            {
                return $"{modeName} • LOBBY {remFormatted}";
            }

            if (phase == DeathrunPhase.Prep)
            {
                return $"{modeName} • PREP {remFormatted}";
            }

            if (phase == DeathrunPhase.RoundEnd)
            {
                return remSec > 0 ? $"{modeName} • ROUND END {remFormatted}" : $"{modeName} • ROUND COMPLETE";
            }

            if (phase == DeathrunPhase.FinaleSelect)
            {
                return $"LOKI'S GAUNTLET • FINALE VOTE {remFormatted}";
            }

            if (phase == DeathrunPhase.FinaleDuel)
            {
                return $"FINALE DUEL • {FormatFinaleShortName(finale)} • {remFormatted}";
            }

            switch (mode)
            {
                case DeathrunGameMode.DraugrSiege:
                    if (phase == DeathrunPhase.Fortify)
                    {
                        return $"DRAUGR SIEGE • FORTIFY {remFormatted}";
                    }
                    if (phase == DeathrunPhase.Siege)
                    {
                        return $"DRAUGR SIEGE • WAVE {wave}/4 • {remFormatted}";
                    }
                    if (phase == DeathrunPhase.Extraction)
                    {
                        return $"VALKYRIE EXTRACTION • {remFormatted}";
                    }
                    return $"DRAUGR SIEGE • {phase.ToString().ToUpperInvariant()} {remFormatted}";

                case DeathrunGameMode.RunicSpleef:
                    return suddenDeath
                        ? $"RUNIC SPLEEF • SUDDEN DEATH — {_spleefIntactTiles} FLOES • {remFormatted}"
                        : $"RUNIC SPLEEF — {_spleefIntactTiles} FLOES • {remFormatted}";

                case DeathrunGameMode.KnockbackDerby:
                    return suddenDeath
                        ? $"KNOCKBACK DERBY • SUDDEN DEATH {remFormatted}"
                        : $"KNOCKBACK DERBY — {remFormatted}";

                case DeathrunGameMode.HotPotato:
                {
                    string fuseStr = string.Format(CultureInfo.InvariantCulture, "{0:0.0}s", potatoFuseDeci * 0.1f);
                    return localIsPotatoHolder
                        ? $"HOT POTATO • PASS CORE! {fuseStr}"
                        : $"HOT POTATO — CORE {fuseStr}";
                }

                default:
                {
                    string runClock = FormatMinutesSecondsInt(elapsedSec);
                    string suffix = freeRun ? " [FREE-RUN]" : (remSec > 0 && remSec <= 30 ? $" • {remSec}s LEFT" : string.Empty);
                    return $"LOKI'S GAUNTLET — {runClock}{suffix}";
                }
            }
        }

        private static void UpdateSubCueCache(
            DeathrunGameMode mode,
            DeathrunPhase phase,
            DeathrunRole role,
            DeathrunFinaleMode finale,
            int aliveCount,
            int localCheckpoint,
            bool localIsPotatoHolder)
        {
            int lives = DeathrunStateMachine.LocalLivesRemaining;
            int cfgLives = DeathrunBalanceConfig.Current.CheckpointLives;
            int basalt = DeathrunStateMachine.LocalBasaltCharges;
            float pb = DeathrunStateMachine.LocalCoursePersonalBestSec;
            float elapsed = Mathf.Max(0f, DeathrunStateMachine.RoundElapsedSec);
            int pbDeltaDeci = (mode == DeathrunGameMode.LokisGauntlet && pb > 0f && phase == DeathrunPhase.Running)
                ? Mathf.RoundToInt((elapsed - pb) * 10f)
                : int.MinValue;

            int nails = DeathrunStateMachine.LocalNailsRemaining;
            int pyrePct = mode == DeathrunGameMode.DraugrSiege
                ? (phase == DeathrunPhase.Fortify ? 100 : Mathf.Clamp(_siegeAegisPyreIntegrityPct, 0, 100))
                : 100;
            bool domeEnabled = DeathrunBalanceConfig.Current.EnableSiegeShieldGeneratorDome;
            UndeadClass undeadClass = DeathrunStateMachine.LocalUndeadClass;

            int maxBombs = Math.Max(1, DeathrunStateMachine.LocalMaxBombs);
            int availBombs = Math.Max(0, maxBombs - DeathrunStateMachine.LocalActiveBombs);
            int blastRange = DeathrunStateMachine.LocalBlastRange;
            bool asksvinEnabled = DeathrunBalanceConfig.Current.EnableAsksvinLavaRodeoMutator;

            float liveChiselCd = Mathf.Max(_spleefChiselCooldownSec, DeathrunStateMachine.LocalSpleefChiselCooldown);
            int chiselDeci = Mathf.CeilToInt(Mathf.Max(0f, liveChiselCd) * 10f);

            string potatoHolderName = mode == DeathrunGameMode.HotPotato ? ResolveHotPotatoHolderName() : string.Empty;
            bool potatoJukeReady = DeathrunStateMachine.LocalJukeCooldown <= 0.05f && _hotPotatoSmokeJukeReady;
            string actionKey = DeathrunConfig.GetActionKeyLabel();
            string secKey = DeathrunConfig.GetSecondaryKeyLabel();
            string useKey = DeathrunConfig.GetUseKeyLabel();

            if (mode == _cachedSubMode &&
                phase == _cachedSubPhase &&
                role == _cachedSubRole &&
                finale == _cachedSubFinale &&
                aliveCount == _cachedSubAlive &&
                localCheckpoint == _cachedSubCp &&
                lives == _cachedSubLives &&
                cfgLives == _cachedSubConfigLives &&
                basalt == _cachedSubBasalt &&
                pbDeltaDeci == _cachedSubPbDeltaDeci &&
                nails == _cachedSubNails &&
                pyrePct == _cachedSubPyrePct &&
                domeEnabled == _cachedSubDomeEnabled &&
                undeadClass == _cachedSubUndeadClass &&
                availBombs == _cachedSubAvailBombs &&
                maxBombs == _cachedSubMaxBombs &&
                blastRange == _cachedSubBlastRange &&
                asksvinEnabled == _cachedSubAsksvinEnabled &&
                chiselDeci == _cachedSubChiselDeci &&
                localIsPotatoHolder == _cachedSubPotatoHolder &&
                potatoJukeReady == _cachedSubPotatoJukeReady &&
                _hotPotatoCycleIndex == _cachedSubPotatoCycle &&
                string.Equals(actionKey, _cachedSubActionKey, StringComparison.Ordinal) &&
                string.Equals(secKey, _cachedSubSecKey, StringComparison.Ordinal) &&
                string.Equals(useKey, _cachedSubUseKey, StringComparison.Ordinal) &&
                string.Equals(potatoHolderName, _cachedSubPotatoHolderName, StringComparison.Ordinal) &&
                !string.IsNullOrEmpty(_cachedSubCueText))
            {
                return;
            }

            _cachedSubMode = mode;
            _cachedSubPhase = phase;
            _cachedSubRole = role;
            _cachedSubFinale = finale;
            _cachedSubAlive = aliveCount;
            _cachedSubCp = localCheckpoint;
            _cachedSubLives = lives;
            _cachedSubConfigLives = cfgLives;
            _cachedSubBasalt = basalt;
            _cachedSubPbDeltaDeci = pbDeltaDeci;
            _cachedSubNails = nails;
            _cachedSubPyrePct = pyrePct;
            _cachedSubDomeEnabled = domeEnabled;
            _cachedSubUndeadClass = undeadClass;
            _cachedSubAvailBombs = availBombs;
            _cachedSubMaxBombs = maxBombs;
            _cachedSubBlastRange = blastRange;
            _cachedSubAsksvinEnabled = asksvinEnabled;
            _cachedSubChiselDeci = chiselDeci;
            _cachedSubPotatoHolder = localIsPotatoHolder;
            _cachedSubPotatoHolderName = potatoHolderName;
            _cachedSubPotatoJukeReady = potatoJukeReady;
            _cachedSubPotatoCycle = _hotPotatoCycleIndex;
            _cachedSubActionKey = actionKey;
            _cachedSubSecKey = secKey;
            _cachedSubUseKey = useKey;

            // Surface DeathrunHudObjectiveHelper.FormatRoleObjectiveCue during Lobby, Prep, RoundEnd, and Spectator
            if (role == DeathrunRole.Spectator ||
                phase == DeathrunPhase.Lobby ||
                phase == DeathrunPhase.Prep ||
                phase == DeathrunPhase.RoundEnd)
            {
                _cachedSubCueText = DeathrunHudObjectiveHelper.FormatRoleObjectiveCue(mode, role, actionKey, secKey, useKey);
                return;
            }

            if (phase == DeathrunPhase.FinaleSelect)
            {
                bool includeAsksvin = DeathrunBalanceConfig.Current.EnableAsksvinSkyJoustFinale;
                _cachedSubCueText = includeAsksvin
                    ? "Vote 1v1 Valhalla Finale Arena • Keys [1]-[5]"
                    : "Vote 1v1 Valhalla Finale Arena • Keys [1]-[4]";
                return;
            }

            if (phase == DeathrunPhase.FinaleDuel)
            {
                _cachedSubCueText = DeathrunHudObjectiveHelper.FormatFinaleDuelCue(finale, aliveCount, useKey);
                return;
            }

            switch (mode)
            {
                case DeathrunGameMode.DraugrSiege:
                    if (role == DeathrunRole.Undead)
                    {
                        _cachedSubCueText = phase == DeathrunPhase.Extraction
                            ? $"Undead: {undeadClass} • Stop Extraction! • [{secKey}] Cycle Class"
                            : $"Undead: {undeadClass} • [{secKey}] Cycle Class • {aliveCount} Defenders Alive";
                    }
                    else if (phase == DeathrunPhase.Extraction)
                    {
                        _cachedSubCueText = $"Reach Valkyrie Beacon! • {nails} Nails • {aliveCount} Alive";
                    }
                    else if (domeEnabled)
                    {
                        _cachedSubCueText = $"{nails} Nails  •  Aegis Pyre {pyrePct}%  •  Fortify & Hold the Gate";
                    }
                    else
                    {
                        _cachedSubCueText = $"{nails} Nails  •  Aegis Pyre {pyrePct}%  •  Fortify & Hold the Gate  •  {aliveCount} Alive";
                    }
                    break;

                case DeathrunGameMode.RunicSpleef:
                {
                    string chiselLabel = chiselDeci <= 0
                        ? "Ready"
                        : string.Format(CultureInfo.InvariantCulture, "{0:0.0}s", chiselDeci * 0.1f);
                    _cachedSubCueText = $"Frost-Pick Chisel: {chiselLabel} • Basalt Save: {basalt}/1 • {aliveCount} Alive";
                    break;
                }

                case DeathrunGameMode.KnockbackDerby:
                    _cachedSubCueText = asksvinEnabled
                        ? $"[{actionKey}] MelonBombs {availBombs}/{maxBombs} (Rng {blastRange}) • [{secKey}] Basalt {basalt} • [{useKey}] Ride Asksvin"
                        : $"[{actionKey}] MelonBombs {availBombs}/{maxBombs} (Rng {blastRange}) • [{secKey}] Basalt {basalt} • {aliveCount} Alive";
                    break;

                case DeathrunGameMode.HotPotato:
                    if (localIsPotatoHolder)
                    {
                        _cachedSubCueText = $"[{actionKey}] Pass Cursed Core (4.2m) • +18% Sprint • Cycle #{_hotPotatoCycleIndex + 1}";
                    }
                    else
                    {
                        string jukeState = potatoJukeReady ? "Ready" : "Spent";
                        _cachedSubCueText = $"[{secKey}] Smoke Juke ({jukeState}) • Holder: {potatoHolderName} • {aliveCount} Alive";
                    }
                    break;

                default:
                    if (role == DeathrunRole.Loki)
                    {
                        _cachedSubCueText = $"Loki Catwalk • [{useKey}]/[{actionKey}] Fire Traps • {aliveCount} Runners Alive";
                    }
                    else
                    {
                        string lifeStr = cfgLives > 0 ? $"Lives {lives}" : "1-Life";
                        if (pbDeltaDeci != int.MinValue)
                        {
                            float delta = pbDeltaDeci * 0.1f;
                            string deltaStr = delta <= 0f
                                ? string.Format(CultureInfo.InvariantCulture, "-{0:0.0}s", Mathf.Abs(delta))
                                : string.Format(CultureInfo.InvariantCulture, "+{0:0.0}s", delta);
                            _cachedSubCueText = $"CP {localCheckpoint} • {lifeStr} • [{actionKey}] Grapple • [{secKey}] Basalt {basalt} • PB {deltaStr}";
                        }
                        else
                        {
                            _cachedSubCueText = $"CP {localCheckpoint} • {lifeStr} • [{actionKey}] Grapple • [{secKey}] Basalt {basalt} • {aliveCount} Alive";
                        }
                    }
                    break;
            }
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
            float scaleBoost = t < 0.20f ? Mathf.Lerp(1.18f, 1.0f, t / 0.20f) : 1.0f;

            float w = 290f * scaleBoost;
            float h = 42f * scaleBoost;
            Rect rect = new Rect((vw - w) * 0.5f, (vh * 0.28f) - (h * 0.5f), w, h);

            Color prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);
            if (_bannerOakTex != null)
            {
                GUI.DrawTexture(rect, _bannerOakTex);
            }
            if (_goldLineTex != null)
            {
                GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, 1.5f), _goldLineTex);
                GUI.DrawTexture(new Rect(rect.x, rect.yMax - 1.5f, rect.width, 1.5f), _goldLineTex);
            }
            DeathrunIconAtlas.DrawIcon(new Rect(rect.x + 12f, rect.y + 7f, 28f, 28f), DeathrunIconAtlas.KeyPowerupBasalt);
            DrawShadowedLabel(
                new Rect(rect.x + 42f, rect.y, rect.width - 50f, rect.height),
                "CLUTCH SAVE!",
                _clutchSaveStyle,
                _clutchShadowStyle);
            GUI.color = prev;
        }

        private static void DrawPbSplitToast(float vw)
        {
            float w = 320f;
            float h = 24f;
            Rect rect = new Rect((vw - w) * 0.5f, SplitToastY, w, h);
            GUIStyle style = DeathrunGhostController.ActiveSplitIsAhead
                ? _splitAheadStyle
                : _splitBehindStyle;
            DrawShadowedLabel(rect, DeathrunGhostController.ActiveSplitBadgeText, style, _splitShadowStyle);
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
            float liftPx = KillcamLiftPx + BottomKeyHintsClearanceLiftPx;
            Rect rect = new Rect((vw - w) * 0.5f, vh - h - liftPx, w, h);
            DrawWeatheredPanelFrame(rect, _killcamBoxTex);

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

        /// <summary>
        /// Draws the active context action hint (e.g. "[L] FROST-PICK CHISEL | [;] BASALT SAVE")
        /// in a clean, unobtrusive dark-oak &amp; hammered-gold framed bottom action bar right above
        /// the bottom keybind strip — NEVER floating in the dead center of the viewport.
        /// </summary>
        private static void DrawReticleHint(float vw, float vh)
        {
            if (string.IsNullOrEmpty(_reticleHintText))
            {
                return;
            }

            bool hasIcon = !string.IsNullOrEmpty(_reticleTrapIconKey);
            float w = Mathf.Clamp((_reticleHintText.Length * 7.6f) + (hasIcon ? 44f : 24f), 210f, Mathf.Min(520f, vw - 60f));
            float h = 26f;
            float liftPx = BottomActionBarLiftPx + BottomKeyHintsClearanceLiftPx;
            Rect rect = new Rect((vw - w) * 0.5f, vh - liftPx, w, h);

            if (_bannerOakTex != null)
            {
                GUI.DrawTexture(rect, _bannerOakTex);
            }
            if (_goldLineTex != null)
            {
                GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, 1.0f), _goldLineTex);
                GUI.DrawTexture(new Rect(rect.x, rect.yMax - 1.0f, rect.width, 1.0f), _goldLineTex);
            }

            GUIStyle fg = _reticleHighlighted ? _reticleHotStyle : _reticleStyle;
            GUIStyle shadow = _reticleHighlighted ? _reticleHotShadowStyle : _reticleShadowStyle;
            if (hasIcon)
            {
                DeathrunIconAtlas.DrawIcon(new Rect(rect.x + 8f, rect.y + 3f, 20f, 20f), _reticleTrapIconKey);
                DrawShadowedLabel(
                    new Rect(rect.x + 32f, rect.y, rect.width - 38f, rect.height),
                    _reticleHintText,
                    fg,
                    shadow);
            }
            else
            {
                DrawShadowedLabel(rect, _reticleHintText, fg, shadow);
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
            string secKey = DeathrunConfig.SecondaryKey != null
                ? FormatKeyCode(DeathrunConfig.SecondaryKey.Value)
                : ";";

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
                        ? $"Freecam [RMB] / Orbit: {target} [LMB or {secKey}]  •  WASD/Shift/Space/Ctrl"
                        : $"Freecam [RMB] / Orbit: {target} [LMB or {secKey}]";
                }
                else
                {
                    _cachedSpecBannerText = $"SPECTATING: {target}  •  Press [{secKey}] to cycle target";
                }
            }

            float w = Mathf.Min(640f, vw - 40f);
            float h = 26f;
            float liftPx = SpectatorLiftPx + BottomKeyHintsClearanceLiftPx;
            Rect rect = new Rect((vw - w) * 0.5f, vh - liftPx, w, h);
            DrawShadowedLabel(rect, _cachedSpecBannerText, _spectatorStyle, _spectatorShadowStyle);
        }

        private static void DrawHotkeyStrip(float vw, float vh)
        {
            KeyCode menu = DeathrunConfig.MenuKey != null ? DeathrunConfig.MenuKey.Value : KeyCode.F8;
            KeyCode score = DeathrunConfig.ScoreboardKey != null ? DeathrunConfig.ScoreboardKey.Value : KeyCode.F9;
            KeyCode action = DeathrunConfig.ActionKey != null ? DeathrunConfig.ActionKey.Value : KeyCode.L;
            KeyCode secondary = DeathrunConfig.SecondaryKey != null ? DeathrunConfig.SecondaryKey.Value : KeyCode.Semicolon;

            DeathrunGameMode mode = DeathrunStateMachine.CurrentMode;
            DeathrunPhase phase = DeathrunStateMachine.CurrentPhase;
            DeathrunRole role = DeathrunStateMachine.LocalRole;
            bool hasActionPill = !string.IsNullOrEmpty(_reticleHintText) && !DeathrunKillcamController.IsKillcamActive;
            bool domeEnabled = DeathrunBalanceConfig.Current.EnableSiegeShieldGeneratorDome;
            bool localIsPotatoHolder = mode == DeathrunGameMode.HotPotato &&
                                       (_hotPotatoLocalIsHolder || DeathrunStateMachine.IsLocalHotPotatoHolder);

            string useStr = DeathrunConfig.GetUseKeyLabel();
            if (menu != _cachedMenuKey ||
                score != _cachedScoreKey ||
                action != _cachedActionKey ||
                secondary != _cachedSecondaryKey ||
                !string.Equals(useStr, _cachedHotkeyUseKey, StringComparison.Ordinal) ||
                mode != _cachedHotkeyMode ||
                phase != _cachedHotkeyPhase ||
                role != _cachedHotkeyRole ||
                hasActionPill != _cachedHotkeyHasActionPill ||
                domeEnabled != _cachedHotkeyDomeEnabled ||
                localIsPotatoHolder != _cachedHotkeyPotatoHolder ||
                string.IsNullOrEmpty(_cachedHotkeyStripText))
            {
                _cachedMenuKey = menu;
                _cachedScoreKey = score;
                _cachedActionKey = action;
                _cachedSecondaryKey = secondary;
                _cachedHotkeyUseKey = useStr;
                _cachedHotkeyMode = mode;
                _cachedHotkeyPhase = phase;
                _cachedHotkeyRole = role;
                _cachedHotkeyHasActionPill = hasActionPill;
                _cachedHotkeyDomeEnabled = domeEnabled;
                _cachedHotkeyPotatoHolder = localIsPotatoHolder;

                string menuStr = FormatKeyCode(menu);
                string scoreStr = FormatKeyCode(score);
                string actionStr = FormatKeyCode(action);
                string secStr = FormatKeyCode(secondary);

                if (hasActionPill ||
                    role == DeathrunRole.Spectator ||
                    phase == DeathrunPhase.Lobby ||
                    phase == DeathrunPhase.Prep ||
                    phase == DeathrunPhase.RoundEnd)
                {
                    _cachedHotkeyStripText = $"[{menuStr}] Menu  •  [{scoreStr}] Standings";
                }
                else
                {
                    switch (mode)
                    {
                        case DeathrunGameMode.DraugrSiege:
                            if (role == DeathrunRole.Undead)
                            {
                                _cachedHotkeyStripText = $"[{secStr}] Cycle Undead  •  [{menuStr}] Menu  •  [{scoreStr}] Standings";
                            }
                            else if (phase == DeathrunPhase.Extraction)
                            {
                                _cachedHotkeyStripText = $"[{actionStr}] Repair Palisade  •  [{useStr}] Extract  •  [{menuStr}] Menu";
                            }
                            else if (domeEnabled)
                            {
                                _cachedHotkeyStripText = $"[{actionStr}] Repair Palisade  •  [{useStr}] Hearth Dome  •  [{menuStr}] Menu";
                            }
                            else
                            {
                                _cachedHotkeyStripText = $"[{actionStr}] Repair Palisade  •  [{menuStr}] Menu  •  [{scoreStr}] Standings";
                            }
                            break;

                        case DeathrunGameMode.RunicSpleef:
                            _cachedHotkeyStripText = $"[{actionStr}] Frost-Pick Chisel  •  [{secStr}] Basalt Save  •  [{menuStr}] Menu";
                            break;

                        case DeathrunGameMode.KnockbackDerby:
                            _cachedHotkeyStripText = $"[{actionStr}] MelonBomb  •  [{secStr}] Basalt Save  •  [{menuStr}] Menu";
                            break;

                        case DeathrunGameMode.HotPotato:
                            _cachedHotkeyStripText = localIsPotatoHolder
                                ? $"[{actionStr}] Pass Core  •  [{menuStr}] Menu  •  [{scoreStr}] Standings"
                                : $"[{secStr}] Smoke Juke  •  [{menuStr}] Menu  •  [{scoreStr}] Standings";
                            break;

                        default:
                            _cachedHotkeyStripText = role == DeathrunRole.Loki
                                ? $"[{useStr}]/[{actionStr}] Fire Trap  •  [{menuStr}] Menu  •  [{scoreStr}] Standings"
                                : $"[{actionStr}] Grapple  •  [{secStr}] Basalt Save  •  [{menuStr}] Menu";
                            break;
                    }
                }
            }

            float w = Mathf.Clamp((_cachedHotkeyStripText.Length * 6.9f) + 32f, 210f, Mathf.Min(560f, vw - 40f));
            float h = 24f;
            float liftPx = BottomHotkeyLiftPx + BottomKeyHintsClearanceLiftPx;
            Rect rect = new Rect((vw - w) * 0.5f, vh - liftPx, w, h);

            if (_footerOakTex != null)
            {
                GUI.DrawTexture(rect, _footerOakTex);
            }
            if (_bronzeLineTex != null)
            {
                GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, 1.0f), _bronzeLineTex);
                GUI.DrawTexture(new Rect(rect.x, rect.yMax - 1.0f, rect.width, 1.0f), _bronzeLineTex);
                GUI.DrawTexture(new Rect(rect.x, rect.y, 1.0f, rect.height), _bronzeLineTex);
                GUI.DrawTexture(new Rect(rect.xMax - 1.0f, rect.y, 1.0f, rect.height), _bronzeLineTex);
            }

            DrawShadowedLabel(rect, _cachedHotkeyStripText, _hotkeyStripStyle, _hotkeyShadowStyle);
        }

        private static void DrawTransientBanner(float vw)
        {
            float w = Mathf.Min(640f, vw - 40f);
            float h = 40f;
            Rect rect = new Rect((vw - w) * 0.5f, TransientBannerY, w, h);

            if (_bannerOakTex != null)
            {
                GUI.DrawTexture(rect, _bannerOakTex);
            }
            if (_goldLineTex != null)
            {
                GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, 1.5f), _goldLineTex);
                GUI.DrawTexture(new Rect(rect.x, rect.yMax - 1.5f, rect.width, 1.5f), _goldLineTex);
            }

            DrawShadowedLabel(rect, _transientBannerText, _bannerTextStyle, _bannerShadowStyle);
        }

        private static float DrawScoreboardOverlay(bool reserveRoomForAwards, float vw, float vh)
        {
            DeathrunGameMode mode = DeathrunStateMachine.CurrentMode;
            List<PlayerRecord> list = DeathrunStateMachine.CachedScoreboard;
            SyncCachedScoreboardRows(list, mode);

            float w = Mathf.Min(700f, vw - 40f);
            float maxH = reserveRoomForAwards
                ? Mathf.Min(330f, vh - 260f)
                : Mathf.Min(420f, vh - 120f);
            float desiredH = 92f + (Math.Max(1, CachedScoreRows.Count) * 24f);
            float h = Mathf.Clamp(desiredH, 148f, Mathf.Max(148f, maxH));
            float topY = reserveRoomForAwards
                ? Mathf.Max(90f, (vh - h - 180f) * 0.5f)
                : (vh - h) * 0.5f;

            Rect rect = new Rect((vw - w) * 0.5f, topY, w, h);
            DrawWeatheredPanelFrame(rect, _panelTex);

            string course = DeathrunStateMachine.ActiveCourseName ?? string.Empty;
            if (mode != _cachedScoreMode || !string.Equals(course, _cachedScoreCourse, StringComparison.Ordinal))
            {
                _cachedScoreMode = mode;
                _cachedScoreCourse = course;
                string formattedCourse = FormatCourseDisplayName(course);
                _cachedScoreHeaderText = $"VALHEIM DEATHRUN SCOREBOARD — {FormatModeDisplayName(mode)} ({formattedCourse})";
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

            for (int i = 0; i < CachedScoreRows.Count; i++)
            {
                CachedScoreboardRow row = CachedScoreRows[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label(row.NameText, _scoreRowStyle, OptWidth190);
                GUILayout.Label(row.RoleText, _scoreRowStyle, OptWidth95);
                GUILayout.Label(row.StatusText, _scoreRowStyle, OptWidth95);
                GUILayout.Label(row.ModeStatText, _scoreRowStyle, OptWidth120);
                GUILayout.Label(row.WinsText, _scoreRowStyle, OptWidth55);
                GUILayout.Label(row.BestRunText, _scoreRowStyle, OptWidth95);
                GUILayout.EndHorizontal();
            }

            GUILayout.EndArea();
            return rect.yMax;
        }

        private static void SyncCachedScoreboardRows(List<PlayerRecord> list, DeathrunGameMode mode)
        {
            if (list == null || list.Count == 0)
            {
                CachedScoreRows.Clear();
                return;
            }

            while (CachedScoreRows.Count > list.Count)
            {
                CachedScoreRows.RemoveAt(CachedScoreRows.Count - 1);
            }

            for (int i = 0; i < list.Count; i++)
            {
                PlayerRecord r = list[i];
                if (i < CachedScoreRows.Count)
                {
                    CachedScoreboardRow existing = CachedScoreRows[i];
                    if (existing.Mode == mode &&
                        existing.IsBot == r.IsBot &&
                        existing.Role == r.Role &&
                        existing.IsAlive == r.IsAlive &&
                        existing.Extracted == r.Extracted &&
                        existing.UndeadClass == r.SelectedUndeadClass &&
                        existing.NailsRemaining == r.NailsRemaining &&
                        existing.MaxBombs == r.MaxBombs &&
                        existing.BlastRange == r.BlastRange &&
                        existing.BasaltCharges == r.BasaltCharges &&
                        existing.CheckpointIndex == r.CheckpointIndex &&
                        existing.LivesRemaining == r.LivesRemaining &&
                        existing.RoundsWon == r.RoundsWon &&
                        Mathf.Approximately(existing.BestRunTimeSec, r.BestRunTimeSec) &&
                        string.Equals(existing.RawDisplayName, r.DisplayName, StringComparison.Ordinal))
                    {
                        continue;
                    }
                }

                string name = string.IsNullOrEmpty(r.DisplayName) ? (r.IsBot ? "Ulfgar" : string.Empty) : r.DisplayName;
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

                var updated = new CachedScoreboardRow
                {
                    RawDisplayName = r.DisplayName,
                    IsBot = r.IsBot,
                    Role = r.Role,
                    IsAlive = r.IsAlive,
                    Extracted = r.Extracted,
                    UndeadClass = r.SelectedUndeadClass,
                    NailsRemaining = r.NailsRemaining,
                    MaxBombs = r.MaxBombs,
                    BlastRange = r.BlastRange,
                    BasaltCharges = r.BasaltCharges,
                    CheckpointIndex = r.CheckpointIndex,
                    LivesRemaining = r.LivesRemaining,
                    RoundsWon = r.RoundsWon,
                    BestRunTimeSec = r.BestRunTimeSec,
                    Mode = mode,
                    NameText = name,
                    RoleText = r.Role.ToString(),
                    StatusText = status,
                    ModeStatText = modeStat,
                    WinsText = r.RoundsWon.ToString(CultureInfo.InvariantCulture),
                    BestRunText = r.BestRunTimeSec > 0f ? FormatSplitTime(r.BestRunTimeSec) : "--"
                };

                if (i < CachedScoreRows.Count)
                {
                    CachedScoreRows[i] = updated;
                }
                else
                {
                    CachedScoreRows.Add(updated);
                }
            }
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
            DrawWeatheredPanelFrame(rect, _awardsBoxTex);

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

        private static void DrawShadowedLabel(Rect rect, string text, GUIStyle fgStyle, GUIStyle shadowStyle)
        {
            // Dual-offset crisp drop shadow guarantees readability over snow, bright sky, and dark night
            GUI.Label(new Rect(rect.x + 1.5f, rect.y + 1.5f, rect.width, rect.height), text, shadowStyle);
            GUI.Label(new Rect(rect.x - 0.75f, rect.y + 1.0f, rect.width, rect.height), text, shadowStyle);
            GUI.Label(rect, text, fgStyle);
        }

        private static void DrawWeatheredPanelFrame(Rect rect, Texture2D fillTex)
        {
            if (_deepOakTex != null)
            {
                GUI.DrawTexture(new Rect(rect.x - 2f, rect.y - 2f, rect.width + 4f, rect.height + 4f), _deepOakTex);
            }
            if (_goldLineTex != null)
            {
                GUI.DrawTexture(new Rect(rect.x - 1f, rect.y - 1f, rect.width + 2f, rect.height + 2f), _goldLineTex);
            }
            if (fillTex != null)
            {
                GUI.DrawTexture(rect, fillTex);
            }
            else if (_panelStyle != null)
            {
                GUI.Box(rect, GUIContent.none, _panelStyle);
            }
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
            _cachedHeaderMode = (DeathrunGameMode)(-1);
            _cachedHeaderPhase = (DeathrunPhase)(-1);
            _cachedHeaderFinale = (DeathrunFinaleMode)(-1);
            _cachedHeaderWave = -1;
            _cachedHeaderRemSec = -1;
            _cachedHeaderElapsedSec = -1;
            _cachedHeaderFreeRun = false;
            _cachedHeaderUrgent = false;
            _cachedHeaderSpleefIntact = -1;
            _cachedHeaderPotatoHolder = false;
            _cachedHeaderPotatoFuseDeci = -1;
            _cachedHeaderText = string.Empty;

            _cachedSubMode = (DeathrunGameMode)(-1);
            _cachedSubPhase = (DeathrunPhase)(-1);
            _cachedSubRole = (DeathrunRole)(-1);
            _cachedSubFinale = (DeathrunFinaleMode)(-1);
            _cachedSubAlive = -1;
            _cachedSubCp = -1;
            _cachedSubLives = -1;
            _cachedSubConfigLives = -1;
            _cachedSubBasalt = -1;
            _cachedSubPbDeltaDeci = int.MinValue;
            _cachedSubNails = -1;
            _cachedSubPyrePct = -1;
            _cachedSubDomeEnabled = false;
            _cachedSubUndeadClass = (UndeadClass)(-1);
            _cachedSubAvailBombs = -1;
            _cachedSubMaxBombs = -1;
            _cachedSubBlastRange = -1;
            _cachedSubAsksvinEnabled = false;
            _cachedSubChiselDeci = -1;
            _cachedSubPotatoHolder = false;
            _cachedSubPotatoHolderName = string.Empty;
            _cachedSubPotatoJukeReady = false;
            _cachedSubPotatoCycle = -1;
            _cachedSubActionKey = string.Empty;
            _cachedSubSecKey = string.Empty;
            _cachedSubUseKey = string.Empty;
            _cachedSubCueText = string.Empty;

            _cachedSpecCamActive = false;
            _cachedSpecFreecam = false;
            _cachedSpecTarget = string.Empty;
            _cachedSpecKey = string.Empty;
            _cachedSpecBannerText = string.Empty;

            _cachedMenuKey = KeyCode.None;
            _cachedScoreKey = KeyCode.None;
            _cachedActionKey = KeyCode.None;
            _cachedSecondaryKey = KeyCode.None;
            _cachedHotkeyUseKey = string.Empty;
            _cachedHotkeyMode = (DeathrunGameMode)(-1);
            _cachedHotkeyPhase = (DeathrunPhase)(-1);
            _cachedHotkeyRole = (DeathrunRole)(-1);
            _cachedHotkeyHasActionPill = false;
            _cachedHotkeyDomeEnabled = false;
            _cachedHotkeyPotatoHolder = false;
            _cachedHotkeyStripText = string.Empty;

            _cachedScoreMode = (DeathrunGameMode)(-1);
            _cachedScoreCourse = string.Empty;
            _cachedScoreHeaderText = string.Empty;
            CachedScoreRows.Clear();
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

        private static string FormatFinaleShortName(DeathrunFinaleMode mode)
        {
            switch (mode)
            {
                case DeathrunFinaleMode.CrowbarShoveBridge:
                    return "CROWBAR BRIDGE";
                case DeathrunFinaleMode.CatapultBasketDuel:
                    return "CATAPULT DUEL";
                case DeathrunFinaleMode.InstagibArbalest:
                    return "INSTAGIB ARBALEST";
                case DeathrunFinaleMode.VikingKnifePit:
                    return "VIKING KNIFE PIT";
                case DeathrunFinaleMode.AsksvinSkyJoust:
                    return "ASKSVIN SKY JOUST";
                default:
                    return mode.ToString().ToUpperInvariant();
            }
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
            if (_stylesReady && _panelStyle != null)
            {
                return;
            }

            _panelTex = MakeSolidTexture(ColDarkOak);
            _deepOakTex = MakeSolidTexture(ColDeepOak);
            _goldLineTex = MakeSolidTexture(ColHammeredGold);
            _bannerOakTex = MakeSolidTexture(ColBannerOak);
            _headerScrimTex = MakeSolidTexture(ColHeaderScrim);
            _footerOakTex = MakeSolidTexture(ColFooterOak);
            _bronzeLineTex = MakeSolidTexture(ColWarmBronze);
            _vignetteTex = MakeSolidTexture(Color.white);
            _killcamBoxTex = MakeSolidTexture(new Color(0.16f, 0.06f, 0.04f, 0.94f));
            _awardsBoxTex = MakeSolidTexture(new Color(0.11f, 0.075f, 0.048f, 0.95f));
            _whiteTex = MakeSolidTexture(Color.white);

            _panelStyle = new GUIStyle(GUI.skin.box) { normal = { background = _panelTex } };

            _headerGoldStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColValheimGold }
            };
            _headerUrgentStyle = new GUIStyle(_headerGoldStyle)
            {
                normal = { textColor = ColUrgentAmber }
            };
            _headerShadowStyle = new GUIStyle(_headerGoldStyle)
            {
                normal = { textColor = ColDropShadow }
            };

            _subCueStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColWarmParchment }
            };
            _subCueUrgentStyle = new GUIStyle(_subCueStyle)
            {
                normal = { textColor = ColValheimGold }
            };
            _subCueShadowStyle = new GUIStyle(_subCueStyle)
            {
                normal = { textColor = ColDropShadow }
            };

            _splitAheadStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColPbAhead }
            };
            _splitBehindStyle = new GUIStyle(_splitAheadStyle)
            {
                normal = { textColor = ColPbBehind }
            };
            _splitShadowStyle = new GUIStyle(_splitAheadStyle)
            {
                normal = { textColor = ColDropShadow }
            };

            _reticleStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColWarmParchment }
            };
            _reticleHotStyle = new GUIStyle(_reticleStyle)
            {
                fontSize = 13,
                normal = { textColor = ColValheimGold }
            };
            _reticleShadowStyle = new GUIStyle(_reticleStyle)
            {
                normal = { textColor = ColDropShadow }
            };
            _reticleHotShadowStyle = new GUIStyle(_reticleHotStyle)
            {
                normal = { textColor = ColDropShadow }
            };

            _bannerTextStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColValheimGold }
            };
            _bannerShadowStyle = new GUIStyle(_bannerTextStyle)
            {
                normal = { textColor = ColDropShadow }
            };

            _spectatorStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColValheimGold }
            };
            _spectatorShadowStyle = new GUIStyle(_spectatorStyle)
            {
                normal = { textColor = ColDropShadow }
            };

            _hotkeyStripStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(ColWarmParchment.r, ColWarmParchment.g, ColWarmParchment.b, 0.94f) }
            };
            _hotkeyShadowStyle = new GUIStyle(_hotkeyStripStyle)
            {
                normal = { textColor = ColDropShadow }
            };

            _clutchSaveStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColValheimGold }
            };
            _clutchShadowStyle = new GUIStyle(_clutchSaveStyle)
            {
                normal = { textColor = ColDropShadow }
            };

            _scoreHeaderStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColValheimGold }
            };
            _scoreRowStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                normal = { textColor = ColLightParchment }
            };

            _killcamCauseStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColUrgentAmber }
            };
            _killcamKillerStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColValheimGold }
            };
            _killcamHintStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 11,
                normal = { textColor = ColMutedParchment }
            };

            _awardsHeaderStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColValheimGold }
            };
            _awardsSummaryStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColWarmParchment }
            };
            _awardsTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColHammeredGold }
            };
            _awardsWinnerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColLightParchment }
            };
            _awardsMetricStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                normal = { textColor = ColMutedParchment }
            };

            _stylesReady = true;
        }

        private static Texture2D MakeSolidTexture(Color color)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }

        private static void DestroyTexture(ref Texture2D tex)
        {
            if (tex != null)
            {
                UnityEngine.Object.Destroy(tex);
                tex = null;
            }
        }

        [HarmonyPatch(typeof(KeyHints), nameof(KeyHints.UpdateHints))]
        private static class KeyHintsSuppressPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(KeyHints __instance)
            {
                if (GUIManager.IsHeadless() || !DeathrunStateMachine.IsMatchActive)
                {
                    return true;
                }

                __instance?.DisableAll();
                return false;
            }
        }
    }
}
