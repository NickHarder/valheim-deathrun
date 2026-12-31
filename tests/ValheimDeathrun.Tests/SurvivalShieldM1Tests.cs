#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ValheimDeathrun.Core;
using Xunit;

namespace ValheimDeathrun.Tests
{
    public class SurvivalShieldM1Tests
    {
        private sealed class StaticResolver : BaseAssemblyResolver
        {
            private readonly DefaultAssemblyResolver _inner = new DefaultAssemblyResolver();
            private readonly Dictionary<string, AssemblyDefinition> _cache = new Dictionary<string, AssemblyDefinition>(StringComparer.OrdinalIgnoreCase);
            private readonly string[] _dirs;

            public StaticResolver(params string[] dirs)
            {
                _dirs = dirs.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                foreach (var d in _dirs)
                {
                    _inner.AddSearchDirectory(d);
                }
            }

            public override AssemblyDefinition Resolve(AssemblyNameReference name)
                => Resolve(name, new ReaderParameters { AssemblyResolver = this, ReadSymbols = false });

            public override AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)
            {
                if (_cache.TryGetValue(name.Name, out var cached))
                {
                    return cached;
                }

                foreach (var dir in _dirs)
                {
                    string candidate = Path.Combine(dir, name.Name + ".dll");
                    if (File.Exists(candidate))
                    {
                        var asm = AssemblyDefinition.ReadAssembly(candidate, new ReaderParameters { AssemblyResolver = this, ReadSymbols = false });
                        _cache[name.Name] = asm;
                        return asm;
                    }
                }

                var resolved = _inner.Resolve(name, parameters);
                if (resolved != null)
                {
                    _cache[name.Name] = resolved;
                }
                return resolved!;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    foreach (var asm in _cache.Values)
                    {
                        asm.Dispose();
                    }
                    _cache.Clear();
                    _inner.Dispose();
                }
                base.Dispose(disposing);
            }
        }

        private static IEnumerable<TypeDefinition> CollectAllTypes(ModuleDefinition module)
        {
            var stack = new Stack<TypeDefinition>();
            foreach (var t in module.Types)
            {
                stack.Push(t);
            }

            while (stack.Count > 0)
            {
                var current = stack.Pop();
                yield return current;
                foreach (var nested in current.NestedTypes)
                {
                    stack.Push(nested);
                }
            }
        }

        private static (string DeclaringType, string MethodName, string[] ArgTypes) ExtractPatchTarget(TypeDefinition type)
        {
            string decl = string.Empty;
            string method = string.Empty;
            string[] argTypes = Array.Empty<string>();

            foreach (CustomAttribute attr in type.CustomAttributes)
            {
                if (attr.AttributeType.FullName != "HarmonyLib.HarmonyPatch")
                {
                    continue;
                }

                foreach (CustomAttributeArgument arg in attr.ConstructorArguments)
                {
                    if (arg.Value is TypeReference tr)
                    {
                        decl = tr.Name;
                    }
                    else if (arg.Value is string s && !string.IsNullOrEmpty(s))
                    {
                        method = s;
                    }
                    else if (arg.Value is CustomAttributeArgument[] arr)
                    {
                        argTypes = arr
                            .Select(a => (a.Value as TypeReference)?.FullName ?? string.Empty)
                            .ToArray();
                    }
                }
            }

            return (decl, method, argTypes);
        }

        // 1. Pure-C# Policy Tests: Vanilla Raid Suppression, Death Shield, Tamed Pets & Survival Vehicles
        [Fact]
        public void SurvivalShieldPolicy_VanillaRaidSuppression_OnlyOnServerDuringActiveMatch()
        {
            Assert.True(DeathrunSurvivalShieldPolicy.ShouldSuppressVanillaRaids(isMatchActive: true, isServer: true));
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldSuppressVanillaRaids(isMatchActive: true, isServer: false));
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldSuppressVanillaRaids(isMatchActive: false, isServer: true));
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldSuppressVanillaRaids(isMatchActive: false, isServer: false));
        }

        [Fact]
        public void SurvivalShieldPolicy_DeathShieldAndMinimapDeathPin_GuardsAllActiveFlags()
        {
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldActivateDeathShield(false, false, false));
            Assert.True(DeathrunSurvivalShieldPolicy.ShouldActivateDeathShield(true, false, false));
            Assert.True(DeathrunSurvivalShieldPolicy.ShouldActivateDeathShield(false, true, false));
            Assert.True(DeathrunSurvivalShieldPolicy.ShouldActivateDeathShield(false, false, true));

            Assert.True(DeathrunSurvivalShieldPolicy.ShouldBlockMinimapDeathPin(isDeathShieldActive: true, isDeathPinType: true));
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldBlockMinimapDeathPin(isDeathShieldActive: true, isDeathPinType: false));
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldBlockMinimapDeathPin(isDeathShieldActive: false, isDeathPinType: true));
        }

        [Fact]
        public void SurvivalShieldPolicy_TamedSurvivalPetsImmune_ButTaggedAsksvinRodeoMountsAndWildMobsExcluded()
        {
            // Tamed survival Boar/Wolf/Lox/Hen/Asksvin during match -> PROTECTED
            Assert.True(DeathrunSurvivalShieldPolicy.ShouldProtectTamedSurvivalPet(
                isMatchActive: true,
                isPlayer: false,
                isTamed: true,
                isAsksvinMount: false,
                isCourseOrSiegeMob: false));

            // Tagged Asksvin Rodeo mount (dr_rodeo_mount / DeathrunZdoKeys.AsksvinMount) -> NOT blocked as survival pet
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldProtectTamedSurvivalPet(
                isMatchActive: true,
                isPlayer: false,
                isTamed: true,
                isAsksvinMount: true,
                isCourseOrSiegeMob: true));

            // Wild creature -> NOT protected
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldProtectTamedSurvivalPet(
                isMatchActive: true,
                isPlayer: false,
                isTamed: false,
                isAsksvinMount: false,
                isCourseOrSiegeMob: false));

            // Player -> NOT treated as tamed pet
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldProtectTamedSurvivalPet(
                isMatchActive: true,
                isPlayer: true,
                isTamed: true,
                isAsksvinMount: false,
                isCourseOrSiegeMob: false));

            // Outside match -> NOT active
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldProtectTamedSurvivalPet(
                isMatchActive: false,
                isPlayer: false,
                isTamed: true,
                isAsksvinMount: false,
                isCourseOrSiegeMob: false));

            // SiegeMob targeting guard
            Assert.True(DeathrunSurvivalShieldPolicy.ShouldBlockSiegeMobTarget(isMatchActive: true, isSiegeMob: true, targetIsProtectedPet: true));
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldBlockSiegeMobTarget(isMatchActive: true, isSiegeMob: true, targetIsProtectedPet: false));
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldBlockSiegeMobTarget(isMatchActive: true, isSiegeMob: false, targetIsProtectedPet: true));
        }

        [Fact]
        public void SurvivalShieldPolicy_SurvivalVehiclesTombstonesAndGroundedSiegeStructures_ProtectedWhenUntagged()
        {
            Assert.True(DeathrunSurvivalShieldPolicy.ShouldProtectSurvivalVehicleOrTombstone(true, false, isVagon: true, isShip: false, isTombstone: false));
            Assert.True(DeathrunSurvivalShieldPolicy.ShouldProtectSurvivalVehicleOrTombstone(true, false, isVagon: false, isShip: true, isTombstone: false));
            Assert.True(DeathrunSurvivalShieldPolicy.ShouldProtectSurvivalVehicleOrTombstone(true, false, isVagon: false, isShip: false, isTombstone: true));

            // Course-tagged ships/pieces are NOT shielded as survival vehicles
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldProtectSurvivalVehicleOrTombstone(true, isCourseTagged: true, isVagon: false, isShip: true, isTombstone: false));
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldProtectSurvivalVehicleOrTombstone(false, false, isVagon: true, isShip: true, isTombstone: true));

            // OpenWorldSiege / OpenWorldRealVillage / Grounded Siege structure protection
            Assert.True(DeathrunSurvivalShieldPolicy.ShouldProtectOpenWorldOrGroundedStructure(
                true, DeathrunGameMode.DraugrSiege, isOpenWorldSiegeActive: true, DeathrunPlacementKind.OpenWorldHere, isCourseTagged: false));
            Assert.True(DeathrunSurvivalShieldPolicy.ShouldProtectOpenWorldOrGroundedStructure(
                true, DeathrunGameMode.DraugrSiege, isOpenWorldSiegeActive: false, DeathrunPlacementKind.GroundedLand, isCourseTagged: false));
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldProtectOpenWorldOrGroundedStructure(
                true, DeathrunGameMode.DraugrSiege, isOpenWorldSiegeActive: true, DeathrunPlacementKind.OpenWorldHere, isCourseTagged: true));
        }

        [Fact]
        public void ZdoKeyAllowlist_ContainsSiegeMobAndAsksvinMountAliases()
        {
            Assert.Equal("dr_siege_mob", DeathrunZdoKeys.SiegeMob);
            Assert.Equal("dr_rodeo_mount", DeathrunZdoKeys.AsksvinMount);
            Assert.Equal(DeathrunZdoKeys.RodeoMount, DeathrunZdoKeys.AsksvinMount);
            Assert.Contains(DeathrunZdoKeys.SiegeMob, DeathrunZdoKeys.AllAllowedKeys);
            Assert.Contains(DeathrunZdoKeys.AsksvinMount, DeathrunZdoKeys.AllAllowedKeys);
            Assert.Equal(new[] { "Wet", "Cold", "Freezing" }, DeathrunSurvivalShieldPolicy.WeatherDebuffNames);
        }

        // 2. Mono.Cecil Static Verification of M1 Harmony Patches & Exact Valheim 1.0 Signatures
        [Fact]
        public void M1HarmonyPatches_ExistInValheimDeathrunAndResolveInAssemblyValheim()
        {
            var (modPath, managedDir) = HookCheckTests.LocateArtifacts();
            using var resolver = new StaticResolver(Path.GetDirectoryName(modPath)!, managedDir);
            var rp = new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false };

            using var modAsm = AssemblyDefinition.ReadAssembly(modPath, rp);
            using var valheimAsm = AssemblyDefinition.ReadAssembly(Path.Combine(managedDir, "assembly_valheim.dll"), rp);

            var patchTypes = CollectAllTypes(modAsm.MainModule)
                .Select(t => (Type: t, Target: ExtractPatchTarget(t)))
                .Where(x => !string.IsNullOrEmpty(x.Target.DeclaringType) && !string.IsNullOrEmpty(x.Target.MethodName))
                .ToList();

            void AssertPatchedExact(string typeName, string methodName, params string[] expectedArgTypes)
            {
                // Verify target exists in Valheim 1.0 assembly_valheim.dll with exact parameter signature
                TypeDefinition? gameType = valheimAsm.MainModule.GetType(typeName);
                Assert.NotNull(gameType);
                MethodDefinition? gameMethod = gameType!.Methods.FirstOrDefault(m =>
                    m.Name == methodName &&
                    m.Parameters.Count == expectedArgTypes.Length &&
                    m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(expectedArgTypes));
                Assert.True(
                    gameMethod != null,
                    $"Valheim 1.0 assembly_valheim.dll missing exact target {typeName}.{methodName}({string.Join(", ", expectedArgTypes)}).");

                // Verify ValheimDeathrun.dll declares a [HarmonyPatch] matching that exact target
                bool modHasPatch = patchTypes.Any(p =>
                    p.Target.DeclaringType == typeName &&
                    p.Target.MethodName == methodName &&
                    p.Target.ArgTypes.SequenceEqual(expectedArgTypes));
                Assert.True(
                    modHasPatch,
                    $"ValheimDeathrun.dll missing [HarmonyPatch] for {typeName}.{methodName}({string.Join(", ", expectedArgTypes)}).");
            }

            // 1. Vanilla Raid Suppression (exact Valheim 1.0 method name: RandEventSystem.UpdateRandomEvent(float))
            AssertPatchedExact("RandEventSystem", "UpdateRandomEvent", "System.Single");

            // 2. Complete Player.OnDeath() Survival Leak Shield
            AssertPatchedExact(
                "Minimap",
                "AddPin",
                "UnityEngine.Vector3",
                "Minimap/PinType",
                "System.String",
                "System.Boolean",
                "System.Boolean",
                "System.Int64",
                "Splatform.PlatformUserID");
            AssertPatchedExact("PlayerProfile", "SetDeathPoint", "UnityEngine.Vector3");
            AssertPatchedExact("Skills", "OnDeath");
            AssertPatchedExact("Skills", "Clear");
            AssertPatchedExact("Player", "CreateTombStone");

            // 3. Tamed Survival Pet & Survival Vehicle Immunity + SiegeMob Targeting Guard
            AssertPatchedExact("Character", "Damage", "HitData");
            AssertPatchedExact("WearNTear", "RPC_Damage", "System.Int64", "HitData");
            AssertPatchedExact("Destructible", "Damage", "HitData");
            AssertPatchedExact("Destructible", "RPC_Damage", "System.Int64", "HitData");
            AssertPatchedExact("MonsterAI", "SetTarget", "Character");
            AssertPatchedExact("BaseAI", "IsEnemy", "Character", "Character");
        }

        [Fact]
        public void CharacterSnapshotService_ClearWeatherDebuffs_RemovesWetColdFreezingQuietly_AndUsesNoQueue()
        {
            var (modPath, managedDir) = HookCheckTests.LocateArtifacts();
            using var resolver = new StaticResolver(Path.GetDirectoryName(modPath)!, managedDir);
            using var modAsm = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            TypeDefinition? snapshotType = modAsm.MainModule.GetType("ValheimDeathrun.Combat.CharacterSnapshotService");
            Assert.NotNull(snapshotType);

            MethodDefinition? cctor = snapshotType!.Methods.FirstOrDefault(m => m.Name == ".cctor");
            Assert.NotNull(cctor);
            var cctorStrings = cctor!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Wet", cctorStrings);
            Assert.Contains("Cold", cctorStrings);
            Assert.Contains("Freezing", cctorStrings);

            MethodDefinition? clearMethod = snapshotType.Methods.FirstOrDefault(m => m.Name == "ClearWeatherDebuffs");
            Assert.NotNull(clearMethod);
            int removeStatusCalls = clearMethod!.Body.Instructions.Count(i =>
                i.Operand is MethodReference mr &&
                mr.DeclaringType.Name == "SEMan" &&
                mr.Name == "RemoveStatusEffect" &&
                mr.Parameters.Count == 2 &&
                mr.Parameters[0].ParameterType.FullName == "System.Int32" &&
                mr.Parameters[1].ParameterType.FullName == "System.Boolean");
            Assert.True(removeStatusCalls >= 3, $"Expected >= 3 SEMan.RemoveStatusEffect(int, bool) calls in ClearWeatherDebuffs, found {removeStatusCalls}.");

            // Verify zero System.Collections.Generic.Queue<T> in the entire mod assembly
            foreach (TypeDefinition t in CollectAllTypes(modAsm.MainModule))
            {
                foreach (MethodDefinition m in t.Methods)
                {
                    if (!m.HasBody) continue;
                    foreach (Instruction ins in m.Body.Instructions)
                    {
                        string? opText = ins.Operand?.ToString();
                        Assert.False(
                            opText != null && opText.Contains("System.Collections.Generic.Queue`1", StringComparison.Ordinal),
                            $"Forbidden Queue<T> reference in {t.FullName}.{m.Name}: {opText}");
                    }
                }
            }
        }

        [Fact]
        public void SurvivalShieldPolicy_ThermalStatusEffectBlocking_BlocksColdAndFreezingForPlayersDuringActiveMatch()
        {
            const int coldHash = 101;
            const int freezingHash = 202;
            const int wetHash = 303;

            Assert.True(DeathrunSurvivalShieldPolicy.ShouldBlockThermalStatusEffect(true, true, freezingHash, coldHash, freezingHash));
            Assert.True(DeathrunSurvivalShieldPolicy.ShouldBlockThermalStatusEffect(true, true, coldHash, coldHash, freezingHash));
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldBlockThermalStatusEffect(true, true, wetHash, coldHash, freezingHash));
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldBlockThermalStatusEffect(false, true, freezingHash, coldHash, freezingHash));
            Assert.False(DeathrunSurvivalShieldPolicy.ShouldBlockThermalStatusEffect(true, false, freezingHash, coldHash, freezingHash));
        }

        [Fact]
        public void Fix2DrHarmonyPatches_AndUiGuards_ResolveCleanlyInValheim10()
        {
            var (modPath, managedDir) = HookCheckTests.LocateArtifacts();
            using var resolver = new StaticResolver(Path.GetDirectoryName(modPath)!, managedDir);
            var rp = new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false };

            using var modAsm = AssemblyDefinition.ReadAssembly(modPath, rp);
            using var valheimAsm = AssemblyDefinition.ReadAssembly(Path.Combine(managedDir, "assembly_valheim.dll"), rp);

            var patchTypes = CollectAllTypes(modAsm.MainModule)
                .Select(t => (Type: t, Target: ExtractPatchTarget(t)))
                .Where(x => !string.IsNullOrEmpty(x.Target.DeclaringType) && !string.IsNullOrEmpty(x.Target.MethodName))
                .ToList();

            void AssertPatchedExact(string typeName, string methodName, params string[] expectedArgTypes)
            {
                TypeDefinition? gameType = valheimAsm.MainModule.GetType(typeName);
                Assert.NotNull(gameType);
                MethodDefinition? gameMethod = gameType!.Methods.FirstOrDefault(m =>
                    m.Name == methodName &&
                    m.Parameters.Count == expectedArgTypes.Length &&
                    m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(expectedArgTypes));
                Assert.True(
                    gameMethod != null,
                    $"Valheim 1.0 assembly_valheim.dll missing exact target {typeName}.{methodName}({string.Join(", ", expectedArgTypes)}).");

                bool modHasPatch = patchTypes.Any(p =>
                    p.Target.DeclaringType == typeName &&
                    p.Target.MethodName == methodName &&
                    p.Target.ArgTypes.SequenceEqual(expectedArgTypes));
                Assert.True(
                    modHasPatch,
                    $"ValheimDeathrun.dll missing [HarmonyPatch] for {typeName}.{methodName}({string.Join(", ", expectedArgTypes)}).");
            }

            // 1. Both Valheim 1.0 SEMan.AddStatusEffect overloads blocked for Cold/Freezing during active matches
            AssertPatchedExact("SEMan", "AddStatusEffect", "System.Int32", "System.Boolean", "System.Int32", "System.Single", "System.Int16");
            AssertPatchedExact("SEMan", "AddStatusEffect", "StatusEffect", "System.Boolean", "System.Int32", "System.Single", "System.Int16");

            // 2. Minimap.UpdateBiome suppressed while tactical radar is swapped
            AssertPatchedExact("Minimap", "UpdateBiome", "Player");

            // 3. DeathrunHudOverlay.OnGuiDraw gates all HUD/transient banners behind Menu.IsVisible()
            TypeDefinition? hudType = modAsm.MainModule.GetType("ValheimDeathrun.UI.DeathrunHudOverlay");
            Assert.NotNull(hudType);
            MethodDefinition? hudDraw = hudType!.Methods.FirstOrDefault(m => m.Name == "OnGuiDraw");
            Assert.NotNull(hudDraw);
            bool checksMenuVisible = hudDraw!.Body.Instructions.Any(i =>
                i.Operand is MethodReference mr &&
                mr.DeclaringType.Name == "Menu" &&
                mr.Name == "IsVisible");
            Assert.True(checksMenuVisible, "DeathrunHudOverlay.OnGuiDraw must suppress banners when Menu.IsVisible() is true.");

            // 4. DeathrunStateMachine.TickClient clears thermal debuffs quietly on active match ticks
            TypeDefinition? smType = modAsm.MainModule.GetType("ValheimDeathrun.Match.DeathrunStateMachine");
            Assert.NotNull(smType);
            MethodDefinition? tickClient = smType!.Methods.FirstOrDefault(m => m.Name == "TickClient");
            Assert.NotNull(tickClient);
            bool clearsThermalOnTick = tickClient!.Body.Instructions.Any(i =>
                i.Operand is MethodReference mr &&
                mr.DeclaringType.Name == "CharacterSnapshotService" &&
                mr.Name == "ClearThermalDebuffs");
            Assert.True(clearsThermalOnTick, "DeathrunStateMachine.TickClient must invoke CharacterSnapshotService.ClearThermalDebuffs.");

            // 5. DeathrunTacticalRadar suppresses vanilla m_biomeNameSmall text while swapped
            TypeDefinition? radarType = modAsm.MainModule.GetType("ValheimDeathrun.UI.DeathrunTacticalRadar");
            Assert.NotNull(radarType);
            bool referencesBiomeSmall = radarType!.Methods
                .Where(m => m.HasBody)
                .SelectMany(m => m.Body.Instructions)
                .Any(i => i.Operand is FieldReference fr && fr.DeclaringType.Name == "Minimap" && fr.Name == "m_biomeNameSmall");
            Assert.True(referencesBiomeSmall, "DeathrunTacticalRadar must hide/restore Minimap.m_biomeNameSmall while swapped.");
        }
    }
}
