using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ValheimDeathrun.Arena;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using ValheimDeathrun.Match;

namespace ValheimDeathrun.Combat
{
    /// <summary>
    /// Enforces ValheimDeathrun mode-specific combat, structural support, barricade placement,
    /// friendly-fire, finale duel weapon rules, VenomOozer death poison clouds, and Derby
    /// knockback overrides via verified Valheim 1.0 Harmony patches.
    /// </summary>
    public static class DeathrunCombatFirewall
    {
        private const float SiegeBruteBarricadeMultiplier = 3.0f;
        private const float VenomOozerPoisonRadius = 4.0f;
        private const float VenomOozerPoisonDamage = 36f;
        private const float DerbyDirectHitHpFloor = 15f;
        private const float EliminationDedupeWindowSec = 1.0f;

        private static readonly int ColdStatusEffectHash = "Cold".GetStableHashCode();
        private static readonly int FreezingStatusEffectHash = "Freezing".GetStableHashCode();

        private static readonly Dictionary<string, float> LastEliminationTimeByPeer =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        private static bool _pendingBarricadeTagActive;
        private static Vector3 _pendingBarricadeTagPos;
        private static float _pendingBarricadeMaxHp;
        private static int _pendingBarricadeBeforeCount;
        private static string _pendingBarricadePrefabName = string.Empty;
        private static bool _pendingBarricadeIsRemote;

        public static bool IsMatchActive { get; set; }
        public static DeathrunGameMode ActiveMode { get; set; } = DeathrunGameMode.LokisGauntlet;
        public static DeathrunPhase ActivePhase { get; set; } = DeathrunPhase.Idle;
        public static DeathrunFinaleMode ActiveFinaleMode { get; set; } = DeathrunFinaleMode.CrowbarShoveBridge;

        public static Func<string, DeathrunRole> ResolvePlayerRole;
        public static Func<string, UndeadClass> ResolveUndeadClass;
        public static Func<string, string, bool> TrySpendSiegeNailsServer;
        public static Action<string, string> OnPlayerEliminatedServer;

        public static void ResetFirewallState()
        {
            IsMatchActive = false;
            ActiveMode = DeathrunGameMode.LokisGauntlet;
            ActivePhase = DeathrunPhase.Idle;
            ActiveFinaleMode = DeathrunFinaleMode.CrowbarShoveBridge;
            _pendingBarricadeTagActive = false;
            _pendingBarricadeTagPos = Vector3.zero;
            _pendingBarricadeMaxHp = 0f;
            _pendingBarricadePrefabName = string.Empty;
            _pendingBarricadeIsRemote = false;
            LastEliminationTimeByPeer.Clear();
        }

