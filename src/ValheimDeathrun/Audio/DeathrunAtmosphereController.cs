using System;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Arena;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Audio
{
    /// <summary>
    /// Client-side dynamic Valheim 1.0 atmosphere controller for ValheimDeathrun:
    /// suppresses high-altitude sky wind roar via <see cref="AudioMan.SetIndoor"/>
    /// inside SE sky courses (Y &gt;= 5400m), drives authentic vanilla
    /// <see cref="MusicMan"/> orchestral combat cues during high-stakes phases
    /// (DraugrSiege Wave 4+ / Extraction, FinaleDuel, and KnockbackDerby Sudden Death),
    /// and enforces an eerie dark-twilight/night mist atmosphere via <see cref="EnvMan"/>
    /// during active <see cref="DeathrunGameMode.DraugrSiege"/> play phases.
    /// </summary>
    public static class DeathrunAtmosphereController
    {
        public const float SkyCourseWindSuppressMinY = 5400f;
        public const string CombatTrackKey = "combat";
        public const float SiegeNightDebugTime = 0.88f;
        public const string SiegeNightPreferredEnv = "Twilight_Clear";
        public const string SiegeNightFallbackEnv = "Misty";

        private const float MusicRefreshIntervalSec = 6.0f;

        private static bool _indoorOverrideActive;
        private static bool _priorIndoorState;
        private static bool _isInternalAudioCall;

        private static bool _musicOverrideActive;
        private static string _activeTrackKey = string.Empty;
        private static float _musicRefreshAccum;

        private static bool _siegeNightAtmosphereActive;
        private static string _priorForceEnv = string.Empty;
        private static bool _priorDebugTimeOfDay;
        private static float _priorDebugTime;
        private static string _activeSiegeNightEnv = string.Empty;

        public static bool IsIndoorOverrideActive => _indoorOverrideActive;

        public static bool IsMusicOverrideActive => _musicOverrideActive;

        public static string ActiveMusicTrack => _activeTrackKey;

        public static bool IsSiegeNightAtmosphereActive => _siegeNightAtmosphereActive;

        public static string ActiveSiegeNightEnvironment => _activeSiegeNightEnv;

        /// <summary>
        /// Pure decision helper determining whether the nighttime dark-twilight mist override
        /// should be active for <see cref="DeathrunGameMode.DraugrSiege"/>.
        /// Active during play phases (<see cref="DeathrunPhase.Prep"/>, <see cref="DeathrunPhase.Fortify"/>,
        /// <see cref="DeathrunPhase.Siege"/>, <see cref="DeathrunPhase.Extraction"/>,
        /// <see cref="DeathrunPhase.FinaleDuel"/>) and disabled in <see cref="DeathrunPhase.Idle"/>,
        /// <see cref="DeathrunPhase.Lobby"/>, and <see cref="DeathrunPhase.RoundEnd"/>.
        /// </summary>
        public static bool ShouldApplyNighttimeDraugrSiegeAtmosphere(
            bool isMatchActive,
            DeathrunGameMode mode,
            DeathrunPhase phase)
        {
            if (!isMatchActive || mode != DeathrunGameMode.DraugrSiege)
            {
                return false;
            }

            return phase == DeathrunPhase.Prep ||
                   phase == DeathrunPhase.Fortify ||
                   phase == DeathrunPhase.Siege ||
                   phase == DeathrunPhase.Extraction ||
                   phase == DeathrunPhase.FinaleDuel;
        }

        /// <summary>
        /// Pure decision helper determining whether an already-forced dramatic siege weather
        /// environment (e.g., <c>"ThunderStorm"</c> or <c>"Eikthyr"</c>) should be preserved
        /// instead of overwritten with the baseline nighttime mist environment.
        /// </summary>
        public static bool ShouldPreserveActiveSiegeEnvironment(string currentForceEnv)
        {
            if (string.IsNullOrEmpty(currentForceEnv))
            {
                return false;
            }

            return string.Equals(currentForceEnv, "ThunderStorm", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(currentForceEnv, "Eikthyr", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Pure decision helper returning the desired Valheim 1.0 <see cref="MusicMan"/> track key
        /// for the current match state, or <see cref="string.Empty"/> when vanilla music should resume.
        /// </summary>
        public static string ResolveDesiredMusicTrack(
            bool isMatchActive,
            DeathrunGameMode mode,
            DeathrunPhase phase,
            int siegeWave,
            bool isDerbySuddenDeath)
        {
            if (!isMatchActive)
            {
                return string.Empty;
            }

            if (phase == DeathrunPhase.Idle ||
                phase == DeathrunPhase.Lobby ||
                phase == DeathrunPhase.Prep ||
                phase == DeathrunPhase.RoundEnd)
            {
                return string.Empty;
            }

            if (phase == DeathrunPhase.Extraction || phase == DeathrunPhase.FinaleDuel)
            {
                return CombatTrackKey;
            }

            if (mode == DeathrunGameMode.DraugrSiege &&
                phase == DeathrunPhase.Siege &&
                siegeWave >= 4)
            {
                return CombatTrackKey;
            }

            if (phase == DeathrunPhase.DerbyActive && isDerbySuddenDeath)
            {
                return CombatTrackKey;
            }

            return string.Empty;
        }

        /// <summary>
        /// Pure decision helper determining whether high-altitude sky-course wind suppression
        /// should be active (Y &gt;= 5400m during an active match).
        /// </summary>
        public static bool ShouldSuppressSkyWind(bool isMatchActive, float localPlayerY)
        {
            return isMatchActive && localPlayerY >= SkyCourseWindSuppressMinY;
        }

        public static void UpdateAtmosphere(
            float dt,
            bool isMatchActive,
            DeathrunGameMode mode,
            DeathrunPhase phase,
            int siegeWave,
            bool isDerbySuddenDeath,
            bool enabled)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            // 0. Atmospheric Nighttime Meadhall Draugr Siege override (independent of dynamic audio toggle).
            if (ShouldApplyNighttimeDraugrSiegeAtmosphere(isMatchActive, mode, phase))
            {
                ApplySiegeNightAtmosphere();
            }
            else if (_siegeNightAtmosphereActive)
            {
                RestoreSiegeNightAtmosphere();
            }

            if (!isMatchActive || !enabled)
            {
                if (_indoorOverrideActive)
                {
                    ApplyIndoorWindSuppression(false);
                }

                if (_musicOverrideActive)
                {
                    ClearMusicOverride();
                }

                return;
            }

            // 1. Suppress high-altitude sky wind roar ONLY when CourseOrigin and player are at Y >= 5400m.
            Player local = Player.m_localPlayer;
            bool isSkyCourse = DeathrunCourseManager.CourseOrigin.y >= SkyCourseWindSuppressMinY;
            bool shouldSuppressWind = isSkyCourse &&
                                      local != null &&
                                      ShouldSuppressSkyWind(isMatchActive, local.transform.position.y);

            if (shouldSuppressWind)
            {
                ApplyIndoorWindSuppression(true);
            }
            else if (_indoorOverrideActive)
            {
                ApplyIndoorWindSuppression(false);
            }

            // 2. Drive MusicMan orchestral combat cue during Wave 4+, Extraction, FinaleDuel, or Derby Sudden Death.
            string desiredTrack = ResolveDesiredMusicTrack(
                isMatchActive,
                mode,
                phase,
                siegeWave,
                isDerbySuddenDeath);

            if (!string.IsNullOrEmpty(desiredTrack))
            {
                MusicMan music = MusicMan.instance;
                if (music != null)
                {
                    if (!_musicOverrideActive || !string.Equals(_activeTrackKey, desiredTrack, StringComparison.Ordinal))
                    {
                        _musicOverrideActive = true;
                        _activeTrackKey = desiredTrack;
                        _musicRefreshAccum = 0f;
                        music.LocationMusic(desiredTrack);
                        music.TriggerMusic(desiredTrack);
                        if (string.Equals(desiredTrack, CombatTrackKey, StringComparison.Ordinal))
                        {
                            music.ResetCombatTimer();
                        }
                    }
                    else
                    {
                        _musicRefreshAccum += dt > 0f ? dt : 0f;
                        if (_musicRefreshAccum >= MusicRefreshIntervalSec)
                        {
                            _musicRefreshAccum = 0f;
                            if (string.Equals(desiredTrack, CombatTrackKey, StringComparison.Ordinal))
                            {
                                music.ResetCombatTimer();
                            }

                            music.TriggerMusic(desiredTrack);
                        }
                    }
                }
            }
            else if (_musicOverrideActive)
            {
                ClearMusicOverride();
            }
        }

        public static void Reset()
        {
            if (GUIManager.IsHeadless())
            {
                _indoorOverrideActive = false;
                _priorIndoorState = false;
                _musicOverrideActive = false;
                _activeTrackKey = string.Empty;
                _musicRefreshAccum = 0f;
                _siegeNightAtmosphereActive = false;
                _priorForceEnv = string.Empty;
                _priorDebugTimeOfDay = false;
                _priorDebugTime = 0f;
                _activeSiegeNightEnv = string.Empty;
                return;
            }

            if (_indoorOverrideActive)
            {
                ApplyIndoorWindSuppression(false);
            }

            if (_musicOverrideActive)
            {
                ClearMusicOverride();
            }

            if (_siegeNightAtmosphereActive)
            {
                RestoreSiegeNightAtmosphere();
            }
        }

        private static string ResolveSiegeNightEnvironment(EnvMan envMan)
        {
            if (envMan != null && envMan.m_environments != null)
            {
                if (envMan.GetEnv(SiegeNightPreferredEnv) != null)
                {
                    return SiegeNightPreferredEnv;
                }

                if (envMan.GetEnv(SiegeNightFallbackEnv) != null)
                {
                    return SiegeNightFallbackEnv;
                }
            }

            return SiegeNightFallbackEnv;
        }

        private static void ApplySiegeNightAtmosphere()
        {
            EnvMan envMan = EnvMan.instance;
            if (envMan == null)
            {
                return;
            }

            if (!_siegeNightAtmosphereActive)
            {
                _priorForceEnv = envMan.m_forceEnv ?? string.Empty;
                _priorDebugTimeOfDay = envMan.m_debugTimeOfDay;
                _priorDebugTime = envMan.m_debugTime;
                _siegeNightAtmosphereActive = true;
            }

            if (string.IsNullOrEmpty(_activeSiegeNightEnv))
            {
                _activeSiegeNightEnv = ResolveSiegeNightEnvironment(envMan);
            }

            string resolvedEnv = _activeSiegeNightEnv;
            string currentForceEnv = envMan.m_forceEnv ?? string.Empty;

            if (!ShouldPreserveActiveSiegeEnvironment(currentForceEnv) &&
                !string.Equals(currentForceEnv, resolvedEnv, StringComparison.Ordinal))
            {
                envMan.SetForceEnvironment(resolvedEnv);
            }

            envMan.m_debugTimeOfDay = true;
            envMan.m_debugTime = SiegeNightDebugTime;
        }

        private static void RestoreSiegeNightAtmosphere()
        {
            string restoreForceEnv = _priorForceEnv ?? string.Empty;
            bool restoreDebugTimeOfDay = _priorDebugTimeOfDay;
            float restoreDebugTime = _priorDebugTime;

            _siegeNightAtmosphereActive = false;
            _priorForceEnv = string.Empty;
            _priorDebugTimeOfDay = false;
            _priorDebugTime = 0f;
            _activeSiegeNightEnv = string.Empty;

            EnvMan envMan = EnvMan.instance;
            if (envMan == null)
            {
                return;
            }

            envMan.SetForceEnvironment(restoreForceEnv);
            envMan.m_debugTimeOfDay = restoreDebugTimeOfDay;
            envMan.m_debugTime = restoreDebugTime;
        }

        private static void ApplyIndoorWindSuppression(bool suppress)
        {
            AudioMan audio = AudioMan.instance;

            if (suppress)
            {
                if (!_indoorOverrideActive && audio != null)
                {
                    _priorIndoorState = audio.m_indoor;
                }

                _indoorOverrideActive = true;
                if (audio == null || audio.m_indoor)
                {
                    return;
                }

                _isInternalAudioCall = true;
                try
                {
                    audio.SetIndoor(true);
                }
                finally
                {
                    _isInternalAudioCall = false;
                }

                return;
            }

            bool restoreIndoor = _priorIndoorState;
            _indoorOverrideActive = false;
            _priorIndoorState = false;

            if (audio == null)
            {
                return;
            }

            _isInternalAudioCall = true;
            try
            {
                audio.SetIndoor(restoreIndoor);
            }
            finally
            {
                _isInternalAudioCall = false;
            }
        }

        private static void ClearMusicOverride()
        {
            _musicOverrideActive = false;
            _activeTrackKey = string.Empty;
            _musicRefreshAccum = 0f;

            MusicMan music = MusicMan.instance;
            if (music == null)
            {
                return;
            }

            music.LocationMusic(string.Empty);
            music.Reset();
        }

        [HarmonyPatch(typeof(AudioMan), nameof(AudioMan.SetIndoor), new[] { typeof(bool) })]
        private static class AudioManSetIndoorPatch
        {
            private static void Prefix([HarmonyArgument(0)] ref bool indoor)
            {
                if (!_isInternalAudioCall && _indoorOverrideActive && !indoor)
                {
                    indoor = true;
                }
            }
        }
    }
}
