using System;
using System.Collections.Generic;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;

namespace ValheimDeathrun.UI
{
    /// <summary>
    /// Pure value-type tactical radar marker passed into <see cref="DeathrunTacticalRadar.UpdateRadar"/>.
    /// Kind legend: 0=Local, 1=Runner, 2=Loki, 3=Checkpoint, 4=PortalOrExtract,
    /// 5=TrapActive, 6=UndeadOrRival, 7=Bot.
    /// </summary>
    public struct DeathrunRadarBlip
    {
        public const byte KindLocal = 0;
        public const byte KindRunner = 1;
        public const byte KindLoki = 2;
        public const byte KindCheckpoint = 3;
        public const byte KindPortalOrExtract = 4;
        public const byte KindTrapActive = 5;
        public const byte KindUndeadOrRival = 6;
        public const byte KindBot = 7;

        public float WorldX;
        public float WorldZ;
        public byte Kind;

        public DeathrunRadarBlip(float worldX, float worldZ, byte kind)
        {
            WorldX = worldX;
            WorldZ = worldZ;
            Kind = kind;
        }
    }

    /// <summary>
    /// Zero-allocation 4 Hz 128x128 tactical minimap radar swapped onto
    /// <see cref="Minimap.m_mapImageSmall"/> during active ValheimDeathrun matches.
    /// Blocks vanilla <see cref="Minimap.UpdateExplore"/> while active so SE sky courses
    /// never pollute survival world fog-of-war.
    /// </summary>
    public static class DeathrunTacticalRadar
    {
        public const int RadarTextureSize = 128;
        public const float DefaultRadarHalfSpanMeters = 65f;

        private const float UpdateIntervalSec = 0.25f; // 4 Hz
        private const float RadarCenterCoord = 63.5f;
        private const float RadarUsableRadiusPx = 58f;
        private const float RadarOuterRadiusSq = 62.5f * 62.5f;
        private const float RadarMaskRadiusSq = 60.0f * 60.0f;

        private static readonly Color32 OuterMaskColor = new Color32(14, 10, 7, 252);
        private static readonly Color32 BezelColor = new Color32(138, 112, 58, 240);
        private static readonly Color32 BackgroundColor = new Color32(14, 18, 28, 232);
        private static readonly Color32 RangeRingColor = new Color32(30, 42, 62, 232);
        private static readonly Color32 CrosshairColor = new Color32(24, 34, 50, 232);
        private static readonly Color32 NorthTickColor = new Color32(236, 212, 134, 255);
        private static readonly Color32 DarkOutlineColor = new Color32(10, 12, 18, 244);

        private static readonly Color32 LocalPlayerWhiteColor = new Color32(255, 255, 255, 255);
        private static readonly Color32 RunnerGreenColor = new Color32(72, 238, 114, 255);
        private static readonly Color32 LokiCrimsonColor = new Color32(255, 59, 107, 255);
        private static readonly Color32 CheckpointCyanColor = new Color32(51, 240, 255, 255);
        private static readonly Color32 PortalGoldColor = new Color32(255, 214, 68, 255);
        private static readonly Color32 PortalCoreColor = new Color32(255, 246, 178, 255);
        private static readonly Color32 TrapActiveRedColor = new Color32(255, 58, 48, 255);
        private static readonly Color32 TrapRingRedColor = new Color32(232, 46, 42, 224);
        private static readonly Color32 UndeadOrangeColor = new Color32(255, 132, 52, 255);
        private static readonly Color32 BotVioletColor = new Color32(198, 124, 255, 255);

        private static readonly Color32[] PixelBuffer = new Color32[RadarTextureSize * RadarTextureSize];
        private static readonly Color32[] BackgroundTemplate = BuildBackgroundTemplate();
        private static readonly Rect FullUvRect = new Rect(0f, 0f, 1f, 1f);