        internal static string ResolveNormalizedPeerId(Player player)
        {
            if (player == null)
            {
                return string.Empty;
            }

            if (player == Player.m_localPlayer)
            {
                string localHostId = DeathrunRpcBus.GetLocalHostPeerId();
                if (!string.IsNullOrEmpty(localHostId))
                {
                    return localHostId;
                }
            }

            ZDOID charId = player.GetZDOID();
            string playerName = player.GetPlayerName() ?? string.Empty;

            ZNet net = ZNet.instance;
            if (net != null)
            {
                List<ZNetPeer> peers = net.GetPeers();
                if (peers != null)
                {
                    for (int i = 0; i < peers.Count; i++)
                    {
                        ZNetPeer peer = peers[i];
                        if (peer == null)
                        {
                            continue;
                        }

                        bool idMatch = !charId.IsNone() && peer.m_characterID == charId;
                        bool nameMatch = !string.IsNullOrEmpty(playerName) &&
                                         string.Equals(peer.m_playerName, playerName, StringComparison.OrdinalIgnoreCase);
                        if (idMatch || nameMatch)
                        {
                            string hostName = peer.m_socket != null ? peer.m_socket.GetHostName() : string.Empty;
                            string norm = DeathrunPeerIdHelper.NormalizePeerId(hostName);
                            if (!string.IsNullOrEmpty(norm))
                            {
                                return norm;
                            }
                        }
                    }
                }

                List<ZNet.PlayerInfo> players = net.m_players;
                if (players != null)
                {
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
            }

            long pid = player.GetPlayerID();
            return pid != 0L ? pid.ToString() : playerName;
        }

        private static DeathrunRole ResolveRoleForPlayer(Player player)
        {
            Func<string, DeathrunRole> resolver = ResolvePlayerRole;
            if (player == null || resolver == null)
            {
                return DeathrunRole.None;
            }

            string peerId = ResolveNormalizedPeerId(player);
            return string.IsNullOrEmpty(peerId) ? DeathrunRole.None : resolver(peerId);
        }

        private static UndeadClass ResolveUndeadClassForPlayer(Player player)
        {
            Func<string, UndeadClass> resolver = ResolveUndeadClass;
            if (player == null || resolver == null)
            {
                return UndeadClass.FastDraugr;
            }

            string peerId = ResolveNormalizedPeerId(player);
            return string.IsNullOrEmpty(peerId) ? UndeadClass.FastDraugr : resolver(peerId);
        }

        private static void ZeroDamageTypes(ref HitData.DamageTypes dmg)
        {
            dmg.m_damage = 0f;
            dmg.m_blunt = 0f;
            dmg.m_slash = 0f;
            dmg.m_pierce = 0f;
            dmg.m_chop = 0f;
            dmg.m_pickaxe = 0f;
            dmg.m_fire = 0f;
            dmg.m_frost = 0f;
            dmg.m_lightning = 0f;
            dmg.m_poison = 0f;
            dmg.m_spirit = 0f;
        }

        private static Vector3 ComputeHorizontalPushDirection(Character victim, Character attacker, HitData hit)
        {
            Vector3 dir = Vector3.zero;
            if (hit != null)
            {
                dir = hit.m_dir;
                dir.y = 0f;
            }

            if (dir.sqrMagnitude < 0.001f && victim != null && attacker != null)
            {
                dir = victim.transform.position - attacker.transform.position;
                dir.y = 0f;
            }

            if (dir.sqrMagnitude < 0.001f && victim != null)
            {
                dir = -victim.transform.forward;
                dir.y = 0f;
            }

            if (dir.sqrMagnitude < 0.001f)
            {
                dir = Vector3.forward;
            }

            return (dir.normalized + (Vector3.up * 0.22f)).normalized;
        }

        private static void TriggerVenomOozerDeathCloudServer(Player deadOozer)
        {
            if (deadOozer == null || ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            Vector3 center = deadOozer.transform.position;

            if (ZNetScene.instance != null)
            {
                GameObject vfx = ZNetScene.instance.GetPrefab("vfx_oozer_death")
                                 ?? ZNetScene.instance.GetPrefab("vfx_blob_death")
                                 ?? ZNetScene.instance.GetPrefab("vfx_poison_hit");
                if (vfx != null)
                {
                    UnityEngine.Object.Instantiate(vfx, center + (Vector3.up * 0.5f), Quaternion.identity);
                }

                GameObject sfx = ZNetScene.instance.GetPrefab("sfx_blob_death")
                                 ?? ZNetScene.instance.GetPrefab("sfx_oozer_death");
                if (sfx != null)
                {
                    UnityEngine.Object.Instantiate(sfx, center, Quaternion.identity);
                }
            }

            List<Player> allPlayers = Player.GetAllPlayers();
            if (allPlayers == null)
            {
                return;
            }

            for (int i = 0; i < allPlayers.Count; i++)
            {
                Player p = allPlayers[i];
                if (p == null || p == deadOozer || p.IsDead())
                {
                    continue;
                }

                if (ResolveRoleForPlayer(p) != DeathrunRole.Survivor)
                {
                    continue;
                }

                float dist = Vector3.Distance(center, p.transform.position);
                if (dist > VenomOozerPoisonRadius)
                {
                    continue;
                }

                var poisonHit = new HitData();
                poisonHit.m_point = p.transform.position + Vector3.up;
                poisonHit.m_dir = (p.transform.position - center).normalized;
                poisonHit.m_damage.m_poison = VenomOozerPoisonDamage;
                poisonHit.SetAttacker(deadOozer);
                p.Damage(poisonHit);
            }
        }

        private static void NotifyEliminationServer(Player victim, HitData hit)
        {
            if (victim == null || ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            string victimPeerId = ResolveNormalizedPeerId(victim);
            if (string.IsNullOrEmpty(victimPeerId))
            {
                return;
            }

            float now = Time.unscaledTime;
            if (LastEliminationTimeByPeer.TryGetValue(victimPeerId, out float prevTime) &&
                (now - prevTime) < EliminationDedupeWindowSec)
            {
                return;
            }

            LastEliminationTimeByPeer[victimPeerId] = now;

            if (ActiveMode == DeathrunGameMode.DraugrSiege &&
                ResolveRoleForPlayer(victim) == DeathrunRole.Undead &&
                ResolveUndeadClassForPlayer(victim) == UndeadClass.VenomOozer)
            {
                TriggerVenomOozerDeathCloudServer(victim);
            }

            string killerPeerId = string.Empty;
            Character attacker = hit != null ? hit.GetAttacker() : null;
            if (attacker is Player killerPlayer && killerPlayer != victim)
            {
                killerPeerId = ResolveNormalizedPeerId(killerPlayer);
            }

            OnPlayerEliminatedServer?.Invoke(victimPeerId, killerPeerId);
        }

        internal static bool IsTaggedAsksvinRodeoMount(Character character)
        {
            if (character == null || character.m_nview == null || !character.m_nview.IsValid())
            {
                return false;
            }

            ZDO zdo = character.m_nview.GetZDO();
            return zdo != null && zdo.GetBool(DeathrunZdoKeys.AsksvinMount, false);
        }

        internal static bool IsTaggedSiegeMob(Character character)
        {
            if (character == null || character.m_nview == null || !character.m_nview.IsValid())
            {
                return false;
            }

            ZDO zdo = character.m_nview.GetZDO();
            if (zdo == null)
            {
                return false;
            }

            return zdo.GetBool(DeathrunZdoKeys.SiegeMob, false) ||
                   (ActiveMode == DeathrunGameMode.DraugrSiege &&
                    zdo.GetBool(DeathrunZdoKeys.CoursePiece, false) &&
                    !zdo.GetBool(DeathrunZdoKeys.AsksvinMount, false));
        }

        internal static bool IsProtectedTamedSurvivalPet(Character character)
        {
            if (character == null)
            {
                return false;
            }

            bool isPlayer = character is Player;
            bool isTamed = !isPlayer && character.IsTamed();
            bool isAsksvinMount = false;
            bool isCourseOrSiegeMob = false;

            if (character.m_nview != null && character.m_nview.IsValid())
            {
                ZDO zdo = character.m_nview.GetZDO();
                if (zdo != null)
                {
                    isAsksvinMount = zdo.GetBool(DeathrunZdoKeys.AsksvinMount, false);
                    isCourseOrSiegeMob = zdo.GetBool(DeathrunZdoKeys.CoursePiece, false) ||
                                         zdo.GetBool(DeathrunZdoKeys.SiegeMob, false);
                }
            }

            return DeathrunSurvivalShieldPolicy.ShouldProtectTamedSurvivalPet(
                IsMatchActive,
                isPlayer,
                isTamed,
                isAsksvinMount,
                isCourseOrSiegeMob);
        }

        internal static bool IsCourseTaggedZdo(ZDO zdo)
        {
            if (zdo == null)
            {
                return false;
            }

            return zdo.GetBool(DeathrunZdoKeys.CoursePiece, false) ||
                   zdo.GetBool(DeathrunZdoKeys.BarricadePiece, false) ||
                   zdo.GetBool(DeathrunZdoKeys.DerbyTile, false) ||
                   zdo.GetBool(DeathrunZdoKeys.BasaltPad, false) ||
                   zdo.GetBool(DeathrunZdoKeys.CatapultDuel, false) ||
                   zdo.GetBool(DeathrunZdoKeys.SiegeWard, false);
        }

        internal static bool IsProtectedSurvivalVehicleOrTombstone(GameObject go, ZDO zdo)
        {
            if (go == null)
            {
                return false;
            }

            bool isCourseTagged = IsCourseTaggedZdo(zdo);
            bool isVagon = go.GetComponentInParent<Vagon>() != null;
            bool isShip = go.GetComponentInParent<Ship>() != null;
            bool isTombstone = go.GetComponentInParent<TombStone>() != null;

            return DeathrunSurvivalShieldPolicy.ShouldProtectSurvivalVehicleOrTombstone(
                IsMatchActive,
                isCourseTagged,
                isVagon,
                isShip,
                isTombstone);
        }

        private static bool IsProtectedOpenWorldOrGroundedWorldObject(GameObject go, ZDO zdo)
        {
            if (IsProtectedSurvivalVehicleOrTombstone(go, zdo))
            {
                return true;
            }

            return DeathrunSurvivalShieldPolicy.ShouldProtectOpenWorldOrGroundedStructure(
                IsMatchActive,
                ActiveMode,
                DeathrunCourseManager.IsOpenWorldSiegeActive,
                DeathrunCourseManager.ActivePlacementKind,
                IsCourseTaggedZdo(zdo));
        }

        // -----------------------------------------------------------------
        // 1. WearNTear.UpdateSupport — Prevent sky course & barricade collapse
        // -----------------------------------------------------------------

        [HarmonyPatch(typeof(WearNTear), nameof(WearNTear.UpdateSupport), new Type[0])]
        private static class WearNTearUpdateSupportPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(WearNTear __instance)
            {
                if (!IsMatchActive || __instance == null || __instance.m_nview == null || !__instance.m_nview.IsValid())
                {
                    return true;
                }

                ZDO zdo = __instance.m_nview.GetZDO();
                if (zdo == null)
                {
                    return true;
                }

                if (zdo.GetBool(DeathrunZdoKeys.CoursePiece, false) ||
                    zdo.GetBool(DeathrunZdoKeys.BarricadePiece, false) ||
                    zdo.GetBool(DeathrunZdoKeys.DerbyTile, false) ||
                    zdo.GetBool(DeathrunZdoKeys.BasaltPad, false))
                {
                    __instance.m_noSupportWear = true;
                    return false;
                }

                return true;
            }
        }

        // -----------------------------------------------------------------
        // 2. WearNTear.RPC_Damage — Protect course, arbitrate barricades & Derby tiles
        // -----------------------------------------------------------------

        [HarmonyPatch(typeof(WearNTear), nameof(WearNTear.RPC_Damage), new[] { typeof(long), typeof(HitData) })]
        private static class WearNTearRpcDamagePatch
        {
            [HarmonyPrefix]
            private static bool Prefix(WearNTear __instance, long sender, HitData hit)
            {
                if (!IsMatchActive || __instance == null || __instance.m_nview == null || !__instance.m_nview.IsValid())
                {
                    return true;
                }

                ZDO zdo = __instance.m_nview.GetZDO();
                if (zdo == null)
                {
                    return true;
                }

                bool isCoursePiece = zdo.GetBool(DeathrunZdoKeys.CoursePiece, false);
                bool isBarricade = zdo.GetBool(DeathrunZdoKeys.BarricadePiece, false);
                bool isDerbyTile = zdo.GetBool(DeathrunZdoKeys.DerbyTile, false);
                bool isBasaltPad = zdo.GetBool(DeathrunZdoKeys.BasaltPad, false);
                bool isCatapultDuel = zdo.GetBool(DeathrunZdoKeys.CatapultDuel, false);

                if (!isCoursePiece && !isBarricade && !isDerbyTile && !isBasaltPad && !isCatapultDuel)
                {
                    // Protect untagged survival Vagon/Ship/TombStone and non-dr_ world & player-base structures
                    // across OpenWorldSiege, OpenWorldRealVillage, and Grounded Siege venues.
                    if (IsProtectedOpenWorldOrGroundedWorldObject(__instance.gameObject, zdo))
                    {
                        return false;
                    }

                    return true;
                }

                // Derby tiles break only from server/admin bomb hits, never random pickaxe grief.
                if (isDerbyTile)
                {
                    bool isBombOrServerHit = sender == 0L ||
                                             (hit != null &&
                                              (hit.m_damage.m_chop >= 900f ||
                                               hit.m_damage.m_pickaxe >= 900f ||
                                               hit.m_damage.m_fire >= 50f ||
                                               hit.m_hitType == HitData.HitType.Undefined));
                    return isBombOrServerHit;
                }

                // Draugr Siege barricades: Undead players (SiegeBrute 3.0x!) and AI mobs can smash; Survivors cannot grief.
                if (isBarricade)
                {
                    Character attacker = hit != null ? hit.GetAttacker() : null;
                    if (attacker is Player attackerPlayer)
                    {
                        DeathrunRole role = ResolveRoleForPlayer(attackerPlayer);
                        if (role == DeathrunRole.Survivor || role == DeathrunRole.Spectator)
                        {
                            return false;
                        }

                        if (role == DeathrunRole.Undead &&
                            hit != null &&
                            ResolveUndeadClassForPlayer(attackerPlayer) == UndeadClass.SiegeBrute)
                        {
                            hit.m_damage.Modify(SiegeBruteBarricadeMultiplier);
                        }
                    }

                    return true;
                }

                // Catapult Basket Duel pieces may take siege damage during the duel.
                if (isCatapultDuel &&
                    ActivePhase == DeathrunPhase.FinaleDuel &&
                    ActiveFinaleMode == DeathrunFinaleMode.CatapultBasketDuel)
                {
                    return true;
                }

                // All other course pieces & basalt pads are indestructible during matches.
                return false;
            }
        }

        // -----------------------------------------------------------------
        // 3. Character.Damage — Mode combat rules, Finale overrides, Derby KB, VenomOozer
        // -----------------------------------------------------------------

        [HarmonyPatch(typeof(Character), nameof(Character.Damage), new[] { typeof(HitData) })]
        private static class CharacterDamagePatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Character __instance, HitData hit)
            {
                if (!IsMatchActive || __instance == null || hit == null)
                {
                    return true;
                }

                if (!(__instance is Player victim))
                {
                    if (IsTaggedAsksvinRodeoMount(__instance))
                    {
                        DeathrunBalanceData mountCfg = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();
                        float chargeMult = Mathf.Clamp(mountCfg.AsksvinChargeKnockbackMultiplier, 0.5f, 8.0f);
                        float baseMountPush = hit.m_pushForce > 0.5f ? hit.m_pushForce : 8.0f;
                        Vector3 pushDir = ComputeHorizontalPushDirection(__instance, hit.GetAttacker(), hit);
                        ZeroDamageTypes(ref hit.m_damage);
                        __instance.ApplyPushback(pushDir, Mathf.Clamp(baseMountPush * chargeMult, 12f, 65f));
                        return false;
                    }

                    if (IsProtectedTamedSurvivalPet(__instance))
                    {
                        ZeroDamageTypes(ref hit.m_damage);
                        return false;
                    }

                    return true;
                }

                DeathrunRole victimRole = ResolveRoleForPlayer(victim);
                if (victimRole == DeathrunRole.Spectator)
                {
                    return false;
                }

                Character attacker = hit.GetAttacker();
                Player attackerPlayer = attacker as Player;
                bool isPvp = attackerPlayer != null && attackerPlayer != victim;
                DeathrunRole attackerRole = attackerPlayer != null ? ResolveRoleForPlayer(attackerPlayer) : DeathrunRole.None;

                if (attackerPlayer != null && attackerRole == DeathrunRole.Spectator)
                {
                    return false;
                }

                // Block PvP during non-combat lobby/prep/transition phases.
                if (isPvp &&
                    (ActivePhase == DeathrunPhase.Lobby ||
                     ActivePhase == DeathrunPhase.Prep ||
                     ActivePhase == DeathrunPhase.FinaleSelect ||
                     ActivePhase == DeathrunPhase.RoundEnd))
                {
                    return false;
                }

                DeathrunBalanceData cfg = DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();

                switch (ActiveMode)
                {
                    case DeathrunGameMode.LokisGauntlet:
                    {
                        if (ActivePhase == DeathrunPhase.Running && isPvp)
                        {
                            // Zero Runner-vs-Runner PvP (and zero Loki direct melee griefing).
                            if (attackerRole == DeathrunRole.Runner && victimRole == DeathrunRole.Runner)
                            {
                                return false;
                            }
                        }
                        else if (ActivePhase == DeathrunPhase.FinaleDuel && isPvp)
                        {
                            if (ActiveFinaleMode == DeathrunFinaleMode.CrowbarShoveBridge)
                            {
                                float shoveMult = Mathf.Clamp(cfg.CrowbarShoveMultiplier, 0.5f, 8.0f);
                                float basePush = hit.m_pushForce > 0.5f ? hit.m_pushForce : 8.0f;
                                Vector3 shoveDir = ComputeHorizontalPushDirection(victim, attacker, hit);
                                ZeroDamageTypes(ref hit.m_damage);
                                victim.ApplyPushback(shoveDir, Mathf.Clamp(basePush * shoveMult, 12f, 65f));
                                victim.Stagger(shoveDir);
                                return false;
                            }

                            if (ActiveFinaleMode == DeathrunFinaleMode.InstagibArbalest)
                            {
                                ZeroDamageTypes(ref hit.m_damage);
                                hit.m_damage.m_pierce = 999f;
                            }

                            if (ActiveFinaleMode == DeathrunFinaleMode.AsksvinSkyJoust)
                            {
                                float joustMult = Mathf.Clamp(cfg.AsksvinChargeKnockbackMultiplier, 0.5f, 8.0f);
                                float basePush = hit.m_pushForce > 0.5f ? hit.m_pushForce : 8.0f;
                                Vector3 joustDir = ComputeHorizontalPushDirection(victim, attacker, hit);
                                hit.m_pushForce = basePush * joustMult;
                                victim.ApplyPushback(joustDir, Mathf.Clamp(basePush * joustMult, 14f, 65f));
                                victim.Stagger(joustDir);
                            }
                        }

                        break;
                    }

                    case DeathrunGameMode.DraugrSiege:
                    {
                        if (ActivePhase == DeathrunPhase.Fortify && isPvp)
                        {
                            return false;
                        }

                        if (isPvp)
                        {
                            // Block Survivor friendly fire and Undead friendly fire.
                            if (attackerRole == DeathrunRole.Survivor && victimRole == DeathrunRole.Survivor)
                            {
                                return false;
                            }

                            if (attackerRole == DeathrunRole.Undead && victimRole == DeathrunRole.Undead)
                            {
                                return false;
                            }
                        }

                        break;
                    }

                    case DeathrunGameMode.KnockbackDerby:
                    {
                        if (isPvp)
                        {
                            float kbMult = Mathf.Clamp(cfg.DerbyKnockbackMultiplier, 0.5f, 8.0f);
                            float basePush = hit.m_pushForce > 0.5f ? hit.m_pushForce : 8.0f;
                            Vector3 kbDir = ComputeHorizontalPushDirection(victim, attacker, hit);

                            // Minimize direct HP kill so players get knocked sliding into holes!
                            hit.m_damage.Modify(0.05f);
                            float totalDmg = hit.m_damage.GetTotalDamage();
                            float currentHp = victim.GetHealth();
                            if (currentHp - totalDmg < DerbyDirectHitHpFloor)
                            {
                                ZeroDamageTypes(ref hit.m_damage);
                            }

                            hit.m_pushForce = basePush * kbMult;
                            victim.ApplyPushback(kbDir, Mathf.Clamp(basePush * kbMult, 14f, 65f));
                            victim.Stagger(kbDir);
                        }

                        break;
                    }
                }

                return true;
            }

            [HarmonyPostfix]
            private static void Postfix(Character __instance, HitData hit)
            {
                if (!IsMatchActive || !(__instance is Player victim))
                {
                    return;
                }

                if (victim.IsDead() || victim.GetHealth() <= 0f)
                {
                    NotifyEliminationServer(victim, hit);
                }
            }
        }

