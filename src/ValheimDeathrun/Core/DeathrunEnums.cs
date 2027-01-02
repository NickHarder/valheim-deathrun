using System;

namespace ValheimDeathrun.Core
{
    /// <summary>
    /// Active minigame mode hosted by ValheimDeathrun in the SE sky quadrant.
    /// </summary>
    public enum DeathrunGameMode
    {
        LokisGauntlet = 0,
        DraugrSiege = 1,
        KnockbackDerby = 2,
        RunicSpleef = 3,
        HotPotato = 4
    }

    /// <summary>
    /// Server-authoritative lifecycle phase across all three Deathrun game modes.
    /// </summary>
    public enum DeathrunPhase
    {
        Idle = 0,
        Lobby = 1,
        Prep = 2,
        Running = 3,
        FinaleSelect = 4,
        FinaleDuel = 5,
        Fortify = 6,
        Siege = 7,
        Extraction = 8,
        DerbyActive = 9,
        RoundEnd = 10
    }

    /// <summary>
    /// Player role assignment during an active Deathrun round.
    /// </summary>
    public enum DeathrunRole
    {
        None = 0,
        Runner = 1,
        Loki = 2,
        Spectator = 3,
        Survivor = 4,
        Undead = 5,
        DerbySkater = 6
    }

    /// <summary>
    /// Six authentic Valheim 1.0 trap archetypes activated by Loki or AI Loki TrapBot.
    /// </summary>
    public enum TrapArchetype
    {
        DrawbridgeDrop = 0,
        TrollSpringTrap = 1,
        DvergrBallistaVolley = 2,
        RollingCrushers = 3,
        ThorObliteratorStrike = 4,
        AshlandsFlameJet = 5
    }

    /// <summary>
    /// Selectable 1v1 Valhalla End-Portal finale duels in Loki's Gauntlet.
    /// </summary>
    public enum DeathrunFinaleMode
    {
        CrowbarShoveBridge = 0,
        CatapultBasketDuel = 1,
        InstagibArbalest = 2,
        VikingKnifePit = 3,
        AsksvinSkyJoust = 4
    }

    /// <summary>
    /// Playable Undead classes for infected players in Draugr Barricade Siege.
    /// </summary>
    public enum UndeadClass
    {
        FastDraugr = 0,
        VenomOozer = 1,
        FenringLeaper = 2,
        SiegeBrute = 3
    }

    /// <summary>
    /// Pickup powerups dropped by shattered tiles in Ice-Skate Knockback Derby.
    /// </summary>
    public enum DerbyPowerupType
    {
        ExtraBomb = 0,
        BlastRange = 1,
        SkateSpeed = 2
    }

    /// <summary>
    /// Immutable plugin identity, 4-mod coexistence mutex contract, and SE sky sector coordinates.
    /// </summary>
    public static class DeathrunConstants
    {
        public const string PluginGuid = "com.nharder.valheimdeathrun";
        public const string PluginName = "ValheimDeathrun";
        public const string PluginVersion = "1.2.0";

        public const string CrossModMutexKey = "ValheimPartyMods.ActiveGamemode";
        public const string CrossModMutexToken = "Deathrun";

        public const float CourseCenterX = 4096f;
        public const float CourseAltitudeY = 5600f;
        public const float CourseCenterZ = -4096f;
        public const float KillFloorY = 5560f;
        public const float DerbyKillFloorY = 5584f;

        public const float OrphanSweepMinY = 5450f;
        public const float OrphanSweepMinX = 2500f;
        public const float OrphanSweepMaxZ = -2500f;

        // Monumental 2.04m Loki pedestal & Siege Aegis Pyre layout invariants (all 5 widened 6.0m Gauntlets / all 4 Sieges)
        public const float UnifiedLokiPedestalX = 13.45f;
        public const float LokiWalkwayLaneX = 10.95f;
        public const float LokiPedestalEastHalfWidth = 0.72f;
        public const float LokiPedestalLeverWestExtent = 1.2554f;
        public const float SiegeAegisPyreOffsetZ = 2.4f;
        public const float SiegeAegisPyreMaxHp = 1200f;

