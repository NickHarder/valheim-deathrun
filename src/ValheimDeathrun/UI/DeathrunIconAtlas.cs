using System;
using System.Collections.Generic;
using ValheimDeathrun.Core;
#if !UNIT_TESTS
using Jotunn.Managers;
using UnityEngine;
#endif

namespace ValheimDeathrun.UI
{
    public enum DeathrunIconCategory
    {
        LokiTrap = 0,
        Siege = 1,
        DerbyPowerup = 2,
        FinaleDuel = 3,
        GameMode = 4,
        Utility = 5
    }

    public readonly struct DeathrunIconDescriptor
    {
        public string Key { get; }
        public int CellIndex { get; }
        public DeathrunIconCategory Category { get; }
        public string DisplayName { get; }

        public DeathrunIconDescriptor(
            string key,
            int cellIndex,
            DeathrunIconCategory category,
            string displayName)
        {
            Key = key;
            CellIndex = cellIndex;
            Category = category;
            DisplayName = displayName;
        }
    }

    /// <summary>
    /// Procedural 4x-SSAA 64x64 SDF/vector IMGUI icon atlas for ValheimDeathrun v1.2.0.
    /// Packs all 28 Nordic icons (6 Loki Traps, 4 Siege Undead classes + Nail/Dome badges,
    /// 4 Derby/Spleef powerups, 5 Finale Duel crests, 5 DeathrunGameMode crests, and 2 utility badges)
    /// into a single 512x512 RGBA32 Texture2D rendered via <c>GUI.DrawTextureWithTexCoords</c> with zero per-frame GC.
    /// Strictly gated behind <c>GUIManager.IsHeadless()</c>, uses <c>HideFlags.HideAndDontSave</c>,
    /// and never mutates vanilla <c>ItemDrop.ItemData.SharedData.m_icons</c>.
    /// </summary>
    public static class DeathrunIconAtlas
    {
        public const int IconSizePx = 64;
        public const int SsaaFactor = 4;
        public const int AtlasGridColumns = 8;
        public const int AtlasGridRows = 8;
        public const int AtlasTextureSizePx = IconSizePx * AtlasGridColumns; // 512x512

        public const int LokiTrapIconCount = 6;
        public const int SiegeIconCount = 6;
        public const int DerbyPowerupIconCount = 4;
        public const int FinaleDuelIconCount = 5;
        public const int GameModeIconCount = 5;
        public const int UtilityIconCount = 2;
        public const int TotalIconCount =
            LokiTrapIconCount +
            SiegeIconCount +
            DerbyPowerupIconCount +
            FinaleDuelIconCount +
            GameModeIconCount +
            UtilityIconCount; // 28

        // 6 Loki Traps (0..5)
        public const string KeyTrapDrawbridgeDrop = "trap_drawbridge_drop";
        public const string KeyTrapTrollSpring = "trap_troll_spring";
        public const string KeyTrapDvergrBallista = "trap_dvergr_ballista";
        public const string KeyTrapRollingCrushers = "trap_rolling_crushers";
        public const string KeyTrapThorObliterator = "trap_thor_obliterator";
        public const string KeyTrapAshlandsFlameJet = "trap_ashlands_flame_jet";

        // 4 Siege Undead Classes + 2 Siege Badges (6..11)
        public const string KeyUndeadFastDraugr = "undead_fast_draugr";
        public const string KeyUndeadVenomOozer = "undead_venom_oozer";
        public const string KeyUndeadFenringLeaper = "undead_fenring_leaper";
        public const string KeyUndeadSiegeBrute = "undead_siege_brute";
        public const string KeySiegeNails = "siege_nails";
        public const string KeySiegeDomeWard = "siege_dome_ward";

        // 4 Derby / Spleef Powerups (12..15)
        public const string KeyPowerupExtraBomb = "powerup_extra_bomb";
        public const string KeyPowerupBlastRange = "powerup_blast_range";
        public const string KeyPowerupSkateSpeed = "powerup_skate_speed";
        public const string KeyPowerupBasalt = "powerup_basalt";

        // 5 Finale Duel Crests (16..20)
        public const string KeyFinaleCrowbarBridge = "finale_crowbar_bridge";
        public const string KeyFinaleCatapultBasket = "finale_catapult_basket";
        public const string KeyFinaleInstagibArbalest = "finale_instagib_arbalest";
        public const string KeyFinaleVikingKnifePit = "finale_viking_knife_pit";
        public const string KeyFinaleAsksvinSkyJoust = "finale_asksvin_sky_joust";

        // 5 DeathrunGameMode Crests (21..25)
        public const string KeyModeLokisGauntlet = "mode_lokis_gauntlet";
        public const string KeyModeDraugrSiege = "mode_draugr_siege";
        public const string KeyModeKnockbackDerby = "mode_knockback_derby";
        public const string KeyModeRunicSpleef = "mode_runic_spleef";
        public const string KeyModeHotPotato = "mode_hot_potato";

        // 2 Utility Badges (26..27)
        public const string KeyUtilGrappleHook = "util_grapple_hook";
        public const string KeyUtilValkyrieWings = "util_valkyrie_wings";

