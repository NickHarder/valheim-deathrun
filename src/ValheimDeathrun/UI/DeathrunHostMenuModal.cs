using System;
using System.Collections.Generic;
using System.Globalization;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Arena;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using ValheimDeathrun.Match;

namespace ValheimDeathrun.UI
{
    /// <summary>
    /// [F8] 3-tab ValheimDeathrun Host Control &amp; Live Balance Studio modal.
    /// Styled in High-Contrast Obsidian-Oak (#0D0906 @ 0.985f) + #16100B card wells (#A67C37 bronze border)
    /// + 2px #FFE082 bright gold outer border + #FFFDF7 warm-white text + #EADBC0 subtext
    /// + saturated #C9831A / #1B733E / #962424 buttons with bold #FFFFFF text + dark #14110E disabled.
    /// Tab 1: Match Setup (Mode, Dynamic Course Picker for built-in &amp; custom courses,
    ///        Capture Nearby Course zero-JSON builder row, Checkpoint Lives, AI Bots, Start/Practice/Stop + Mutex banner).
    /// Tab 2: Live Balance Studio (Profiles + categorized steppers + Valheim 1.0 Twists &amp; Polish toggles with live DR_BalanceSync).
    /// Tab 3: Per-Course Speedrun PB Leaderboards, Standings &amp; 4-Hotkey Reference.
    /// Guarded behind !GUIManager.IsHeadless().
    /// </summary>
    public static class DeathrunHostMenuModal
    {
        // High-Contrast Obsidian-Oak palette
        private static readonly Color ColObsidianPanel = new Color(0.051f, 0.035f, 0.024f, 0.985f);    // #0D0906 @ 0.985f
        private static readonly Color ColCardWell = new Color(0.086f, 0.063f, 0.043f, 0.985f);         // #16100B
        private static readonly Color ColBronzeBorder = new Color(0.651f, 0.486f, 0.216f, 1.00f);      // #A67C37
        private static readonly Color ColBrightGold = new Color(1.000f, 0.878f, 0.510f, 1.00f);        // #FFE082
        private static readonly Color ColWarmWhite = new Color(1.000f, 0.992f, 0.969f, 1.00f);         // #FFFDF7
        private static readonly Color ColSubtext = new Color(0.918f, 0.859f, 0.753f, 1.00f);           // #EADBC0
        private static readonly Color ColButtonOak = new Color(0.137f, 0.102f, 0.071f, 0.98f);         // #231A12
        private static readonly Color ColButtonOakHover = new Color(0.200f, 0.145f, 0.094f, 1.00f);    // #332518
        private static readonly Color ColAmberFill = new Color(0.788f, 0.514f, 0.102f, 1.00f);         // #C9831A
        private static readonly Color ColAmberHover = new Color(0.875f, 0.588f, 0.149f, 1.00f);        // #DF9626
        private static readonly Color ColGreenFill = new Color(0.106f, 0.451f, 0.243f, 1.00f);         // #1B733E
        private static readonly Color ColGreenHover = new Color(0.137f, 0.561f, 0.306f, 1.00f);        // #238F4E
        private static readonly Color ColDangerFill = new Color(0.588f, 0.141f, 0.141f, 1.00f);        // #962424
        private static readonly Color ColDangerHover = new Color(0.702f, 0.176f, 0.176f, 1.00f);       // #B32D2D
        private static readonly Color ColDisabledFill = new Color(0.078f, 0.067f, 0.055f, 0.98f);      // #14110E
        private static readonly Color ColDisabledBorder = new Color(0.320f, 0.245f, 0.130f, 0.80f);
        private static readonly Color ColDisabledText = new Color(0.560f, 0.510f, 0.440f, 0.92f);
        private static readonly Color ColFieldOak = new Color(0.051f, 0.035f, 0.024f, 1.00f);          // #0D0906
        private static readonly Color ColDropShadow = new Color(0.020f, 0.012f, 0.008f, 0.96f);
        private static readonly Color ColStatusOk = new Color(0.560f, 0.940f, 0.640f, 1.00f);
        private static readonly Color ColStatusWarn = new Color(1.000f, 0.540f, 0.420f, 1.00f);

        private static readonly string[] BuiltInGauntletCourses =
        {
            "BifrostRun",
            "AshlandsForgeRun",
            "DeepNorthGlacierRun",
            "MistlandsSpireRun",
            "SunkenCryptRun"
        };

        private static readonly string[] BuiltInSiegeCourses =
        {
            "MeadhallHoldout",
            "AshlandsCharredBastion",
            "MistlandsDvergrKeep",
            "DeepNorthFrosthold",
            DeathrunGroundedMath.OpenWorldSiegeCourseName,
            DeathrunGroundedMath.OpenWorldRealVillageCourseName
        };

        private static readonly string[] PlacementModeOptions =
        {
            DeathrunGroundedMath.PlacementModeGrounded,
            DeathrunGroundedMath.PlacementModeOpenWorld,
            DeathrunGroundedMath.PlacementModeSkyFallback
        };

        private static readonly string[] BuiltInDerbyCourses =
        {
            "GlacierDerbyGrid",
            "AshlandsMagmaDonut",
            "BifrostIslandPads",
            "DeepNorthShatterRink"
        };

        private static readonly string[] CaptureModeTokens =
        {
            "gauntlet",
            "siege",
            "derby"
        };

        private static readonly string[] TabTitles =
        {
            "1. Match Setup",
            "2. Live Balance Studio",
            "3. Leaderboards & Controls",
            "4. Quick-Start Guide"
        };

        private const float VenueReadinessRefreshIntervalSec = 2.0f;

        // Cached static GUILayoutOption[] to eliminate per-frame array allocations in OnGUI (PERF #7)
        private static readonly GUILayoutOption[] OptExpandWidth = { GUILayout.ExpandWidth(true) };
        private static readonly GUILayoutOption[] OptExpandHeight = { GUILayout.ExpandHeight(true) };
        private static readonly GUILayoutOption[] OptExpandWidthH28 = { GUILayout.ExpandWidth(true), GUILayout.Height(28f) };
        private static readonly GUILayoutOption[] OptExpandWidthH34 = { GUILayout.ExpandWidth(true), GUILayout.Height(34f) };
        private static readonly GUILayoutOption[] OptExpandWidthH2 = { GUILayout.ExpandWidth(true), GUILayout.Height(2f) };
        private static readonly GUILayoutOption[] OptH24 = { GUILayout.Height(24f) };
        private static readonly GUILayoutOption[] OptH26 = { GUILayout.Height(26f) };
        private static readonly GUILayoutOption[] OptH28 = { GUILayout.Height(28f) };
        private static readonly GUILayoutOption[] OptH30 = { GUILayout.Height(30f) };
        private static readonly GUILayoutOption[] OptH36 = { GUILayout.Height(36f) };
        private static readonly GUILayoutOption[] OptW36 = { GUILayout.Width(36f) };
        private static readonly GUILayoutOption[] OptW38 = { GUILayout.Width(38f) };
        private static readonly GUILayoutOption[] OptW44 = { GUILayout.Width(44f) };
        private static readonly GUILayoutOption[] OptW48 = { GUILayout.Width(48f) };
        private static readonly GUILayoutOption[] OptW68 = { GUILayout.Width(68f) };
        private static readonly GUILayoutOption[] OptW86 = { GUILayout.Width(86f) };
        private static readonly GUILayoutOption[] OptW100 = { GUILayout.Width(100f) };
        private static readonly GUILayoutOption[] OptW105 = { GUILayout.Width(105f) };
        private static readonly GUILayoutOption[] OptW110 = { GUILayout.Width(110f) };
        private static readonly GUILayoutOption[] OptW180 = { GUILayout.Width(180f) };
        private static readonly GUILayoutOption[] OptW185 = { GUILayout.Width(185f) };
        private static readonly GUILayoutOption[] OptW240 = { GUILayout.Width(240f) };
        private static readonly GUILayoutOption[] OptW122H26 = { GUILayout.Width(122f), GUILayout.Height(26f) };
        private static readonly GUILayoutOption[] OptW105H22 = { GUILayout.Width(105f), GUILayout.Height(22f) };
        private static readonly GUILayoutOption[] OptW74H24 = { GUILayout.Width(74f), GUILayout.Height(24f) };
        private static readonly GUILayoutOption[] OptW105H26 = { GUILayout.Width(105f), GUILayout.Height(26f) };
        private static readonly GUILayoutOption[] OptW205H26 = { GUILayout.Width(205f), GUILayout.Height(26f) };
        private static readonly GUILayoutOption[] OptW210H36 = { GUILayout.Width(210f), GUILayout.Height(36f) };

