using System;
using System.Collections.Generic;
using System.Globalization;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using ValheimDeathrun.Match;

namespace ValheimDeathrun.UI
{
    /// <summary>
    /// [F8] 3-tab ValheimDeathrun Host Control &amp; Live Balance Studio modal.
    /// Tab 1: Match Setup (Mode, Course, Checkpoint Lives 0-3, AI Bots, Start/Practice/Stop + Mutex banner).
    /// Tab 2: Live Balance Studio (categorized [-]/[+] steppers + Profile Save/Load/Reset with live DR_BalanceSync).
    /// Tab 3: Per-Course Speedrun PB Leaderboards, Standings &amp; 4-Hotkey Reference.
    /// Guarded behind !GUIManager.IsHeadless().
    /// </summary>
    public static class DeathrunHostMenuModal
    {
        private static readonly string[] GauntletCourses =
        {
            "BifrostRun",
            "AshlandsForgeRun",
            "DeepNorthGlacierRun"
        };

        private static readonly string[] SiegeCourses =
        {
            "MeadhallHoldout"
        };

        private static readonly string[] DerbyCourses =
        {
            "GlacierDerbyGrid"
        };

        private static readonly string[] TabTitles =
        {
            "1. Match Setup",
            "2. Live Balance Studio",
            "3. Leaderboards & Controls"
        };

        private static bool _isBlockingInput;
        private static int _activeTab;
        private static DeathrunGameMode _selectedMode = DeathrunGameMode.LokisGauntlet;
        private static string _selectedCourse = "BifrostRun";
        private static string _leaderboardCourse = "BifrostRun";
        private static int _selectedBotCount = 3;
        private static string _profileNameInput = "PartyCustom";
        private static string _statusFeedback = string.Empty;
        private static Vector2 _balanceScroll;
        private static Vector2 _leaderboardScroll;

        private static GUIStyle _windowStyle;
        private static GUIStyle _sectionStyle;
        private static GUIStyle _headerStyle;
        private static GUIStyle _subHeaderStyle;
        private static GUIStyle _tabButtonStyle;
        private static GUIStyle _tabActiveStyle;
        private static GUIStyle _primaryBtnStyle;
        private static GUIStyle _dangerBtnStyle;
        private static GUIStyle _mutedLabelStyle;
        private static GUIStyle _valueLabelStyle;
        private static GUIStyle _mutexOkStyle;
        private static GUIStyle _mutexWarnStyle;
        private static Texture2D _windowTex;
        private static Texture2D _sectionTex;
        private static Texture2D _tabTex;
        private static Texture2D _tabActiveTex;
        private static Texture2D _primaryTex;
        private static Texture2D _dangerTex;

        public static bool IsOpen { get; private set; }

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
            else
            {
                Open();
            }
        }

        public static void Open()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (DeathrunConfig.DefaultBotCount != null && _selectedBotCount == 3)
            {
                _selectedBotCount = Mathf.Clamp(DeathrunConfig.DefaultBotCount.Value, 0, 11);
            }