        // -----------------------------------------------------------------
        // 4. Player.PlacePiece — Siege barricade validation, nail budget & ZDO tagging
        // -----------------------------------------------------------------

        [HarmonyPatch(typeof(Player), nameof(Player.PlacePiece), new[] { typeof(Piece), typeof(Vector3), typeof(Quaternion), typeof(bool), typeof(bool) })]
        private static class PlayerPlacePiecePatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Player __instance, Piece piece, Vector3 pos)
            {
                _pendingBarricadeTagActive = false;
                _pendingBarricadePrefabName = string.Empty;
                _pendingBarricadeIsRemote = false;

                if (!IsMatchActive || __instance == null)
                {
                    return true;
                }

                bool isSiegeBuildPhase = ActiveMode == DeathrunGameMode.DraugrSiege &&
                                         (ActivePhase == DeathrunPhase.Fortify || ActivePhase == DeathrunPhase.Siege);
                if (!isSiegeBuildPhase)
                {
                    return false;
                }

                DeathrunRole role = ResolveRoleForPlayer(__instance);
                if (role != DeathrunRole.Survivor)
                {
                    return false;
                }

                string prefabName = piece != null ? Utils.GetPrefabName(piece.gameObject) : string.Empty;
                if (!SiegeNailBudgetTracker.TryGetBarricadeSpec(prefabName, out BarricadePrefabSpec spec))
                {
                    if (__instance == Player.m_localPlayer)
                    {
                        __instance.Message(
                            MessageHud.MessageType.Center,
                            "Only Siege barricade pieces can be placed!",
                            0,
                            null,
                            false);
                    }

                    return false;
                }