        private static readonly DeathrunIconDescriptor[] CatalogEntries =
        {
            // 6 Loki Traps (0..5)
            new DeathrunIconDescriptor(KeyTrapDrawbridgeDrop, 0, DeathrunIconCategory.LokiTrap, "Drawbridge Drop"),
            new DeathrunIconDescriptor(KeyTrapTrollSpring, 1, DeathrunIconCategory.LokiTrap, "Troll Spring Trap"),
            new DeathrunIconDescriptor(KeyTrapDvergrBallista, 2, DeathrunIconCategory.LokiTrap, "Dvergr Ballista Volley"),
            new DeathrunIconDescriptor(KeyTrapRollingCrushers, 3, DeathrunIconCategory.LokiTrap, "Rolling Crushers"),
            new DeathrunIconDescriptor(KeyTrapThorObliterator, 4, DeathrunIconCategory.LokiTrap, "Thor Obliterator Strike"),
            new DeathrunIconDescriptor(KeyTrapAshlandsFlameJet, 5, DeathrunIconCategory.LokiTrap, "Ashlands Flame Jet"),

            // 4 Siege Undead Classes + 2 Siege Badges (6..11)
            new DeathrunIconDescriptor(KeyUndeadFastDraugr, 6, DeathrunIconCategory.Siege, "Fast Draugr"),
            new DeathrunIconDescriptor(KeyUndeadVenomOozer, 7, DeathrunIconCategory.Siege, "Venom Oozer"),
            new DeathrunIconDescriptor(KeyUndeadFenringLeaper, 8, DeathrunIconCategory.Siege, "Fenring Leaper"),
            new DeathrunIconDescriptor(KeyUndeadSiegeBrute, 9, DeathrunIconCategory.Siege, "Siege Brute"),
            new DeathrunIconDescriptor(KeySiegeNails, 10, DeathrunIconCategory.Siege, "Siege Nails"),
            new DeathrunIconDescriptor(KeySiegeDomeWard, 11, DeathrunIconCategory.Siege, "Meadhall Dome Ward"),

            // 4 Derby / Spleef Powerups (12..15)
            new DeathrunIconDescriptor(KeyPowerupExtraBomb, 12, DeathrunIconCategory.DerbyPowerup, "+Bomb"),
            new DeathrunIconDescriptor(KeyPowerupBlastRange, 13, DeathrunIconCategory.DerbyPowerup, "+Range"),
            new DeathrunIconDescriptor(KeyPowerupSkateSpeed, 14, DeathrunIconCategory.DerbyPowerup, "+Skate"),
            new DeathrunIconDescriptor(KeyPowerupBasalt, 15, DeathrunIconCategory.DerbyPowerup, "+Basalt"),

            // 5 Finale Duel Crests (16..20)
            new DeathrunIconDescriptor(KeyFinaleCrowbarBridge, 16, DeathrunIconCategory.FinaleDuel, "Crowbar Shove Bridge"),
            new DeathrunIconDescriptor(KeyFinaleCatapultBasket, 17, DeathrunIconCategory.FinaleDuel, "Catapult Basket Duel"),
            new DeathrunIconDescriptor(KeyFinaleInstagibArbalest, 18, DeathrunIconCategory.FinaleDuel, "Instagib Arbalest"),
            new DeathrunIconDescriptor(KeyFinaleVikingKnifePit, 19, DeathrunIconCategory.FinaleDuel, "Viking Knife Pit"),
            new DeathrunIconDescriptor(KeyFinaleAsksvinSkyJoust, 20, DeathrunIconCategory.FinaleDuel, "Asksvin Sky Joust"),

            // 5 DeathrunGameMode Crests (21..25)
            new DeathrunIconDescriptor(KeyModeLokisGauntlet, 21, DeathrunIconCategory.GameMode, "Loki's Gauntlet"),
            new DeathrunIconDescriptor(KeyModeDraugrSiege, 22, DeathrunIconCategory.GameMode, "Draugr Barricade Siege"),
            new DeathrunIconDescriptor(KeyModeKnockbackDerby, 23, DeathrunIconCategory.GameMode, "Knockback Derby"),
            new DeathrunIconDescriptor(KeyModeRunicSpleef, 24, DeathrunIconCategory.GameMode, "Runic Spleef"),
            new DeathrunIconDescriptor(KeyModeHotPotato, 25, DeathrunIconCategory.GameMode, "Hot Potato"),

            // 2 Utility Badges (26..27)
            new DeathrunIconDescriptor(KeyUtilGrappleHook, 26, DeathrunIconCategory.Utility, "Grapple Hook"),
            new DeathrunIconDescriptor(KeyUtilValkyrieWings, 27, DeathrunIconCategory.Utility, "Valkyrie Extraction")
        };

        private static readonly Dictionary<string, int> KeyToCellIndex = BuildKeyLookup();
        private static readonly IReadOnlyList<DeathrunIconDescriptor> ReadOnlyCatalog = Array.AsReadOnly(CatalogEntries);
        private static readonly IReadOnlyList<string> ReadOnlyKeys = BuildKeyList();

        public static IReadOnlyList<DeathrunIconDescriptor> Catalog => ReadOnlyCatalog;
        public static IReadOnlyList<string> AllIconKeys => ReadOnlyKeys;

        public static bool HasIconKey(string key)
        {
            return !string.IsNullOrEmpty(key) && KeyToCellIndex.ContainsKey(key);
        }

        public static int GetCellIndex(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return -1;
            }

            return KeyToCellIndex.TryGetValue(key, out int cell) ? cell : -1;
        }

        public static string GetTrapKey(TrapArchetype archetype)
        {
            switch (archetype)
            {
                case TrapArchetype.DrawbridgeDrop:
                    return KeyTrapDrawbridgeDrop;
                case TrapArchetype.TrollSpringTrap:
                    return KeyTrapTrollSpring;
                case TrapArchetype.DvergrBallistaVolley:
                    return KeyTrapDvergrBallista;
                case TrapArchetype.RollingCrushers:
                    return KeyTrapRollingCrushers;
                case TrapArchetype.ThorObliteratorStrike:
                    return KeyTrapThorObliterator;
                case TrapArchetype.AshlandsFlameJet:
                    return KeyTrapAshlandsFlameJet;
                default:
                    return KeyTrapDrawbridgeDrop;
            }
        }

        public static string GetUndeadClassKey(UndeadClass undeadClass)
        {
            switch (undeadClass)
            {
                case UndeadClass.FastDraugr:
                    return KeyUndeadFastDraugr;
                case UndeadClass.VenomOozer:
                    return KeyUndeadVenomOozer;
                case UndeadClass.FenringLeaper:
                    return KeyUndeadFenringLeaper;
                case UndeadClass.SiegeBrute:
                    return KeyUndeadSiegeBrute;
                default:
                    return KeyUndeadFastDraugr;
            }
        }

        public static string GetPowerupKey(DerbyPowerupType powerup)
        {
            switch (powerup)
            {
                case DerbyPowerupType.ExtraBomb:
                    return KeyPowerupExtraBomb;
                case DerbyPowerupType.BlastRange:
                    return KeyPowerupBlastRange;
                case DerbyPowerupType.SkateSpeed:
                    return KeyPowerupSkateSpeed;
                default:
                    return KeyPowerupBasalt;
            }
        }

        public static string GetFinaleKey(DeathrunFinaleMode mode)
        {
            switch (mode)
            {
                case DeathrunFinaleMode.CrowbarShoveBridge:
                    return KeyFinaleCrowbarBridge;
                case DeathrunFinaleMode.CatapultBasketDuel:
                    return KeyFinaleCatapultBasket;
                case DeathrunFinaleMode.InstagibArbalest:
                    return KeyFinaleInstagibArbalest;
                case DeathrunFinaleMode.VikingKnifePit:
                    return KeyFinaleVikingKnifePit;
                case DeathrunFinaleMode.AsksvinSkyJoust:
                    return KeyFinaleAsksvinSkyJoust;
                default:
                    return KeyFinaleCrowbarBridge;
            }
        }

        public static string GetModeKey(DeathrunGameMode mode)
        {
            switch (mode)
            {
                case DeathrunGameMode.LokisGauntlet:
                    return KeyModeLokisGauntlet;
                case DeathrunGameMode.DraugrSiege:
                    return KeyModeDraugrSiege;
                case DeathrunGameMode.KnockbackDerby:
                    return KeyModeKnockbackDerby;
                case DeathrunGameMode.RunicSpleef:
                    return KeyModeRunicSpleef;
                case DeathrunGameMode.HotPotato:
                    return KeyModeHotPotato;
                default:
                    return KeyModeLokisGauntlet;
            }
        }