            IsOpen = true;
            SetInputBlock(true);
        }

        public static void Close()
        {
            IsOpen = false;
            SetInputBlock(false);
        }

        public static void OnGuiDraw()
        {
            if (GUIManager.IsHeadless() || !IsOpen)
            {
                return;
            }

            if (Event.current != null &&
                Event.current.type == EventType.KeyDown &&
                Event.current.keyCode == KeyCode.Escape)
            {
                Close();
                Event.current.Use();
                return;
            }

            EnsureStyles();

            float width = Mathf.Min(860f, Screen.width - 36f);
            float height = Mathf.Min(640f, Screen.height - 36f);
            Rect rect = new Rect(
                (Screen.width - width) * 0.5f,
                (Screen.height - height) * 0.5f,
                width,
                height);

            GUI.Box(rect, GUIContent.none, _windowStyle);

            GUILayout.BeginArea(new Rect(rect.x + 18f, rect.y + 14f, rect.width - 36f, rect.height - 28f));

            DrawHeaderBar();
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

        private static void DrawHeaderBar()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"VALHEIM DEATHRUN v{DeathrunConstants.PluginVersion} — HOST & LIVE BALANCE STUDIO", _headerStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close [F8/Esc]", GUILayout.Width(115f), GUILayout.Height(26f)))
            {
                Close();
            }
            GUILayout.EndHorizontal();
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
                summary = $"READY (SE Sky Sector 4096, 5600, -4096) | Mutex Owner: {(string.IsNullOrEmpty(owner) ? "None (Free)" : owner)}";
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

            // Mode Selection
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Game Mode", _subHeaderStyle);
            GUILayout.BeginHorizontal();
            DrawModeChoiceButton("Loki's Gauntlet (Deathrun)", DeathrunGameMode.LokisGauntlet, "BifrostRun");
            DrawModeChoiceButton("Draugr Barricade Siege", DeathrunGameMode.DraugrSiege, "MeadhallHoldout");
            DrawModeChoiceButton("Ice-Skate Knockback Derby", DeathrunGameMode.KnockbackDerby, "GlacierDerbyGrid");
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.Space(8f);

            // Course Selection
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Course / Arena Blueprint", _subHeaderStyle);
            string[] courses = GetCoursesForMode(_selectedMode);
            GUILayout.BeginHorizontal();
            for (int i = 0; i < courses.Length; i++)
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
                v =>
                {
                    bal.CheckpointLives = v;
                    DeathrunStateMachine.NotifyHostBalanceMutated();
                });

            DrawIntStepperRow(
                "AI Practice Bots (Loki TrapBot / Runner Bots / Derby Skaters)",
                _selectedBotCount,
                0,
                8,
                1,
                true,
                v => _selectedBotCount = v);

            GUILayout.EndVertical();

            GUILayout.Space(10f);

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
            if (GUILayout.Button("Practice: Solo Runner vs AI Loki", GUILayout.Height(28f)))
            {
                RunHostOrRemoteCommand(new[] { "practice", "runner", _selectedMode == DeathrunGameMode.LokisGauntlet ? _selectedCourse : "BifrostRun" });
            }
            if (GUILayout.Button("Practice: Solo Loki vs AI Runners", GUILayout.Height(28f)))
            {
                RunHostOrRemoteCommand(new[] { "practice", "loki", _selectedMode == DeathrunGameMode.LokisGauntlet ? _selectedCourse : "BifrostRun" });
            }
            if (GUILayout.Button("Practice: Draugr Siege", GUILayout.Height(28f)))
            {
                RunHostOrRemoteCommand(new[] { "practice", "siege" });
            }
            if (GUILayout.Button("Practice: Knockback Derby", GUILayout.Height(28f)))
            {
                RunHostOrRemoteCommand(new[] { "practice", "derby" });
            }
            GUILayout.EndHorizontal();

            if (DeathrunStateMachine.IsMatchActive && DeathrunStateMachine.CurrentMode == DeathrunGameMode.LokisGauntlet)
            {
                GUILayout.Space(6f);
                string freeRunLabel = DeathrunStateMachine.IsFreeRunActive
                    ? "Free-Run: ENABLED (Click to Disable)"
                    : "Declare Loki Free-Run (Disables Traps)";
                if (GUILayout.Button(freeRunLabel, GUILayout.Height(28f)))
                {
                    RunHostOrRemoteCommand(new[] { "freerun" });
                }
            }

            GUILayout.EndVertical();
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
                if (GUILayout.Button(preset, GUILayout.Height(24f)))
                {
                    RunHostOrRemoteCommand(new[] { "profile", "load", preset });
                }
            }
            if (GUILayout.Button("Reset Defaults", GUILayout.Height(24f)))
            {
                RunHostOrRemoteCommand(new[] { "profile", "reset" });
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Custom Profile:", GUILayout.Width(105f));
            _profileNameInput = GUILayout.TextField(_profileNameInput ?? string.Empty, 32, GUILayout.Width(180f));
            if (GUILayout.Button("Save Profile", GUILayout.Width(110f)))
            {
                RunHostOrRemoteCommand(new[] { "profile", "save", _profileNameInput });
            }
            if (GUILayout.Button("Load Profile", GUILayout.Width(110f)))
            {
                RunHostOrRemoteCommand(new[] { "profile", "load", _profileNameInput });
            }
            if (GUILayout.Button("List Profiles", GUILayout.Width(110f)))
            {
                RunHostOrRemoteCommand(new[] { "profile", "list" });
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            _balanceScroll = GUILayout.BeginScrollView(_balanceScroll, GUILayout.ExpandHeight(true));

            // Section 1: Gauntlet & Traps
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Gauntlet & Traps", _subHeaderStyle);
            DrawFloatStepperRow("Prep Duration (s)", bal.PrepDurationSec, 2f, 60f, 1f, isHost, v => { bal.PrepDurationSec = v; MutateBalance(); });
            DrawFloatStepperRow("Gauntlet Duration (s)", bal.GauntletDurationSec, 60f, 600f, 15f, isHost, v => { bal.GauntletDurationSec = v; MutateBalance(); });
            DrawIntStepperRow("Checkpoint Lives", bal.CheckpointLives, 0, 5, 1, isHost, v => { bal.CheckpointLives = v; MutateBalance(); });
            DrawIntStepperRow("Loki 2-Player Ratio Threshold", bal.LokiRatioThreshold, 2, 16, 1, isHost, v => { bal.LokiRatioThreshold = v; MutateBalance(); });
            DrawFloatStepperRow("Loki Catwalk Speed Multiplier", bal.LokiCatwalkSpeedMultiplier, 1.0f, 2.5f, 0.05f, isHost, v => { bal.LokiCatwalkSpeedMultiplier = v; MutateBalance(); });
            DrawFloatStepperRow("Trap Cooldown Scale", bal.TrapCooldownScale, 0.25f, 3.0f, 0.05f, isHost, v => { bal.TrapCooldownScale = v; MutateBalance(); });
            DrawFloatStepperRow("Thor Lightning Telegraph (s)", bal.ThorTelegraphSec, 0.4f, 3.0f, 0.1f, isHost, v => { bal.ThorTelegraphSec = v; MutateBalance(); });
            DrawFloatStepperRow("AI Loki Reaction Delay (s)", bal.BotLokiReactionDelaySec, 0.05f, 1.5f, 0.05f, isHost, v => { bal.BotLokiReactionDelaySec = v; MutateBalance(); });
            DrawFloatStepperRow("Crowbar Shove Knockback Mult", bal.CrowbarShoveMultiplier, 0.5f, 6.0f, 0.2f, isHost, v => { bal.CrowbarShoveMultiplier = v; MutateBalance(); });
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // Section 2: Runner Physics
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Runner Physics & Gadgets", _subHeaderStyle);
            DrawFloatStepperRow("Runner Air Control", bal.RunnerAirControl, 0.1f, 1.5f, 0.05f, isHost, v => { bal.RunnerAirControl = v; MutateBalance(); });
            DrawFloatStepperRow("Runner Stamina Cost Mult", bal.RunnerStaminaCostMultiplier, 0.0f, 1.5f, 0.05f, isHost, v => { bal.RunnerStaminaCostMultiplier = v; MutateBalance(); });
            DrawFloatStepperRow("Gauntlet Basalt Pad Lifetime (s)", bal.BasaltPadLifetimeSec, 2.0f, 20.0f, 1.0f, isHost, v => { bal.BasaltPadLifetimeSec = v; MutateBalance(); });
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // Section 3: Draugr Barricade Siege
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Draugr Barricade Siege", _subHeaderStyle);
            DrawFloatStepperRow("Fortify Daylight Duration (s)", bal.SiegeFortifyDurationSec, 15f, 180f, 5f, isHost, v => { bal.SiegeFortifyDurationSec = v; MutateBalance(); });
            DrawFloatStepperRow("Midnight Siege Duration (s)", bal.SiegeNightDurationSec, 60f, 360f, 15f, isHost, v => { bal.SiegeNightDurationSec = v; MutateBalance(); });
            DrawFloatStepperRow("Valkyrie Extraction Window (s)", bal.SiegeExtractionDurationSec, 10f, 90f, 5f, isHost, v => { bal.SiegeExtractionDurationSec = v; MutateBalance(); });
            DrawIntStepperRow("Starting Nail Budget", bal.SiegeStartingNails, 40, 1000, 20, isHost, v => { bal.SiegeStartingNails = v; MutateBalance(); });
            DrawIntStepperRow("Repair Nail Cost", bal.SiegeRepairCostNails, 1, 40, 1, isHost, v => { bal.SiegeRepairCostNails = v; MutateBalance(); });
            DrawFloatStepperRow("Repair HP Restored", bal.SiegeRepairHpAmount, 20f, 300f, 10f, isHost, v => { bal.SiegeRepairHpAmount = v; MutateBalance(); });
            DrawFloatStepperRow("Player Undead Respawn (s)", bal.SiegeUndeadRespawnSec, 1f, 20f, 0.5f, isHost, v => { bal.SiegeUndeadRespawnSec = v; MutateBalance(); });
            DrawFloatStepperRow("AI Horde Spawn Scale", bal.SiegeHordeScale, 0.25f, 3.0f, 0.1f, isHost, v => { bal.SiegeHordeScale = v; MutateBalance(); });
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // Section 4: Ice-Skate Knockback Derby
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Ice-Skate & Basalt Knockback Derby", _subHeaderStyle);
            DrawFloatStepperRow("Derby Round Duration (s)", bal.DerbyDurationSec, 30f, 240f, 10f, isHost, v => { bal.DerbyDurationSec = v; MutateBalance(); });
            DrawFloatStepperRow("Sudden Death Threshold (s)", bal.DerbySuddenDeathSec, 5f, 90f, 5f, isHost, v => { bal.DerbySuddenDeathSec = v; MutateBalance(); });
            DrawFloatStepperRow("MelonBomb Fuse (s)", bal.DerbyBombFuseSec, 0.5f, 5.0f, 0.1f, isHost, v => { bal.DerbyBombFuseSec = v; MutateBalance(); });
            DrawIntStepperRow("Starter Blast Range (tiles)", bal.DerbyDefaultBlastRange, 1, 6, 1, isHost, v => { bal.DerbyDefaultBlastRange = v; MutateBalance(); });
            DrawIntStepperRow("Starter Max MelonBombs", bal.DerbyDefaultMaxBombs, 1, 5, 1, isHost, v => { bal.DerbyDefaultMaxBombs = v; MutateBalance(); });
            DrawFloatStepperRow("Powerup Drop Chance", bal.DerbyPowerupDropChance, 0.0f, 1.0f, 0.04f, isHost, v => { bal.DerbyPowerupDropChance = v; MutateBalance(); });
            DrawFloatStepperRow("Knockback Multiplier", bal.DerbyKnockbackMultiplier, 0.5f, 6.0f, 0.2f, isHost, v => { bal.DerbyKnockbackMultiplier = v; MutateBalance(); });
            DrawFloatStepperRow("Clutch Basalt Pad Lifetime (s)", bal.DerbyBasaltPadLifetimeSec, 2.0f, 25.0f, 1.0f, isHost, v => { bal.DerbyBasaltPadLifetimeSec = v; MutateBalance(); });
            GUILayout.EndVertical();

            GUILayout.EndScrollView();
        }

        private static void DrawLeaderboardsAndControlsTab()
        {
            _leaderboardScroll = GUILayout.BeginScrollView(_leaderboardScroll, GUILayout.ExpandHeight(true));

            // Speedrun PB Table
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Speedrun Personal Best Leaderboards", _subHeaderStyle);
            GUILayout.BeginHorizontal();
            for (int i = 0; i < GauntletCourses.Length; i++)
            {
                string course = GauntletCourses[i];
                bool selected = string.Equals(_leaderboardCourse, course, StringComparison.OrdinalIgnoreCase);
                if (GUILayout.Button(course, selected ? _tabActiveStyle : _tabButtonStyle, GUILayout.Height(24f)))
                {
                    _leaderboardCourse = course;
                }
            }
            GUILayout.EndHorizontal();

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
                    GUILayout.Label($"#{i + 1}", GUILayout.Width(36f));
                    GUILayout.Label(e.DisplayName, GUILayout.Width(240f));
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
            DrawHotkeyLine($"[{actionKey}]", "Primary Action — Runner GrapplingPoint swing | Loki quick-fire trap lever | Siege barricade repair (+80 HP / 8 nails) | Derby drop MelonBomb");
            DrawHotkeyLine($"[{secondaryKey}]", "Secondary Action — Spectator camera target cycle | Siege Undead class cycle | Derby clutch BombLava basalt save pad");
            GUILayout.EndVertical();

            GUILayout.EndScrollView();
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
            if (GUILayout.Button(label, st, GUILayout.Height(30f)))
            {
                _selectedMode = mode;
                _selectedCourse = defaultCourse;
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
            GUILayout.Label(label, GUILayout.ExpandWidth(true));
            GUI.enabled = enabled && value > min;
            if (GUILayout.Button("[-]", GUILayout.Width(38f)))
            {
                onChanged(Mathf.Clamp(value - step, min, max));
            }
            GUI.enabled = true;
            GUILayout.Label(value.ToString(CultureInfo.InvariantCulture), _valueLabelStyle, GUILayout.Width(68f));
            GUI.enabled = enabled && value < max;
            if (GUILayout.Button("[+]", GUILayout.Width(38f)))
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
            GUILayout.Label(label, GUILayout.ExpandWidth(true));
            GUI.enabled = enabled && value > min + 0.0001f;
            if (GUILayout.Button("[-]", GUILayout.Width(38f)))
            {
                float next = Mathf.Round((value - step) * 1000f) / 1000f;
                onChanged(Mathf.Clamp(next, min, max));
            }
            GUI.enabled = true;
            GUILayout.Label(value.ToString("0.##", CultureInfo.InvariantCulture), _valueLabelStyle, GUILayout.Width(68f));
            GUI.enabled = enabled && value < max - 0.0001f;
            if (GUILayout.Button("[+]", GUILayout.Width(38f)))
            {
                float next = Mathf.Round((value + step) * 1000f) / 1000f;
                onChanged(Mathf.Clamp(next, min, max));
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        private static void MutateBalance()
        {
            DeathrunStateMachine.NotifyHostBalanceMutated();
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

        private static bool IsLocalHostOrOffline()
        {
            return ZNet.instance == null || ZNet.instance.IsServer();
        }

        private static string[] GetCoursesForMode(DeathrunGameMode mode)
        {
            switch (mode)
            {
                case DeathrunGameMode.DraugrSiege:
                    return SiegeCourses;
                case DeathrunGameMode.KnockbackDerby:
                    return DerbyCourses;
                default:
                    return GauntletCourses;
            }
        }

        private static string ModeToCommandToken(DeathrunGameMode mode)
        {
            switch (mode)
            {
                case DeathrunGameMode.DraugrSiege:
                    return "siege";
                case DeathrunGameMode.KnockbackDerby:
                    return "derby";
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

            _windowTex = MakeSolidTexture(new Color(0.06f, 0.07f, 0.10f, 0.95f));
            _sectionTex = MakeSolidTexture(new Color(0.11f, 0.13f, 0.18f, 0.90f));
            _tabTex = MakeSolidTexture(new Color(0.16f, 0.18f, 0.24f, 0.95f));
            _tabActiveTex = MakeSolidTexture(new Color(0.64f, 0.43f, 0.12f, 0.98f));
            _primaryTex = MakeSolidTexture(new Color(0.16f, 0.56f, 0.30f, 0.96f));
            _dangerTex = MakeSolidTexture(new Color(0.68f, 0.18f, 0.16f, 0.96f));

            _windowStyle = new GUIStyle(GUI.skin.box) { normal = { background = _windowTex } };
            _sectionStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _sectionTex },
                padding = new RectOffset(10, 10, 8, 8)
            };

            _headerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.86f, 0.42f, 1f) }
            };

            _subHeaderStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.96f, 0.82f, 0.45f, 1f) }
            };

            _tabButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { background = _tabTex, textColor = Color.white },
                hover = { background = _tabActiveTex, textColor = Color.white }
            };

            _tabActiveStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { background = _tabActiveTex, textColor = Color.white },
                hover = { background = _tabActiveTex, textColor = Color.white }
            };

            _primaryBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { background = _primaryTex, textColor = Color.white },
                hover = { background = _primaryTex, textColor = Color.white }
            };

            _dangerBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { background = _dangerTex, textColor = Color.white },
                hover = { background = _dangerTex, textColor = Color.white }
            };

            _mutedLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                wordWrap = true,
                normal = { textColor = new Color(0.84f, 0.85f, 0.88f, 0.95f) }
            };

            _valueLabelStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.55f, 0.94f, 1.0f, 1f) }
            };

            _mutexOkStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.52f, 0.95f, 0.58f, 1f) }
            };

            _mutexWarnStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.45f, 0.35f, 1f) }
            };
        }

        private static Texture2D MakeSolidTexture(Color color)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }
    }
}