        private static bool _isBlockingInput;
        private static int _activeTab;
        private static DeathrunGameMode _selectedMode = DeathrunGameMode.LokisGauntlet;
        private static string _selectedCourse = "BifrostRun";
        private static string _leaderboardCourse = "BifrostRun";
        private static int _selectedBotCount = 3;
        private static string _profileNameInput = "PartyCustom";
        private static string _captureCourseName = "MyCustomCourse";
        private static int _captureModeIndex;
        private static string _statusFeedback = string.Empty;
        private static Vector2 _setupScroll;
        private static Vector2 _balanceScroll;
        private static Vector2 _leaderboardScroll;
        private static Vector2 _guideScroll;

        // 2.0s throttled live venue readiness cache (zero per-frame scans in OnGUI)
        private static float _lastVenueReadinessRefreshTime = -999f;
        private static string _cachedVenueBiome = "Unknown";
        private static float _cachedVenueElevationY;
        private static bool _cachedVenueWardClear = true;
        private static string _cachedVenueVillageName = string.Empty;
        private static float _cachedVenueVillageDist = -1f;
        private static string _cachedVenuePlacementMode = string.Empty;
        private static string _cachedVenueReadinessLine = string.Empty;

        private static readonly List<string> DiscoveredCourses = new List<string>(16);
        private static readonly Dictionary<string, DeathrunGameMode> DiscoveredCourseModes =
            new Dictionary<string, DeathrunGameMode>(StringComparer.OrdinalIgnoreCase);

        private static GUIStyle _windowStyle;
        private static GUIStyle _sectionStyle;
        private static GUIStyle _headerStyle;
        private static GUIStyle _headerShadowStyle;
        private static GUIStyle _subHeaderStyle;
        private static GUIStyle _bodyLabelStyle;
        private static GUIStyle _oakButtonStyle;
        private static GUIStyle _tabButtonStyle;
        private static GUIStyle _tabActiveStyle;
        private static GUIStyle _startBtnStyle;
        private static GUIStyle _primaryBtnStyle;
        private static GUIStyle _dangerBtnStyle;
        private static GUIStyle _disabledBtnStyle;
        private static GUIStyle _toggleStyle;
        private static GUIStyle _textFieldStyle;
        private static GUIStyle _mutedLabelStyle;
        private static GUIStyle _valueLabelStyle;
        private static GUIStyle _mutexOkStyle;
        private static GUIStyle _mutexWarnStyle;

        private static Texture2D _goldTrimTex;
        private static Texture2D _bronzeDividerTex;
        private static Texture2D _windowTex;
        private static Texture2D _sectionTex;
        private static Texture2D _tabTex;
        private static Texture2D _tabHoverTex;
        private static Texture2D _tabActiveTex;
        private static Texture2D _startTex;
        private static Texture2D _startHoverTex;
        private static Texture2D _primaryTex;
        private static Texture2D _primaryHoverTex;
        private static Texture2D _dangerTex;
        private static Texture2D _dangerHoverTex;
        private static Texture2D _disabledTex;
        private static Texture2D _fieldTex;

        public static bool IsOpen { get; private set; }

        /// <summary>
        /// Returns true whenever a vanilla Valheim UI overlay owns keyboard/cursor focus
        /// (Console, Chat input, TextInput popup, Minimap, or Escape Menu).
        /// </summary>
        public static bool IsVanillaUiBlockingInput()
        {
            return global::Console.IsVisible() ||
                   (Chat.instance != null && Chat.instance.HasFocus()) ||
                   TextInput.IsVisible() ||
                   Minimap.IsOpen() ||
                   Menu.IsVisible();
        }

        public static void Toggle()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (IsOpen)
            {
                Close();
            }
            else if (!IsVanillaUiBlockingInput())
            {
                Open();
            }
        }

        public static void Open()
        {
            if (GUIManager.IsHeadless() || IsVanillaUiBlockingInput())
            {
                return;
            }

            if (DeathrunConfig.DefaultBotCount != null && _selectedBotCount == 3)
            {
                _selectedBotCount = Mathf.Clamp(DeathrunConfig.DefaultBotCount.Value, 0, 11);
            }

            _lastVenueReadinessRefreshTime = -999f;
            RefreshAvailableCourses();
            IsOpen = true;
            SetInputBlock(true);
        }

        public static void Close()
        {
            IsOpen = false;
            SetInputBlock(false);
        }

        public static void Dispose()
        {
            Close();
            _statusFeedback = string.Empty;
            _cachedVenueReadinessLine = string.Empty;
            _lastVenueReadinessRefreshTime = -999f;
            _windowStyle = null;
            _sectionStyle = null;
            _headerStyle = null;
            _headerShadowStyle = null;
            _subHeaderStyle = null;
            _bodyLabelStyle = null;
            _oakButtonStyle = null;
            _tabButtonStyle = null;
            _tabActiveStyle = null;
            _startBtnStyle = null;
            _primaryBtnStyle = null;
            _dangerBtnStyle = null;
            _disabledBtnStyle = null;
            _toggleStyle = null;
            _textFieldStyle = null;
            _mutedLabelStyle = null;
            _valueLabelStyle = null;
            _mutexOkStyle = null;
            _mutexWarnStyle = null;
            DestroyTexture(ref _goldTrimTex);
            DestroyTexture(ref _bronzeDividerTex);
            DestroyTexture(ref _windowTex);
            DestroyTexture(ref _sectionTex);
            DestroyTexture(ref _tabTex);
            DestroyTexture(ref _tabHoverTex);
            DestroyTexture(ref _tabActiveTex);
            DestroyTexture(ref _startTex);
            DestroyTexture(ref _startHoverTex);
            DestroyTexture(ref _primaryTex);
            DestroyTexture(ref _primaryHoverTex);
            DestroyTexture(ref _dangerTex);
            DestroyTexture(ref _dangerHoverTex);
            DestroyTexture(ref _disabledTex);
            DestroyTexture(ref _fieldTex);
        }

        public static void RefreshAvailableCourses()
        {
            DiscoveredCourses.Clear();
            DiscoveredCourseModes.Clear();

            string[] all = DeathrunCourseManager.ListAvailableCourses();
            if (all == null || all.Length == 0)
            {
                for (int i = 0; i < BuiltInGauntletCourses.Length; i++)
                {
                    DiscoveredCourses.Add(BuiltInGauntletCourses[i]);
                    DiscoveredCourseModes[BuiltInGauntletCourses[i]] = DeathrunGameMode.LokisGauntlet;
                }

                for (int i = 0; i < BuiltInSiegeCourses.Length; i++)
                {
                    DiscoveredCourses.Add(BuiltInSiegeCourses[i]);
                    DiscoveredCourseModes[BuiltInSiegeCourses[i]] = DeathrunGameMode.DraugrSiege;
                }

                for (int i = 0; i < BuiltInDerbyCourses.Length; i++)
                {
                    DiscoveredCourses.Add(BuiltInDerbyCourses[i]);
                    DiscoveredCourseModes[BuiltInDerbyCourses[i]] = DeathrunGameMode.KnockbackDerby;
                }

                return;
            }

            for (int i = 0; i < all.Length; i++)
            {
                string name = all[i];
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                DiscoveredCourses.Add(name);
                DiscoveredCourseModes[name] = ResolveCourseMode(name);
            }
        }

        public static void OnGuiDraw()
        {
            if (GUIManager.IsHeadless() || !IsOpen)
            {
                return;
            }

            if (Menu.IsVisible())
            {
                Close();
                return;
            }

            if (!IsVanillaUiBlockingInput() &&
                Event.current != null &&
                Event.current.type == EventType.KeyDown &&
                Event.current.keyCode == KeyCode.Escape)
            {
                Close();
                Event.current.Use();
                return;
            }

            if (DiscoveredCourses.Count == 0)
            {
                RefreshAvailableCourses();
            }

            EnsureStyles();

            Matrix4x4 prevMatrix = DeathrunHudOverlay.BeginGuiScale(out float vw, out float vh);
            try
            {
                float width = Mathf.Min(880f, vw - 36f);
                float height = Mathf.Min(660f, vh - 36f);
                Rect rect = new Rect(
                    (vw - width) * 0.5f,
                    (vh - height) * 0.5f,
                    width,
                    height);

                // High-Contrast Obsidian-Oak: 2px #FFE082 bright gold outer border + #0D0906 @ 0.985f panel
                if (_goldTrimTex != null)
                {
                    GUI.DrawTexture(new Rect(rect.x - 2f, rect.y - 2f, rect.width + 4f, rect.height + 4f), _goldTrimTex);
                }
                GUI.Box(rect, GUIContent.none, _windowStyle);

                GUILayout.BeginArea(new Rect(rect.x + 18f, rect.y + 14f, rect.width - 36f, rect.height - 28f));

                DrawHeaderBar();
                DrawGoldDivider(rect.width - 36f);
                DrawMutexBanner();
                DrawTabStrip();

                GUILayout.Space(8f);

                switch (_activeTab)
                {
                    case 0:
                        DrawMatchSetupTab();
                        break;
                    case 1:
                        DrawBalanceStudioTab();
                        break;
                    case 2:
                        DrawLeaderboardsAndControlsTab();
                        break;
                    default:
                        DrawQuickStartGuideTab();
                        break;
                }

                if (!string.IsNullOrEmpty(_statusFeedback))
                {
                    GUILayout.Space(6f);
                    GUILayout.Label("Status: " + _statusFeedback, _mutedLabelStyle);
                }

                GUILayout.EndArea();
            }
            finally
            {
                DeathrunHudOverlay.EndGuiScale(prevMatrix);
            }
        }

