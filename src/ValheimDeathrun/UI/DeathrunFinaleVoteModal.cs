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
    /// Styled in Weathered Valheim Dark Oak (#21160E / #18100A) + Hammered Gold (#C89B3C / #FFD97D) + Parchment (#F2E4C6).
    /// Presents all 4 core duel arenas plus the 5th Valheim 1.0 Asksvin Sky Joust arena
    /// when <see cref="DeathrunBalanceData.EnableAsksvinSkyJoustFinale"/> is enabled.
    /// Guarded behind !GUIManager.IsHeadless().
    /// </summary>
    public static class DeathrunFinaleVoteModal
    {
        // Weathered Valheim Dark Oak + Hammered Gold + Parchment palette
        private static readonly Color ColDeepOakFrame = new Color(0.094f, 0.063f, 0.039f, 0.98f);      // #18100A
        private static readonly Color ColDarkOakPanel = new Color(0.129f, 0.086f, 0.055f, 0.96f);      // #21160E
        private static readonly Color ColCardOak = new Color(0.106f, 0.071f, 0.045f, 0.95f);           // #1B120B
        private static readonly Color ColButtonOak = new Color(0.169f, 0.114f, 0.075f, 0.96f);         // #2B1D13
        private static readonly Color ColButtonOakHover = new Color(0.220f, 0.145f, 0.094f, 0.98f);    // #382518
        private static readonly Color ColGoldBtnFill = new Color(0.490f, 0.345f, 0.118f, 0.98f);       // #7D581E
        private static readonly Color ColGoldBtnHover = new Color(0.608f, 0.435f, 0.153f, 1.00f);      // #9B6F27
        private static readonly Color ColHammeredGold = new Color(0.784f, 0.608f, 0.235f, 1.00f);      // #C89B3C
        private static readonly Color ColHammeredGoldDim = new Color(0.560f, 0.425f, 0.175f, 0.78f);
        private static readonly Color ColBrightGold = new Color(1.000f, 0.851f, 0.490f, 1.00f);        // #FFD97D
        private static readonly Color ColParchment = new Color(0.949f, 0.894f, 0.776f, 1.00f);         // #F2E4C6
        private static readonly Color ColMutedParchment = new Color(0.788f, 0.722f, 0.604f, 0.96f);    // #C9B89A
        private static readonly Color ColDropShadow = new Color(0.035f, 0.020f, 0.010f, 0.92f);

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
        private static GUIStyle _titleShadowStyle;
        private static GUIStyle _timerStyle;
        private static GUIStyle _cardBoxStyle;
        private static GUIStyle _optionTitleStyle;
        private static GUIStyle _optionTagStyle;
        private static GUIStyle _optionDescStyle;
        private static GUIStyle _selectButtonStyle;
        private static GUIStyle _oakButtonStyle;
        private static Texture2D _frameTex;
        private static Texture2D _goldTrimTex;
        private static Texture2D _bgTex;
        private static Texture2D _cardTex;
        private static Texture2D _btnTex;
        private static Texture2D _btnHoverTex;
        private static Texture2D _oakBtnTex;
        private static Texture2D _oakBtnHoverTex;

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

                // Weathered Dark Oak outer frame (#18100A) + Hammered Gold border (#C89B3C) + Main Oak panel (#21160E)
                if (_frameTex != null)
                {
                    GUI.DrawTexture(new Rect(panelRect.x - 4f, panelRect.y - 4f, panelRect.width + 8f, panelRect.height + 8f), _frameTex);
                }
                if (_goldTrimTex != null)
                {
                    GUI.DrawTexture(new Rect(panelRect.x - 2f, panelRect.y - 2f, panelRect.width + 4f, panelRect.height + 4f), _goldTrimTex);
                }
                GUI.Box(panelRect, GUIContent.none, _windowStyle);

                GUILayout.BeginArea(new Rect(panelRect.x + 20f, panelRect.y + 16f, panelRect.width - 40f, panelRect.height - 32f));

                const string headerTitle = "VALHALLA END-PORTAL — SELECT 1v1 FINALE DUEL";
                Rect titleRect = GUILayoutUtility.GetRect(panelRect.width - 40f, 30f, GUILayout.ExpandWidth(true), GUILayout.Height(30f));
                GUI.Label(new Rect(titleRect.x + 1.5f, titleRect.y + 1.5f, titleRect.width, titleRect.height), headerTitle, _titleShadowStyle);
                GUI.Label(titleRect, headerTitle, _titleStyle);

                string keyRange = includeAsksvinJoust ? "[1]-[5]" : "[1]-[4]";
                GUILayout.Label(
                    $"Choose Loki's fate within {RemainingSec:0.0}s (keys {keyRange} or click) — auto-picks random on timeout",
                    _timerStyle);

                GUILayout.Space(4f);
                Rect dividerRect = GUILayoutUtility.GetRect(panelRect.width - 40f, 2f, GUILayout.ExpandWidth(true), GUILayout.Height(2f));
                if (_goldTrimTex != null)
                {
                    Color prev = GUI.color;
                    GUI.color = new Color(1f, 1f, 1f, 0.55f);
                    GUI.DrawTexture(new Rect(dividerRect.x, dividerRect.y, dividerRect.width, 1f), _goldTrimTex);
                    GUI.color = prev;
                }

                GUILayout.Space(8f);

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
                if (GUILayout.Button("Randomize Now", _oakButtonStyle, GUILayout.Width(150f), GUILayout.Height(28f)))
                {
                    int pick = UnityEngine.Random.Range(0, optionCount);
                    SelectOption(AllOptions[pick].Mode);
                }
                GUILayout.Space(12f);
                if (GUILayout.Button("Close [Esc]", _oakButtonStyle, GUILayout.Width(120f), GUILayout.Height(28f)))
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

            _frameTex = MakeSolidTexture(ColDeepOakFrame);
            _goldTrimTex = MakeSolidTexture(ColHammeredGold);
            _bgTex = MakeSolidTexture(ColDarkOakPanel);
            _cardTex = MakeBorderedTexture(ColCardOak, new Color(ColHammeredGold.r, ColHammeredGold.g, ColHammeredGold.b, 0.48f));
            _btnTex = MakeBorderedTexture(ColGoldBtnFill, ColBrightGold);
            _btnHoverTex = MakeBorderedTexture(ColGoldBtnHover, ColBrightGold);
            _oakBtnTex = MakeBorderedTexture(ColButtonOak, ColHammeredGoldDim);
            _oakBtnHoverTex = MakeBorderedTexture(ColButtonOakHover, ColHammeredGold);

            _windowStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _bgTex }
            };

            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColBrightGold }
            };

            _titleShadowStyle = new GUIStyle(_titleStyle)
            {
                normal = { textColor = ColDropShadow }
            };

            _timerStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                normal = { textColor = ColMutedParchment }
            };

            _cardBoxStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _cardTex },
                border = new RectOffset(2, 2, 2, 2),
                padding = new RectOffset(12, 12, 8, 8)
            };

            _optionTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColBrightGold }
            };

            _optionTagStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColHammeredGold }
            };

            _optionDescStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                wordWrap = true,
                normal = { textColor = ColParchment }
            };

            _selectButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _btnTex, textColor = ColParchment },
                hover = { background = _btnHoverTex, textColor = Color.white },
                active = { background = _btnHoverTex, textColor = Color.white }
            };

            _oakButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _oakBtnTex, textColor = ColParchment },
                hover = { background = _oakBtnHoverTex, textColor = ColBrightGold },
                active = { background = _oakBtnHoverTex, textColor = ColBrightGold }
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
