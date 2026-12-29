using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Match
{
    /// <summary>
    /// Centralized ZRoutedRpc bus for all 14 DR_* ValheimDeathrun network channels.
    /// Uses ZRoutedRpc.Everybody (0L) for broadcasts and normalizes Valheim 1.0
    /// PlatformUserID strings ("Steam_&lt;id64&gt;") via DeathrunPeerIdHelper.
    /// </summary>
    public static class DeathrunRpcBus
    {
        private static bool _registered;

        public static bool IsRegistered => _registered;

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

            _registered = true;
            Jotunn.Logger.LogInfo("[ValheimDeathrun.RpcBus] Registered all 14 DR_* ZRoutedRpc channels.");
        }

        public static void ResetRegistration()
        {
            _registered = false;
        }

        public static bool IsServerAuthority()
        {
            return ZNet.instance != null && ZNet.instance.IsServer();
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
            if (Player.m_localPlayer != null)
            {
                long playerId = Player.m_localPlayer.GetPlayerID();
                if (playerId != 0L)
                {
                    return "local_" + playerId;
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
        // Server -> Everybody Broadcast Helpers
        // --------------------------------------------------------------------

        public static void BroadcastMatchState(ZPackage pkg)
        {
            if (pkg == null)
            {
                return;
            }

            if (ZRoutedRpc.instance == null)
            {
                DeathrunStateMachine.OnRpcMatchState(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.MatchState, pkg);
        }

        public static void BroadcastTrapState(string trapId, int stateCode, float remainingSec)
        {
            if (string.IsNullOrEmpty(trapId))
            {
                return;
            }

            if (ZRoutedRpc.instance == null)
            {
                DeathrunStateMachine.OnRpcTrapStateSync(0L, trapId, stateCode, remainingSec);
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
                DeathrunStateMachine.OnRpcDerbyBombBoom(0L, pkg);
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
                DeathrunStateMachine.OnRpcDerbyPowerupPickup(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.DerbyPowerupPickup, pkg);
        }

        public static void BroadcastScoreboard(List<PlayerRecord> records)
        {
            var pkg = new ZPackage();
            int count = records != null ? records.Count : 0;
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
                DeathrunStateMachine.OnRpcScoreboardSync(0L, pkg);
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
                DeathrunStateMachine.OnRpcBalanceSync(0L, balanceJson);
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
                DeathrunStateMachine.OnRpcPersonalBestSync(0L, pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, DeathrunRpcNames.PersonalBestSync, pkg);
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
                DeathrunStateMachine.OnRpcBarricadeActionReq(GetLocalSenderId(), pkg);
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(
                ZRoutedRpc.instance.GetServerPeerID(),
                DeathrunRpcNames.BarricadeActionReq,
                pkg);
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
            DeathrunStateMachine.OnRpcMatchState(sender, pkg);
        }

        private static void HandleTrapTriggerReq(long sender, string trapId)
        {
            DeathrunStateMachine.OnRpcTrapTriggerReq(sender, trapId);
        }

        private static void HandleTrapStateSync(long sender, string trapId, int stateCode, float remainingSec)
        {
            DeathrunStateMachine.OnRpcTrapStateSync(sender, trapId, stateCode, remainingSec);
        }

        private static void HandleFinaleSelectReq(long sender, int finaleMode)
        {
            DeathrunStateMachine.OnRpcFinaleSelectReq(sender, finaleMode);
        }

        private static void HandleBarricadeActionReq(long sender, ZPackage pkg)
        {
            DeathrunStateMachine.OnRpcBarricadeActionReq(sender, pkg);
        }

        private static void HandleDerbyBombDropReq(long sender, ZPackage pkg)
        {
            DeathrunStateMachine.OnRpcDerbyBombDropReq(sender, pkg);
        }

        private static void HandleDerbyBombBoom(long sender, ZPackage pkg)
        {
            DeathrunStateMachine.OnRpcDerbyBombBoom(sender, pkg);
        }

        private static void HandleDerbyPowerupPickup(long sender, ZPackage pkg)
        {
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
            DeathrunStateMachine.OnRpcScoreboardSync(sender, pkg);
        }

        private static void HandleBalanceSync(long sender, string balanceJson)
        {
            DeathrunStateMachine.OnRpcBalanceSync(sender, balanceJson);
        }

        private static void HandlePersonalBestSync(long sender, ZPackage pkg)
        {
            DeathrunStateMachine.OnRpcPersonalBestSync(sender, pkg);
        }
    }
}