        public static bool IsBuiltInGauntletCourse(string courseName)
        {
            if (string.IsNullOrWhiteSpace(courseName))
            {
                return false;
            }

            return string.Equals(courseName, "BifrostRun", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(courseName, "AshlandsForgeRun", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(courseName, "DeepNorthGlacierRun", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(courseName, "MistlandsSpireRun", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(courseName, "SunkenCryptRun", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsBuiltInSiegeCourse(string courseName)
        {
            if (string.IsNullOrWhiteSpace(courseName))
            {
                return false;
            }

            return string.Equals(courseName, "MeadhallHoldout", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(courseName, "AshlandsCharredBastion", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(courseName, "MistlandsDvergrKeep", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(courseName, "DeepNorthFrosthold", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsBuiltInDerbyCourse(string courseName)
        {
            if (string.IsNullOrWhiteSpace(courseName))
            {
                return false;
            }

            return string.Equals(courseName, "GlacierDerbyGrid", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(courseName, "AshlandsMagmaDonut", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(courseName, "BifrostIslandPads", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(courseName, "DeepNorthShatterRink", StringComparison.OrdinalIgnoreCase);
        }

        public const string ChatCommandPrefix = "/dr";
        public const string ConsoleCommandPrefix = "dr_";
    }

    /// <summary>
    /// Registry of all dr_* ZDO metadata keys written by ValheimDeathrun.
    /// </summary>
    public static class DeathrunZdoKeys
    {
        public const string CoursePiece = "dr_course_piece";
        public const string BarricadePiece = "dr_barricade_piece";
        public const string CourseInstanceId = "dr_course_instance_id";
        public const string TrapId = "dr_trap_id";
        public const string TrapActive = "dr_trap_active";
        public const string DerbyTile = "dr_derby_tile";
        public const string DerbyTileHp = "dr_derby_hp";
        public const string BasaltPad = "dr_basalt_pad";
        public const string CatapultDuel = "dr_catapult_duel";
        public const string CheckpointId = "dr_checkpoint_id";
        public const string SiegeWard = "dr_siege_ward";
        public const string RodeoMount = "dr_rodeo_mount";
        public const string AsksvinMount = RodeoMount;
        public const string SiegeMob = "dr_siege_mob";

        public static readonly string[] AllAllowedKeys =
        {
            CoursePiece,
            BarricadePiece,
            CourseInstanceId,
            TrapId,
            TrapActive,
            DerbyTile,
            DerbyTileHp,
            BasaltPad,
            CatapultDuel,
            CheckpointId,
            SiegeWard,
            RodeoMount,
            SiegeMob
        };
    }

    /// <summary>
    /// Registry of all DR_* ZRoutedRpc channel names used by ValheimDeathrun.
    /// </summary>
    public static class DeathrunRpcNames
    {
        public const string MatchState = "DR_MatchState";
        public const string TrapTriggerReq = "DR_TrapTriggerReq";
        public const string TrapStateSync = "DR_TrapStateSync";
        public const string FinaleSelectReq = "DR_FinaleSelectReq";
        public const string BarricadeActionReq = "DR_BarricadeActionReq";
        public const string DerbyBombDropReq = "DR_DerbyBombDropReq";
        public const string DerbyBombBoom = "DR_DerbyBombBoom";
        public const string DerbyPowerupPickup = "DR_DerbyPowerupPickup";
        public const string BasaltPadReq = "DR_BasaltPadReq";
        public const string UndeadClassReq = "DR_UndeadClassReq";
        public const string HostCommandReq = "DR_HostCommandReq";
        public const string ScoreboardSync = "DR_ScoreboardSync";
        public const string BalanceSync = "DR_BalanceSync";
        public const string PersonalBestSync = "DR_PersonalBestSync";
        public const string TeleportPeer = "DR_TeleportPeer";
        public const string TrapImpulse = "DR_TrapImpulse";
        public const string BotSync = "DR_BotSync";
        public const string CustomCourseSync = "DR_CustomCourseSync";
        public const string KillcamEvent = "DR_KillcamEvent";
        public const string ForceDismount = "DR_ForceDismount";
        public const string MatchAwardsSync = "DR_MatchAwardsSync";
        public const string ObjectiveReq = "DR_ObjectiveReq";
        public const string SpleefTileWarn = "DR_SpleefTileWarn";
        public const string HotPotatoSync = "DR_HotPotatoSync";

        public static readonly string[] AllRpcNames =
        {
            MatchState,
            TrapTriggerReq,
            TrapStateSync,
            FinaleSelectReq,
            BarricadeActionReq,
            DerbyBombDropReq,
            DerbyBombBoom,
            DerbyPowerupPickup,
            BasaltPadReq,
            UndeadClassReq,
            HostCommandReq,
            ScoreboardSync,
            BalanceSync,
            PersonalBestSync,
            TeleportPeer,
            TrapImpulse,
            BotSync,
            CustomCourseSync,
            KillcamEvent,
            ForceDismount,
            MatchAwardsSync,
            ObjectiveReq,
            SpleefTileWarn,
            HotPotatoSync
        };
    }

    /// <summary>
    /// AppDomain-scoped mutex coordinating active gamemode ownership across
    /// ValheimPropHunt, ValheimTTT, ValheimFlood, and ValheimDeathrun.
    /// </summary>
    public static class DeathrunCrossModMutex
    {
        private static readonly object SyncLock = new object();

        public static string GetCurrentOwner()
        {
            lock (SyncLock)
            {
                object raw = AppDomain.CurrentDomain.GetData(DeathrunConstants.CrossModMutexKey);
                string owner = raw as string;
                return string.IsNullOrWhiteSpace(owner) ? string.Empty : owner.Trim();
            }
        }

        public static bool TryAcquire(out string blockingMod)
        {
            lock (SyncLock)
            {
                string current = GetCurrentOwner();
                if (string.IsNullOrEmpty(current) ||
                    string.Equals(current, DeathrunConstants.CrossModMutexToken, StringComparison.OrdinalIgnoreCase))
                {
                    AppDomain.CurrentDomain.SetData(
                        DeathrunConstants.CrossModMutexKey,
                        DeathrunConstants.CrossModMutexToken);
                    blockingMod = string.Empty;
                    return true;
                }

                blockingMod = current;
                return false;
            }
        }

        public static void ReleaseIfOwned()
        {
            lock (SyncLock)
            {
                string current = GetCurrentOwner();
                if (string.Equals(current, DeathrunConstants.CrossModMutexToken, StringComparison.OrdinalIgnoreCase))
                {
                    AppDomain.CurrentDomain.SetData(DeathrunConstants.CrossModMutexKey, null);
                }
            }
        }

        public static bool IsOwnedByDeathrun()
        {
            return string.Equals(
                GetCurrentOwner(),
                DeathrunConstants.CrossModMutexToken,
                StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsOtherModActive(out string otherMod)
        {
            string current = GetCurrentOwner();
            if (!string.IsNullOrEmpty(current) &&
                !string.Equals(current, DeathrunConstants.CrossModMutexToken, StringComparison.OrdinalIgnoreCase))
            {
                otherMod = current;
                return true;
            }

            otherMod = string.Empty;
            return false;
        }
    }

    /// <summary>
    /// Normalizes Valheim 1.0 PlatformUserID strings (e.g., "Steam_76561198000000000")
    /// into canonical peer keys while preserving synthetic bot IDs.
    /// </summary>
    public static class DeathrunPeerIdHelper
    {
        private const string SteamPrefix = "Steam_";
        private const string PlayFabPrefix = "PlayFab_";

        public static string NormalizePeerId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            string trimmed = raw.Trim();
            if (trimmed.StartsWith(SteamPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return trimmed.Substring(SteamPrefix.Length).Trim();
            }

            if (trimmed.StartsWith(PlayFabPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return trimmed.Substring(PlayFabPrefix.Length).Trim();
            }

            return trimmed;
        }

        public static bool AreSamePeer(string a, string b)
        {
            string normA = NormalizePeerId(a);
            string normB = NormalizePeerId(b);
            if (string.IsNullOrEmpty(normA) || string.IsNullOrEmpty(normB))
            {
                return false;
            }

            return string.Equals(normA, normB, StringComparison.OrdinalIgnoreCase);
        }
    }
}
