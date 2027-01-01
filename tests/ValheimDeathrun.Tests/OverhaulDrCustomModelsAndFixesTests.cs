#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ValheimDeathrun.Core;
using Xunit;

namespace ValheimDeathrun.Tests
{
    public class OverhaulDrCustomModelsAndFixesTests
    {
        private static readonly string[] ExpectedCustomModelFiles =
        {
            "deathrun_frost_obelisk.obj",
            "deathrun_frost_obelisk_albedo.png",
            "deathrun_frost_obelisk_normal.png",
            "deathrun_frost_obelisk_emission.png",
            "deathrun_loki_pedestal.obj",
            "deathrun_loki_pedestal_albedo.png",
            "deathrun_loki_pedestal_normal.png",
            "deathrun_loki_pedestal_emission.png",
            "deathrun_glacier_floe_tile.obj",
            "deathrun_glacier_floe_tile_albedo.png",
            "deathrun_glacier_floe_tile_normal.png",
            "deathrun_glacier_floe_tile_emission.png",
            "deathrun_pendulum_axe_arch.obj",
            "deathrun_pendulum_axe_arch_albedo.png",
            "deathrun_pendulum_axe_arch_normal.png",
            "deathrun_pendulum_axe_arch_emission.png",
            "deathrun_siege_aegis_pyre.obj",
            "deathrun_siege_aegis_pyre_albedo.png",
            "deathrun_siege_aegis_pyre_normal.png",
            "deathrun_siege_aegis_pyre_emission.png"
        };

        [Fact]
        public void CustomModels_AllTwentyFilesExistOnDisk_AndMatchEmbeddedResourcesInCompiledDll()
        {
            Assert.Equal(20, ExpectedCustomModelFiles.Length);

            string repoRoot = HookCheckTests.FindRepoRoot();
            string customModelsDir = Path.Combine(repoRoot, "src", "ValheimDeathrun", "Assets", "CustomModels");
            Assert.True(Directory.Exists(customModelsDir), $"Missing CustomModels directory: {customModelsDir}");

            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });
            List<EmbeddedResource> embedded = modAssembly.MainModule.Resources
                .OfType<EmbeddedResource>()
                .ToList();

            byte[] pngSig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

