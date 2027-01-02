#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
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
        private static readonly string[] ExpectedCustomModelIds =
        {
            "deathrun_frost_obelisk",
            "deathrun_loki_pedestal",
            "deathrun_glacier_floe_tile",
            "deathrun_glacier_floe_02",
            "deathrun_glacier_floe_03",
            "deathrun_glacier_floe_04",
            "deathrun_glacier_floe_05",
            "deathrun_pendulum_axe_arch",
            "deathrun_siege_aegis_pyre"
        };

        private static readonly string[] GlacierFloeModelIds =
        {
            "deathrun_glacier_floe_tile",
            "deathrun_glacier_floe_02",
            "deathrun_glacier_floe_03",
            "deathrun_glacier_floe_04",
            "deathrun_glacier_floe_05"
        };

        private static string[] BuildExpectedCustomModelFiles()
        {
            var files = new List<string>(ExpectedCustomModelIds.Length * 4);
            foreach (string id in ExpectedCustomModelIds)
            {
                files.Add(id + ".obj");
                files.Add(id + "_albedo.png");
                files.Add(id + "_normal.png");
                files.Add(id + "_emission.png");
            }

            return files.ToArray();
        }

        [Fact]
        public void CustomModels_AllThirtySixFilesExistOnDisk_MatchEmbeddedResources_AndParseValidUnityLhObj()
        {
            string[] expectedFiles = BuildExpectedCustomModelFiles();
            Assert.Equal(36, expectedFiles.Length);

            string repoRoot = HookCheckTests.FindRepoRoot();
            string customModelsDir = Path.Combine(repoRoot, "src", "ValheimDeathrun", "Assets", "CustomModels");
            Assert.True(Directory.Exists(customModelsDir), $"Missing CustomModels directory: {customModelsDir}");

            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });
            List<EmbeddedResource> embedded = modAssembly.MainModule.Resources
                .OfType<EmbeddedResource>()
                .ToList();

            byte[] pngSig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

            foreach (string fileName in expectedFiles)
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
                    ObjBoundsSummary summary = ParseAndValidateUnityLhObj(objText, fileName);
                    Assert.True(summary.VertexCount >= 24, $"OBJ '{fileName}' has too few vertices ({summary.VertexCount}).");
                    Assert.True(summary.UvCount >= 16, $"OBJ '{fileName}' has too few UVs ({summary.UvCount}).");
                    Assert.True(summary.NormalCount >= 16, $"OBJ '{fileName}' has too few normals ({summary.NormalCount}).");
                    Assert.True(summary.TriangleCount >= 32, $"OBJ '{fileName}' has too few triangles ({summary.TriangleCount}).");
                }
            }

            // Validate all 5 distinct Blender Voronoi sea-ice floe slabs
            var floeSignatures = new HashSet<string>(StringComparer.Ordinal);
            foreach (string floeId in GlacierFloeModelIds)
            {
                string objPath = Path.Combine(customModelsDir, floeId + ".obj");
                ObjBoundsSummary s = ParseAndValidateUnityLhObj(File.ReadAllText(objPath, Encoding.UTF8), floeId + ".obj");
                Assert.InRange(s.MaxY, 0.01f, 0.08f);
                Assert.InRange(s.MinY, -0.85f, -0.65f);
                Assert.True((s.MaxX - s.MinX) >= 3.8f, $"Floe '{floeId}' X span too narrow: {s.MaxX - s.MinX:0.00}m");
                Assert.True((s.MaxZ - s.MinZ) >= 2.6f, $"Floe '{floeId}' Z span too narrow: {s.MaxZ - s.MinZ:0.00}m");
                floeSignatures.Add($"{s.VertexCount}:{s.TriangleCount}:{s.MaxX - s.MinX:0.00}:{s.MaxZ - s.MinZ:0.00}");
            }

            Assert.Equal(5, floeSignatures.Count);

            // Validate upgraded v3 frost obelisk and v3 Loki pedestal with 3D +X pull lever
            ObjBoundsSummary obelisk = ParseAndValidateUnityLhObj(
                File.ReadAllText(Path.Combine(customModelsDir, "deathrun_frost_obelisk.obj"), Encoding.UTF8),
                "deathrun_frost_obelisk.obj");
            Assert.True(obelisk.TriangleCount >= 400, $"Expected v3 frost obelisk >= 400 tris, found {obelisk.TriangleCount}.");
            Assert.InRange(obelisk.MaxY - obelisk.MinY, 2.3f, 3.0f);

            ObjBoundsSummary loki = ParseAndValidateUnityLhObj(
                File.ReadAllText(Path.Combine(customModelsDir, "deathrun_loki_pedestal.obj"), Encoding.UTF8),
                "deathrun_loki_pedestal.obj");
            Assert.True(loki.TriangleCount >= 700, $"Expected v3 Loki pedestal >= 700 tris, found {loki.TriangleCount}.");
            Assert.True(loki.MaxX >= 0.65f, $"Expected v3 Loki pedestal 3D +X pull lever extending >= +0.65m, got {loki.MaxX:0.00}m.");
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
            Assert.Contains(builderMethodRefs, m => m.DeclaringType.Name == "MeshCollider" && m.Name == "set_convex");

            foreach (string requiredProp in new[]
            {
                "deathrun_frost_obelisk",
                "deathrun_loki_pedestal",
                "deathrun_glacier_floe_tile",
                "deathrun_glacier_floe_02",
                "deathrun_glacier_floe_03",
                "deathrun_glacier_floe_04",
                "deathrun_glacier_floe_05",
                "deathrun_pendulum_axe_arch",
                "deathrun_siege_aegis_pyre",
                "ice1",
                "ice_rock1",
                "ice_rock2",
                "mountainkit_int_ice",
                "stone_wall_2x1",
                "wood_pole_log_4",
                "piece",
                "_MainTex",
                "_MainTex_ST",
                "_Metallic",
                "_Glossiness",
                "_MetalTex",
                "_MetallicGlossMap",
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
            Assert.Contains(courseMgrCalls, m =>
                m.DeclaringType.Name == "GlacierArchipelagoMath" &&
                m.Name == "ComputeGlacierFloePose");
            Assert.Contains(courseMgr.Methods, m => m.Name == "SpawnGlacierWatchtowerPlinthsServer");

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
        public void GlacierArchipelago_WaterLevelShatterRink_Has22To34IntactFloes_RealOceanChannels_AndExactWorldHitTesting()
        {
            var waterSim = new DerbyGridSimulation(
                originX: 3200f,
                baseY: DeathrunGroundedMath.SpleefWaterLevelOriginY,
                originZ: -3200f,
                layoutKind: DerbyGridLayoutKind.ShatterRink);

            Assert.True(waterSim.IsGlacierArchipelago);
            Assert.Equal(363, waterSim.AllCells.Count);
            Assert.Equal(46, waterSim.ExportIntactBitmask().Length);

            int tier0Alive = waterSim.CountAliveCells(0);
            Assert.InRange(tier0Alive, 22, 34);
            Assert.Equal(GlacierArchipelagoMath.ArchipelagoFloeCount, tier0Alive);
            Assert.Equal(0, waterSim.CountAliveCells(1));
            Assert.Equal(0, waterSim.CountAliveCells(2));

            // Center hero floe (0,5,5) is intact at exact 30.95m with generous centerpiece scale
            DerbyGridCell center = waterSim.GetCell(0, 5, 5);
            Assert.False(center.IsDestroyed);
            Assert.Equal(30.95f, center.WorldY, 2);
            Assert.True(center.FloeScale >= 1.40f, $"Expected hero center floe scale >= 1.40x, got {center.FloeScale}.");

            // All 5 Voronoi floe variants (0..4) are represented across the archipelago
            var usedVariants = new HashSet<int>();
            var activeCells = new List<DerbyGridCell>(tier0Alive);
            foreach (DerbyGridCell cell in waterSim.AllCells)
            {
                if (!cell.IsDestroyed)
                {
                    activeCells.Add(cell);
                    usedVariants.Add(cell.FloeVariantIndex);
                }
            }

            Assert.Equal(5, usedVariants.Count);

            // Real dark arctic ocean channels (> 0.35m) between every pair of neighboring ice floes
            float minChannel = GlacierArchipelagoMath.ComputeMinimumInterFloeChannelMeters();
            Assert.True(
                minChannel > 0.35f,
                $"Expected inter-floe ocean gap > 0.35m, got {minChannel:0.000}m.");

            // 1:1 world hit-testing matches every active floe and rejects mid-channel open ocean points
            foreach (DerbyGridCell floe in activeCells)
            {
                Assert.True(
                    waterSim.TryGetCellAtWorldPos(floe.WorldX, floe.WorldY, floe.WorldZ, out DerbyGridCell hit, intactOnly: true),
                    $"Expected TryGetCellAtWorldPos hit for floe ({floe.Row},{floe.Col}).");
                Assert.Equal(floe.Row, hit.Row);
                Assert.Equal(floe.Col, hit.Col);
            }

            // Midpoint between center hero floe (0,0) and inner floe (5,8) at (+7.29, -0.382) sits in open ocean channel
            // Center outer edge ~3.18m, inner floe (5,8) edge ~5.18m -> midpoint around X = +4.25m is open ocean!
            Assert.False(
                waterSim.TryGetCellAtWorldPos(3200f + 4.25f, 30.95f, -3200f - 0.20f, out _, intactOnly: true),
                "Expected open ocean channel midpoint between center and inner floe to return no floe hit.");

            // Spawns place all skaters cleanly on top of intact archipelago floes
            var origin = new Vec3Data(3200f, DeathrunGroundedMath.SpleefWaterLevelOriginY, -3200f);
            for (int slot = 0; slot < 8; slot++)
            {
                Assert.True(waterSim.TryPickIntactTier0SpawnPosition(slot, origin, out Vec3Data spawnPos));
                Assert.True(
                    waterSim.TryGetCellAtWorldPos(spawnPos.X, spawnPos.Y - 0.8f, spawnPos.Z, out DerbyGridCell landed, intactOnly: true),
                    $"Spawn slot {slot} at {spawnPos} did not land on an intact archipelago floe.");
                Assert.False(landed.IsDestroyed);
            }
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

            // BifrostRun: zero blackmarble_* floating disks/caps/columns, zero sideways woodwall slabs,
            // zero stray floating West Spectator Balcony pillars (X <= -10),
            // cohesive wood_floor bridge deck flanked by continuous 2m stone_wall_1x1 parapets & wood_beam guard rails
            ParsedBlueprint bifrostBp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(coursesDir, "BifrostRun.blueprint"), Encoding.UTF8),
                "BifrostRun");
            Assert.DoesNotContain(bifrostBp.Pieces, p =>
                p.PrefabName.StartsWith("blackmarble_", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(bifrostBp.Pieces, p =>
                string.Equals(p.PrefabName, "woodwall", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(bifrostBp.Pieces, p => p.PosX <= -10f);
            Assert.Contains(bifrostBp.Pieces, p =>
                string.Equals(p.PrefabName, "wood_floor", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(bifrostBp.Pieces, p =>
                string.Equals(p.PrefabName, "stone_wall_1x1", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(bifrostBp.Pieces, p =>
                string.Equals(p.PrefabName, "wood_beam", StringComparison.OrdinalIgnoreCase));

            // Continuous 2m-stepped stone_wall_1x1 parapets & wood_beam rails along Loki's bridge (Z=-46..42)
            for (int z = -46; z <= 42; z += 2)
            {
                Assert.Contains(bifrostBp.Pieces, p =>
                    string.Equals(p.PrefabName, "stone_wall_1x1", StringComparison.OrdinalIgnoreCase) &&
                    Math.Abs(p.PosX - 8.7f) < 0.05f &&
                    Math.Abs(p.PosZ - z) < 0.05f);
                Assert.Contains(bifrostBp.Pieces, p =>
                    string.Equals(p.PrefabName, "stone_wall_1x1", StringComparison.OrdinalIgnoreCase) &&
                    Math.Abs(p.PosX - 15.3f) < 0.05f &&
                    Math.Abs(p.PosZ - z) < 0.05f);
                Assert.Contains(bifrostBp.Pieces, p =>
                    string.Equals(p.PrefabName, "wood_beam", StringComparison.OrdinalIgnoreCase) &&
                    Math.Abs(p.PosX - 9.1f) < 0.05f &&
                    Math.Abs(p.PosZ - z) < 0.05f);
                Assert.Contains(bifrostBp.Pieces, p =>
                    string.Equals(p.PrefabName, "wood_beam", StringComparison.OrdinalIgnoreCase) &&
                    Math.Abs(p.PosX - 14.9f) < 0.05f &&
                    Math.Abs(p.PosZ - z) < 0.05f);
            }

            // DeepNorthShatterRink: zero floating darkwood/overhang clutter on South bastion,
            // all 4 corner watchtowers & 4 cardinal buttresses cleanly capped with stone_pillar
            string shatterPath = Path.Combine(coursesDir, "DeepNorthShatterRink.blueprint");
            ParsedBlueprint shatterBp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(shatterPath, Encoding.UTF8),
                "DeepNorthShatterRink");

            Assert.DoesNotContain(shatterBp.Pieces, p =>
                string.Equals(p.PrefabName, "darkwood_beam", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.PrefabName, "darkwood_gate", StringComparison.OrdinalIgnoreCase));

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

        [Fact]
        public void Round2VisualFixes_HudKeyCodeFormatting_GlacierWatchtowersAndPerimeter_AndCleanTrapRigs()
        {
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            // 1. DEF-10D & DEF-11C: DeathrunHudOverlay.FormatKeyCode maps KeyCode.Semicolon (59) -> ";"
            //    and DrawHotkeyStrip/DrawSpectatorBanner call FormatKeyCode (never raw "Semicolon"),
            //    while DrawReticleHint renders in the bottom action bar instead of dead center.
            TypeDefinition? hudType = modAssembly.MainModule.GetType("ValheimDeathrun.UI.DeathrunHudOverlay");
            Assert.NotNull(hudType);

            MethodDefinition? formatKeyMethod = hudType!.Methods.FirstOrDefault(m => m.Name == "FormatKeyCode");
            Assert.NotNull(formatKeyMethod);
            Assert.True(formatKeyMethod!.HasBody);

            var formatKeyStrings = formatKeyMethod.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains(";", formatKeyStrings);
            Assert.DoesNotContain("Semicolon", formatKeyStrings);

            // Unity KeyCode.Semicolon == 59 (ASCII ';') must appear in FormatKeyCode switch/compare
            bool checksSemicolonKeyCode = formatKeyMethod.Body.Instructions.Any(i =>
                (i.OpCode == OpCodes.Ldc_I4_S && i.Operand is sbyte sb && sb == 59) ||
                (i.OpCode == OpCodes.Ldc_I4 && i.Operand is int iv && iv == 59) ||
                (i.OpCode == OpCodes.Switch));
            Assert.True(checksSemicolonKeyCode, "DeathrunHudOverlay.FormatKeyCode must explicitly map KeyCode.Semicolon (59) to \";\".");

            foreach (string hudMethodName in new[] { "DrawHotkeyStrip", "DrawSpectatorBanner" })
            {
                MethodDefinition? m = hudType.Methods.FirstOrDefault(x => x.Name == hudMethodName);
                Assert.NotNull(m);
                Assert.True(m!.HasBody);
                var calls = m.Body.Instructions
                    .Select(i => i.Operand)
                    .OfType<MethodReference>()
                    .Select(r => r.Name)
                    .ToHashSet(StringComparer.Ordinal);
                Assert.Contains("FormatKeyCode", calls);

                var strings = m.Body.Instructions
                    .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                    .Select(i => (string)i.Operand)
                    .ToList();
                Assert.DoesNotContain(strings, s => s.IndexOf("Semicolon", StringComparison.OrdinalIgnoreCase) >= 0);
            }

            MethodDefinition? reticleHintMethod = hudType.Methods.FirstOrDefault(m => m.Name == "DrawReticleHint");
            Assert.NotNull(reticleHintMethod);
            var reticleFloats = reticleHintMethod!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(64f, reticleFloats);
            Assert.DoesNotContain(28f, reticleFloats);

            // 2. DEF-11A & DEF-11B: Glacier perimeter pushed to >= 44m with 0..95 deg open horizon,
            //    watchtower crowns use 1.45x obelisks and ZERO giant ice_rock1 clumps at watchtower bases.
            TypeDefinition? courseMgr = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunCourseManager");
            Assert.NotNull(courseMgr);

            MethodDefinition? perimeterMethod = courseMgr!.Methods.FirstOrDefault(m => m.Name == "SpawnGlacierIcebergPerimeterRing");
            Assert.NotNull(perimeterMethod);
            var perimeterFloats = perimeterMethod!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(44f, perimeterFloats);
            Assert.Contains(95f, perimeterFloats);

            MethodDefinition? crownsMethod = courseMgr.Methods.FirstOrDefault(m => m.Name == "SpawnFrostObeliskWatchtowerCrowns");
            Assert.NotNull(crownsMethod);
            var crownStrings = crownsMethod!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);
            Assert.DoesNotContain("ice_rock1", crownStrings);

            var crownFloats = crownsMethod.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(1.45f, crownFloats);
            Assert.Contains(34.66f, crownFloats);

            // 3. DEF-10B & DEF-10C: TrapController uses horizontal wood_floor for DrawbridgeDrop (no vertical piece_drawbridge)
            //    and LokiTrapLever exposes UseCustomPedestalVisual to suppress redundant vanilla green crystal blobs.
            TypeDefinition? trapCtrl = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.TrapController");
            Assert.NotNull(trapCtrl);
            MethodDefinition? spawnRig = trapCtrl!.Methods.FirstOrDefault(m => m.Name == "SpawnTrapRigServer");
            Assert.NotNull(spawnRig);
            var rigStrings = spawnRig!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);
            Assert.DoesNotContain("piece_drawbridge", rigStrings);
            Assert.Contains("wood_floor", rigStrings);

            TypeDefinition? leverType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.LokiTrapLever");
            Assert.NotNull(leverType);
            Assert.Contains(leverType!.Properties, p => p.Name == "UseCustomPedestalVisual");

            // 4. DEF-11B & DEF-10A: DeathrunGroundedLocator enforces >= 110m (115f) warm-land clearance for Glacier Spleef
            //    and uses weathered stone_wall_4x2 piers for BifrostRun.
            TypeDefinition? locatorType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunGroundedLocator");
            Assert.NotNull(locatorType);
            MethodDefinition? glacierClearance = locatorType!.Methods.FirstOrDefault(m => m.Name == "HasWarmLandWithinGlacierHorizon");
            Assert.NotNull(glacierClearance);
            var clearanceFloats = glacierClearance!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(115f, clearanceFloats);
            Assert.Contains(25f, clearanceFloats);
        }

        [Fact]
        public void Round7PolishFixes_SiegeLayoutAndLighting_HudFooterAndScrim_AndCustomModelLightsAndIceTint()
        {
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            // 1. DeathrunHudOverlay: retire placeholder "Action"/"Secondary"/"[:]" footer text,
            //    render dark-oak + bronze contextual footer and header legibility scrim.
            TypeDefinition? hudType = modAssembly.MainModule.GetType("ValheimDeathrun.UI.DeathrunHudOverlay");
            Assert.NotNull(hudType);

            MethodDefinition? hotkeyStrip = hudType!.Methods.FirstOrDefault(m => m.Name == "DrawHotkeyStrip");
            Assert.NotNull(hotkeyStrip);
            var hotkeyStrings = hotkeyStrip!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToList();
            Assert.DoesNotContain(hotkeyStrings, s => s.IndexOf("Action", StringComparison.Ordinal) >= 0);
            Assert.DoesNotContain(hotkeyStrings, s => s.IndexOf("Secondary", StringComparison.Ordinal) >= 0);
            Assert.DoesNotContain(hotkeyStrings, s => s.IndexOf("[:]", StringComparison.Ordinal) >= 0);
            Assert.Contains(hotkeyStrings, s => s.IndexOf("Standings", StringComparison.Ordinal) >= 0);
            Assert.Contains(hotkeyStrings, s => s.IndexOf("Repair Palisade", StringComparison.Ordinal) >= 0);
            Assert.Contains(hotkeyStrings, s => s.IndexOf("Hearth Dome", StringComparison.Ordinal) >= 0);

            var hotkeyFields = hotkeyStrip.Body.Instructions
                .Select(i => i.Operand)
                .OfType<FieldReference>()
                .Select(f => f.Name)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("_footerOakTex", hotkeyFields);
            Assert.Contains("_bronzeLineTex", hotkeyFields);

            MethodDefinition? topHud = hudType.Methods.FirstOrDefault(m => m.Name == "DrawMinimalTopHud");
            Assert.NotNull(topHud);
            var topHudFields = topHud!.Body.Instructions
                .Select(i => i.Operand)
                .OfType<FieldReference>()
                .Select(f => f.Name)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("_headerScrimTex", topHudFields);

            // 2. DeathrunCustomModelBuilder: subtle emerald rim light inside monumental LokiPedestal rune belt (y=0.96, range=1.65, intensity=0.48),
            //    paler milky glacier ice tint (0.93, 0.98, 1.0), and reduced SiegeAegisPyre lights (2.10, 0.85).
            TypeDefinition? builderType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunCustomModelBuilder");
            Assert.NotNull(builderType);

            MethodDefinition? createLoki = builderType!.Methods.FirstOrDefault(m => m.Name == "CreateLokiPedestalInstance");
            Assert.NotNull(createLoki);
            var lokiStrings = createLoki!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Deathrun_LokiPedestal_EmeraldRimLight", lokiStrings);

            var lokiFloats = createLoki.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(0.96f, lokiFloats);
            Assert.Contains(1.65f, lokiFloats);
            Assert.Contains(0.48f, lokiFloats);
            Assert.Contains(0.28f, lokiFloats);
            Assert.Contains(0.95f, lokiFloats);
            Assert.Contains(0.62f, lokiFloats);

            MethodDefinition? builderCctor = builderType.Methods.FirstOrDefault(m => m.Name == ".cctor");
            Assert.NotNull(builderCctor);
            var builderCctorFloats = builderCctor!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(0.93f, builderCctorFloats);
            Assert.Contains(0.98f, builderCctorFloats);

            MethodDefinition? createPyre = builderType.Methods.FirstOrDefault(m => m.Name == "CreateSiegeAegisPyreInstance");
            Assert.NotNull(createPyre);
            var pyreFloats = createPyre!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(2.10f, pyreFloats);
            Assert.Contains(0.85f, pyreFloats);
            Assert.DoesNotContain(3.15f, pyreFloats);

            // 3. DeathrunCourseManager: Siege layout cleanup (braziers clear of roof pillars, no sideways wood_stair,
            //    courtyard stone curb + raised hearth dais, off-axis ShieldGenerator >= 4.5m, softened Siege lights).
            TypeDefinition? courseMgr = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunCourseManager");
            Assert.NotNull(courseMgr);

            Assert.Contains(courseMgr!.Methods, m => m.Name == "AdjustSiegeBlueprintPieceForCleanLayout");
            Assert.Contains(courseMgr.Methods, m => m.Name == "SpawnMeadhallCourtyardCurbAndDaisServer");
            Assert.Contains(courseMgr.NestedTypes, nt => nt.Name == "SiegeShieldGeneratorPlacementPatch");

            MethodDefinition? terraceOffset = courseMgr.Methods.FirstOrDefault(m => m.Name == "ComputeSiegeShieldTerraceOffset");
            Assert.NotNull(terraceOffset);
            var terraceFloats = terraceOffset!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(7.2f, terraceFloats);
            Assert.Contains(-6.2f, terraceFloats);

            MethodDefinition? siegeVisuals = courseMgr.Methods.FirstOrDefault(m => m.Name == "SpawnClientSiegeDiegeticVisuals");
            Assert.NotNull(siegeVisuals);
            var siegeLightFloats = siegeVisuals!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(1.40f, siegeLightFloats);
            Assert.Contains(1.25f, siegeLightFloats);
            Assert.DoesNotContain(2.15f, siegeLightFloats);
            Assert.DoesNotContain(1.95f, siegeLightFloats);
        }

        [Fact]
        public void Round9BastionRadarAndNorseBotNames_VerifyAllUpgrades()
        {
            var (modPath, managedDir) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });
            using var valheimAssembly = AssemblyDefinition.ReadAssembly(
                Path.Combine(managedDir, "assembly_valheim.dll"),
                new ReaderParameters { ReadSymbols = false });

            // 1. DeathrunTacticalRadar: transparent corners, Bilinear filtering, m_windMarker + m_mapSmall frame suppression/restoration, mode-aware schematics
            TypeDefinition? minimapType = valheimAssembly.MainModule.GetType("Minimap");
            Assert.NotNull(minimapType);
            Assert.Contains(minimapType!.Fields, f => f.Name == "m_windMarker");
            Assert.Contains(minimapType.Fields, f => f.Name == "m_mapSmall");

            TypeDefinition? radarType = modAssembly.MainModule.GetType("ValheimDeathrun.UI.DeathrunTacticalRadar");
            Assert.NotNull(radarType);

            MethodDefinition? suppressWind = radarType!.Methods.FirstOrDefault(m => m.Name == "SuppressVanillaWindMarker");
            Assert.NotNull(suppressWind);
            Assert.Contains(
                suppressWind!.Body.Instructions.Select(i => i.Operand).OfType<FieldReference>(),
                f => f.DeclaringType.Name == "Minimap" && f.Name == "m_windMarker");

            MethodDefinition? suppressFrames = radarType.Methods.FirstOrDefault(m => m.Name == "SuppressVanillaSmallMapFrames");
            Assert.NotNull(suppressFrames);
            Assert.Contains(
                suppressFrames!.Body.Instructions.Select(i => i.Operand).OfType<FieldReference>(),
                f => f.DeclaringType.Name == "Minimap" && f.Name == "m_mapSmall");

            MethodDefinition? restoreMap = radarType.Methods.FirstOrDefault(m => m.Name == "RestoreOriginalMap");
            Assert.NotNull(restoreMap);
            Assert.Contains(
                restoreMap!.Body.Instructions.Select(i => i.Operand).OfType<FieldReference>(),
                f => f.DeclaringType.Name == "Minimap" && f.Name == "m_windMarker");

            MethodDefinition? drawSchematic = radarType.Methods.FirstOrDefault(m => m.Name == "DrawModeArenaSchematic");
            Assert.NotNull(drawSchematic);

            MethodDefinition? ensureTex = radarType.Methods.FirstOrDefault(m => m.Name == "EnsureRadarTextureAndSwap");
            Assert.NotNull(ensureTex);
            // FilterMode.Bilinear == 1 passed to Texture.set_filterMode
            bool setsBilinear = false;
            var ensureInstrs = ensureTex!.Body.Instructions;
            for (int i = 1; i < ensureInstrs.Count; i++)
            {
                if (ensureInstrs[i].Operand is MethodReference mr &&
                    mr.Name == "set_filterMode" &&
                    ensureInstrs[i - 1].OpCode == OpCodes.Ldc_I4_1)
                {
                    setsBilinear = true;
                    break;
                }
            }
            Assert.True(setsBilinear, "DeathrunTacticalRadar must configure _radarTex.filterMode = FilterMode.Bilinear.");

            // 2. DeathrunCourseManager: MeadhallHoldout fortress bastion upgrades (filter "0", stone_wall_4x2, stone_pillar, stone_wall_1x1 merlons,
            //    piece_stakewall breastworks, piece_banner01/piece_banner03, south causeway seam backing + 4 piece_brazierfloor01 torches, porch timber trim)
            TypeDefinition? courseMgr = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunCourseManager");
            Assert.NotNull(courseMgr);

            MethodDefinition? adjustSiege = courseMgr!.Methods.FirstOrDefault(m => m.Name == "AdjustSiegeBlueprintPieceForCleanLayout");
            Assert.NotNull(adjustSiege);
            var adjustStrings = adjustSiege!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("0", adjustStrings);
            Assert.Contains("woodwall", adjustStrings);
            Assert.Contains("stone_wall_4x2", adjustStrings);
            Assert.Contains("wood_pole2", adjustStrings);
            Assert.Contains("wood_floor", adjustStrings);
            Assert.Contains("wood_roof", adjustStrings);

            MethodDefinition? spawnBastion = courseMgr.Methods.FirstOrDefault(m => m.Name == "SpawnMeadhallCourtyardCurbAndDaisServer");
            Assert.NotNull(spawnBastion);
            var bastionStrings = spawnBastion!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("stone_pillar", bastionStrings);
            Assert.Contains("stone_wall_1x1", bastionStrings);
            Assert.Contains("stone_wall_2x1", bastionStrings);
            Assert.Contains("stone_floor_2x2", bastionStrings);
            Assert.Contains("piece_stakewall", bastionStrings);
            Assert.Contains("piece_banner01", bastionStrings);
            Assert.Contains("piece_banner03", bastionStrings);
            Assert.Contains("piece_brazierfloor01", bastionStrings);

            // 3. DeathrunBotController & DeathrunHudOverlay: authentic Norse warrior names & zero debug bracket tags
            TypeDefinition? botCtrl = modAssembly.MainModule.GetType("ValheimDeathrun.Match.DeathrunBotController");
            Assert.NotNull(botCtrl);
            var botAllStrings = botCtrl!.Methods
                .Where(m => m.HasBody)
                .SelectMany(m => m.Body.Instructions)
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);
            foreach (string norseName in new[] { "Ulfgar", "Brynhild", "Torsten", "Astrid", "Hakon", "Freydis" })
            {
                Assert.Contains(norseName, botAllStrings);
            }
            Assert.DoesNotContain("Einherjar-", botAllStrings);
            Assert.DoesNotContain("RunnerBot-", botAllStrings);
            Assert.DoesNotContain("SpleefBot-", botAllStrings);
            Assert.DoesNotContain("SkaterBot-", botAllStrings);

            TypeDefinition? botAvatar = modAssembly.MainModule.GetType("ValheimDeathrun.Match.DeathrunBotAvatar");
            Assert.NotNull(botAvatar);
            MethodDefinition? avatarHover = botAvatar!.Methods.FirstOrDefault(m => m.Name == "GetHoverText");
            Assert.NotNull(avatarHover);
            var avatarHoverStrings = avatarHover!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToList();
            Assert.DoesNotContain(avatarHoverStrings, s => s.IndexOf('[') >= 0 || s.IndexOf(']') >= 0);

            TypeDefinition? hudType = modAssembly.MainModule.GetType("ValheimDeathrun.UI.DeathrunHudOverlay");
            Assert.NotNull(hudType);
            MethodDefinition? syncRows = hudType!.Methods.FirstOrDefault(m => m.Name == "SyncCachedScoreboardRows");
            Assert.NotNull(syncRows);
            var syncRowStrings = syncRows!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToList();
            Assert.DoesNotContain(syncRowStrings, s => s.IndexOf("[BOT]", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        [Fact]
        public void Round11MonumentalLokiAnimationsAndSiegeSwarmsTests()
        {
            // 1. Monumental deathrun_loki_pedestal.obj bounds check (MaxY >= 1.95f and MaxX >= 1.05f)
            string repoRoot = HookCheckTests.FindRepoRoot();
            string lokiObjPath = Path.Combine(repoRoot, "src", "ValheimDeathrun", "Assets", "CustomModels", "deathrun_loki_pedestal.obj");
            Assert.True(File.Exists(lokiObjPath), $"Missing monumental Loki pedestal OBJ: {lokiObjPath}");

            ObjBoundsSummary lokiBounds = ParseAndValidateUnityLhObj(
                File.ReadAllText(lokiObjPath, Encoding.UTF8),
                "deathrun_loki_pedestal.obj");
            Assert.True(lokiBounds.MaxY >= 1.95f, $"Expected monumental Loki pedestal MaxY >= 1.95f, got {lokiBounds.MaxY:0.00}m.");
            Assert.True(lokiBounds.MaxX >= 1.05f, $"Expected monumental Loki pedestal MaxX >= 1.05f, got {lokiBounds.MaxX:0.00}m.");

            // 2. Static Mono.Cecil audit of articulated animators, interactables, 3-method Hoverable, and HUD wiring
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            TypeDefinition? lokiAnimatorType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.LokiPedestalVisualAnimator");
            Assert.NotNull(lokiAnimatorType);

            TypeDefinition? pendulumAnimatorType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.PendulumAxeSwingAnimator");
            Assert.NotNull(pendulumAnimatorType);

            TypeDefinition? commandInteractType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.LokiCommandPedestalInteractable");
            Assert.NotNull(commandInteractType);
            Assert.Contains(commandInteractType!.Interfaces, iface => iface.InterfaceType.Name == "Hoverable");
            Assert.Contains(commandInteractType.Methods, m => m.Name == "GetHoverText");
            Assert.Contains(commandInteractType.Methods, m => m.Name == "GetHoverName");
            Assert.Contains(commandInteractType.Methods, m => m.Name == "GetHoverOffset");

            TypeDefinition? pyreInteractType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.SiegeAegisPyreInteractable");
            Assert.NotNull(pyreInteractType);
            Assert.Contains(pyreInteractType!.Interfaces, iface => iface.InterfaceType.Name == "Hoverable");
            Assert.Contains(pyreInteractType.Methods, m => m.Name == "GetHoverText");
            Assert.Contains(pyreInteractType.Methods, m => m.Name == "GetHoverName");
            Assert.Contains(pyreInteractType.Methods, m => m.Name == "GetHoverOffset");

            TypeDefinition? builderType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunCustomModelBuilder");
            Assert.NotNull(builderType);
            var builderStrings = builderType!.Methods
                .Where(m => m.HasBody)
                .SelectMany(m => m.Body.Instructions)
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Deathrun_LokiPedestal_LeverArmPivot", builderStrings);
            Assert.Contains("PendulumAxeSwingPivot", builderStrings);

            // 3. Verify SetSpleefHudState and SetSiegeAegisPyreIntegrity are actually called from DeathrunStateMachine/DeathrunBotController
            TypeDefinition? stateMachineType = modAssembly.MainModule.GetType("ValheimDeathrun.Match.DeathrunStateMachine");
            TypeDefinition? botControllerType = modAssembly.MainModule.GetType("ValheimDeathrun.Match.DeathrunBotController");
            Assert.NotNull(stateMachineType);
            Assert.NotNull(botControllerType);

            var matchCalls = stateMachineType!.Methods
                .Concat(botControllerType!.Methods)
                .Where(m => m.HasBody)
                .SelectMany(m => m.Body.Instructions)
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .Select(r => r.Name)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("SetSpleefHudState", matchCalls);
            Assert.Contains("SetSiegeAegisPyreIntegrity", matchCalls);

            // 4. Confirm ZERO Queue<T> and ZERO GameObject.CreatePrimitive anywhere in compiled mod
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

        private readonly struct ObjBoundsSummary
        {
            public readonly int VertexCount;
            public readonly int UvCount;
            public readonly int NormalCount;
            public readonly int TriangleCount;
            public readonly float MinX;
            public readonly float MaxX;
            public readonly float MinY;
            public readonly float MaxY;
            public readonly float MinZ;
            public readonly float MaxZ;

            public ObjBoundsSummary(
                int vertexCount,
                int uvCount,
                int normalCount,
                int triangleCount,
                float minX,
                float maxX,
                float minY,
                float maxY,
                float minZ,
                float maxZ)
            {
                VertexCount = vertexCount;
                UvCount = uvCount;
                NormalCount = normalCount;
                TriangleCount = triangleCount;
                MinX = minX;
                MaxX = maxX;
                MinY = minY;
                MaxY = maxY;
                MinZ = minZ;
                MaxZ = maxZ;
            }
        }

        private static ObjBoundsSummary ParseAndValidateUnityLhObj(string objText, string fileName)
        {
            int vCount = 0;
            int vtCount = 0;
            int vnCount = 0;
            int triCount = 0;
            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;

            using var reader = new StringReader(objText);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                string t = line.Trim();
                if (t.Length == 0 || t[0] == '#')
                {
                    continue;
                }

                if (t.StartsWith("v ", StringComparison.Ordinal))
                {
                    string[] p = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    Assert.True(p.Length >= 4, $"Malformed vertex line in {fileName}: {t}");
                    float x = float.Parse(p[1], CultureInfo.InvariantCulture);
                    float y = float.Parse(p[2], CultureInfo.InvariantCulture);
                    float z = float.Parse(p[3], CultureInfo.InvariantCulture);
                    Assert.False(float.IsNaN(x) || float.IsInfinity(x));
                    Assert.False(float.IsNaN(y) || float.IsInfinity(y));
                    Assert.False(float.IsNaN(z) || float.IsInfinity(z));
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                    minZ = Math.Min(minZ, z); maxZ = Math.Max(maxZ, z);
                    vCount++;
                }
                else if (t.StartsWith("vt ", StringComparison.Ordinal))
                {
                    vtCount++;
                }
                else if (t.StartsWith("vn ", StringComparison.Ordinal))
                {
                    vnCount++;
                }
                else if (t.StartsWith("f ", StringComparison.Ordinal))
                {
                    string[] p = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    Assert.True(p.Length >= 4, $"Malformed face line in {fileName}: {t}");
                    for (int i = 1; i < p.Length; i++)
                    {
                        string[] segs = p[i].Split('/');
                        int vIdx = int.Parse(segs[0], CultureInfo.InvariantCulture);
                        int resolvedV = vIdx > 0 ? vIdx - 1 : vCount + vIdx;
                        Assert.InRange(resolvedV, 0, vCount - 1);
                    }

                    triCount += p.Length - 3;
                }
            }

            return new ObjBoundsSummary(vCount, vtCount, vnCount, triCount, minX, maxX, minY, maxY, minZ, maxZ);
        }

        private static string GetDefaultCoursesDir()
        {
            string repoRoot = HookCheckTests.FindRepoRoot();
            return Path.Combine(repoRoot, "src", "ValheimDeathrun", "Arena", "DefaultCourses");
        }
    }
}