        /// <summary>
        /// Infers a matching trap or hazard icon key from a reticle prompt or killcam banner string
        /// without requiring extra network fields. Returns empty string when no match is found.
        /// </summary>
        public static string TryResolveTrapKeyFromBanner(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            if (text.IndexOf("Drawbridge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Bridge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Drop", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return KeyTrapDrawbridgeDrop;
            }

            if (text.IndexOf("Troll", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Spring", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return KeyTrapTrollSpring;
            }

            if (text.IndexOf("Ballista", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Turret", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Dvergr", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Volley", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return KeyTrapDvergrBallista;
            }

            if (text.IndexOf("Crusher", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Roller", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Boulder", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Snow", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return KeyTrapRollingCrushers;
            }

            if (text.IndexOf("Thor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Obliterator", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Lightning", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return KeyTrapThorObliterator;
            }

            if (text.IndexOf("Flame", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Fire", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Geyser", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Ashlands", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return KeyTrapAshlandsFlameJet;
            }

            if (text.IndexOf("Grapple", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return KeyUtilGrappleHook;
            }

            if (text.IndexOf("Valkyrie", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Extract", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return KeyUtilValkyrieWings;
            }

            if (text.IndexOf("Surtling", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Potato", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Core", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return KeyModeHotPotato;
            }

            if (text.IndexOf("Spleef", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Chisel", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return KeyModeRunicSpleef;
            }

            if (text.IndexOf("Bomb", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Melon", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return KeyPowerupExtraBomb;
            }

            return string.Empty;
        }

        private static Dictionary<string, int> BuildKeyLookup()
        {
            var map = new Dictionary<string, int>(CatalogEntries.Length, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < CatalogEntries.Length; i++)
            {
                map[CatalogEntries[i].Key] = CatalogEntries[i].CellIndex;
            }

            return map;
        }

        private static IReadOnlyList<string> BuildKeyList()
        {
            var keys = new string[CatalogEntries.Length];
            for (int i = 0; i < CatalogEntries.Length; i++)
            {
                keys[i] = CatalogEntries[i].Key;
            }

            return Array.AsReadOnly(keys);
        }

#if !UNIT_TESTS
        private readonly struct Rgba
        {
            public readonly float R;
            public readonly float G;
            public readonly float B;
            public readonly float A;

            public Rgba(float r, float g, float b, float a = 1f)
            {
                R = r;
                G = g;
                B = b;
                A = a;
            }
        }

        private static readonly Rect[] PrecomputedUvRects = BuildUvRectTable();
        private static Texture2D _atlasTexture;
        private static bool _initialized;

        public static bool IsInitialized => _initialized && _atlasTexture != null;

        public static void EnsureInitialized()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (_initialized && _atlasTexture != null)
            {
                return;
            }

            BuildAtlasTexture();
        }

        public static bool DrawIcon(Rect rect, string key)
        {
            return DrawIcon(rect, key, Color.white);
        }

        public static bool DrawIcon(Rect rect, string key, Color tint)
        {
            if (GUIManager.IsHeadless() || string.IsNullOrEmpty(key))
            {
                return false;
            }

            int cellIndex = GetCellIndex(key);
            if (cellIndex < 0 || cellIndex >= PrecomputedUvRects.Length)
            {
                return false;
            }

            EnsureInitialized();
            if (_atlasTexture == null)
            {
                return false;
            }

            Color prev = GUI.color;
            if (tint != Color.white)
            {
                GUI.color = tint;
            }

            GUI.DrawTextureWithTexCoords(rect, _atlasTexture, PrecomputedUvRects[cellIndex], true);

            if (tint != Color.white)
            {
                GUI.color = prev;
            }

            return true;
        }

        public static void Dispose()
        {
            if (_atlasTexture != null)
            {
                UnityEngine.Object.Destroy(_atlasTexture);
                _atlasTexture = null;
            }

            _initialized = false;
        }

        private static Rect[] BuildUvRectTable()
        {
            var table = new Rect[AtlasGridColumns * AtlasGridRows];
            float invSize = 1f / AtlasTextureSizePx;
            const float padPx = 0.5f;
            float spanUv = (IconSizePx - (padPx * 2f)) * invSize;

            for (int cell = 0; cell < table.Length; cell++)
            {
                int col = cell % AtlasGridColumns;
                int row = cell / AtlasGridColumns;
                float u = ((col * IconSizePx) + padPx) * invSize;
                float v = ((row * IconSizePx) + padPx) * invSize;
                table[cell] = new Rect(u, v, spanUv, spanUv);
            }

            return table;
        }

        private static void BuildAtlasTexture()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            var pixels = new Color32[AtlasTextureSizePx * AtlasTextureSizePx];
            const float invSamples = 1f / (SsaaFactor * SsaaFactor);
            const float subStep = 1f / SsaaFactor;

            for (int i = 0; i < CatalogEntries.Length; i++)
            {
                int cellIndex = CatalogEntries[i].CellIndex;
                int col = cellIndex % AtlasGridColumns;
                int row = cellIndex / AtlasGridColumns;
                int baseX = col * IconSizePx;
                int baseY = row * IconSizePx;
                DeathrunIconCategory category = CatalogEntries[i].Category;

                for (int py = 0; py < IconSizePx; py++)
                {
                    int atlasRowOffset = (baseY + py) * AtlasTextureSizePx;
                    for (int px = 0; px < IconSizePx; px++)
                    {
                        float sumR = 0f;
                        float sumG = 0f;
                        float sumB = 0f;
                        float sumA = 0f;

                        for (int sy = 0; sy < SsaaFactor; sy++)
                        {
                            float fy = (py + ((sy + 0.5f) * subStep)) / IconSizePx;
                            float ny = (fy * 2f) - 1f; // -1 bottom -> +1 top

                            for (int sx = 0; sx < SsaaFactor; sx++)
                            {
                                float fx = (px + ((sx + 0.5f) * subStep)) / IconSizePx;
                                float nx = (fx * 2f) - 1f; // -1 left -> +1 right

                                Rgba s = SampleIconCell(cellIndex, category, nx, ny);
                                sumR += s.R * s.A;
                                sumG += s.G * s.A;
                                sumB += s.B * s.A;
                                sumA += s.A;
                            }
                        }

                        float avgA = sumA * invSamples;
                        float outR = avgA > 0.0001f ? (sumR * invSamples) / avgA : 0f;
                        float outG = avgA > 0.0001f ? (sumG * invSamples) / avgA : 0f;
                        float outB = avgA > 0.0001f ? (sumB * invSamples) / avgA : 0f;

                        pixels[atlasRowOffset + baseX + px] = new Color32(
                            ToByte(outR),
                            ToByte(outG),
                            ToByte(outB),
                            ToByte(avgA));
                    }
                }
            }

            _atlasTexture = new Texture2D(AtlasTextureSizePx, AtlasTextureSizePx, TextureFormat.RGBA32, false);
            _atlasTexture.name = "ValheimDeathrun_IconAtlas";
            _atlasTexture.hideFlags = HideFlags.HideAndDontSave;
            _atlasTexture.filterMode = FilterMode.Bilinear;
            _atlasTexture.wrapMode = TextureWrapMode.Clamp;
            _atlasTexture.SetPixels32(pixels);
            _atlasTexture.Apply(false, true);
            _initialized = true;
        }

        private static Rgba SampleIconCell(int cellIndex, DeathrunIconCategory category, float x, float y)
        {
            // Rounded Nordic badge plate
            float badgeSdf = SdfRoundedBox(x, y, 0.88f, 0.88f, 0.20f);
            if (badgeSdf > 0.03f)
            {
                return new Rgba(0f, 0f, 0f, 0f);
            }

            Rgba accent = ResolveAccentColor(cellIndex, category);
            Rgba bgTop = new Rgba(0.11f + (accent.R * 0.14f), 0.12f + (accent.G * 0.14f), 0.16f + (accent.B * 0.14f), 1f);
            Rgba bgBot = new Rgba(0.05f, 0.06f, 0.09f, 1f);

            float gradT = Clamp01((y + 1f) * 0.5f);
            Rgba col = LerpColor(bgBot, bgTop, gradT);

            // Subtle radial spotlight inside badge
            float rad = Mathf.Sqrt((x * x) + (y * y));
            float glow = Clamp01(1f - (rad / 0.95f));
            col = BlendOver(col, new Rgba(accent.R, accent.G, accent.B, glow * 0.22f));

            // Metallic outer border rim
            float borderMask = SmoothCoverage(Mathf.Abs(badgeSdf + 0.045f) - 0.032f);
            col = BlendOver(col, new Rgba(accent.R, accent.G, accent.B, borderMask * 0.95f));

            // Corner rune rivets
            float rivetD = Mathf.Min(
                Mathf.Min(SdfCircle(x - 0.72f, y - 0.72f, 0.045f), SdfCircle(x + 0.72f, y - 0.72f, 0.045f)),
                Mathf.Min(SdfCircle(x - 0.72f, y + 0.72f, 0.045f), SdfCircle(x + 0.72f, y + 0.72f, 0.045f)));
            col = BlendOver(col, new Rgba(0.95f, 0.88f, 0.65f, SmoothCoverage(rivetD) * 0.85f));

            // Motif drop shadow + crisp foreground vector SDF
            Rgba shadow = SampleMotif(cellIndex, x - 0.03f, y + 0.04f);
            if (shadow.A > 0.001f)
            {
                col = BlendOver(col, new Rgba(0.02f, 0.02f, 0.03f, shadow.A * 0.55f));
            }

            Rgba fg = SampleMotif(cellIndex, x, y);
            col = BlendOver(col, fg);

            float outerAlpha = SmoothCoverage(badgeSdf);
            return new Rgba(col.R, col.G, col.B, col.A * outerAlpha);
        }

        private static Rgba ResolveAccentColor(int cellIndex, DeathrunIconCategory category)
        {
            switch (cellIndex)
            {
                case 0: return new Rgba(0.92f, 0.62f, 0.22f, 1f); // Drawbridge amber
                case 1: return new Rgba(0.32f, 0.86f, 0.45f, 1f); // Troll Spring emerald
                case 2: return new Rgba(0.30f, 0.78f, 1.00f, 1f); // Ballista azure
                case 3: return new Rgba(0.94f, 0.48f, 0.20f, 1f); // Crushers orange
                case 4: return new Rgba(0.32f, 0.90f, 1.00f, 1f); // Thor cyan
                case 5: return new Rgba(1.00f, 0.34f, 0.16f, 1f); // Ashlands magma
                case 6: return new Rgba(0.38f, 0.90f, 0.42f, 1f); // FastDraugr
                case 7: return new Rgba(0.56f, 0.95f, 0.22f, 1f); // VenomOozer
                case 8: return new Rgba(0.84f, 0.34f, 0.40f, 1f); // FenringLeaper
                case 9: return new Rgba(0.96f, 0.32f, 0.24f, 1f); // SiegeBrute
                case 10: return new Rgba(0.96f, 0.76f, 0.28f, 1f); // Siege Nails
                case 11: return new Rgba(0.28f, 0.86f, 1.00f, 1f); // Dome Ward
                case 12: return new Rgba(1.00f, 0.66f, 0.20f, 1f); // +Bomb
                case 13: return new Rgba(1.00f, 0.36f, 0.26f, 1f); // +Range
                case 14: return new Rgba(0.40f, 0.92f, 1.00f, 1f); // +Skate
                case 15: return new Rgba(0.96f, 0.44f, 0.18f, 1f); // +Basalt
                case 16: return new Rgba(0.86f, 0.76f, 0.40f, 1f); // CrowbarBridge
                case 17: return new Rgba(0.95f, 0.56f, 0.22f, 1f); // CatapultBasket
                case 18: return new Rgba(0.96f, 0.28f, 0.30f, 1f); // InstagibArbalest
                case 19: return new Rgba(0.76f, 0.84f, 0.94f, 1f); // VikingKnifePit
                case 20: return new Rgba(1.00f, 0.42f, 0.18f, 1f); // AsksvinSkyJoust
                case 21: return new Rgba(0.98f, 0.64f, 0.18f, 1f); // LokisGauntlet
                case 22: return new Rgba(0.36f, 0.86f, 0.46f, 1f); // DraugrSiege
                case 23: return new Rgba(0.34f, 0.86f, 1.00f, 1f); // KnockbackDerby
                case 24: return new Rgba(0.42f, 0.84f, 1.00f, 1f); // RunicSpleef
                case 25: return new Rgba(1.00f, 0.34f, 0.14f, 1f); // HotPotato
                case 26: return new Rgba(0.88f, 0.74f, 0.48f, 1f); // GrappleHook
                case 27: return new Rgba(1.00f, 0.86f, 0.36f, 1f); // ValkyrieWings
                default:
                    return category == DeathrunIconCategory.Siege
                        ? new Rgba(0.40f, 0.90f, 0.50f, 1f)
                        : new Rgba(0.95f, 0.78f, 0.30f, 1f);
            }
        }

        private static Rgba SampleMotif(int cellIndex, float x, float y)
        {
            Rgba white = new Rgba(0.96f, 0.97f, 1.00f, 1f);
            Rgba gold = new Rgba(1.00f, 0.82f, 0.30f, 1f);
            Rgba steel = new Rgba(0.76f, 0.82f, 0.90f, 1f);
            Rgba oak = new Rgba(0.78f, 0.52f, 0.24f, 1f);
            Rgba crimson = new Rgba(0.96f, 0.28f, 0.22f, 1f);
            Rgba orange = new Rgba(1.00f, 0.56f, 0.14f, 1f);
            Rgba cyan = new Rgba(0.34f, 0.90f, 1.00f, 1f);
            Rgba acid = new Rgba(0.46f, 0.95f, 0.30f, 1f);
            Rgba dark = new Rgba(0.10f, 0.11f, 0.14f, 1f);

            Rgba outCol = new Rgba(0f, 0f, 0f, 0f);

            switch (cellIndex)
            {
                case 0: // DrawbridgeDrop: twin splitting bridge planks + downward chasm arrow
                {
                    float leftPlank = SdfSegment(x, y, -0.62f, 0.10f, -0.14f, -0.22f) - 0.085f;
                    float rightPlank = SdfSegment(x, y, 0.62f, 0.10f, 0.14f, -0.22f) - 0.085f;
                    float shaft = SdfSegment(x, y, 0f, 0.52f, 0f, -0.34f) - 0.045f;
                    float headL = SdfSegment(x, y, -0.18f, -0.16f, 0f, -0.44f) - 0.045f;
                    float headR = SdfSegment(x, y, 0.18f, -0.16f, 0f, -0.44f) - 0.045f;
                    outCol = BlendOver(outCol, Tint(oak, SmoothCoverage(Mathf.Min(leftPlank, rightPlank))));
                    outCol = BlendOver(outCol, Tint(gold, SmoothCoverage(Mathf.Min(shaft, Mathf.Min(headL, headR)))));
                    return outCol;
                }
                case 1: // TrollSpringTrap: zigzag coil spring + base + launch arrow
                {
                    float basePlate = SdfRoundedBox(x, y + 0.50f, 0.52f, 0.08f, 0.03f);
                    float c1 = SdfSegment(x, y, -0.36f, -0.42f, 0.36f, -0.20f) - 0.055f;
                    float c2 = SdfSegment(x, y, 0.36f, -0.20f, -0.36f, 0.02f) - 0.055f;
                    float c3 = SdfSegment(x, y, -0.36f, 0.02f, 0.36f, 0.24f) - 0.055f;
                    float topPad = SdfRoundedBox(x, y - 0.30f, 0.44f, 0.06f, 0.02f);
                    float arrow = Mathf.Min(
                        SdfSegment(x, y, -0.18f, 0.44f, 0f, 0.62f) - 0.045f,
                        SdfSegment(x, y, 0.18f, 0.44f, 0f, 0.62f) - 0.045f);
                    outCol = BlendOver(outCol, Tint(steel, SmoothCoverage(Mathf.Min(basePlate, Mathf.Min(c1, Mathf.Min(c2, c3))))));
                    outCol = BlendOver(outCol, Tint(acid, SmoothCoverage(Mathf.Min(topPad, arrow))));
                    return outCol;
                }
                case 2: // DvergrBallistaVolley: triple flying bolts + turret arc
                {
                    float arc = Mathf.Abs(SdfCircle(x + 0.35f, y, 0.50f)) - 0.045f;
                    if (x > -0.35f) arc = 1f;
                    float b1 = SdfSegment(x, y, -0.48f, 0.30f, 0.52f, 0.42f) - 0.042f;
                    float b2 = SdfSegment(x, y, -0.52f, 0.00f, 0.58f, 0.00f) - 0.048f;
                    float b3 = SdfSegment(x, y, -0.48f, -0.30f, 0.52f, -0.42f) - 0.042f;
                    float tip = Mathf.Min(
                        SdfCircle(x - 0.54f, y, 0.09f),
                        Mathf.Min(SdfCircle(x - 0.48f, y - 0.41f, 0.07f), SdfCircle(x - 0.48f, y + 0.41f, 0.07f)));
                    outCol = BlendOver(outCol, Tint(gold, SmoothCoverage(arc)));
                    outCol = BlendOver(outCol, Tint(steel, SmoothCoverage(Mathf.Min(b1, Mathf.Min(b2, b3)))));
                    outCol = BlendOver(outCol, Tint(cyan, SmoothCoverage(tip)));
                    return outCol;
                }
                case 3: // RollingCrushers: spiked boulder + motion streaks
                {
                    float body = SdfCircle(x - 0.04f, y, 0.40f);
                    float core = SdfCircle(x - 0.04f, y, 0.14f);
                    float spikes = 1f;
                    for (int k = 0; k < 8; k++)
                    {
                        float ang = k * (Mathf.PI * 0.25f);
                        float sx = 0.04f + (Mathf.Cos(ang) * 0.54f);
                        float sy = Mathf.Sin(ang) * 0.54f;
                        spikes = Mathf.Min(spikes, SdfSegment(x, y, 0.04f, 0f, sx, sy) - 0.06f);
                    }
                    float streak1 = SdfSegment(x, y, -0.66f, 0.26f, -0.40f, 0.26f) - 0.035f;
                    float streak2 = SdfSegment(x, y, -0.68f, -0.22f, -0.42f, -0.22f) - 0.035f;
                    outCol = BlendOver(outCol, Tint(orange, SmoothCoverage(Mathf.Min(streak1, streak2))));
                    outCol = BlendOver(outCol, Tint(steel, SmoothCoverage(spikes)));
                    outCol = BlendOver(outCol, Tint(oak, SmoothCoverage(body)));
                    outCol = BlendOver(outCol, Tint(dark, SmoothCoverage(core)));
                    return outCol;
                }
                case 4: // ThorObliteratorStrike: jagged lightning bolt + impact ring
                {
                    float s1 = SdfSegment(x, y, 0.14f, 0.64f, -0.22f, 0.08f) - 0.095f;
                    float s2 = SdfSegment(x, y, -0.22f, 0.08f, 0.16f, 0.08f) - 0.075f;
                    float s3 = SdfSegment(x, y, 0.16f, 0.08f, -0.18f, -0.58f) - 0.095f;
                    float ring = Mathf.Abs(SdfCircle(x, y + 0.50f, 0.28f)) - 0.04f;
                    float bolt = Mathf.Min(s1, Mathf.Min(s2, s3));
                    outCol = BlendOver(outCol, Tint(cyan, SmoothCoverage(ring) * 0.9f));
                    outCol = BlendOver(outCol, Tint(cyan, SmoothCoverage(bolt - 0.04f) * 0.65f));
                    outCol = BlendOver(outCol, Tint(white, SmoothCoverage(bolt)));
                    return outCol;
                }
                case 5: // AshlandsFlameJet: rising triple-tongue flame geyser
                {
                    float outer = Mathf.Min(
                        SdfSegment(x, y, 0f, -0.52f, 0f, 0.54f) - (0.28f * Clamp01(1f - ((y + 0.55f) * 0.72f))),
                        Mathf.Min(
                            SdfSegment(x, y, -0.24f, -0.45f, -0.30f, 0.24f) - 0.11f,
                            SdfSegment(x, y, 0.24f, -0.45f, 0.30f, 0.24f) - 0.11f));
                    float inner = SdfSegment(x, y, 0f, -0.44f, 0f, 0.26f) - (0.16f * Clamp01(1f - ((y + 0.5f) * 0.78f)));
                    float vent = SdfRoundedBox(x, y + 0.56f, 0.48f, 0.07f, 0.03f);
                    outCol = BlendOver(outCol, Tint(crimson, SmoothCoverage(outer)));
                    outCol = BlendOver(outCol, Tint(gold, SmoothCoverage(inner)));
                    outCol = BlendOver(outCol, Tint(steel, SmoothCoverage(vent)));
                    return outCol;
                }
                case 6: // FastDraugr: horned swift skull + glowing eyes
                {
                    float cranium = SdfCircle(x, y - 0.10f, 0.36f);
                    float jaw = SdfRoundedBox(x, y + 0.26f, 0.22f, 0.16f, 0.06f);
                    float skull = Mathf.Min(cranium, jaw);
                    float eyeL = SdfCircle(x + 0.14f, y - 0.06f, 0.085f);
                    float eyeR = SdfCircle(x - 0.14f, y - 0.06f, 0.085f);
                    float streak1 = SdfSegment(x, y, -0.66f, 0.34f, -0.38f, 0.34f) - 0.035f;
                    float streak2 = SdfSegment(x, y, -0.68f, -0.06f, -0.44f, -0.06f) - 0.035f;
                    outCol = BlendOver(outCol, Tint(acid, SmoothCoverage(Mathf.Min(streak1, streak2))));
                    outCol = BlendOver(outCol, Tint(new Rgba(0.76f, 0.88f, 0.72f, 1f), SmoothCoverage(skull)));
                    outCol = BlendOver(outCol, Tint(acid, SmoothCoverage(Mathf.Min(eyeL, eyeR))));
                    return outCol;
                }
                case 7: // VenomOozer: bubbling toxic blob + rising venom bubbles
                {
                    float blob = Mathf.Min(
                        SdfCircle(x, y + 0.14f, 0.42f),
                        Mathf.Min(SdfCircle(x + 0.24f, y + 0.24f, 0.24f), SdfCircle(x - 0.24f, y + 0.24f, 0.24f)));
                    float flat = Mathf.Max(blob, -y - 0.50f);
                    float b1 = SdfCircle(x - 0.22f, y - 0.40f, 0.10f);
                    float b2 = SdfCircle(x + 0.18f, y - 0.48f, 0.08f);
                    float b3 = SdfCircle(x + 0.02f, y - 0.24f, 0.07f);
                    outCol = BlendOver(outCol, Tint(new Rgba(0.24f, 0.76f, 0.22f, 1f), SmoothCoverage(flat)));
                    outCol = BlendOver(outCol, Tint(acid, SmoothCoverage(Mathf.Min(b1, Mathf.Min(b2, b3)))));
                    return outCol;
                }
                case 8: // FenringLeaper: 3 diagonal claw slashes + leap arc
                {
                    float c1 = SdfSegment(x, y, -0.46f, 0.44f, 0.18f, -0.46f) - 0.06f;
                    float c2 = SdfSegment(x, y, -0.18f, 0.54f, 0.44f, -0.34f) - 0.065f;
                    float c3 = SdfSegment(x, y, 0.12f, 0.54f, 0.56f, -0.06f) - 0.055f;
                    float arc = Mathf.Abs(SdfCircle(x + 0.10f, y + 0.45f, 0.62f)) - 0.038f;
                    if (y < -0.10f) arc = 1f;
                    outCol = BlendOver(outCol, Tint(steel, SmoothCoverage(arc) * 0.85f));
                    outCol = BlendOver(outCol, Tint(crimson, SmoothCoverage(Mathf.Min(c1, Mathf.Min(c2, c3)))));
                    return outCol;
                }
                case 9: // SiegeBrute: heavy double-bitted war-axe + horns
                {
                    float haft = SdfSegment(x, y, 0f, -0.60f, 0f, 0.54f) - 0.06f;
                    float bladeL = SdfCircle(x + 0.34f, y - 0.22f, 0.28f);
                    float bladeR = SdfCircle(x - 0.34f, y - 0.22f, 0.28f);
                    float cutL = SdfCircle(x + 0.14f, y - 0.22f, 0.18f);
                    float cutR = SdfCircle(x - 0.14f, y - 0.22f, 0.18f);
                    float blades = Mathf.Min(Mathf.Max(bladeL, -cutL), Mathf.Max(bladeR, -cutR));
                    outCol = BlendOver(outCol, Tint(oak, SmoothCoverage(haft)));
                    outCol = BlendOver(outCol, Tint(steel, SmoothCoverage(blades)));
                    outCol = BlendOver(outCol, Tint(crimson, SmoothCoverage(SdfCircle(x, y - 0.22f, 0.12f))));
                    return outCol;
                }
                case 10: // SiegeNails: crossed forged Viking nails + hammer head
                {
                    float nail1 = SdfSegment(x, y, -0.42f, 0.42f, 0.38f, -0.42f) - 0.055f;
                    float head1 = SdfSegment(x, y, -0.54f, 0.28f, -0.28f, 0.54f) - 0.06f;
                    float nail2 = SdfSegment(x, y, 0.42f, 0.42f, -0.38f, -0.42f) - 0.055f;
                    float head2 = SdfSegment(x, y, 0.28f, 0.54f, 0.54f, 0.28f) - 0.06f;
                    outCol = BlendOver(outCol, Tint(steel, SmoothCoverage(Mathf.Min(nail1, nail2))));
                    outCol = BlendOver(outCol, Tint(gold, SmoothCoverage(Mathf.Min(head1, head2))));
                    return outCol;
                }
                case 11: // SiegeDomeWard: radiant shield dome + central hearth rune
                {
                    float dome = Mathf.Abs(SdfCircle(x, y + 0.22f, 0.58f)) - 0.065f;
                    if (y < -0.24f) dome = 1f;
                    float baseLine = SdfSegment(x, y, -0.58f, -0.24f, 0.58f, -0.24f) - 0.055f;
                    float pillar = SdfRoundedBox(x, y + 0.08f, 0.12f, 0.24f, 0.04f);
                    float orb = SdfCircle(x, y - 0.20f, 0.13f);
                    outCol = BlendOver(outCol, Tint(cyan, SmoothCoverage(Mathf.Min(dome, baseLine))));
                    outCol = BlendOver(outCol, Tint(gold, SmoothCoverage(Mathf.Min(pillar, orb))));
                    return outCol;
                }
                case 12: // +Bomb (ExtraBomb): MelonBomb sphere + lit spark + '+' sign
                {
                    float bomb = SdfCircle(x + 0.08f, y + 0.12f, 0.36f);
                    float fuse = SdfSegment(x, y, -0.02f, 0.22f, 0.20f, 0.48f) - 0.045f;
                    float spark = SdfCircle(x - 0.24f, y - 0.52f, 0.10f);
                    float plusH = SdfRoundedBox(x - 0.42f, y + 0.36f, 0.18f, 0.05f, 0.02f);
                    float plusV = SdfRoundedBox(x - 0.42f, y + 0.36f, 0.05f, 0.18f, 0.02f);
                    outCol = BlendOver(outCol, Tint(dark, SmoothCoverage(bomb)));
                    outCol = BlendOver(outCol, Tint(orange, SmoothCoverage(Mathf.Abs(bomb + 0.05f) - 0.03f)));
                    outCol = BlendOver(outCol, Tint(oak, SmoothCoverage(fuse)));
                    outCol = BlendOver(outCol, Tint(gold, SmoothCoverage(spark)));
                    outCol = BlendOver(outCol, Tint(acid, SmoothCoverage(Mathf.Min(plusH, plusV))));
                    return outCol;
                }
                case 13: // +Range (BlastRange): 4-way cardinal cross blast arrows
                {
                    float horiz = SdfRoundedBox(x, y, 0.58f, 0.10f, 0.04f);
                    float vert = SdfRoundedBox(x, y, 0.10f, 0.58f, 0.04f);
                    float core = SdfCircle(x, y, 0.22f);
                    outCol = BlendOver(outCol, Tint(crimson, SmoothCoverage(Mathf.Min(horiz, vert))));
                    outCol = BlendOver(outCol, Tint(gold, SmoothCoverage(core)));
                    return outCol;
                }
                case 14: // +Skate (SkateSpeed): ice-skate boot + curved blade + speed streaks
                {
                    float boot = Mathf.Min(
                        SdfRoundedBox(x - 0.02f, y + 0.06f, 0.30f, 0.18f, 0.06f),
                        SdfRoundedBox(x + 0.14f, y - 0.20f, 0.14f, 0.22f, 0.05f));
                    float blade = SdfSegment(x, y, -0.44f, -0.34f, 0.46f, -0.34f) - 0.045f;
                    float curl = SdfSegment(x, y, 0.46f, -0.34f, 0.58f, -0.20f) - 0.04f;
                    float streak = SdfSegment(x, y, -0.66f, 0.10f, -0.40f, 0.10f) - 0.035f;
                    outCol = BlendOver(outCol, Tint(cyan, SmoothCoverage(Mathf.Min(blade, Mathf.Min(curl, streak)))));
                    outCol = BlendOver(outCol, Tint(white, SmoothCoverage(boot)));
                    return outCol;
                }
                case 15: // +Basalt: molten stepping-stone hexagon/platform + magma rim
                {
                    float outer = SdfRoundedBox(x, y + 0.06f, 0.54f, 0.26f, 0.12f);
                    float inner = SdfRoundedBox(x, y + 0.02f, 0.40f, 0.16f, 0.08f);
                    float spark1 = SdfCircle(x + 0.22f, y - 0.40f, 0.07f);
                    float spark2 = SdfCircle(x - 0.20f, y - 0.48f, 0.06f);
                    outCol = BlendOver(outCol, Tint(orange, SmoothCoverage(outer)));
                    outCol = BlendOver(outCol, Tint(dark, SmoothCoverage(inner)));
                    outCol = BlendOver(outCol, Tint(gold, SmoothCoverage(Mathf.Min(spark1, spark2))));
                    return outCol;
                }
                case 16: // CrowbarShoveBridge: iron sledge + narrow sky span
                {
                    float span = SdfRoundedBox(x, y + 0.44f, 0.62f, 0.08f, 0.02f);
                    float handle = SdfSegment(x, y, -0.36f, -0.22f, 0.30f, 0.44f) - 0.055f;
                    float head = SdfSegment(x, y, 0.08f, 0.56f, 0.48f, 0.16f) - 0.105f;
                    outCol = BlendOver(outCol, Tint(oak, SmoothCoverage(Mathf.Min(span, handle))));
                    outCol = BlendOver(outCol, Tint(steel, SmoothCoverage(head)));
                    return outCol;
                }
                case 17: // CatapultBasketDuel: catapult frame + launching boulder arc
                {
                    float baseBar = SdfRoundedBox(x, y + 0.42f, 0.56f, 0.08f, 0.03f);
                    float wheelL = SdfCircle(x + 0.34f, y + 0.50f, 0.11f);
                    float wheelR = SdfCircle(x - 0.34f, y + 0.50f, 0.11f);
                    float arm = SdfSegment(x, y, -0.24f, -0.36f, 0.34f, 0.34f) - 0.055f;
                    float boulder = SdfCircle(x - 0.36f, y - 0.44f, 0.15f);
                    outCol = BlendOver(outCol, Tint(oak, SmoothCoverage(Mathf.Min(baseBar, arm))));
                    outCol = BlendOver(outCol, Tint(steel, SmoothCoverage(Mathf.Min(wheelL, wheelR))));
                    outCol = BlendOver(outCol, Tint(orange, SmoothCoverage(boulder)));
                    return outCol;
                }
                case 18: // InstagibArbalest: crossbow prod + crosshair reticle
                {
                    float ring = Mathf.Abs(SdfCircle(x, y, 0.44f)) - 0.045f;
                    float tickH = SdfSegment(x, y, -0.60f, 0f, 0.60f, 0f) - 0.03f;
                    float tickV = SdfSegment(x, y, 0f, -0.60f, 0f, 0.60f) - 0.03f;
                    float bolt = SdfSegment(x, y, -0.44f, -0.44f, 0.44f, 0.44f) - 0.055f;
                    outCol = BlendOver(outCol, Tint(crimson, SmoothCoverage(Mathf.Min(ring, Mathf.Min(tickH, tickV)))));
                    outCol = BlendOver(outCol, Tint(cyan, SmoothCoverage(bolt)));
                    return outCol;
                }
                case 19: // VikingKnifePit: crossed silver Viking daggers
                {
                    float k1 = SdfSegment(x, y, -0.46f, -0.46f, 0.46f, 0.46f) - 0.065f;
                    float k2 = SdfSegment(x, y, 0.46f, -0.46f, -0.46f, 0.46f) - 0.065f;
                    float g1 = SdfSegment(x, y, -0.36f, -0.10f, -0.10f, -0.36f) - 0.045f;
                    float g2 = SdfSegment(x, y, 0.36f, -0.10f, 0.10f, -0.36f) - 0.045f;
                    outCol = BlendOver(outCol, Tint(steel, SmoothCoverage(Mathf.Min(k1, k2))));
                    outCol = BlendOver(outCol, Tint(gold, SmoothCoverage(Mathf.Min(g1, g2))));
                    return outCol;
                }
                case 20: // AsksvinSkyJoust: horned beast helm + diagonal joust lance
                {
                    float helm = SdfCircle(x, y + 0.04f, 0.30f);
                    float hornL = SdfSegment(x, y, -0.22f, 0.14f, -0.50f, 0.48f) - 0.06f;
                    float hornR = SdfSegment(x, y, 0.22f, 0.14f, 0.50f, 0.48f) - 0.06f;
                    float lance = SdfSegment(x, y, -0.56f, -0.46f, 0.56f, 0.20f) - 0.05f;
                    outCol = BlendOver(outCol, Tint(orange, SmoothCoverage(Mathf.Min(hornL, hornR))));
                    outCol = BlendOver(outCol, Tint(crimson, SmoothCoverage(helm)));
                    outCol = BlendOver(outCol, Tint(gold, SmoothCoverage(lance)));
                    return outCol;
                }
                case 21: // Mode LokisGauntlet: tilted Loki rune lever + spark
                {
                    float plinth = SdfRoundedBox(x, y + 0.44f, 0.46f, 0.14f, 0.04f);
                    float lever = SdfSegment(x, y, 0f, -0.34f, 0.34f, 0.44f) - 0.065f;
                    float knob = SdfCircle(x - 0.34f, y - 0.46f, 0.14f);
                    float bolt = SdfSegment(x, y, -0.44f, 0.36f, -0.20f, 0.04f) - 0.045f;
                    outCol = BlendOver(outCol, Tint(steel, SmoothCoverage(plinth)));
                    outCol = BlendOver(outCol, Tint(oak, SmoothCoverage(lever)));
                    outCol = BlendOver(outCol, Tint(orange, SmoothCoverage(knob)));
                    outCol = BlendOver(outCol, Tint(cyan, SmoothCoverage(bolt)));
                    return outCol;
                }
                case 22: // Mode DraugrSiege: fortified timber shield + Draugr eyes
                {
                    float wall = SdfRoundedBox(x, y + 0.10f, 0.56f, 0.36f, 0.06f);
                    float brace = SdfSegment(x, y, -0.52f, -0.42f, 0.52f, 0.22f) - 0.065f;
                    float eyeL = SdfCircle(x + 0.18f, y - 0.42f, 0.085f);
                    float eyeR = SdfCircle(x - 0.18f, y - 0.42f, 0.085f);
                    outCol = BlendOver(outCol, Tint(oak, SmoothCoverage(wall)));
                    outCol = BlendOver(outCol, Tint(steel, SmoothCoverage(brace)));
                    outCol = BlendOver(outCol, Tint(acid, SmoothCoverage(Mathf.Min(eyeL, eyeR))));
                    return outCol;
                }
                case 23: // Mode KnockbackDerby: checkered ice grid + blast star
                {
                    float t1 = SdfRoundedBox(x + 0.26f, y - 0.24f, 0.20f, 0.20f, 0.04f);
                    float t2 = SdfRoundedBox(x - 0.26f, y + 0.24f, 0.20f, 0.20f, 0.04f);
                    float t3 = SdfRoundedBox(x - 0.26f, y - 0.24f, 0.20f, 0.20f, 0.04f);
                    float t4 = SdfRoundedBox(x + 0.26f, y + 0.24f, 0.20f, 0.20f, 0.04f);
                    float center = SdfCircle(x, y, 0.20f);
                    outCol = BlendOver(outCol, Tint(cyan, SmoothCoverage(Mathf.Min(t1, t2))));
                    outCol = BlendOver(outCol, Tint(steel, SmoothCoverage(Mathf.Min(t3, t4))));
                    outCol = BlendOver(outCol, Tint(orange, SmoothCoverage(center)));
                    return outCol;
                }
                case 24: // Mode RunicSpleef: cracked glowing sky tile + frost pickaxe
                {
                    float tile = SdfRoundedBox(x, y + 0.22f, 0.52f, 0.26f, 0.06f);
                    float crack = SdfSegment(x, y, -0.18f, 0.02f, 0.16f, -0.44f) - 0.035f;
                    float pickH = SdfSegment(x, y, -0.24f, 0.04f, 0.34f, 0.52f) - 0.055f;
                    float pickB = SdfSegment(x, y, -0.06f, 0.58f, 0.44f, 0.18f) - 0.055f;
                    outCol = BlendOver(outCol, Tint(cyan, SmoothCoverage(tile)));
                    outCol = BlendOver(outCol, Tint(orange, SmoothCoverage(crack)));
                    outCol = BlendOver(outCol, Tint(white, SmoothCoverage(Mathf.Min(pickH, pickB))));
                    return outCol;
                }
                case 25: // Mode HotPotato: blazing Surtling Core + fuse spark halo
                {
                    float halo = Mathf.Abs(SdfCircle(x, y, 0.52f)) - 0.045f;
                    float core = SdfCircle(x, y, 0.34f);
                    float inner = SdfCircle(x, y, 0.16f);
                    float fuse = SdfSegment(x, y, 0.12f, 0.28f, 0.40f, 0.56f) - 0.045f;
                    outCol = BlendOver(outCol, Tint(crimson, SmoothCoverage(halo)));
                    outCol = BlendOver(outCol, Tint(orange, SmoothCoverage(core)));
                    outCol = BlendOver(outCol, Tint(gold, SmoothCoverage(Mathf.Min(inner, fuse))));
                    return outCol;
                }
                case 26: // Util GrappleHook: curved iron hook + braided rope
                {
                    float rope = SdfSegment(x, y, -0.48f, -0.52f, 0.18f, 0.14f) - 0.055f;
                    float hookA = SdfSegment(x, y, 0.18f, 0.14f, 0.48f, 0.44f) - 0.06f;
                    float hookB = SdfSegment(x, y, 0.48f, 0.44f, 0.10f, 0.54f) - 0.055f;
                    float hookC = SdfSegment(x, y, 0.48f, 0.44f, 0.54f, 0.08f) - 0.055f;
                    outCol = BlendOver(outCol, Tint(oak, SmoothCoverage(rope)));
                    outCol = BlendOver(outCol, Tint(steel, SmoothCoverage(Mathf.Min(hookA, Mathf.Min(hookB, hookC)))));
                    return outCol;
                }
                case 27: // Util ValkyrieWings: twin golden-cyan extraction wings
                {
                    float wL1 = SdfSegment(x, y, -0.08f, -0.18f, -0.58f, 0.42f) - 0.075f;
                    float wL2 = SdfSegment(x, y, -0.10f, -0.26f, -0.54f, 0.12f) - 0.065f;
                    float wR1 = SdfSegment(x, y, 0.08f, -0.18f, 0.58f, 0.42f) - 0.075f;
                    float wR2 = SdfSegment(x, y, 0.10f, -0.26f, 0.54f, 0.12f) - 0.065f;
                    float star = SdfCircle(x, y + 0.24f, 0.14f);
                    outCol = BlendOver(outCol, Tint(gold, SmoothCoverage(Mathf.Min(wL1, wR1))));
                    outCol = BlendOver(outCol, Tint(cyan, SmoothCoverage(Mathf.Min(wL2, wR2))));
                    outCol = BlendOver(outCol, Tint(white, SmoothCoverage(star)));
                    return outCol;
                }
                default:
                    return outCol;
            }
        }

        private static float SdfCircle(float x, float y, float r)
        {
            return Mathf.Sqrt((x * x) + (y * y)) - r;
        }

        private static float SdfRoundedBox(float x, float y, float bx, float by, float r)
        {
            float qx = Mathf.Abs(x) - (bx - r);
            float qy = Mathf.Abs(y) - (by - r);
            float ox = Mathf.Max(qx, 0f);
            float oy = Mathf.Max(qy, 0f);
            return Mathf.Sqrt((ox * ox) + (oy * oy)) + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
        }

        private static float SdfSegment(float px, float py, float ax, float ay, float bx, float by)
        {
            float pax = px - ax;
            float pay = py - ay;
            float bax = bx - ax;
            float bay = by - ay;
            float denom = (bax * bax) + (bay * bay);
            float h = denom > 0.00001f ? Clamp01(((pax * bax) + (pay * bay)) / denom) : 0f;
            float dx = pax - (bax * h);
            float dy = pay - (bay * h);
            return Mathf.Sqrt((dx * dx) + (dy * dy));
        }

        private static float SmoothCoverage(float sdf)
        {
            const float aa = 0.028f;
            if (sdf <= -aa) return 1f;
            if (sdf >= aa) return 0f;
            float t = (aa - sdf) / (2f * aa);
            return t * t * (3f - (2f * t));
        }

        private static Rgba Tint(Rgba c, float alpha)
        {
            return new Rgba(c.R, c.G, c.B, c.A * alpha);
        }

        private static Rgba LerpColor(Rgba a, Rgba b, float t)
        {
            return new Rgba(
                a.R + ((b.R - a.R) * t),
                a.G + ((b.G - a.G) * t),
                a.B + ((b.B - a.B) * t),
                a.A + ((b.A - a.A) * t));
        }

        private static Rgba BlendOver(Rgba dst, Rgba src)
        {
            float sa = Clamp01(src.A);
            if (sa <= 0.0001f)
            {
                return dst;
            }

            float da = Clamp01(dst.A);
            float outA = sa + (da * (1f - sa));
            if (outA <= 0.0001f)
            {
                return new Rgba(0f, 0f, 0f, 0f);
            }

            float inv = 1f / outA;
            return new Rgba(
                ((src.R * sa) + (dst.R * da * (1f - sa))) * inv,
                ((src.G * sa) + (dst.G * da * (1f - sa))) * inv,
                ((src.B * sa) + (dst.B * da * (1f - sa))) * inv,
                outA);
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        private static byte ToByte(float v)
        {
            int iv = Mathf.RoundToInt(Clamp01(v) * 255f);
            if (iv < 0) return 0;
            if (iv > 255) return 255;
            return (byte)iv;
        }
#endif
    }
}