            foreach (string fileName in ExpectedCustomModelFiles)
            {
                string diskPath = Path.Combine(customModelsDir, fileName);
                Assert.True(File.Exists(diskPath), $"Missing custom model file on disk: {diskPath}");

                byte[] diskBytes = File.ReadAllBytes(diskPath);
                Assert.True(diskBytes.Length > 32, $"Custom model file '{fileName}' appears unexpectedly empty.");

                EmbeddedResource? res = embedded.FirstOrDefault(r =>
                    r.Name.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(r.Name, fileName, StringComparison.OrdinalIgnoreCase));
                Assert.True(res != null, $"ValheimDeathrun.dll missing EmbeddedResource for '{fileName}'.");
                Assert.Equal(diskBytes, res!.GetResourceData());

                if (fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.Equal(pngSig, diskBytes.Take(8).ToArray());
                }
                else if (fileName.EndsWith(".obj", StringComparison.OrdinalIgnoreCase))
                {
                    string objText = Encoding.UTF8.GetString(diskBytes);
                    Assert.Contains("\nv ", objText, StringComparison.Ordinal);
                    Assert.Contains("\nvt ", objText, StringComparison.Ordinal);
                    Assert.Contains("\nvn ", objText, StringComparison.Ordinal);
                    Assert.Contains("\nf ", objText, StringComparison.Ordinal);
                }
            }
        }

        [Fact]
        public void DeathrunCustomModelBuilder_AndCourseWiring_PassStaticValheim10GuardrailAudit()
        {
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            TypeDefinition? builderType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunCustomModelBuilder");
            Assert.NotNull(builderType);

            var builderMethodNames = builderType!.Methods.Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
            Assert.Contains("CreateFrostObeliskInstance", builderMethodNames);
            Assert.Contains("CreateLokiPedestalInstance", builderMethodNames);
            Assert.Contains("CreateGlacierFloeTileInstance", builderMethodNames);
            Assert.Contains("CreatePendulumAxeArchInstance", builderMethodNames);
            Assert.Contains("CreateSiegeAegisPyreInstance", builderMethodNames);

            var allBuilderInstructions = builderType.Methods
                .Where(m => m.HasBody)
                .SelectMany(m => m.Body.Instructions)
                .ToList();

            var builderMethodRefs = allBuilderInstructions
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .ToList();

            var builderStrings = allBuilderInstructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);

            Assert.Contains(builderMethodRefs, m => m.DeclaringType.Name == "GUIManager" && m.Name == "IsHeadless");
            Assert.Contains(builderMethodRefs, m => m.Name == "set_hideFlags");
            Assert.Contains(builderMethodRefs, m => m.DeclaringType.Name == "Mesh" && m.Name == "RecalculateBounds");
            Assert.Contains(builderMethodRefs, m => m.DeclaringType.Name == "Mesh" && m.Name == "RecalculateTangents");
            Assert.Contains(builderMethodRefs, m => m.DeclaringType.Name == "Material" && m.Name == "HasProperty");
            Assert.Contains(builderMethodRefs, m => m.DeclaringType.Name == "Material" && m.Name == "EnableKeyword");
            Assert.Contains(builderMethodRefs, m => m.DeclaringType.Name == "ImageConversion" && m.Name == "LoadImage");
            Assert.Contains(builderMethodRefs, m => m.DeclaringType.Name == "LayerMask" && m.Name == "NameToLayer");

            foreach (string requiredProp in new[]
            {
                "deathrun_frost_obelisk",
                "deathrun_loki_pedestal",
                "deathrun_glacier_floe_tile",
                "deathrun_pendulum_axe_arch",
                "deathrun_siege_aegis_pyre",
                "stone_wall_2x1",
                "wood_pole_log_4",
                "piece",
                "_MainTex",
                "_Color",
                "_BumpMap",
                "_BumpScale",
                "_RippleDistance",
                "_ValueNoise",
                "_EmissionMap",
                "_EmissionColor",
                "_EMISSION"
            })
            {
                Assert.Contains(requiredProp, builderStrings);
            }

            // Confirm DeathrunCourseManager mounts all 5 custom 3D models
            TypeDefinition? courseMgr = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunCourseManager");
            Assert.NotNull(courseMgr);

            var courseMgrCalls = courseMgr!.Methods
                .Where(m => m.HasBody)
                .SelectMany(m => m.Body.Instructions)
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .ToList();

            Assert.Contains(courseMgrCalls, m =>
                m.DeclaringType.Name == "DeathrunCustomModelBuilder" &&
                m.Name == "CreateFrostObeliskInstance");
            Assert.Contains(courseMgrCalls, m =>
                m.DeclaringType.Name == "DeathrunCustomModelBuilder" &&
                m.Name == "CreateLokiPedestalInstance");
            Assert.Contains(courseMgrCalls, m =>
                m.DeclaringType.Name == "DeathrunCustomModelBuilder" &&
                m.Name == "CreateGlacierFloeTileInstance");
            Assert.Contains(courseMgrCalls, m =>
                m.DeclaringType.Name == "DeathrunCustomModelBuilder" &&
                m.Name == "CreatePendulumAxeArchInstance");
            Assert.Contains(courseMgrCalls, m =>
                m.DeclaringType.Name == "DeathrunCustomModelBuilder" &&
                m.Name == "CreateSiegeAegisPyreInstance");

            // Confirm DeathrunCombatFirewall suppresses vanilla MessageHud.QueueUnlockMsg during matches
            TypeDefinition? firewallType = modAssembly.MainModule.GetType("ValheimDeathrun.Combat.DeathrunCombatFirewall");
            Assert.NotNull(firewallType);
            Assert.Contains(firewallType!.NestedTypes, nt => nt.Name == "MessageHudQueueUnlockMsgPatch");

            // Confirm ZERO Queue<T> and ZERO GameObject.CreatePrimitive anywhere in compiled mod
            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                foreach (FieldDefinition field in type.Fields)
                {
                    Assert.DoesNotContain("System.Collections.Generic.Queue", field.FieldType.FullName, StringComparison.Ordinal);
                }

                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody)
                    {
                        continue;
                    }

                    foreach (VariableDefinition variable in method.Body.Variables)
                    {
                        Assert.DoesNotContain("System.Collections.Generic.Queue", variable.VariableType.FullName, StringComparison.Ordinal);
                    }

                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        string opText = instr.Operand?.ToString() ?? string.Empty;
                        Assert.DoesNotContain("System.Collections.Generic.Queue", opText, StringComparison.Ordinal);
                        if (instr.Operand is MethodReference mr)
                        {
                            Assert.False(
                                mr.DeclaringType.Name == "GameObject" && mr.Name == "CreatePrimitive",
                                $"Forbidden GameObject.CreatePrimitive call found in {type.FullName}.{method.Name}.");
                        }
                    }
                }
            }
        }

        [Fact]
        public void GlacierSpleefLocator_RejectsSwampAndMistlands_SeatsWaterLevelAt3095m_AndPrefersArcticWater()
        {
            // Pure-C# coastal biome filtering & water-level Spleef origin math
            Assert.True(DeathrunGroundedMath.IsForbiddenCoastalBiomeName("Swamp"));
            Assert.True(DeathrunGroundedMath.IsForbiddenCoastalBiomeName("Mistlands"));
            Assert.False(DeathrunGroundedMath.IsForbiddenCoastalBiomeName("DeepNorth"));
            Assert.False(DeathrunGroundedMath.IsForbiddenCoastalBiomeName("Mountain"));
            Assert.False(DeathrunGroundedMath.IsForbiddenCoastalBiomeName("Ocean"));
            Assert.False(DeathrunGroundedMath.IsForbiddenCoastalBiomeName("Meadows"));
            Assert.False(DeathrunGroundedMath.IsForbiddenCoastalBiomeName("BlackForest"));

            Assert.True(DeathrunGroundedMath.ScoreCoastalBiomePreference("Swamp", isGlacierSpleef: true) < 0f);
            Assert.True(DeathrunGroundedMath.ScoreCoastalBiomePreference("Mistlands", isGlacierSpleef: true) < 0f);
            Assert.True(
                DeathrunGroundedMath.ScoreCoastalBiomePreference("DeepNorth", isGlacierSpleef: true) >
                DeathrunGroundedMath.ScoreCoastalBiomePreference("Mountain", isGlacierSpleef: true));
            Assert.True(
                DeathrunGroundedMath.ScoreCoastalBiomePreference("Mountain", isGlacierSpleef: true) >
                DeathrunGroundedMath.ScoreCoastalBiomePreference("Ocean", isGlacierSpleef: true));
            Assert.True(
                DeathrunGroundedMath.ScoreCoastalBiomePreference("Ocean", isGlacierSpleef: true) > 0f);

            // Top playable tier sits at 30.95m (~0.95m above Valheim's 30.0m ocean surface)
            Assert.Equal(30.95f, DeathrunGroundedMath.SpleefTopTierWaterLevelY, 2);
            var waterLevelGrid = new DerbyGridSimulation(
                originX: 3200f,
                baseY: DeathrunGroundedMath.SpleefWaterLevelOriginY,
                originZ: -3200f,
                layoutKind: DerbyGridLayoutKind.ShatterRink);
            Assert.Equal(30.95f, waterLevelGrid.GetCell(0, 5, 5).WorldY, 2);

            DeathrunGroundedMath.ResolveDynamicKillFloors(
                DeathrunGameMode.RunicSpleef,
                DeathrunGroundedMath.SpleefWaterLevelOriginY,
                DeathrunPlacementKind.CoastalBayColiseum,
                out float killY,
                out float derbyKillY);
            Assert.Equal(DeathrunGroundedMath.SpleefWaterLevelKillFloorY, killY, 2);
            Assert.Equal(DeathrunGroundedMath.SpleefWaterLevelKillFloorY, derbyKillY, 2);
            Assert.True(derbyKillY < DeathrunGroundedMath.OceanWaterLevelY);

            // Static CIL check: DeathrunGroundedLocator enforces neighborhood Swamp/Mistlands rejection
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });
            TypeDefinition? locatorType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunGroundedLocator");
            Assert.NotNull(locatorType);

            MethodDefinition? neighborCheck = locatorType!.Methods.FirstOrDefault(m => m.Name == "HasForbiddenCoastalBiomeInNeighborhood");
            Assert.NotNull(neighborCheck);
            Assert.True(neighborCheck!.HasBody);

            var neighborFloats = neighborCheck.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(40f, neighborFloats);

            MethodDefinition? coastalMethod = locatorType.Methods.FirstOrDefault(m => m.Name == "TryFindCoastalFjordSite");
            Assert.NotNull(coastalMethod);
            var coastalCalls = coastalMethod!.Body.Instructions
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .Select(m => m.Name)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("HasForbiddenCoastalBiomeInNeighborhood", coastalCalls);
            Assert.Contains("ScoreCoastalBiomePreference", coastalCalls);
        }

        [Fact]
        public void AllBuiltInBlueprints_ContainZeroPieceIcecube_CleanBifrostViaduct_AndShatterRinkWatchtowersAreCleanlyCapped()
        {
            string coursesDir = GetDefaultCoursesDir();
            string[] blueprintFiles = Directory.GetFiles(coursesDir, "*.blueprint");
            Assert.NotEmpty(blueprintFiles);

            foreach (string bpPath in blueprintFiles)
            {
                string courseName = Path.GetFileNameWithoutExtension(bpPath);
                string bpText = File.ReadAllText(bpPath, Encoding.UTF8);
                ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(bpText, courseName);

                int iceCubeCount = bp.Pieces.Count(p =>
                    string.Equals(p.PrefabName, "piece_icecube", StringComparison.OrdinalIgnoreCase));
                Assert.Equal(0, iceCubeCount);
            }

            // BifrostRun: zero detached floating blackmarble_arch, zero sideways woodwall parapet slabs,
            // uses low stone crenellated stone_wall_1x1 parapet blocks instead
            ParsedBlueprint bifrostBp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(coursesDir, "BifrostRun.blueprint"), Encoding.UTF8),
                "BifrostRun");
            Assert.DoesNotContain(bifrostBp.Pieces, p =>
                string.Equals(p.PrefabName, "blackmarble_arch", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(bifrostBp.Pieces, p =>
                string.Equals(p.PrefabName, "woodwall", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(bifrostBp.Pieces, p =>
                string.Equals(p.PrefabName, "stone_wall_1x1", StringComparison.OrdinalIgnoreCase));

            // DeepNorthShatterRink: all 4 corner watchtower tops and 4 cardinal buttress tops use stone_pillar,
            // with no clipping groundtorch perched on top of the obelisk mount points
            string shatterPath = Path.Combine(coursesDir, "DeepNorthShatterRink.blueprint");
            ParsedBlueprint shatterBp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(shatterPath, Encoding.UTF8),
                "DeepNorthShatterRink");

            foreach (float cx in new[] { -26f, 26f })
            {
                foreach (float cz in new[] { -26f, 26f })
                {
                    Assert.Contains(shatterBp.Pieces, p =>
                        string.Equals(p.PrefabName, "stone_pillar", StringComparison.OrdinalIgnoreCase) &&
                        Math.Abs(p.PosX - cx) < 0.01f &&
                        Math.Abs(p.PosY - 26f) < 0.01f &&
                        Math.Abs(p.PosZ - cz) < 0.01f);

                    Assert.DoesNotContain(shatterBp.Pieces, p =>
                        string.Equals(p.PrefabName, "piece_groundtorch_blue", StringComparison.OrdinalIgnoreCase) &&
                        Math.Abs(p.PosX - cx) < 0.01f &&
                        Math.Abs(p.PosY - 27.5f) < 0.01f &&
                        Math.Abs(p.PosZ - cz) < 0.01f);
                }
            }

            foreach (var (bx, bz) in new[] { (-26f, 0f), (26f, 0f), (0f, 26f), (0f, -26f) })
            {
                Assert.Contains(shatterBp.Pieces, p =>
                    string.Equals(p.PrefabName, "stone_pillar", StringComparison.OrdinalIgnoreCase) &&
                    Math.Abs(p.PosX - bx) < 0.01f &&
                    Math.Abs(p.PosY - 16f) < 0.01f &&
                    Math.Abs(p.PosZ - bz) < 0.01f);

                Assert.DoesNotContain(shatterBp.Pieces, p =>
                    string.Equals(p.PrefabName, "piece_groundtorch_blue", StringComparison.OrdinalIgnoreCase) &&
                    Math.Abs(p.PosX - bx) < 0.01f &&
                    Math.Abs(p.PosY - 17.5f) < 0.01f &&
                    Math.Abs(p.PosZ - bz) < 0.01f);
            }
        }

        [Fact]
        public void MeadhallHoldout_HasNoSpawnBrazierWithin4Meters_AndNoFreestandingDoorOrGate()
        {
            string coursesDir = GetDefaultCoursesDir();

            foreach (string siegeCourse in new[] { "MeadhallHoldout", "AshlandsCharredBastion" })
            {
                string bpPath = Path.Combine(coursesDir, siegeCourse + ".blueprint");
                ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(
                    File.ReadAllText(bpPath, Encoding.UTF8),
                    siegeCourse);

                foreach (BlueprintPieceRow piece in bp.Pieces)
                {
                    if (piece.PrefabName.IndexOf("brazier", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        float distXz = (float)Math.Sqrt((piece.PosX * piece.PosX) + (piece.PosZ * piece.PosZ));
                        Assert.True(
                            distXz >= 4.0f,
                            $"Siege blueprint '{siegeCourse}' has burning brazier '{piece.PrefabName}' at ({piece.PosX},{piece.PosY},{piece.PosZ}), only {distXz:0.00}m from (0,1,0) defender spawn.");
                    }
                }
            }

            ParsedBlueprint meadhall = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(coursesDir, "MeadhallHoldout.blueprint"), Encoding.UTF8),
                "MeadhallHoldout");

            Assert.DoesNotContain(meadhall.Pieces, p =>
                string.Equals(p.PrefabName, "wood_door", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.PrefabName, "wood_gate", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.PrefabName, "darkwood_gate", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void DeathrunTacticalRadar_HidesAndRestoresVanillaSmallMapPins()
        {
            var (modPath, managedDir) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });
            using var valheimAssembly = AssemblyDefinition.ReadAssembly(
                Path.Combine(managedDir, "assembly_valheim.dll"),
                new ReaderParameters { ReadSymbols = false });

            TypeDefinition? minimapType = valheimAssembly.MainModule.GetType("Minimap");
            Assert.NotNull(minimapType);
            Assert.Contains(minimapType!.Fields, f => f.Name == "m_pinRootSmall");
            Assert.Contains(minimapType.Fields, f => f.Name == "m_pinNameRootSmall");

            TypeDefinition? radarType = modAssembly.MainModule.GetType("ValheimDeathrun.UI.DeathrunTacticalRadar");
            Assert.NotNull(radarType);

            MethodDefinition? suppressPins = radarType!.Methods.FirstOrDefault(m => m.Name == "SuppressVanillaSmallPins");
            Assert.NotNull(suppressPins);
            Assert.True(suppressPins!.HasBody);

            var suppressFields = suppressPins.Body.Instructions
                .Select(i => i.Operand)
                .OfType<FieldReference>()
                .Select(f => f.DeclaringType.Name + "." + f.Name)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Minimap.m_pinRootSmall", suppressFields);
            Assert.Contains("Minimap.m_pinNameRootSmall", suppressFields);

            MethodDefinition? restoreMap = radarType.Methods.FirstOrDefault(m => m.Name == "RestoreOriginalMap");
            Assert.NotNull(restoreMap);
            Assert.True(restoreMap!.HasBody);

            var restoreFields = restoreMap.Body.Instructions
                .Select(i => i.Operand)
                .OfType<FieldReference>()
                .Select(f => f.DeclaringType.Name + "." + f.Name)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Minimap.m_pinRootSmall", restoreFields);
            Assert.Contains("Minimap.m_pinNameRootSmall", restoreFields);
        }

        private static IEnumerable<TypeDefinition> CollectAllTypes(ModuleDefinition module)
        {
            foreach (TypeDefinition type in module.Types)
            {
                yield return type;
                foreach (TypeDefinition nested in CollectNestedTypes(type))
                {
                    yield return nested;
                }
            }
        }

        private static IEnumerable<TypeDefinition> CollectNestedTypes(TypeDefinition parent)
        {
            foreach (TypeDefinition nested in parent.NestedTypes)
            {
                yield return nested;
                foreach (TypeDefinition child in CollectNestedTypes(nested))
                {
                    yield return child;
                }
            }
        }

        private static string GetDefaultCoursesDir()
        {
            string repoRoot = HookCheckTests.FindRepoRoot();
            return Path.Combine(repoRoot, "src", "ValheimDeathrun", "Arena", "DefaultCourses");
        }
    }
}
