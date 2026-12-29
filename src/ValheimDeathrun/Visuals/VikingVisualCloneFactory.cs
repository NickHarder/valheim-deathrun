#nullable disable
using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Visuals
{
    /// <summary>
    /// Zero-ZDO Valheim 1.0 skinned Viking visual clone factory for ValheimDeathrun AI 2.0 bots
    /// (AI Loki, AI Runner bots, AI Derby Skaters, and Solo DraugrSiege Einherjar Hearth-Guards).
    /// Uses verified Valheim 1.0 <see cref="VisEquipment"/> int-hash setters, inactive staging +
    /// <see cref="ZNetView.m_forceDisableInit"/>, dependency-ordered component stripping, and
    /// <c>animator.fireEvents = false</c>. Never uses <c>Queue&lt;T&gt;</c> or <c>ZNet.IsDedicated()</c>.
    /// </summary>
    public static class VikingVisualCloneFactory
    {
        public const byte ActionFlagJumping = 1 << 0;
        public const byte ActionFlagAttacking = 1 << 1;
        public const byte ActionFlagGrappling = 1 << 2;
        public const byte ActionFlagRepairing = 1 << 3;
        public const byte ActionFlagEmoteLaugh = 1 << 4;
        public const byte ActionFlagEmoteChallenge = 1 << 5;
        public const byte ActionFlagBombThrow = 1 << 6;

        private static readonly int HashForwardSpeed = Animator.StringToHash("forward_speed");
        private static readonly int HashSidewaySpeed = Animator.StringToHash("sideway_speed");
        private static readonly int HashTurnSpeed = Animator.StringToHash("turn_speed");
        private static readonly int HashOnGround = Animator.StringToHash("onground");
        private static readonly int HashInWater = Animator.StringToHash("inWater");
        private static readonly int HashCrouching = Animator.StringToHash("crouching");
        private static readonly int HashBowFire = Animator.StringToHash("bow_fire");
        private static readonly int HashSwingLongsword = Animator.StringToHash("swing_longsword");
        private static readonly int HashKnifeStab = Animator.StringToHash("knife_stab");
        private static readonly int HashThrow = Animator.StringToHash("throw");
        private static readonly int HashEmoteLaugh = Animator.StringToHash("emote_laugh");
        private static readonly int HashEmoteChallenge = Animator.StringToHash("emote_challenge");
        private static readonly int HashEmoteCheer = Animator.StringToHash("emote_cheer");
        private static readonly int HashEmoteStop = Animator.StringToHash("emote_stop");

        private static readonly Color[] RoleFallbackColors =
        {
            new Color(0.55f, 0.58f, 0.64f, 1f), // 0 = None
            new Color(0.24f, 0.78f, 0.96f, 1f), // 1 = Runner
            new Color(0.88f, 0.22f, 0.20f, 1f), // 2 = Loki
            new Color(0.65f, 0.65f, 0.70f, 1f), // 3 = Spectator
            new Color(0.92f, 0.74f, 0.22f, 1f), // 4 = Survivor / Einherjar
            new Color(0.32f, 0.66f, 0.34f, 1f), // 5 = Undead
            new Color(0.26f, 0.86f, 0.48f, 1f)  // 6 = DerbySkater
        };

        private static readonly Vector3[] HairPalette =
        {
            new Vector3(0.82f, 0.68f, 0.38f),
            new Vector3(0.62f, 0.25f, 0.14f),
            new Vector3(0.32f, 0.22f, 0.15f),
            new Vector3(0.72f, 0.72f, 0.76f)
        };

        private static readonly int HashBowHuntsman = "BowHuntsman".GetStableHashCode();
        private static readonly int HashBowDraugrFang = "BowDraugrFang".GetStableHashCode();
        private static readonly int HashCrossbowArbalest = "CrossbowArbalest".GetStableHashCode();
        private static readonly int HashKnifeSilver = "KnifeSilver".GetStableHashCode();

        private static readonly List<Component> SharedComponents = new List<Component>(128);
        private static readonly List<Component> Stage1Gameplay = new List<Component>(24);
        private static readonly List<Component> Stage2Bridges = new List<Component>(24);
        private static readonly List<Component> Stage3NetView = new List<Component>(8);
        private static readonly List<Component> Stage4Physics = new List<Component>(32);

        private static readonly List<VikingVisualProxy> ActiveProxies = new List<VikingVisualProxy>(24);
        private static readonly List<Material> FallbackMaterials = new List<Material>(16);

        private static GameObject _stagingHolder;

        /// <summary>
        /// Live client-side visual proxy for a single AI Viking bot (real skinned Player mesh with
        /// <see cref="VisEquipment"/> + <see cref="Animator"/>, or lightweight procedural fallback).
        /// </summary>
        public sealed class VikingVisualProxy
        {
            public GameObject Root { get; internal set; }
            public Animator Animator { get; internal set; }
            public VisEquipment VisEquipment { get; internal set; }
            public Transform FallbackArmPivot { get; internal set; }
            public bool IsRealPlayerMesh { get; internal set; }
            public byte RoleId { get; internal set; }
            public int BotId { get; internal set; }
            public string DisplayName { get; internal set; } = string.Empty;

            internal HashSet<int> ValidAnimatorParams;

            private int _weaponHash;
            private int _chestHash;
            private int _legHash;
            private int _helmetHash;
            private int _capeHash;
            private int _shieldHash;
            private int _hairHash;
            private int _beardHash;
            private bool _equipmentApplied;

            private bool _hasPose;
            private Vector3 _smoothedPos;
            private float _smoothedYaw;
            private float _animPhase;
            private float _actionCooldown;
            private float _repairSwingTimer;
            private float _emoteCooldown;
            private byte _prevActionFlags;

            public void ApplyPose(
                Vector3 pos,
                float yawDeg,
                float speed,
                byte actionFlags,
                float dt)
            {
                if (Root == null || GUIManager.IsHeadless())
                {
                    return;
                }

                float safeDt = dt > 0f && !float.IsNaN(dt) && !float.IsInfinity(dt)
                    ? Mathf.Min(dt, 0.25f)
                    : 0.016f;

                if (float.IsNaN(pos.x) || float.IsNaN(pos.y) || float.IsNaN(pos.z))
                {
                    return;
                }

                float prevYaw = _smoothedYaw;
                if (!_hasPose || (pos - _smoothedPos).sqrMagnitude > 225f)
                {
                    _smoothedPos = pos;
                    _smoothedYaw = yawDeg;
                    prevYaw = yawDeg;
                    _hasPose = true;
                }
                else
                {
                    float blend = Mathf.Clamp01(safeDt * 14f);
                    _smoothedPos = Vector3.Lerp(_smoothedPos, pos, blend);
                    _smoothedYaw = Mathf.LerpAngle(_smoothedYaw, yawDeg, blend);
                }

                float yawDeltaRad = Mathf.DeltaAngle(prevYaw, _smoothedYaw) * Mathf.Deg2Rad;
                float turnSpeed = safeDt > 0.0001f ? Mathf.Clamp(yawDeltaRad / safeDt, -4f, 4f) : 0f;

                bool jumping = (actionFlags & ActionFlagJumping) != 0;
                bool attacking = (actionFlags & ActionFlagAttacking) != 0;
                bool grappling = (actionFlags & ActionFlagGrappling) != 0;
                bool repairing = (actionFlags & ActionFlagRepairing) != 0;
                bool emoteLaugh = (actionFlags & ActionFlagEmoteLaugh) != 0;
                bool emoteChallenge = (actionFlags & ActionFlagEmoteChallenge) != 0;
                bool bombThrow = (actionFlags & ActionFlagBombThrow) != 0;

                bool wasAttacking = (_prevActionFlags & ActionFlagAttacking) != 0;
                bool wasBombThrow = (_prevActionFlags & ActionFlagBombThrow) != 0;
                bool wasLaugh = (_prevActionFlags & ActionFlagEmoteLaugh) != 0;
                bool wasChallenge = (_prevActionFlags & ActionFlagEmoteChallenge) != 0;

                _animPhase += safeDt * (grappling ? 4.2f : 3.0f);
                float grapplePitch = grappling ? 16f : 0f;

                Root.transform.position = _smoothedPos;
                Root.transform.rotation = Quaternion.Euler(grapplePitch, _smoothedYaw, 0f);

                if (_actionCooldown > 0f)
                {
                    _actionCooldown = Mathf.Max(0f, _actionCooldown - safeDt);
                }

                if (_emoteCooldown > 0f)
                {
                    _emoteCooldown = Mathf.Max(0f, _emoteCooldown - safeDt);
                }

                if (IsRealPlayerMesh && Animator != null && Animator.isActiveAndEnabled)
                {
                    if (Animator.fireEvents)
                    {
                        Animator.fireEvents = false;
                    }

                    HashSet<int> valid = EnsureAnimatorParams(this);
                    float safeSpeed = float.IsNaN(speed) || float.IsInfinity(speed)
                        ? 0f
                        : Mathf.Clamp(speed, -10f, 10f);

                    if (valid.Contains(HashForwardSpeed))
                    {
                        Animator.SetFloat(HashForwardSpeed, safeSpeed);
                    }

                    if (valid.Contains(HashSidewaySpeed))
                    {
                        Animator.SetFloat(HashSidewaySpeed, 0f);
                    }

                    if (valid.Contains(HashTurnSpeed))
                    {
                        Animator.SetFloat(HashTurnSpeed, turnSpeed);
                    }

                    if (valid.Contains(HashOnGround))
                    {
                        Animator.SetBool(HashOnGround, !jumping && !grappling);
                    }

                    if (valid.Contains(HashInWater))
                    {
                        Animator.SetBool(HashInWater, false);
                    }

                    if (valid.Contains(HashCrouching))
                    {
                        Animator.SetBool(HashCrouching, false);
                    }

                    if (attacking && (!wasAttacking || _actionCooldown <= 0f))
                    {
                        _actionCooldown = 0.55f;
                        int trigger = ResolveAttackTrigger(valid);
                        if (trigger != 0 && valid.Contains(trigger))
                        {
                            Animator.SetTrigger(trigger);
                        }
                    }

                    if (bombThrow && !wasBombThrow)
                    {
                        int throwTrigger = valid.Contains(HashThrow) ? HashThrow : HashSwingLongsword;
                        if (valid.Contains(throwTrigger))
                        {
                            Animator.SetTrigger(throwTrigger);
                        }
                    }

                    if (repairing)
                    {
                        _repairSwingTimer -= safeDt;
                        if (_repairSwingTimer <= 0f)
                        {
                            _repairSwingTimer = 0.65f;
                            if (valid.Contains(HashSwingLongsword))
                            {
                                Animator.SetTrigger(HashSwingLongsword);
                            }
                        }
                    }
                    else
                    {
                        _repairSwingTimer = 0f;
                    }

                    if (emoteLaugh && (!wasLaugh || _emoteCooldown <= 0f))
                    {
                        _emoteCooldown = 1.6f;
                        int laughHash = valid.Contains(HashEmoteLaugh) ? HashEmoteLaugh : HashEmoteCheer;
                        if (valid.Contains(laughHash))
                        {
                            Animator.SetTrigger(laughHash);
                        }
                    }
                    else if (emoteChallenge && (!wasChallenge || _emoteCooldown <= 0f))
                    {
                        _emoteCooldown = 1.6f;
                        int challengeHash = valid.Contains(HashEmoteChallenge) ? HashEmoteChallenge : HashEmoteCheer;
                        if (valid.Contains(challengeHash))
                        {
                            Animator.SetTrigger(challengeHash);
                        }
                    }
                    else if ((wasLaugh || wasChallenge) && !emoteLaugh && !emoteChallenge && safeSpeed > 0.5f)
                    {
                        if (valid.Contains(HashEmoteStop))
                        {
                            Animator.SetTrigger(HashEmoteStop);
                        }
                    }
                }
                else if (FallbackArmPivot != null)
                {
                    if (attacking || repairing || bombThrow)
                    {
                        FallbackArmPivot.localRotation = Quaternion.Euler(-32f + Mathf.Sin(_animPhase * 4.5f) * 16f, 0f, 0f);
                    }
                    else if (emoteLaugh || emoteChallenge)
                    {
                        FallbackArmPivot.localRotation = Quaternion.Euler(-55f + Mathf.Sin(_animPhase * 5.0f) * 18f, 0f, 0f);
                    }
                    else
                    {
                        FallbackArmPivot.localRotation = Quaternion.Euler(-8f + Mathf.Sin(_animPhase * 0.8f) * 4f, 0f, 0f);
                    }
                }

                _prevActionFlags = actionFlags;
            }

            public void ApplyEquipment(
                int weaponHash,
                int chestHash,
                int legHash,
                int helmetHash,
                int capeHash,
                int shieldHash,
                int hairHash,
                int beardHash)
            {
                if (GUIManager.IsHeadless() || VisEquipment == null || Root == null)
                {
                    return;
                }

                if (_equipmentApplied &&
                    _weaponHash == weaponHash &&
                    _chestHash == chestHash &&
                    _legHash == legHash &&
                    _helmetHash == helmetHash &&
                    _capeHash == capeHash &&
                    _shieldHash == shieldHash &&
                    _hairHash == hairHash &&
                    _beardHash == beardHash)
                {
                    return;
                }

                _weaponHash = weaponHash;
                _chestHash = chestHash;
                _legHash = legHash;
                _helmetHash = helmetHash;
                _capeHash = capeHash;
                _shieldHash = shieldHash;
                _hairHash = hairHash;
                _beardHash = beardHash;
                _equipmentApplied = true;

                int shoulderVariant = Math.Abs(BotId + RoleId) % 5;
                int shieldVariant = Math.Abs(BotId) % 4;

                VisEquipment.m_nview = null;
                VisEquipment.m_isPlayer = true;
                VisEquipment.SetChestItem(chestHash);
                VisEquipment.SetLegItem(legHash);
                VisEquipment.SetHelmetItem(helmetHash);
                VisEquipment.SetBeardItem(beardHash);
                VisEquipment.SetHairItem(hairHash);
                VisEquipment.SetShoulderItem(capeHash, shoulderVariant, 1);
                VisEquipment.SetRightItem(weaponHash, 1);
                VisEquipment.SetLeftItem(shieldHash, shieldVariant, 1);
                VisEquipment.UpdateVisuals();
            }

            public void SetActive(bool active)
            {
                if (Root != null && Root.activeSelf != active)
                {
                    Root.SetActive(active);
                }
            }

            public void Dispose()
            {
                if (Root != null)
                {
                    UnityEngine.Object.Destroy(Root);
                    Root = null;
                }

                Animator = null;
                VisEquipment = null;
                FallbackArmPivot = null;
                ValidAnimatorParams = null;
                ActiveProxies.Remove(this);
            }

            private int ResolveAttackTrigger(HashSet<int> valid)
            {
                if (_weaponHash == HashBowHuntsman ||
                    _weaponHash == HashBowDraugrFang ||
                    _weaponHash == HashCrossbowArbalest)
                {
                    if (valid.Contains(HashBowFire))
                    {
                        return HashBowFire;
                    }
                }
                else if (_weaponHash == HashKnifeSilver)
                {
                    if (valid.Contains(HashKnifeStab))
                    {
                        return HashKnifeStab;
                    }
                }

                return valid.Contains(HashSwingLongsword) ? HashSwingLongsword : 0;
            }
        }

        public static int HashOrZero(string prefabName)
        {
            return string.IsNullOrWhiteSpace(prefabName) ? 0 : prefabName.Trim().GetStableHashCode();
        }

        public static VikingVisualProxy CreateProxy(string displayName, byte roleId, DeathrunBotSyncEntry initial)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            Vector3 spawnPos = initial != null
                ? new Vector3(initial.PosX, initial.PosY, initial.PosZ)
                : Vector3.zero;
            float spawnYaw = initial != null ? initial.YawDeg : 0f;
            int botId = initial != null ? initial.BotId : 0;

            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab("Player") : null;
            if (prefab == null)
            {
                return CreateProceduralFallbackProxy(displayName, roleId, botId, spawnPos, spawnYaw);
            }

            GameObject staging = EnsureStagingHolder();
            if (staging == null)
            {
                return CreateProceduralFallbackProxy(displayName, roleId, botId, spawnPos, spawnYaw);
            }

            GameObject clone = null;
            bool prevForceDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity, staging.transform);
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevForceDisable;
            }

            if (clone == null)
            {
                return CreateProceduralFallbackProxy(displayName, roleId, botId, spawnPos, spawnYaw);
            }

            clone.name = $"DR_VikingProxy_{roleId}_{(string.IsNullOrEmpty(displayName) ? "Bot" : displayName)}";
            StripCloneInDependencyOrder(clone);

            VisEquipment visEq = clone.GetComponent<VisEquipment>() ?? clone.GetComponentInChildren<VisEquipment>(true);
            if (visEq != null)
            {
                visEq.m_nview = null;
                visEq.m_isPlayer = true;
                visEq.SetModel(0);
                visEq.SetSkinColor(new Vector3(0.92f, 0.78f, 0.68f));
                visEq.SetHairColor(HairPalette[Math.Abs(roleId + botId) % HairPalette.Length]);
            }

            Animator animator = clone.GetComponentInChildren<Animator>(true);
            if (animator != null)
            {
                animator.fireEvents = false;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            }

            clone.transform.SetParent(null, false);
            clone.transform.SetPositionAndRotation(spawnPos, Quaternion.Euler(0f, spawnYaw, 0f));
            clone.SetActive(true);

            var proxy = new VikingVisualProxy
            {
                Root = clone,
                Animator = animator,
                VisEquipment = visEq,
                IsRealPlayerMesh = true,
                RoleId = roleId,
                BotId = botId,
                DisplayName = displayName ?? string.Empty
            };

            if (animator != null)
            {
                EnsureAnimatorParams(proxy);
            }

            if (visEq != null)
            {
                if (initial != null)
                {
                    proxy.ApplyEquipment(
                        initial.WeaponHash,
                        initial.ChestHash,
                        initial.LegHash,
                        initial.HelmetHash,
                        initial.CapeHash,
                        initial.ShieldHash,
                        initial.HairHash,
                        initial.BeardHash);
                }
                else
                {
                    visEq.UpdateVisuals();
                }
            }

            ActiveProxies.Add(proxy);
            return proxy;
        }

        public static void DisposeAll()
        {
            for (int i = ActiveProxies.Count - 1; i >= 0; i--)
            {
                VikingVisualProxy proxy = ActiveProxies[i];
                if (proxy != null && proxy.Root != null)
                {
                    UnityEngine.Object.Destroy(proxy.Root);
                    proxy.Root = null;
                }
            }

            ActiveProxies.Clear();

            for (int i = 0; i < FallbackMaterials.Count; i++)
            {
                if (FallbackMaterials[i] != null)
                {
                    UnityEngine.Object.Destroy(FallbackMaterials[i]);
                }
            }

            FallbackMaterials.Clear();

            if (_stagingHolder != null)
            {
                UnityEngine.Object.Destroy(_stagingHolder);
                _stagingHolder = null;
            }
        }

        private static void StripCloneInDependencyOrder(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            try
            {
                SharedComponents.Clear();
                Stage1Gameplay.Clear();
                Stage2Bridges.Clear();
                Stage3NetView.Clear();
                Stage4Physics.Clear();

                root.GetComponentsInChildren(true, SharedComponents);
                for (int i = 0; i < SharedComponents.Count; i++)
                {
                    Component comp = SharedComponents[i];
                    if (comp == null)
                    {
                        continue;
                    }

                    if (comp is Player ||
                        comp is PlayerController ||
                        comp is Humanoid ||
                        comp is MonsterAI ||
                        comp is BaseAI ||
                        comp is Character ||
                        comp is Skills ||
                        comp is Ragdoll)
                    {
                        Stage1Gameplay.Add(comp);
                    }
                    else if (comp is CharacterAnimEvent ||
                             comp is FootStep ||
                             comp is Talker ||
                             comp is ZSyncTransform ||
                             comp is ZSyncAnimation ||
                             comp is ImpactEffect ||
                             comp is Floating ||
                             comp is ZSFX ||
                             comp is AudioSource)
                    {
                        Stage2Bridges.Add(comp);
                    }
                    else if (comp is ZNetView)
                    {
                        Stage3NetView.Add(comp);
                    }
                    else if (comp is Joint || comp is Collider || comp is Rigidbody)
                    {
                        Stage4Physics.Add(comp);
                    }
                }

                DestroyComponentsImmediate(Stage1Gameplay);
                DestroyComponentsImmediate(Stage2Bridges);
                DestroyComponentsImmediate(Stage3NetView);

                for (int i = 0; i < Stage4Physics.Count; i++)
                {
                    if (Stage4Physics[i] is Joint && Stage4Physics[i] != null)
                    {
                        UnityEngine.Object.DestroyImmediate(Stage4Physics[i], false);
                    }
                }

                for (int i = 0; i < Stage4Physics.Count; i++)
                {
                    if (Stage4Physics[i] is Collider && Stage4Physics[i] != null)
                    {
                        UnityEngine.Object.DestroyImmediate(Stage4Physics[i], false);
                    }
                }

                for (int i = 0; i < Stage4Physics.Count; i++)
                {
                    if (Stage4Physics[i] is Rigidbody && Stage4Physics[i] != null)
                    {
                        UnityEngine.Object.DestroyImmediate(Stage4Physics[i], false);
                    }
                }
            }
            finally
            {
                SharedComponents.Clear();
                Stage1Gameplay.Clear();
                Stage2Bridges.Clear();
                Stage3NetView.Clear();
                Stage4Physics.Clear();
            }
        }

        private static void DestroyComponentsImmediate(List<Component> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                Component comp = list[i];
                if (comp != null)
                {
                    UnityEngine.Object.DestroyImmediate(comp, false);
                }
            }
        }

        private static HashSet<int> EnsureAnimatorParams(VikingVisualProxy proxy)
        {
            if (proxy.ValidAnimatorParams != null)
            {
                return proxy.ValidAnimatorParams;
            }

            var set = new HashSet<int>();
            if (proxy.Animator != null)
            {
                AnimatorControllerParameter[] parameters = proxy.Animator.parameters;
                if (parameters != null)
                {
                    for (int i = 0; i < parameters.Length; i++)
                    {
                        set.Add(parameters[i].nameHash);
                    }
                }
            }

            proxy.ValidAnimatorParams = set;
            return set;
        }

        private static VikingVisualProxy CreateProceduralFallbackProxy(
            string displayName,
            byte roleId,
            int botId,
            Vector3 worldPos,
            float yawDeg)
        {
            var root = new GameObject("DR_VikingFallback_" + (displayName ?? "Bot"));
            root.transform.SetPositionAndRotation(worldPos, Quaternion.Euler(0f, yawDeg, 0f));

            Color cloakColor = RoleFallbackColors[roleId % RoleFallbackColors.Length];
            Material tunicMat = CreateSolidMaterial(cloakColor);
            Material ironMat = CreateSolidMaterial(new Color(0.55f, 0.58f, 0.62f, 1f));
            Material woodMat = CreateSolidMaterial(new Color(0.46f, 0.30f, 0.16f, 1f));
            Material skinMat = CreateSolidMaterial(new Color(0.84f, 0.68f, 0.55f, 1f));

            CreateVisualPrimitive(PrimitiveType.Capsule, "Torso", root.transform, new Vector3(0f, 0.95f, 0f), new Vector3(0.55f, 0.55f, 0.45f), tunicMat);
            CreateVisualPrimitive(PrimitiveType.Sphere, "Head", root.transform, new Vector3(0f, 1.68f, 0f), new Vector3(0.38f, 0.38f, 0.38f), skinMat);
            CreateVisualPrimitive(PrimitiveType.Sphere, "Helm", root.transform, new Vector3(0f, 1.80f, 0f), new Vector3(0.42f, 0.24f, 0.42f), ironMat);
            CreateVisualPrimitive(PrimitiveType.Cylinder, "Shield", root.transform, new Vector3(-0.36f, 1.05f, 0.15f), new Vector3(0.58f, 0.06f, 0.58f), woodMat)
                .transform.localRotation = Quaternion.Euler(90f, 0f, 25f);

            var pivotObj = new GameObject("WeaponArmPivot");
            pivotObj.transform.SetParent(root.transform, false);
            pivotObj.transform.localPosition = new Vector3(0.34f, 1.22f, 0.08f);
            CreateVisualPrimitive(PrimitiveType.Cube, "WeaponStave", pivotObj.transform, new Vector3(0f, 0f, 0.38f), new Vector3(0.08f, 0.95f, 0.08f), woodMat);

            var proxy = new VikingVisualProxy
            {
                Root = root,
                Animator = null,
                VisEquipment = null,
                FallbackArmPivot = pivotObj.transform,
                IsRealPlayerMesh = false,
                RoleId = roleId,
                BotId = botId,
                DisplayName = displayName ?? string.Empty
            };

            ActiveProxies.Add(proxy);
            return proxy;
        }

        private static GameObject CreateVisualPrimitive(
            PrimitiveType type,
            string name,
            Transform parent,
            Vector3 localPos,
            Vector3 localScale,
            Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                UnityEngine.Object.Destroy(col);
            }

            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;

            Renderer r = go.GetComponent<Renderer>();
            if (r != null && mat != null)
            {
                r.sharedMaterial = mat;
            }

            return go;
        }

        private static Material CreateSolidMaterial(Color color)
        {
            Shader shader = Shader.Find("Standard") ?? Shader.Find("Unlit/Color");
            if (shader == null)
            {
                return null;
            }

            var mat = new Material(shader);
            mat.color = color;
            FallbackMaterials.Add(mat);
            return mat;
        }

        private static GameObject EnsureStagingHolder()
        {
            if (_stagingHolder == null)
            {
                _stagingHolder = new GameObject("DR_VikingCloneStaging");
                _stagingHolder.SetActive(false);
                _stagingHolder.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(_stagingHolder);
            }
            else if (_stagingHolder.activeSelf)
            {
                _stagingHolder.SetActive(false);
            }

            return _stagingHolder;
        }
    }
}