        private static Texture2D _radarTex;
        private static Texture _originalSmallMapTex;
        private static Material _originalSmallMapMat;
        private static Rect _originalSmallMapUvRect = new Rect(0f, 0f, 1f, 1f);
        private static bool _hasOriginalSmallMapUvRect;
        private static bool _originalBiomeSmallActive = true;
        private static bool _hasSavedBiomeSmallState;
        private static bool _originalPinRootSmallActive = true;
        private static bool _hasSavedPinRootSmallState;
        private static bool _originalPinNameRootSmallActive = true;
        private static bool _hasSavedPinNameRootSmallState;
        private static bool _isSwapped;
        private static bool _suppressWorldMapExplore;
        private static float _accumSec;

        public static bool IsRadarActive => _isSwapped;

        /// <summary>
        /// Pure north-up projection from world (X, Z) to clamped 128x128 pixel coordinates [0..127].
        /// </summary>
        public static void WorldToPixel(
            float worldX,
            float worldZ,
            float centerX,
            float centerZ,
            float halfSpanMeters,
            out int px,
            out int py)
        {
            float safeSpan = halfSpanMeters > 1f ? halfSpanMeters : DefaultRadarHalfSpanMeters;
            float normX = (worldX - centerX) / safeSpan;
            float normZ = (worldZ - centerZ) / safeSpan;

            float rawX = RadarCenterCoord + normX * RadarUsableRadiusPx;
            float rawY = RadarCenterCoord + normZ * RadarUsableRadiusPx;

            px = ClampPixel((int)Math.Round(rawX));
            py = ClampPixel((int)Math.Round(rawY));
        }

        /// <summary>
        /// Vector3 convenience overload for north-up world (X, Z) projection to [0..127].
        /// </summary>
        public static void WorldToPixel(
            Vector3 worldPos,
            Vector3 centerPos,
            float halfSpanMeters,
            out int px,
            out int py)
        {
            WorldToPixel(worldPos.x, worldPos.z, centerPos.x, centerPos.z, halfSpanMeters, out px, out py);
        }

        public static void UpdateRadar(
            float dt,
            bool isActive,
            bool enabled,
            Vector3 arenaCenter,
            float halfSpanMeters,
            Vector3 localPlayerPos,
            float localYawDeg,
            IReadOnlyList<DeathrunRadarBlip> blips)
        {
            if (GUIManager.IsHeadless())
            {
                _suppressWorldMapExplore = false;
                return;
            }

            _suppressWorldMapExplore = isActive;

            bool shouldRun =
                isActive &&
                enabled &&
                Minimap.instance != null &&
                Minimap.instance.m_mapImageSmall != null;

            if (!shouldRun)
            {
                if (_isSwapped)
                {
                    RestoreOriginalMap();
                }

                return;
            }

            bool justSwapped = EnsureRadarTextureAndSwap(Minimap.instance.m_mapImageSmall);
            EnforceRadarRawImageLock(Minimap.instance.m_mapImageSmall);
            SuppressVanillaBiomeText(Minimap.instance);
            SuppressVanillaSmallPins(Minimap.instance);

            _accumSec += dt > 0f ? dt : 0f;
            if (!justSwapped && _accumSec < UpdateIntervalSec)
            {
                return;
            }

            _accumSec = justSwapped ? 0f : (_accumSec % UpdateIntervalSec);
            RenderRadarFrame(arenaCenter, halfSpanMeters, localPlayerPos, localYawDeg, blips);
        }

        public static void RestoreOriginalMap()
        {
            _accumSec = 0f;

            if (!_isSwapped)
            {
                return;
            }

            if (!GUIManager.IsHeadless() &&
                Minimap.instance != null &&
                Minimap.instance.m_mapImageSmall != null)
            {
                RawImage smallMap = Minimap.instance.m_mapImageSmall;
                if (_originalSmallMapTex != null && smallMap.texture == _radarTex)
                {
                    smallMap.texture = _originalSmallMapTex;
                }

                smallMap.material = _originalSmallMapMat;
                if (_hasOriginalSmallMapUvRect)
                {
                    smallMap.uvRect = _originalSmallMapUvRect;
                }
            }

            if (!GUIManager.IsHeadless() && Minimap.instance != null)
            {
                if (_hasSavedBiomeSmallState && Minimap.instance.m_biomeNameSmall != null)
                {
                    Minimap.instance.m_biomeNameSmall.gameObject.SetActive(_originalBiomeSmallActive);
                }

                if (_hasSavedPinRootSmallState && Minimap.instance.m_pinRootSmall != null)
                {
                    Minimap.instance.m_pinRootSmall.gameObject.SetActive(_originalPinRootSmallActive);
                }

                if (_hasSavedPinNameRootSmallState && Minimap.instance.m_pinNameRootSmall != null)
                {
                    Minimap.instance.m_pinNameRootSmall.gameObject.SetActive(_originalPinNameRootSmallActive);
                }
            }

            _isSwapped = false;
            _originalSmallMapTex = null;
            _originalSmallMapMat = null;
            _hasOriginalSmallMapUvRect = false;
            _hasSavedBiomeSmallState = false;
            _hasSavedPinRootSmallState = false;
            _hasSavedPinNameRootSmallState = false;
        }

