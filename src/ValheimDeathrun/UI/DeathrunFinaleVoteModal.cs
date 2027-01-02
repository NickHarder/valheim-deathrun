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
    /// Styled in High-Contrast Obsidian-Oak (#0D0906 @ 0.985f) + #16100B card wells (#A67C37 bronze border)
    /// + 2px #FFE082 bright gold outer border + #FFFDF7 warm-white text + #EADBC0 subtext
    /// + saturated #1B733E / #C9831A / #962424 buttons with bold #FFFFFF text + dark #14110E disabled.
    /// Presents all 4 core duel arenas plus the 5th Valheim 1.0 Asksvin Sky Joust arena
    /// when <see cref="DeathrunBalanceData.EnableAsksvinSkyJoustFinale"/> is enabled.
    /// Guarded behind !GUIManager.IsHeadless().
    /// </summary>
    public static class DeathrunFinaleVoteModal
    {
        // High-Contrast Obsidian-Oak palette
        private static readonly Color ColObsidianPanel = new Color(0.051f, 0.035f, 0.024f, 0.985f);    // #0D0906 @ 0.985f
        private static readonly Color ColCardWell = new Color(0.086f, 0.063f, 0.043f, 0.985f);         // #16100B
        private static readonly Color ColBronzeBorder = new Color(0.651f, 0.486f, 0.216f, 1.00f);      // #A67C37
        private static readonly Color ColBrightGold = new Color(1.000f, 0.878f, 0.510f, 1.00f);        // #FFE082
        private static readonly Color ColWarmWhite = new Color(1.000f, 0.992f, 0.969f, 1.00f);         // #FFFDF7
        private static readonly Color ColSubtext = new Color(0.918f, 0.859f, 0.753f, 1.00f);           // #EADBC0
        private static readonly Color ColGreenFill = new Color(0.106f, 0.451f, 0.243f, 1.00f);         // #1B733E
        private static readonly Color ColGreenHover = new Color(0.137f, 0.561f, 0.306f, 1.00f);        // #238F4E
        private static readonly Color ColAmberFill = new Color(0.788f, 0.514f, 0.102f, 1.00f);         // #C9831A
        private static readonly Color ColAmberHover = new Color(0.875f, 0.588f, 0.149f, 1.00f);        // #DF9626
        private static readonly Color ColDangerFill = new Color(0.588f, 0.141f, 0.141f, 1.00f);        // #962424
        private static readonly Color ColDangerHover = new Color(0.702f, 0.176f, 0.176f, 1.00f);       // #B32D2D
        private static readonly Color ColDisabledFill = new Color(0.078f, 0.067f, 0.055f, 0.98f);      // #14110E
        private static readonly Color ColDisabledBorder = new Color(0.320f, 0.245f, 0.130f, 0.80f);
        private static readonly Color ColDisabledText = new Color(0.560f, 0.510f, 0.440f, 0.92f);
        private static readonly Color ColDropShadow = new Color(0.020f, 0.012f, 0.008f, 0.96f);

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
        private static readonly GUILayoutOption[] OptExpandWidthH30 = { GUILayout.ExpandWidth(true), GUILayout.Height(30f) };
        private static readonly GUILayoutOption[] OptExpandWidthH2 = { GUILayout.ExpandWidth(true), GUILayout.Height(2f) };
        private static readonly GUILayoutOption[] OptExpandHeight = { GUILayout.ExpandHeight(true) };
        private static readonly GUILayoutOption[] OptChooseBtn = { GUILayout.Width(118f), GUILayout.Height(58f) };
        private static readonly GUILayoutOption[] OptRandomizeBtn = { GUILayout.Width(150f), GUILayout.Height(28f) };
        private static readonly GUILayoutOption[] OptCloseBtn = { GUILayout.Width(120f), GUILayout.Height(28f) };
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
        private static GUIStyle _amberButtonStyle;
        private static GUIStyle _dangerButtonStyle;
        private static GUIStyle _disabledButtonStyle;
        private static Texture2D _goldTrimTex;
        private static Texture2D _bronzeDividerTex;
        private static Texture2D _bgTex;
        private static Texture2D _cardTex;
        private static Texture2D _btnTex;
        private static Texture2D _btnHoverTex;
        private static Texture2D _amberBtnTex;
        private static Texture2D _amberBtnHoverTex;
        private static Texture2D _dangerBtnTex;
        private static Texture2D _dangerBtnHoverTex;
        private static Texture2D _disabledBtnTex;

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

        public static void Dispose()
        {
            Close();
            SelectedMode = null;
            _windowStyle = null;
            _titleStyle = null;
            _titleShadowStyle = null;
            _timerStyle = null;
            _cardBoxStyle = null;
            _optionTitleStyle = null;
            _optionTagStyle = null;
            _optionDescStyle = null;
            _selectButtonStyle = null;
            _amberButtonStyle = null;
            _dangerButtonStyle = null;
            _disabledButtonStyle = null;
            DestroyTexture(ref _goldTrimTex);
            DestroyTexture(ref _bronzeDividerTex);
            DestroyTexture(ref _bgTex);
            DestroyTexture(ref _cardTex);
            DestroyTexture(ref _btnTex);
            DestroyTexture(ref _btnHoverTex);
            DestroyTexture(ref _amberBtnTex);
            DestroyTexture(ref _amberBtnHoverTex);
            DestroyTexture(ref _dangerBtnTex);
            DestroyTexture(ref _dangerBtnHoverTex);
            DestroyTexture(ref _disabledBtnTex);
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

                // High-Contrast Obsidian-Oak: 2px #FFE082 bright gold outer border + #0D0906 @ 0.985f panel
                if (_goldTrimTex != null)
                {
                    GUI.DrawTexture(new Rect(panelRect.x - 2f, panelRect.y - 2f, panelRect.width + 4f, panelRect.height + 4f), _goldTrimTex);
                }
                GUI.Box(panelRect, GUIContent.none, _windowStyle);

                GUILayout.BeginArea(new Rect(panelRect.x + 20f, panelRect.y + 16f, panelRect.width - 40f, panelRect.height - 32f));

                const string headerTitle = "VALHALLA END-PORTAL — SELECT 1v1 FINALE DUEL";
                Rect titleRect = GUILayoutUtility.GetRect(panelRect.width - 40f, 30f, OptExpandWidthH30);
                GUI.Label(new Rect(titleRect.x + 1.5f, titleRect.y + 1.5f, titleRect.width, titleRect.height), headerTitle, _titleShadowStyle);
                GUI.Label(titleRect, headerTitle, _titleStyle);

                string keyRange = includeAsksvinJoust ? "[1]-[5]" : "[1]-[4]";
                GUILayout.Label(
                    $"Choose Loki's fate within {RemainingSec:0.0}s (keys {keyRange} or click) — auto-picks random on timeout",
                    _timerStyle);

                GUILayout.Space(4f);
                Rect dividerRect = GUILayoutUtility.GetRect(panelRect.width - 40f, 2f, OptExpandWidthH2);
                if (_bronzeDividerTex != null)
                {
                    GUI.DrawTexture(new Rect(dividerRect.x, dividerRect.y, dividerRect.width, 1f), _bronzeDividerTex);
                }

                GUILayout.Space(8f);

                _cardsScroll = GUILayout.BeginScrollView(_cardsScroll, OptExpandHeight);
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

                    bool canVote = RemainingSec > 0.05f;
                    GUI.enabled = canVote;
                    if (GUILayout.Button("CHOOSE", canVote ? _selectButtonStyle : _disabledButtonStyle, OptChooseBtn))
                    {
                        SelectOption(opt.Mode);
                    }
                    GUI.enabled = true;

                    GUILayout.EndHorizontal();
                    GUILayout.EndVertical();
                    GUILayout.Space(8f);
                }
                GUILayout.EndScrollView();

                GUILayout.Space(6f);

                GUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                bool canRandomize = RemainingSec > 0.05f;
                GUI.enabled = canRandomize;
                if (GUILayout.Button("Randomize Now", canRandomize ? _amberButtonStyle : _disabledButtonStyle, OptRandomizeBtn))
                {
                    int pick = UnityEngine.Random.Range(0, optionCount);
                    SelectOption(AllOptions[pick].Mode);
                }
                GUI.enabled = true;
                GUILayout.Space(12f);
                if (GUILayout.Button("Close [Esc]", _dangerButtonStyle, OptCloseBtn))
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

            _goldTrimTex = MakeSolidTexture(ColBrightGold);
            _bronzeDividerTex = MakeSolidTexture(ColBronzeBorder);
            _bgTex = MakeSolidTexture(ColObsidianPanel);
            _cardTex = MakeBorderedTexture(ColCardWell, ColBronzeBorder);
            _btnTex = MakeBorderedTexture(ColGreenFill, ColBrightGold);
            _btnHoverTex = MakeBorderedTexture(ColGreenHover, Color.white);
            _amberBtnTex = MakeBorderedTexture(ColAmberFill, ColBrightGold);
            _amberBtnHoverTex = MakeBorderedTexture(ColAmberHover, Color.white);
            _dangerBtnTex = MakeBorderedTexture(ColDangerFill, new Color(1.00f, 0.56f, 0.48f, 1.00f));
            _dangerBtnHoverTex = MakeBorderedTexture(ColDangerHover, Color.white);
            _disabledBtnTex = MakeBorderedTexture(ColDisabledFill, ColDisabledBorder);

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
                normal = { textColor = ColSubtext }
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
                normal = { textColor = ColSubtext }
            };

            _optionDescStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                wordWrap = true,
                normal = { textColor = ColWarmWhite }
            };

            _selectButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _btnTex, textColor = Color.white },
                hover = { background = _btnHoverTex, textColor = Color.white },
                active = { background = _btnHoverTex, textColor = Color.white }
            };

            _amberButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _amberBtnTex, textColor = Color.white },
                hover = { background = _amberBtnHoverTex, textColor = Color.white },
                active = { background = _amberBtnHoverTex, textColor = Color.white }
            };

            _dangerButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _dangerBtnTex, textColor = Color.white },
                hover = { background = _dangerBtnHoverTex, textColor = Color.white },
                active = { background = _dangerBtnHoverTex, textColor = Color.white }
            };

            _disabledButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _disabledBtnTex, textColor = ColDisabledText },
                hover = { background = _disabledBtnTex, textColor = ColDisabledText },
                active = { background = _disabledBtnTex, textColor = ColDisabledText }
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