                bool isServer = ZNet.instance != null && ZNet.instance.IsServer();
                if (isServer)
                {
                    if (TrySpendSiegeNailsServer != null)
                    {
                        string peerId = ResolveNormalizedPeerId(__instance);
                        if (!TrySpendSiegeNailsServer(peerId, prefabName))
                        {
                            if (__instance == Player.m_localPlayer)
                            {
                                __instance.Message(
                                    MessageHud.MessageType.Center,
                                    $"Not enough Siege Nails ({spec.NailCost} required)!",
                                    0,
                                    null,
                                    false);
                            }

                            return false;
                        }
                    }
                }
                else
                {
                    if (DeathrunStateMachine.LocalNailsRemaining < spec.NailCost)
                    {
                        if (__instance == Player.m_localPlayer)
                        {
                            __instance.Message(
                                MessageHud.MessageType.Center,
                                $"Not enough Siege Nails ({spec.NailCost} required)!",
                                0,
                                null,
                                false);
                        }

                        return false;
                    }

                    _pendingBarricadeIsRemote = true;
                }

                List<WearNTear> existing = WearNTear.GetAllInstances();
                _pendingBarricadeBeforeCount = existing != null ? existing.Count : 0;
                _pendingBarricadeTagPos = pos;
                _pendingBarricadeMaxHp = spec.MaxHp;
                _pendingBarricadePrefabName = prefabName;
                _pendingBarricadeTagActive = true;
                return true;
            }

