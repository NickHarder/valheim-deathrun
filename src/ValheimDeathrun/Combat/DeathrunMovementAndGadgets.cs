using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ValheimDeathrun.Arena;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Combat
{
    /// <summary>
    /// Handles Valheim 1.0 movement physics tuning (parkour air control, m_iceShoes
    /// glacier speedways &amp; Derby ice-skating, Loki catwalk boost, Undead class mobility),
    /// GrapplingPoint casting, BombLava FloatingTerrain pads, Derby explosion visuals &amp;
    /// knockback, Siege barricade raycast/repair, and temporary role loadouts.
    /// </summary>
    public static class DeathrunMovementAndGadgets
    {
        public const string TempKitCustomDataKey = "dr_temp_kit";

        private const float DefaultAirControl = 0.3f;
        private const float DefaultJumpForce = 10f;
        private const float DefaultJumpForceForward = 0f;
        private const float DefaultPushForceScale = 1f;
        private const float DefaultRunSpeed = 7f;
        private const float DefaultWalkSpeed = 4f;
        private const float GrappleConeMinDot = 0.72f;
        private const float BarricadeRepairRange = 6.5f;
        private const int MaxDerbyVfxBurstsPerDetonation = 16;

        private sealed class BasaltPadEntry
        {
            public ZDOID ZdoId;
            public float RemainingSec;
        }

        private static readonly List<BasaltPadEntry> ActiveBasaltPads = new List<BasaltPadEntry>();

        private static readonly string[] BasaltPadPrefabs =
        {
            "BasaltPlatform",
            "LavaBombPlatform",
            "BombLava_platform",
            "ashlands_basalt_platform",
            "stone_floor_2x2",
            "wood_floor"
        };

        private static readonly string[] DerbyExplosionVfxPrefabs =
        {
            "vfx_siege_bomb_explode",
            "fx_siegebomb_explode",
            "vfx_fireball_explode",
            "vfx_RockDestroyed",
            "vfx_SawDust"
        };

        private static readonly string[] DerbyExplosionSfxPrefabs =
        {
            "sfx_siege_bomb_explode",
            "sfx_fireball_explode",
            "sfx_rock_destroyed",
            "sfx_wood_destroyed"
        };

        private static bool _hasCachedDefaults;
        private static long _cachedPlayerId;
        private static float _origAirControl = DefaultAirControl;
        private static float _origJumpForce = DefaultJumpForce;
        private static float _origJumpForceForward = DefaultJumpForceForward;
        private static float _origRunSpeed = DefaultRunSpeed;
        private static float _origWalkSpeed = DefaultWalkSpeed;

        public static bool IsPlayerInIceZone { get; private set; }
        public static GrapplingPoint AimedGrappleAnchor { get; private set; }
        public static int LocalDerbySkateSpeedStacks { get; set; }

        public static void ApplyModePhysics(
            Player player,
            DeathrunGameMode mode,
            DeathrunRole role,
            UndeadClass undeadClass,
            DeathrunBalanceData balance,
            CourseSidecarData course,
            Vector3 origin)
        {
            if (player == null)
            {
                IsPlayerInIceZone = false;
                AimedGrappleAnchor = null;
                return;
            }

            CachePlayerDefaultsIfNeeded(player);
            DeathrunBalanceData cfg = balance ?? DeathrunBalanceConfig.Current ?? new DeathrunBalanceData();

            if (role == DeathrunRole.None || role == DeathrunRole.Spectator)
            {
                ApplyBaselineValues(player);
                IsPlayerInIceZone = false;
                AimedGrappleAnchor = null;
                return;
            }

            switch (mode)
            {
                case DeathrunGameMode.LokisGauntlet:
                {
                    bool inIce = IsInsideCourseIceZone(player.transform.position, course, origin);
                    IsPlayerInIceZone = role == DeathrunRole.Runner && inIce;

                    if (role == DeathrunRole.Loki)
                    {
                        float catwalkMult = Mathf.Clamp(cfg.LokiCatwalkSpeedMultiplier, 1.0f, 3.0f);
                        player.m_iceShoes = false;
                        player.m_airControl = Mathf.Max(_origAirControl, 0.55f);
                        player.m_jumpForce = _origJumpForce;
                        player.m_jumpForceForward = _origJumpForceForward;
                        player.m_runSpeed = _origRunSpeed * catwalkMult;
                        player.m_speed = _origWalkSpeed * catwalkMult;
                        AimedGrappleAnchor = null;
                    }
                    else
                    {
                        float runnerAir = Mathf.Clamp(cfg.RunnerAirControl, 0.1f, 2.0f);
                        bool isKnifeFinale =
                            DeathrunCombatFirewall.ActivePhase == DeathrunPhase.FinaleDuel &&
                            DeathrunCombatFirewall.ActiveFinaleMode == DeathrunFinaleMode.VikingKnifePit;
                        float speedMult = isKnifeFinale ? 1.25f : 1.0f;

                        player.m_iceShoes = IsPlayerInIceZone;
                        player.m_airControl = runnerAir;
                        player.m_jumpForce = _origJumpForce;
                        player.m_jumpForceForward = _origJumpForceForward;
                        player.m_runSpeed = _origRunSpeed * speedMult;
                        player.m_speed = _origWalkSpeed * speedMult;
                        AimedGrappleAnchor = FindAimedGrappleAnchor(player, 24f);
                    }

                    break;
                }

                case DeathrunGameMode.DraugrSiege:
                {
                    IsPlayerInIceZone = false;
                    AimedGrappleAnchor = null;
                    player.m_iceShoes = false;

                    if (role == DeathrunRole.Undead)
                    {
                        ApplyUndeadClassPhysics(player, undeadClass);
                    }
                    else
                    {
                        ApplyBaselineValues(player);
                    }

                    break;
                }

                case DeathrunGameMode.KnockbackDerby:
                {
                    IsPlayerInIceZone = true;
                    AimedGrappleAnchor = null;
                    int stacks = Mathf.Clamp(LocalDerbySkateSpeedStacks, 0, 3);
                    float skateMult = 1.0f + (0.12f * stacks);

                    player.m_iceShoes = true;
                    player.m_airControl = Mathf.Max(_origAirControl, 0.55f);
                    player.m_jumpForce = _origJumpForce;
                    player.m_jumpForceForward = _origJumpForceForward;
                    player.m_runSpeed = _origRunSpeed * skateMult;
                    player.m_speed = _origWalkSpeed * skateMult;
                    break;
                }

                default:
                {
                    IsPlayerInIceZone = false;
                    AimedGrappleAnchor = null;
                    ApplyBaselineValues(player);
                    break;
                }
            }
        }

        public static void RestorePhysicsDefaults(Player player)
        {
            IsPlayerInIceZone = false;
            AimedGrappleAnchor = null;
            LocalDerbySkateSpeedStacks = 0;

            if (player != null)
            {
                player.m_iceShoes = false;
                player.m_airControl = _hasCachedDefaults ? _origAirControl : DefaultAirControl;
                player.m_jumpForce = _hasCachedDefaults ? _origJumpForce : DefaultJumpForce;
                player.m_jumpForceForward = _hasCachedDefaults ? _origJumpForceForward : DefaultJumpForceForward;
                player.m_runSpeed = _hasCachedDefaults ? _origRunSpeed : DefaultRunSpeed;
                player.m_speed = _hasCachedDefaults ? _origWalkSpeed : DefaultWalkSpeed;
            }

            _hasCachedDefaults = false;
            _cachedPlayerId = 0L;
        }

        public static void ForceDetachAllGrapples(Player player)
        {
            IReadOnlyList<GrapplingPoint> anchors = DeathrunCourseManager.ActiveGrapples;
            if (anchors != null)
            {
                for (int i = 0; i < anchors.Count; i++)
                {
                    GrapplingPoint gp = anchors[i];
                    if (gp != null)
                    {
                        gp.Deactivate();
                    }
                }
            }

            AimedGrappleAnchor = null;
        }

        public static void ForceLocalDismount(Player player)
        {
            if (player == null)
            {
                return;
            }

            player.AttachStop();
            player.StopDoodadControl();
        }

        public static void ApplyTrapImpulseLocal(Vector3 impulse, float stunSec)
        {
            Player local = Player.m_localPlayer;
            if (local == null || local.IsDead())
            {
                return;
            }

            if (float.IsNaN(impulse.x) || float.IsNaN(impulse.y) || float.IsNaN(impulse.z) ||
                float.IsInfinity(impulse.x) || float.IsInfinity(impulse.y) || float.IsInfinity(impulse.z))
            {
                return;
            }

            float mag = impulse.magnitude;
            Vector3 clampedImpulse = mag > 45f ? (impulse * (45f / mag)) : impulse;

            Vector3 nextVel = local.GetVelocity() + clampedImpulse;
            local.SetVelocity(nextVel);

            if (local.m_body != null)
            {
                local.m_body.linearVelocity = nextVel;
            }

            if (clampedImpulse.sqrMagnitude > 0.0625f)
            {
                Vector3 pushDir = clampedImpulse.normalized;
                local.ApplyPushback(pushDir, Mathf.Clamp(clampedImpulse.magnitude, 2f, 45f));

                if (stunSec > 0.05f)
                {
                    local.Stagger(pushDir);
                }
            }
        }

        public static bool TryCastGrappleLocal(Player player, float maxRange = 24f)
        {
            if (player == null || player.IsDead())
            {
                AimedGrappleAnchor = null;
                return false;
            }

            GrapplingPoint anchor = FindAimedGrappleAnchor(player, maxRange);
            AimedGrappleAnchor = anchor;
            if (anchor == null)
            {
                return false;
            }

            if (!anchor.CanAttach(player.gameObject))
            {
                return false;
            }

            anchor.Activate(player);
            return true;
        }

        public static bool TrySpawnBasaltPadServer(Vector3 pos, float lifetimeSec)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZNetScene.instance == null)
            {
                return false;
            }

            GameObject prefab = FindFirstAvailablePrefab(BasaltPadPrefabs);
            if (prefab == null)
            {
                Jotunn.Logger.LogWarning("[ValheimDeathrun] No basalt platform prefab found in ZNetScene.");
                return false;
            }

            GameObject instance = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity);
            if (instance == null)
            {
                return false;
            }

            FloatingTerrain floating = instance.GetComponent<FloatingTerrain>();
            if (floating != null)
            {
                floating.m_waveAmp = 0.04f;
                floating.m_waveFreq = 0.6f;
            }

            WearNTear wnt = instance.GetComponent<WearNTear>();
            if (wnt != null)
            {
                wnt.m_noSupportWear = true;
                wnt.m_noRoofWear = true;
                wnt.m_ashDamageImmune = true;
            }

            ZNetView nview = instance.GetComponent<ZNetView>();
            if (nview != null && nview.IsValid())
            {
                ZDO zdo = nview.GetZDO();
                if (zdo != null)
                {
                    zdo.Persistent = false;
                    zdo.Set(DeathrunZdoKeys.CoursePiece, true);
                    zdo.Set(DeathrunZdoKeys.BasaltPad, true);

                    ActiveBasaltPads.Add(new BasaltPadEntry
                    {
                        ZdoId = zdo.m_uid,
                        RemainingSec = Mathf.Clamp(lifetimeSec, 1.0f, 30.0f)
                    });
                }
            }

            return true;
        }

        public static void TickServerBasaltPads(float dt)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ActiveBasaltPads.Count == 0)
            {
                return;
            }

            float step = Mathf.Max(0f, dt);
            for (int i = ActiveBasaltPads.Count - 1; i >= 0; i--)
            {
                BasaltPadEntry entry = ActiveBasaltPads[i];
                entry.RemainingSec -= step;
                if (entry.RemainingSec > 0f)
                {
                    continue;
                }

                DestroyServerZdo(entry.ZdoId);
                ActiveBasaltPads.RemoveAt(i);
            }
        }

        public static void ClearAllServerBasaltPads()
        {
            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
                for (int i = ActiveBasaltPads.Count - 1; i >= 0; i--)
                {
                    DestroyServerZdo(ActiveBasaltPads[i].ZdoId);
                }
            }

            ActiveBasaltPads.Clear();
        }

        public static void SpawnDerbyExplosionVisualClient(List<Vec3Data> blastedCells)
        {
            if (blastedCells == null || blastedCells.Count == 0 || ZNetScene.instance == null)
            {
                return;
            }

            GameObject vfxPrefab = FindFirstAvailablePrefab(DerbyExplosionVfxPrefabs);
            GameObject sfxPrefab = FindFirstAvailablePrefab(DerbyExplosionSfxPrefabs);

            int burstCount = Mathf.Min(blastedCells.Count, MaxDerbyVfxBurstsPerDetonation);
            for (int i = 0; i < burstCount; i++)
            {
                Vec3Data cell = blastedCells[i];
                Vector3 worldPos = new Vector3(cell.X, cell.Y + 0.35f, cell.Z);

                if (vfxPrefab != null)
                {
                    UnityEngine.Object.Instantiate(vfxPrefab, worldPos, Quaternion.identity);
                }

                if (i == 0 && sfxPrefab != null)
                {
                    UnityEngine.Object.Instantiate(sfxPrefab, worldPos, Quaternion.identity);
                }
            }
        }

        public static void ApplyDerbyBlastPushback(Player target, Vector3 bombPos, float force)
        {
            if (target == null || target.IsDead())
            {
                return;
            }

            Vector3 delta = target.transform.position - bombPos;
            delta.y = 0f;
            if (delta.sqrMagnitude < 0.001f)
            {
                delta = -target.transform.forward;
                delta.y = 0f;
                if (delta.sqrMagnitude < 0.001f)
                {
                    delta = Vector3.forward;
                }
            }

            Vector3 dir = (delta.normalized + (Vector3.up * 0.25f)).normalized;
            float clampedForce = Mathf.Clamp(force, 2f, 65f);
            target.ApplyPushback(dir, clampedForce);
            target.Stagger(dir);
        }

        public static bool TryRepairAimedBarricadeLocal(Player player, out ZDOID targetZdoid)
        {
            targetZdoid = ZDOID.None;
            if (player == null || player.IsDead())
            {
                return false;
            }

            Vector3 rayOrigin;
            Vector3 rayDir;
            UnityEngine.Camera mainCam = UnityEngine.Camera.main;
            if (mainCam != null)
            {
                rayOrigin = mainCam.transform.position;
                rayDir = mainCam.transform.forward;
            }
            else
            {
                rayOrigin = player.transform.position + (Vector3.up * 1.5f);
                rayDir = player.GetLookDir();
            }

            if (!Physics.Raycast(rayOrigin, rayDir, out RaycastHit hit, BarricadeRepairRange))
            {
                return false;
            }

            WearNTear wnt = hit.collider != null ? hit.collider.GetComponentInParent<WearNTear>() : null;
            if (wnt == null || wnt.m_nview == null || !wnt.m_nview.IsValid())
            {
                return false;
            }

            ZDO zdo = wnt.m_nview.GetZDO();
            if (zdo == null || !zdo.GetBool(DeathrunZdoKeys.BarricadePiece, false))
            {
                return false;
            }

            if (wnt.GetHealthPercentage() >= 0.999f)
            {
                return false;
            }

            targetZdoid = zdo.m_uid;
            return true;
        }

        public static bool ApplyBarricadeRepairServer(ZDOID zdoid, float hpAmount)
        {
            if (ZNet.instance == null ||
                !ZNet.instance.IsServer() ||
                zdoid == ZDOID.None ||
                ZDOMan.instance == null)
            {
                return false;
            }

            ZDO zdo = ZDOMan.instance.GetZDO(zdoid);
            if (zdo == null || !zdo.GetBool(DeathrunZdoKeys.BarricadePiece, false))
            {
                return false;
            }

            if (!zdo.IsOwner())
            {
                zdo.SetOwner(ZDOMan.GetSessionID());
            }

            ZNetView foundView = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(zdo) : null;
            GameObject go = foundView != null ? foundView.gameObject : null;
            WearNTear wnt = go != null ? go.GetComponent<WearNTear>() : null;
            float maxHp = wnt != null && wnt.m_health > 0f ? wnt.m_health : 320f;
            float currentHp = zdo.GetFloat(ZDOVars.s_health, maxHp);

            if (currentHp >= maxHp - 0.5f)
            {
                return false;
            }

            float newHp = Mathf.Min(maxHp, currentHp + Mathf.Max(1f, hpAmount));
            zdo.Set(ZDOVars.s_health, newHp);

            if (wnt != null)
            {
                if (newHp >= maxHp - 0.5f)
                {
                    wnt.Repair();
                }

                if (wnt.m_nview != null && wnt.m_nview.IsValid())
                {
                    wnt.m_nview.InvokeRPC(ZNetView.Everybody, "RPC_HealthChanged", newHp);
                }
            }

            return true;
        }

        public static void GrantRoleLoadout(
            Player player,
            DeathrunGameMode mode,
            DeathrunRole role,
            DeathrunFinaleMode? finaleMode,
            UndeadClass undeadClass)
        {
            if (player == null || ObjectDB.instance == null)
            {
                return;
            }

            Inventory inv = player.GetInventory();
            if (inv == null)
            {
                return;
            }

            StripTemporaryLoadout(player);

            if (CharacterSnapshotService.HasSavedInventory)
            {
                player.UnequipAllItems();
                inv.RemoveAll();
            }

            if (role == DeathrunRole.None || role == DeathrunRole.Spectator)
            {
                player.m_visEquipment?.UpdateEquipmentVisuals();
                return;
            }

            if (finaleMode.HasValue)
            {
                GrantFinaleLoadout(player, inv, finaleMode.Value);
                player.m_visEquipment?.UpdateEquipmentVisuals();
                return;
            }

            switch (mode)
            {
                case DeathrunGameMode.LokisGauntlet:
                {
                    if (role == DeathrunRole.Runner)
                    {
                        CreateAndAddTempItem(inv, "BombLava", 3, 0, 0);
                        CreateAndAddTempItem(inv, "KnifeSilver", 1, 1, 0);
                    }
                    else if (role == DeathrunRole.Loki)
                    {
                        ItemDrop.ItemData staff = CreateAndAddTempItem(inv, "StaffFireball", 1, 0, 0)
                                                  ?? CreateAndAddTempItem(inv, "Torch", 1, 0, 0);
                        if (staff != null)
                        {
                            player.EquipItem(staff, false);
                        }
                    }

                    break;
                }

                case DeathrunGameMode.DraugrSiege:
                {
                    if (role == DeathrunRole.Survivor)
                    {
                        CreateAndAddTempItem(inv, "Hammer", 1, 0, 0);
                        ItemDrop.ItemData sword = CreateAndAddTempItem(inv, "SwordSilver", 1, 1, 0)
                                                  ?? CreateAndAddTempItem(inv, "SwordIron", 1, 1, 0);
                        ItemDrop.ItemData shield = CreateAndAddTempItem(inv, "ShieldBanded", 1, 2, 0)
                                                   ?? CreateAndAddTempItem(inv, "ShieldWood", 1, 2, 0);
                        CreateAndAddTempItem(inv, "BowDraugrFang", 1, 3, 0);
                        CreateAndAddTempItem(inv, "ArrowNeedle", 60, 4, 0);
                        CreateAndAddTempItem(inv, "Wood", 50, 5, 0);
                        CreateAndAddTempItem(inv, "FineWood", 50, 6, 0);
                        CreateAndAddTempItem(inv, "IronNails", 50, 7, 0);

                        if (sword != null)
                        {
                            player.EquipItem(sword, false);
                        }

                        if (shield != null)
                        {
                            player.EquipItem(shield, false);
                        }
                    }
                    else if (role == DeathrunRole.Undead)
                    {
                        GrantUndeadLoadout(player, inv, undeadClass);
                    }

                    break;
                }

                case DeathrunGameMode.KnockbackDerby:
                {
                    ItemDrop.ItemData sledge = CreateAndAddTempItem(inv, "SledgeIron", 1, 0, 0)
                                               ?? CreateAndAddTempItem(inv, "SledgeStagbreaker", 1, 0, 0);
                    CreateAndAddTempItem(inv, "SpearChitin", 1, 1, 0);
                    CreateAndAddTempItem(inv, "BombLava", 1, 2, 0);
                    CreateAndAddTempItem(inv, "BombSiege", 5, 3, 0);
                    if (sledge != null)
                    {
                        player.EquipItem(sledge, false);
                    }

                    break;
                }
            }

            player.m_visEquipment?.UpdateEquipmentVisuals();
        }

        public static void StripTemporaryLoadout(Player player)
        {
            if (player == null)
            {
                return;
            }

            Inventory inv = player.GetInventory();
            if (inv == null)
            {
                return;
            }

            List<ItemDrop.ItemData> allItems = inv.GetAllItems();
            if (allItems == null || allItems.Count == 0)
            {
                return;
            }

            List<ItemDrop.ItemData> toRemove = null;
            for (int i = 0; i < allItems.Count; i++)
            {
                ItemDrop.ItemData item = allItems[i];
                if (IsTemporaryKitItem(item))
                {
                    if (toRemove == null)
                    {
                        toRemove = new List<ItemDrop.ItemData>(6);
                    }

                    toRemove.Add(item);
                }
            }

            if (toRemove == null)
            {
                return;
            }

            for (int i = 0; i < toRemove.Count; i++)
            {
                ItemDrop.ItemData item = toRemove[i];
                if (player.IsItemEquiped(item))
                {
                    player.UnequipItem(item, false);
                }

                inv.RemoveItem(item);
            }

            player.m_visEquipment?.UpdateEquipmentVisuals();
        }

        public static bool IsTemporaryKitItem(ItemDrop.ItemData item)
        {
            return item != null &&
                   item.m_customData != null &&
                   item.m_customData.ContainsKey(TempKitCustomDataKey);
        }

        private static void CachePlayerDefaultsIfNeeded(Player player)
        {
            long id = player.GetPlayerID();
            if (_hasCachedDefaults && _cachedPlayerId == id)
            {
                return;
            }

            _cachedPlayerId = id;
            _origAirControl = player.m_airControl > 0.01f ? player.m_airControl : DefaultAirControl;
            _origJumpForce = player.m_jumpForce > 0.1f ? player.m_jumpForce : DefaultJumpForce;
            _origJumpForceForward = player.m_jumpForceForward;
            _origRunSpeed = player.m_runSpeed > 0.1f ? player.m_runSpeed : DefaultRunSpeed;
            _origWalkSpeed = player.m_speed > 0.1f ? player.m_speed : DefaultWalkSpeed;
            _hasCachedDefaults = true;
        }

        private static void ApplyBaselineValues(Player player)
        {
            player.m_iceShoes = false;
            player.m_airControl = _origAirControl;
            player.m_jumpForce = _origJumpForce;
            player.m_jumpForceForward = _origJumpForceForward;
            player.m_runSpeed = _origRunSpeed;
            player.m_speed = _origWalkSpeed;
        }

        private static void ApplyUndeadClassPhysics(Player player, UndeadClass undeadClass)
        {
            float speedMult;
            float jumpMult;
            float airControl;
            float targetMaxHp;

            switch (undeadClass)
            {
                case UndeadClass.FastDraugr:
                    speedMult = 1.35f;
                    jumpMult = 1.15f;
                    airControl = Mathf.Max(_origAirControl, 0.45f);
                    targetMaxHp = 90f;
                    break;
                case UndeadClass.VenomOozer:
                    speedMult = 1.0f;
                    jumpMult = 1.0f;
                    airControl = _origAirControl;
                    targetMaxHp = 140f;
                    break;
                case UndeadClass.FenringLeaper:
                    speedMult = 1.15f;
                    jumpMult = 1.60f;
                    airControl = Mathf.Max(_origAirControl, 0.75f);
                    targetMaxHp = 120f;
                    break;
                case UndeadClass.SiegeBrute:
                    speedMult = 0.85f;
                    jumpMult = 0.95f;
                    airControl = _origAirControl;
                    targetMaxHp = 320f;
                    break;
                default:
                    speedMult = 1.0f;
                    jumpMult = 1.0f;
                    airControl = _origAirControl;
                    targetMaxHp = 100f;
                    break;
            }

            player.m_runSpeed = _origRunSpeed * speedMult;
            player.m_speed = _origWalkSpeed * speedMult;
            player.m_jumpForce = _origJumpForce * jumpMult;
            player.m_jumpForceForward = _origJumpForceForward;
            player.m_airControl = airControl;

            if (Mathf.Abs(player.GetMaxHealth() - targetMaxHp) > 1f)
            {
                float ratio = player.GetMaxHealth() > 1f
                    ? Mathf.Clamp01(player.GetHealth() / player.GetMaxHealth())
                    : 1f;
                player.SetMaxHealth(targetMaxHp);
                player.SetHealth(Mathf.Clamp(targetMaxHp * ratio, 1f, targetMaxHp));
            }
        }

        private static bool IsInsideCourseIceZone(Vector3 worldPos, CourseSidecarData course, Vector3 origin)
        {
            if (course == null || course.IceZones == null || course.IceZones.Count == 0)
            {
                return false;
            }

            Vector3 rel = worldPos - origin;
            var local = new Vec3Data(rel.x, rel.y, rel.z);
            for (int i = 0; i < course.IceZones.Count; i++)
            {
                IceZoneDef zone = course.IceZones[i];
                if (zone != null && zone.Contains(local))
                {
                    return true;
                }
            }

            return false;
        }

        private static GrapplingPoint FindAimedGrappleAnchor(Player player, float maxRange)
        {
            if (player == null)
            {
                return null;
            }

            IReadOnlyList<GrapplingPoint> points = DeathrunCourseManager.ActiveGrapples;
            if (points == null || points.Count == 0)
            {
                return null;
            }

            Vector3 eyePos = player.transform.position + (Vector3.up * 1.5f);
            Vector3 lookDir;
            UnityEngine.Camera mainCam = UnityEngine.Camera.main;
            if (mainCam != null)
            {
                lookDir = mainCam.transform.forward;
            }
            else
            {
                lookDir = player.GetLookDir();
            }

            if (lookDir.sqrMagnitude < 0.001f)
            {
                lookDir = player.transform.forward;
            }

            lookDir.Normalize();

            GrapplingPoint best = null;
            float bestScore = float.MinValue;

            for (int i = 0; i < points.Count; i++)
            {
                GrapplingPoint gp = points[i];
                if (gp == null || !gp.isActiveAndEnabled)
                {
                    continue;
                }

                Vector3 anchorPos = gp.m_attachPoint != null ? gp.m_attachPoint.position : gp.transform.position;
                Vector3 toAnchor = anchorPos - eyePos;
                float dist = toAnchor.magnitude;
                float effectiveRange = gp.m_maxLength > 0.5f ? Mathf.Min(maxRange, gp.m_maxLength) : maxRange;
                if (dist < 1.25f || dist > effectiveRange)
                {
                    continue;
                }

                float dot = Vector3.Dot(lookDir, toAnchor / dist);
                if (dot < GrappleConeMinDot)
                {
                    continue;
                }

                if (!gp.CanAttach(player.gameObject))
                {
                    continue;
                }

                float score = (dot * 2.0f) - (dist / Mathf.Max(1f, effectiveRange));
                if (score > bestScore)
                {
                    bestScore = score;
                    best = gp;
                }
            }

            return best;
        }

        public static void GrantFinaleLoadout(Player player, DeathrunFinaleMode mode)
        {
            if (player == null || ObjectDB.instance == null)
            {
                return;
            }

            Inventory inv = player.GetInventory();
            if (inv == null)
            {
                return;
            }

            StripTemporaryLoadout(player);
            if (CharacterSnapshotService.HasSavedInventory)
            {
                player.UnequipAllItems();
                inv.RemoveAll();
            }

            GrantFinaleLoadout(player, inv, mode);
            player.m_visEquipment?.UpdateEquipmentVisuals();
        }

        private static void GrantFinaleLoadout(Player player, Inventory inv, DeathrunFinaleMode finaleMode)
        {
            switch (finaleMode)
            {
                case DeathrunFinaleMode.CrowbarShoveBridge:
                {
                    ItemDrop.ItemData sledge = CreateAndAddTempItem(inv, "SledgeIron", 1, 0, 0)
                                               ?? CreateAndAddTempItem(inv, "Club", 1, 0, 0);
                    if (sledge != null)
                    {
                        player.EquipItem(sledge, false);
                    }

                    break;
                }

                case DeathrunFinaleMode.CatapultBasketDuel:
                {
                    ItemDrop.ItemData sledge = CreateAndAddTempItem(inv, "SledgeIron", 1, 0, 0)
                                               ?? CreateAndAddTempItem(inv, "Club", 1, 0, 0);
                    CreateAndAddTempItem(inv, "Stone", 20, 1, 0);
                    CreateAndAddTempItem(inv, "BombSiege", 10, 2, 0);
                    if (sledge != null)
                    {
                        player.EquipItem(sledge, false);
                    }

                    break;
                }

                case DeathrunFinaleMode.InstagibArbalest:
                {
                    ItemDrop.ItemData arbalest = CreateAndAddTempItem(inv, "CrossbowArbalest", 1, 0, 0)
                                                 ?? CreateAndAddTempItem(inv, "BowDraugrFang", 1, 0, 0);
                    CreateAndAddTempItem(inv, "BoltBlackmetal", 50, 1, 0);
                    CreateAndAddTempItem(inv, "BoltBone", 50, 2, 0);
                    if (arbalest != null)
                    {
                        player.EquipItem(arbalest, false);
                    }

                    break;
                }

                case DeathrunFinaleMode.VikingKnifePit:
                {
                    ItemDrop.ItemData knife = CreateAndAddTempItem(inv, "KnifeSilver", 1, 0, 0)
                                              ?? CreateAndAddTempItem(inv, "KnifeFlint", 1, 0, 0);
                    if (knife != null)
                    {
                        player.EquipItem(knife, false);
                    }

                    player.SetMaxHealth(100f);
                    player.SetHealth(100f);
                    break;
                }

                case DeathrunFinaleMode.AsksvinSkyJoust:
                {
                    ItemDrop.ItemData lance = CreateAndAddTempItem(inv, "SpearCarapace", 1, 0, 0)
                                              ?? CreateAndAddTempItem(inv, "SledgeIron", 1, 0, 0)
                                              ?? CreateAndAddTempItem(inv, "Club", 1, 0, 0);
                    CreateAndAddTempItem(inv, "BombSiege", 10, 1, 0);
                    if (lance != null)
                    {
                        player.EquipItem(lance, false);
                    }

                    break;
                }
            }
        }

        private static void GrantUndeadLoadout(Player player, Inventory inv, UndeadClass undeadClass)
        {
            ItemDrop.ItemData primary;
            switch (undeadClass)
            {
                case UndeadClass.FastDraugr:
                    primary = CreateAndAddTempItem(inv, "FistFenrirClaw", 1, 0, 0)
                              ?? CreateAndAddTempItem(inv, "AxeIron", 1, 0, 0);
                    break;
                case UndeadClass.VenomOozer:
                    primary = CreateAndAddTempItem(inv, "Club", 1, 0, 0);
                    CreateAndAddTempItem(inv, "BombOoze", 5, 1, 0);
                    break;
                case UndeadClass.FenringLeaper:
                    primary = CreateAndAddTempItem(inv, "FistFenrirClaw", 1, 0, 0)
                              ?? CreateAndAddTempItem(inv, "KnifeSilver", 1, 0, 0);
                    break;
                case UndeadClass.SiegeBrute:
                    primary = CreateAndAddTempItem(inv, "SledgeDemolisher", 1, 0, 0)
                              ?? CreateAndAddTempItem(inv, "SledgeIron", 1, 0, 0);
                    break;
                default:
                    primary = CreateAndAddTempItem(inv, "AxeIron", 1, 0, 0);
                    break;
            }

            if (primary != null)
            {
                player.EquipItem(primary, false);
            }
        }

        private static ItemDrop.ItemData CreateAndAddTempItem(Inventory inv, string prefabName, int stack, int x, int y)
        {
            if (inv == null || string.IsNullOrEmpty(prefabName) || ObjectDB.instance == null)
            {
                return null;
            }

            GameObject prefab = ObjectDB.instance.GetItemPrefab(prefabName);
            if (prefab == null)
            {
                return null;
            }

            ItemDrop drop = prefab.GetComponent<ItemDrop>();
            if (drop == null || drop.m_itemData == null)
            {
                return null;
            }

            ItemDrop.ItemData clone = drop.m_itemData.Clone();
            clone.m_dropPrefab = prefab;
            clone.m_quality = 1;

            int maxStack = clone.m_shared != null && clone.m_shared.m_maxStackSize > 0
                ? clone.m_shared.m_maxStackSize
                : 1;
            clone.m_stack = Mathf.Clamp(stack, 1, maxStack);

            if (clone.m_shared != null && clone.m_shared.m_maxDurability > 0f)
            {
                clone.m_durability = clone.m_shared.m_maxDurability;
            }

            if (clone.m_customData == null)
            {
                clone.m_customData = new Dictionary<string, string>();
            }

            clone.m_customData[TempKitCustomDataKey] = "1";

            if (!inv.AddItem(clone, new Vector2i(x, y)))
            {
                return null;
            }

            return inv.GetItemAt(x, y) ?? clone;
        }

        private static GameObject FindFirstAvailablePrefab(string[] candidates)
        {
            if (candidates == null || ZNetScene.instance == null)
            {
                return null;
            }

            for (int i = 0; i < candidates.Length; i++)
            {
                GameObject prefab = ZNetScene.instance.GetPrefab(candidates[i]);
                if (prefab != null)
                {
                    return prefab;
                }
            }

            return null;
        }

        private static void DestroyServerZdo(ZDOID zdoid)
        {
            if (zdoid == ZDOID.None || ZDOMan.instance == null)
            {
                return;
            }

            ZDO zdo = ZDOMan.instance.GetZDO(zdoid);
            if (zdo == null)
            {
                return;
            }

            if (!zdo.IsOwner())
            {
                zdo.SetOwner(ZDOMan.GetSessionID());
            }

            ZNetView foundView = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(zdo) : null;
            GameObject go = foundView != null ? foundView.gameObject : null;
            if (go != null)
            {
                ZNetScene.instance.Destroy(go);
            }
            else
            {
                ZDOMan.instance.DestroyZDO(zdo);
            }
        }

        // -----------------------------------------------------------------
        // Movement Stamina Scaling & Temp Loadout Drop Guard
        // -----------------------------------------------------------------

        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.DropItem), new[] { typeof(Inventory), typeof(ItemDrop.ItemData), typeof(int) })]
        private static class HumanoidDropItemGuardPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Humanoid __instance, ItemDrop.ItemData item, ref bool __result)
            {
                if (DeathrunCombatFirewall.IsMatchActive &&
                    __instance is Player &&
                    IsTemporaryKitItem(item))
                {
                    __result = false;
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.UseStamina), new[] { typeof(float) })]
        private static class PlayerUseStaminaScalingPatch
        {
            [HarmonyPrefix]
            private static void Prefix(Player __instance, ref float v)
            {
                if (!DeathrunCombatFirewall.IsMatchActive ||
                    __instance == null ||
                    __instance != Player.m_localPlayer ||
                    v <= 0f)
                {
                    return;
                }

                if (DeathrunCombatFirewall.ActiveMode == DeathrunGameMode.LokisGauntlet ||
                    DeathrunCombatFirewall.ActiveMode == DeathrunGameMode.KnockbackDerby)
                {
                    DeathrunBalanceData cfg = DeathrunBalanceConfig.Current;
                    float scale = cfg != null ? Mathf.Clamp(cfg.RunnerStaminaCostMultiplier, 0f, 2f) : 0.25f;
                    v *= scale;
                }
            }
        }
    }
}
