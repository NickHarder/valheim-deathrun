using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimDeathrun.Arena;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Match
{
    /// <summary>
    /// Centralized ZRoutedRpc bus for all 21 DR_* ValheimDeathrun v1.1.0 network channels.
    /// Uses ZRoutedRpc.Everybody (0L) for broadcasts, enforces IsFromAuthoritativeServer(sender)
    /// at the entry of every client-facing RPC handler, clamps decoded array/list counts against
    /// malformed-packet OOM, and normalizes Valheim 1.0 PlatformUserID strings ("Steam_&lt;id64&gt;")
    /// via DeathrunPeerIdHelper. Never uses Queue&lt;T&gt; or ZNet.IsDedicated().
    /// </summary>
    public static class DeathrunRpcBus
    {
        public const int MaxDerbyBombBoomCells = 128;
        public const int MaxScoreboardRows = 64;
        public const int MaxPersonalBestEntries = 64;
        public const int MaxBotSyncCount = 32;
        public const int MaxDemisterLeaderCount = 16;
        public const int MaxMatchAwardEntries = 16;
        public const int MaxCustomCoursePayloadBytes = 262144;
        public const int MaxSpleefTileWarnBatch = 64;
        public const int MaxHotPotatoHolders = 4;
        public const int MaxHotPotatoUsedJukes = 32;

        // DR_BarricadeActionReq opCodes (backward-compatible with v1.0.0: 0=Place, 1=Repair)
        public const int BarricadeOpPlace = 0;
        public const int BarricadeOpRepair = 1;
        public const int BarricadeOpRefund = 2;
        public const int BarricadeOpShieldRefuel = 3;
        public const int BarricadeOpShieldOvercharge = 4;
        public const int BarricadeOpStokeAegisPyre = 5;

        // DR_ObjectiveReq opCodes (v1.1.2 remote objectives + v1.2.0 Spleef/HotPotato actions)
        public const byte ObjectiveOpValhallaPortalReached = 0;
        public const byte ObjectiveOpExtractionPortalReached = 1;
        public const byte ObjectiveOpCheckpointReached = 2;
        public const byte ObjectiveOpDerbyPowerupClaim = 3;
        public const byte ObjectiveOpSpleefChisel = 4;
        public const byte ObjectiveOpHotPotatoPass = 5;
        public const byte ObjectiveOpHotPotatoJuke = 6;

        private static bool _registered;

        public static bool IsRegistered => _registered;

        // --------------------------------------------------------------------
        // Typed Client Inbound Events (v1.1.0)
        // --------------------------------------------------------------------

        public static event Action<ZPackage> OnMatchStateReceived;
        public static event Action<byte[]> OnDerbyBitmaskSyncClient;
        public static event Action<string[]> OnDemisterLeadersSyncClient;
        public static event Action<Vector3> OnCourseOriginSyncClient;
        public static event Action<Vector3, Quaternion, byte> OnTeleportPeerClient;
        public static event Action<Vector3, float> OnTrapImpulseClient;
        public static event Action<List<DeathrunBotSyncEntry>> OnBotSyncClient;
        public static event Action<string, byte[], byte[]> OnCustomCourseClient;
        public static event Action<DeathrunKillcamData> OnKillcamEventClient;
        public static event Action OnForceDismountClient;
        public static event Action<DeathrunMatchAwardsData> OnMatchAwardsClient;
        public static event Action<int, float> OnSpleefTileWarnClient;

        // Optional Server Inbound Event for DR-2 / Siege ShieldGenerator opCodes
        public static event Action<long, int, string, Vector3, Quaternion, ZDOID> OnBarricadeActionReqServer;

        // Server Inbound Event for v1.1.2 remote client objectives (DR_ObjectiveReq)
        public static event Action<long, byte, int, Vector3> OnObjectiveReqServer;

        public static void RegisterRpcs()
        {
            if (_registered || ZRoutedRpc.instance == null)
            {
                return;
            }

            ZRoutedRpc rpc = ZRoutedRpc.instance;

            rpc.Register<ZPackage>(DeathrunRpcNames.MatchState, HandleMatchState);
            rpc.Register<string>(DeathrunRpcNames.TrapTriggerReq, HandleTrapTriggerReq);
            rpc.Register<string, int, float>(DeathrunRpcNames.TrapStateSync, HandleTrapStateSync);
            rpc.Register<int>(DeathrunRpcNames.FinaleSelectReq, HandleFinaleSelectReq);
            rpc.Register<ZPackage>(DeathrunRpcNames.BarricadeActionReq, HandleBarricadeActionReq);
            rpc.Register<ZPackage>(DeathrunRpcNames.DerbyBombDropReq, HandleDerbyBombDropReq);
            rpc.Register<ZPackage>(DeathrunRpcNames.DerbyBombBoom, HandleDerbyBombBoom);
            rpc.Register<ZPackage>(DeathrunRpcNames.DerbyPowerupPickup, HandleDerbyPowerupPickup);
            rpc.Register<ZPackage>(DeathrunRpcNames.BasaltPadReq, HandleBasaltPadReq);
            rpc.Register<int>(DeathrunRpcNames.UndeadClassReq, HandleUndeadClassReq);
            rpc.Register<string>(DeathrunRpcNames.HostCommandReq, HandleHostCommandReq);
            rpc.Register<ZPackage>(DeathrunRpcNames.ScoreboardSync, HandleScoreboardSync);
            rpc.Register<string>(DeathrunRpcNames.BalanceSync, HandleBalanceSync);
            rpc.Register<ZPackage>(DeathrunRpcNames.PersonalBestSync, HandlePersonalBestSync);

            // v1.1.0 channels
            rpc.Register<ZPackage>(DeathrunRpcNames.TeleportPeer, HandleTeleportPeer);
            rpc.Register<ZPackage>(DeathrunRpcNames.TrapImpulse, HandleTrapImpulse);
            rpc.Register<ZPackage>(DeathrunRpcNames.BotSync, HandleBotSync);
            rpc.Register<ZPackage>(DeathrunRpcNames.CustomCourseSync, HandleCustomCourseSync);
            rpc.Register<ZPackage>(DeathrunRpcNames.KillcamEvent, HandleKillcamEvent);
            rpc.Register<ZPackage>(DeathrunRpcNames.ForceDismount, HandleForceDismount);
            rpc.Register<ZPackage>(DeathrunRpcNames.MatchAwardsSync, HandleMatchAwardsSync);

            // v1.1.2 channels
            rpc.Register<ZPackage>(DeathrunRpcNames.ObjectiveReq, HandleObjectiveReq);

            // v1.2.0 channels (RunicSpleef & HotPotato)
            rpc.Register<ZPackage>(DeathrunRpcNames.SpleefTileWarn, HandleSpleefTileWarn);
            rpc.Register<ZPackage>(DeathrunRpcNames.HotPotatoSync, HandleHotPotatoSync);

            _registered = true;
            Jotunn.Logger.LogInfo("[ValheimDeathrun.RpcBus] Registered all 24 DR_* ZRoutedRpc channels.");
        }

        public static void ResetRegistration()
        {
            _registered = false;
        }

        public static bool IsServerAuthority()
        {
            return ZNet.instance != null && ZNet.instance.IsServer();
        }

        /// <summary>
        /// Anti-spoofing guard for all client-facing RPC handlers.
        /// Accepts only messages originating from the authoritative server peer.
        /// </summary>
        public static bool IsFromAuthoritativeServer(long senderPeerId)
        {
            ZNet znet = ZNet.instance;
            if (znet == null)
            {
                return senderPeerId == 0L;
            }

            if (znet.IsServer())
            {
                return senderPeerId == 0L ||
                       senderPeerId == ZNet.GetUID() ||
                       (ZDOMan.instance != null && senderPeerId == ZDOMan.GetSessionID()) ||
                       (ZRoutedRpc.instance != null && senderPeerId == ZRoutedRpc.instance.GetServerPeerID());
            }

            return ZRoutedRpc.instance != null && senderPeerId == ZRoutedRpc.instance.GetServerPeerID();
        }

        public static bool IsLocalSender(long senderPeerId)
        {
            if (senderPeerId == 0L)
            {
                return true;
            }

            if (ZRoutedRpc.instance != null && senderPeerId == ZRoutedRpc.instance.GetServerPeerID())
            {
                return IsServerAuthority();
            }

            return ZDOMan.instance != null && senderPeerId == ZDOMan.GetSessionID();
        }

        public static string ResolvePeerId(long senderPeerId)
        {
            if (ZNet.instance == null)
            {
                return "local_host";
            }

            ZNetPeer peer = ZNet.instance.GetPeer(senderPeerId);
            if (peer != null && peer.m_socket != null)
            {
                string normalized = DeathrunPeerIdHelper.NormalizePeerId(peer.m_socket.GetHostName());
                if (!string.IsNullOrEmpty(normalized))
                {
                    return normalized;
                }
            }

            if (IsLocalSender(senderPeerId))
            {
                return GetLocalHostPeerId();
            }

            return senderPeerId.ToString();
        }

        public static string GetLocalHostPeerId()
        {
            try
            {
                Splatform.IDistributionPlatform platform = Splatform.PlatformManager.DistributionPlatform;
                if (platform != null && platform.LocalUser != null && platform.LocalUser.PlatformUserID.IsValid)
                {
                    string raw = platform.LocalUser.PlatformUserID.ToString();
                    string norm = DeathrunPeerIdHelper.NormalizePeerId(raw);
                    if (!string.IsNullOrEmpty(norm))
                    {
                        return norm;
                    }
                }
            }
            catch (Exception)
            {
                // Fallback below when platform manager is unavailable.
            }

            Player localPlayer = Player.m_localPlayer;
            if (localPlayer != null && ZNet.instance != null && ZNet.instance.m_players != null)
            {
                ZDOID charId = localPlayer.GetZDOID();
                string playerName = localPlayer.GetPlayerName() ?? string.Empty;
                List<ZNet.PlayerInfo> players = ZNet.instance.m_players;
                for (int i = 0; i < players.Count; i++)
                {
                    ZNet.PlayerInfo info = players[i];
                    bool idMatch = !charId.IsNone() && info.m_characterID == charId;
                    bool nameMatch = !string.IsNullOrEmpty(playerName) &&
                                     string.Equals(info.m_name, playerName, StringComparison.OrdinalIgnoreCase);
                    if ((idMatch || nameMatch) && info.m_userInfo.m_id.IsValid)
                    {
                        string norm = DeathrunPeerIdHelper.NormalizePeerId(info.m_userInfo.m_id.ToString());
                        if (!string.IsNullOrEmpty(norm))
                        {
                            return norm;
                        }
                    }
                }
            }

            if (localPlayer != null)
            {
                long playerId = localPlayer.GetPlayerID();
                if (playerId != 0L)
                {
                    return playerId.ToString();
                }
            }

            if (ZDOMan.instance != null)
            {
                return "peer_" + ZDOMan.GetSessionID();
            }

            return "local_host";
        }

        public static bool IsPeerHostOrAdmin(long senderPeerId)
        {
            if (ZNet.instance == null)
            {
                return true;
            }

            if (!ZNet.instance.IsServer())
            {
                return false;
            }

            if (senderPeerId == 0L ||
                senderPeerId == ZNet.GetUID() ||
                (ZRoutedRpc.instance != null && senderPeerId == ZRoutedRpc.instance.GetServerPeerID()) ||
                (ZDOMan.instance != null && senderPeerId == ZDOMan.GetSessionID()))
            {
                return true;
            }

            ZNetPeer peer = ZNet.instance.GetPeer(senderPeerId);
            if (peer == null || peer.m_socket == null)
            {
                return false;
            }

            string rawHostName = peer.m_socket.GetHostName() ?? string.Empty;
            if (string.IsNullOrEmpty(rawHostName))
            {
                return false;
            }

            if (CheckAdminId(rawHostName))
            {
                return true;
            }

            string normalized = DeathrunPeerIdHelper.NormalizePeerId(rawHostName);
            if (CheckAdminId(normalized))
            {
                return true;
            }

            return CheckAdminId("Steam_" + normalized) || CheckAdminId("PlayFab_" + normalized);
        }

        private static bool CheckAdminId(string id)
        {
            return !string.IsNullOrEmpty(id) &&
                   ZNet.instance != null &&
                   (ZNet.instance.IsAdmin(id) || ZNet.instance.ListContainsId(ZNet.instance.m_adminList, id));
        }

        // --------------------------------------------------------------------
        // Server -> Everybody / Unicast Helpers
        // --------------------------------------------------------------------

        public static void BroadcastMatchState(ZPackage pkg)
        {
            if (pkg == null)
            {
                return;
            }

            if (ZRoutedRpc.instance == null)
            {
                HandleMatchState(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.MatchState, pkg);
        }

        /// <summary>
        /// Appends the backward-compatible v1.1.0 DR_MatchState extension tail
        /// (46-byte Derby intact tile bitmask when in KnockbackDerby + Mistlands Demister leader peer IDs)
        /// and broadcasts to ZRoutedRpc.Everybody.
        /// </summary>
        public static void BroadcastMatchState(
            ZPackage pkg,
            byte[] derbyIntactBitmask,
            IReadOnlyList<string> demisterLeaderPeerIds)
        {
            if (pkg == null)
            {
                return;
            }

            byte[] maskBytes = (derbyIntactBitmask != null &&
                                derbyIntactBitmask.Length == DerbyGridSimulation.BitmaskByteLength)
                ? derbyIntactBitmask
                : Array.Empty<byte>();
            pkg.Write(maskBytes);

            int leaderCount = demisterLeaderPeerIds != null
                ? Math.Min(demisterLeaderPeerIds.Count, MaxDemisterLeaderCount)
                : 0;
            pkg.Write(leaderCount);
            for (int i = 0; i < leaderCount; i++)
            {
                pkg.Write(demisterLeaderPeerIds[i] ?? string.Empty);
            }

            // Backward-compatible trailing ActiveCourseOrigin (originX, originY, originZ) = 12 bytes
            Vector3 origin = DeathrunCourseManager.CourseOrigin;
            pkg.Write(origin.x);
            pkg.Write(origin.y);
            pkg.Write(origin.z);

            // Backward-compatible trailing Siege Aegis Pyre integrity percent (4 bytes)
            pkg.Write(DeathrunStateMachine.SiegeAegisPyreIntegrityPct);

            BroadcastMatchState(pkg);
        }

        public static void BroadcastTrapState(string trapId, int stateCode, float remainingSec)
        {
            if (string.IsNullOrEmpty(trapId))
            {
                return;
            }

            if (ZRoutedRpc.instance == null)
            {
                HandleTrapStateSync(0L, trapId, stateCode, remainingSec);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(
                ZRoutedRpc.Everybody,
                DeathrunRpcNames.TrapStateSync,
                trapId,
                stateCode,
                remainingSec);
        }

        public static void BroadcastDerbyBombBoom(ZPackage pkg)
        {
            if (pkg == null)
            {
                return;
            }

            if (ZRoutedRpc.instance == null)
            {
                HandleDerbyBombBoom(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.DerbyBombBoom, pkg);
        }

        public static void BroadcastDerbyPowerupPickup(ZPackage pkg)
        {
            if (pkg == null)
            {
                return;
            }

            if (ZRoutedRpc.instance == null)
            {
                HandleDerbyPowerupPickup(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.DerbyPowerupPickup, pkg);
        }

        public static void BroadcastScoreboard(List<PlayerRecord> records)
        {
            var pkg = new ZPackage();
            int count = records != null ? Math.Min(records.Count, MaxScoreboardRows) : 0;
            pkg.Write(count);
            for (int i = 0; i < count; i++)
            {
                PlayerRecord r = records[i];
                pkg.Write(r.PeerId ?? string.Empty);
                pkg.Write(r.DisplayName ?? string.Empty);
                pkg.Write((int)r.Role);
                pkg.Write(r.IsAlive);
                pkg.Write(r.IsBot);
                pkg.Write(r.CheckpointIndex);
                pkg.Write(r.LivesRemaining);
                pkg.Write(r.NailsRemaining);
                pkg.Write((int)r.SelectedUndeadClass);
                pkg.Write(r.MaxBombs);
                pkg.Write(r.ActiveBombs);
                pkg.Write(r.BlastRange);
                pkg.Write(r.SkateSpeedStacks);
                pkg.Write(r.BasaltCharges);
                pkg.Write(r.RoundsWon);
                pkg.Write(r.BestRunTimeSec);
                pkg.Write(r.Extracted);
            }

            if (ZRoutedRpc.instance == null)
            {
                HandleScoreboardSync(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.ScoreboardSync, pkg);
        }

        public static void BroadcastBalanceJson(string balanceJson)
        {
            if (string.IsNullOrWhiteSpace(balanceJson))
            {
                return;
            }

            if (ZRoutedRpc.instance == null)
            {
                HandleBalanceSync(0L, balanceJson);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.BalanceSync, balanceJson);
        }

        public static void BroadcastPersonalBest(
            string courseName,
            string peerId,
            string displayName,
            float bestTimeSec,
            float previousBestSec,
            bool isNewBest)
        {
            var pkg = new ZPackage();
            pkg.Write(courseName ?? string.Empty);
            pkg.Write(peerId ?? string.Empty);
            pkg.Write(displayName ?? string.Empty);
            pkg.Write(bestTimeSec);
            pkg.Write(previousBestSec);
            pkg.Write(isNewBest);

            if (ZRoutedRpc.instance == null)
            {
                HandlePersonalBestSync(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.PersonalBestSync, pkg);
        }

        public static void SendTeleportPeer(long peerUid, Vector3 pos, Quaternion rot, byte reasonCode)
        {
            Quaternion safeRot = (rot.x == 0f && rot.y == 0f && rot.z == 0f && rot.w == 0f)
                ? Quaternion.identity
                : rot;

            var pkg = new ZPackage();
            pkg.Write(pos);
            pkg.Write(safeRot);
            pkg.Write(reasonCode);

            if (ZRoutedRpc.instance == null || peerUid == 0L ||
                (IsServerAuthority() && (peerUid == ZNet.GetUID() || peerUid == ZRoutedRpc.instance.GetServerPeerID())))
            {
                HandleTeleportPeer(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(peerUid, DeathrunRpcNames.TeleportPeer, pkg);
        }

        public static void SendTrapImpulse(long peerUid, Vector3 impulse, float stunSec)
        {
            var pkg = new ZPackage();
            pkg.Write(impulse);
            pkg.Write(Mathf.Max(0f, stunSec));

            if (ZRoutedRpc.instance == null || peerUid == 0L ||
                (IsServerAuthority() && (peerUid == ZNet.GetUID() || peerUid == ZRoutedRpc.instance.GetServerPeerID())))
            {
                HandleTrapImpulse(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(peerUid, DeathrunRpcNames.TrapImpulse, pkg);
        }

        public static void BroadcastBotSync(IReadOnlyList<DeathrunBotSyncEntry> bots)
        {
            var pkg = new ZPackage();
            int count = bots != null ? Math.Min(bots.Count, MaxBotSyncCount) : 0;
            pkg.Write(count);

            for (int i = 0; i < count; i++)
            {
                DeathrunBotSyncEntry b = bots[i];
                pkg.Write(b != null ? b.BotId : 0);
                pkg.Write(b != null ? b.Role : (byte)0);
                pkg.Write(b != null ? (b.DisplayName ?? string.Empty) : string.Empty);
                pkg.Write(b != null ? b.PosX : 0f);
                pkg.Write(b != null ? b.PosY : 0f);
                pkg.Write(b != null ? b.PosZ : 0f);
                pkg.Write(b != null ? b.YawDeg : 0f);
                pkg.Write(b != null ? b.Speed : 0f);
                pkg.Write(b != null ? b.ActionFlags : (byte)0);
                pkg.Write(b != null ? b.WeaponHash : 0);
                pkg.Write(b != null ? b.ChestHash : 0);
                pkg.Write(b != null ? b.LegHash : 0);
                pkg.Write(b != null ? b.HelmetHash : 0);
                pkg.Write(b != null ? b.CapeHash : 0);
                pkg.Write(b != null ? b.ShieldHash : 0);
                pkg.Write(b != null ? b.HairHash : 0);
                pkg.Write(b != null ? b.BeardHash : 0);
                pkg.Write(b != null ? b.Hp : 0f);
                pkg.Write(b != null ? b.MaxHp : 0f);
                pkg.Write(b != null && b.IsAlive);
            }

            if (ZRoutedRpc.instance == null)
            {
                HandleBotSync(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.BotSync, pkg);
        }

        public static void BroadcastCustomCourse(string courseName, byte[] blueprintGzip, byte[] sidecarGzip)
        {
            if (string.IsNullOrWhiteSpace(courseName) || blueprintGzip == null || sidecarGzip == null)
            {
                return;
            }

            if (blueprintGzip.Length > MaxCustomCoursePayloadBytes || sidecarGzip.Length > MaxCustomCoursePayloadBytes)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.RpcBus] Refusing to broadcast custom course '{courseName}' exceeding {MaxCustomCoursePayloadBytes} bytes.");
                return;
            }

            var pkg = new ZPackage();
            pkg.Write(courseName.Trim());
            pkg.Write(blueprintGzip);
            pkg.Write(sidecarGzip);

            if (ZRoutedRpc.instance == null)
            {
                HandleCustomCourseSync(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.CustomCourseSync, pkg);
        }

        public static void SendKillcamEvent(long peerUid, DeathrunKillcamData data)
        {
            if (data == null)
            {
                return;
            }

            var pkg = new ZPackage();
            pkg.Write(data.FocusX);
            pkg.Write(data.FocusY);
            pkg.Write(data.FocusZ);
            pkg.Write(data.KillerLabel ?? string.Empty);
            pkg.Write(data.CauseLabel ?? string.Empty);
            pkg.Write(data.IsTrap);
            pkg.Write(Mathf.Clamp(data.DurationSec, 0.5f, 10.0f));

            if (ZRoutedRpc.instance == null || peerUid == 0L ||
                (IsServerAuthority() && (peerUid == ZNet.GetUID() || peerUid == ZRoutedRpc.instance.GetServerPeerID())))
            {
                HandleKillcamEvent(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(peerUid, DeathrunRpcNames.KillcamEvent, pkg);
        }

        public static void BroadcastForceDismount()
        {
            var pkg = new ZPackage();
            pkg.Write((byte)1);

            if (ZRoutedRpc.instance == null)
            {
                HandleForceDismount(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.ForceDismount, pkg);
        }

        public static void SendForceDismount(long peerUid)
        {
            var pkg = new ZPackage();
            pkg.Write((byte)1);

            if (ZRoutedRpc.instance == null || peerUid == 0L ||
                (IsServerAuthority() && (peerUid == ZNet.GetUID() || peerUid == ZRoutedRpc.instance.GetServerPeerID())))
            {
                HandleForceDismount(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(peerUid, DeathrunRpcNames.ForceDismount, pkg);
        }

        public static void BroadcastMatchAwards(DeathrunMatchAwardsData awards)
        {
            if (awards == null)
            {
                return;
            }

            var pkg = new ZPackage();
            pkg.Write(awards.WinnerSummary ?? string.Empty);

            int count = awards.Awards != null ? Math.Min(awards.Awards.Count, MaxMatchAwardEntries) : 0;
            pkg.Write(count);
            for (int i = 0; i < count; i++)
            {
                DeathrunMatchAwardEntry e = awards.Awards[i];
                pkg.Write(e != null ? (e.AwardTitle ?? string.Empty) : string.Empty);
                pkg.Write(e != null ? (e.WinnerName ?? string.Empty) : string.Empty);
                pkg.Write(e != null ? (e.MetricText ?? string.Empty) : string.Empty);
            }

            if (ZRoutedRpc.instance == null)
            {
                HandleMatchAwardsSync(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.MatchAwardsSync, pkg);
        }

        public static void BroadcastSpleefTileWarn(int cellIndex, float warnDurationSec)
        {
            var pkg = new ZPackage();
            pkg.Write(1);
            pkg.Write(Mathf.Clamp(warnDurationSec, 0f, 5.0f));
            pkg.Write(cellIndex);

            if (ZRoutedRpc.instance == null)
            {
                HandleSpleefTileWarn(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.SpleefTileWarn, pkg);
        }

        public static void BroadcastSpleefTileWarn(IReadOnlyList<int> cellIndices, float warnDurationSec)
        {
            if (cellIndices == null || cellIndices.Count == 0)
            {
                return;
            }

            int count = Math.Min(cellIndices.Count, MaxSpleefTileWarnBatch);
            var pkg = new ZPackage();
            pkg.Write(count);
            pkg.Write(Mathf.Clamp(warnDurationSec, 0f, 5.0f));
            for (int i = 0; i < count; i++)
            {
                pkg.Write(cellIndices[i]);
            }

            if (ZRoutedRpc.instance == null)
            {
                HandleSpleefTileWarn(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.SpleefTileWarn, pkg);
        }

        public static void BroadcastHotPotatoSync(
            int cycleIndex,
            IReadOnlyList<HotPotatoHolderState> holders,
            bool hasPass,
            int passArcId,
            string passFromPeerId,
            string passToPeerId,
            Vector3 passFromPos,
            Vector3 passToPos,
            bool hasExplosion,
            string victimPeerId,
            string victimName,
            Vector3 boomPos,
            IReadOnlyList<string> usedJukePeerIds)
        {
            var pkg = new ZPackage();
            pkg.Write(Math.Max(0, cycleIndex));

            int holderCount = holders != null ? Math.Min(holders.Count, MaxHotPotatoHolders) : 0;
            pkg.Write(holderCount);
            for (int i = 0; i < holderCount; i++)
            {
                HotPotatoHolderState h = holders[i];
                pkg.Write(h != null ? (h.PeerId ?? string.Empty) : string.Empty);
                pkg.Write(h != null ? Mathf.Max(0f, h.FuseRemainingSec) : 0f);
                pkg.Write(h != null ? Mathf.Max(1f, h.FuseMaxSec) : HotPotatoSimulation.DefaultInitialFuseSec);
                pkg.Write(h != null ? Mathf.Max(0f, h.PassBackImmunitySec) : 0f);
            }

            pkg.Write(hasPass);
            if (hasPass)
            {
                pkg.Write(passArcId);
                pkg.Write(passFromPeerId ?? string.Empty);
                pkg.Write(passToPeerId ?? string.Empty);
                pkg.Write(passFromPos);
                pkg.Write(passToPos);
            }

            pkg.Write(hasExplosion);
            if (hasExplosion)
            {
                pkg.Write(victimPeerId ?? string.Empty);
                pkg.Write(victimName ?? string.Empty);
                pkg.Write(boomPos);
            }

            int usedCount = usedJukePeerIds != null ? Math.Min(usedJukePeerIds.Count, MaxHotPotatoUsedJukes) : 0;
            pkg.Write(usedCount);
            for (int i = 0; i < usedCount; i++)
            {
                pkg.Write(usedJukePeerIds[i] ?? string.Empty);
            }

            if (ZRoutedRpc.instance == null)
            {
                HandleHotPotatoSync(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.HotPotatoSync, pkg);
        }

        // --------------------------------------------------------------------
        // Client -> Server Request Helpers
        // --------------------------------------------------------------------

        public static void SendTrapTriggerRequest(string trapId)
        {
            if (string.IsNullOrEmpty(trapId))
            {
                return;
            }

            if (IsServerAuthority() || ZRoutedRpc.instance == null)
            {
                DeathrunStateMachine.OnRpcTrapTriggerReq(GetLocalSenderId(), trapId);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(
                ZRoutedRpc.instance.GetServerPeerID(),
                DeathrunRpcNames.TrapTriggerReq,
                trapId);
        }

        public static void SendFinaleSelectRequest(DeathrunFinaleMode mode)
        {
            if (IsServerAuthority() || ZRoutedRpc.instance == null)
            {
                DeathrunStateMachine.OnRpcFinaleSelectReq(GetLocalSenderId(), (int)mode);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(
                ZRoutedRpc.instance.GetServerPeerID(),
                DeathrunRpcNames.FinaleSelectReq,
                (int)mode);
        }

        public static void SendBarricadeActionRequest(
            int actionType,
            string prefabName,
            Vector3 worldPos,
            Quaternion rotation,
            ZDOID targetZdoId)
        {
            var pkg = new ZPackage();
            pkg.Write(actionType);
            pkg.Write(prefabName ?? string.Empty);
            pkg.Write(worldPos);
            pkg.Write(rotation);
            pkg.Write(targetZdoId);

            if (IsServerAuthority() || ZRoutedRpc.instance == null)
            {
                HandleBarricadeActionReq(GetLocalSenderId(), pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(
                ZRoutedRpc.instance.GetServerPeerID(),
                DeathrunRpcNames.BarricadeActionReq,
                pkg);
        }

        /// <summary>
        /// Convenience overload for DR-2 remote barricade placement/refund and Siege ShieldGenerator refuel/overcharge.
        /// </summary>
        public static void SendBarricadeActionReq(
            int opCode,
            string prefabName,
            ZDOID zdoId,
            Vector3 worldPos)
        {
            SendBarricadeActionRequest(opCode, prefabName, worldPos, Quaternion.identity, zdoId);
        }

        public static void SendDerbyBombDropRequest(int tier, int row, int col, Vector3 worldPos)
        {
            var pkg = new ZPackage();
            pkg.Write(tier);
            pkg.Write(row);
            pkg.Write(col);
            pkg.Write(worldPos);

            if (IsServerAuthority() || ZRoutedRpc.instance == null)
            {
                DeathrunStateMachine.OnRpcDerbyBombDropReq(GetLocalSenderId(), pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(
                ZRoutedRpc.instance.GetServerPeerID(),
                DeathrunRpcNames.DerbyBombDropReq,
                pkg);
        }

        public static void SendBasaltPadRequest(Vector3 worldPos, bool isDerbyClutch)
        {
            var pkg = new ZPackage();
            pkg.Write(worldPos);
            pkg.Write(isDerbyClutch);

            if (IsServerAuthority() || ZRoutedRpc.instance == null)
            {
                DeathrunStateMachine.OnRpcBasaltPadReq(GetLocalSenderId(), pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(
                ZRoutedRpc.instance.GetServerPeerID(),
                DeathrunRpcNames.BasaltPadReq,
                pkg);
        }

        public static void SendUndeadClassRequest(UndeadClass undeadClass)
        {
            if (IsServerAuthority() || ZRoutedRpc.instance == null)
            {
                DeathrunStateMachine.OnRpcUndeadClassReq(GetLocalSenderId(), (int)undeadClass);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(
                ZRoutedRpc.instance.GetServerPeerID(),
                DeathrunRpcNames.UndeadClassReq,
                (int)undeadClass);
        }

        public static void SendHostCommandRequest(string commandLine)
        {
            if (string.IsNullOrWhiteSpace(commandLine))
            {
                return;
            }

            if (IsServerAuthority() || ZRoutedRpc.instance == null)
            {
                DeathrunStateMachine.OnRpcHostCommandReq(GetLocalSenderId(), commandLine);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(
                ZRoutedRpc.instance.GetServerPeerID(),
                DeathrunRpcNames.HostCommandReq,
                commandLine);
        }

        public static void SendObjectiveReq(byte opCode, int intArg, Vector3 clientPos)
        {
            var pkg = new ZPackage();
            pkg.Write(opCode);
            pkg.Write(intArg);
            pkg.Write(clientPos);

            if (IsServerAuthority() || ZRoutedRpc.instance == null)
            {
                HandleObjectiveReq(GetLocalSenderId(), pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(
                ZRoutedRpc.instance.GetServerPeerID(),
                DeathrunRpcNames.ObjectiveReq,
                pkg);
        }

        private static long GetLocalSenderId()
        {
            if (ZRoutedRpc.instance != null && IsServerAuthority())
            {
                return ZRoutedRpc.instance.GetServerPeerID();
            }

            return ZDOMan.instance != null ? ZDOMan.GetSessionID() : 0L;
        }

        // --------------------------------------------------------------------
        // ZRoutedRpc Dispatch Callbacks
        // --------------------------------------------------------------------

        private static void HandleMatchState(long sender, ZPackage pkg)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            if (pkg == null)
            {
                return;
            }

            try
            {
                DeathrunStateMachine.OnRpcMatchState(sender, pkg);

                // Backward-safe v1.1.0 extension tail: 46-byte Derby intact bitmask + Mistlands Demister leaders
                if (pkg.GetPos() < pkg.Size())
                {
                    byte[] derbyBitmask = pkg.ReadByteArray();
                    if (derbyBitmask != null && derbyBitmask.Length == DerbyGridSimulation.BitmaskByteLength)
                    {
                        OnDerbyBitmaskSyncClient?.Invoke(derbyBitmask);
                    }
                }

                if (pkg.GetPos() < pkg.Size())
                {
                    int rawLeaderCount = pkg.ReadInt();
                    int leaderCount = Mathf.Clamp(rawLeaderCount, 0, MaxDemisterLeaderCount);
                    var leaders = new string[leaderCount];
                    for (int i = 0; i < leaderCount && pkg.GetPos() < pkg.Size(); i++)
                    {
                        leaders[i] = pkg.ReadString() ?? string.Empty;
                    }

                    OnDemisterLeadersSyncClient?.Invoke(leaders);
                }

                // Backward-compatible trailing ActiveCourseOrigin (3 floats = 12 bytes)
                if (pkg.GetPos() + 12 <= pkg.Size())
                {
                    float originX = pkg.ReadSingle();
                    float originY = pkg.ReadSingle();
                    float originZ = pkg.ReadSingle();
                    var syncedOrigin = new Vector3(originX, originY, originZ);
                    if (ZNet.instance == null || !ZNet.instance.IsServer())
                    {
                        DeathrunCourseManager.ApplySyncedCourseOriginClient(
                            syncedOrigin,
                            DeathrunStateMachine.CurrentMode,
                            DeathrunStateMachine.ActiveCourseName);
                    }

                    OnCourseOriginSyncClient?.Invoke(syncedOrigin);
                }

                // Backward-compatible trailing Siege Aegis Pyre integrity percent (4 bytes)
                if (pkg.GetPos() + 4 <= pkg.Size())
                {
                    int pyrePct = Mathf.Clamp(pkg.ReadInt(), 0, 100);
                    DeathrunStateMachine.ApplySyncedSiegeAegisPyreIntegrityClient(pyrePct);
                }

                if (OnMatchStateReceived != null)
                {
                    pkg.SetPos(0);
                    OnMatchStateReceived.Invoke(pkg);
                }
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.RpcBus] Failed to read DR_MatchState: {ex.Message}");
            }
        }

        private static void HandleTrapTriggerReq(long sender, string trapId)
        {
            DeathrunStateMachine.OnRpcTrapTriggerReq(sender, trapId);
        }

        private static void HandleTrapStateSync(long sender, string trapId, int stateCode, float remainingSec)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            DeathrunStateMachine.OnRpcTrapStateSync(sender, trapId, stateCode, remainingSec);
        }

        private static void HandleFinaleSelectReq(long sender, int finaleMode)
        {
            DeathrunStateMachine.OnRpcFinaleSelectReq(sender, finaleMode);
        }

        private static void HandleBarricadeActionReq(long sender, ZPackage pkg)
        {
            if (pkg == null)
            {
                return;
            }

            if (OnBarricadeActionReqServer != null && IsServerAuthority())
            {
                try
                {
                    pkg.SetPos(0);
                    int opCode = pkg.ReadInt();
                    string prefabName = pkg.ReadString();
                    Vector3 worldPos = pkg.ReadVector3();
                    Quaternion rot = pkg.ReadQuaternion();
                    ZDOID targetZdoId = pkg.ReadZDOID();
                    OnBarricadeActionReqServer.Invoke(sender, opCode, prefabName, worldPos, rot, targetZdoId);
                }
                catch (Exception ex)
                {
                    Jotunn.Logger.LogWarning($"[ValheimDeathrun.RpcBus] Failed to dispatch OnBarricadeActionReqServer: {ex.Message}");
                }
            }

            pkg.SetPos(0);
            DeathrunStateMachine.OnRpcBarricadeActionReq(sender, pkg);
        }

        private static void HandleDerbyBombDropReq(long sender, ZPackage pkg)
        {
            DeathrunStateMachine.OnRpcDerbyBombDropReq(sender, pkg);
        }

        private static void HandleDerbyBombBoom(long sender, ZPackage pkg)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            if (pkg == null)
            {
                return;
            }

            try
            {
                pkg.SetPos(0);
                int rawCount = pkg.ReadInt();
                int clampedCount = Mathf.Clamp(rawCount, 0, MaxDerbyBombBoomCells);
                if (rawCount != clampedCount)
                {
                    float knockbackForce = pkg.ReadSingle();
                    Vector3 epicentre = pkg.ReadVector3();
                    var safePkg = new ZPackage();
                    safePkg.Write(clampedCount);
                    safePkg.Write(knockbackForce);
                    safePkg.Write(epicentre);
                    for (int i = 0; i < clampedCount && pkg.GetPos() < pkg.Size(); i++)
                    {
                        safePkg.Write(pkg.ReadSingle());
                        safePkg.Write(pkg.ReadSingle());
                        safePkg.Write(pkg.ReadSingle());
                    }

                    safePkg.SetPos(0);
                    DeathrunStateMachine.OnRpcDerbyBombBoom(sender, safePkg);
                    return;
                }

                pkg.SetPos(0);
                DeathrunStateMachine.OnRpcDerbyBombBoom(sender, pkg);
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.RpcBus] Failed to read DR_DerbyBombBoom: {ex.Message}");
            }
        }

        private static void HandleDerbyPowerupPickup(long sender, ZPackage pkg)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            DeathrunStateMachine.OnRpcDerbyPowerupPickup(sender, pkg);
        }

        private static void HandleBasaltPadReq(long sender, ZPackage pkg)
        {
            DeathrunStateMachine.OnRpcBasaltPadReq(sender, pkg);
        }

        private static void HandleUndeadClassReq(long sender, int undeadClass)
        {
            DeathrunStateMachine.OnRpcUndeadClassReq(sender, undeadClass);
        }

        private static void HandleHostCommandReq(long sender, string commandLine)
        {
            DeathrunStateMachine.OnRpcHostCommandReq(sender, commandLine);
        }

        private static void HandleScoreboardSync(long sender, ZPackage pkg)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            if (pkg == null)
            {
                return;
            }

            try
            {
                pkg.SetPos(0);
                int rawCount = pkg.ReadInt();
                int clampedCount = Mathf.Clamp(rawCount, 0, MaxScoreboardRows);
                if (rawCount != clampedCount)
                {
                    var safePkg = new ZPackage();
                    safePkg.Write(clampedCount);
                    for (int i = 0; i < clampedCount && pkg.GetPos() < pkg.Size(); i++)
                    {
                        safePkg.Write(pkg.ReadString());
                        safePkg.Write(pkg.ReadString());
                        safePkg.Write(pkg.ReadInt());
                        safePkg.Write(pkg.ReadBool());
                        safePkg.Write(pkg.ReadBool());
                        safePkg.Write(pkg.ReadInt());
                        safePkg.Write(pkg.ReadInt());
                        safePkg.Write(pkg.ReadInt());
                        safePkg.Write(pkg.ReadInt());
                        safePkg.Write(pkg.ReadInt());
                        safePkg.Write(pkg.ReadInt());
                        safePkg.Write(pkg.ReadInt());
                        safePkg.Write(pkg.ReadInt());
                        safePkg.Write(pkg.ReadInt());
                        safePkg.Write(pkg.ReadInt());
                        safePkg.Write(pkg.ReadSingle());
                        safePkg.Write(pkg.ReadBool());
                    }

                    safePkg.SetPos(0);
                    DeathrunStateMachine.OnRpcScoreboardSync(sender, safePkg);
                    return;
                }

                pkg.SetPos(0);
                DeathrunStateMachine.OnRpcScoreboardSync(sender, pkg);
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.RpcBus] Failed to read DR_ScoreboardSync: {ex.Message}");
            }
        }

        private static void HandleBalanceSync(long sender, string balanceJson)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            DeathrunStateMachine.OnRpcBalanceSync(sender, balanceJson);
        }

        private static void HandlePersonalBestSync(long sender, ZPackage pkg)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            if (pkg == null)
            {
                return;
            }

            try
            {
                // Clamp decoded entry count (<= 64) if optional trailing batch entries are present,
                // while forwarding the standard single-entry PB packet cleanly.
                pkg.SetPos(0);
                string courseName = pkg.ReadString();
                string peerId = pkg.ReadString();
                string displayName = pkg.ReadString();
                float bestTimeSec = pkg.ReadSingle();
                float previousBestSec = pkg.ReadSingle();
                bool isNewBest = pkg.ReadBool();

                var safePkg = new ZPackage();
                safePkg.Write(courseName ?? string.Empty);
                safePkg.Write(peerId ?? string.Empty);
                safePkg.Write(displayName ?? string.Empty);
                safePkg.Write(bestTimeSec);
                safePkg.Write(previousBestSec);
                safePkg.Write(isNewBest);

                if (pkg.GetPos() < pkg.Size())
                {
                    int extraCount = Mathf.Clamp(pkg.ReadInt(), 0, MaxPersonalBestEntries);
                    safePkg.Write(extraCount);
                    for (int i = 0; i < extraCount && pkg.GetPos() < pkg.Size(); i++)
                    {
                        safePkg.Write(pkg.ReadString());
                        safePkg.Write(pkg.ReadString());
                        safePkg.Write(pkg.ReadSingle());
                    }
                }

                safePkg.SetPos(0);
                DeathrunStateMachine.OnRpcPersonalBestSync(sender, safePkg);
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.RpcBus] Failed to read DR_PersonalBestSync: {ex.Message}");
            }
        }

        private static void HandleTeleportPeer(long sender, ZPackage pkg)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            if (pkg == null)
            {
                return;
            }

            try
            {
                pkg.SetPos(0);
                Vector3 pos = pkg.ReadVector3();
                Quaternion rot = pkg.ReadQuaternion();
                byte reasonCode = pkg.ReadByte();
                OnTeleportPeerClient?.Invoke(pos, rot, reasonCode);
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.RpcBus] Failed to read DR_TeleportPeer: {ex.Message}");
            }
        }

        private static void HandleTrapImpulse(long sender, ZPackage pkg)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            if (pkg == null)
            {
                return;
            }

            try
            {
                pkg.SetPos(0);
                Vector3 impulse = pkg.ReadVector3();
                float stunSec = pkg.ReadSingle();
                OnTrapImpulseClient?.Invoke(impulse, Mathf.Max(0f, stunSec));
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.RpcBus] Failed to read DR_TrapImpulse: {ex.Message}");
            }
        }

        private static void HandleBotSync(long sender, ZPackage pkg)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            if (pkg == null)
            {
                return;
            }

            try
            {
                pkg.SetPos(0);
                int count = Mathf.Clamp(pkg.ReadInt(), 0, MaxBotSyncCount);
                var bots = new List<DeathrunBotSyncEntry>(count);

                for (int i = 0; i < count && pkg.GetPos() < pkg.Size(); i++)
                {
                    bots.Add(new DeathrunBotSyncEntry
                    {
                        BotId = pkg.ReadInt(),
                        Role = pkg.ReadByte(),
                        DisplayName = pkg.ReadString(),
                        PosX = pkg.ReadSingle(),
                        PosY = pkg.ReadSingle(),
                        PosZ = pkg.ReadSingle(),
                        YawDeg = pkg.ReadSingle(),
                        Speed = pkg.ReadSingle(),
                        ActionFlags = pkg.ReadByte(),
                        WeaponHash = pkg.ReadInt(),
                        ChestHash = pkg.ReadInt(),
                        LegHash = pkg.ReadInt(),
                        HelmetHash = pkg.ReadInt(),
                        CapeHash = pkg.ReadInt(),
                        ShieldHash = pkg.ReadInt(),
                        HairHash = pkg.ReadInt(),
                        BeardHash = pkg.ReadInt(),
                        Hp = pkg.ReadSingle(),
                        MaxHp = pkg.ReadSingle(),
                        IsAlive = pkg.ReadBool()
                    });
                }

                OnBotSyncClient?.Invoke(bots);
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.RpcBus] Failed to read DR_BotSync: {ex.Message}");
            }
        }

        private static void HandleCustomCourseSync(long sender, ZPackage pkg)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            if (pkg == null)
            {
                return;
            }

            try
            {
                pkg.SetPos(0);
                string courseName = pkg.ReadString();
                byte[] blueprintGzip = pkg.ReadByteArray();
                byte[] sidecarGzip = pkg.ReadByteArray();

                if (!string.IsNullOrWhiteSpace(courseName) &&
                    blueprintGzip != null &&
                    sidecarGzip != null &&
                    blueprintGzip.Length <= MaxCustomCoursePayloadBytes &&
                    sidecarGzip.Length <= MaxCustomCoursePayloadBytes)
                {
                    OnCustomCourseClient?.Invoke(courseName.Trim(), blueprintGzip, sidecarGzip);
                }
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.RpcBus] Failed to read DR_CustomCourseSync: {ex.Message}");
            }
        }

        private static void HandleKillcamEvent(long sender, ZPackage pkg)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            if (pkg == null)
            {
                return;
            }

            try
            {
                pkg.SetPos(0);
                var data = new DeathrunKillcamData
                {
                    FocusX = pkg.ReadSingle(),
                    FocusY = pkg.ReadSingle(),
                    FocusZ = pkg.ReadSingle(),
                    KillerLabel = pkg.ReadString(),
                    CauseLabel = pkg.ReadString(),
                    IsTrap = pkg.ReadBool(),
                    DurationSec = Mathf.Clamp(pkg.ReadSingle(), 0.5f, 10.0f)
                };

                OnKillcamEventClient?.Invoke(data);
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.RpcBus] Failed to read DR_KillcamEvent: {ex.Message}");
            }
        }

        private static void HandleForceDismount(long sender, ZPackage pkg)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            OnForceDismountClient?.Invoke();
        }

        private static void HandleMatchAwardsSync(long sender, ZPackage pkg)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            if (pkg == null)
            {
                return;
            }

            try
            {
                pkg.SetPos(0);
                var awards = new DeathrunMatchAwardsData
                {
                    WinnerSummary = pkg.ReadString()
                };

                int count = Mathf.Clamp(pkg.ReadInt(), 0, MaxMatchAwardEntries);
                for (int i = 0; i < count && pkg.GetPos() < pkg.Size(); i++)
                {
                    awards.Awards.Add(new DeathrunMatchAwardEntry
                    {
                        AwardTitle = pkg.ReadString(),
                        WinnerName = pkg.ReadString(),
                        MetricText = pkg.ReadString()
                    });
                }

                OnMatchAwardsClient?.Invoke(awards);
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.RpcBus] Failed to read DR_MatchAwardsSync: {ex.Message}");
            }
        }

        private static void HandleObjectiveReq(long sender, ZPackage pkg)
        {
            if (!IsServerAuthority() || pkg == null)
            {
                return;
            }

            try
            {
                pkg.SetPos(0);
                byte opCode = pkg.ReadByte();
                int intArg = pkg.ReadInt();
                Vector3 clientPos = pkg.ReadVector3();
                OnObjectiveReqServer?.Invoke(sender, opCode, intArg, clientPos);
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.RpcBus] Failed to read DR_ObjectiveReq: {ex.Message}");
            }
        }

        private static void HandleSpleefTileWarn(long sender, ZPackage pkg)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            if (pkg == null)
            {
                return;
            }

            try
            {
                pkg.SetPos(0);
                int count = Mathf.Clamp(pkg.ReadInt(), 0, MaxSpleefTileWarnBatch);
                float durationSec = Mathf.Clamp(pkg.ReadSingle(), 0f, 5.0f);
                int maxCells = DerbyGridSimulation.DefaultTiers * DerbyGridSimulation.DefaultRows * DerbyGridSimulation.DefaultCols;

                for (int i = 0; i < count && pkg.GetPos() < pkg.Size(); i++)
                {
                    int cellIndex = pkg.ReadInt();
                    if (cellIndex >= 0 && cellIndex < maxCells)
                    {
                        OnSpleefTileWarnClient?.Invoke(cellIndex, durationSec);
                    }
                }
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.RpcBus] Failed to read DR_SpleefTileWarn: {ex.Message}");
            }
        }

        private static void HandleHotPotatoSync(long sender, ZPackage pkg)
        {
            if (!IsFromAuthoritativeServer(sender)) return;
            if (pkg == null)
            {
                return;
            }

            try
            {
                pkg.SetPos(0);
                DeathrunStateMachine.OnRpcHotPotatoSync(sender, pkg);
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.RpcBus] Failed to read DR_HotPotatoSync: {ex.Message}");
            }
        }
    }
}