            [HarmonyPostfix]
            private static void Postfix()
            {
                if (!_pendingBarricadeTagActive)
                {
                    return;
                }

                bool isRemotePlacement = _pendingBarricadeIsRemote;
                string placedPrefab = _pendingBarricadePrefabName;
                Vector3 placedPos = _pendingBarricadeTagPos;
                float placedMaxHp = _pendingBarricadeMaxHp;

                _pendingBarricadeTagActive = false;
                _pendingBarricadeIsRemote = false;
                _pendingBarricadePrefabName = string.Empty;

                List<WearNTear> all = WearNTear.GetAllInstances();
                if (all == null || all.Count <= _pendingBarricadeBeforeCount)
                {
                    return;
                }

                WearNTear nearest = FindNearestUntaggedWearNTear(all, placedPos, 2.5f);
                if (nearest == null)
                {
                    return;
                }

                nearest.m_noSupportWear = true;
                nearest.m_noRoofWear = true;
                if (placedMaxHp > 0f)
                {
                    nearest.m_health = placedMaxHp;
                }

                if (nearest.m_nview != null && nearest.m_nview.IsValid())
                {
                    ZDO zdo = nearest.m_nview.GetZDO();
                    if (zdo != null)
                    {
                        zdo.Persistent = false;
                        zdo.Set(DeathrunZdoKeys.BarricadePiece, true);
                        zdo.Set(DeathrunZdoKeys.CoursePiece, true);
                        if (placedMaxHp > 0f)
                        {
                            zdo.Set(ZDOVars.s_health, placedMaxHp);
                        }

                        if (isRemotePlacement && (ZNet.instance == null || !ZNet.instance.IsServer()))
                        {
                            DeathrunRpcBus.SendBarricadeActionReq(
                                DeathrunRpcBus.BarricadeOpPlace,
                                placedPrefab,
                                zdo.m_uid,
                                nearest.transform.position);
                        }
                    }
                }
            }