        private static void DrawHeaderBar()
        {
            GUILayout.BeginHorizontal();
            string title = $"VALHEIM DEATHRUN v{DeathrunConstants.PluginVersion} — HOST & LIVE BALANCE STUDIO";
            Rect titleRect = GUILayoutUtility.GetRect(560f, 28f, OptExpandWidthH28);
            GUI.Label(new Rect(titleRect.x + 1.5f, titleRect.y + 1.5f, titleRect.width, titleRect.height), title, _headerShadowStyle);
            GUI.Label(titleRect, title, _headerStyle);

            string menuKey = DeathrunConfig.GetMenuKeyLabel();
            if (GUILayout.Button($"Close [{menuKey}/Esc]", _oakButtonStyle, OptW122H26))
            {
                Close();
            }
            GUILayout.EndHorizontal();
        }

        private static void DrawGoldDivider(float width)
        {
            GUILayout.Space(3f);
            Rect lineRect = GUILayoutUtility.GetRect(width, 2f, OptExpandWidthH2);
            if (_bronzeDividerTex != null)
            {
                GUI.DrawTexture(new Rect(lineRect.x, lineRect.y, lineRect.width, 1f), _bronzeDividerTex);
            }
            GUILayout.Space(4f);
        }

        private static void DrawMutexBanner()
        {
            string owner = DeathrunCrossModMutex.GetCurrentOwner();
            bool otherActive = DeathrunCrossModMutex.IsOtherModActive(out string otherMod);

            string summary;
            GUIStyle style;
            if (otherActive)
            {
                summary = $"MUTEX BLOCKED: '{otherMod}' currently owns {DeathrunConstants.CrossModMutexKey}. Stop {otherMod} before starting Deathrun.";
                style = _mutexWarnStyle;
            }
            else if (DeathrunStateMachine.IsMatchActive)
            {
                string modeLabel = DeathrunHudOverlay.FormatModeDisplayName(DeathrunStateMachine.CurrentMode);
                string courseLabel = DeathrunHudOverlay.FormatCourseDisplayName(DeathrunStateMachine.ActiveCourseName);
                string phaseLabel = DeathrunHudOverlay.FormatCourseDisplayName(DeathrunStateMachine.CurrentPhase.ToString());
                summary = $"ACTIVE: {modeLabel} | Course: {courseLabel} | Phase: {phaseLabel} ({DeathrunStateMachine.PhaseRemainingSec:0.0}s) | Mutex: {owner}";
                style = _mutexOkStyle;
            }
            else
            {
                string placementLabel = DeathrunConfig.CoursePlacementMode != null
                    ? DeathrunGroundedMath.NormalizePlacementMode(DeathrunConfig.CoursePlacementMode.Value)
                    : DeathrunGroundedMath.PlacementModeGrounded;
                summary = $"READY (Coastal Viaducts, Sea-Coliseums & Grounded Siege | Placement: {placementLabel}) | Mutex Owner: {(string.IsNullOrEmpty(owner) ? "None (Free)" : owner)}";
                style = _mutexOkStyle;
            }

            GUILayout.Label(summary, style);
            GUILayout.Space(4f);
        }

        private static void DrawTabStrip()
        {
            GUILayout.BeginHorizontal();
            for (int i = 0; i < TabTitles.Length; i++)
            {
                GUIStyle style = _activeTab == i ? _tabActiveStyle : _tabButtonStyle;
                if (GUILayout.Button(TabTitles[i], style, OptH30))
                {
                    _activeTab = i;
                }
            }
            GUILayout.EndHorizontal();
        }

