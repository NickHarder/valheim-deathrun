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
    /// IMGUI HUD overlay for ValheimDeathrun v1.0.0:
    /// - Speedrun millisecond timer &amp; PB delta (-0.42s green / +1.15s red)
    /// - Grapple / Loki trap / Siege repair reticle hint
    /// - Draugr Siege Nail Budget, Wave 1-4 &amp; Extraction countdown HUD
    /// - Knockback Derby MelonBomb, Blast Range, Basalt Clutch &amp; Sudden Death HUD
    /// - [F9] Scoreboard overlay &amp; Spectator banner
    /// Guarded behind !GUIManager.IsHeadless().
    /// </summary>
    public static class DeathrunHudOverlay
    {
        private static bool _initialized;
        private static string _transientBannerText = string.Empty;
        private static float _transientBannerUntil;
        private static string _reticleHintText = string.Empty;
        private static bool _reticleHighlighted;

        private static GUIStyle _panelStyle;
        private static GUIStyle _topTitleStyle;
        private static GUIStyle _roleStyle;
        private static GUIStyle _timerStyle;
        private static GUIStyle _pbAheadStyle;
        private static GUIStyle _pbBehindStyle;
        private static GUIStyle _pbNeutralStyle;
        private static GUIStyle _reticleStyle;
        private static GUIStyle _reticleHotStyle;
        private static GUIStyle _bannerStyle;
        private static GUIStyle _spectatorStyle;
        private static GUIStyle _hotkeyStripStyle;
        private static GUIStyle _scoreHeaderStyle;
        private static GUIStyle _scoreRowStyle;
        private static Texture2D _panelTex;
        private static Texture2D _bannerTex;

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
            _reticleHintText = string.Empty;
            _reticleHighlighted = false;
        }

        public static void Dispose()
        {
            _initialized = false;
            IsScoreboardVisible = false;
            _transientBannerText = string.Empty;
            _reticleHintText = string.Empty;
            _panelStyle = null;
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

        public static void SetReticleHint(string hint, bool isHighlighted)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            _reticleHintText = hint ?? string.Empty;
            _reticleHighlighted = isHighlighted;
        }

        public static void OnGuiDraw()
        {
            if (GUIManager.IsHeadless() || !_initialized)
            {
                return;
            }

            bool inMatch = DeathrunStateMachine.IsMatchActive;
            bool showScoreboard = IsScoreboardVisible ||
                                  (inMatch && DeathrunStateMachine.CurrentPhase == DeathrunPhase.RoundEnd);

            if (!inMatch && !showScoreboard && Time.unscaledTime >= _transientBannerUntil)
            {
                return;
            }

            EnsureStyles();

            if (inMatch)
            {
                DrawTopStatusBar();
                DrawModeSpecificHud();
                DrawReticleHint();
                DrawSpectatorBanner();
                DrawHotkeyStrip();
            }

            if (!string.IsNullOrEmpty(_transientBannerText) && Time.unscaledTime < _transientBannerUntil)
            {
                DrawTransientBanner();
            }

            if (showScoreboard)
            {
                DrawScoreboardOverlay();
            }
        }

        private static void DrawTopStatusBar()
        {
            float barWidth = 560f;
            float barHeight = 56f;
            Rect rect = new Rect((Screen.width - barWidth) * 0.5f, 14f, barWidth, barHeight);
            GUI.Box(rect, GUIContent.none, _panelStyle);

            string modeLabel = FormatModeName(DeathrunStateMachine.CurrentMode);
            string phaseLabel = FormatPhaseLabel();
            string freeRunBadge = DeathrunStateMachine.IsFreeRunActive ? "  [FREE-RUN]" : string.Empty;
            string countdown = FormatMinutesSeconds(DeathrunStateMachine.PhaseRemainingSec);

            GUILayout.BeginArea(new Rect(rect.x + 12f, rect.y + 6f, rect.width - 24f, rect.height - 12f));
            GUILayout.Label($"{modeLabel}  •  {DeathrunStateMachine.ActiveCourseName}  •  {phaseLabel} ({countdown}){freeRunBadge}", _topTitleStyle);
            GUILayout.Label($"Role: {DeathrunStateMachine.LocalRole}   |   Alive: {CountAlivePlayers()}   |   Mode Phase: {DeathrunStateMachine.CurrentPhase}", _roleStyle);
            GUILayout.EndArea();
        }

        private static void DrawModeSpecificHud()
        {
            switch (DeathrunStateMachine.CurrentMode)
            {
                case DeathrunGameMode.LokisGauntlet:
                    DrawGauntletHud();
                    break;
                case DeathrunGameMode.DraugrSiege:
                    DrawSiegeHud();
                    break;
                case DeathrunGameMode.KnockbackDerby:
                    DrawDerbyHud();
                    break;
            }
        }

        private static void DrawGauntletHud()
        {
            float boxW = 248f;
            float boxH = 88f;
            Rect rect = new Rect(Screen.width - boxW - 18f, 16f, boxW, boxH);
            GUI.Box(rect, GUIContent.none, _panelStyle);

            GUILayout.BeginArea(new Rect(rect.x + 10f, rect.y + 8f, rect.width - 20f, rect.height - 16f));
            GUILayout.Label(FormatSplitTime(DeathrunStateMachine.RoundElapsedSec), _timerStyle);

            float pb = DeathrunStateMachine.LocalCoursePersonalBestSec;
            if (pb > 0f && DeathrunStateMachine.CurrentPhase == DeathrunPhase.Running)
            {
                float delta = DeathrunStateMachine.RoundElapsedSec - pb;
                string deltaText = delta <= 0f
                    ? string.Format(CultureInfo.InvariantCulture, "PB Delta: -{0:0.00}s (PB {1})", Mathf.Abs(delta), FormatSplitTime(pb))
                    : string.Format(CultureInfo.InvariantCulture, "PB Delta: +{0:0.00}s (PB {1})", delta, FormatSplitTime(pb));
                GUILayout.Label(deltaText, delta <= 0f ? _pbAheadStyle : _pbBehindStyle);
            }
            else if (pb > 0f)
            {
                GUILayout.Label("Course PB: " + FormatSplitTime(pb), _pbNeutralStyle);
            }
            else
            {
                GUILayout.Label("Course PB: --:--.---", _pbNeutralStyle);
            }

            if (DeathrunStateMachine.LocalRole == DeathrunRole.Runner)
            {
                int lives = DeathrunStateMachine.LocalLivesRemaining;
                string livesText = DeathrunBalanceConfig.Current.CheckpointLives > 0
                    ? $"Checkpoint Lives: {lives}  |  Basalt: {DeathrunStateMachine.LocalBasaltCharges}"
                    : $"Hardcore 1-Life  |  Basalt: {DeathrunStateMachine.LocalBasaltCharges}";
                GUILayout.Label(livesText, _roleStyle);
            }
            else if (DeathrunStateMachine.LocalRole == DeathrunRole.Loki)
            {
                GUILayout.Label("Loki Catwalk — [E] or [L] Fire Traps", _roleStyle);
            }

            GUILayout.EndArea();
        }

        private static void DrawSiegeHud()
        {
            float boxW = 280f;
            float boxH = 96f;
            Rect rect = new Rect(Screen.width - boxW - 18f, 16f, boxW, boxH);
            GUI.Box(rect, GUIContent.none, _panelStyle);

            GUILayout.BeginArea(new Rect(rect.x + 10f, rect.y + 8f, rect.width - 20f, rect.height - 16f));

            if (DeathrunStateMachine.CurrentPhase == DeathrunPhase.Fortify)
            {
                GUILayout.Label($"FORTIFY MEADHALL — {DeathrunStateMachine.PhaseRemainingSec:0.0}s", _topTitleStyle);
            }
            else if (DeathrunStateMachine.CurrentPhase == DeathrunPhase.Siege)
            {
                int wave = Mathf.Clamp(DeathrunStateMachine.ActiveWaveNumber, 1, 4);
                GUILayout.Label($"MIDNIGHT STORM — WAVE {wave} / 4", _pbBehindStyle);
            }
            else if (DeathrunStateMachine.CurrentPhase == DeathrunPhase.Extraction)
            {
                GUILayout.Label($"VALKYRIE EXTRACTION — {DeathrunStateMachine.PhaseRemainingSec:0.0}s!", _pbAheadStyle);
            }
            else
            {
                GUILayout.Label($"DRAUGR SIEGE — {DeathrunStateMachine.CurrentPhase}", _topTitleStyle);
            }

            if (DeathrunStateMachine.LocalRole == DeathrunRole.Undead)
            {
                GUILayout.Label($"Undead Class: {DeathrunStateMachine.LocalUndeadClass}", _pbBehindStyle);
                GUILayout.Label("Press [;] to cycle Undead class before respawn", _roleStyle);
            }
            else
            {
                int nails = DeathrunStateMachine.LocalNailsRemaining;
                int repairCost = DeathrunBalanceConfig.Current.SiegeRepairCostNails;
                int repairHp = Mathf.RoundToInt(DeathrunBalanceConfig.Current.SiegeRepairHpAmount);
                GUILayout.Label($"Nail Budget: {nails} Nails", _pbAheadStyle);
                GUILayout.Label($"[L] Repair Barricade (+{repairHp} HP / {repairCost} nails)", _roleStyle);
            }

            GUILayout.EndArea();
        }

        private static void DrawDerbyHud()
        {
            float boxW = 276f;
            float boxH = 96f;
            Rect rect = new Rect(Screen.width - boxW - 18f, 16f, boxW, boxH);
            GUI.Box(rect, GUIContent.none, _panelStyle);

            GUILayout.BeginArea(new Rect(rect.x + 10f, rect.y + 8f, rect.width - 20f, rect.height - 16f));

            bool suddenDeath = DeathrunStateMachine.CurrentPhase == DeathrunPhase.DerbyActive &&
                               DeathrunStateMachine.PhaseRemainingSec <= DeathrunBalanceConfig.Current.DerbySuddenDeathSec;
            if (suddenDeath)
            {
                GUILayout.Label($"SUDDEN DEATH! CRUMBLING ({DeathrunStateMachine.PhaseRemainingSec:0.0}s)", _pbBehindStyle);
            }
            else
            {
                GUILayout.Label($"KNOCKBACK DERBY — {FormatMinutesSeconds(DeathrunStateMachine.PhaseRemainingSec)}", _topTitleStyle);
            }

            int maxBombs = Math.Max(1, DeathrunStateMachine.LocalMaxBombs);
            int availBombs = Math.Max(0, maxBombs - DeathrunStateMachine.LocalActiveBombs);
            GUILayout.Label($"[L] MelonBombs: {availBombs}/{maxBombs}   |   Range: {DeathrunStateMachine.LocalBlastRange}", _pbAheadStyle);
            GUILayout.Label($"[;] Clutch Basalt Pad: {DeathrunStateMachine.LocalBasaltCharges}   |   Ice Skates: ON", _roleStyle);
            GUILayout.EndArea();
        }

        private static void DrawReticleHint()
        {
            if (string.IsNullOrEmpty(_reticleHintText))
            {
                return;
            }

            float w = 340f;
            float h = 28f;
            Rect rect = new Rect((Screen.width - w) * 0.5f, (Screen.height * 0.5f) + 26f, w, h);
            GUI.Label(rect, _reticleHintText, _reticleHighlighted ? _reticleHotStyle : _reticleStyle);
        }

        private static void DrawSpectatorBanner()
        {
            if (DeathrunStateMachine.LocalRole != DeathrunRole.Spectator)
            {
                return;
            }

            float w = 540f;
            float h = 42f;
            Rect rect = new Rect((Screen.width - w) * 0.5f, Screen.height - 84f, w, h);
            GUI.Box(rect, GUIContent.none, _panelStyle);
            string target = string.IsNullOrEmpty(DeathrunStateMachine.SpectatingTargetName)
                ? "Arena Overview"
                : DeathrunStateMachine.SpectatingTargetName;
            string secKey = DeathrunConfig.SecondaryKey != null ? DeathrunConfig.SecondaryKey.Value.ToString() : "Semicolon";
            GUI.Label(rect, $"SPECTATING: {target}  —  Press [{secKey}] to cycle target", _spectatorStyle);
        }

        private static void DrawHotkeyStrip()
        {
            string menuKey = DeathrunConfig.MenuKey != null ? DeathrunConfig.MenuKey.Value.ToString() : "F8";
            string scoreKey = DeathrunConfig.ScoreboardKey != null ? DeathrunConfig.ScoreboardKey.Value.ToString() : "F9";
            string actionKey = DeathrunConfig.ActionKey != null ? DeathrunConfig.ActionKey.Value.ToString() : "L";
            string secKey = DeathrunConfig.SecondaryKey != null ? DeathrunConfig.SecondaryKey.Value.ToString() : "Semicolon";

            string text = $"[{menuKey}] Menu   [{scoreKey}] Scoreboard   [{actionKey}] Action   [{secKey}] Secondary";
            Rect rect = new Rect(16f, Screen.height - 30f, 520f, 24f);
            GUI.Label(rect, text, _hotkeyStripStyle);
        }

        private static void DrawTransientBanner()
        {
            float w = 620f;
            float h = 44f;
            Rect rect = new Rect((Screen.width - w) * 0.5f, 82f, w, h);
            GUI.Box(rect, GUIContent.none, _bannerStyle);
            GUI.Label(rect, _transientBannerText, _bannerStyle);
        }

        private static void DrawScoreboardOverlay()
        {
            float w = Mathf.Min(700f, Screen.width - 40f);
            float h = Mathf.Min(420f, Screen.height - 120f);
            Rect rect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
            GUI.Box(rect, GUIContent.none, _panelStyle);

            GUILayout.BeginArea(new Rect(rect.x + 16f, rect.y + 12f, rect.width - 32f, rect.height - 24f));
            GUILayout.Label(
                $"VALHEIM DEATHRUN SCOREBOARD — {FormatModeName(DeathrunStateMachine.CurrentMode)} ({DeathrunStateMachine.ActiveCourseName})",
                _scoreHeaderStyle);
            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Player", _scoreHeaderStyle, GUILayout.Width(190f));
            GUILayout.Label("Role", _scoreHeaderStyle, GUILayout.Width(95f));
            GUILayout.Label("Status", _scoreHeaderStyle, GUILayout.Width(95f));
            GUILayout.Label("Mode Stat", _scoreHeaderStyle, GUILayout.Width(120f));
            GUILayout.Label("Wins", _scoreHeaderStyle, GUILayout.Width(55f));
            GUILayout.Label("Best Run", _scoreHeaderStyle, GUILayout.Width(95f));
            GUILayout.EndHorizontal();

            List<PlayerRecord> list = DeathrunStateMachine.CachedScoreboard;
            for (int i = 0; i < list.Count; i++)
            {
                PlayerRecord r = list[i];
                string name = r.IsBot ? r.DisplayName + " [BOT]" : r.DisplayName;
                string status = r.Extracted ? "EXTRACTED" : (r.IsAlive ? "ALIVE" : "OUT");
                string modeStat;
                if (DeathrunStateMachine.CurrentMode == DeathrunGameMode.DraugrSiege)
                {
                    modeStat = r.Role == DeathrunRole.Undead
                        ? r.SelectedUndeadClass.ToString()
                        : $"{r.NailsRemaining} nails";
                }
                else if (DeathrunStateMachine.CurrentMode == DeathrunGameMode.KnockbackDerby)
                {
                    modeStat = $"B:{r.MaxBombs} R:{r.BlastRange} S:{r.BasaltCharges}";
                }
                else
                {
                    modeStat = $"CP:{r.CheckpointIndex} L:{r.LivesRemaining}";
                }

                GUILayout.BeginHorizontal();
                GUILayout.Label(name, _scoreRowStyle, GUILayout.Width(190f));
                GUILayout.Label(r.Role.ToString(), _scoreRowStyle, GUILayout.Width(95f));
                GUILayout.Label(status, _scoreRowStyle, GUILayout.Width(95f));
                GUILayout.Label(modeStat, _scoreRowStyle, GUILayout.Width(120f));
                GUILayout.Label(r.RoundsWon.ToString(CultureInfo.InvariantCulture), _scoreRowStyle, GUILayout.Width(55f));
                GUILayout.Label(r.BestRunTimeSec > 0f ? FormatSplitTime(r.BestRunTimeSec) : "--", _scoreRowStyle, GUILayout.Width(95f));
                GUILayout.EndHorizontal();
            }

            GUILayout.EndArea();
        }

        private static int CountAlivePlayers()
        {
            List<PlayerRecord> list = DeathrunStateMachine.CachedScoreboard;
            int alive = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].IsAlive)
                {
                    alive++;
                }
            }

            return alive;
        }

        private static string FormatModeName(DeathrunGameMode mode)
        {
            switch (mode)
            {
                case DeathrunGameMode.DraugrSiege:
                    return "DRAUGR SIEGE";
                case DeathrunGameMode.KnockbackDerby:
                    return "KNOCKBACK DERBY";
                default:
                    return "LOKI'S GAUNTLET";
            }
        }

        private static string FormatPhaseLabel()
        {
            if (DeathrunStateMachine.CurrentPhase == DeathrunPhase.Siege)
            {
                return $"WAVE {Mathf.Clamp(DeathrunStateMachine.ActiveWaveNumber, 1, 4)}/4";
            }

            if (DeathrunStateMachine.CurrentPhase == DeathrunPhase.FinaleDuel)
            {
                return $"DUEL: {DeathrunStateMachine.ActiveFinaleMode}";
            }

            return DeathrunStateMachine.CurrentPhase.ToString().ToUpperInvariant();
        }

        private static string FormatMinutesSeconds(float sec)
        {
            float clamped = Mathf.Max(0f, sec);
            int total = Mathf.CeilToInt(clamped);
            int mins = total / 60;
            int rem = total % 60;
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
                normal = { textColor = new Color(0.38f, 0.96f, 0.48f, 1f) }
            };
            _pbBehindStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.42f, 0.36f, 1f) }
            };
            _pbNeutralStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 12,
                normal = { textColor = new Color(0.84f, 0.86f, 0.90f, 0.92f) }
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