        public static void Dispose()
        {
            _suppressWorldMapExplore = false;
            RestoreOriginalMap();

            if (!GUIManager.IsHeadless() && _radarTex != null)
            {
                UnityEngine.Object.Destroy(_radarTex);
                _radarTex = null;
            }
        }

        private static bool EnsureRadarTextureAndSwap(RawImage smallMapImage)
        {
            if (_radarTex == null)
            {
                _radarTex = new Texture2D(RadarTextureSize, RadarTextureSize, TextureFormat.RGBA32, false)
                {
                    name = "ValheimDeathrun_TacticalRadarTex",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp
                };
            }

            if (!_isSwapped)
            {
                if (smallMapImage.texture != _radarTex)
                {
                    _originalSmallMapTex = smallMapImage.texture;
                    smallMapImage.texture = _radarTex;
                }

                _originalSmallMapMat = smallMapImage.material;
                _originalSmallMapUvRect = smallMapImage.uvRect;
                _hasOriginalSmallMapUvRect = true;
                smallMapImage.material = null;
                smallMapImage.uvRect = FullUvRect;

                _isSwapped = true;
                return true;
            }

            if (smallMapImage.texture != _radarTex)
            {
                _originalSmallMapTex = smallMapImage.texture;
                smallMapImage.texture = _radarTex;
                smallMapImage.material = null;
                smallMapImage.uvRect = FullUvRect;
                return true;
            }

            EnforceRadarRawImageLock(smallMapImage);
            return false;
        }

        private static void EnforceRadarRawImageLock(RawImage smallMapImage)
        {
            if (smallMapImage == null)
            {
                return;
            }

            if (smallMapImage.material != null)
            {
                smallMapImage.material = null;
            }

            if (smallMapImage.uvRect != FullUvRect)
            {
                smallMapImage.uvRect = FullUvRect;
            }
        }

        private static void SuppressVanillaBiomeText(Minimap minimap)
        {
            if (minimap == null || minimap.m_biomeNameSmall == null)
            {
                return;
            }

            GameObject biomeGo = minimap.m_biomeNameSmall.gameObject;
            if (!_hasSavedBiomeSmallState)
            {
                _originalBiomeSmallActive = biomeGo.activeSelf;
                _hasSavedBiomeSmallState = true;
            }

            if (biomeGo.activeSelf)
            {
                biomeGo.SetActive(false);
            }
        }

        private static void SuppressVanillaSmallPins(Minimap minimap)
        {
            if (minimap == null)
            {
                return;
            }

            if (minimap.m_pinRootSmall != null)
            {
                GameObject pinRootGo = minimap.m_pinRootSmall.gameObject;
                if (!_hasSavedPinRootSmallState)
                {
                    _originalPinRootSmallActive = pinRootGo.activeSelf;
                    _hasSavedPinRootSmallState = true;
                }

                if (pinRootGo.activeSelf)
                {
                    pinRootGo.SetActive(false);
                }
            }

            if (minimap.m_pinNameRootSmall != null)
            {
                GameObject pinNameRootGo = minimap.m_pinNameRootSmall.gameObject;
                if (!_hasSavedPinNameRootSmallState)
                {
                    _originalPinNameRootSmallActive = pinNameRootGo.activeSelf;
                    _hasSavedPinNameRootSmallState = true;
                }

                if (pinNameRootGo.activeSelf)
                {
                    pinNameRootGo.SetActive(false);
                }
            }
        }

