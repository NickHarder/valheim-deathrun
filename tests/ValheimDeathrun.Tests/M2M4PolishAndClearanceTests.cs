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
    public class M2M4PolishAndClearanceTests
    {
        private static readonly string[] GauntletCourses =
        {
            "BifrostRun",
            "AshlandsForgeRun",
            "DeepNorthGlacierRun",
            "MistlandsSpireRun",
            "SunkenCryptRun"
        };

        private static readonly string[] SiegeCourses =
        {
            "MeadhallHoldout",
            "AshlandsCharredBastion",
            "MistlandsDvergrKeep",
            "DeepNorthFrosthold"
        };

        private static readonly string[] DerbyCourses =
        {
            "GlacierDerbyGrid",
            "AshlandsMagmaDonut",
            "BifrostIslandPads",
            "DeepNorthShatterRink"
        };

        // =========================================================================
        // 1. M2: All 5 Gauntlets Monumental 2.04m Pedestal Clearance (>= 0.35m)
        // =========================================================================

        [Theory]
        [InlineData("BifrostRun", 0.39f)]
        [InlineData("AshlandsForgeRun", 0.55f)]
        [InlineData("DeepNorthGlacierRun", 0.55f)]
        [InlineData("MistlandsSpireRun", 0.55f)]
        [InlineData("SunkenCryptRun", 0.55f)]
        public void AllFiveGauntlets_MonumentalPedestals_HaveCleanEastClearance_WalkwayWidth_ZeroWestBalcony_AndUnoccludedGrapples(
            string courseName,
            float minExpectedClearanceMeters)
        {
            Assert.Equal(11.68f, DeathrunConstants.UnifiedLokiPedestalX, 3);

            string coursesDir = GetDefaultCoursesDir();
            ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(coursesDir, courseName + ".blueprint"), Encoding.UTF8),
                courseName);
            CourseSidecarData? sidecar = CourseValidationEngine.ParseSidecarJson(
                File.ReadAllText(Path.Combine(coursesDir, courseName + ".traps.json"), Encoding.UTF8));
            Assert.NotNull(sidecar);

            // Unified lever X alignment across all 5 Gauntlets
            Assert.NotEmpty(sidecar!.Traps);
            foreach (TrapStationDef trap in sidecar.Traps)
            {
                Assert.Equal(DeathrunConstants.UnifiedLokiPedestalX, trap.LeverOffset.X, 2);
            }

            // Pedestal +X outer plinth edge: 11.68 + 0.72 = 12.40m
            float pedestalEastEdge = DeathrunConstants.UnifiedLokiPedestalX + DeathrunConstants.LokiPedestalEastHalfWidth;
            float minEastClearance = float.MaxValue;

            foreach (BlueprintPieceRow piece in bp.Pieces)
            {
                if (piece.PosX > DeathrunConstants.UnifiedLokiPedestalX &&
                    piece.PosY >= 6.0f &&
                    piece.PosY <= 8.0f &&
                    piece.PrefabName.IndexOf("floor", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    float innerFaceX = piece.PosX - EstimateWallHalfThicknessMeters(piece.PrefabName);
                    float clearance = innerFaceX - pedestalEastEdge;
                    if (clearance < minEastClearance)
                    {
                        minEastClearance = clearance;
                    }
                }
            }

            Assert.True(
                minEastClearance >= 0.35f && minEastClearance >= minExpectedClearanceMeters,
                $"Gauntlet '{courseName}' monumental pedestal East clearance is {minEastClearance:0.00}m (expected >= {minExpectedClearanceMeters:0.00}m and >= 0.35m).");

            // Pedestal -X lever tip at 11.68 - 1.2554 = 10.4246m leaves >= 1.20m clear walkway
            float leverWestTip = DeathrunConstants.UnifiedLokiPedestalX - DeathrunConstants.LokiPedestalLeverWestExtent;
            float westRailInnerFace = string.Equals(courseName, "BifrostRun", StringComparison.OrdinalIgnoreCase)
                ? 9.20f
                : 9.00f;
            float walkwayClearance = leverWestTip - westRailInnerFace;
            Assert.True(
                walkwayClearance >= 1.20f,
                $"Gauntlet '{courseName}' Loki catwalk walkway clearance is {walkwayClearance:0.00}m (expected >= 1.20m).");

            // Zero legacy floating West Spectator Balcony clutter (X <= -10)
            Assert.DoesNotContain(bp.Pieces, p => p.PosX <= -10.0f);

            // Zero grapple lantern arch occlusion & zero floating Y=0 chasm pillars at grapple anchor Zs
            foreach (GrappleAnchorDef grapple in sidecar.GrappleAnchors)
            {
                foreach (BlueprintPieceRow piece in bp.Pieces)
                {
                    if (Math.Abs(piece.PosZ - grapple.Offset.Z) < 0.1f && Math.Abs(piece.PosX) <= 4.0f)
                    {
                        string lower = piece.PrefabName.ToLowerInvariant();
                        Assert.False(
                            lower.Contains("arch") || lower.Contains("beam") || lower.Contains("pillar") || lower.Contains("column"),
                            $"Gauntlet '{courseName}' has occluding arch or floating chasm pillar '{piece.PrefabName}' at ({piece.PosX},{piece.PosY},{piece.PosZ}) on grapple Z={grapple.Offset.Z}.");
                    }
                }
            }
        }

        // =========================================================================
        // 2. M2: All 4 Sieges Pillar-Clear Aegis Pyre (Z = 2.4f) & Clean Courtyards
        // =========================================================================

        [Theory]
        [InlineData("MeadhallHoldout", false)]
        [InlineData("AshlandsCharredBastion", true)]
        [InlineData("MistlandsDvergrKeep", true)]
        [InlineData("DeepNorthFrosthold", true)]
        public void AllFourSieges_AegisPyreAtZ24_IsClearOfAllPillars_AndZeroFreestandingGatesOrEmbeddedBraziers(
            string siegeCourse,
            bool requireZeroBlueprintEmbeddedLights)
        {
            Assert.Equal(2.4f, DeathrunConstants.SiegeAegisPyreOffsetZ, 3);

            string coursesDir = GetDefaultCoursesDir();
            ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(coursesDir, siegeCourse + ".blueprint"), Encoding.UTF8),
                siegeCourse);

            // Zero freestanding doors or gates across all 4 Sieges
            Assert.DoesNotContain(bp.Pieces, p =>
                string.Equals(p.PrefabName, "darkwood_gate", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.PrefabName, "wood_gate", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.PrefabName, "wood_door", StringComparison.OrdinalIgnoreCase));

            var groundPillars = bp.Pieces
                .Where(p => p.PosY <= 4.0f && IsPillarLike(p.PrefabName))
                .ToList();
            Assert.NotEmpty(groundPillars);

            // Pyre at (0, Z=2.4f) must sit >= 1.50m clear of every courtyard/loft support pillar (no Z=4.0 impalement!)
            foreach (BlueprintPieceRow pillar in groundPillars)
            {
                float dx = pillar.PosX;
                float dz = pillar.PosZ - DeathrunConstants.SiegeAegisPyreOffsetZ;
                float distXz = (float)Math.Sqrt((dx * dx) + (dz * dz));
                Assert.True(
                    distXz >= 1.50f,
                    $"Siege '{siegeCourse}' Aegis Pyre at (0, {DeathrunConstants.SiegeAegisPyreOffsetZ}) is only {distXz:0.00}m from pillar '{pillar.PrefabName}' at ({pillar.PosX},{pillar.PosY},{pillar.PosZ}).");
            }

            if (requireZeroBlueprintEmbeddedLights)
            {
                foreach (BlueprintPieceRow piece in bp.Pieces)
                {
                    if (piece.PosY > 2.5f || !IsLightLike(piece.PrefabName))
                    {
                        continue;
                    }

                    foreach (BlueprintPieceRow pillar in groundPillars)
                    {
                        if (Math.Abs(pillar.PosY - piece.PosY) > 1.5f)
                        {
                            continue;
                        }

                        float dx = piece.PosX - pillar.PosX;
                        float dz = piece.PosZ - pillar.PosZ;
                        float distXz = (float)Math.Sqrt((dx * dx) + (dz * dz));
                        Assert.True(
                            distXz >= 1.50f,
                            $"Siege '{siegeCourse}' has pillar-embedded light '{piece.PrefabName}' at ({piece.PosX},{piece.PosY},{piece.PosZ}) within {distXz:0.00}m of pillar '{pillar.PrefabName}'.");
                    }
                }
            }
        }

        // =========================================================================
        // 3. M2: All 4 Derbys Clean South Gallery (Zero Floating Clutter)
        // =========================================================================

        [Theory]
        [InlineData("GlacierDerbyGrid")]
        [InlineData("AshlandsMagmaDonut")]
        [InlineData("BifrostIslandPads")]
        [InlineData("DeepNorthShatterRink")]
        public void AllFourDerbys_HaveCleanFlushSouthGallery_WithZeroFloatingClutter(string derbyCourse)
        {
            string coursesDir = GetDefaultCoursesDir();
            ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(coursesDir, derbyCourse + ".blueprint"), Encoding.UTF8),
                derbyCourse);

            Assert.DoesNotContain(bp.Pieces, p =>
                string.Equals(p.PrefabName, "darkwood_gate", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.PrefabName, "darkwood_beam", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.PrefabName, "ashwood_beam_26", StringComparison.OrdinalIgnoreCase));

            // Zero cantilevered Z=-30 gallery overhang tiles
            Assert.DoesNotContain(bp.Pieces, p =>
                p.PrefabName.IndexOf("floor", StringComparison.OrdinalIgnoreCase) >= 0 &&
                Math.Abs(p.PosZ + 30.0f) < 0.05f &&
                Math.Abs(p.PosY - 27.5f) < 0.05f &&
                Math.Abs(p.PosX) <= 6.5f);

            // Zero floating Y=28.5 lights above the Y=27.5 gallery floor
            Assert.DoesNotContain(bp.Pieces, p =>
                IsLightLike(p.PrefabName) &&
                Math.Abs(p.PosZ + 28.0f) < 0.05f &&
                Math.Abs(p.PosY - 28.5f) < 0.05f &&
                Math.Abs(Math.Abs(p.PosX) - 4.0f) < 0.05f);

            // Flush Z=-28 spectator gallery remains intact across X=-6..6 step 2
            for (int x = -6; x <= 6; x += 2)
            {
                Assert.Contains(bp.Pieces, p =>
                    Math.Abs(p.PosX - x) < 0.01f &&
                    Math.Abs(p.PosY - 27.5f) < 0.01f &&
                    Math.Abs(p.PosZ + 28.0f) < 0.01f);
            }
        }

        // =========================================================================
        // 4. P0 Material Leak Fix + Zero Renderer.material in Update/LateUpdate
        // =========================================================================

        [Fact]
        public void CompiledMod_UsesMaterialPropertyBlockForGlacierTiles_AndZeroRendererMaterialInUpdateLoops()
        {
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            TypeDefinition? courseMgr = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunCourseManager");
            Assert.NotNull(courseMgr);

            MethodDefinition? tileCore = courseMgr!.Methods.FirstOrDefault(m => m.Name == "InstantiateZeroZdoTileCore");
            Assert.NotNull(tileCore);
            Assert.True(tileCore!.HasBody);

            var tileCoreCalls = tileCore.Body.Instructions
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .ToList();

            Assert.Contains(tileCoreCalls, mr => mr.DeclaringType.Name == "Renderer" && mr.Name == "SetPropertyBlock");
            Assert.Contains(tileCoreCalls, mr => mr.DeclaringType.Name == "MaterialPropertyBlock" && mr.Name == "SetColor");
            Assert.DoesNotContain(tileCoreCalls, mr =>
                mr.DeclaringType.Name == "Renderer" &&
                (mr.Name == "get_material" || mr.Name == "get_materials" || mr.Name == "set_material" || mr.Name == "set_materials"));

            // Audit EVERY Update / LateUpdate across the entire compiled assembly for ZERO Renderer.material / .materials calls
            var updateViolations = new List<string>();
            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody ||
                        (!string.Equals(method.Name, "Update", StringComparison.Ordinal) &&
                         !string.Equals(method.Name, "LateUpdate", StringComparison.Ordinal)))
                    {
                        continue;
                    }

                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        if (instr.Operand is MethodReference mr &&
                            IsRendererType(mr.DeclaringType) &&
                            (mr.Name == "get_material" || mr.Name == "get_materials" ||
                             mr.Name == "set_material" || mr.Name == "set_materials"))
                        {
                            updateViolations.Add($"{type.FullName}.{method.Name} IL_{instr.Offset:X4} -> {mr.FullName}");
                        }
                    }
                }
            }

            Assert.True(
                updateViolations.Count == 0,
                "Renderer.material/.materials is forbidden in Update/LateUpdate:\n" + string.Join("\n", updateViolations));
        }

        // =========================================================================
        // 5. P0 Hoverable $KEY_Use Localization Audit (Zero Raw "$KEY_Use")
        // =========================================================================

        [Fact]
        public void AllHoverables_WrapKeyUseThroughLocalization_NeverLeakingRawKeyUseToken()
        {
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            // Verify DeathrunConfig.LocalizeHoverText calls Localization.Localize and replaces "$KEY_Use" -> "E"
            TypeDefinition? configType = modAssembly.MainModule.GetType("ValheimDeathrun.Config.DeathrunConfig");
            Assert.NotNull(configType);

            MethodDefinition? localizeHelper = configType!.Methods.FirstOrDefault(m => m.Name == "LocalizeHoverText");
            Assert.NotNull(localizeHelper);
            Assert.True(localizeHelper!.HasBody);

            var helperCalls = localizeHelper.Body.Instructions
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .ToList();
            var helperStrings = localizeHelper.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);

            Assert.Contains(helperCalls, mr => mr.DeclaringType.Name == "Localization" && mr.Name == "Localize");
            Assert.Contains("$KEY_Use", helperStrings);
            Assert.Contains("E", helperStrings);

            int hoverableCount = 0;
            int localizedUseHoverableCount = 0;

            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                if (!type.Interfaces.Any(iface => string.Equals(iface.InterfaceType.Name, "Hoverable", StringComparison.Ordinal)))
                {
                    continue;
                }

                hoverableCount++;
                MethodDefinition? getHoverText = type.Methods.FirstOrDefault(m => m.Name == "GetHoverText" && m.Parameters.Count == 0);
                Assert.NotNull(getHoverText);
                Assert.True(getHoverText!.HasBody);

                var strings = getHoverText.Body.Instructions
                    .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                    .Select(i => (string)i.Operand)
                    .ToList();
                var calls = getHoverText.Body.Instructions
                    .Select(i => i.Operand)
                    .OfType<MethodReference>()
                    .ToList();

                bool mentionsKeyUse = strings.Any(s => s.IndexOf("$KEY_Use", StringComparison.Ordinal) >= 0);
                if (mentionsKeyUse)
                {
                    localizedUseHoverableCount++;
                    bool invokesLocalization = calls.Any(mr =>
                        (mr.DeclaringType.Name == "DeathrunConfig" && mr.Name == "LocalizeHoverText") ||
                        (mr.DeclaringType.Name == "Localization" && mr.Name == "Localize"));
                    Assert.True(
                        invokesLocalization,
                        $"Hoverable '{type.FullName}.GetHoverText()' contains \"$KEY_Use\" without calling DeathrunConfig.LocalizeHoverText / Localization.Localize!");
                }
            }

            Assert.True(hoverableCount >= 8, $"Expected >= 8 Hoverable types, found {hoverableCount}.");
            Assert.True(localizedUseHoverableCount >= 7, $"Expected >= 7 Hoverable interactables localizing $KEY_Use, found {localizedUseHoverableCount}.");
        }

        // =========================================================================
        // 6. M4: Dynamic FormatKeyCode, Spectator Key, Loki Proximity & [F8] Guide
        // =========================================================================

        [Theory]
        [InlineData(59, "Semicolon", ";")]
        [InlineData(44, "Comma", ",")]
        [InlineData(46, "Period", ".")]
        [InlineData(47, "Slash", "/")]
        [InlineData(39, "Quote", "'")]
        [InlineData(96, "BackQuote", "`")]
        [InlineData(13, "Return", "Enter")]
        [InlineData(27, "Escape", "Esc")]
        [InlineData(32, "Space", "Space")]
        [InlineData(323, "Mouse0", "LMB")]
        [InlineData(324, "Mouse1", "RMB")]
        [InlineData(304, "LeftShift", "Shift")]
        [InlineData(306, "LeftControl", "Ctrl")]
        [InlineData(308, "LeftAlt", "Alt")]
        [InlineData(49, "Alpha1", "1")]
        [InlineData(57, "Alpha9", "9")]
        [InlineData(108, "L", "L")]
        [InlineData(289, "F8", "F8")]
        public void DeathrunKeyLabelHelper_FormatsUnityKeyCodesToCleanKeycaps(
            int unityKeyCode,
            string fallbackName,
            string expectedLabel)
        {
            Assert.Equal(expectedLabel, DeathrunKeyLabelHelper.FormatUnityKeyCodeInt(unityKeyCode, fallbackName));
        }

        [Fact]
        public void DeathrunHudObjectiveHelper_RespectsDynamicCustomKeycapsAcrossAllModes()
        {
            string lokiCue = DeathrunHudObjectiveHelper.FormatRoleObjectiveCue(
                DeathrunGameMode.LokisGauntlet, DeathrunRole.Loki, actionKey: "K", secondaryKey: "'", useKey: "F");
            Assert.Contains("[F]", lokiCue, StringComparison.Ordinal);
            Assert.Contains("[K]", lokiCue, StringComparison.Ordinal);
            Assert.DoesNotContain("[L]", lokiCue, StringComparison.Ordinal);
            Assert.DoesNotContain("[E]", lokiCue, StringComparison.Ordinal);

            string specCue = DeathrunHudObjectiveHelper.FormatRoleObjectiveCue(
                DeathrunGameMode.LokisGauntlet, DeathrunRole.Spectator, actionKey: "K", secondaryKey: "'", useKey: "F");
            Assert.Contains("[']", specCue, StringComparison.Ordinal);
            Assert.DoesNotContain("[;]", specCue, StringComparison.Ordinal);

            string spleefCue = DeathrunHudObjectiveHelper.FormatRoleObjectiveCue(
                DeathrunGameMode.RunicSpleef, DeathrunRole.DerbySkater, actionKey: "K", secondaryKey: "'", useKey: "F");
            Assert.Contains("[K]", spleefCue, StringComparison.Ordinal);
            Assert.Contains("[']", spleefCue, StringComparison.Ordinal);

            string potatoCue = DeathrunHudObjectiveHelper.FormatRoleObjectiveCue(
                DeathrunGameMode.HotPotato, DeathrunRole.DerbySkater, actionKey: "K", secondaryKey: "'", useKey: "F");
            Assert.Contains("[K]", potatoCue, StringComparison.Ordinal);
            Assert.Contains("[']", potatoCue, StringComparison.Ordinal);

            string catapultCue = DeathrunHudObjectiveHelper.FormatFinaleDuelCue(
                DeathrunFinaleMode.CatapultBasketDuel, aliveCount: 2, useKey: "F");
            Assert.Contains("[F]", catapultCue, StringComparison.Ordinal);
            Assert.DoesNotContain("[E]", catapultCue, StringComparison.Ordinal);
        }

        [Fact]
        public void CompiledMod_M4SpectatorKey_LokiProximityFallback_QuickStartGuide_AndExact4KeyCodeConfigs()
        {
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            // 1. DeathrunConfig exposes FormatKeyCode and still declares EXACTLY 4 ConfigEntry<KeyCode> properties
            TypeDefinition? configType = modAssembly.MainModule.GetType("ValheimDeathrun.Config.DeathrunConfig");
            Assert.NotNull(configType);
            Assert.Contains(configType!.Methods, m => m.Name == "FormatKeyCode" && m.IsPublic && m.IsStatic);

            int keyCodeConfigCount = configType.Properties.Count(p =>
                p.PropertyType.FullName.Contains("ConfigEntry", StringComparison.Ordinal) &&
                p.PropertyType.FullName.Contains("KeyCode", StringComparison.Ordinal));
            Assert.Equal(4, keyCodeConfigCount);

            // 2. DeathrunSpectatorCameraPatches.StepSpectator uses DeathrunConfig.SecondaryKey (no hardcoded KeyCode.Semicolon to Input.GetKeyDown)
            TypeDefinition? specType = modAssembly.MainModule.GetType("ValheimDeathrun.Camera.DeathrunSpectatorCameraPatches");
            Assert.NotNull(specType);
            MethodDefinition? stepSpec = specType!.Methods.FirstOrDefault(m => m.Name == "StepSpectator");
            Assert.NotNull(stepSpec);
            var specCalls = stepSpec!.Body.Instructions
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .ToList();
            Assert.Contains(specCalls, mr => mr.DeclaringType.Name == "DeathrunConfig" && mr.Name == "get_SecondaryKey");

            // 3. DeathrunStateMachine.ExecuteLocalPrimaryAction falls back to TrapController.TryFindNearestPedestalTrap(..., 4.2f)
            TypeDefinition? smType = modAssembly.MainModule.GetType("ValheimDeathrun.Match.DeathrunStateMachine");
            Assert.NotNull(smType);
            MethodDefinition? primaryAct = smType!.Methods.FirstOrDefault(m => m.Name == "ExecuteLocalPrimaryAction");
            Assert.NotNull(primaryAct);
            var primaryCalls = primaryAct!.Body.Instructions
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .ToList();
            var primaryFloats = primaryAct.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(primaryCalls, mr => mr.DeclaringType.Name == "TrapController" && mr.Name == "TryFindNearestPedestalTrap");
            Assert.Contains(4.2f, primaryFloats);

            // 4. DeathrunHostMenuModal includes [F8] Quick-Start Guide tab covering all modes
            TypeDefinition? hostModal = modAssembly.MainModule.GetType("ValheimDeathrun.UI.DeathrunHostMenuModal");
            Assert.NotNull(hostModal);
            MethodDefinition? guideTab = hostModal!.Methods.FirstOrDefault(m => m.Name == "DrawQuickStartGuideTab");
            Assert.NotNull(guideTab);
            var guideStrings = guideTab!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToList();
            Assert.Contains(guideStrings, s => s.IndexOf("Loki's Gauntlet", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Contains(guideStrings, s => s.IndexOf("Aegis Pyre", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Contains(guideStrings, s => s.IndexOf("Runic Spleef", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Contains(guideStrings, s => s.IndexOf("Hot Potato", StringComparison.OrdinalIgnoreCase) >= 0);

            // 5. DeathrunCourseManager places SiegeAegisPyre at Z=2.4f (not legacy 3.4f)
            TypeDefinition? courseMgr = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunCourseManager");
            Assert.NotNull(courseMgr);
            MethodDefinition? siegeVisuals = courseMgr!.Methods.FirstOrDefault(m => m.Name == "SpawnClientSiegeDiegeticVisuals");
            Assert.NotNull(siegeVisuals);
            var siegeFloats = siegeVisuals!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(2.4f, siegeFloats);
            Assert.DoesNotContain(3.4f, siegeFloats);

            MethodDefinition? pedestalsMethod = courseMgr.Methods.FirstOrDefault(m => m.Name == "SpawnLokiTricksterPedestals");
            Assert.NotNull(pedestalsMethod);
            var pedestalFloats = pedestalsMethod!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(11.68f, pedestalFloats);
            Assert.DoesNotContain(11.98f, pedestalFloats);
        }

        private static float EstimateWallHalfThicknessMeters(string prefabName)
        {
            string lower = prefabName.ToLowerInvariant();
            if (lower.Contains("2x2x2"))
            {
                return 1.0f;
            }

            if (lower.Contains("wall"))
            {
                return 0.5f;
            }

            if (lower.Contains("beam"))
            {
                return 0.1f;
            }

            return 0.25f;
        }

        private static bool IsPillarLike(string prefabName)
        {
            string lower = prefabName.ToLowerInvariant();
            return lower.Contains("pillar") || lower.Contains("pole") || lower.Contains("column");
        }

        private static bool IsLightLike(string prefabName)
        {
            string lower = prefabName.ToLowerInvariant();
            return lower.Contains("brazier") || lower.Contains("torch") || lower.Contains("lantern");
        }

        private static bool IsRendererType(TypeReference? typeRef)
        {
            if (typeRef == null)
            {
                return false;
            }

            string name = typeRef.Name;
            return name == "Renderer" ||
                   name == "MeshRenderer" ||
                   name == "SkinnedMeshRenderer" ||
                   name == "LineRenderer" ||
                   name == "TrailRenderer" ||
                   name == "ParticleSystemRenderer";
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
