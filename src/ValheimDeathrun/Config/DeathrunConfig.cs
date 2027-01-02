using System;
using BepInEx.Configuration;
using UnityEngine;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Config
{
    /// <summary>
    /// BepInEx configuration bindings for ValheimDeathrun v1.1.1.
    /// Enforces the 4-mod coexistence hotkey contract (F8, F9, L, Semicolon) and SE sky sector (4096, 5600, -4096).
    /// </summary>
    public static class DeathrunConfig
    {
        // Controls (4 unique hotkeys, zero overlap with PropHunt / TTT / Flood)
        public static ConfigEntry<KeyCode> MenuKey { get; private set; }
        public static ConfigEntry<KeyCode> ScoreboardKey { get; private set; }
        public static ConfigEntry<KeyCode> ActionKey { get; private set; }
        public static ConfigEntry<KeyCode> SecondaryKey { get; private set; }

        /// <summary>
        /// Formats a Unity <see cref="KeyCode"/> into a concise, player-facing keycap string
        /// (e.g., <see cref="KeyCode.Semicolon"/> -&gt; ";", <see cref="KeyCode.Alpha1"/> -&gt; "1").
        /// </summary>
        public static string FormatKeyCode(KeyCode key)
        {
            return DeathrunKeyLabelHelper.FormatUnityKeyCodeInt((int)key, key.ToString());
        }

        public static string GetMenuKeyLabel() =>
            FormatKeyCode(MenuKey != null ? MenuKey.Value : KeyCode.F8);

        public static string GetScoreboardKeyLabel() =>
            FormatKeyCode(ScoreboardKey != null ? ScoreboardKey.Value : KeyCode.F9);

        public static string GetActionKeyLabel() =>
            FormatKeyCode(ActionKey != null ? ActionKey.Value : KeyCode.L);

        public static string GetSecondaryKeyLabel() =>
            FormatKeyCode(SecondaryKey != null ? SecondaryKey.Value : KeyCode.Semicolon);

        public static string GetUseKeyLabel()
        {
            if (Localization.instance != null)
            {
                string localized = Localization.instance.Localize("$KEY_Use");
                if (!string.IsNullOrWhiteSpace(localized) &&
                    localized.IndexOf("$KEY_Use", StringComparison.Ordinal) < 0)
                {
                    return localized.Trim();
                }
            }

            return "E";
        }

        /// <summary>
        /// Resolves Valheim's <c>$KEY_Use</c> localization token in Hoverable prompts safely,
        /// falling back to <c>"E"</c> when <see cref="Localization.instance"/> is unavailable.
        /// </summary>
        public static string LocalizeHoverText(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }

            string resolved = Localization.instance != null
                ? Localization.instance.Localize(raw)
                : raw.Replace("$KEY_Use", "E");
            return resolved.IndexOf("$KEY_Use", StringComparison.Ordinal) >= 0
                ? resolved.Replace("$KEY_Use", "E")
                : resolved;
        }

        // UI Scaling
        public static ConfigEntry<float> UiScale { get; private set; }

        // SE Sky Sector Origin & Placement Mode
        public static ConfigEntry<string> CoursePlacementMode { get; private set; }
        public static ConfigEntry<float> CourseCenterX { get; private set; }
        public static ConfigEntry<float> CourseAltitudeY { get; private set; }
        public static ConfigEntry<float> CourseCenterZ { get; private set; }

        // Match & Practice Defaults
        public static ConfigEntry<DeathrunGameMode> DefaultGameMode { get; private set; }
        public static ConfigEntry<string> DefaultCourseName { get; private set; }
        public static ConfigEntry<bool> EnableAiBotsInSolo { get; private set; }
        public static ConfigEntry<int> DefaultBotCount { get; private set; }
        public static ConfigEntry<bool> AutoChainRounds { get; private set; }
        public static ConfigEntry<bool> EnableCrashRecoverySnapshots { get; private set; }
        public static ConfigEntry<bool> EnableVerboseLogging { get; private set; }

        public static void Bind(ConfigFile config)
        {
            if (config == null)
            {
                return;
            }

            MenuKey = config.Bind(
                "Controls",
                "MenuKey",
                KeyCode.F8,
                "Opens the ValheimDeathrun Host Setup & Live Balance Studio modal.");

            ScoreboardKey = config.Bind(
                "Controls",
                "ScoreboardKey",
                KeyCode.F9,
                "Toggles the Deathrun round scoreboard and Personal Best overlay.");

            ActionKey = config.Bind(
                "Controls",
                "ActionKey",
                KeyCode.L,
                "Context action key: Loki quick-fire trap lever, Runner grapple cast, Siege barricade repair, or Derby MelonBomb drop.");

            SecondaryKey = config.Bind(
                "Controls",
                "SecondaryKey",
                KeyCode.Semicolon,
                "Secondary context key: Spectator target cycle, Siege Undead class cycle, or Derby clutch BombLava basalt pad.");

            UiScale = config.Bind(
                "UI",
                "UiScale",
                1.0f,
                new ConfigDescription(
                    "Multiplier for 1440p/4K HUD and modal scaling (0.75 - 2.0, default: 1.0).",
                    new AcceptableValueRange<float>(0.75f, 2.0f)));

            CoursePlacementMode = config.Bind(
                "Arena",
                "CoursePlacementMode",
                DeathrunGroundedMath.PlacementModeGrounded,
                new ConfigDescription(
                    "Where Deathrun arenas spawn: Grounded (biome terrain fortresses + coastal fjord viaducts & sea-coliseums, default), OpenWorld (host open-world Siege), or SkyCourseFallback (legacy Y=5600 sky arena).",
                    new AcceptableValueList<string>(
                        DeathrunGroundedMath.PlacementModeGrounded,
                        DeathrunGroundedMath.PlacementModeOpenWorld,
                        DeathrunGroundedMath.PlacementModeSkyFallback)));

            CourseCenterX = config.Bind(
                "SkyArena",
                "CourseCenterX",
                DeathrunConstants.CourseCenterX,
                "SE quadrant sky arena origin X coordinate (default 4096).");

            CourseAltitudeY = config.Bind(
                "SkyArena",
                "CourseAltitudeY",
                DeathrunConstants.CourseAltitudeY,
                "SE quadrant sky arena origin Y altitude (default 5600).");

            CourseCenterZ = config.Bind(
                "SkyArena",
                "CourseCenterZ",
                DeathrunConstants.CourseCenterZ,
                "SE quadrant sky arena origin Z coordinate (default -4096).");

            DefaultGameMode = config.Bind(
                "Match",
                "DefaultGameMode",
                DeathrunGameMode.LokisGauntlet,
                "Default game mode when starting a match without an explicit mode argument.");

            DefaultCourseName = config.Bind(
                "Match",
                "DefaultCourseName",
                "BifrostRun",
                "Default embedded course blueprint for Loki's Gauntlet.");

            EnableAiBotsInSolo = config.Bind(
                "Match",
                "EnableAiBotsInSolo",
                true,
                "Automatically spawn AI Loki / Runner / Derby bots when launching solo or with fewer than 2 players.");

            DefaultBotCount = config.Bind(
                "Match",
                "DefaultBotCount",
                3,
                new ConfigDescription(
                    "Default number of AI practice bots spawned in solo or low-player sessions.",
                    new AcceptableValueRange<int>(0, 11)));

            AutoChainRounds = config.Bind(
                "Match",
                "AutoChainRounds",
                true,
                "Automatically start the next round after RoundEnd instead of returning to Lobby.");

            EnableCrashRecoverySnapshots = config.Bind(
                "Safety",
                "EnableCrashRecoverySnapshots",
                true,
                "Persist pre-match player inventory/position snapshots to disk for automatic crash recovery on rejoin.");

            EnableVerboseLogging = config.Bind(
                "Diagnostics",
                "EnableVerboseLogging",
                false,
                "Emit verbose state machine, trap, and RPC debug logs.");
        }
    }
}