        private static void RenderRadarFrame(
            Vector3 arenaCenter,
            float halfSpanMeters,
            Vector3 localPlayerPos,
            float localYawDeg,
            IReadOnlyList<DeathrunRadarBlip> blips)
        {
            if (_radarTex == null)
            {
                return;
            }

            Array.Copy(BackgroundTemplate, PixelBuffer, PixelBuffer.Length);

            float safeSpan = halfSpanMeters > 1f ? halfSpanMeters : DefaultRadarHalfSpanMeters;

            if (blips != null)
            {
                int count = blips.Count;

                // Pass 1: Active traps & Breach alerts + Portals / Extraction beacons
                for (int i = 0; i < count; i++)
                {
                    DeathrunRadarBlip blip = blips[i];
                    if (!IsValidCoord(blip.WorldX, blip.WorldZ))
                    {
                        continue;
                    }

                    if (blip.Kind == DeathrunRadarBlip.KindTrapActive)
                    {
                        WorldToPixel(blip.WorldX, blip.WorldZ, arenaCenter.x, arenaCenter.z, safeSpan, out int tx, out int ty);
                        DrawRing(tx, ty, 6, TrapRingRedColor);
                        DrawCross(tx, ty, 3, TrapActiveRedColor);
                    }
                    else if (blip.Kind == DeathrunRadarBlip.KindPortalOrExtract)
                    {
                        WorldToPixel(blip.WorldX, blip.WorldZ, arenaCenter.x, arenaCenter.z, safeSpan, out int px, out int py);
                        DrawRing(px, py, 6, PortalGoldColor);
                        DrawDisc(px, py, 4, DarkOutlineColor);
                        DrawDiamond(px, py, 3, PortalGoldColor);
                        SetPixelMasked(px, py, PortalCoreColor);
                    }
                }

                // Pass 2: Checkpoints
                for (int i = 0; i < count; i++)
                {
                    DeathrunRadarBlip blip = blips[i];
                    if (blip.Kind != DeathrunRadarBlip.KindCheckpoint || !IsValidCoord(blip.WorldX, blip.WorldZ))
                    {
                        continue;
                    }

                    WorldToPixel(blip.WorldX, blip.WorldZ, arenaCenter.x, arenaCenter.z, safeSpan, out int cx, out int cy);
                    DrawDisc(cx, cy, 3, DarkOutlineColor);
                    DrawDiamond(cx, cy, 2, CheckpointCyanColor);
                }

                // Pass 3: Runners, Loki, Undead/Rivals & Bots
                for (int i = 0; i < count; i++)
                {
                    DeathrunRadarBlip blip = blips[i];
                    if (!IsValidCoord(blip.WorldX, blip.WorldZ))
                    {
                        continue;
                    }

                    switch (blip.Kind)
                    {
                        case DeathrunRadarBlip.KindRunner:
                        {
                            WorldToPixel(blip.WorldX, blip.WorldZ, arenaCenter.x, arenaCenter.z, safeSpan, out int rx, out int ry);
                            DrawDisc(rx, ry, 3, DarkOutlineColor);
                            DrawDisc(rx, ry, 2, RunnerGreenColor);
                            break;
                        }
                        case DeathrunRadarBlip.KindLoki:
                        {
                            WorldToPixel(blip.WorldX, blip.WorldZ, arenaCenter.x, arenaCenter.z, safeSpan, out int lx, out int ly);
                            DrawDisc(lx, ly, 4, DarkOutlineColor);
                            DrawDiamond(lx, ly, 3, LokiCrimsonColor);
                            break;
                        }
                        case DeathrunRadarBlip.KindUndeadOrRival:
                        {
                            WorldToPixel(blip.WorldX, blip.WorldZ, arenaCenter.x, arenaCenter.z, safeSpan, out int ux, out int uy);
                            DrawDisc(ux, uy, 3, DarkOutlineColor);
                            DrawDisc(ux, uy, 2, UndeadOrangeColor);
                            break;
                        }
                        case DeathrunRadarBlip.KindBot:
                        {
                            WorldToPixel(blip.WorldX, blip.WorldZ, arenaCenter.x, arenaCenter.z, safeSpan, out int bx, out int by);
                            DrawDisc(bx, by, 3, DarkOutlineColor);
                            DrawDiamond(bx, by, 2, BotVioletColor);
                            break;
                        }
                    }
                }
            }

            // Pass 4: Local player directional white chevron (always on top)
            if (IsValidCoord(localPlayerPos.x, localPlayerPos.z))
            {
                WorldToPixel(localPlayerPos.x, localPlayerPos.z, arenaCenter.x, arenaCenter.z, safeSpan, out int lpx, out int lpy);
                DrawLocalPlayerArrow(lpx, lpy, localYawDeg);
            }

            _radarTex.SetPixels32(PixelBuffer);
            _radarTex.Apply(false, false);
        }

