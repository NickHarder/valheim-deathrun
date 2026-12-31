using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using HarmonyLib;
using Splatform;
using UnityEngine;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Combat
{
    /// <summary>
    /// Captures and restores local player survival state (position, rotation, inventory,
    /// vitals, food, status effects, and movement physics) around ValheimDeathrun matches,
    /// writes atomic crash-recovery JSON snapshots under
    /// BepInEx/config/ValheimDeathrun/Snapshots/, and blocks profile saves, skill drain,
    /// and tombstone creation while SuppressProfileSave is active.
    /// </summary>
    public static class CharacterSnapshotService
    {
        private const float SkyArenaMinAltitudeY = 5450f;
        private static readonly long MaxRecoverySnapshotAgeTicks = TimeSpan.FromHours(24).Ticks;
        private static readonly int WetStatusEffectHash = "Wet".GetStableHashCode();
        private static readonly int ColdStatusEffectHash = "Cold".GetStableHashCode();
        private static readonly int FreezingStatusEffectHash = "Freezing".GetStableHashCode();

        public struct SavedStatusEffect
        {
            public int NameHash;
            public float RemainingTime;
        }

        public struct SavedFoodEntry
        {
            public string Name;
            public float RemainingTime;
            public float Health;
            public float Stamina;
            public float Eitr;
            public ItemDrop.ItemData ItemClone;
        }

        public sealed class PlayerSnapshot
        {
            public long SavedUtcTicks { get; set; }
            public long WorldUid { get; set; }
            public long PlayerId;
            public string PlayerName = string.Empty;
            public Vector3 Position;
            public Quaternion Rotation = Quaternion.identity;
            public float Health;
            public float MaxHealth;
            public float Stamina;
            public float MaxStamina;
            public float Eitr;
            public float MaxEitr;
            public bool WasPvpEnabled { get; set; }
            public bool PvpEnabled
            {
                get => WasPvpEnabled;
                set => WasPvpEnabled = value;
            }
            public bool PublicRefPosition;
            public bool IceShoes;
            public float AirControl = 0.3f;
            public float JumpForce = 10f;
            public float JumpForceForward;
            public float PushForceScale = 1f;
            public float RunSpeed = 7f;
            public float WalkSpeed = 4f;
            public byte[] InventoryData;
            public List<Vector2i> EquippedGridPositions = new List<Vector2i>();
            public Dictionary<ItemDrop.ItemData, float> ItemDurabilitiesByRef = new Dictionary<ItemDrop.ItemData, float>();
            public Dictionary<string, float> ItemDurabilitiesBySlotAndName = new Dictionary<string, float>(StringComparer.Ordinal);
            public List<SavedFoodEntry> Foods = new List<SavedFoodEntry>();
            public List<SavedStatusEffect> StatusEffects = new List<SavedStatusEffect>();
        }

        private static PlayerSnapshot _localSnapshot;
        private static string _activeRecoveryCachePath;
        private static bool _bypassSaveBlock;

        public static bool HasActiveSnapshot { get; private set; }
        public static bool SuppressProfileSave { get; set; }

        internal static bool IsSurvivalDeathShieldActive =>
            DeathrunSurvivalShieldPolicy.ShouldActivateDeathShield(
                DeathrunCombatFirewall.IsMatchActive,
                HasActiveSnapshot,
                SuppressProfileSave);

        /// <summary>
        /// Clears survival weather debuffs ("Wet", "Cold", "Freezing") quietly on round start/spawn.
        /// Pre-match status effects and Foods are preserved in the active snapshot and restored on match end.
        /// </summary>
        public static void ClearWeatherDebuffs(Player player)
        {
            if (player == null)
            {
                return;
            }

            SEMan seman = player.GetSEMan();
            if (seman == null)
            {
                return;
            }

            seman.RemoveStatusEffect(WetStatusEffectHash, quiet: true);
            seman.RemoveStatusEffect(ColdStatusEffectHash, quiet: true);
            seman.RemoveStatusEffect(FreezingStatusEffectHash, quiet: true);
        }

        /// <summary>
        /// Quietly removes "Freezing" and "Cold" status effects during active match ticks
        /// so Mountain/night temperatures never spam "You are freezing!" or drain HP.
        /// </summary>
        public static void ClearThermalDebuffs(Player player)
        {
            if (player == null)
            {
                return;
            }

            SEMan seman = player.GetSEMan();
            if (seman == null)
            {
                return;
            }

            if (seman.HaveStatusEffect(FreezingStatusEffectHash))
            {
                seman.RemoveStatusEffect(FreezingStatusEffectHash, quiet: true);
            }

            if (seman.HaveStatusEffect(ColdStatusEffectHash))
            {
                seman.RemoveStatusEffect(ColdStatusEffectHash, quiet: true);
            }
        }

        internal static bool HasSavedInventory =>
            _localSnapshot != null &&
            _localSnapshot.InventoryData != null &&
            _localSnapshot.InventoryData.Length > 0;

        private static string SnapshotDirectoryPath =>
            Path.Combine(BepInEx.Paths.ConfigPath, "ValheimDeathrun", "Snapshots");

        internal static string BuildSafeSnapshotKey(string playerName, long playerId)
        {
            string raw = playerName ?? string.Empty;
            var chars = new char[Math.Min(raw.Length, 32)];
            int len = 0;
            for (int i = 0; i < raw.Length && len < chars.Length; i++)
            {
                char c = raw[i];
                if ((c >= 'a' && c <= 'z') ||
                    (c >= 'A' && c <= 'Z') ||
                    (c >= '0' && c <= '9') ||
                    c == '-' ||
                    c == '_')
                {
                    chars[len++] = c;
                }
                else
                {
                    chars[len++] = '_';
                }
            }

            string sanitized = new string(chars, 0, len).Trim('_');
            if (string.IsNullOrEmpty(sanitized))
            {
                sanitized = "viking";
            }

            return playerId != 0L
                ? sanitized + "_" + playerId.ToString(CultureInfo.InvariantCulture)
                : sanitized;
        }

        private static string GetSnapshotFilePath(string playerName, long playerId)
        {
            string safeKey = BuildSafeSnapshotKey(playerName, playerId);
            return Path.Combine(SnapshotDirectoryPath, safeKey + ".snapshot.json");
        }

        public static void CaptureLocalSnapshot(Player player)
        {
            if (player == null || _localSnapshot != null)
            {
                return;
            }

            bool publicRefPos = ZNet.instance != null && ZNet.instance.IsReferencePositionPublic();

            var snap = new PlayerSnapshot
            {
                SavedUtcTicks = DateTime.UtcNow.Ticks,
                WorldUid = ZNet.instance != null ? ZNet.instance.GetWorldUID() : 0L,
                PlayerId = player.GetPlayerID(),
                PlayerName = player.GetPlayerName() ?? string.Empty,
                Position = player.transform.position,
                Rotation = player.transform.rotation,
                Health = player.GetHealth(),
                MaxHealth = player.GetMaxHealth(),
                Stamina = player.GetStamina(),
                MaxStamina = player.GetMaxStamina(),
                Eitr = player.GetEitr(),
                MaxEitr = player.GetMaxEitr(),
                WasPvpEnabled = player.IsPVPEnabled(),
                PublicRefPosition = publicRefPos,
                IceShoes = player.m_iceShoes,
                AirControl = player.m_airControl,
                JumpForce = player.m_jumpForce,
                JumpForceForward = player.m_jumpForceForward,
                PushForceScale = Character.m_pushForceScale,
                RunSpeed = player.m_runSpeed,
                WalkSpeed = player.m_speed
            };

            if (ZNet.instance != null)
            {
                ZNet.instance.SetPublicReferencePosition(false);
            }

            Inventory inv = player.GetInventory();
            if (inv != null)
            {
                var invPkg = new ZPackage();
                inv.Save(invPkg);
                snap.InventoryData = invPkg.GetArray();

                List<ItemDrop.ItemData> items = inv.GetAllItems();
                if (items != null)
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        ItemDrop.ItemData item = items[i];
                        if (item == null)
                        {
                            continue;
                        }

                        snap.ItemDurabilitiesByRef[item] = item.m_durability;
                        snap.ItemDurabilitiesBySlotAndName[BuildItemFallbackKey(item)] = item.m_durability;
                        if (item.m_equipped || player.IsItemEquiped(item))
                        {
                            snap.EquippedGridPositions.Add(item.m_gridPos);
                        }
                    }
                }
            }

            List<Player.Food> foods = player.GetFoods();
            if (foods != null)
            {
                for (int i = 0; i < foods.Count; i++)
                {
                    Player.Food f = foods[i];
                    if (f == null || f.m_time <= 0.1f)
                    {
                        continue;
                    }

                    snap.Foods.Add(new SavedFoodEntry
                    {
                        Name = f.m_name ?? string.Empty,
                        RemainingTime = f.m_time,
                        Health = f.m_health,
                        Stamina = f.m_stamina,
                        Eitr = f.m_eitr,
                        ItemClone = f.m_item != null ? f.m_item.Clone() : null
                    });
                }
            }

            SEMan seman = player.GetSEMan();
            if (seman != null)
            {
                List<StatusEffect> effects = seman.GetStatusEffects();
                if (effects != null)
                {
                    for (int i = 0; i < effects.Count; i++)
                    {
                        StatusEffect se = effects[i];
                        if (se == null)
                        {
                            continue;
                        }

                        int nameHash = se.NameHash();
                        if (nameHash == 0 || se.m_ttl <= 0f)
                        {
                            continue;
                        }

                        float remaining = se.m_ttl - se.m_time;
                        if (remaining > 0.1f)
                        {
                            snap.StatusEffects.Add(new SavedStatusEffect
                            {
                                NameHash = nameHash,
                                RemainingTime = remaining
                            });
                        }
                    }
                }

                seman.RemoveAllStatusEffects(true);
            }

            // Unequip survival gear so cape/armor/trinket passives cannot leak into Deathrun rounds.
            player.UnequipAllItems();
            if (seman != null)
            {
                seman.RemoveAllStatusEffects(true);
            }

            player.UpdateEquipmentStatusEffects();
            ClearWeatherDebuffs(player);

            _localSnapshot = snap;
            HasActiveSnapshot = true;
            SuppressProfileSave = true;
            TryWriteRecoveryCache(snap);
        }

        public static void RestoreLocalSnapshot(Player player, bool saveAfterRestore = false)
        {
            if (player == null)
            {
                ClearSnapshotState(deleteFile: true);
                return;
            }

            DeathrunMovementAndGadgets.RestorePhysicsDefaults(player);

            if (_localSnapshot == null)
            {
                SuppressProfileSave = false;
                HasActiveSnapshot = false;
                return;
            }

            PlayerSnapshot snap = _localSnapshot;

            try
            {
                RestorePlayerFromSnapshot(player, snap);
                WarpPlayerImmediate(player, snap.Position, snap.Rotation);
            }
            finally
            {
                ClearSnapshotState(deleteFile: true);
            }

            if (saveAfterRestore && Game.instance != null)
            {
                _bypassSaveBlock = true;
                try
                {
                    Game.instance.SavePlayerProfile(false, false);
                }
                finally
                {
                    _bypassSaveBlock = false;
                }
            }
        }

        public static void RestoreAndSaveOnDisconnect(Player player)
        {
            if (player != null)
            {
                DeathrunMovementAndGadgets.RestorePhysicsDefaults(player);
            }

            if (!HasActiveSnapshot || player == null)
            {
                SuppressProfileSave = false;
                return;
            }

            RestoreLocalSnapshot(player, saveAfterRestore: true);
        }

        public static void TryRecoverCrashSnapshot(Player player)
        {
            if (player == null ||
                player != Player.m_localPlayer ||
                DeathrunCombatFirewall.IsMatchActive ||
                HasActiveSnapshot)
            {
                return;
            }

            long currentWorldUid = ZNet.instance != null ? ZNet.instance.GetWorldUID() : 0L;
            long localPlayerId = player.GetPlayerID();

            try
            {
                string expectedPath = GetSnapshotFilePath(player.GetPlayerName(), localPlayerId);
                string matchedPath = null;
                PlayerSnapshot recovered = null;

                if (File.Exists(expectedPath) &&
                    TryReadMatchingSnapshot(expectedPath, localPlayerId, currentWorldUid, out recovered))
                {
                    matchedPath = expectedPath;
                }
                else if (Directory.Exists(SnapshotDirectoryPath))
                {
                    string[] files = Directory.GetFiles(SnapshotDirectoryPath, "*.snapshot.json");
                    for (int i = 0; i < files.Length; i++)
                    {
                        if (TryReadMatchingSnapshot(files[i], localPlayerId, currentWorldUid, out recovered))
                        {
                            matchedPath = files[i];
                            break;
                        }
                    }
                }

                if (recovered != null)
                {
                    DeathrunMovementAndGadgets.RestorePhysicsDefaults(player);
                    RestorePlayerFromSnapshot(player, recovered);
                    WarpPlayerImmediate(player, recovered.Position, recovered.Rotation);
                    TryDeleteRecoveryCacheFile(matchedPath);
                    Jotunn.Logger.LogInfo(
                        $"[ValheimDeathrun.CharacterSnapshotService] Recovered crash snapshot at {recovered.Position}.");
                    return;
                }
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning(
                    $"[ValheimDeathrun.CharacterSnapshotService] Error inspecting crash snapshot: {ex.Message}");
            }

            // Safety net: if a player logs in marooned above sky arena altitude with no active match, return them home.
            if (player.transform.position.y >= SkyArenaMinAltitudeY)
            {
                DeathrunMovementAndGadgets.RestorePhysicsDefaults(player);
                Vector3 safePos = ResolveSafeGroundPosition();
                WarpPlayerImmediate(player, safePos, Quaternion.identity);
                Jotunn.Logger.LogWarning(
                    $"[ValheimDeathrun.CharacterSnapshotService] Player spawned above Y={SkyArenaMinAltitudeY} outside a match; warped safely to {safePos}.");
            }
        }

        public static bool IsSnapshotStale(long savedUtcTicks, long nowUtcTicks)
        {
            return savedUtcTicks > 0L && (nowUtcTicks - savedUtcTicks) > MaxRecoverySnapshotAgeTicks;
        }

        public static bool IsWorldUidCompatible(long snapshotWorldUid, long currentWorldUid)
        {
            return snapshotWorldUid == 0L || currentWorldUid == 0L || snapshotWorldUid == currentWorldUid;
        }

        private static bool TryReadMatchingSnapshot(
            string path,
            long expectedPlayerId,
            long currentWorldUid,
            out PlayerSnapshot parsed)
        {
            parsed = null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return false;
            }

            string raw = File.ReadAllText(path);
            if (!TryDeserializeRecoverySnapshotFromJson(raw, out PlayerSnapshot candidate))
            {
                TryArchiveOrDeleteStaleSnapshotFile(path);
                return false;
            }

            if (IsSnapshotStale(candidate.SavedUtcTicks, DateTime.UtcNow.Ticks))
            {
                TryArchiveOrDeleteStaleSnapshotFile(path);
                Jotunn.Logger.LogWarning(
                    $"[ValheimDeathrun.CharacterSnapshotService] Ignored and archived stale (>24h) crash snapshot '{path}' to protect survival gear.");
                return false;
            }

            if (candidate.PlayerId != expectedPlayerId)
            {
                return false;
            }

            if (!IsWorldUidCompatible(candidate.WorldUid, currentWorldUid))
            {
                Jotunn.Logger.LogWarning(
                    $"[ValheimDeathrun.CharacterSnapshotService] Skipped crash snapshot for WorldUid={candidate.WorldUid} (current WorldUid={currentWorldUid}).");
                return false;
            }

            parsed = candidate;
            return true;
        }

        private static void RestorePlayerFromSnapshot(Player player, PlayerSnapshot snap)
        {
            if (player == null || snap == null)
            {
                return;
            }

            if (player.IsAttached())
            {
                player.AttachStop();
            }

            player.StopDoodadControl();

            // Always guarantee ice shoes off and original movement baselines restored.
            player.m_iceShoes = false;
            player.m_airControl = snap.AirControl > 0f ? snap.AirControl : 0.3f;
            if (snap.JumpForce > 0f)
            {
                player.m_jumpForce = snap.JumpForce;
            }

            player.m_jumpForceForward = snap.JumpForceForward;

            if (snap.RunSpeed > 0f)
            {
                player.m_runSpeed = snap.RunSpeed;
            }

            if (snap.WalkSpeed > 0f)
            {
                player.m_speed = snap.WalkSpeed;
            }

            player.SetPVP(snap.WasPvpEnabled);

            if (ZNet.instance != null)
            {
                ZNet.instance.SetPublicReferencePosition(snap.PublicRefPosition);
            }

            if (snap.MaxHealth > 0f)
            {
                player.SetMaxHealth(snap.MaxHealth);
            }

            if (snap.Health > 0f)
            {
                player.SetHealth(Mathf.Clamp(snap.Health, 1f, Mathf.Max(1f, player.GetMaxHealth())));
            }

            if (snap.MaxStamina > 0f)
            {
                player.SetMaxStamina(snap.MaxStamina, false);
            }

            player.m_stamina = Mathf.Clamp(snap.Stamina, 0f, Mathf.Max(0f, player.GetMaxStamina()));

            player.SetMaxEitr(Mathf.Max(0f, snap.MaxEitr), false);
            player.m_eitr = Mathf.Clamp(snap.Eitr, 0f, Mathf.Max(0f, player.GetMaxEitr()));

            SEMan seman = player.GetSEMan();
            if (seman != null)
            {
                seman.RemoveAllStatusEffects(true);
            }

            RestoreInventoryFromSnapshot(player, snap);

            if (snap.Foods != null && snap.Foods.Count > 0 && player.m_foods != null)
            {
                player.m_foods.Clear();
                for (int i = 0; i < snap.Foods.Count; i++)
                {
                    SavedFoodEntry savedFood = snap.Foods[i];
                    if (savedFood.ItemClone == null || savedFood.RemainingTime <= 0.1f)
                    {
                        continue;
                    }

                    player.m_foods.Add(new Player.Food
                    {
                        m_name = savedFood.Name,
                        m_item = savedFood.ItemClone,
                        m_time = savedFood.RemainingTime,
                        m_health = savedFood.Health,
                        m_stamina = savedFood.Stamina,
                        m_eitr = savedFood.Eitr
                    });
                }
            }

            if (seman != null && snap.StatusEffects != null)
            {
                for (int i = 0; i < snap.StatusEffects.Count; i++)
                {
                    SavedStatusEffect saved = snap.StatusEffects[i];
                    if (saved.NameHash == 0 || saved.RemainingTime <= 0f)
                    {
                        continue;
                    }

                    StatusEffect restored = seman.AddStatusEffect(
                        saved.NameHash,
                        resetTime: false,
                        itemLevel: 0,
                        skillLevel: 0f,
                        variant: 0);
                    if (restored != null && restored.m_ttl > 0f)
                    {
                        restored.m_time = Mathf.Clamp(restored.m_ttl - saved.RemainingTime, 0f, restored.m_ttl);
                    }
                }
            }

            player.UpdateEquipmentStatusEffects();
        }

        private static void RestoreInventoryFromSnapshot(Player player, PlayerSnapshot snap)
        {
            if (player == null || snap == null)
            {
                return;
            }

            DeathrunMovementAndGadgets.StripTemporaryLoadout(player);

            Inventory inv = player.GetInventory();
            if (inv != null)
            {
                if (snap.InventoryData != null && snap.InventoryData.Length > 0)
                {
                    player.UnequipAllItems();
                    inv.Load(new ZPackage(snap.InventoryData));

                    if (snap.EquippedGridPositions != null && snap.EquippedGridPositions.Count > 0)
                    {
                        for (int i = 0; i < snap.EquippedGridPositions.Count; i++)
                        {
                            Vector2i pos = snap.EquippedGridPositions[i];
                            ItemDrop.ItemData item = inv.GetItemAt(pos.x, pos.y);
                            if (item != null && !player.IsItemEquiped(item))
                            {
                                player.EquipItem(item, false);
                            }
                        }
                    }
                    else
                    {
                        player.EquipInventoryItems();
                    }
                }

                if ((snap.ItemDurabilitiesByRef != null && snap.ItemDurabilitiesByRef.Count > 0) ||
                    (snap.ItemDurabilitiesBySlotAndName != null && snap.ItemDurabilitiesBySlotAndName.Count > 0))
                {
                    List<ItemDrop.ItemData> items = inv.GetAllItems();
                    if (items != null)
                    {
                        for (int i = 0; i < items.Count; i++)
                        {
                            ItemDrop.ItemData item = items[i];
                            if (item == null)
                            {
                                continue;
                            }

                            if (snap.ItemDurabilitiesByRef != null &&
                                snap.ItemDurabilitiesByRef.TryGetValue(item, out float origDurability))
                            {
                                item.m_durability = origDurability;
                            }
                            else if (snap.ItemDurabilitiesBySlotAndName != null &&
                                     snap.ItemDurabilitiesBySlotAndName.TryGetValue(BuildItemFallbackKey(item), out float fallbackDurability))
                            {
                                item.m_durability = fallbackDurability;
                            }
                        }
                    }
                }
            }

            DeathrunMovementAndGadgets.StripTemporaryLoadout(player);
        }

        internal static void WarpPlayerImmediate(Player player, Vector3 pos, Quaternion rot)
        {
            if (player == null)
            {
                return;
            }

            player.InvalidateCachedLiquidDepth();

            if (player.IsAttached())
            {
                player.AttachStop();
            }

            player.StopDoodadControl();

            player.m_teleporting = false;
            player.m_teleportTimer = 0f;
            player.m_teleportCooldown = 10f;
            player.m_maxAirAltitude = pos.y;

            player.transform.SetPositionAndRotation(pos, rot);
            if (player.m_body != null)
            {
                player.m_body.position = pos;
                player.m_body.rotation = rot;
                if (!player.m_body.isKinematic)
                {
                    player.m_body.linearVelocity = Vector3.zero;
                    player.m_body.angularVelocity = Vector3.zero;
                }
            }

            Physics.SyncTransforms();
            player.m_nview?.GetZDO()?.SetPosition(pos);

            if (player == Player.m_localPlayer && ZNet.instance != null)
            {
                ZNet.instance.SetReferencePosition(pos);
            }
        }

        private static Vector3 ResolveSafeGroundPosition()
        {
            PlayerProfile profile = Game.instance != null ? Game.instance.GetPlayerProfile() : null;
            if (profile != null)
            {
                Vector3 homePoint = profile.GetHomePoint();
                if (homePoint.sqrMagnitude > 0.01f &&
                    homePoint.y < SkyArenaMinAltitudeY &&
                    !float.IsNaN(homePoint.x) &&
                    !float.IsNaN(homePoint.y) &&
                    !float.IsNaN(homePoint.z))
                {
                    return homePoint + Vector3.up * 0.5f;
                }
            }

            float groundY = 35f;
            if (ZoneSystem.instance != null)
            {
                if (ZoneSystem.instance.GetGroundHeight(Vector3.zero, out float sampledY))
                {
                    groundY = sampledY;
                }
                else
                {
                    groundY = ZoneSystem.instance.GetGroundHeight(Vector3.zero);
                }
            }

            return new Vector3(0f, groundY + 1.5f, 0f);
        }

        private static void ClearSnapshotState(bool deleteFile)
        {
            string cachedPath = _activeRecoveryCachePath;
            PlayerSnapshot prev = _localSnapshot;
            _localSnapshot = null;
            _activeRecoveryCachePath = null;
            HasActiveSnapshot = false;
            SuppressProfileSave = false;

            if (!deleteFile)
            {
                return;
            }

            if (!string.IsNullOrEmpty(cachedPath))
            {
                TryDeleteRecoveryCacheFile(cachedPath);
            }
            else if (prev != null)
            {
                TryDeleteRecoveryCacheFile(GetSnapshotFilePath(prev.PlayerName, prev.PlayerId));
            }
        }

        private static string BuildItemFallbackKey(ItemDrop.ItemData item)
        {
            int slotKey = (item.m_gridPos.y << 16) | (item.m_gridPos.x & 0xFFFF);
            string sharedName = item.m_shared != null ? (item.m_shared.m_name ?? string.Empty) : string.Empty;
            return slotKey.ToString(CultureInfo.InvariantCulture) + "|" + sharedName;
        }

        internal static string SerializeRecoverySnapshotToJson(PlayerSnapshot snap)
        {
            if (snap == null)
            {
                return string.Empty;
            }

            string invBase64 = snap.InventoryData != null && snap.InventoryData.Length > 0
                ? Convert.ToBase64String(snap.InventoryData)
                : string.Empty;
            string escapedName = EscapeJsonString(snap.PlayerName ?? string.Empty);

            return string.Format(
                CultureInfo.InvariantCulture,
                "{{\"savedUtcTicks\":{0},\"worldUid\":{1},\"playerId\":{2},\"playerName\":\"{3}\",\"x\":{4:F3},\"y\":{5:F3},\"z\":{6:F3},\"qx\":{7:F5},\"qy\":{8:F5},\"qz\":{9:F5},\"qw\":{10:F5},\"hp\":{11:F2},\"maxHp\":{12:F2},\"stam\":{13:F2},\"maxStam\":{14:F2},\"eitr\":{15:F2},\"maxEitr\":{16:F2},\"wasPvpEnabled\":{17},\"pvp\":{17},\"publicRefPos\":{18},\"airControl\":{19:F3},\"jumpForce\":{20:F3},\"jumpForceForward\":{21:F3},\"pushForceScale\":{22:F3},\"runSpeed\":{23:F3},\"walkSpeed\":{24:F3},\"inventoryBase64\":\"{25}\"}}",
                snap.SavedUtcTicks,
                snap.WorldUid,
                snap.PlayerId,
                escapedName,
                snap.Position.x,
                snap.Position.y,
                snap.Position.z,
                snap.Rotation.x,
                snap.Rotation.y,
                snap.Rotation.z,
                snap.Rotation.w,
                snap.Health,
                snap.MaxHealth,
                snap.Stamina,
                snap.MaxStamina,
                snap.Eitr,
                snap.MaxEitr,
                snap.WasPvpEnabled ? "true" : "false",
                snap.PublicRefPosition ? "true" : "false",
                snap.AirControl,
                snap.JumpForce,
                snap.JumpForceForward,
                snap.PushForceScale,
                snap.RunSpeed,
                snap.WalkSpeed,
                invBase64);
        }

        internal static bool TryDeserializeRecoverySnapshotFromJson(string json, out PlayerSnapshot snap)
        {
            snap = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            if (!TryExtractJsonLong(json, "playerId", out long playerId) ||
                !TryExtractJsonFloat(json, "x", out float x) ||
                !TryExtractJsonFloat(json, "y", out float y) ||
                !TryExtractJsonFloat(json, "z", out float z))
            {
                return false;
            }

            TryExtractJsonLong(json, "savedUtcTicks", out long savedUtcTicks);
            TryExtractJsonLong(json, "worldUid", out long worldUid);
            TryExtractJsonString(json, "playerName", out string rawName);
            TryExtractJsonFloat(json, "qx", out float qx);
            TryExtractJsonFloat(json, "qy", out float qy);
            TryExtractJsonFloat(json, "qz", out float qz);
            if (!TryExtractJsonFloat(json, "qw", out float qw))
            {
                qw = 1f;
            }

            Quaternion rot = new Quaternion(qx, qy, qz, qw);
            if (rot.x == 0f && rot.y == 0f && rot.z == 0f && rot.w == 0f)
            {
                rot = Quaternion.identity;
            }

            TryExtractJsonFloat(json, "hp", out float hp);
            TryExtractJsonFloat(json, "maxHp", out float maxHp);
            TryExtractJsonFloat(json, "stam", out float stam);
            TryExtractJsonFloat(json, "maxStam", out float maxStam);
            TryExtractJsonFloat(json, "eitr", out float eitr);
            TryExtractJsonFloat(json, "maxEitr", out float maxEitr);
            bool wasPvpEnabled;
            if (!TryExtractJsonBool(json, "wasPvpEnabled", out wasPvpEnabled))
            {
                TryExtractJsonBool(json, "pvp", out wasPvpEnabled);
            }

            TryExtractJsonBool(json, "publicRefPos", out bool publicRefPos);

            if (!TryExtractJsonFloat(json, "airControl", out float airControl) || airControl <= 0f)
            {
                airControl = 0.3f;
            }

            if (!TryExtractJsonFloat(json, "jumpForce", out float jumpForce) || jumpForce <= 0f)
            {
                jumpForce = 10f;
            }

            TryExtractJsonFloat(json, "jumpForceForward", out float jumpForceForward);
            if (!TryExtractJsonFloat(json, "pushForceScale", out float pushForceScale) || pushForceScale <= 0f)
            {
                pushForceScale = 1f;
            }

            if (!TryExtractJsonFloat(json, "runSpeed", out float runSpeed) || runSpeed <= 0f)
            {
                runSpeed = 7f;
            }

            if (!TryExtractJsonFloat(json, "walkSpeed", out float walkSpeed) || walkSpeed <= 0f)
            {
                walkSpeed = 4f;
            }

            byte[] inventoryData = null;
            if (TryExtractJsonString(json, "inventoryBase64", out string invBase64) &&
                !string.IsNullOrEmpty(invBase64))
            {
                try
                {
                    inventoryData = Convert.FromBase64String(invBase64);
                }
                catch (FormatException)
                {
                    inventoryData = null;
                }
            }

            snap = new PlayerSnapshot
            {
                SavedUtcTicks = savedUtcTicks,
                WorldUid = worldUid,
                PlayerId = playerId,
                PlayerName = UnescapeJsonString(rawName ?? string.Empty),
                Position = new Vector3(x, y, z),
                Rotation = rot,
                Health = hp,
                MaxHealth = maxHp,
                Stamina = stam,
                MaxStamina = maxStam,
                Eitr = eitr,
                MaxEitr = maxEitr,
                WasPvpEnabled = wasPvpEnabled,
                PublicRefPosition = publicRefPos,
                IceShoes = false,
                AirControl = airControl,
                JumpForce = jumpForce,
                JumpForceForward = jumpForceForward,
                PushForceScale = pushForceScale,
                RunSpeed = runSpeed,
                WalkSpeed = walkSpeed,
                InventoryData = inventoryData
            };

            return true;
        }

        private static void TryWriteRecoveryCache(PlayerSnapshot snap)
        {
            try
            {
                string path = GetSnapshotFilePath(snap.PlayerName, snap.PlayerId);
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json = SerializeRecoverySnapshotToJson(snap);
                string tmpPath = path + ".tmp";
                File.WriteAllText(tmpPath, json);

                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                File.Move(tmpPath, path);
                _activeRecoveryCachePath = path;
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning(
                    $"[ValheimDeathrun.CharacterSnapshotService] Unable to write crash snapshot: {ex.Message}");
            }
        }

        private static void TryArchiveOrDeleteStaleSnapshotFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return;
            }

            try
            {
                string stalePath = path + ".stale";
                if (File.Exists(stalePath))
                {
                    File.Delete(stalePath);
                }

                File.Move(path, stalePath);
            }
            catch
            {
                TryDeleteRecoveryCacheFile(path);
            }
        }

        private static void TryDeleteRecoveryCacheFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }

                string tmpPath = !string.IsNullOrEmpty(path) ? path + ".tmp" : null;
                if (!string.IsNullOrEmpty(tmpPath) && File.Exists(tmpPath))
                {
                    File.Delete(tmpPath);
                }
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning(
                    $"[ValheimDeathrun.CharacterSnapshotService] Unable to delete crash snapshot: {ex.Message}");
            }
        }

        private static string EscapeJsonString(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", " ")
                .Replace("\n", " ");
        }

        private static string UnescapeJsonString(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value
                .Replace("\\\"", "\"")
                .Replace("\\\\", "\\");
        }

        private static bool TryExtractJsonString(string json, string key, out string value)
        {
            value = string.Empty;
            System.Text.RegularExpressions.Match m = Regex.Match(json, $"\"{key}\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
            if (!m.Success)
            {
                return false;
            }

            value = m.Groups[1].Value;
            return true;
        }

        private static bool TryExtractJsonLong(string json, string key, out long value)
        {
            value = 0L;
            System.Text.RegularExpressions.Match m = Regex.Match(json, $"\"{key}\"\\s*:\\s*(-?\\d+)");
            return m.Success && long.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryExtractJsonFloat(string json, string key, out float value)
        {
            value = 0f;
            System.Text.RegularExpressions.Match m = Regex.Match(json, $"\"{key}\"\\s*:\\s*(-?\\d+(?:\\.\\d+)?(?:[eE][+-]?\\d+)?)");
            return m.Success &&
                   float.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                   !float.IsNaN(value) &&
                   !float.IsInfinity(value);
        }

        private static bool TryExtractJsonBool(string json, string key, out bool value)
        {
            value = false;
            System.Text.RegularExpressions.Match m = Regex.Match(json, $"\"{key}\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
            return m.Success && bool.TryParse(m.Groups[1].Value, out value);
        }

        // -----------------------------------------------------------------
        // Harmony Save / Skill Loss / Tombstone Firewall & Disconnect Hooks
        // -----------------------------------------------------------------

        [HarmonyPatch(typeof(Game), nameof(Game.SavePlayerProfile), new[] { typeof(bool), typeof(bool) })]
        private static class GameSavePlayerProfilePatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                if (!_bypassSaveBlock && (SuppressProfileSave || HasActiveSnapshot))
                {
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(PlayerProfile), nameof(PlayerProfile.SavePlayerData), new[] { typeof(Player) })]
        private static class PlayerProfileSavePlayerDataPatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                if (!_bypassSaveBlock && (SuppressProfileSave || HasActiveSnapshot))
                {
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(
            typeof(Minimap),
            nameof(Minimap.AddPin),
            new[]
            {
                typeof(Vector3),
                typeof(Minimap.PinType),
                typeof(string),
                typeof(bool),
                typeof(bool),
                typeof(long),
                typeof(PlatformUserID)
            })]
        private static class MinimapAddPinDeathShieldPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Minimap.PinType type, ref Minimap.PinData __result)
            {
                if (DeathrunSurvivalShieldPolicy.ShouldBlockMinimapDeathPin(
                        IsSurvivalDeathShieldActive,
                        type == Minimap.PinType.Death))
                {
                    __result = null;
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(PlayerProfile), nameof(PlayerProfile.SetDeathPoint), new[] { typeof(Vector3) })]
        private static class PlayerProfileSetDeathPointPatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                return !IsSurvivalDeathShieldActive;
            }
        }

        [HarmonyPatch(typeof(Skills), nameof(Skills.OnDeath), new Type[0])]
        private static class SkillsOnDeathPatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                return !IsSurvivalDeathShieldActive;
            }
        }

        [HarmonyPatch(typeof(Skills), nameof(Skills.Clear), new Type[0])]
        private static class SkillsClearPatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                return !IsSurvivalDeathShieldActive;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.CreateTombStone), new Type[0])]
        private static class PlayerCreateTombStonePatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                return !IsSurvivalDeathShieldActive;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.OnSpawned), new[] { typeof(bool) })]
        private static class PlayerOnSpawnedRecoveryPatch
        {
            [HarmonyPostfix]
            private static void Postfix(Player __instance)
            {
                if (__instance != null &&
                    __instance == Player.m_localPlayer &&
                    (DeathrunCombatFirewall.IsMatchActive || HasActiveSnapshot))
                {
                    ClearWeatherDebuffs(__instance);
                }

                TryRecoverCrashSnapshot(__instance);
            }
        }

        [HarmonyPatch(typeof(Game), nameof(Game.Logout))]
        private static class GameLogoutRecoveryPatch
        {
            private static bool _didBypassSaveBlock;

            [HarmonyPrefix]
            private static void Prefix()
            {
                _didBypassSaveBlock = false;
                Player local = Player.m_localPlayer;
                if (local != null && HasActiveSnapshot)
                {
                    RestoreAndSaveOnDisconnect(local);
                    _bypassSaveBlock = true;
                    _didBypassSaveBlock = true;
                }
            }

            [HarmonyFinalizer]
            private static void Finalizer()
            {
                if (_didBypassSaveBlock)
                {
                    _bypassSaveBlock = false;
                    _didBypassSaveBlock = false;
                }
            }
        }

        [HarmonyPatch(typeof(Game), nameof(Game.Shutdown), new[] { typeof(bool) })]
        private static class GameShutdownRecoveryPatch
        {
            private static bool _didBypassSaveBlock;

            [HarmonyPrefix]
            private static void Prefix()
            {
                _didBypassSaveBlock = false;
                Player local = Player.m_localPlayer;
                if (local != null && HasActiveSnapshot)
                {
                    RestoreAndSaveOnDisconnect(local);
                    _bypassSaveBlock = true;
                    _didBypassSaveBlock = true;
                }
            }

            [HarmonyFinalizer]
            private static void Finalizer()
            {
                if (_didBypassSaveBlock)
                {
                    _bypassSaveBlock = false;
                    _didBypassSaveBlock = false;
                }
            }
        }
    }
}
