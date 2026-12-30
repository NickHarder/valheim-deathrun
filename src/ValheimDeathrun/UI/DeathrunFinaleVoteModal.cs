using System;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using ValheimDeathrun.Match;

namespace ValheimDeathrun.UI
{
    /// <summary>
    /// Valhalla End-Portal 1v1 Finale Selector modal for Loki's Gauntlet.
    /// Presents all 4 core duel arenas plus the 5th Valheim 1.0 Asksvin Sky Joust arena
    /// when <see cref="DeathrunBalanceData.EnableAsksvinSkyJoustFinale"/> is enabled.
    /// Guarded behind !GUIManager.IsHeadless().
    /// </summary>
    public static class DeathrunFinaleVoteModal
    {
        private struct FinaleOptionInfo
        {
            public DeathrunFinaleMode Mode;
            public string Title;
            public string Tagline;
            public string Details;
        }

        private static readonly FinaleOptionInfo[] AllOptions =
        {
            new FinaleOptionInfo
            {
                Mode = DeathrunFinaleMode.CrowbarShoveBridge,
                Title = "1. Crowbar Shove Bridge",
                Tagline = "3m Sky Bridge • 2.4x Sledge Knockback • Zero Damage",
                Details = "Both duelists wield high-knockback iron sledges on a razor-thin sky span. Shove your rival into the void!"
            },
            new FinaleOptionInfo
            {
                Mode = DeathrunFinaleMode.CatapultBasketDuel,
                Title = "2. Catapult Basket Duel",
                Tagline = "Twin Valheim 1.0 Catapults • Airborne Ring-Out",
                Details = "Fire siege boulders or dive into opposing Catapult baskets to shatter platforms and launch your opponent sky-high!"
            },
            new FinaleOptionInfo
            {
                Mode = DeathrunFinaleMode.InstagibArbalest,
                Title = "3. Instagib Arbalest",
                Tagline = "Low-Cover Pillars • 1-Shot Kill • 1.4s Fast Reload",
                Details = "Precision Crossbow Arbalest duel with lethal 999 PvP bolts and tight stone cover. One clean shot ends the round."
            },
            new FinaleOptionInfo
            {
                Mode = DeathrunFinaleMode.VikingKnifePit,
                Title = "4. Viking Knife Pit",
                Tagline = "Octagon Melee Pit • Silver Knives • 100 HP",
                Details = "Pure close-quarters melee with matched Silver Knives, 100 HP, and boosted sprint & dodge mobility."
            },
            new FinaleOptionInfo
            {
                Mode = DeathrunFinaleMode.AsksvinSkyJoust,
                Title = "5. Asksvin Sky Joust",
                Tagline = "Saddled Asksvin Mounts • 2.8x Charge Knockback • Sky Causeway",
                Details = "Ride armored Ashlands Asksvins across a floating sky causeway and unseat or charge your rival into the abyss!"
            }
        };

        private static readonly GUILayoutOption[] OptIcon54 = { GUILayout.Width(54f), GUILayout.Height(54f) };
        private static bool _isBlockingInput;
        private static Vector2 _cardsScroll;
        private static GUIStyle _windowStyle;
        private static GUIStyle _titleStyle;
        private static GUIStyle _timerStyle;
        private static GUIStyle _cardBoxStyle;
        private static GUIStyle _optionTitleStyle;
        private static GUIStyle _optionTagStyle;
        private static GUIStyle _optionDescStyle;
        private static GUIStyle _selectButtonStyle;
        private static Texture2D _bgTex;
        private static Texture2D _cardTex;
        private static Texture2D _btnTex;
        private static Texture2D _btnHoverTex;

        public static bool IsOpen { get; private set; }
        public static float RemainingSec { get; private set; }
        public static DeathrunFinaleMode? SelectedMode { get; private set; }

        public static void Open(float countdownSec)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            IsOpen = true;
            RemainingSec = Mathf.Max(1f, countdownSec);
            SelectedMode = null;
            SetInputBlock(true);
        }

        public static void Close()
        {
            IsOpen = false;
            RemainingSec = 0f;
            SetInputBlock(false);
        }

        public static void TickCountdown(float dt)
        {
            if (!IsOpen)
            {
                return;
            }

            RemainingSec = Mathf.Max(0f, RemainingSec - Mathf.Max(0f, dt));
            if (RemainingSec <= 0f)
            {
                Close();
            }
        }