            private static WearNTear FindNearestUntaggedWearNTear(List<WearNTear> all, Vector3 pos, float radius)
            {
                if (all == null || all.Count == 0)
                {
                    return null;
                }

                WearNTear best = null;
                float bestSq = radius * radius;
                for (int i = all.Count - 1; i >= 0; i--)
                {
                    WearNTear wnt = all[i];
                    if (wnt == null)
                    {
                        continue;
                    }

                    if (wnt.m_nview != null && wnt.m_nview.IsValid())
                    {
                        ZDO existingZdo = wnt.m_nview.GetZDO();
                        if (existingZdo != null && existingZdo.GetBool(DeathrunZdoKeys.BarricadePiece, false))
                        {
                            continue;
                        }
                    }

                    float sq = (wnt.transform.position - pos).sqrMagnitude;
                    if (sq <= bestSq)
                    {
                        bestSq = sq;
                        best = wnt;
                    }
                }

                return best;
            }
        }

        // -----------------------------------------------------------------
        // 5. Player.RemovePiece — DR-2 Hammer deconstruct firewall & barricade refund
        // -----------------------------------------------------------------

        [HarmonyPatch(typeof(Player), nameof(Player.RemovePiece), new Type[0])]
        private static class PlayerRemovePiecePatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Player __instance, ref bool __result)
            {
                if (!IsMatchActive || __instance == null)
                {
                    return true;
                }

                Piece hovered = __instance.GetHoveringPiece();
                if (hovered == null)
                {
                    return true;
                }

                ZNetView nview = hovered.m_nview != null ? hovered.m_nview : hovered.GetComponent<ZNetView>();
                if (nview == null || !nview.IsValid())
                {
                    return true;
                }

                ZDO zdo = nview.GetZDO();
                if (zdo == null)
                {
                    return true;
                }

                bool isCoursePiece = zdo.GetBool(DeathrunZdoKeys.CoursePiece, false);
                bool isBarricade = zdo.GetBool(DeathrunZdoKeys.BarricadePiece, false);
                bool isCatapultDuel = zdo.GetBool(DeathrunZdoKeys.CatapultDuel, false);
                bool isSiegeWard = zdo.GetBool(DeathrunZdoKeys.SiegeWard, false);

                if (!isCoursePiece && !isBarricade && !isCatapultDuel && !isSiegeWard &&
                    IsProtectedOpenWorldOrGroundedWorldObject(hovered.gameObject, zdo))
                {
                    if (__instance == Player.m_localPlayer)
                    {
                        __instance.Message(
                            MessageHud.MessageType.Center,
                            "World structures and vehicles are protected during Deathrun!",
                            0,
                            null,
                            false);
                    }

                    __result = false;
                    return false;
                }

                if ((isCoursePiece && !isBarricade) || isCatapultDuel || isSiegeWard)
                {
                    if (__instance == Player.m_localPlayer)
                    {
                        __instance.Message(
                            MessageHud.MessageType.Center,
                            "Course structures cannot be dismantled!",
                            0,
                            null,
                            false);
                    }

                    __result = false;
                    return false;
                }

                if (isBarricade)
                {
                    bool isSiegeBuildPhase = ActiveMode == DeathrunGameMode.DraugrSiege &&
                                             (ActivePhase == DeathrunPhase.Fortify || ActivePhase == DeathrunPhase.Siege);
                    bool isLivingSurvivor = !__instance.IsDead() &&
                                            ResolveRoleForPlayer(__instance) == DeathrunRole.Survivor;

                    if (!isSiegeBuildPhase || !isLivingSurvivor)
                    {
                        if (__instance == Player.m_localPlayer)
                        {
                            __instance.Message(
                                MessageHud.MessageType.Center,
                                "Course structures cannot be dismantled!",
                                0,
                                null,
                                false);
                        }

                        __result = false;
                        return false;
                    }

                    string prefabName = Utils.GetPrefabName(hovered.gameObject);
                    DeathrunRpcBus.SendBarricadeActionReq(
                        DeathrunRpcBus.BarricadeOpRefund,
                        prefabName,
                        zdo.m_uid,
                        hovered.transform.position);
                    return true;
                }

                return true;
            }
        }

        // -----------------------------------------------------------------
        // 6. WearNTear.RPC_Remove — DR-2 Server-side defense-in-depth removal firewall
        // -----------------------------------------------------------------

        [HarmonyPatch(typeof(WearNTear), nameof(WearNTear.RPC_Remove), new[] { typeof(long), typeof(bool) })]
        private static class WearNTearRpcRemovePatch
        {
            [HarmonyPrefix]
            private static bool Prefix(WearNTear __instance, long sender, bool blockDrop)
            {
                if (!IsMatchActive || __instance == null || __instance.m_nview == null || !__instance.m_nview.IsValid())
                {
                    return true;
                }

                ZDO zdo = __instance.m_nview.GetZDO();
                if (zdo == null)
                {
                    return true;
                }

                bool isCoursePiece = zdo.GetBool(DeathrunZdoKeys.CoursePiece, false);
                bool isBarricade = zdo.GetBool(DeathrunZdoKeys.BarricadePiece, false);
                bool isCatapultDuel = zdo.GetBool(DeathrunZdoKeys.CatapultDuel, false);
                bool isSiegeWard = zdo.GetBool(DeathrunZdoKeys.SiegeWard, false);

                if (!isCoursePiece && !isBarricade && !isCatapultDuel && !isSiegeWard &&
                    IsProtectedOpenWorldOrGroundedWorldObject(__instance.gameObject, zdo))
                {
                    return false;
                }

                if ((isCoursePiece && !isBarricade) || isCatapultDuel || isSiegeWard)
                {
                    return false;
                }

                if (isBarricade &&
                    (ActiveMode != DeathrunGameMode.DraugrSiege ||
                     (ActivePhase != DeathrunPhase.Fortify && ActivePhase != DeathrunPhase.Siege)))
                {
                    return false;
                }

                return true;
            }
        }

        // -----------------------------------------------------------------
        // 7. Minimap.UpdateExplore — DR-6 Block survival map fog-of-war in sky arenas
        // -----------------------------------------------------------------

        [HarmonyPatch(typeof(Minimap), nameof(Minimap.UpdateExplore), new[] { typeof(float), typeof(Player) })]
        private static class MinimapUpdateExplorePatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                return !(IsMatchActive && DeathrunCourseManager.CourseOrigin.y >= SkyArenaPathfindingPatches.SkyArenaAltitudeFloorY);
            }
        }

        // -----------------------------------------------------------------
        // 8. Player.IsPVPEnabled — Auto-enable PvP during active Deathrun combat phases
        // -----------------------------------------------------------------

        [HarmonyPatch(typeof(Player), nameof(Player.IsPVPEnabled), new Type[0])]
        private static class PlayerIsPvpEnabledPatch
        {
            [HarmonyPostfix]
            private static void Postfix(ref bool __result)
            {
                if (!IsMatchActive)
                {
                    return;
                }

                if (ActivePhase == DeathrunPhase.FinaleDuel ||
                    ActivePhase == DeathrunPhase.Siege ||
                    ActivePhase == DeathrunPhase.Extraction ||
                    ActivePhase == DeathrunPhase.DerbyActive)
                {
                    __result = true;
                }
            }
        }

        // -----------------------------------------------------------------
        // 9. RandEventSystem.UpdateRandomEvent — Suppress vanilla raids during matches
        // -----------------------------------------------------------------

        [HarmonyPatch(typeof(RandEventSystem), nameof(RandEventSystem.UpdateRandomEvent), new[] { typeof(float) })]
        private static class RandEventSystemUpdateRandomEventPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(float dt)
            {
                bool isServer = ZNet.instance != null && ZNet.instance.IsServer();
                bool matchActive = IsMatchActive || DeathrunStateMachine.IsMatchActive;
                if (DeathrunSurvivalShieldPolicy.ShouldSuppressVanillaRaids(matchActive, isServer))
                {
                    return false;
                }

                return true;
            }
        }

        // -----------------------------------------------------------------
        // 10. Destructible.Damage / RPC_Damage — Protect survival vehicles, TombStone & world props
        // -----------------------------------------------------------------

        [HarmonyPatch(typeof(Destructible), nameof(Destructible.Damage), new[] { typeof(HitData) })]
        private static class DestructibleDamagePatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Destructible __instance, HitData hit)
            {
                if (!IsMatchActive || __instance == null)
                {
                    return true;
                }

                ZDO zdo = __instance.m_nview != null && __instance.m_nview.IsValid()
                    ? __instance.m_nview.GetZDO()
                    : null;

                if (IsProtectedOpenWorldOrGroundedWorldObject(__instance.gameObject, zdo))
                {
                    if (hit != null)
                    {
                        ZeroDamageTypes(ref hit.m_damage);
                    }

                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(Destructible), nameof(Destructible.RPC_Damage), new[] { typeof(long), typeof(HitData) })]
        private static class DestructibleRpcDamagePatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Destructible __instance, long sender, HitData hit)
            {
                if (!IsMatchActive || __instance == null)
                {
                    return true;
                }

                ZDO zdo = __instance.m_nview != null && __instance.m_nview.IsValid()
                    ? __instance.m_nview.GetZDO()
                    : null;

                if (IsProtectedOpenWorldOrGroundedWorldObject(__instance.gameObject, zdo))
                {
                    if (hit != null)
                    {
                        ZeroDamageTypes(ref hit.m_damage);
                    }

                    return false;
                }

                return true;
            }
        }

        // -----------------------------------------------------------------
        // 11. MonsterAI.SetTarget & BaseAI.IsEnemy — Prevent SiegeMobs targeting tamed survival pets
        // -----------------------------------------------------------------

        [HarmonyPatch(typeof(MonsterAI), nameof(MonsterAI.SetTarget), new[] { typeof(Character) })]
        private static class MonsterAISetTargetPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(MonsterAI __instance, Character attacker)
            {
                if (!IsMatchActive || __instance == null || attacker == null)
                {
                    return true;
                }

                bool isSiegeMob = IsTaggedSiegeMob(__instance.m_character);
                bool targetIsProtectedPet = IsProtectedTamedSurvivalPet(attacker);
                if (DeathrunSurvivalShieldPolicy.ShouldBlockSiegeMobTarget(IsMatchActive, isSiegeMob, targetIsProtectedPet))
                {
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(BaseAI), nameof(BaseAI.IsEnemy), new[] { typeof(Character), typeof(Character) })]
        private static class BaseAIIsEnemyPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Character a, Character b, ref bool __result)
            {
                if (!IsMatchActive || a == null || b == null)
                {
                    return true;
                }

                bool blockA = DeathrunSurvivalShieldPolicy.ShouldBlockSiegeMobTarget(
                    IsMatchActive,
                    IsTaggedSiegeMob(a),
                    IsProtectedTamedSurvivalPet(b));
                bool blockB = DeathrunSurvivalShieldPolicy.ShouldBlockSiegeMobTarget(
                    IsMatchActive,
                    IsTaggedSiegeMob(b),
                    IsProtectedTamedSurvivalPet(a));

                if (blockA || blockB)
                {
                    __result = false;
                    return false;
                }

                return true;
            }
        }

        // -----------------------------------------------------------------
        // 12. SEMan.AddStatusEffect — Block "Freezing" & "Cold" during active Deathrun rounds
        // -----------------------------------------------------------------

        [HarmonyPatch(
            typeof(SEMan),
            nameof(SEMan.AddStatusEffect),
            new[] { typeof(int), typeof(bool), typeof(int), typeof(float), typeof(short) })]
        private static class SEManAddStatusEffectByHashPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(SEMan __instance, int nameHash, ref StatusEffect __result)
            {
                bool matchActive = IsMatchActive || DeathrunStateMachine.IsMatchActive;
                bool isPlayer = __instance != null && __instance.m_character is Player;
                if (DeathrunSurvivalShieldPolicy.ShouldBlockThermalStatusEffect(
                        matchActive,
                        isPlayer,
                        nameHash,
                        ColdStatusEffectHash,
                        FreezingStatusEffectHash))
                {
                    __result = null;
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(
            typeof(SEMan),
            nameof(SEMan.AddStatusEffect),
            new[] { typeof(StatusEffect), typeof(bool), typeof(int), typeof(float), typeof(short) })]
        private static class SEManAddStatusEffectByInstancePatch
        {
            [HarmonyPrefix]
            private static bool Prefix(SEMan __instance, StatusEffect statusEffect, ref StatusEffect __result)
            {
                if (statusEffect == null)
                {
                    return true;
                }

                bool matchActive = IsMatchActive || DeathrunStateMachine.IsMatchActive;
                bool isPlayer = __instance != null && __instance.m_character is Player;
                if (DeathrunSurvivalShieldPolicy.ShouldBlockThermalStatusEffect(
                        matchActive,
                        isPlayer,
                        statusEffect.NameHash(),
                        ColdStatusEffectHash,
                        FreezingStatusEffectHash))
                {
                    __result = null;
                    return false;
                }

                return true;
            }
        }

        // -----------------------------------------------------------------
        // 13. MessageHud.QueueUnlockMsg — Suppress vanilla "New item" unlock popups during matches
        // -----------------------------------------------------------------

        [HarmonyPatch(
            typeof(MessageHud),
            nameof(MessageHud.QueueUnlockMsg),
            new[] { typeof(Sprite), typeof(string), typeof(string) })]
        private static class MessageHudQueueUnlockMsgPatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                bool matchActive = IsMatchActive || DeathrunStateMachine.IsMatchActive;
                if (DeathrunSurvivalShieldPolicy.ShouldSuppressUnlockPopups(matchActive))
                {
                    return false;
                }

                return true;
            }
        }
    }
}
