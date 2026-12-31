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
    /// Styled in Weathered Valheim Dark Oak (#21160E / #18100A) + Hammered Gold (#C89B3C / #FFD97D) + Parchment (#F2E4C6).
    /// Tab 1: Match Setup (Mode, Dynamic Course Picker for built-in &amp; custom courses,
    ///        Capture Nearby Course zero-JSON builder row, Checkpoint Lives, AI Bots, Start/Practice/Stop + Mutex banner).
    /// Tab 2: Live Balance Studio (Profiles + categorized steppers + Valheim 1.0 Twists &amp; Polish toggles with live DR_BalanceSync).
    /// Tab 3: Per-Course Speedrun PB Leaderboards, Standings &amp; 4-Hotkey Reference.
    /// Guarded behind !GUIManager.IsHeadless().
    /// </summary>
    public static class DeathrunHostMenuModal
    {
        // Weathered Valheim Dark Oak + Hammered Gold + Parchment palette
        private static readonly Color ColDeepOakFrame = new Color(0.094f, 0.063f, 0.039f, 0.98f);      // #18100A
        private static readonly Color ColDarkOakPanel = new Color(0.129f, 0.086f, 0.055f, 0.96f);      // #21160E
        private static readonly Color ColSectionOak = new Color(0.102f, 0.068f, 0.043f, 0.95f);        // #1A110B
        private static readonly Color ColButtonOak = new Color(0.169f, 0.114f, 0.075f, 0.96f);         // #2B1D13
        private static readonly Color ColButtonOakHover = new Color(0.220f, 0.145f, 0.094f, 0.98f);    // #382518
        private static readonly Color ColGoldActiveFill = new Color(0.361f, 0.243f, 0.086f, 0.98f);    // #5C3E16
        private static readonly Color ColPrimaryGoldFill = new Color(0.490f, 0.345f, 0.118f, 0.98f);   // #7D581E
        private static readonly Color ColPrimaryGoldHover = new Color(0.608f, 0.435f, 0.153f, 1.00f);  // #9B6F27
        private static readonly Color ColDangerOakFill = new Color(0.392f, 0.118f, 0.090f, 0.98f);     // #641E17
        private static readonly Color ColDangerOakHover = new Color(0.510f, 0.157f, 0.118f, 1.00f);    // #82281E
        private static readonly Color ColFieldOak = new Color(0.078f, 0.051f, 0.031f, 0.98f);          // #140D08
        private static readonly Color ColHammeredGold = new Color(0.784f, 0.608f, 0.235f, 1.00f);      // #C89B3C
        private static readonly Color ColHammeredGoldDim = new Color(0.560f, 0.425f, 0.175f, 0.78f);
        private static readonly Color ColBrightGold = new Color(1.000f, 0.851f, 0.490f, 1.00f);        // #FFD97D
        private static readonly Color ColParchment = new Color(0.949f, 0.894f, 0.776f, 1.00f);         // #F2E4C6
        private static readonly Color ColMutedParchment = new Color(0.788f, 0.722f, 0.604f, 0.95f);    // #C9B89A
        private static readonly Color ColDropShadow = new Color(0.035f, 0.020f, 0.010f, 0.92f);
        private static readonly Color ColStatusOk = new Color(0.660f, 0.880f, 0.560f, 1.00f);
        private static readonly Color ColStatusWarn = new Color(1.000f, 0.490f, 0.360f, 1.00f);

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
            "3. Leaderboards & Controls"
        };

        private const float VenueReadinessRefreshIntervalSec = 2.0f;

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
        private static GUIStyle _primaryBtnStyle;
        private static GUIStyle _dangerBtnStyle;
        private static GUIStyle _toggleStyle;
        private static GUIStyle _textFieldStyle;
        private static GUIStyle _mutedLabelStyle;
        private static GUIStyle _valueLabelStyle;
        private static GUIStyle _mutexOkStyle;
        private static GUIStyle _mutexWarnStyle;

        private static Texture2D _frameTex;
        private static Texture2D _goldTrimTex;
        private static Texture2D _windowTex;
        private static Texture2D _sectionTex;
        private static Texture2D _tabTex;
        private static Texture2D _tabHoverTex;
        private static Texture2D _tabActiveTex;
        private static Texture2D _primaryTex;
        private static Texture2D _primaryHoverTex;
        private static Texture2D _dangerTex;
        private static Texture2D _dangerHoverTex;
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

                // Weathered Dark Oak outer frame (#18100A) + Hammered Gold border (#C89B3C) + Main Oak panel (#21160E)
                if (_frameTex != null)
                {
                    GUI.DrawTexture(new Rect(rect.x - 4f, rect.y - 4f, rect.width + 8f, rect.height + 8f), _frameTex);
                }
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
                    default:
                        DrawLeaderboardsAndControlsTab();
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
            Rect titleRect = GUILayoutUtility.GetRect(560f, 28f, GUILayout.ExpandWidth(true), GUILayout.Height(28f));
            GUI.Label(new Rect(titleRect.x + 1.5f, titleRect.y + 1.5f, titleRect.width, titleRect.height), title, _headerShadowStyle);
            GUI.Label(titleRect, title, _headerStyle);

            if (GUILayout.Button("Close [F8/Esc]", _oakButtonStyle, GUILayout.Width(122f), GUILayout.Height(26f)))
            {
                Close();
            }
            GUILayout.EndHorizontal();
        }

        private static void DrawGoldDivider(float width)
        {
            GUILayout.Space(3f);
            Rect lineRect = GUILayoutUtility.GetRect(width, 2f, GUILayout.ExpandWidth(true), GUILayout.Height(2f));
            if (_goldTrimTex != null)
            {
                Color prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, 0.55f);
                GUI.DrawTexture(new Rect(lineRect.x, lineRect.y, lineRect.width, 1f), _goldTrimTex);
                GUI.color = prev;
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
                summary = $"ACTIVE: {DeathrunStateMachine.CurrentMode} | Course: {DeathrunStateMachine.ActiveCourseName} | Phase: {DeathrunStateMachine.CurrentPhase} ({DeathrunStateMachine.PhaseRemainingSec:0.0}s) | Mutex: {owner}";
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
                if (GUILayout.Button(TabTitles[i], style, GUILayout.Height(30f)))
                {
                    _activeTab = i;
                }
            }
            GUILayout.EndHorizontal();
        }

        private static void DrawMatchSetupTab()
        {
            bool canControl = IsLocalHostOrOffline();

            _setupScroll = GUILayout.BeginScrollView(_setupScroll, GUILayout.ExpandHeight(true));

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
            if (GUILayout.Button("Refresh List", _oakButtonStyle, GUILayout.Width(105f), GUILayout.Height(22f)))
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
            GUILayout.Label("Placement:", _subHeaderStyle, GUILayout.Width(86f));
            for (int i = 0; i < PlacementModeOptions.Length; i++)
            {
                string opt = PlacementModeOptions[i];
                bool selected = string.Equals(activePlacement, opt, StringComparison.OrdinalIgnoreCase);
                if (GUILayout.Button(opt, selected ? _tabActiveStyle : _tabButtonStyle, GUILayout.Height(26f)))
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
            if (GUILayout.Button("Defend Right Here (Open-World Siege)", _primaryBtnStyle, GUILayout.Height(30f)))
            {
                RunHostOrRemoteCommand(new[] { "here" });
            }
            if (GUILayout.Button("Real Valheim Village Siege", _primaryBtnStyle, GUILayout.Height(30f)))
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
            GUILayout.Label("Name:", _bodyLabelStyle, GUILayout.Width(48f));
            _captureCourseName = GUILayout.TextField(_captureCourseName ?? string.Empty, 32, _textFieldStyle, GUILayout.Width(185f));
            GUILayout.Space(8f);
            GUILayout.Label("Mode:", _bodyLabelStyle, GUILayout.Width(44f));
            for (int i = 0; i < CaptureModeTokens.Length; i++)
            {
                GUIStyle st = _captureModeIndex == i ? _tabActiveStyle : _tabButtonStyle;
                if (GUILayout.Button(CaptureModeTokens[i], st, GUILayout.Width(74f), GUILayout.Height(24f)))
                {
                    _captureModeIndex = i;
                    captureToken = CaptureModeTokens[i];
                }
            }

            GUILayout.FlexibleSpace();
            GUI.enabled = isServerOrSolo;
            string captureBtnText = isServerOrSolo ? "Capture" : "Capture (Host / Server only)";
            float captureBtnWidth = isServerOrSolo ? 105f : 205f;
            if (GUILayout.Button(captureBtnText, _primaryBtnStyle, GUILayout.Width(captureBtnWidth), GUILayout.Height(26f)) && isServerOrSolo)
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
            if (GUILayout.Button($"START {_selectedMode.ToString().ToUpperInvariant()}", _primaryBtnStyle, GUILayout.Height(36f)))
            {
                string modeArg = ModeToCommandToken(_selectedMode);
                RunHostOrRemoteCommand(new[] { "start", modeArg, _selectedCourse, _selectedBotCount.ToString(CultureInfo.InvariantCulture) });
            }

            if (GUILayout.Button("STOP MATCH & RESTORE", _dangerBtnStyle, GUILayout.Width(210f), GUILayout.Height(36f)))
            {
                RunHostOrRemoteCommand(new[] { "stop" });
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Practice: Solo Runner vs AI Loki", _oakButtonStyle, GUILayout.Height(28f)))
            {
                RunHostOrRemoteCommand(new[] { "practice", "runner", _selectedMode == DeathrunGameMode.LokisGauntlet ? _selectedCourse : "BifrostRun" });
            }
            if (GUILayout.Button("Practice: Solo Loki vs AI Runners", _oakButtonStyle, GUILayout.Height(28f)))
            {
                RunHostOrRemoteCommand(new[] { "practice", "loki", _selectedMode == DeathrunGameMode.LokisGauntlet ? _selectedCourse : "BifrostRun" });
            }
            if (GUILayout.Button("Practice: Draugr Siege", _oakButtonStyle, GUILayout.Height(28f)))
            {
                RunHostOrRemoteCommand(new[] { "practice", "siege" });
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Practice: Knockback Derby", _oakButtonStyle, GUILayout.Height(28f)))
            {
                RunHostOrRemoteCommand(new[] { "practice", "derby" });
            }
            if (GUILayout.Button("Practice: Runic Spleef", _oakButtonStyle, GUILayout.Height(28f)))
            {
                RunHostOrRemoteCommand(new[] { "practice", "spleef" });
            }
            if (GUILayout.Button("Practice: Hot Potato", _oakButtonStyle, GUILayout.Height(28f)))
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
                if (GUILayout.Button(freeRunLabel, DeathrunStateMachine.IsFreeRunActive ? _tabActiveStyle : _oakButtonStyle, GUILayout.Height(28f)))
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
                if (GUILayout.Button(preset, _oakButtonStyle, GUILayout.Height(24f)))
                {
                    RunHostOrRemoteCommand(new[] { "profile", "load", preset });
                }
            }
            if (GUILayout.Button("Reset Defaults", _dangerBtnStyle, GUILayout.Height(24f)))
            {
                RunHostOrRemoteCommand(new[] { "profile", "reset" });
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Custom Profile:", _bodyLabelStyle, GUILayout.Width(105f));
            _profileNameInput = GUILayout.TextField(_profileNameInput ?? string.Empty, 32, _textFieldStyle, GUILayout.Width(180f));
            if (GUILayout.Button("Save Profile", _primaryBtnStyle, GUILayout.Width(110f)))
            {
                RunHostOrRemoteCommand(new[] { "profile", "save", _profileNameInput });
            }
            if (GUILayout.Button("Load Profile", _oakButtonStyle, GUILayout.Width(110f)))
            {
                RunHostOrRemoteCommand(new[] { "profile", "load", _profileNameInput });
            }
            if (GUILayout.Button("List Profiles", _oakButtonStyle, GUILayout.Width(110f)))
            {
                RunHostOrRemoteCommand(new[] { "profile", "list" });
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            _balanceScroll = GUILayout.BeginScrollView(_balanceScroll, GUILayout.ExpandHeight(true));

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
            GUILayout.Label("Wave 4 Forsaken Herald Boss Prefab", _bodyLabelStyle, GUILayout.ExpandWidth(true));
            GUI.enabled = isHost;
            bool isEikthyr = !string.Equals(bal.SiegeWave4HeraldPrefab, "Abomination", StringComparison.OrdinalIgnoreCase);
            if (GUILayout.Button("Eikthyr", isEikthyr ? _tabActiveStyle : _tabButtonStyle, GUILayout.Width(100f)))
            {
                ApplyBalanceChange(b => b.SiegeWave4HeraldPrefab = "Eikthyr");
            }
            if (GUILayout.Button("Abomination", !isEikthyr ? _tabActiveStyle : _tabButtonStyle, GUILayout.Width(100f)))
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
            _leaderboardScroll = GUILayout.BeginScrollView(_leaderboardScroll, GUILayout.ExpandHeight(true));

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
                    if (GUILayout.Button(course, selected ? _tabActiveStyle : _tabButtonStyle, GUILayout.Height(24f)))
                    {
                        _leaderboardCourse = course;
                    }
                }
                GUILayout.EndHorizontal();
            }

            List<PersonalBestEntry> pbs = DeathrunStateMachine.GetCourseLeaderboard(_leaderboardCourse);
            if (pbs.Count == 0)
            {
                GUILayout.Label($"No recorded Personal Bests on {_leaderboardCourse} yet. Finish a Loki's Gauntlet run to set a record!", _mutedLabelStyle);
            }
            else
            {
                for (int i = 0; i < pbs.Count && i < 10; i++)
                {
                    PersonalBestEntry e = pbs[i];
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"#{i + 1}", _subHeaderStyle, GUILayout.Width(36f));
                    GUILayout.Label(e.DisplayName, _bodyLabelStyle, GUILayout.Width(240f));
                    GUILayout.Label(FormatSplitTime(e.BestTimeSec), _valueLabelStyle, GUILayout.Width(110f));
                    GUILayout.Label(e.RecordedUtc, _mutedLabelStyle);
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.EndVertical();

            GUILayout.Space(8f);

            // 4-Hotkey Suite Reference
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("4 Conflict-Free Default Hotkeys (Zero Overlap With PropHunt / TTT / Flood)", _subHeaderStyle);

            string menuKey = DeathrunConfig.MenuKey != null ? DeathrunConfig.MenuKey.Value.ToString() : "F8";
            string scoreKey = DeathrunConfig.ScoreboardKey != null ? DeathrunConfig.ScoreboardKey.Value.ToString() : "F9";
            string actionKey = DeathrunConfig.ActionKey != null ? DeathrunConfig.ActionKey.Value.ToString() : "L";
            string secondaryKey = DeathrunConfig.SecondaryKey != null ? DeathrunConfig.SecondaryKey.Value.ToString() : "Semicolon";

            DrawHotkeyLine($"[{menuKey}]", "Host Setup & Live Balance Studio Modal (this menu)");
            DrawHotkeyLine($"[{scoreKey}]", "Toggle Live Match Scoreboard & Speedrun Splits overlay");
            DrawHotkeyLine($"[{actionKey}]", "Primary Action — Runner Grapple | Loki quick-fire trap | Siege repair (+80 HP / 8 nails) | Derby MelonBomb | Spleef Frost-Pick Chisel | Hot Potato pass Core");
            DrawHotkeyLine($"[{secondaryKey}]", "Secondary Action — Spectator orbit cycle (LMB/;) & Freecam (RMB) | Siege Undead class cycle | Derby & Spleef clutch Basalt pad | Hot Potato Smoke Juke Dash");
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
                    if (GUILayout.Button(course, st, GUILayout.Height(28f)))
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
            bool next = GUILayout.Toggle(value, " " + label, _toggleStyle, GUILayout.ExpandWidth(true));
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
            GUILayout.Label(keyLabel, _valueLabelStyle, GUILayout.Width(105f));
            GUILayout.Label(description, _mutedLabelStyle);
            GUILayout.EndHorizontal();
        }

        private static void DrawModeChoiceButton(string label, DeathrunGameMode mode, string defaultCourse)
        {
            GUIStyle st = _selectedMode == mode ? _tabActiveStyle : _tabButtonStyle;
            Rect btnRect = GUILayoutUtility.GetRect(120f, 34f, GUILayout.ExpandWidth(true), GUILayout.Height(34f));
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
            GUILayout.Label(label, _bodyLabelStyle, GUILayout.ExpandWidth(true));
            GUI.enabled = enabled && value > min;
            if (GUILayout.Button("[-]", _oakButtonStyle, GUILayout.Width(38f)))
            {
                onChanged(Mathf.Clamp(value - step, min, max));
            }
            GUI.enabled = true;
            GUILayout.Label(value.ToString(CultureInfo.InvariantCulture), _valueLabelStyle, GUILayout.Width(68f));
            GUI.enabled = enabled && value < max;
            if (GUILayout.Button("[+]", _oakButtonStyle, GUILayout.Width(38f)))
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
            GUILayout.Label(label, _bodyLabelStyle, GUILayout.ExpandWidth(true));
            GUI.enabled = enabled && value > min + 0.0001f;
            if (GUILayout.Button("[-]", _oakButtonStyle, GUILayout.Width(38f)))
            {
                float next = Mathf.Round((value - step) * 1000f) / 1000f;
                onChanged(Mathf.Clamp(next, min, max));
            }
            GUI.enabled = true;
            GUILayout.Label(value.ToString("0.##", CultureInfo.InvariantCulture), _valueLabelStyle, GUILayout.Width(68f));
            GUI.enabled = enabled && value < max - 0.0001f;
            if (GUILayout.Button("[+]", _oakButtonStyle, GUILayout.Width(38f)))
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

            _frameTex = MakeSolidTexture(ColDeepOakFrame);
            _goldTrimTex = MakeSolidTexture(ColHammeredGold);
            _windowTex = MakeSolidTexture(ColDarkOakPanel);
            _sectionTex = MakeBorderedTexture(ColSectionOak, new Color(ColHammeredGold.r, ColHammeredGold.g, ColHammeredGold.b, 0.42f));
            _tabTex = MakeBorderedTexture(ColButtonOak, ColHammeredGoldDim);
            _tabHoverTex = MakeBorderedTexture(ColButtonOakHover, ColHammeredGold);
            _tabActiveTex = MakeBorderedTexture(ColGoldActiveFill, ColBrightGold);
            _primaryTex = MakeBorderedTexture(ColPrimaryGoldFill, ColBrightGold);
            _primaryHoverTex = MakeBorderedTexture(ColPrimaryGoldHover, ColBrightGold);
            _dangerTex = MakeBorderedTexture(ColDangerOakFill, new Color(0.86f, 0.42f, 0.30f, 0.90f));
            _dangerHoverTex = MakeBorderedTexture(ColDangerOakHover, new Color(1.00f, 0.56f, 0.42f, 1.00f));
            _fieldTex = MakeBorderedTexture(ColFieldOak, ColHammeredGoldDim);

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
                normal = { textColor = ColHammeredGold }
            };

            _bodyLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                normal = { textColor = ColParchment }
            };

            _oakButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _tabTex, textColor = ColParchment },
                hover = { background = _tabHoverTex, textColor = ColBrightGold },
                active = { background = _tabActiveTex, textColor = ColBrightGold }
            };

            _tabButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _tabTex, textColor = ColParchment },
                hover = { background = _tabHoverTex, textColor = ColBrightGold },
                active = { background = _tabActiveTex, textColor = ColBrightGold }
            };

            _tabActiveStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _tabActiveTex, textColor = ColBrightGold },
                hover = { background = _tabActiveTex, textColor = ColBrightGold },
                active = { background = _tabActiveTex, textColor = ColBrightGold }
            };

            _primaryBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _primaryTex, textColor = ColParchment },
                hover = { background = _primaryHoverTex, textColor = Color.white },
                active = { background = _primaryHoverTex, textColor = Color.white }
            };

            _dangerBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _dangerTex, textColor = ColParchment },
                hover = { background = _dangerHoverTex, textColor = Color.white },
                active = { background = _dangerHoverTex, textColor = Color.white }
            };

            _toggleStyle = new GUIStyle(GUI.skin.toggle)
            {
                fontSize = 12,
                normal = { textColor = ColParchment },
                onNormal = { textColor = ColBrightGold },
                hover = { textColor = ColBrightGold },
                onHover = { textColor = ColBrightGold }
            };

            _textFieldStyle = new GUIStyle(GUI.skin.textField)
            {
                fontSize = 12,
                border = new RectOffset(2, 2, 2, 2),
                padding = new RectOffset(6, 6, 4, 4),
                normal = { background = _fieldTex, textColor = ColParchment },
                hover = { background = _fieldTex, textColor = ColParchment },
                active = { background = _fieldTex, textColor = ColBrightGold },
                focused = { background = _fieldTex, textColor = ColBrightGold }
            };

            _mutedLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                wordWrap = true,
                normal = { textColor = ColMutedParchment }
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
    }
}
