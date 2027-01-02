#nullable disable
using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Arena;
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
        public const byte ActionFlagInteracting = 1 << 7;

        private static readonly int HashForwardSpeed = Animator.StringToHash("forward_speed");
        private static readonly int HashSidewaySpeed = Animator.StringToHash("sideway_speed");
        private static readonly int HashTurnSpeed = Animator.StringToHash("turn_speed");
        private static readonly int HashOnGround = Animator.StringToHash("onGround");
        private static readonly int HashInWater = Animator.StringToHash("inWater");
        private static readonly int HashCrouching = Animator.StringToHash("crouching");
        private static readonly int HashGrappling = Animator.StringToHash("grappling");
        private static readonly int HashStateI = Animator.StringToHash("statei");
        private static readonly int HashStateF = Animator.StringToHash("statef");
        private static readonly int HashJump = Animator.StringToHash("jump");
        private static readonly int HashBowFire = Animator.StringToHash("bow_fire");
        private static readonly int HashCrossbowFire = Animator.StringToHash("crossbow_fire");
        private static readonly int HashSwingLongsword0 = Animator.StringToHash("swing_longsword0");
        private static readonly int HashKnifeStab0 = Animator.StringToHash("knife_stab0");
        private static readonly int HashThrowBomb = Animator.StringToHash("throw_bomb");
        private static readonly int HashSwingHammer = Animator.StringToHash("swing_hammer");
        private static readonly int HashSwingSledge = Animator.StringToHash("swing_sledge");
        private static readonly int HashSpearPoke = Animator.StringToHash("spear_poke");
        private static readonly int HashStaffFireball = Animator.StringToHash("staff_fireball");
        private static readonly int HashAtgeirAttack0 = Animator.StringToHash("atgeir_attack0");
        private static readonly int HashBattleaxeAttack0 = Animator.StringToHash("battleaxe_attack0");
        private static readonly int HashInteract = Animator.StringToHash("interact");
        private static readonly int HashGPower = Animator.StringToHash("gpower");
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

        private static readonly int HashBow = "Bow".GetStableHashCode();
        private static readonly int HashBowFineWood = "BowFineWood".GetStableHashCode();
        private static readonly int HashBowHuntsman = "BowHuntsman".GetStableHashCode();
        private static readonly int HashBowDraugrFang = "BowDraugrFang".GetStableHashCode();
        private static readonly int HashBowSpineSnap = "BowSpineSnap".GetStableHashCode();
        private static readonly int HashBowAshlands = "BowAshlands".GetStableHashCode();

        private static readonly int HashCrossbowArbalest = "CrossbowArbalest".GetStableHashCode();
        private static readonly int HashCrossbowRipper = "CrossbowRipper".GetStableHashCode();

        private static readonly int HashKnifeFlint = "KnifeFlint".GetStableHashCode();
        private static readonly int HashKnifeCopper = "KnifeCopper".GetStableHashCode();
        private static readonly int HashKnifeChitin = "KnifeChitin".GetStableHashCode();
        private static readonly int HashKnifeSilver = "KnifeSilver".GetStableHashCode();
        private static readonly int HashKnifeBlackMetal = "KnifeBlackMetal".GetStableHashCode();
        private static readonly int HashKnifeSkollAndHati = "KnifeSkollAndHati".GetStableHashCode();

        private static readonly int HashSledgeStagbreaker = "SledgeStagbreaker".GetStableHashCode();
        private static readonly int HashSledgeIron = "SledgeIron".GetStableHashCode();
        private static readonly int HashSledgeDemolisher = "SledgeDemolisher".GetStableHashCode();
        private static readonly int HashBattleaxe = "Battleaxe".GetStableHashCode();
        private static readonly int HashBattleaxeCrystal = "BattleaxeCrystal".GetStableHashCode();

        private static readonly int HashAtgeirBronze = "AtgeirBronze".GetStableHashCode();
        private static readonly int HashAtgeirIron = "AtgeirIron".GetStableHashCode();
        private static readonly int HashAtgeirBlackmetal = "AtgeirBlackmetal".GetStableHashCode();
        private static readonly int HashAtgeirHimminAfl = "AtgeirHimminAfl".GetStableHashCode();

        private static readonly int HashItemStaffFireball = "StaffFireball".GetStableHashCode();
        private static readonly int HashStaffIceShards = "StaffIceShards".GetStableHashCode();
        private static readonly int HashStaffShield = "StaffShield".GetStableHashCode();
        private static readonly int HashStaffSkeleton = "StaffSkeleton".GetStableHashCode();
        private static readonly int HashStaffClusterbomb = "StaffClusterbomb".GetStableHashCode();
        private static readonly int HashStaffLightning = "StaffLightning".GetStableHashCode();
        private static readonly int HashStaffRedTroll = "StaffRedTroll".GetStableHashCode();

        private static readonly int HashSpearFlint = "SpearFlint".GetStableHashCode();
        private static readonly int HashSpearBronze = "SpearBronze".GetStableHashCode();
        private static readonly int HashSpearElderbark = "SpearElderbark".GetStableHashCode();
        private static readonly int HashSpearWolfFang = "SpearWolfFang".GetStableHashCode();
        private static readonly int HashSpearChitin = "SpearChitin".GetStableHashCode();
        private static readonly int HashSpearCarapace = "SpearCarapace".GetStableHashCode();
        private static readonly int HashSpearSplitner = "SpearSplitner".GetStableHashCode();

        private static readonly int HashHammer = "Hammer".GetStableHashCode();

        private static readonly List<Component> SharedComponents = new List<Component>(128);
        private static readonly List<Component> Stage1Gameplay = new List<Component>(24);
        private static readonly List<Component> Stage2Bridges = new List<Component>(24);
        private static readonly List<Component> Stage3NetView = new List<Component>(8);
        private static readonly List<Component> Stage4Physics = new List<Component>(32);

        private static readonly List<VikingVisualProxy> ActiveProxies = new List<VikingVisualProxy>(24);
        private static readonly List<Material> FallbackMaterials = new List<Material>(16);

        private static GameObject _stagingHolder;
        private static GameObject _dummyNetViewHolder;
        private static ZNetView _dummyZeroZdoNetView;
        private static Material _grappleRopeMaterial;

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
            private int _weaponStance;
            private float _smoothedStateF;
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
            private Vector3 _prevSmoothedPos;
            private float _smoothedYaw;
            private float _smoothedForwardSpeed;
            private float _smoothedSidewaySpeed;
            private float _smoothedTurnSpeed;
            private float _animPhase;
            private float _cycleOffset01;
            private float _strideCadence = 1.0f;
            private float _actionCooldownDuration = 0.55f;
            private float _repairCadenceSec = 0.65f;
            private bool _wasMoving;
            private int _swingJitterCounter;
            private float _actionCooldown;
            private float _repairSwingTimer;
            private float _emoteCooldown;
            private byte _prevActionFlags;

            internal void InitializeDesyncProfile(int botId)
            {
                DeathrunBotNavMath.ComputeBotAnimDesyncProfile(
                    botId,
                    out _cycleOffset01,
                    out _strideCadence,
                    out _actionCooldownDuration,
                    out _repairCadenceSec);

                _animPhase = _cycleOffset01 * (Mathf.PI * 2f);

                if (IsRealPlayerMesh && Animator != null && Animator.isActiveAndEnabled)
                {
                    Animator.speed = _strideCadence;
                    AnimatorStateInfo st = Animator.GetCurrentAnimatorStateInfo(0);
                    if (st.fullPathHash != 0)
                    {
                        Animator.Play(st.fullPathHash, 0, _cycleOffset01);
                        Animator.Update(0f);
                    }
                }
            }

            private float NextSwingJitterFactor()
            {
                _swingJitterCounter++;
                double frac = (((unchecked((uint)((BotId * 31) + _swingJitterCounter)) + 1.0) * 0.6180339887498949) % 1.0);
                return 0.88f + ((float)frac * 0.24f);
            }

            private LineRenderer _grappleRope;
            private Vector3? _grappleAnchorOverride;
            private Vector3 _cachedGrappleAnchor;
            private bool _hasCachedGrappleAnchor;
            private Transform _cachedRightHand;
            private bool _rightHandSearched;

            public void SetGrappleAnchor(Vector3? anchorWorldPos)
            {
                _grappleAnchorOverride = anchorWorldPos;
                if (anchorWorldPos.HasValue)
                {
                    _cachedGrappleAnchor = anchorWorldPos.Value;
                    _hasCachedGrappleAnchor = true;
                }
            }

            public void ApplyPose(
                Vector3 pos,
                float yawDeg,
                float speed,
                byte actionFlags,
                float dt)
            {
                ApplyPose(pos, yawDeg, speed, actionFlags, dt, _grappleAnchorOverride);
            }

            public void ApplyPose(
                Vector3 pos,
                float yawDeg,
                float speed,
                byte actionFlags,
                float dt,
                Vector3? grappleAnchorWorldPos)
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
                    _prevSmoothedPos = pos;
                    _smoothedYaw = yawDeg;
                    prevYaw = yawDeg;
                    _smoothedForwardSpeed = 0f;
                    _smoothedSidewaySpeed = 0f;
                    _smoothedTurnSpeed = 0f;
                    _hasPose = true;
                }
                else
                {
                    _prevSmoothedPos = _smoothedPos;
                    float blend = Mathf.Clamp01(safeDt * 14f);
                    _smoothedPos = Vector3.Lerp(_smoothedPos, pos, blend);
                    _smoothedYaw = Mathf.LerpAngle(_smoothedYaw, yawDeg, blend);
                }

                float yawDeltaRad = Mathf.DeltaAngle(prevYaw, _smoothedYaw) * Mathf.Deg2Rad;
                float rawTurnSpeed = safeDt > 0.0001f ? Mathf.Clamp(yawDeltaRad / safeDt, -4f, 4f) : 0f;

                float safeSpeed = float.IsNaN(speed) || float.IsInfinity(speed)
                    ? 0f
                    : Mathf.Clamp(speed, -10f, 10f);

                Vector3 horizDisp = _smoothedPos - _prevSmoothedPos;
                horizDisp.y = 0f;
                Vector3 worldVel = safeDt > 0.0001f ? (horizDisp / safeDt) : Vector3.zero;
                Vector3 localVel = Quaternion.Euler(0f, -_smoothedYaw, 0f) * worldVel;
                float targetForward = localVel.z;
                float targetSideway = localVel.x;
                if (worldVel.sqrMagnitude < 0.04f && Mathf.Abs(safeSpeed) > 0.35f)
                {
                    targetForward = safeSpeed;
                    targetSideway = 0f;
                }

                float damp = 1f - Mathf.Exp(-12f * safeDt);
                _smoothedForwardSpeed = Mathf.Lerp(_smoothedForwardSpeed, Mathf.Clamp(targetForward, -10f, 10f), damp);
                _smoothedSidewaySpeed = Mathf.Lerp(_smoothedSidewaySpeed, Mathf.Clamp(targetSideway, -10f, 10f), damp);
                _smoothedTurnSpeed = Mathf.Lerp(_smoothedTurnSpeed, rawTurnSpeed, damp);

                bool jumping = (actionFlags & ActionFlagJumping) != 0;
                bool attacking = (actionFlags & ActionFlagAttacking) != 0;
                bool grappling = (actionFlags & ActionFlagGrappling) != 0;
                bool repairing = (actionFlags & ActionFlagRepairing) != 0;
                bool emoteLaugh = (actionFlags & ActionFlagEmoteLaugh) != 0;
                bool emoteChallenge = (actionFlags & ActionFlagEmoteChallenge) != 0;
                bool bombThrow = (actionFlags & ActionFlagBombThrow) != 0;
                bool interacting = (actionFlags & ActionFlagInteracting) != 0;
                bool inWater = !grappling && _smoothedPos.y <= DeathrunBotNavMath.ShallowWaterTriggerY;

                bool wasJumping = (_prevActionFlags & ActionFlagJumping) != 0;
                bool wasAttacking = (_prevActionFlags & ActionFlagAttacking) != 0;
                bool wasGrappling = (_prevActionFlags & ActionFlagGrappling) != 0;
                bool wasBombThrow = (_prevActionFlags & ActionFlagBombThrow) != 0;
                bool wasInteracting = (_prevActionFlags & ActionFlagInteracting) != 0;
                bool wasLaugh = (_prevActionFlags & ActionFlagEmoteLaugh) != 0;
                bool wasChallenge = (_prevActionFlags & ActionFlagEmoteChallenge) != 0;

                _animPhase += safeDt * (grappling ? 4.2f : (3.0f * _strideCadence));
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

                    Animator.speed = _strideCadence;

                    bool isMovingNow = (Mathf.Abs(_smoothedForwardSpeed) + Mathf.Abs(_smoothedSidewaySpeed)) > 0.35f;
                    if (isMovingNow && !_wasMoving)
                    {
                        AnimatorStateInfo st = Animator.GetCurrentAnimatorStateInfo(0);
                        if (st.fullPathHash != 0)
                        {
                            Animator.Play(st.fullPathHash, 0, _cycleOffset01);
                            Animator.Update(0f);
                        }
                    }

                    _wasMoving = isMovingNow;

                    HashSet<int> valid = EnsureAnimatorParams(this);

                    if (valid.Contains(HashForwardSpeed))
                    {
                        Animator.SetFloat(HashForwardSpeed, _smoothedForwardSpeed);
                    }

                    if (valid.Contains(HashSidewaySpeed))
                    {
                        Animator.SetFloat(HashSidewaySpeed, _smoothedSidewaySpeed);
                    }

                    if (valid.Contains(HashTurnSpeed))
                    {
                        Animator.SetFloat(HashTurnSpeed, _smoothedTurnSpeed);
                    }

                    if (valid.Contains(HashOnGround))
                    {
                        Animator.SetBool(HashOnGround, !jumping && !grappling && !inWater);
                    }

                    if (valid.Contains(HashGrappling))
                    {
                        Animator.SetBool(HashGrappling, grappling);
                    }

                    if (valid.Contains(HashInWater))
                    {
                        Animator.SetBool(HashInWater, inWater);
                    }

                    if (valid.Contains(HashCrouching))
                    {
                        Animator.SetBool(HashCrouching, false);
                    }

                    int targetStance = repairing && _weaponStance == 0 ? 1 : _weaponStance;
                    _smoothedStateF = Mathf.Lerp(_smoothedStateF, targetStance, Mathf.Clamp01(safeDt * 10f));
                    if (valid.Contains(HashStateI))
                    {
                        Animator.SetInteger(HashStateI, targetStance);
                    }

                    if (valid.Contains(HashStateF))
                    {
                        Animator.SetFloat(HashStateF, _smoothedStateF);
                    }

                    if (jumping && !wasJumping && !grappling && !inWater && valid.Contains(HashJump))
                    {
                        Animator.SetTrigger(HashJump);
                    }

                    if (attacking && (!wasAttacking || _actionCooldown <= 0f))
                    {
                        _actionCooldown = _actionCooldownDuration * NextSwingJitterFactor();
                        int trigger = ResolveAttackTrigger(valid);
                        if (trigger != 0 && valid.Contains(trigger))
                        {
                            Animator.SetTrigger(trigger);
                        }
                    }

                    if (interacting && !wasInteracting && valid.Contains(HashInteract))
                    {
                        Animator.SetTrigger(HashInteract);
                    }

                    if (bombThrow && !wasBombThrow)
                    {
                        int throwTrigger = valid.Contains(HashThrowBomb) ? HashThrowBomb : HashSwingLongsword0;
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
                            _repairSwingTimer = _repairCadenceSec * NextSwingJitterFactor();
                            int repairTrigger = valid.Contains(HashSwingHammer) ? HashSwingHammer : HashSwingLongsword0;
                            if (valid.Contains(repairTrigger))
                            {
                                Animator.SetTrigger(repairTrigger);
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
                    if (interacting)
                    {
                        FallbackArmPivot.localRotation = Quaternion.Euler(-52f + Mathf.Sin(_animPhase * 6.0f) * 18f, 0f, 0f);
                    }
                    else if (attacking || repairing || bombThrow)
                    {
                        FallbackArmPivot.localRotation = Quaternion.Euler(-32f + Mathf.Sin(_animPhase * 4.5f) * 16f, 0f, 0f);
                    }
                    else if (emoteLaugh || emoteChallenge)
                    {
                        FallbackArmPivot.localRotation = Quaternion.Euler(-55f + Mathf.Sin(_animPhase * 5.0f) * 18f, 0f, 0f);
                    }
                    else if (grappling)
                    {
                        FallbackArmPivot.localRotation = Quaternion.Euler(-135f, 0f, 0f);
                    }
                    else
                    {
                        FallbackArmPivot.localRotation = Quaternion.Euler(-8f + Mathf.Sin(_animPhase * 0.8f) * 4f, 0f, 0f);
                    }
                }

                UpdateGrappleRopeVisual(grappling, wasGrappling, grappleAnchorWorldPos);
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
                if (GUIManager.IsHeadless() || VisEquipment == null || Root == null || ObjectDB.instance == null)
                {
                    return;
                }

                int safeWeaponHash = ResolveSafeVisItemHash(weaponHash, "Club");
                int safeChestHash = ResolveSafeVisItemHash(chestHash, "ArmorLeatherChest");
                int safeLegHash = ResolveSafeVisItemHash(legHash, "ArmorLeatherLegs");
                int safeHelmetHash = ResolveSafeVisItemHash(helmetHash, "HelmetLeather");
                int safeCapeHash = ResolveSafeVisItemHash(capeHash, "CapeDeerHide");
                int safeShieldHash = ResolveSafeVisItemHash(shieldHash, "ShieldWood");
                int safeHairHash = ResolveSafeVisItemHash(hairHash, "Hair1");
                int safeBeardHash = ResolveSafeVisItemHash(beardHash, string.Empty);
                int safeUtilityHash = HashOrZero(ResolveSafeVisItemName(string.Empty, string.Empty));

                if (_equipmentApplied &&
                    _weaponHash == safeWeaponHash &&
                    _chestHash == safeChestHash &&
                    _legHash == safeLegHash &&
                    _helmetHash == safeHelmetHash &&
                    _capeHash == safeCapeHash &&
                    _shieldHash == safeShieldHash &&
                    _hairHash == safeHairHash &&
                    _beardHash == safeBeardHash)
                {
                    return;
                }

                _weaponHash = safeWeaponHash;
                _weaponStance = ResolveWeaponStanceByHash(safeWeaponHash);
                _smoothedStateF = _weaponStance;
                _chestHash = safeChestHash;
                _legHash = safeLegHash;
                _helmetHash = safeHelmetHash;
                _capeHash = safeCapeHash;
                _shieldHash = safeShieldHash;
                _hairHash = safeHairHash;
                _beardHash = safeBeardHash;
                _equipmentApplied = true;

                int shoulderVariant = Math.Abs(BotId + RoleId) % 5;
                int shieldVariant = Math.Abs(BotId) % 4;

                ZNetView dummy = EnsureDummyZeroZdoNetView();
                VisEquipment.m_nViewOverride = dummy;
                VisEquipment.m_nview = dummy;
                VisEquipment.m_isPlayer = true;
                VisEquipment.SetChestItem(safeChestHash);
                VisEquipment.SetLegItem(safeLegHash);
                VisEquipment.SetHelmetItem(safeHelmetHash);
                VisEquipment.SetBeardItem(safeBeardHash);
                VisEquipment.SetHairItem(safeHairHash);
                VisEquipment.SetShoulderItem(safeCapeHash, shoulderVariant, 1);
                VisEquipment.SetRightItem(safeWeaponHash, 1);
                VisEquipment.SetLeftItem(safeShieldHash, shieldVariant, 1);
                VisEquipment.SetUtilityItem(safeUtilityHash);
                VisEquipment.UpdateVisuals();

                if (IsRealPlayerMesh && Animator != null && Animator.isActiveAndEnabled)
                {
                    HashSet<int> valid = EnsureAnimatorParams(this);
                    if (valid.Contains(HashStateI))
                    {
                        Animator.SetInteger(HashStateI, _weaponStance);
                    }

                    if (valid.Contains(HashStateF))
                    {
                        Animator.SetFloat(HashStateF, _weaponStance);
                    }
                }
            }

            public void ApplyEquipmentByNames(
                string weaponName,
                string chestName,
                string legName,
                string helmetName,
                string capeName,
                string shieldName,
                string utilityName,
                string hairName,
                string beardName)
            {
                if (GUIManager.IsHeadless() || VisEquipment == null || Root == null || ObjectDB.instance == null)
                {
                    return;
                }

                string safeWeapon = ResolveSafeVisItemName(weaponName, string.IsNullOrWhiteSpace(weaponName) ? string.Empty : "Club");
                string safeChest = ResolveSafeVisItemName(chestName, string.IsNullOrWhiteSpace(chestName) ? string.Empty : "ArmorLeatherChest");
                string safeLegs = ResolveSafeVisItemName(legName, string.IsNullOrWhiteSpace(legName) ? string.Empty : "ArmorLeatherLegs");
                string safeHelmet = ResolveSafeVisItemName(helmetName, string.IsNullOrWhiteSpace(helmetName) ? string.Empty : "HelmetLeather");
                string safeCape = ResolveSafeVisItemName(capeName, string.IsNullOrWhiteSpace(capeName) ? string.Empty : "CapeDeerHide");
                string safeShield = ResolveSafeVisItemName(shieldName, string.IsNullOrWhiteSpace(shieldName) ? string.Empty : "ShieldWood");
                string safeUtility = ResolveSafeVisItemName(utilityName, string.Empty);
                string safeHair = ResolveSafeVisItemName(hairName, string.IsNullOrWhiteSpace(hairName) ? string.Empty : "Hair1");
                string safeBeard = ResolveSafeVisItemName(beardName, string.Empty);

                int weaponHash = HashOrZero(safeWeapon);
                int chestHash = HashOrZero(safeChest);
                int legHash = HashOrZero(safeLegs);
                int helmetHash = HashOrZero(safeHelmet);
                int capeHash = HashOrZero(safeCape);
                int shieldHash = HashOrZero(safeShield);
                int utilityHash = HashOrZero(safeUtility);
                int hairHash = HashOrZero(safeHair);
                int beardHash = HashOrZero(safeBeard);

                _weaponHash = weaponHash;
                _weaponStance = ResolveWeaponStanceByHash(weaponHash);
                _smoothedStateF = _weaponStance;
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

                ZNetView dummy = EnsureDummyZeroZdoNetView();
                VisEquipment.m_nViewOverride = dummy;
                VisEquipment.m_nview = dummy;
                VisEquipment.m_isPlayer = true;
                VisEquipment.SetChestItem(chestHash);
                VisEquipment.SetLegItem(legHash);
                VisEquipment.SetHelmetItem(helmetHash);
                VisEquipment.SetShoulderItem(capeHash, shoulderVariant, 1);
                VisEquipment.SetLeftItem(shieldHash, shieldVariant, 1);
                VisEquipment.SetRightItem(weaponHash, 1);
                VisEquipment.SetUtilityItem(utilityHash);
                VisEquipment.SetHairItem(hairHash);
                VisEquipment.SetBeardItem(beardHash);
                VisEquipment.UpdateVisuals();
            }

            public void SetActive(bool active)
            {
                if (!active && _grappleRope != null)
                {
                    _grappleRope.enabled = false;
                }

                if (Root != null && Root.activeSelf != active)
                {
                    Root.SetActive(active);
                }
            }

            public void Dispose()
            {
                if (_grappleRope != null)
                {
                    if (_grappleRope.gameObject != null)
                    {
                        UnityEngine.Object.Destroy(_grappleRope.gameObject);
                    }

                    _grappleRope = null;
                }

                if (Root != null)
                {
                    UnityEngine.Object.Destroy(Root);
                    Root = null;
                }

                Animator = null;
                VisEquipment = null;
                FallbackArmPivot = null;
                ValidAnimatorParams = null;
                _cachedRightHand = null;
                _rightHandSearched = false;
                _hasCachedGrappleAnchor = false;
                _grappleAnchorOverride = null;
                ActiveProxies.Remove(this);
            }

            private void UpdateGrappleRopeVisual(bool grappling, bool wasGrappling, Vector3? explicitAnchor)
            {
                if (!grappling || Root == null || GUIManager.IsHeadless())
                {
                    if (_grappleRope != null && _grappleRope.enabled)
                    {
                        _grappleRope.enabled = false;
                    }

                    if (!grappling)
                    {
                        _hasCachedGrappleAnchor = false;
                    }

                    return;
                }

                Vector3 anchorPos;
                if (explicitAnchor.HasValue)
                {
                    anchorPos = explicitAnchor.Value;
                    _cachedGrappleAnchor = anchorPos;
                    _hasCachedGrappleAnchor = true;
                }
                else if (!wasGrappling || !_hasCachedGrappleAnchor)
                {
                    anchorPos = ResolveNearestOrProjectedGrappleAnchor(_smoothedPos, _smoothedYaw);
                    _cachedGrappleAnchor = anchorPos;
                    _hasCachedGrappleAnchor = true;
                }
                else
                {
                    anchorPos = _cachedGrappleAnchor;
                }

                LineRenderer rope = EnsureGrappleRope();
                if (rope == null)
                {
                    return;
                }

                Vector3 handOrigin = ResolveGrappleOriginWorldPos();
                rope.enabled = true;
                rope.SetPosition(0, handOrigin);
                rope.SetPosition(1, anchorPos);
            }

            private LineRenderer EnsureGrappleRope()
            {
                if (_grappleRope != null)
                {
                    return _grappleRope;
                }

                if (Root == null || GUIManager.IsHeadless())
                {
                    return null;
                }

                var ropeObj = new GameObject("DR_BotGrappleRope");
                ropeObj.hideFlags = HideFlags.HideAndDontSave;
                ropeObj.transform.SetParent(Root.transform, false);

                LineRenderer lr = ropeObj.AddComponent<LineRenderer>();
                lr.useWorldSpace = true;
                lr.positionCount = 2;
                lr.startWidth = 0.06f;
                lr.endWidth = 0.045f;
                lr.numCapVertices = 2;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.sharedMaterial = EnsureGrappleRopeMaterial();
                Color hempColor = new Color(0.784f, 0.659f, 0.471f, 1f);
                lr.startColor = hempColor;
                lr.endColor = new Color(0.65f, 0.52f, 0.34f, 1f);
                lr.enabled = false;

                _grappleRope = lr;
                return _grappleRope;
            }

            private Vector3 ResolveGrappleOriginWorldPos()
            {
                if (!_rightHandSearched && Animator != null)
                {
                    _rightHandSearched = true;
                    if (Animator.isHuman)
                    {
                        _cachedRightHand = Animator.GetBoneTransform(HumanBodyBones.RightHand);
                    }
                }

                if (_cachedRightHand != null)
                {
                    return _cachedRightHand.position;
                }

                return Root != null
                    ? Root.transform.position + (Vector3.up * 1.35f) + (Root.transform.right * 0.24f)
                    : _smoothedPos + (Vector3.up * 1.35f);
            }

            private int ResolveAttackTrigger(HashSet<int> valid)
            {
                if (_weaponStance == 10)
                {
                    if (valid.Contains(HashCrossbowFire))
                    {
                        return HashCrossbowFire;
                    }

                    if (valid.Contains(HashBowFire))
                    {
                        return HashBowFire;
                    }
                }
                else if (_weaponStance == 3)
                {
                    if (valid.Contains(HashBowFire))
                    {
                        return HashBowFire;
                    }
                }
                else if (_weaponStance == 11)
                {
                    if (valid.Contains(HashKnifeStab0))
                    {
                        return HashKnifeStab0;
                    }
                }
                else if (_weaponStance == 7)
                {
                    if (valid.Contains(HashAtgeirAttack0))
                    {
                        return HashAtgeirAttack0;
                    }
                }
                else if (_weaponStance == 2)
                {
                    if ((_weaponHash == HashBattleaxe || _weaponHash == HashBattleaxeCrystal) &&
                        valid.Contains(HashBattleaxeAttack0))
                    {
                        return HashBattleaxeAttack0;
                    }

                    if (valid.Contains(HashSwingSledge))
                    {
                        return HashSwingSledge;
                    }
                }
                else if (_weaponStance == 12)
                {
                    if (valid.Contains(HashStaffFireball))
                    {
                        return HashStaffFireball;
                    }
                }
                else if (_weaponHash == HashHammer)
                {
                    if (valid.Contains(HashSwingHammer))
                    {
                        return HashSwingHammer;
                    }
                }
                else if (IsSpearHash(_weaponHash))
                {
                    if (valid.Contains(HashSpearPoke))
                    {
                        return HashSpearPoke;
                    }
                }

                return valid.Contains(HashSwingLongsword0) ? HashSwingLongsword0 : 0;
            }
        }

        public static int ResolveWeaponStance(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName))
            {
                return 0;
            }

            if (prefabName.IndexOf("Crossbow", StringComparison.OrdinalIgnoreCase) >= 0) return 10;
            if (prefabName.IndexOf("Bow", StringComparison.OrdinalIgnoreCase) >= 0) return 3;
            if (prefabName.IndexOf("Knife", StringComparison.OrdinalIgnoreCase) >= 0) return 11;
            if (prefabName.IndexOf("Atgeir", StringComparison.OrdinalIgnoreCase) >= 0) return 7;
            if (prefabName.IndexOf("Battleaxe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                prefabName.IndexOf("Sledge", StringComparison.OrdinalIgnoreCase) >= 0) return 2;
            if (prefabName.IndexOf("Staff", StringComparison.OrdinalIgnoreCase) >= 0) return 12;
            return 1;
        }

        public static int ResolveWeaponStanceByHash(int weaponHash)
        {
            if (weaponHash == 0)
            {
                return 0;
            }

            if (weaponHash == HashCrossbowArbalest || weaponHash == HashCrossbowRipper)
            {
                return 10;
            }

            if (weaponHash == HashBow ||
                weaponHash == HashBowFineWood ||
                weaponHash == HashBowHuntsman ||
                weaponHash == HashBowDraugrFang ||
                weaponHash == HashBowSpineSnap ||
                weaponHash == HashBowAshlands)
            {
                return 3;
            }

            if (weaponHash == HashKnifeFlint ||
                weaponHash == HashKnifeCopper ||
                weaponHash == HashKnifeChitin ||
                weaponHash == HashKnifeSilver ||
                weaponHash == HashKnifeBlackMetal ||
                weaponHash == HashKnifeSkollAndHati)
            {
                return 11;
            }

            if (weaponHash == HashAtgeirBronze ||
                weaponHash == HashAtgeirIron ||
                weaponHash == HashAtgeirBlackmetal ||
                weaponHash == HashAtgeirHimminAfl)
            {
                return 7;
            }

            if (weaponHash == HashSledgeStagbreaker ||
                weaponHash == HashSledgeIron ||
                weaponHash == HashSledgeDemolisher ||
                weaponHash == HashBattleaxe ||
                weaponHash == HashBattleaxeCrystal)
            {
                return 2;
            }

            if (weaponHash == HashItemStaffFireball ||
                weaponHash == HashStaffIceShards ||
                weaponHash == HashStaffShield ||
                weaponHash == HashStaffSkeleton ||
                weaponHash == HashStaffClusterbomb ||
                weaponHash == HashStaffLightning ||
                weaponHash == HashStaffRedTroll)
            {
                return 12;
            }

            return 1;
        }

        private static bool IsSpearHash(int weaponHash)
        {
            return weaponHash == HashSpearFlint ||
                   weaponHash == HashSpearBronze ||
                   weaponHash == HashSpearElderbark ||
                   weaponHash == HashSpearWolfFang ||
                   weaponHash == HashSpearChitin ||
                   weaponHash == HashSpearCarapace ||
                   weaponHash == HashSpearSplitner;
        }

        private static Vector3 ResolveNearestOrProjectedGrappleAnchor(Vector3 botPos, float yawDeg)
        {
            IReadOnlyList<GrapplingPoint> anchors = DeathrunCourseManager.ActiveGrapples;
            if (anchors != null && anchors.Count > 0)
            {
                Vector3 bestPos = Vector3.zero;
                float bestDistSq = 28f * 28f;
                bool found = false;

                for (int i = 0; i < anchors.Count; i++)
                {
                    GrapplingPoint gp = anchors[i];
                    if (gp == null || !gp.isActiveAndEnabled)
                    {
                        continue;
                    }

                    Vector3 candidate = gp.m_attachPoint != null ? gp.m_attachPoint.position : gp.transform.position;
                    if (candidate.y < botPos.y - 1.0f)
                    {
                        continue;
                    }

                    float dSq = (candidate - botPos).sqrMagnitude;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestPos = candidate;
                        found = true;
                    }
                }

                if (found)
                {
                    return bestPos;
                }
            }

            Vector3 forward = Quaternion.Euler(0f, yawDeg, 0f) * Vector3.forward;
            return botPos + (forward * 6.0f) + (Vector3.up * 5.0f);
        }

        private static Material EnsureGrappleRopeMaterial()
        {
            if (_grappleRopeMaterial != null)
            {
                return _grappleRopeMaterial;
            }

            Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard") ?? Shader.Find("Hidden/Internal-Colored");
            if (shader == null)
            {
                return null;
            }

            _grappleRopeMaterial = new Material(shader);
            _grappleRopeMaterial.hideFlags = HideFlags.HideAndDontSave;
            _grappleRopeMaterial.color = new Color(0.784f, 0.659f, 0.471f, 1f);
            return _grappleRopeMaterial;
        }

        public static int HashOrZero(string prefabName)
        {
            return string.IsNullOrWhiteSpace(prefabName) ? 0 : prefabName.Trim().GetStableHashCode();
        }

        /// <summary>
        /// Validates an item prefab name against <see cref="ObjectDB.instance"/> before passing it to
        /// <see cref="VisEquipment"/> setters, falling back safely to a verified vanilla item or empty string
        /// so Valheim never emits "Missing attach item" warnings.
        /// </summary>
        public static string ResolveSafeVisItemName(string itemName, string fallbackItemName = "")
        {
            if (ObjectDB.instance == null)
            {
                return string.Empty;
            }

            if (!string.IsNullOrWhiteSpace(itemName))
            {
                string candidate = itemName.Trim();
                if (ObjectDB.instance.GetItemPrefab(candidate) != null)
                {
                    return candidate;
                }
            }

            if (!string.IsNullOrWhiteSpace(fallbackItemName))
            {
                string fallback = fallbackItemName.Trim();
                if (ObjectDB.instance.GetItemPrefab(fallback) != null)
                {
                    return fallback;
                }
            }

            return string.Empty;
        }

        /// <summary>
        /// Validates a synced item hash against <see cref="ObjectDB.instance"/> before attaching to
        /// <see cref="VisEquipment"/>, preserving intentional empty slots (0) and falling back safely to
        /// a verified vanilla item or 0 when missing.
        /// </summary>
        public static int ResolveSafeVisItemHash(int itemHash, string fallbackItemName = "")
        {
            if (itemHash == 0 || ObjectDB.instance == null)
            {
                return 0;
            }

            if (ObjectDB.instance.GetItemPrefab(itemHash) != null)
            {
                return itemHash;
            }

            string safeFallback = ResolveSafeVisItemName(fallbackItemName, string.Empty);
            return string.IsNullOrEmpty(safeFallback) ? 0 : safeFallback.GetStableHashCode();
        }

        /// <summary>
        /// Resolves a verified item prefab name via <see cref="ResolveSafeVisItemName"/> and returns its stable hash or 0.
        /// </summary>
        public static int ResolveSafeHashOrZero(string itemName, string fallbackItemName = "")
        {
            string safe = ResolveSafeVisItemName(itemName, fallbackItemName);
            return string.IsNullOrEmpty(safe) ? 0 : safe.GetStableHashCode();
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

            try
            {
                clone.name = $"DR_VikingProxy_{roleId}_{(string.IsNullOrEmpty(displayName) ? "Bot" : displayName)}";
                StripCloneInDependencyOrder(clone);
                Character.s_characters?.RemoveAll(c => c == null);

                VisEquipment visEq = clone.GetComponent<VisEquipment>() ?? clone.GetComponentInChildren<VisEquipment>(true);
                if (visEq != null)
                {
                    ZNetView dummy = EnsureDummyZeroZdoNetView();
                    visEq.m_nViewOverride = dummy;
                    visEq.m_nview = dummy;
                    visEq.m_isPlayer = true;
                    visEq.SetModel(0);
                    visEq.SetSkinColor(new Vector3(0.92f, 0.78f, 0.68f));
                    visEq.SetHairColor(HairPalette[Math.Abs(roleId + botId) % HairPalette.Length]);
                }

                Animator[] allAnimators = clone.GetComponentsInChildren<Animator>(true);
                Animator animator = null;
                for (int i = 0; i < allAnimators.Length; i++)
                {
                    Animator anim = allAnimators[i];
                    if (anim == null)
                    {
                        continue;
                    }

                    anim.fireEvents = false;
                    anim.applyRootMotion = false;
                    anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                    if (animator == null)
                    {
                        animator = anim;
                    }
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

                proxy.InitializeDesyncProfile(botId);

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
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.Visuals] Viking visual clone setup failed for '{displayName}', destroying clone and using procedural fallback: {ex.Message}");
                if (clone != null)
                {
                    UnityEngine.Object.Destroy(clone);
                }

                return CreateProceduralFallbackProxy(displayName, roleId, botId, spawnPos, spawnYaw);
            }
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

            if (_grappleRopeMaterial != null)
            {
                UnityEngine.Object.Destroy(_grappleRopeMaterial);
                _grappleRopeMaterial = null;
            }

            if (_stagingHolder != null)
            {
                UnityEngine.Object.Destroy(_stagingHolder);
                _stagingHolder = null;
            }

            if (_dummyNetViewHolder != null)
            {
                UnityEngine.Object.Destroy(_dummyNetViewHolder);
                _dummyNetViewHolder = null;
            }

            _dummyZeroZdoNetView = null;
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

            // Primary fallback: real zero-ZDO stripped Valheim silhouette prefab
            TryInstantiateStrippedFallbackPrefab(
                new[] { "armor_stand", "guard_stone", "piece_groundtorch_wood" },
                root.transform,
                Vector3.zero,
                Vector3.one);

            // Preserve WeaponArmPivot so FallbackArmPivot swing animation remains functional
            var pivotObj = new GameObject("WeaponArmPivot");
            pivotObj.transform.SetParent(root.transform, false);
            pivotObj.transform.localPosition = new Vector3(0.34f, 1.22f, 0.08f);

            GameObject armProp = TryInstantiateStrippedFallbackPrefab(
                new[] { "piece_walltorch", "SurtlingCore" },
                pivotObj.transform,
                new Vector3(0f, 0f, 0.28f),
                Vector3.one * 0.65f);
            if (armProp == null)
            {
                LineRenderer stave = pivotObj.AddComponent<LineRenderer>();
                stave.useWorldSpace = false;
                stave.positionCount = 2;
                stave.SetPosition(0, Vector3.zero);
                stave.SetPosition(1, new Vector3(0f, 0.65f, 0.30f));
                stave.startWidth = 0.07f;
                stave.endWidth = 0.05f;
                stave.startColor = cloakColor;
                stave.endColor = new Color(1f, 0.92f, 0.72f, 0.95f);
                stave.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                stave.receiveShadows = false;
                Material staveMat = CreateSolidMaterial(cloakColor);
                if (staveMat != null)
                {
                    stave.sharedMaterial = staveMat;
                }
            }

            // Role-tinted beacon Light + ParticleSystem fallback (non-primitive)
            var auraObj = new GameObject("RoleSpiritAura");
            auraObj.transform.SetParent(root.transform, false);
            auraObj.transform.localPosition = new Vector3(0f, 1.25f, 0f);

            Light beaconLight = auraObj.AddComponent<Light>();
            beaconLight.type = LightType.Point;
            beaconLight.color = cloakColor;
            beaconLight.range = 4.2f;
            beaconLight.intensity = 1.8f;

            ParticleSystem ps = auraObj.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = ps.main;
            main.loop = true;
            main.startLifetime = 0.85f;
            main.startSpeed = 0.45f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
            main.startColor = new Color(cloakColor.r, cloakColor.g, cloakColor.b, 0.90f);
            main.maxParticles = 32;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(14f);

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.28f;

            ParticleSystemRenderer psr = auraObj.GetComponent<ParticleSystemRenderer>();
            Material auraMat = CreateSolidMaterial(cloakColor);
            if (psr != null && auraMat != null)
            {
                psr.sharedMaterial = auraMat;
                psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }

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

            proxy.InitializeDesyncProfile(botId);
            ActiveProxies.Add(proxy);
            return proxy;
        }

        private static GameObject TryInstantiateStrippedFallbackPrefab(
            string[] candidateNames,
            Transform parent,
            Vector3 localPos,
            Vector3 localScale)
        {
            if (candidateNames == null || candidateNames.Length == 0)
            {
                return null;
            }

            GameObject prefab = null;
            for (int i = 0; i < candidateNames.Length; i++)
            {
                string candidate = candidateNames[i];
                if (string.IsNullOrEmpty(candidate))
                {
                    continue;
                }

                if (ZNetScene.instance != null)
                {
                    prefab = ZNetScene.instance.GetPrefab(candidate);
                }

                if (prefab == null && ObjectDB.instance != null)
                {
                    prefab = ObjectDB.instance.GetItemPrefab(candidate);
                }

                if (prefab != null)
                {
                    break;
                }
            }

            if (prefab == null)
            {
                return null;
            }

            GameObject staging = EnsureStagingHolder();
            if (staging == null)
            {
                return null;
            }

            GameObject clone = null;
            bool prevForceDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity, staging.transform);
                if (clone != null)
                {
                    StripFallbackPrefabComponents(clone);
                    clone.transform.SetParent(parent, false);
                    clone.transform.localPosition = localPos;
                    clone.transform.localRotation = Quaternion.identity;
                    clone.transform.localScale = localScale;
                    clone.SetActive(true);
                }
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevForceDisable;
            }

            return clone;
        }

        private static void StripFallbackPrefabComponents(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            StripFallbackComponentType<RandomMaterialValues>(root);
            StripFallbackComponentType<MaterialVariation>(root);
            StripFallbackComponentType<EffectArea>(root);
            StripFallbackComponentType<CinderSpawner>(root);

            Fireplace[] fireplaces = root.GetComponentsInChildren<Fireplace>(true);
            for (int i = 0; i < fireplaces.Length; i++)
            {
                Fireplace fp = fireplaces[i];
                if (fp != null)
                {
                    if (fp.m_enabledObject != null)
                    {
                        fp.m_enabledObject.SetActive(true);
                    }

                    UnityEngine.Object.DestroyImmediate(fp);
                }
            }

            StripFallbackComponentType<SmokeSpawner>(root);
            StripFallbackComponentType<ParticleMist>(root);
            StripFallbackComponentType<StationExtension>(root);
            StripFallbackComponentType<RuneStone>(root);
            StripFallbackComponentType<PrivateArea>(root);
            StripFallbackComponentType<TeleportWorld>(root);
            StripFallbackComponentType<Container>(root);
            StripFallbackComponentType<ArmorStand>(root);
            StripFallbackComponentType<ItemStand>(root);
            StripFallbackComponentType<ItemDrop>(root);
            StripFallbackComponentType<Switch>(root);
            StripFallbackComponentType<Demister>(root);
            StripFallbackComponentType<WispSpawner>(root);
            StripFallbackComponentType<TimedDestruction>(root);
            StripFallbackComponentType<StaticPhysics>(root);
            StripFallbackComponentType<Floating>(root);
            StripFallbackComponentType<ZSyncAnimation>(root);
            StripFallbackComponentType<ZSFX>(root);
            StripFallbackComponentType<WearNTear>(root);
            StripFallbackComponentType<Piece>(root);
            StripFallbackComponentType<ZSyncTransform>(root);
            StripFallbackComponentType<ZNetView>(root);
            StripFallbackComponentType<Joint>(root);
            StripFallbackComponentType<Collider>(root);
            StripFallbackComponentType<Rigidbody>(root);

            Animator[] animators = root.GetComponentsInChildren<Animator>(true);
            for (int i = 0; i < animators.Length; i++)
            {
                if (animators[i] != null)
                {
                    animators[i].fireEvents = false;
                    animators[i].applyRootMotion = false;
                }
            }
        }

        private static void StripFallbackComponentType<T>(GameObject root) where T : Component
        {
            T[] found = root.GetComponentsInChildren<T>(true);
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(found[i]);
                }
            }
        }

        private static Material CreateSolidMaterial(Color color)
        {
            Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard") ?? Shader.Find("Hidden/Internal-Colored");
            if (shader == null)
            {
                return null;
            }

            var mat = new Material(shader);
            mat.hideFlags = HideFlags.HideAndDontSave;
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

        private static ZNetView EnsureDummyZeroZdoNetView()
        {
            if (_dummyZeroZdoNetView != null && _dummyNetViewHolder != null)
            {
                if (_dummyNetViewHolder.activeSelf)
                {
                    _dummyNetViewHolder.SetActive(false);
                }

                return _dummyZeroZdoNetView;
            }

            if (_dummyNetViewHolder != null)
            {
                UnityEngine.Object.Destroy(_dummyNetViewHolder);
                _dummyNetViewHolder = null;
            }

            _dummyZeroZdoNetView = null;

            bool prevForceDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                _dummyNetViewHolder = new GameObject("DR_ZeroZdoNetViewHolder");
                _dummyNetViewHolder.SetActive(false);
                _dummyNetViewHolder.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(_dummyNetViewHolder);
                _dummyZeroZdoNetView = _dummyNetViewHolder.AddComponent<ZNetView>();
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevForceDisable;
            }

            return _dummyZeroZdoNetView;
        }
    }
}