        private static void DrawMatchSetupTab()
        {
            bool canControl = IsLocalHostOrOffline();

            _setupScroll = GUILayout.BeginScrollView(_setupScroll, OptExpandHeight);

            // Mode Selection (all 5 modes with procedural DeathrunIconAtlas crests)
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Game Mode (5 Party Modes)", _subHeaderStyle);
            GUILayout.BeginHorizontal();
            DrawModeChoiceButton("Loki's Gauntlet", DeathrunGameMode.LokisGauntlet, "BifrostRun");
            DrawModeChoiceButton("Draugr Siege", DeathrunGameMode.DraugrSiege, "MeadhallHoldout");
            DrawModeChoiceButton("Knockback Derby", DeathrunGameMode.KnockbackDerby, "GlacierDerbyGrid");
            GUILayout.EndHorizontal();
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            DrawModeChoiceButton("Runic Spleef", DeathrunGameMode.RunicSpleef, "GlacierDerbyGrid");
            DrawModeChoiceButton("Hot Potato (Cursed Core)", DeathrunGameMode.HotPotato, "BifrostIslandPads");
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.Space(8f);

            // Course Selection (Coastal Viaducts, Sea-Coliseums & Grounded Siege)
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Course / Arena Blueprint — Coastal Viaducts, Sea-Coliseums & Grounded Siege", _subHeaderStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Refresh List", _oakButtonStyle, OptW105H22))
            {
                RefreshAvailableCourses();
                _statusFeedback = $"Discovered {DiscoveredCourses.Count} available course(s).";
            }
            GUILayout.EndHorizontal();

            List<string> modeCourses = GetCoursesForMode(_selectedMode);
            DrawWrappedCourseButtons(modeCourses, 4);

            GUILayout.Space(6f);

            // Arena Placement Mode Selector (Grounded | OpenWorld | SkyCourseFallback)
            string activePlacement = DeathrunConfig.CoursePlacementMode != null
                ? DeathrunGroundedMath.NormalizePlacementMode(DeathrunConfig.CoursePlacementMode.Value)
                : DeathrunGroundedMath.PlacementModeGrounded;
            GUILayout.BeginHorizontal();
            GUILayout.Label("Placement:", _subHeaderStyle, OptW86);
            for (int i = 0; i < PlacementModeOptions.Length; i++)
            {
                string opt = PlacementModeOptions[i];
                bool selected = string.Equals(activePlacement, opt, StringComparison.OrdinalIgnoreCase);
                if (GUILayout.Button(opt, selected ? _tabActiveStyle : _tabButtonStyle, OptH26))
                {
                    if (canControl && DeathrunConfig.CoursePlacementMode != null)
                    {
                        DeathrunConfig.CoursePlacementMode.Value = opt;
                        _statusFeedback = $"Arena placement set to '{opt}'.";
                    }
                    else
                    {
                        RunHostOrRemoteCommand(new[] { "placement", opt });
                    }
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            // Throttled (2.0s cached) Live Biome, Elevation, 150m Ward & Nearest Real Village Readiness Strip
            RefreshLiveVenueReadinessIfDue(activePlacement);
            GUILayout.Label(_cachedVenueReadinessLine, _cachedVenueWardClear ? _mutexOkStyle : _mutexWarnStyle);

            GUILayout.Space(4f);

            // 1-Click Open-World & Real Valheim Village Siege Launchers
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Defend Right Here (Open-World Siege)", _primaryBtnStyle, OptH30))
            {
                RunHostOrRemoteCommand(new[] { "here" });
            }
            if (GUILayout.Button("Real Valheim Village Siege", _primaryBtnStyle, OptH30))
            {
                RunHostOrRemoteCommand(new[] { "village" });
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.Space(8f);

            // Capture Nearby Course (Zero-JSON Sign Tagging)
            bool isServerOrSolo = ZNet.instance == null || ZNet.instance.IsServer();
            string captureToken = CaptureModeTokens[Mathf.Clamp(_captureModeIndex, 0, CaptureModeTokens.Length - 1)];

            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Capture Nearby Course (Zero-JSON Sign Tagging)", _subHeaderStyle);
            if (!isServerOrSolo)
            {
                GUILayout.Space(8f);
                GUILayout.Label("(Host / Server only)", _mutexWarnStyle);
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Name:", _bodyLabelStyle, OptW48);
            _captureCourseName = GUILayout.TextField(_captureCourseName ?? string.Empty, 32, _textFieldStyle, OptW185);
            GUILayout.Space(8f);
            GUILayout.Label("Mode:", _bodyLabelStyle, OptW44);
            for (int i = 0; i < CaptureModeTokens.Length; i++)
            {
                GUIStyle st = _captureModeIndex == i ? _tabActiveStyle : _tabButtonStyle;
                if (GUILayout.Button(CaptureModeTokens[i], st, OptW74H24))
                {
                    _captureModeIndex = i;
                    captureToken = CaptureModeTokens[i];
                }
            }

            GUILayout.FlexibleSpace();
            GUI.enabled = isServerOrSolo;
            string captureBtnText = isServerOrSolo ? "Capture" : "Capture (Host / Server only)";
            GUILayoutOption[] captureBtnOpts = isServerOrSolo ? OptW105H26 : OptW205H26;
            GUIStyle captureBtnStyle = isServerOrSolo ? _primaryBtnStyle : _disabledBtnStyle;
            if (GUILayout.Button(captureBtnText, captureBtnStyle, captureBtnOpts) && isServerOrSolo)
            {
                _statusFeedback = DeathrunStateMachine.ExecuteCaptureFromUi(_captureCourseName, captureToken);
                RefreshAvailableCourses();
                if (!string.IsNullOrWhiteSpace(_captureCourseName))
                {
                    string trimmed = _captureCourseName.Trim();
                    for (int i = 0; i < DiscoveredCourses.Count; i++)
                    {
                        if (string.Equals(DiscoveredCourses[i], trimmed, StringComparison.OrdinalIgnoreCase))
                        {
                            _selectedCourse = DiscoveredCourses[i];
                            break;
                        }
                    }
                }
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            string captureCheatSheet;
            if (string.Equals(captureToken, "siege", StringComparison.OrdinalIgnoreCase))
            {
                captureCheatSheet = "Required signs: #runner, #extract, >=1 #siegespawn (optional: #spectator, #wp:<n>)";
            }
            else if (string.Equals(captureToken, "derby", StringComparison.OrdinalIgnoreCase))
            {
                captureCheatSheet = "Optional signs: #spectator (363-tile Sea-Coliseum Derby grid spawns deterministically)";
            }
            else
            {
                captureCheatSheet = "Required signs: #runner, #loki, #portal, #lever:<id>:<Type> + #trap:<id> | Types: DrawbridgeDrop, TrollSpringTrap, DvergrBallistaVolley, RollingCrushers, ThorObliteratorStrike, AshlandsFlameJet";
            }
            GUILayout.Label(captureCheatSheet, _mutedLabelStyle);
            GUILayout.EndVertical();

            GUILayout.Space(8f);

            // Quick Match Parameters
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Quick Match Parameters", _subHeaderStyle);

            DeathrunBalanceData bal = DeathrunBalanceConfig.Current;
            DrawIntStepperRow(
                "Checkpoint Lives (0 = Hardcore 1-Life, 1-3 = Party Mode)",
                bal.CheckpointLives,
                0,
                3,
                1,
                canControl,
                v => ApplyBalanceChange(b => b.CheckpointLives = v));

            DrawIntStepperRow(
                "AI Practice Bots (Loki TrapBot / Runner Bots / Derby Skaters)",
                _selectedBotCount,
                0,
                8,
                1,
                true,
                v => _selectedBotCount = v);

            GUILayout.EndVertical();

            GUILayout.Space(8f);

            // Match Launch & Control Buttons
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Match Controls", _subHeaderStyle);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button($"START {DeathrunHudOverlay.FormatModeDisplayName(_selectedMode).ToUpperInvariant()}", _startBtnStyle, OptH36))
            {
                string modeArg = ModeToCommandToken(_selectedMode);
                RunHostOrRemoteCommand(new[] { "start", modeArg, _selectedCourse, _selectedBotCount.ToString(CultureInfo.InvariantCulture) });
            }

            if (GUILayout.Button("STOP MATCH & RESTORE", _dangerBtnStyle, OptW210H36))
            {
                RunHostOrRemoteCommand(new[] { "stop" });
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Practice: Solo Runner vs AI Loki", _oakButtonStyle, OptH28))
            {
                RunHostOrRemoteCommand(new[] { "practice", "runner", _selectedMode == DeathrunGameMode.LokisGauntlet ? _selectedCourse : "BifrostRun" });
            }
            if (GUILayout.Button("Practice: Solo Loki vs AI Runners", _oakButtonStyle, OptH28))
            {
                RunHostOrRemoteCommand(new[] { "practice", "loki", _selectedMode == DeathrunGameMode.LokisGauntlet ? _selectedCourse : "BifrostRun" });
            }
            if (GUILayout.Button("Practice: Draugr Siege", _oakButtonStyle, OptH28))
            {
                RunHostOrRemoteCommand(new[] { "practice", "siege" });
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Practice: Knockback Derby", _oakButtonStyle, OptH28))
            {
                RunHostOrRemoteCommand(new[] { "practice", "derby" });
            }
            if (GUILayout.Button("Practice: Runic Spleef", _oakButtonStyle, OptH28))
            {
                RunHostOrRemoteCommand(new[] { "practice", "spleef" });
            }
            if (GUILayout.Button("Practice: Hot Potato", _oakButtonStyle, OptH28))
            {
                RunHostOrRemoteCommand(new[] { "practice", "hotpotato" });
            }
            GUILayout.EndHorizontal();

            if (DeathrunStateMachine.IsMatchActive && DeathrunStateMachine.CurrentMode == DeathrunGameMode.LokisGauntlet)
            {
                GUILayout.Space(6f);
                string freeRunLabel = DeathrunStateMachine.IsFreeRunActive
                    ? "Free-Run: ENABLED (Click to Disable)"
                    : "Declare Loki Free-Run (Disables Traps)";
                if (GUILayout.Button(freeRunLabel, DeathrunStateMachine.IsFreeRunActive ? _tabActiveStyle : _oakButtonStyle, OptH28))
                {
                    RunHostOrRemoteCommand(new[] { "freerun" });
                }
            }

            GUILayout.EndVertical();

            GUILayout.EndScrollView();
        }

        private static void DrawBalanceStudioTab()
        {
            bool isHost = IsLocalHostOrOffline();
            DeathrunBalanceData bal = DeathrunBalanceConfig.Current;

            if (!isHost)
            {
                GUILayout.Label("Client View Only — Only the server host can modify Live Balance Studio values directly.", _mutexWarnStyle);
            }

            // Profile Bar
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Profiles & Presets (DeathrunBalance.json — Live DR_BalanceSync)", _subHeaderStyle);

            GUILayout.BeginHorizontal();
            for (int i = 0; i < DeathrunProfileManager.BuiltInPresetNames.Length; i++)
            {
                string preset = DeathrunProfileManager.BuiltInPresetNames[i];
                if (GUILayout.Button(preset, _oakButtonStyle, OptH24))
                {
                    RunHostOrRemoteCommand(new[] { "profile", "load", preset });
                }
            }
            if (GUILayout.Button("Reset Defaults", _dangerBtnStyle, OptH24))
            {
                RunHostOrRemoteCommand(new[] { "profile", "reset" });
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Custom Profile:", _bodyLabelStyle, OptW105);
            _profileNameInput = GUILayout.TextField(_profileNameInput ?? string.Empty, 32, _textFieldStyle, OptW180);
            if (GUILayout.Button("Save Profile", _primaryBtnStyle, OptW110))
            {
                RunHostOrRemoteCommand(new[] { "profile", "save", _profileNameInput });
            }
            if (GUILayout.Button("Load Profile", _oakButtonStyle, OptW110))
            {
                RunHostOrRemoteCommand(new[] { "profile", "load", _profileNameInput });
            }
            if (GUILayout.Button("List Profiles", _oakButtonStyle, OptW110))
            {
                RunHostOrRemoteCommand(new[] { "profile", "list" });
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            _balanceScroll = GUILayout.BeginScrollView(_balanceScroll, OptExpandHeight);

            // Section 0: Valheim 1.0 Twists & Polish (Track 3 & 4 Toggles)
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Valheim 1.0 Twists & Polish (v1.1.0)", _subHeaderStyle);
            DrawToggleRow("Dynamic Music & Indoor Audio Reverb", bal.EnableDynamicMusicAndIndoorAudio, isHost, v => ApplyBalanceChange(b => b.EnableDynamicMusicAndIndoorAudio = v));
            DrawToggleRow("Tactical Minimap Radar (Live Arena Pins)", bal.EnableTacticalMinimapRadar, isHost, v => ApplyBalanceChange(b => b.EnableTacticalMinimapRadar = v));
            DrawToggleRow("Slow-Mo Cinematic Killcam (Multiplayer-Safe)", bal.EnableSlowMoKillcam, isHost, v => ApplyBalanceChange(b => b.EnableSlowMoKillcam = v));
            DrawToggleRow("PB Racing Ghost Wisp & Checkpoint Splits", bal.EnablePbGhostWisp, isHost, v => ApplyBalanceChange(b => b.EnablePbGhostWisp = v));
            DrawToggleRow("Asksvin Lava Rodeo Mutator (Knockback Derby)", bal.EnableAsksvinLavaRodeoMutator, isHost, v => ApplyBalanceChange(b => b.EnableAsksvinLavaRodeoMutator = v));
            DrawToggleRow("Asksvin Sky Joust (5th Finale Duel)", bal.EnableAsksvinSkyJoustFinale, isHost, v => ApplyBalanceChange(b => b.EnableAsksvinSkyJoustFinale = v));
            DrawToggleRow("Siege Shield Generator Dome (Refuelable)", bal.EnableSiegeShieldGeneratorDome, isHost, v => ApplyBalanceChange(b => b.EnableSiegeShieldGeneratorDome = v));
            DrawToggleRow("Siege Wave 4 Forsaken Herald Boss", bal.EnableSiegeWave4ForsakenHerald, isHost, v => ApplyBalanceChange(b => b.EnableSiegeWave4ForsakenHerald = v));
            DrawToggleRow("Valkyrie Extraction & Munin Raven Cast", bal.EnableValkyrieExtractionAndRavenCast, isHost, v => ApplyBalanceChange(b => b.EnableValkyrieExtractionAndRavenCast = v));
            DrawToggleRow("Mistlands Demister Gauntlet (Leader Lantern)", bal.EnableMistlandsDemisterGauntlet, isHost, v => ApplyBalanceChange(b => b.EnableMistlandsDemisterGauntlet = v));

            GUILayout.Space(4f);
            DrawFloatStepperRow("Asksvin Charge Knockback Mult", bal.AsksvinChargeKnockbackMultiplier, 0.5f, 8.0f, 0.2f, isHost, v => ApplyBalanceChange(b => b.AsksvinChargeKnockbackMultiplier = v));
            DrawIntStepperRow("Siege Shield Refuel Nail Cost", bal.SiegeShieldRefuelNailCost, 5, 200, 5, isHost, v => ApplyBalanceChange(b => b.SiegeShieldRefuelNailCost = v));
            DrawFloatStepperRow("Siege Shield Refuel Amount", bal.SiegeShieldRefuelAmount, 0.5f, 10.0f, 0.5f, isHost, v => ApplyBalanceChange(b => b.SiegeShieldRefuelAmount = v));
            DrawFloatStepperRow("Demister Leader Radius (m)", bal.DemisterLeaderRadiusMeters, 4.0f, 30.0f, 1.0f, isHost, v => ApplyBalanceChange(b => b.DemisterLeaderRadiusMeters = v));
            DrawIntStepperRow("Siege Einherjar Defender Guards", bal.SiegeEinherjarCount, 0, 2, 1, isHost, v => ApplyBalanceChange(b => b.SiegeEinherjarCount = v));

            GUILayout.BeginHorizontal();
            GUILayout.Label("Wave 4 Forsaken Herald Boss Prefab", _bodyLabelStyle, OptExpandWidth);
            GUI.enabled = isHost;
            bool isEikthyr = !string.Equals(bal.SiegeWave4HeraldPrefab, "Abomination", StringComparison.OrdinalIgnoreCase);
            GUIStyle eikthyrStyle = !isHost ? _disabledBtnStyle : (isEikthyr ? _tabActiveStyle : _tabButtonStyle);
            GUIStyle abomStyle = !isHost ? _disabledBtnStyle : (!isEikthyr ? _tabActiveStyle : _tabButtonStyle);
            if (GUILayout.Button("Eikthyr", eikthyrStyle, OptW100))
            {
                ApplyBalanceChange(b => b.SiegeWave4HeraldPrefab = "Eikthyr");
            }
            if (GUILayout.Button("Abomination", abomStyle, OptW100))
            {
                ApplyBalanceChange(b => b.SiegeWave4HeraldPrefab = "Abomination");
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // Section 1: Gauntlet & Traps
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Gauntlet & Traps", _subHeaderStyle);
            DrawFloatStepperRow("Prep Duration (s)", bal.PrepDurationSec, 2f, 60f, 1f, isHost, v => ApplyBalanceChange(b => b.PrepDurationSec = v));
            DrawFloatStepperRow("Gauntlet Duration (s)", bal.GauntletDurationSec, 60f, 600f, 15f, isHost, v => ApplyBalanceChange(b => b.GauntletDurationSec = v));
            DrawIntStepperRow("Checkpoint Lives", bal.CheckpointLives, 0, 5, 1, isHost, v => ApplyBalanceChange(b => b.CheckpointLives = v));
            DrawIntStepperRow("Loki 2-Player Ratio Threshold", bal.LokiRatioThreshold, 2, 16, 1, isHost, v => ApplyBalanceChange(b => b.LokiRatioThreshold = v));
            DrawFloatStepperRow("Loki Catwalk Speed Multiplier", bal.LokiCatwalkSpeedMultiplier, 1.0f, 2.5f, 0.05f, isHost, v => ApplyBalanceChange(b => b.LokiCatwalkSpeedMultiplier = v));
            DrawFloatStepperRow("Trap Cooldown Scale", bal.TrapCooldownScale, 0.25f, 3.0f, 0.05f, isHost, v => ApplyBalanceChange(b => b.TrapCooldownScale = v));
            DrawFloatStepperRow("Thor Lightning Telegraph (s)", bal.ThorTelegraphSec, 0.4f, 3.0f, 0.1f, isHost, v => ApplyBalanceChange(b => b.ThorTelegraphSec = v));
            DrawFloatStepperRow("AI Loki Reaction Delay (s)", bal.BotLokiReactionDelaySec, 0.05f, 1.5f, 0.05f, isHost, v => ApplyBalanceChange(b => b.BotLokiReactionDelaySec = v));
            DrawFloatStepperRow("Crowbar Shove Knockback Mult", bal.CrowbarShoveMultiplier, 0.5f, 6.0f, 0.2f, isHost, v => ApplyBalanceChange(b => b.CrowbarShoveMultiplier = v));
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // Section 2: Runner Physics
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Runner Physics & Gadgets", _subHeaderStyle);
            DrawFloatStepperRow("Runner Air Control", bal.RunnerAirControl, 0.1f, 1.5f, 0.05f, isHost, v => ApplyBalanceChange(b => b.RunnerAirControl = v));
            DrawFloatStepperRow("Runner Stamina Cost Mult", bal.RunnerStaminaCostMultiplier, 0.0f, 1.5f, 0.05f, isHost, v => ApplyBalanceChange(b => b.RunnerStaminaCostMultiplier = v));
            DrawFloatStepperRow("Gauntlet Basalt Pad Lifetime (s)", bal.BasaltPadLifetimeSec, 2.0f, 20.0f, 1.0f, isHost, v => ApplyBalanceChange(b => b.BasaltPadLifetimeSec = v));
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // Section 3: Draugr Barricade Siege
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Draugr Barricade Siege", _subHeaderStyle);
            DrawFloatStepperRow("Fortify Daylight Duration (s)", bal.SiegeFortifyDurationSec, 15f, 180f, 5f, isHost, v => ApplyBalanceChange(b => b.SiegeFortifyDurationSec = v));
            DrawFloatStepperRow("Midnight Siege Duration (s)", bal.SiegeNightDurationSec, 60f, 360f, 15f, isHost, v => ApplyBalanceChange(b => b.SiegeNightDurationSec = v));
            DrawFloatStepperRow("Valkyrie Extraction Window (s)", bal.SiegeExtractionDurationSec, 10f, 90f, 5f, isHost, v => ApplyBalanceChange(b => b.SiegeExtractionDurationSec = v));
            DrawIntStepperRow("Starting Nail Budget", bal.SiegeStartingNails, 40, 1000, 20, isHost, v => ApplyBalanceChange(b => b.SiegeStartingNails = v));
            DrawIntStepperRow("Repair Nail Cost", bal.SiegeRepairCostNails, 1, 40, 1, isHost, v => ApplyBalanceChange(b => b.SiegeRepairCostNails = v));
            DrawFloatStepperRow("Repair HP Restored", bal.SiegeRepairHpAmount, 20f, 300f, 10f, isHost, v => ApplyBalanceChange(b => b.SiegeRepairHpAmount = v));
            DrawFloatStepperRow("Player Undead Respawn (s)", bal.SiegeUndeadRespawnSec, 1f, 20f, 0.5f, isHost, v => ApplyBalanceChange(b => b.SiegeUndeadRespawnSec = v));
            DrawFloatStepperRow("AI Horde Spawn Scale", bal.SiegeHordeScale, 0.25f, 3.0f, 0.1f, isHost, v => ApplyBalanceChange(b => b.SiegeHordeScale = v));
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // Section 4: Ice-Skate Knockback Derby
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Ice-Skate & Basalt Knockback Derby", _subHeaderStyle);
            DrawFloatStepperRow("Derby Round Duration (s)", bal.DerbyDurationSec, 30f, 240f, 10f, isHost, v => ApplyBalanceChange(b => b.DerbyDurationSec = v));
            DrawFloatStepperRow("Sudden Death Threshold (s)", bal.DerbySuddenDeathSec, 5f, 90f, 5f, isHost, v => ApplyBalanceChange(b => b.DerbySuddenDeathSec = v));
            DrawFloatStepperRow("MelonBomb Fuse (s)", bal.DerbyBombFuseSec, 0.5f, 5.0f, 0.1f, isHost, v => ApplyBalanceChange(b => b.DerbyBombFuseSec = v));
            DrawIntStepperRow("Starter Blast Range (tiles)", bal.DerbyDefaultBlastRange, 1, 6, 1, isHost, v => ApplyBalanceChange(b => b.DerbyDefaultBlastRange = v));
            DrawIntStepperRow("Starter Max MelonBombs", bal.DerbyDefaultMaxBombs, 1, 5, 1, isHost, v => ApplyBalanceChange(b => b.DerbyDefaultMaxBombs = v));
            DrawFloatStepperRow("Powerup Drop Chance", bal.DerbyPowerupDropChance, 0.0f, 1.0f, 0.04f, isHost, v => ApplyBalanceChange(b => b.DerbyPowerupDropChance = v));
            DrawFloatStepperRow("Knockback Multiplier", bal.DerbyKnockbackMultiplier, 0.5f, 6.0f, 0.2f, isHost, v => ApplyBalanceChange(b => b.DerbyKnockbackMultiplier = v));
            DrawFloatStepperRow("Clutch Basalt Pad Lifetime (s)", bal.DerbyBasaltPadLifetimeSec, 2.0f, 25.0f, 1.0f, isHost, v => ApplyBalanceChange(b => b.DerbyBasaltPadLifetimeSec = v));
            GUILayout.EndVertical();

            GUILayout.EndScrollView();
        }

        private static void DrawLeaderboardsAndControlsTab()
        {
            _leaderboardScroll = GUILayout.BeginScrollView(_leaderboardScroll, OptExpandHeight);

            // Speedrun PB Table
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Speedrun Personal Best Leaderboards", _subHeaderStyle);
            List<string> gauntletCourses = GetCoursesForMode(DeathrunGameMode.LokisGauntlet);
            int perRow = 4;
            for (int start = 0; start < gauntletCourses.Count; start += perRow)
            {
                GUILayout.BeginHorizontal();
                for (int i = start; i < gauntletCourses.Count && i < start + perRow; i++)
                {
                    string course = gauntletCourses[i];
                    bool selected = string.Equals(_leaderboardCourse, course, StringComparison.OrdinalIgnoreCase);
                    if (GUILayout.Button(DeathrunHudOverlay.FormatCourseDisplayName(course), selected ? _tabActiveStyle : _tabButtonStyle, OptH24))
                    {
                        _leaderboardCourse = course;
                    }
                }
                GUILayout.EndHorizontal();
            }

            List<PersonalBestEntry> pbs = DeathrunStateMachine.GetCourseLeaderboard(_leaderboardCourse);
            if (pbs.Count == 0)
            {
                GUILayout.Label($"No recorded Personal Bests on {DeathrunHudOverlay.FormatCourseDisplayName(_leaderboardCourse)} yet. Finish a Loki's Gauntlet run to set a record!", _mutedLabelStyle);
            }
            else
            {
                for (int i = 0; i < pbs.Count && i < 10; i++)
                {
                    PersonalBestEntry e = pbs[i];
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"#{i + 1}", _subHeaderStyle, OptW36);
                    GUILayout.Label(e.DisplayName, _bodyLabelStyle, OptW240);
                    GUILayout.Label(FormatSplitTime(e.BestTimeSec), _valueLabelStyle, OptW110);
                    GUILayout.Label(e.RecordedUtc, _mutedLabelStyle);
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.EndVertical();

            GUILayout.Space(8f);

            // 4-Hotkey Suite Reference
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("4 Conflict-Free Default Hotkeys (Zero Overlap With PropHunt / TTT / Flood)", _subHeaderStyle);

            string menuKey = DeathrunConfig.GetMenuKeyLabel();
            string scoreKey = DeathrunConfig.GetScoreboardKeyLabel();
            string actionKey = DeathrunConfig.GetActionKeyLabel();
            string secondaryKey = DeathrunConfig.GetSecondaryKeyLabel();
            string useKey = DeathrunConfig.GetUseKeyLabel();

            DrawHotkeyLine($"[{menuKey}]", "Host Setup, Live Balance Studio & Quick-Start Guide (this menu)");
            DrawHotkeyLine($"[{scoreKey}]", "Toggle Live Match Scoreboard & Speedrun Splits overlay");
            DrawHotkeyLine($"[{actionKey}]", "Primary Action — Runner Grapple | Loki quick-fire trap (crosshair or 4.2m pedestal proximity) | Siege repair (+80 HP / 8 nails) | Derby MelonBomb | Spleef Frost-Pick Chisel | Hot Potato pass Core");
            DrawHotkeyLine($"[{secondaryKey}]", $"Secondary Action — Spectator orbit cycle (LMB/{secondaryKey}) & Freecam (RMB) | Siege Undead class cycle | Derby & Spleef clutch Basalt pad | Hot Potato Smoke Juke Dash");
            DrawHotkeyLine($"[{useKey}]", "Interact — Pull Loki Trap Levers | Stoke Siege Aegis Pyre & Refuel Hearth Dome | Ride Asksvin | Enter Valhalla Finale / Extraction Portals");
            GUILayout.EndVertical();

            GUILayout.EndScrollView();
        }

        private static void DrawQuickStartGuideTab()
        {
            string menuKey = DeathrunConfig.GetMenuKeyLabel();
            string scoreKey = DeathrunConfig.GetScoreboardKeyLabel();
            string actionKey = DeathrunConfig.GetActionKeyLabel();
            string secKey = DeathrunConfig.GetSecondaryKeyLabel();
            string useKey = DeathrunConfig.GetUseKeyLabel();

            _guideScroll = GUILayout.BeginScrollView(_guideScroll, OptExpandHeight);

            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Loki's Gauntlet — Trap Levers & Overhead Grapple Lanterns", _subHeaderStyle);
            GUILayout.Label(
                $"• Runners sprint across 5 coastal viaducts, dodging 6 trap archetypes to reach the Valhalla Finale Portal ({useKey}).\n" +
                $"• Overhead glowing grapple lanterns span open chasms: aim toward a lantern and press [{actionKey}] to swing across, or tap [{secKey}] to throw a clutch Basalt Pad.\n" +
                $"• Loki patrols the elevated East catwalk: pull any monumental lever pedestal with [{useKey}] or quick-fire via crosshair / 4.2m proximity with [{actionKey}].",
                _mutedLabelStyle);
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Draugr Barricade Siege — Aegis Pyre Stoking & Hearth Defense", _subHeaderStyle);
            GUILayout.Label(
                $"• Fortify the courtyard with barricades using Nails, and aim at damaged planks with [{actionKey}] to repair (+80 HP / 8 Nails).\n" +
                $"• Stoke the courtyard Valkyrie Aegis Pyre with [{useKey}] (-15 Nails -> +15% Integrity) and refuel the Hearth Dome Ward ([{useKey}] / [Shift+{useKey}] Overcharge).\n" +
                $"• Fallen Defenders return as Undead: cycle classes with [{secKey}]. When Extraction opens, sprint to the Bifrost Beacon and press [{useKey}]!",
                _mutedLabelStyle);
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Runic Spleef & Knockback Derby — Crumbling Tiers & Basalt Saves", _subHeaderStyle);
            GUILayout.Label(
                $"• Runic Spleef: stepped-on frozen tiles crumble in 0.55s across multi-tier arenas (or ocean glacier floes). Press [{actionKey}] for Frost-Pick Chisel to shatter tiles ahead of rivals!\n" +
                $"• Knockback Derby: drop MelonBombs with [{actionKey}] to chain cross-blasts across Ice (1-hit) & Ashstone (2-hit) tiles, collect powerups ([{useKey}]), and ride Asksvins ([{useKey}]) during Lava Rodeo.\n" +
                $"• Falling over open water? Tap [{secKey}] to deploy an emergency Basalt Pad underneath your feet!",
                _mutedLabelStyle);
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Surtling Hot Potato — Cursed Core Pass & Smoke Juke", _subHeaderStyle);
            GUILayout.Label(
                $"• Core Holders gain +18% sprint speed while the fuse burns down — close within 4.2m of another Viking and press [{actionKey}] to pass the Cursed Core!\n" +
                $"• Clean Runners can evade incoming holders by pressing [{secKey}] for a burst Smoke Juke Dash (resets each fuse cycle).",
                _mutedLabelStyle);
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Spectator Camera & Match Shortcuts", _subHeaderStyle);
            GUILayout.Label(
                $"• Spectators: press [LMB] or [{secKey}] to orbit living rivals, [RMB] or WASD for 6-DOF Freecam, and scroll to zoom.\n" +
                $"• Press [{menuKey}] anytime to open this studio, [{scoreKey}] for live standings/PB splits, or type '/dr help' in chat.",
                _mutedLabelStyle);
            GUILayout.EndVertical();

            GUILayout.EndScrollView();
        }

        private static void DrawWrappedCourseButtons(List<string> courses, int perRow)
        {
            if (courses == null || courses.Count == 0)
            {
                GUILayout.Label("No courses found for this mode.", _mutedLabelStyle);
                return;
            }

            for (int start = 0; start < courses.Count; start += perRow)
            {
                GUILayout.BeginHorizontal();
                for (int i = start; i < courses.Count && i < start + perRow; i++)
                {
                    string course = courses[i];
                    bool selected = string.Equals(_selectedCourse, course, StringComparison.OrdinalIgnoreCase);
                    GUIStyle st = selected ? _tabActiveStyle : _tabButtonStyle;
                    if (GUILayout.Button(DeathrunHudOverlay.FormatCourseDisplayName(course), st, OptH28))
                    {
                        _selectedCourse = course;
                    }
                }
                GUILayout.EndHorizontal();
            }
        }

        private static void DrawToggleRow(string label, bool value, bool enabled, Action<bool> onChanged)
        {
            GUILayout.BeginHorizontal();
            GUI.enabled = enabled;
            bool next = GUILayout.Toggle(value, " " + label, _toggleStyle, OptExpandWidth);
            GUI.enabled = true;
            if (enabled && next != value)
            {
                onChanged(next);
            }
            GUILayout.EndHorizontal();
        }

        private static void DrawHotkeyLine(string keyLabel, string description)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(keyLabel, _valueLabelStyle, OptW105);
            GUILayout.Label(description, _mutedLabelStyle);
            GUILayout.EndHorizontal();
        }

        private static void DrawModeChoiceButton(string label, DeathrunGameMode mode, string defaultCourse)
        {
            GUIStyle st = _selectedMode == mode ? _tabActiveStyle : _tabButtonStyle;
            Rect btnRect = GUILayoutUtility.GetRect(120f, 34f, OptExpandWidthH34);
            bool clicked = GUI.Button(btnRect, "       " + label, st);
            DeathrunIconAtlas.DrawIcon(
                new Rect(btnRect.x + 6f, btnRect.y + 4f, 26f, 26f),
                DeathrunIconAtlas.GetModeKey(mode));
            if (clicked)
            {
                _selectedMode = mode;
                List<string> available = GetCoursesForMode(mode);
                _selectedCourse = available.Count > 0 ? available[0] : defaultCourse;
            }
        }

        private static void DrawIntStepperRow(
            string label,
            int value,
            int min,
            int max,
            int step,
            bool enabled,
            Action<int> onChanged)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _bodyLabelStyle, OptExpandWidth);
            bool canDec = enabled && value > min;
            GUI.enabled = canDec;
            if (GUILayout.Button("[-]", canDec ? _oakButtonStyle : _disabledBtnStyle, OptW38))
            {
                onChanged(Mathf.Clamp(value - step, min, max));
            }
            GUI.enabled = true;
            GUILayout.Label(value.ToString(CultureInfo.InvariantCulture), _valueLabelStyle, OptW68);
            bool canInc = enabled && value < max;
            GUI.enabled = canInc;
            if (GUILayout.Button("[+]", canInc ? _oakButtonStyle : _disabledBtnStyle, OptW38))
            {
                onChanged(Mathf.Clamp(value + step, min, max));
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        private static void DrawFloatStepperRow(
            string label,
            float value,
            float min,
            float max,
            float step,
            bool enabled,
            Action<float> onChanged)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _bodyLabelStyle, OptExpandWidth);
            bool canDec = enabled && value > min + 0.0001f;
            GUI.enabled = canDec;
            if (GUILayout.Button("[-]", canDec ? _oakButtonStyle : _disabledBtnStyle, OptW38))
            {
                float next = Mathf.Round((value - step) * 1000f) / 1000f;
                onChanged(Mathf.Clamp(next, min, max));
            }
            GUI.enabled = true;
            GUILayout.Label(value.ToString("0.##", CultureInfo.InvariantCulture), _valueLabelStyle, OptW68);
            bool canInc = enabled && value < max - 0.0001f;
            GUI.enabled = canInc;
            if (GUILayout.Button("[+]", canInc ? _oakButtonStyle : _disabledBtnStyle, OptW38))
            {
                float next = Mathf.Round((value + step) * 1000f) / 1000f;
                onChanged(Mathf.Clamp(next, min, max));
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        private static void ApplyBalanceChange(Action<DeathrunBalanceData> mutator)
        {
            if (mutator == null)
            {
                return;
            }

            DeathrunStateMachine.ApplyBalanceToggleFromHostMenu(mutator);
            _statusFeedback = "Updated live balance (syncing to all peers)...";
        }

        private static void RunHostOrRemoteCommand(string[] args)
        {
            bool isLocalAdmin = IsLocalHostOrOffline();
            if (isLocalAdmin)
            {
                _statusFeedback = DeathrunStateMachine.ExecuteCommand(args, isLocalAdmin: true);
            }
            else
            {
                string line = string.Join(" ", args);
                DeathrunRpcBus.SendHostCommandRequest(line);
                _statusFeedback = $"Sent '/dr {line}' request to server.";
            }
        }

        private static void RefreshLiveVenueReadinessIfDue(string activePlacementMode)
        {
            float now = Time.unscaledTime;
            bool dueForScan = (now - _lastVenueReadinessRefreshTime) >= VenueReadinessRefreshIntervalSec;
            if (dueForScan)
            {
                _lastVenueReadinessRefreshTime = now;
                Player localPlayer = Player.m_localPlayer;
                if (localPlayer != null)
                {
                    Vector3 pos = localPlayer.transform.position;
                    Heightmap.Biome biome = localPlayer.GetCurrentBiome();
                    if (biome == Heightmap.Biome.None && WorldGenerator.instance != null)
                    {
                        biome = WorldGenerator.instance.GetBiome(pos.x, pos.z);
                    }

                    _cachedVenueBiome = biome == Heightmap.Biome.None ? "Unknown" : biome.ToString();
                    _cachedVenueElevationY = pos.y;
                    _cachedVenueWardClear = DeathrunGroundedLocator.IsPositionClearOfPrivateAreaWards(
                        pos,
                        DeathrunGroundedMath.RealVillagePrivateAreaBufferMeters);

                    if (DeathrunGroundedLocator.TryFindRealValheimVillage(
                            pos,
                            out string villageName,
                            out float villageDist,
                            out _))
                    {
                        _cachedVenueVillageName = villageName;
                        _cachedVenueVillageDist = villageDist;
                    }
                    else
                    {
                        _cachedVenueVillageName = string.Empty;
                        _cachedVenueVillageDist = -1f;
                    }
                }
                else
                {
                    _cachedVenueBiome = "Offline";
                    _cachedVenueElevationY = 0f;
                    _cachedVenueWardClear = true;
                    _cachedVenueVillageName = string.Empty;
                    _cachedVenueVillageDist = -1f;
                }
            }

            if (dueForScan ||
                string.IsNullOrEmpty(_cachedVenueReadinessLine) ||
                !string.Equals(_cachedVenuePlacementMode, activePlacementMode, StringComparison.OrdinalIgnoreCase))
            {
                _cachedVenuePlacementMode = activePlacementMode;
                _cachedVenueReadinessLine = DeathrunGroundedMath.FormatLiveVenueReadinessLine(
                    _cachedVenueBiome,
                    _cachedVenueElevationY,
                    _cachedVenueWardClear,
                    _cachedVenueVillageName,
                    _cachedVenueVillageDist,
                    activePlacementMode);
            }
        }

        private static bool IsLocalHostOrOffline()
        {
            return ZNet.instance == null || ZNet.instance.IsServer();
        }

        private static List<string> GetCoursesForMode(DeathrunGameMode mode)
        {
            bool isColiseumMode = mode == DeathrunGameMode.KnockbackDerby ||
                                  mode == DeathrunGameMode.RunicSpleef ||
                                  mode == DeathrunGameMode.HotPotato;
            DeathrunGameMode targetCourseMode = isColiseumMode ? DeathrunGameMode.KnockbackDerby : mode;

            var result = new List<string>(DiscoveredCourses.Count + 4);
            for (int i = 0; i < DiscoveredCourses.Count; i++)
            {
                string name = DiscoveredCourses[i];
                if (DiscoveredCourseModes.TryGetValue(name, out DeathrunGameMode courseMode) &&
                    (courseMode == targetCourseMode || courseMode == mode))
                {
                    result.Add(name);
                }
            }

            if (result.Count == 0)
            {
                string[] fallback = mode == DeathrunGameMode.DraugrSiege
                    ? BuiltInSiegeCourses
                    : (isColiseumMode ? BuiltInDerbyCourses : BuiltInGauntletCourses);
                for (int i = 0; i < fallback.Length; i++)
                {
                    result.Add(fallback[i]);
                }
            }

            return result;
        }

        private static DeathrunGameMode ResolveCourseMode(string courseName)
        {
            if (DeathrunGroundedMath.IsOpenWorldAnySiegeCourseName(courseName))
            {
                return DeathrunGameMode.DraugrSiege;
            }

            for (int i = 0; i < BuiltInSiegeCourses.Length; i++)
            {
                if (string.Equals(courseName, BuiltInSiegeCourses[i], StringComparison.OrdinalIgnoreCase))
                {
                    return DeathrunGameMode.DraugrSiege;
                }
            }

            for (int i = 0; i < BuiltInDerbyCourses.Length; i++)
            {
                if (string.Equals(courseName, BuiltInDerbyCourses[i], StringComparison.OrdinalIgnoreCase))
                {
                    return DeathrunGameMode.KnockbackDerby;
                }
            }

            for (int i = 0; i < BuiltInGauntletCourses.Length; i++)
            {
                if (string.Equals(courseName, BuiltInGauntletCourses[i], StringComparison.OrdinalIgnoreCase))
                {
                    return DeathrunGameMode.LokisGauntlet;
                }
            }

            if (DeathrunCourseManager.TryGetRawCourseFiles(courseName, out _, out string sidecarJson) &&
                !string.IsNullOrWhiteSpace(sidecarJson))
            {
                CourseSidecarData sidecar = CourseValidationEngine.ParseSidecarJson(sidecarJson);
                if (sidecar != null && Enum.IsDefined(typeof(DeathrunGameMode), sidecar.Mode))
                {
                    return sidecar.Mode;
                }
            }

            return DeathrunGameMode.LokisGauntlet;
        }

        private static string ModeToCommandToken(DeathrunGameMode mode)
        {
            switch (mode)
            {
                case DeathrunGameMode.DraugrSiege:
                    return "siege";
                case DeathrunGameMode.KnockbackDerby:
                    return "derby";
                case DeathrunGameMode.RunicSpleef:
                    return "spleef";
                case DeathrunGameMode.HotPotato:
                    return "hotpotato";
                default:
                    return "gauntlet";
            }
        }

        private static string FormatSplitTime(float sec)
        {
            if (sec <= 0f)
            {
                return "--:--.---";
            }

            int mins = (int)(sec / 60f);
            float rem = sec - (mins * 60f);
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00.000}", mins, rem);
        }

        private static void SetInputBlock(bool blocked)
        {
            if (GUIManager.IsHeadless() || _isBlockingInput == blocked)
            {
                return;
            }

            _isBlockingInput = blocked;
            try
            {
                GUIManager.BlockInput(blocked);
            }
            catch
            {
                // Ignore if GUIManager is not yet initialized.
            }
        }

        private static void EnsureStyles()
        {
            if (_windowStyle != null)
            {
                return;
            }

            _goldTrimTex = MakeSolidTexture(ColBrightGold);
            _bronzeDividerTex = MakeSolidTexture(ColBronzeBorder);
            _windowTex = MakeSolidTexture(ColObsidianPanel);
            _sectionTex = MakeBorderedTexture(ColCardWell, ColBronzeBorder);
            _tabTex = MakeBorderedTexture(ColButtonOak, ColBronzeBorder);
            _tabHoverTex = MakeBorderedTexture(ColButtonOakHover, ColBrightGold);
            _tabActiveTex = MakeBorderedTexture(ColAmberFill, ColBrightGold);
            _startTex = MakeBorderedTexture(ColGreenFill, ColBrightGold);
            _startHoverTex = MakeBorderedTexture(ColGreenHover, Color.white);
            _primaryTex = MakeBorderedTexture(ColAmberFill, ColBrightGold);
            _primaryHoverTex = MakeBorderedTexture(ColAmberHover, Color.white);
            _dangerTex = MakeBorderedTexture(ColDangerFill, new Color(1.00f, 0.56f, 0.48f, 1.00f));
            _dangerHoverTex = MakeBorderedTexture(ColDangerHover, Color.white);
            _disabledTex = MakeBorderedTexture(ColDisabledFill, ColDisabledBorder);
            _fieldTex = MakeBorderedTexture(ColFieldOak, ColBronzeBorder);

            _windowStyle = new GUIStyle(GUI.skin.box) { normal = { background = _windowTex } };
            _sectionStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _sectionTex },
                border = new RectOffset(2, 2, 2, 2),
                padding = new RectOffset(10, 10, 8, 8)
            };

            _headerStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleLeft,
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColBrightGold }
            };

            _headerShadowStyle = new GUIStyle(_headerStyle)
            {
                normal = { textColor = ColDropShadow }
            };

            _subHeaderStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColBrightGold }
            };

            _bodyLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                normal = { textColor = ColWarmWhite }
            };

            _oakButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _tabTex, textColor = ColWarmWhite },
                hover = { background = _tabHoverTex, textColor = Color.white },
                active = { background = _tabActiveTex, textColor = Color.white }
            };

            _tabButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _tabTex, textColor = ColWarmWhite },
                hover = { background = _tabHoverTex, textColor = Color.white },
                active = { background = _tabActiveTex, textColor = Color.white }
            };

            _tabActiveStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _tabActiveTex, textColor = Color.white },
                hover = { background = _primaryHoverTex, textColor = Color.white },
                active = { background = _primaryHoverTex, textColor = Color.white }
            };

            _startBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _startTex, textColor = Color.white },
                hover = { background = _startHoverTex, textColor = Color.white },
                active = { background = _startHoverTex, textColor = Color.white }
            };

            _primaryBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _primaryTex, textColor = Color.white },
                hover = { background = _primaryHoverTex, textColor = Color.white },
                active = { background = _primaryHoverTex, textColor = Color.white }
            };

            _dangerBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _dangerTex, textColor = Color.white },
                hover = { background = _dangerHoverTex, textColor = Color.white },
                active = { background = _dangerHoverTex, textColor = Color.white }
            };

            _disabledBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _disabledTex, textColor = ColDisabledText },
                hover = { background = _disabledTex, textColor = ColDisabledText },
                active = { background = _disabledTex, textColor = ColDisabledText }
            };

            _toggleStyle = new GUIStyle(GUI.skin.toggle)
            {
                fontSize = 12,
                normal = { textColor = ColWarmWhite },
                onNormal = { textColor = ColBrightGold },
                hover = { textColor = ColBrightGold },
                onHover = { textColor = ColBrightGold }
            };

            _textFieldStyle = new GUIStyle(GUI.skin.textField)
            {
                fontSize = 12,
                border = new RectOffset(2, 2, 2, 2),
                padding = new RectOffset(6, 6, 4, 4),
                normal = { background = _fieldTex, textColor = ColWarmWhite },
                hover = { background = _fieldTex, textColor = ColWarmWhite },
                active = { background = _fieldTex, textColor = ColBrightGold },
                focused = { background = _fieldTex, textColor = ColBrightGold }
            };

            _mutedLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                wordWrap = true,
                normal = { textColor = ColSubtext }
            };

            _valueLabelStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColBrightGold }
            };

            _mutexOkStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColStatusOk }
            };

            _mutexWarnStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColStatusWarn }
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

        private static Texture2D MakeBorderedTexture(Color fillColor, Color borderColor)
        {
            const int size = 8;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool isBorder = x == 0 || y == 0 || x == size - 1 || y == size - 1;
                    tex.SetPixel(x, y, isBorder ? borderColor : fillColor);
                }
            }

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
    }
}