        public static void OnGuiDraw()
        {
            if (GUIManager.IsHeadless() || !IsOpen)
            {
                return;
            }

            if (DeathrunStateMachine.CurrentPhase != DeathrunPhase.FinaleSelect || Menu.IsVisible())
            {
                Close();
                return;
            }

            // Sync remaining countdown from state machine if server updated it.
            if (DeathrunStateMachine.PhaseRemainingSec > 0f)
            {
                RemainingSec = DeathrunStateMachine.PhaseRemainingSec;
            }

            bool includeAsksvinJoust = DeathrunBalanceConfig.Current.EnableAsksvinSkyJoustFinale;
            int optionCount = includeAsksvinJoust ? AllOptions.Length : AllOptions.Length - 1;

            HandleKeyboardShortcuts(includeAsksvinJoust);
            if (!IsOpen)
            {
                return;
            }

            EnsureStyles();

            Matrix4x4 prevMatrix = DeathrunHudOverlay.BeginGuiScale(out float vw, out float vh);
            try
            {
                float width = Mathf.Min(720f, vw - 40f);
                float height = Mathf.Min(includeAsksvinJoust ? 640f : 540f, vh - 32f);
                Rect panelRect = new Rect(
                    (vw - width) * 0.5f,
                    (vh - height) * 0.5f,
                    width,
                    height);

                GUI.Box(panelRect, GUIContent.none, _windowStyle);

                GUILayout.BeginArea(new Rect(panelRect.x + 20f, panelRect.y + 16f, panelRect.width - 40f, panelRect.height - 32f));

                GUILayout.Label("VALHALLA END-PORTAL — SELECT 1v1 FINALE DUEL", _titleStyle);
                string keyRange = includeAsksvinJoust ? "[1]-[5]" : "[1]-[4]";
                GUILayout.Label(
                    $"Choose Loki's fate within {RemainingSec:0.0}s (keys {keyRange} or click) — auto-picks random on timeout",
                    _timerStyle);

                GUILayout.Space(10f);

                _cardsScroll = GUILayout.BeginScrollView(_cardsScroll, GUILayout.ExpandHeight(true));
                for (int i = 0; i < optionCount; i++)
                {
                    FinaleOptionInfo opt = AllOptions[i];
                    GUILayout.BeginVertical(_cardBoxStyle);
                    GUILayout.BeginHorizontal();

                    Rect iconSlot = GUILayoutUtility.GetRect(54f, 54f, OptIcon54);
                    DeathrunIconAtlas.DrawIcon(
                        new Rect(iconSlot.x + 3f, iconSlot.y + 3f, 48f, 48f),
                        DeathrunIconAtlas.GetFinaleKey(opt.Mode));

                    GUILayout.Space(10f);

                    GUILayout.BeginVertical();
                    GUILayout.Label(opt.Title, _optionTitleStyle);
                    GUILayout.Label(opt.Tagline, _optionTagStyle);
                    GUILayout.Label(opt.Details, _optionDescStyle);
                    GUILayout.EndVertical();

                    GUILayout.Space(12f);

                    if (GUILayout.Button("CHOOSE", _selectButtonStyle, GUILayout.Width(118f), GUILayout.Height(58f)))
                    {
                        SelectOption(opt.Mode);
                    }

                    GUILayout.EndHorizontal();
                    GUILayout.EndVertical();
                    GUILayout.Space(8f);
                }
                GUILayout.EndScrollView();

                GUILayout.Space(6f);

                GUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Randomize Now", GUILayout.Width(150f), GUILayout.Height(28f)))
                {
                    int pick = UnityEngine.Random.Range(0, optionCount);
                    SelectOption(AllOptions[pick].Mode);
                }
                GUILayout.Space(12f);
                if (GUILayout.Button("Close [Esc]", GUILayout.Width(120f), GUILayout.Height(28f)))
                {
                    Close();
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();

                GUILayout.EndArea();
            }
            finally
            {
                DeathrunHudOverlay.EndGuiScale(prevMatrix);
            }
        }

        private static void HandleKeyboardShortcuts(bool includeAsksvinJoust)
        {
            if (DeathrunHostMenuModal.IsVanillaUiBlockingInput() ||
                Event.current == null ||
                Event.current.type != EventType.KeyDown)
            {
                return;
            }

            switch (Event.current.keyCode)
            {
                case KeyCode.Alpha1:
                case KeyCode.Keypad1:
                    SelectOption(DeathrunFinaleMode.CrowbarShoveBridge);
                    Event.current.Use();
                    break;
                case KeyCode.Alpha2:
                case KeyCode.Keypad2:
                    SelectOption(DeathrunFinaleMode.CatapultBasketDuel);
                    Event.current.Use();
                    break;
                case KeyCode.Alpha3:
                case KeyCode.Keypad3:
                    SelectOption(DeathrunFinaleMode.InstagibArbalest);
                    Event.current.Use();
                    break;
                case KeyCode.Alpha4:
                case KeyCode.Keypad4:
                    SelectOption(DeathrunFinaleMode.VikingKnifePit);
                    Event.current.Use();
                    break;
                case KeyCode.Alpha5:
                case KeyCode.Keypad5:
                    if (includeAsksvinJoust)
                    {
                        SelectOption(DeathrunFinaleMode.AsksvinSkyJoust);
                        Event.current.Use();
                    }
                    break;
                case KeyCode.Escape:
                    Close();
                    Event.current.Use();
                    break;
            }
        }

        private static void SelectOption(DeathrunFinaleMode mode)
        {
            SelectedMode = mode;
            DeathrunStateMachine.RequestSelectFinaleMode(mode);
            Close();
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

            _bgTex = MakeSolidTexture(new Color(0.07f, 0.08f, 0.11f, 0.94f));
            _cardTex = MakeSolidTexture(new Color(0.13f, 0.15f, 0.20f, 0.92f));
            _btnTex = MakeSolidTexture(new Color(0.68f, 0.45f, 0.12f, 0.95f));
            _btnHoverTex = MakeSolidTexture(new Color(0.84f, 0.58f, 0.18f, 1.0f));

            _windowStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _bgTex }
            };

            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.86f, 0.42f, 1f) }
            };

            _timerStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                normal = { textColor = new Color(0.92f, 0.90f, 0.82f, 0.96f) }
            };

            _cardBoxStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _cardTex },
                padding = new RectOffset(12, 12, 8, 8)
            };

            _optionTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1.0f, 0.92f, 0.60f, 1f) }
            };

            _optionTagStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.54f, 0.88f, 1.0f, 1f) }
            };

            _optionDescStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                wordWrap = true,
                normal = { textColor = new Color(0.88f, 0.88f, 0.86f, 0.95f) }
            };

            _selectButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { background = _btnTex, textColor = Color.white },
                hover = { background = _btnHoverTex, textColor = Color.white },
                active = { background = _btnHoverTex, textColor = Color.white }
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