        private static Color32[] BuildBackgroundTemplate()
        {
            var buf = new Color32[RadarTextureSize * RadarTextureSize];
            for (int y = 0; y < RadarTextureSize; y++)
            {
                float dy = y - RadarCenterCoord;
                for (int x = 0; x < RadarTextureSize; x++)
                {
                    float dx = x - RadarCenterCoord;
                    float distSq = dx * dx + dy * dy;
                    int idx = y * RadarTextureSize + x;

                    if (distSq > RadarOuterRadiusSq)
                    {
                        buf[idx] = OuterMaskColor;
                        continue;
                    }

                    float dist = (float)Math.Sqrt(distSq);
                    if (dist >= 60.2f)
                    {
                        buf[idx] = BezelColor;
                    }
                    else if (Math.Abs(dist - 20f) <= 0.65f || Math.Abs(dist - 40f) <= 0.65f)
                    {
                        buf[idx] = RangeRingColor;
                    }
                    else if (x == 64 || y == 64)
                    {
                        buf[idx] = CrosshairColor;
                    }
                    else
                    {
                        buf[idx] = BackgroundColor;
                    }
                }
            }

            // North compass tick at top of circular bezel
            for (int y = 120; y <= 125; y++)
            {
                buf[y * RadarTextureSize + 63] = NorthTickColor;
                buf[y * RadarTextureSize + 64] = NorthTickColor;
            }

            return buf;
        }

        private static void DrawLocalPlayerArrow(int cx, int cy, float yawDeg)
        {
            float rad = yawDeg * Mathf.Deg2Rad;
            float fx = Mathf.Sin(rad);
            float fy = Mathf.Cos(rad);
            float rx = fy;
            float ry = -fx;

            int tipX = Mathf.RoundToInt(cx + fx * 5.0f);
            int tipY = Mathf.RoundToInt(cy + fy * 5.0f);
            int leftX = Mathf.RoundToInt(cx - fx * 3.0f - rx * 3.2f);
            int leftY = Mathf.RoundToInt(cy - fy * 3.0f - ry * 3.2f);
            int rightX = Mathf.RoundToInt(cx - fx * 3.0f + rx * 3.2f);
            int rightY = Mathf.RoundToInt(cy - fy * 3.0f + ry * 3.2f);

            DrawDisc(cx, cy, 3, DarkOutlineColor);
            DrawLine(cx, cy, tipX, tipY, LocalPlayerWhiteColor);
            DrawLine(tipX, tipY, leftX, leftY, LocalPlayerWhiteColor);
            DrawLine(tipX, tipY, rightX, rightY, LocalPlayerWhiteColor);
            DrawDisc(cx, cy, 1, LocalPlayerWhiteColor);
        }

        private static void DrawCross(int cx, int cy, int armLen, Color32 color)
        {
            for (int d = -armLen; d <= armLen; d++)
            {
                SetPixelMasked(cx + d, cy + d, color);
                SetPixelMasked(cx + d, cy - d, color);
            }
        }

        private static void DrawDisc(int cx, int cy, int radius, Color32 color)
        {
            int rSq = radius * radius;
            for (int dy = -radius; dy <= radius; dy++)
            {
                int py = cy + dy;
                if (py < 0 || py >= RadarTextureSize)
                {
                    continue;
                }

                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (dx * dx + dy * dy > rSq)
                    {
                        continue;
                    }

                    SetPixelMasked(cx + dx, py, color);
                }
            }
        }

