using HarmonyLib;
using UnityEngine;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Arena
{
    /// <summary>
    /// Unlocks Valheim 1.0 Recast NavMesh baking for the Y = 5600m ValheimDeathrun SE Sky Arena.
    /// Vanilla Pathfinding.GetTilePos centers tiles at Y = 2500m (baking [-500m, +5500m]),
    /// missing Y = 5600m by 100m. Shifting tile center Y to 3000m exclusively within +/-128m
    /// of the active SE course center (4096, 5600, -4096) while Deathrun owns the cross-mod mutex
    /// expands the bake window to [0m, +6000m] with zero impact on survival-world or sibling-mod quadrants.
    /// </summary>
    [HarmonyPatch(typeof(Pathfinding))]
    public static class SkyArenaPathfindingPatches
    {
        public const float SkyArenaTileCenterY = 3000f;
        public const float SkyArenaAltitudeFloorY = 5400f;
        public const float ActiveArenaHalfExtentXZ = 128f;

        public static Vector3 GetActiveArenaCenter()
        {
            return DeathrunCourseManager.CourseOrigin;
        }

        public static void PokeArenaNavMesh(Vector3 center)
        {
            Pathfinding pf = Pathfinding.instance;
            if (pf == null)
            {
                return;
            }

            Vector3[] offsets =
            {
                Vector3.zero,
                new Vector3(24f, 0f, 24f),
                new Vector3(-24f, 0f, 24f),
                new Vector3(24f, 0f, -24f),
                new Vector3(-24f, 0f, -24f),
                new Vector3(0f, 0f, 36f),
                new Vector3(0f, 0f, -18f),
                new Vector3(0f, 0f, -26f),
                new Vector3(0f, 0f, -36f)
            };

            for (int i = 0; i < offsets.Length; i++)
            {
                Vector3 pt = center + offsets[i];
                pf.PokeArea(pt, Pathfinding.AgentType.Humanoid);
                pf.PokeArea(pt, Pathfinding.AgentType.TrollSize);
            }
        }

        private static bool IsSkyCourseNavUnlocked()
        {
            return DeathrunCrossModMutex.IsOwnedByDeathrun();
        }

        [HarmonyPatch(nameof(Pathfinding.GetTilePos), new[] { typeof(Vector3Int) })]
        [HarmonyPostfix]
        private static void GetTilePos_Postfix(ref Vector3 __result)
        {
            if (!IsSkyCourseNavUnlocked())
            {
                return;
            }

            Vector3 origin = GetActiveArenaCenter();
            if (origin.y < SkyArenaAltitudeFloorY)
            {
                return;
            }

            if (Mathf.Abs(__result.x - origin.x) <= ActiveArenaHalfExtentXZ &&
                Mathf.Abs(__result.z - origin.z) <= ActiveArenaHalfExtentXZ)
            {
                __result.y = SkyArenaTileCenterY;
            }
        }

        [HarmonyPatch(nameof(Pathfinding.IsUnderTerrain), new[] { typeof(Vector3) })]
        [HarmonyPostfix]
#pragma warning disable Harmony003
        private static void IsUnderTerrain_Postfix([HarmonyArgument(0)] Vector3 p, ref bool __result)
        {
            if (!__result || !IsSkyCourseNavUnlocked() || p.y < SkyArenaAltitudeFloorY)
            {
                return;
            }

            Vector3 origin = GetActiveArenaCenter();
            if (Mathf.Abs(p.x - origin.x) <= ActiveArenaHalfExtentXZ &&
                Mathf.Abs(p.z - origin.z) <= ActiveArenaHalfExtentXZ)
            {
                __result = false;
            }
        }
#pragma warning restore Harmony003
    }
}