        private static void DrawDiamond(int cx, int cy, int radius, Color32 color)
        {
            for (int dy = -radius; dy <= radius; dy++)
            {
                int rem = radius - Math.Abs(dy);
                for (int dx = -rem; dx <= rem; dx++)
                {
                    SetPixelMasked(cx + dx, cy + dy, color);
                }
            }
        }

        private static void DrawRing(int cx, int cy, int radius, Color32 color)
        {
            if (radius <= 0)
            {
                SetPixelMasked(cx, cy, color);
                return;
            }

            int x = radius;
            int y = 0;
            int err = 1 - x;
            while (x >= y)
            {
                SetPixelMasked(cx + x, cy + y, color);
                SetPixelMasked(cx + y, cy + x, color);
                SetPixelMasked(cx - y, cy + x, color);
                SetPixelMasked(cx - x, cy + y, color);
                SetPixelMasked(cx - x, cy - y, color);
                SetPixelMasked(cx - y, cy - x, color);
                SetPixelMasked(cx + y, cy - x, color);
                SetPixelMasked(cx + x, cy - y, color);

                y++;
                if (err < 0)
                {
                    err += 2 * y + 1;
                }
                else
                {
                    x--;
                    err += 2 * (y - x + 1);
                }
            }
        }

        private static void DrawLine(int x0, int y0, int x1, int y1, Color32 color)
        {
            int dx = Math.Abs(x1 - x0);
            int sx = x0 < x1 ? 1 : -1;
            int dy = -Math.Abs(y1 - y0);
            int sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;

            for (int steps = 0; steps < 64; steps++)
            {
                SetPixelMasked(x0, y0, color);
                if (x0 == x1 && y0 == y1)
                {
                    break;
                }

                int e2 = 2 * err;
                if (e2 >= dy)
                {
                    err += dy;
                    x0 += sx;
                }

                if (e2 <= dx)
                {
                    err += dx;
                    y0 += sy;
                }
            }
        }

        private static void SetPixelMasked(int x, int y, Color32 color)
        {
            if (x < 0 || x >= RadarTextureSize || y < 0 || y >= RadarTextureSize)
            {
                return;
            }

            float dx = x - RadarCenterCoord;
            float dy = y - RadarCenterCoord;
            if (dx * dx + dy * dy > RadarMaskRadiusSq)
            {
                return;
            }

            PixelBuffer[y * RadarTextureSize + x] = color;
        }

        private static int ClampPixel(int p)
        {
            if (p < 0) return 0;
            if (p >= RadarTextureSize) return RadarTextureSize - 1;
            return p;
        }

        private static bool IsValidCoord(float x, float z)
        {
            return !float.IsNaN(x) &&
                   !float.IsNaN(z) &&
                   !float.IsInfinity(x) &&
                   !float.IsInfinity(z);
        }

        [HarmonyPatch(typeof(Minimap), nameof(Minimap.UpdateExplore), new[] { typeof(float), typeof(Player) })]
        private static class MinimapUpdateExploreGuardPatch
        {
            private static bool Prefix()
            {
                return !_suppressWorldMapExplore;
            }
        }

        [HarmonyPatch(typeof(Minimap), nameof(Minimap.CenterMap))]
        private static class MinimapCenterMapRadarLockPatch
        {
            [HarmonyPostfix]
            private static void Postfix(Minimap __instance)
            {
                if (!_isSwapped || __instance == null || __instance.m_mapImageSmall == null)
                {
                    return;
                }

                if (_radarTex != null && __instance.m_mapImageSmall.texture != _radarTex)
                {
                    __instance.m_mapImageSmall.texture = _radarTex;
                }

                EnforceRadarRawImageLock(__instance.m_mapImageSmall);
                SuppressVanillaBiomeText(__instance);
                SuppressVanillaSmallPins(__instance);
            }
        }

        [HarmonyPatch(typeof(Minimap), nameof(Minimap.UpdateBiome), new[] { typeof(Player) })]
        private static class MinimapUpdateBiomeSuppressPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Minimap __instance)
            {
                if (!_isSwapped || __instance == null)
                {
                    return true;
                }

                SuppressVanillaBiomeText(__instance);
                return __instance.m_mode == Minimap.MapMode.Large;
            }
        }
    }
}
